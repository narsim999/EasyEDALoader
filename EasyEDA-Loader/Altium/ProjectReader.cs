using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EDP;
using PCB;

namespace EasyEDA_Loader {
  /// <summary>What the project check needs from the open Altium project.</summary>
  public sealed class ProjectData {
    public string Name { get; set; }

    /// <summary>The project file.</summary>
    public string ProjectPath { get; set; }

    /// <summary>The folder of the project file, where the JLCPCB files go by default.</summary>
    public string Folder { get; set; }
    public List<PlacedPart> Parts { get; } = new List<PlacedPart>();

    /// <summary>Components on the PCB, or null when the project has no PCB.</summary>
    public List<Placement> Placements { get; set; }
    public List<string> Notes { get; } = new List<string>();
  }

  /// <summary>
  /// Reads the focused project: every component of the compiled (flattened) design with its
  /// LCSC number, and the placements on its PCB. Nothing in the project is changed.
  /// </summary>
  public static class ProjectReader {
    // Parameters that may hold the LCSC number, most specific first. Only a value that looks like
    // an LCSC number (C followed by digits) is used.
    private static readonly string[] LcscParameters = {
      "LCSC Part #", "LCSC", "LCSC Part", "LCSC Part Number", "JLCPCB Part #", "JLCPCB Part", "Supplier Part",
    };
    private static readonly string[] MpnParameters = { "Manufacturer Part Number", "Manufacturer Part", "MPN" };
    private static readonly Regex LcscCode = new Regex(@"^C\d{2,}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ProjectData Read(Settings settings) {
      var project = AltiumApi.GlobalVars.Workspace?.DM_FocusedProject();
      if (project == null) {
        throw new InvalidOperationException("Open a PCB project (or one of its documents) first.");
      }
      project.DM_Compile();
      var flattened = project.DM_DocumentFlattened();
      if (flattened == null) {
        throw new InvalidOperationException("Altium could not compile the project. Fix the compile errors and try again.");
      }
      string projectPath = project.DM_ProjectFullPath();
      var data = new ProjectData {
        Name = Path.GetFileNameWithoutExtension(projectPath),
        ProjectPath = projectPath,
        Folder = Path.GetDirectoryName(projectPath),
      };
      ReadParts(project, flattened, data);
      ReadPlacements(project, settings, data);
      return data;
    }

    /// <summary>The open project with this file, whichever document has the focus.</summary>
    public static IProject FindProject(string projectPath) {
      var workspace = AltiumApi.GlobalVars.Workspace;
      for (int i = 0; i < (workspace?.DM_ProjectCount() ?? 0); ++i) {
        var project = workspace.DM_Projects(i);
        if (string.Equals(project?.DM_ProjectFullPath(), projectPath, StringComparison.OrdinalIgnoreCase)) {
          return project;
        }
      }
      return null;
    }

    // ---------------------------------------------------------------------------------------------
    // Schematic
    // ---------------------------------------------------------------------------------------------

    private static void ReadParts(IProject project, IDocument flattened, ProjectData data) {
      var variant = project.DM_CurrentProjectVariant();
      int skipped = 0;
      for (int i = 0; i < flattened.DM_ComponentCount(); ++i) {
        var component = flattened.DM_Components(i);
        if (component == null) {
          continue;
        }
        // Mechanical, graphical, net-tie, jumper and "no BOM" components are not assembled.
        if (component.DM_ComponentKind() != TComponentKind.eComponentKind_Standard) {
          ++skipped;
          continue;
        }
        var parameters = Parameters(component);
        if (parameters.Count == 0 && component.DM_SubPartCount() > 0) {
          parameters = Parameters(component.DM_SubParts(0));
        }
        var part = new PlacedPart {
          Designator = component.DM_PhysicalDesignator(),
          Lcsc = LcscParameters.Select(n => parameters.TryGetValue(n, out var v) ? v?.Trim() : null)
                               .FirstOrDefault(v => v != null && LcscCode.IsMatch(v)),
          Mpn = MpnParameters.Select(n => parameters.TryGetValue(n, out var v) ? v : null)
                             .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)),
          Comment = Resolve(component.DM_Comment(), parameters),
          Footprint = component.DM_Footprint(),
          LibReference = component.DM_LibraryReference(),
          SourceLibrary = component.DM_SourceLibraryName(),
        };
        ApplyVariant(variant, component, part, data);
        data.Parts.Add(part);
      }
      if (skipped > 0) {
        data.Notes.Add($"{skipped} mechanical, graphical, net-tie or no-BOM component(s) left out.");
      }
    }

    private static void ApplyVariant(IProjectVariant variant, IComponent component, PlacedPart part, ProjectData data) {
      if (variant == null) {
        return;
      }
      var variation = variant.DM_FindComponentVariationByUniqueId(component.DM_UniqueId()) ??
                       variant.DM_FindComponentVariationByDesignator(part.Designator);
      if (variation == null) {
        return;
      }
      var kind = variation.DM_VariationKind();
      if (kind == TVariationKind.eVariation_NotFitted) {
        part.Fitted = false;
      } else if (kind == TVariationKind.eVariation_Alternate) {
        // The alternate part's parameters are not read, so its line is not checked.
        part.Lcsc = null;
        part.Comment = $"{part.Comment} (alternate part in variant {variant.DM_Name()}, not checked)";
        data.Notes.Add($"{part.Designator} uses an alternate part in variant {variant.DM_Name()}: check it by hand.");
      }
    }

    private static Dictionary<string, string> Parameters(IDMObject owner) {
      var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      if (owner == null) {
        return map;
      }
      for (int i = 0; i < owner.DM_ParameterCount(); ++i) {
        var parameter = owner.DM_Parameters(i);
        string name = parameter?.DM_Name()?.Trim();
        if (!string.IsNullOrEmpty(name) && !map.ContainsKey(name)) {
          map[name] = parameter.DM_Value();
        }
      }
      return map;
    }

    /// <summary>A comment of the form "=Value" shows the named parameter.</summary>
    private static string Resolve(string comment, Dictionary<string, string> parameters) {
      if (comment != null && comment.StartsWith("=", StringComparison.Ordinal) &&
          parameters.TryGetValue(comment.Substring(1).Trim(), out var value)) {
        return value;
      }
      return comment;
    }

    // ---------------------------------------------------------------------------------------------
    // PCB
    // ---------------------------------------------------------------------------------------------

    private static void ReadPlacements(IProject project, Settings settings, ProjectData data) {
      string path = project.DM_PrimaryImplementationDocument()?.DM_FullPath();
      if (string.IsNullOrEmpty(path)) {
        data.Notes.Add("The project has no PCB, so no pick-and-place file can be made.");
        return;
      }
      var server = AltiumApi.GlobalVars.PCBServer;
      var board = server.GetPCBBoardByPath(path) ?? server.LoadPCBBoardByPath(path);
      if (board == null) {
        data.Notes.Add($"Could not open {Path.GetFileName(path)}, so no pick-and-place file can be made.");
        return;
      }
      data.Placements = new List<Placement>();
      int originX = board.GetState_XOrigin(), originY = board.GetState_YOrigin();
      var iterator = board.BoardIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(TObjectId.eComponentObject));
        iterator.AddFilter_Method(TIterationMethod.eProcessAll);
        for (var obj = iterator.FirstPCBObject(); obj != null; obj = iterator.NextPCBObject()) {
          if (obj.GetState_ObjectID() != TObjectId.eComponentObject || obj is not IPCB_Component component) {
            continue;
          }
          bool easyeda = string.Equals(Path.GetFileName(component.GetState_SourceFootprintLibrary() ?? ""),
                                       settings.PcbLibName, StringComparison.OrdinalIgnoreCase);
          // EasyEDA footprints keep EasyEDA's origin, the point JLCPCB places them by; for any
          // other footprint the centre of its soldered pads is used (as kicad-jlcpcb-tools does).
          var (x, y) = easyeda
              ? (component.GetState_XLocation(), component.GetState_YLocation())
              : PadCentre(component) ?? (component.GetState_XLocation(), component.GetState_YLocation());
          data.Placements.Add(new Placement {
            Designator = component.GetState_Name()?.GetState_Text()?.Trim(),
            Comment = component.GetState_Comment()?.GetState_Text(),
            Footprint = component.GetState_Pattern(),
            X = AltiumApi.CoordToMm(x - originX),
            Y = AltiumApi.CoordToMm(y - originY),
            Rotation = component.GetState_Rotation(),
            Bottom = component.GetState_Layer() == TV6_Layer.eV6_BottomLayer,
            EasyedaFootprint = easyeda,
          });
        }
      } finally {
        board.BoardIterator_Destroy(ref iterator);
      }
    }

    /// <summary>The centre of the bounding box of the component's soldered pads, or null without pads.</summary>
    private static (int X, int Y)? PadCentre(IPCB_Component component) {
      double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
      var seen = new HashSet<string>(StringComparer.Ordinal);
      var iterator = component.GroupIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(TObjectId.ePadObject));
        for (var obj = iterator.FirstPCBObject(); obj != null; obj = iterator.NextPCBObject()) {
          if (obj.GetState_ObjectID() != TObjectId.ePadObject || obj is not IPCB_Pad pad) {
            continue;
          }
          string handle = obj.GetState_Handle();
          if (!string.IsNullOrEmpty(handle) && !seen.Add(handle)) {
            continue;
          }
          if (!pad.GetState_Plated() && pad.GetState_HoleSize() > 0) {
            continue;  // An unplated hole is not soldered.
          }
          double w = Math.Max(pad.GetState_TopXSize(), pad.GetState_BotXSize()) / 2.0;
          double h = Math.Max(pad.GetState_TopYSize(), pad.GetState_BotYSize()) / 2.0;
          double a = pad.GetState_Rotation() * Math.PI / 180;
          double dx = Math.Abs(w * Math.Cos(a)) + Math.Abs(h * Math.Sin(a));
          double dy = Math.Abs(w * Math.Sin(a)) + Math.Abs(h * Math.Cos(a));
          minX = Math.Min(minX, pad.GetState_XLocation() - dx);
          maxX = Math.Max(maxX, pad.GetState_XLocation() + dx);
          minY = Math.Min(minY, pad.GetState_YLocation() - dy);
          maxY = Math.Max(maxY, pad.GetState_YLocation() + dy);
        }
      } finally {
        component.GroupIterator_Destroy(ref iterator);
      }
      if (minX > maxX) {
        return null;
      }
      return ((int)Math.Round((minX + maxX) / 2), (int)Math.Round((minY + maxY) / 2));
    }
  }
}
