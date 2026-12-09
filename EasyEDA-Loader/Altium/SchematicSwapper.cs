using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DXP;
using EDP;
using SCH;

namespace EasyEDA_Loader {
  /// <summary>One confirmed replacement: every part of a BOM line becomes another library part.</summary>
  public sealed class SwapRequest {
    public BomLine Line { get; set; }
    public JlcPart Old { get; set; }
    public JlcPart New { get; set; }
  }

  /// <summary>What a replacement run did.</summary>
  public sealed class SwapOutcome {
    public List<string> Done { get; } = new List<string>();
    public List<string> Refused { get; } = new List<string>();
    public List<string> ChangedSheets { get; } = new List<string>();
  }

  /// <summary>
  /// Replaces placed resistors, capacitors, inductors and beads with another part from the plugin's
  /// library. Only data changes (library link, parameters, comment, footprint); the symbol
  /// graphics and pins stay, so the replacement must be drawn from the same template with the same
  /// pin map, which is checked before anything changes. Every change is read back; if anything
  /// differs, the line is restored. Sheets are left unsaved, so closing them without saving undoes
  /// the whole run. The PCB is updated by Altium's own Update PCB (ECO), which lists every change.
  /// </summary>
  public static class SchematicSwapper {
    private const string LcscParameter = "LCSC Part #";

    /// <param name="projectPath">The project whose sheets are changed.</param>
    /// <param name="libReferences">The library part for each new LCSC number.</param>
    public static SwapOutcome Apply(Settings settings, string projectPath, IReadOnlyList<SwapRequest> requests,
                                    IReadOnlyDictionary<string, string> libReferences) {
      var outcome = new SwapOutcome();
      var server = AltiumApi.GlobalVars.SCHServer;
      var schLib = server.GetSchDocumentByPath(settings.SchLibPath) as ISch_Lib;
      if (schLib == null) {
        throw new InvalidOperationException("The EasyEDA Loader+ schematic library is not open.");
      }
      var sheets = OpenSheets(projectPath);
      var placed = new Dictionary<string, List<(ISch_Component Component, string Sheet)>>(StringComparer.OrdinalIgnoreCase);
      foreach (var (sheet, path) in sheets) {
        foreach (var component in SheetComponents(sheet)) {
          string designator = component.GetState_SchDesignator()?.GetState_Text()?.Trim();
          if (!string.IsNullOrEmpty(designator)) {
            if (!placed.TryGetValue(designator, out var list)) {
              placed[designator] = list = new List<(ISch_Component, string)>();
            }
            list.Add((component, path));
          }
        }
      }

      var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var request in requests) {
        string label = $"{string.Join(",", request.Line.Designators)} {request.Old.LcscCode} → {request.New.LcscCode}";
        try {
          if (!libReferences.TryGetValue(request.New.LcscCode, out string newRef)) {
            outcome.Refused.Add($"{label}: {request.New.LcscCode} could not be added to the library");
            continue;
          }
          var targets = new List<(ISch_Component Component, string Sheet)>();
          string problem = null;
          foreach (string designator in request.Line.Designators) {
            if (!placed.TryGetValue(designator, out var found)) {
              problem = $"{designator} is not on the project's sheets (multi-channel designs are not supported)";
              break;
            }
            targets.AddRange(found);
          }
          problem ??= Preconditions(settings, schLib, targets.Select(t => t.Component).ToList(), request, newRef);
          if (problem != null) {
            outcome.Refused.Add($"{label}: {problem}");
            continue;
          }
          var newPart = schLib.GetState_SchComponentByLibRef(newRef);
          var oldPart = schLib.GetState_SchComponentByLibRef(targets[0].Component.GetState_LibReference());
          var snapshots = targets.Select(t => Snapshot.Take(t.Component)).ToList();
          try {
            foreach (var (component, _) in targets) {
              Change(component, oldPart, newPart, newRef, settings.PcbLibPath);
            }
            problem = targets.Select(t => Verify(t.Component, newPart, newRef, snapshots)).FirstOrDefault(p => p != null);
          } catch (Exception ex) {
            problem = ex.Message;
          }
          if (problem != null) {
            snapshots.ForEach(s => s.Restore());
            outcome.Refused.Add($"{label}: {problem}; the parts were left as they were");
            Log.Warn($"Swap {label} rolled back: {problem}");
            continue;
          }
          outcome.Done.Add(label);
          changed.UnionWith(targets.Select(t => t.Sheet));
        } catch (Exception ex) {
          ImportLog.Write($"Swap {label}", ex);
          outcome.Refused.Add($"{label}: {ex.Message}");
        }
      }

      foreach (string path in changed.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
        AltiumApi.GlobalVars.Client.GetDocumentByPath(path)?.SetModified(true);
        (server.GetSchDocumentByPath(path) as ISch_Document)?.GraphicallyInvalidate();
        outcome.ChangedSheets.Add(path);
      }
      return outcome;
    }

    // ---------------------------------------------------------------------------------------------
    // Checks
    // ---------------------------------------------------------------------------------------------

    /// <summary>Everything that must hold before a line is changed, or the reason it does not.</summary>
    private static string Preconditions(Settings settings, ISch_Lib schLib, List<ISch_Component> targets,
                                        SwapRequest request, string newRef) {
      if (targets.Count == 0) {
        return "no placed parts";
      }
      string oldRef = targets[0].GetState_LibReference();
      foreach (var component in targets) {
        if (!string.Equals(Path.GetFileName(component.GetState_SourceLibraryName() ?? ""), settings.SchLibName,
                           StringComparison.OrdinalIgnoreCase)) {
          return $"{Designator(component)} was not placed from {settings.SchLibName}";
        }
        if (!string.Equals(component.GetState_LibReference(), oldRef, StringComparison.Ordinal)) {
          return "the parts of this line come from different library parts";
        }
        string lcsc = Parameter(component, LcscParameter);
        if (!string.Equals(lcsc, request.Old.LcscCode, StringComparison.OrdinalIgnoreCase)) {
          return $"{Designator(component)} has LCSC number {lcsc ?? "(none)"}, not {request.Old.LcscCode}";
        }
      }
      var oldPart = schLib.GetState_SchComponentByLibRef(oldRef);
      var newPart = schLib.GetState_SchComponentByLibRef(newRef);
      if (oldPart == null || newPart == null) {
        return $"{(oldPart == null ? oldRef : newRef)} is not in {settings.SchLibName}";
      }
      if (!string.Equals(Parameter(newPart, LcscParameter), request.New.LcscCode, StringComparison.OrdinalIgnoreCase)) {
        return $"library part {newRef} is not {request.New.LcscCode}";
      }
      // The same template and pin map mean the same symbol and the same pin-to-pad connections.
      string oldTemplate = Parameter(oldPart, SymbolTemplates.TemplateParameter);
      string oldMap = Parameter(oldPart, SymbolTemplates.PinMapParameter);
      if (string.IsNullOrEmpty(oldTemplate) || string.IsNullOrEmpty(oldMap)) {
        return $"{oldRef} was not drawn from a template";
      }
      if (!string.Equals(oldTemplate, Parameter(newPart, SymbolTemplates.TemplateParameter), StringComparison.Ordinal) ||
          !string.Equals(PinAssignment.Parse(oldMap).Format(),
                         PinAssignment.Parse(Parameter(newPart, SymbolTemplates.PinMapParameter) ?? "").Format(),
                         StringComparison.Ordinal)) {
        return $"{newRef} is not drawn from the same template with the same pin map as {oldRef}";
      }
      var libraryPins = Pins(oldPart);
      if (!libraryPins.SequenceEqual(Pins(newPart))) {
        return $"{newRef} and {oldRef} have different pins";
      }
      foreach (var component in targets) {
        if (!Pins(component).SequenceEqual(libraryPins)) {
          return $"{Designator(component)} has different pins from its library part (edited on the sheet?)";
        }
      }
      var model = PadMapping.FootprintModel(newPart);
      if (model == null || string.IsNullOrEmpty(model.GetState_ModelName())) {
        return $"{newRef} has no footprint";
      }
      if (targets.Any(t => PadMapping.FootprintModel(t) == null)) {
        return "a placed part has no footprint model to update";
      }
      return null;
    }

    /// <summary>Reads back one changed part; null when it is exactly as intended.</summary>
    private static string Verify(ISch_Component component, ISch_Component newPart, string newRef, List<Snapshot> before) {
      string d = Designator(component);
      if (component.GetState_LibReference() != newRef || component.GetState_DesignItemId() != newRef) {
        return $"{d}: the library link did not change";
      }
      foreach (var (name, value) in Parameters(newPart)) {
        if (Parameter(component, name) != value) {
          return $"{d}: parameter {name} did not change";
        }
      }
      var model = PadMapping.FootprintModel(component);
      var wanted = PadMapping.FootprintModel(newPart);
      if (model == null || model.GetState_ModelName() != wanted.GetState_ModelName()) {
        return $"{d}: the footprint did not change";
      }
      var snapshot = before.FirstOrDefault(s => s.Component == component);
      if (snapshot == null || !Pins(component).SequenceEqual(snapshot.Pins)) {
        return $"{d}: the pins changed";
      }
      return null;
    }

    // ---------------------------------------------------------------------------------------------
    // Changing a part
    // ---------------------------------------------------------------------------------------------

    private static void Change(ISch_Component component, ISch_Component oldPart, ISch_Component newPart, string newRef,
                               string pcbLibPath) {
      component.SetState_LibReference(newRef);
      component.SetState_DesignItemId(newRef);
      component.SetState_ComponentDescription(newPart.GetState_ComponentDescription());
      string comment = newPart.GetState_SchComment()?.GetState_Text();
      if (comment != null) {
        component.GetState_SchComment()?.SetState_Text(comment);
      }

      // Parameters the new part has are set; ones only the old part had (a datasheet link, say)
      // are removed so no stale value is left behind.
      var newParameters = Parameters(newPart).ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
      foreach (var (name, value) in newParameters) {
        var parameter = component.GetState_SchParameterByName(name);
        if (parameter != null) {
          parameter.SetState_Text(value);
        } else {
          EESCH.AddParameter(component, name, value);
        }
      }
      foreach (var (name, _) in Parameters(oldPart)) {
        if (!newParameters.ContainsKey(name) && component.GetState_SchParameterByName(name) is ISch_Parameter stale) {
          component.RemoveSchObject(stale);
        }
      }

      var wanted = PadMapping.FootprintModel(newPart);
      var model = PadMapping.FootprintModel(component);
      model.SetState_ModelName(wanted.GetState_ModelName());
      model.SetState_MapAsString(wanted.GetState_MapAsString());
      model.ClearAllDatafileLinks();
      model.AddDataFileLink(wanted.GetState_ModelName(), pcbLibPath, "PCBLIB");
      component.GraphicallyInvalidate();
    }

    /// <summary>Everything <see cref="Change"/> touches, so a failed line can be put back.</summary>
    private sealed class Snapshot {
      public ISch_Component Component { get; private set; }
      public List<string> Pins { get; private set; }
      private string _libReference, _designItemId, _description, _comment, _modelName, _map;
      private List<(string Name, string Value, bool Hidden, bool ShowName)> _parameters;
      private List<(string Entity, string Location, string Kind)> _links;

      public static Snapshot Take(ISch_Component c) {
        var model = PadMapping.FootprintModel(c);
        return new Snapshot {
          Component = c,
          Pins = SchematicSwapper.Pins(c),
          _libReference = c.GetState_LibReference(),
          _designItemId = c.GetState_DesignItemId(),
          _description = c.GetState_ComponentDescription(),
          _comment = c.GetState_SchComment()?.GetState_Text(),
          _modelName = model?.GetState_ModelName(),
          _map = model?.GetState_MapAsString(),
          _parameters = ParameterObjects(c).Select(p => (p.GetState_Name(), p.GetState_Text(), p.GetState_IsHidden(),
                                                         p.GetState_ShowName())).ToList(),
          _links = model == null ? new List<(string, string, string)>()
              : Enumerable.Range(0, model.GetState_DatafileLinkCount())
                          .Select(i => model.GetState_SchDatafileLink(i))
                          .Where(l => l != null)
                          .Select(l => (l.GetState_EntityName(), l.GetState_Location(), l.GetState_FileKind()))
                          .ToList(),
        };
      }

      public void Restore() {
        try {
          var c = Component;
          c.SetState_LibReference(_libReference);
          c.SetState_DesignItemId(_designItemId);
          c.SetState_ComponentDescription(_description);
          if (_comment != null) {
            c.GetState_SchComment()?.SetState_Text(_comment);
          }
          var names = new HashSet<string>(_parameters.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
          foreach (var parameter in ParameterObjects(c).Where(p => !names.Contains(p.GetState_Name())).ToList()) {
            c.RemoveSchObject(parameter);
          }
          foreach (var (name, value, hidden, showName) in _parameters) {
            var parameter = c.GetState_SchParameterByName(name);
            if (parameter == null) {
              parameter = c.AddSchParameter();
              parameter.SetState_Name(name);
            }
            parameter.SetState_Text(value);
            parameter.SetState_IsHidden(hidden);
            parameter.SetState_ShowName(showName);
          }
          var model = PadMapping.FootprintModel(c);
          if (model != null && _modelName != null) {
            model.SetState_ModelName(_modelName);
            model.SetState_MapAsString(_map);
            model.ClearAllDatafileLinks();
            foreach (var (entity, location, kind) in _links) {
              model.AddDataFileLink(entity, location, kind);
            }
          }
          c.GraphicallyInvalidate();
        } catch (Exception ex) {
          ImportLog.Write($"Restoring {Designator(Component)}", ex);
        }
      }
    }

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    /// <summary>The project's schematic sheets, opened if needed.</summary>
    private static List<(ISch_Document Sheet, string Path)> OpenSheets(string projectPath) {
      var project = ProjectReader.FindProject(projectPath);
      if (project == null) {
        throw new InvalidOperationException($"{Path.GetFileName(projectPath)} is no longer open.");
      }
      var client = AltiumApi.GlobalVars.Client;
      var server = AltiumApi.GlobalVars.SCHServer;
      var sheets = new List<(ISch_Document, string)>();
      for (int i = 0; i < project.DM_LogicalDocumentCount(); ++i) {
        var document = project.DM_LogicalDocuments(i);
        if (!string.Equals(document?.DM_DocumentKind(), "SCH", StringComparison.OrdinalIgnoreCase)) {
          continue;
        }
        string path = document.DM_FullPath();
        var sheet = server.GetSchDocumentByPath(path) as ISch_Document;
        if (sheet == null) {
          client.OpenDocument("SCH", path);
          sheet = server.GetSchDocumentByPath(path) as ISch_Document;
        }
        if (sheet == null) {
          throw new InvalidOperationException($"Could not open {Path.GetFileName(path)}.");
        }
        sheets.Add((sheet, path));
      }
      return sheets;
    }

    private static List<ISch_Component> SheetComponents(ISch_Document sheet) {
      var list = new List<ISch_Component>();
      var iterator = sheet.SchIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(new[] { TObjectId.eSchComponent }));
        for (var obj = iterator.FirstSchObject(); obj != null; obj = iterator.NextSchObject()) {
          if (obj.GetState_ObjectId() == TObjectId.eSchComponent && obj is ISch_Component component) {
            list.Add(component);
          }
        }
      } finally {
        sheet.SchIterator_Destroy(ref iterator);
      }
      return list;
    }

    private static List<ISch_Parameter> ParameterObjects(ISch_Component component) =>
        SymbolTemplates.Children<ISch_Parameter>(component, TObjectId.eParameter);

    private static IEnumerable<(string Name, string Value)> Parameters(ISch_Component component) =>
        ParameterObjects(component).Select(p => (Name: p.GetState_Name(), Value: p.GetState_Text()))
                                   .Where(p => !string.IsNullOrEmpty(p.Name));

    private static string Parameter(ISch_Component component, string name) =>
        component.GetState_SchParameterByName(name)?.GetState_Text()?.Trim();

    /// <summary>"part:number:name" for every pin, sorted, so two symbols' pins can be compared.</summary>
    private static List<string> Pins(ISch_Component component) =>
        SymbolTemplates.Children<ISch_Pin>(component, TObjectId.ePin)
            .Select(p => $"{p.GetState_OwnerPartId()}:{p.GetState_Designator()}:{p.GetState_Name()}")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

    private static string Designator(ISch_Component component) =>
        component.GetState_SchDesignator()?.GetState_Text() ?? "?";
  }
}
