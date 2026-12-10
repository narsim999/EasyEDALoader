using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EDP;
using PCB;

namespace JLCeebs {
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

    /// <summary>Faults that make the BOM unsafe to export (parts left out of the compiled design).</summary>
    public List<string> Blocking { get; } = new List<string>();
  }

  /// <summary>
  /// Reads the focused project: every component of the compiled (flattened) design with its
  /// LCSC number, and the placements on its PCB. Nothing in the project is changed.
  /// </summary>
  public static class ProjectReader {
    // Parameters that may hold the LCSC number, most specific first. Only a value that looks like
    // an LCSC number (C followed by digits) is used.
    internal static readonly string[] LcscParameters = {
      "LCSC Part #", "LCSC", "LCSC Part", "LCSC Part Number", "JLCPCB Part #", "JLCPCB Part", "Supplier Part",
    };
    private static readonly string[] MpnParameters = { "Manufacturer Part Number", "Manufacturer Part", "MPN" };
    internal static readonly Regex LcscCode = new Regex(@"^C\d{2,}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
      CheckCoverage(project, flattened, data);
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
        part.UniqueIds.AddRange(UniqueIds(component));
        ApplyVariant(variant, component, part, data);
        data.Parts.Add(part);
      }
      if (skipped > 0) {
        data.Notes.Add($"{skipped} mechanical, graphical, net-tie or no-BOM component(s) left out.");
      }
    }

    /// <summary>
    /// Altium compiles one hierarchy. A sheet outside it (a second top-level sheet, say) is left
    /// out of the compiled design, and its parts would be missing from the BOM with no warning.
    /// So every standard part on every schematic sheet of the project must be in the compiled
    /// design, matched by its unique ID; any that is not blocks the export.
    /// </summary>
    private static void CheckCoverage(IProject project, IDocument flattened, ProjectData data) {
      var compiled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      for (int i = 0; i < flattened.DM_ComponentCount(); ++i) {
        foreach (string id in UniqueIds(flattened.DM_Components(i))) {
          compiled.Add(id);
        }
      }
      // Read the sheets themselves (opened if needed), not Altium's per-document compile data,
      // which may leave out exactly the sheets that were not compiled.
      int onSheets = 0;
      var missing = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
      var onSheet = new Dictionary<string, (string Lcsc, string Footprint)>(StringComparer.OrdinalIgnoreCase);
      foreach (var (sheet, path) in SchematicSwapper.OpenSheets(data.ProjectPath)) {
        foreach (var component in SchematicSwapper.SheetComponents(sheet)) {
          if (SCH.ISch_ComponentHelper.GetState_ComponentKind(component) != TComponentKind.eComponentKind_Standard) {
            continue;
          }
          ++onSheets;
          string id = LastSegment(component.GetState_UniqueId());
          if (id != null) {
            onSheet[id] = (SheetLcsc(component), PadMapping.FootprintModel(component)?.GetState_ModelName()?.Trim());
          }
          if (id == null || !compiled.Contains(id)) {
            string name = Path.GetFileName(path);
            missing[name] = missing.TryGetValue(name, out int n) ? n + 1 : 1;
          }
        }
      }
      Log.Info($"Project check of {data.Name}: {flattened.DM_ComponentCount()} compiled component(s), " +
               $"{onSheets} standard part(s) on the sheets, {missing.Values.Sum()} not in the compiled design" +
               (missing.Count > 0 ? $" ({string.Join(", ", missing.Select(kv => $"{kv.Key}: {kv.Value}"))})." : "."));
      CompareWithSheets(data, onSheet);
      if (missing.Count > 0) {
        data.Blocking.Add($"{missing.Values.Sum()} part(s) on {string.Join(", ", missing.Keys)} are not in the design " +
                          "Altium compiled, so they would be missing from the BOM. If a part was just placed, save " +
                          "the sheet, close and reopen it. If whole sheets are missing, make every sheet part of one " +
                          "hierarchy (a top sheet with sheet symbols), or set the net identifier scope to Flat or " +
                          "Global in Project Options. Then check again.");
      }
    }

    /// <summary>
    /// Altium's compiled data can lag behind the sheets: a parameter changed through the API may
    /// not reach it until the sheet is opened again. The BOM is written from the compiled data, so
    /// every part's LCSC number and footprint must equal what its sheet says.
    /// </summary>
    private static void CompareWithSheets(ProjectData data, Dictionary<string, (string Lcsc, string Footprint)> onSheet) {
      var differ = new List<string>();
      foreach (var part in data.Parts.Where(p => p.Fitted)) {
        string id = part.UniqueIds.FirstOrDefault(onSheet.ContainsKey);
        if (id == null) {
          continue;  // left out of the compiled design: reported by the coverage check
        }
        var sheet = onSheet[id];
        string compiledLcsc = (part.Lcsc ?? "").Trim().ToUpperInvariant();
        string sheetLcsc = (sheet.Lcsc ?? "").Trim().ToUpperInvariant();
        if (compiledLcsc != sheetLcsc) {
          differ.Add($"{part.Designator} (LCSC {Show(compiledLcsc)} compiled, {Show(sheetLcsc)} on the sheet)");
        } else if (!string.Equals((part.Footprint ?? "").Trim(), sheet.Footprint ?? "", StringComparison.OrdinalIgnoreCase)) {
          differ.Add($"{part.Designator} (footprint {Show(part.Footprint)} compiled, {Show(sheet.Footprint)} on the sheet)");
        }
      }
      if (differ.Count > 0) {
        Log.Warn($"Project check of {data.Name}: compiled data differs from the sheets for {string.Join("; ", differ)}.");
        data.Blocking.Add($"Altium's compiled data differs from the sheets for {string.Join("; ", differ.Take(8))}" +
                          (differ.Count > 8 ? $" and {differ.Count - 8} more" : "") +
                          ". Save the sheets, close and reopen them (or restart Altium), then check again.");
      }
    }

    private static string Show(string value) => string.IsNullOrWhiteSpace(value) ? "none" : value.Trim();

    /// <summary>The LCSC number on a placed part, read from the sheet, by the same rules as the compiled data.</summary>
    private static string SheetLcsc(SCH.ISch_Component component) =>
        LcscParameters.Select(n => SCH.ISch_BasicContainerHelper.GetState_SchParameterByName(component, n)?.GetState_Text()?.Trim())
                      .FirstOrDefault(v => v != null && LcscCode.IsMatch(v));

    /// <summary>
    /// The unique IDs of a component and its parts, each reduced to its last segment: in the
    /// compiled design the ID of a part inside a repeated channel is prefixed with its sheet path.
    /// </summary>
    private static List<string> UniqueIds(IComponent component) {
      var ids = new List<string>();
      void Add(string id) {
        string last = LastSegment(id);
        if (last != null) {
          ids.Add(last);
        }
      }
      if (component == null) {
        return ids;
      }
      Add(component.DM_UniqueId());
      for (int i = 0; i < component.DM_SubPartCount(); ++i) {
        Add(component.DM_SubParts(i)?.DM_UniqueId());
      }
      return ids;
    }

    private static string LastSegment(string id) {
      if (string.IsNullOrWhiteSpace(id)) {
        return null;
      }
      string trimmed = id.Trim().TrimEnd('\\');
      int slash = trimmed.LastIndexOf('\\');
      string last = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
      return last.Length == 0 ? null : last;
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
