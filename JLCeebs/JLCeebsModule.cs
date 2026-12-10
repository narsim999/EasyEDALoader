using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Interop;
using DXP;
using EDP;
using SCH;

namespace JLCeebs {
  /// <summary>The Altium server module: registers the commands and runs them.</summary>
  [ClassInterface(ClassInterfaceType.AutoDispatch)]
  public class JLCeebsModule : ServerModule {
    private readonly bool _noGuiMode;

    public JLCeebsModule(IClient client) : base(client, PluginInfo.ServerName) {
      _noGuiMode = client.ProductInfo().SupportsUIFeature("NoGUI", false);
    }

    protected override IServerDocument NewDocumentInstance(string kind, string fileName) => null;

    protected override void InitializeCommands() {
      RegisterCommand(PluginInfo.RunCommand, Run);
      RegisterCommand(PluginInfo.ApplyTemplatesCommand, ApplyTemplates);
      RegisterCommand(PluginInfo.CheckProjectCommand, CheckProject);
    }

    private void RegisterCommand(string commandId, CommandProc command) {
      ((DXP.CommandLauncher)CommandLauncher).RegisterCommand(commandId,
          (IServerDocumentView view, ref string parameters) => {
            try {
              command(view, ref parameters);
            } catch (Exception ex) {
              ImportLog.Write($"Command {commandId}", ex);
              if (_noGuiMode) {
                throw;
              }
              ShowMessage(ex.Message, MessageBoxIcon.Error);
            }
          });
    }

    /// <summary>
    /// Library parts created in this Altium session. Altium's place command does not find a part
    /// added to a library after Altium started (it silently places nothing, even after the library
    /// is installed again), so these are placed by a click instead.
    /// </summary>
    private static readonly HashSet<string> AddedThisSession = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private void Run(IServerDocumentView context, ref string parameters) {
      var client = AltiumApi.GlobalVars.Client;
      var startView = client.GetCurrentView();
      var startDocument = startView?.GetOwnerDocument();

      var settings = Migrate(Settings.Reload());
      var window = new LoaderWindow(() => LibraryReader.Read(settings), name => ReadSymbol(settings, name));
      new WindowInteropHelper(window) { Owner = Process.GetCurrentProcess().MainWindowHandle };
      if (window.ShowDialog() != true) {
        return;
      }
      if (window.EditLibReference != null) {
        ShowInLibrary(settings, window.EditLibReference);
        return;
      }
      if (window.PlaceLibReference != null) {
        if (startDocument != null) {
          client.ShowDocument(startDocument);
        }
        if (IsSheet(AltiumApi.GlobalVars.SCHServer.GetCurrentSchDocument())) {
          EnsureInstalled(settings);
          PlaceComponent(settings, window.PlaceLibReference);
        } else {
          ShowMessage($"Open a schematic sheet to place {window.PlaceLibReference}.", MessageBoxIcon.Information);
        }
        return;
      }
      if (window.SelectedComponents.Count == 0) {
        return;
      }

      var summary = new ComponentImporter(settings).Import(window.SelectedComponents);
      AddedThisSession.UnionWith(summary.AddedLibReferences);

      if (window.CloseDocuments) {
        // Closing happens before placement so the schematic is the active document.
        CloseLibraries(settings);
      }
      if (startDocument != null) {
        client.ShowDocument(startDocument);
      }
      ReportProblems(summary);

      if (window.PlaceInSchematic) {
        PlaceAfterImport(settings, summary.LastLibReference, startDocument);
      }
    }

    /// <summary>
    /// Puts the last added part on the cursor in the sheet the loader was started from. When that
    /// is not possible, says why instead of silently doing nothing; every step is logged.
    /// </summary>
    private void PlaceAfterImport(Settings settings, string libReference, IServerDocument startDocument) {
      if (libReference == null) {
        Log.Info("Placement skipped: no part was added.");
        return;
      }
      var server = AltiumApi.GlobalVars.SCHServer;
      var current = server.GetCurrentSchDocument();
      string startPath = startDocument?.GetFileName();
      Log.Info($"Placement of {libReference}: started from '{startPath ?? "(no document)"}' " +
               $"({startDocument?.GetKind() ?? "-"}), current schematic document is " +
               $"'{current?.GetState_DocumentName() ?? "(none)"}' ({(IsSheet(current) ? "sheet" : "not a sheet")}).");
      if (!IsSheet(current) && !string.IsNullOrEmpty(startPath)) {
        // Altium may not have switched back yet: look the starting sheet up by its file.
        current = server.GetSchDocumentByPath(startPath) as ISch_Document;
      }
      if (IsSheet(current)) {
        // Altium's place command only finds parts in libraries the sheet's project can see.
        EnsureInstalled(settings);
        PlaceComponent(settings, libReference);
        return;
      }
      ShowMessage($"{libReference} was added to {settings.SchLibName} but not placed: the loader was not started " +
                  "from a schematic sheet. Open the sheet and use the My Library tab (or the Components panel) " +
                  "to place it.", MessageBoxIcon.Information);
    }

    /// <summary>
    /// Adds the plugin's libraries to Altium's installed libraries (once), so their parts can be
    /// placed in any project, found in the Components panel, and used by Update PCB. A sheet in a
    /// project only sees that project's libraries and the installed ones.
    /// </summary>
    private static void EnsureInstalled(Settings settings) {
      try {
        var manager = EDP.Utils.LoadIntegratedLibraryManager();
        var installed = InstalledLibraries(manager);
        foreach (string path in new[] { settings.SchLibPath, settings.PcbLibPath }) {
          if (!System.IO.File.Exists(path) || installed.Contains(System.IO.Path.GetFullPath(path))) {
            continue;
          }
          manager?.InstallLibrary(path);
          // Read the list back: only say it is installed when Altium lists it.
          if (InstalledLibraries(manager).Contains(System.IO.Path.GetFullPath(path))) {
            Log.Info($"Installed {path} in Altium's libraries.");
          } else {
            Log.Warn($"Asked Altium to install {path}, but it is not in Altium's installed libraries afterwards.");
          }
        }
      } catch (Exception ex) {
        Log.Warn($"Could not install the plugin's libraries in Altium ({ex.Message}).");
      }
    }

    /// <summary>
    /// Full paths of Altium's installed libraries, from the library manager and the workspace
    /// (the workspace list alone does not always include libraries installed in this session).
    /// </summary>
    private static HashSet<string> InstalledLibraries(IIntegratedLibraryManager manager) {
      var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      void Add(string path) {
        if (!string.IsNullOrEmpty(path)) {
          installed.Add(System.IO.Path.GetFullPath(path));
        }
      }
      for (int i = 0; i < (manager?.InstalledLibraryCount() ?? 0); ++i) {
        Add(manager.InstalledLibraryPath(i));
      }
      var workspace = AltiumApi.GlobalVars.Workspace;
      for (int i = 0; i < (workspace?.DM_InstalledLibraryCount() ?? 0); ++i) {
        Add(workspace.DM_InstalledLibraries(i)?.DM_FullPath());
      }
      return installed;
    }

    /// <summary>Reads one component of the plugin's schematic library for the preview.</summary>
    private static LibrarySymbol ReadSymbol(Settings settings, string libReference) {
      // The open library (with any unsaved edits) when it is open, else the file.
      var server = AltiumApi.GlobalVars.SCHServer;
      var open = server.GetSchDocumentByPath(settings.SchLibPath) as ISch_Lib;
      var component = open?.GetState_SchComponentByLibRef(libReference) ??
                      server.LoadComponentFromLibrary(libReference, settings.SchLibPath);
      if (component == null) {
        Log.Info($"Preview: {libReference} is not in {settings.SchLibName}.");
        return null;
      }
      var model = TemplateReader.Read(component);
      Log.Info($"Preview: read {libReference} ({(open != null ? "open library" : "file")}): {model.Pins.Count} pins, " +
               $"{model.Shapes.Count} shapes{(model.Unsupported != null ? ", has a " + model.Unsupported : "")}.");
      return new LibrarySymbol {
        Model = model,
        Template = SymbolTemplates.TemplateOf(component),
        PinMap = SymbolTemplates.PinMapOf(component),
        PartCount = Math.Max(1, component.GetState_PartCountNoPart0()),
      };
    }

    /// <summary>Opens the plugin's schematic library with the part shown in the editor, ready to edit.</summary>
    private static void ShowInLibrary(Settings settings, string libReference) {
      var client = AltiumApi.GlobalVars.Client;
      var document = client.OpenDocument("SchLib", settings.SchLibPath);
      if (document == null) {
        ShowMessage($"Could not open {settings.SchLibPath}.", MessageBoxIcon.Warning);
        return;
      }
      client.ShowDocument(document);
      var schLib = AltiumApi.GlobalVars.SCHServer.GetSchDocumentByPath(settings.SchLibPath) as ISch_Lib;
      var component = schLib?.GetState_SchComponentByLibRef(libReference);
      if (component == null) {
        ShowMessage($"{libReference} is not in {settings.SchLibName}.", MessageBoxIcon.Warning);
        return;
      }
      // Setting the current component through the API changes the drawing but not the SCH Library
      // panel (and its model list), which would then show another part. So the panel's own
      // "first" and "next component" commands are used, and the result is read back.
      var view = client.GetCurrentView();
      int count = LibraryComponentCount(schLib);
      string p = "";
      DXP.Utils.MessageRouterSendCommandToModule("SCH:FirstComponentLibraryEditor", ref p, view);
      for (int i = 0; i <= count; ++i) {
        if (string.Equals(schLib.GetState_Current_SchComponent()?.GetState_LibReference(), libReference, StringComparison.Ordinal)) {
          Log.Info($"Opened {libReference} in {settings.SchLibName} for editing.");
          return;
        }
        p = "";
        DXP.Utils.MessageRouterSendCommandToModule("SCH:NextComponentLibraryEditor", ref p, view);
      }
      Log.Warn($"Could not select {libReference} in the SCH Library panel.");
      ShowMessage($"{settings.SchLibName} is open, but {libReference} could not be selected automatically. " +
                  "Find it in the SCH Library panel (type its name in the panel's search box).", MessageBoxIcon.Information);
    }

    private static int LibraryComponentCount(ISch_Lib schLib) {
      int count = 0;
      var iterator = schLib.SchLibIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(new[] { TObjectId.eSchComponent }));
        for (var obj = iterator.FirstSchObject(); obj != null; obj = iterator.NextSchObject()) {
          count++;
        }
      } finally {
        schLib.SchIterator_Destroy(ref iterator);
      }
      return count;
    }

    /// <summary>
    /// Finishes moving an earlier AltiumEEPlus folder to the JLCeebs names (see LibraryMigration),
    /// tells the user once, and returns the settings to use.
    /// </summary>
    private static Settings Migrate(Settings settings) {
      string note = LibraryMigration.FinishInAltium(settings);
      if (note == null) {
        return settings;
      }
      settings = Settings.Current;
      EnsureInstalled(settings);
      ShowMessage(note, MessageBoxIcon.Information);
      return settings;
    }

    private static bool IsSheet(ISch_Document document) =>
        document != null && document.GetState_ObjectId() == TObjectId.eSheet;

    /// <summary>
    /// Checks the focused project against JLCPCB, and applies the part replacements the user
    /// confirmed: the new parts are added to the library, then the placed parts are relinked.
    /// </summary>
    private void CheckProject(IServerDocumentView context, ref string parameters) {
      var settings = Migrate(Settings.Reload());
      var project = ProjectReader.Read(settings);
      var window = new ProjectCheckWindow(project, settings);
      new WindowInteropHelper(window) { Owner = Process.GetCurrentProcess().MainWindowHandle };
      if (window.ShowDialog() != true || window.Swaps.Count == 0) {
        return;
      }

      var client = AltiumApi.GlobalVars.Client;
      var summary = new ComponentImporter(settings).Import(window.Selections);
      AddedThisSession.UnionWith(summary.AddedLibReferences);
      var outcome = SchematicSwapper.Apply(settings, project.ProjectPath, window.Swaps, summary.LibReferences);
      if (outcome.ChangedSheets.Count > 0) {
        client.ShowDocument(client.GetDocumentByPath(outcome.ChangedSheets[0]));
      }

      var text = new StringBuilder();
      if (outcome.Done.Count > 0) {
        text.AppendLine("Replaced:");
        outcome.Done.ForEach(d => text.AppendLine("  • " + d));
        text.AppendLine();
        text.AppendLine($"Changed sheets (not saved): {string.Join(", ", outcome.ChangedSheets.Select(System.IO.Path.GetFileName))}. " +
                        "Check them; to undo, close them without saving. To keep the change: save them, then close " +
                        "and reopen them (Altium only reads the new part numbers again then), and only then run " +
                        "Design » Update PCB and the project check. Until they are reopened the check refuses to export.");
        text.AppendLine();
      }
      if (outcome.Refused.Count > 0) {
        text.AppendLine("Not replaced:");
        outcome.Refused.ForEach(d => text.AppendLine("  • " + d));
        text.AppendLine();
      }
      if (summary.Failed.Count > 0) {
        text.AppendLine("Could not add to the library:");
        summary.Failed.ForEach(f => text.AppendLine("  • " + f));
      }
      ShowMessage(text.ToString().TrimEnd(),
                  outcome.Refused.Count > 0 || summary.Failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private void ApplyTemplates(IServerDocumentView context, ref string parameters) {
      Migrate(Settings.Reload());
      var result = new ComponentImporter(Settings.Current).ReapplyTemplates();
      var text = new StringBuilder();
      if (result.Failed.Count > 0) {
        text.AppendLine("The library was NOT saved: these parts failed the pin check after re-applying. " +
                        $"Close {Settings.Current.SchLibName} without saving to keep the copy on disk:");
        result.Failed.ForEach(f => text.AppendLine("  • " + f));
        text.AppendLine();
      } else if (result.Updated > 0) {
        text.AppendLine($"Updated and verified {result.Updated} part{(result.Updated == 1 ? "" : "s")} from the _TEMPLATE_ symbols.");
      } else {
        text.AppendLine("No parts use a symbol template yet. Edit the _TEMPLATE_ symbols in the library; parts " +
                        "you import afterwards will use them.");
      }
      if (result.Skipped.Count > 0) {
        text.AppendLine();
        text.AppendLine("Not updated:");
        result.Skipped.ForEach(f => text.AppendLine("  • " + f));
      }
      ShowMessage(text.ToString().TrimEnd(),
                  result.Failed.Count > 0 ? MessageBoxIcon.Error : MessageBoxIcon.Information);
    }

    /// <summary>
    /// Places the part on the cursor, as the Place button of the SCH Library panel does. With
    /// PlacementMode "Click" it asks for a location instead.
    /// </summary>
    private static void PlaceComponent(Settings settings, string libReference) {
      if (string.Equals(settings.PlacementMode?.Trim(), "Click", StringComparison.OrdinalIgnoreCase)) {
        PlaceByClick(settings, libReference);
        return;
      }
      if (AddedThisSession.Contains(libReference)) {
        // Altium's place commands cannot see a part added in this session (tested: the integrated
        // library command, SCH:PlaceComponentFromLibraryEditor and SCH:PlacePartFromLibraryEditor
        // all do nothing). The SCH Library panel's Place button works, but a plugin cannot press it.
        Log.Info($"{libReference} was added in this Altium session, which Altium's place commands cannot see yet: " +
                 "asking for a location instead (or use Place in the SCH Library panel).");
        PlaceByClick(settings, libReference);
        return;
      }
      string parameters = $"LibReference={libReference}|Library={settings.SchLibPath}|Orientation=0";
      // Start Altium's own placement just after this command has returned, so it runs in the
      // sheet's normal interactive state.
      var timer = new System.Windows.Forms.Timer { Interval = 250 };
      timer.Tick += (s, e) => {
        timer.Stop();
        timer.Dispose();
        try {
          string p = parameters;
          var view = AltiumApi.GlobalVars.Client.GetCurrentView();
          Log.Info($"Placing {libReference} on the cursor in '{view?.GetOwnerDocument()?.GetFileName() ?? "(no view)"}'.");
          DXP.Utils.MessageRouterSendCommandToModule("IntegratedLibrary:PlaceLibraryComponent", ref p, view);
        } catch (Exception ex) {
          Log.Warn($"Placing {libReference} on the cursor failed ({ex.Message}); asking for a location instead.");
          PlaceByClick(settings, libReference);
        }
      };
      timer.Start();
    }

    private static void PlaceByClick(Settings settings, string libReference) {
      var sheet = AltiumApi.GlobalVars.SCHServer.GetCurrentSchDocument();
      var component = AltiumApi.GlobalVars.SCHServer.LoadComponentFromLibrary(libReference, settings.SchLibPath);
      if (sheet == null || component == null) {
        return;
      }
      var location = new DXP.Point();
      if (!sheet.ChooseLocationInteractively(ref location, $"Click to place {libReference}")) {
        return;
      }
      // The library link, as Altium's own place command sets it: Replace and Update From Libraries need it.
      component.SetState_SourceLibraryName(System.IO.Path.GetFileName(settings.SchLibPath));
      component.SetState_LibraryPath(settings.SchLibPath);
      component.MoveToXY(location.X, location.Y);
      component.SetState_Orientation(TRotationBy90.eRotate0);
      // Pre/PostProcess and the registration message tell Altium's compiler, annotation and undo
      // about the new part; without them it is only drawn until the sheet is opened again.
      var processControl = AltiumApi.GlobalVars.Client.GetProcessControl();
      processControl?.PreProcess(sheet, "");
      try {
        sheet.RegisterSchObjectInContainer(component);
        AltiumApi.GlobalVars.SCHServer.GetState_RobotManager()?.SendMessage(
            sheet, null, (ushort)SCHConstant.SCHMPrimitiveRegistration, component);
      } finally {
        processControl?.PostProcess(sheet, "");
      }
      Log.Info($"Placed {libReference} by a click in '{sheet.GetState_DocumentName()}'.");
      sheet.GraphicallyInvalidate();
    }

    private static void CloseLibraries(Settings settings) {
      var client = AltiumApi.GlobalVars.Client;
      foreach (var (kind, path) in new[] { ("PcbLib", settings.PcbLibPath), ("SchLib", settings.SchLibPath) }) {
        var document = client.OpenDocument(kind, path);
        if (document != null) {
          client.CloseDocument(document);
        }
      }
    }

    private static void ReportProblems(ImportSummary summary) {
      var text = new StringBuilder();
      if (summary.Failed.Count > 0) {
        text.AppendLine("These parts could not be added:");
        summary.Failed.ForEach(f => text.AppendLine("  • " + f));
        text.AppendLine();
      }
      if (summary.AlreadyInLibrary.Count > 0) {
        text.AppendLine("Already in the library (not added again):");
        summary.AlreadyInLibrary.ForEach(f => text.AppendLine("  • " + f));
        text.AppendLine();
      }
      if (summary.TemplateSkipped.Count > 0) {
        text.AppendLine("Kept the EasyEDA symbol instead of your template, because the pins could not be " +
                        "matched safely:");
        summary.TemplateSkipped.ForEach(f => text.AppendLine("  • " + f));
        text.AppendLine();
      }
      if (summary.Notes.Count > 0) {
        text.AppendLine("Notes:");
        summary.Notes.ForEach(f => text.AppendLine("  • " + f));
        text.AppendLine();
      }
      if (ImportLog.ErrorCount > 0) {
        text.AppendLine($"{ImportLog.ErrorCount} footprint drawing or 3D model item(s) could not be imported. " +
                        "Details: " + ImportLog.LogPath);
      }
      if (text.Length > 0) {
        ShowMessage(text.ToString().TrimEnd(),
                    summary.Failed.Count > 0 || ImportLog.ErrorCount > 0 ? MessageBoxIcon.Warning
                                                                        : MessageBoxIcon.Information);
      }
    }

    private static void ShowMessage(string text, MessageBoxIcon icon) =>
        MessageBox.Show(text, PluginInfo.DisplayName, MessageBoxButtons.OK, icon);
  }
}
