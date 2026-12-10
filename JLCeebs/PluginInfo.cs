namespace JLCeebs {
  /// <summary>
  /// Identity of this plugin. These values differ from the original EasyEDA Loader so that both
  /// plugins can be installed in Altium Designer at the same time.
  /// </summary>
  public static class PluginInfo {
    // An earlier version used other names (server "EasyEDA-Loader-Plus", folder AltiumEEPlus,
    // libraries EasyEDAPlus.SchLib/.PcbLib, parameters "EEL+ ..."). The installer replaces that
    // plugin, LibraryMigration moves the folder and libraries over, and the Legacy names below are
    // still recognised on parts and footprints already placed in designs.

    /// <summary>Server name; must match EditorName in the .Ins file.</summary>
    public const string ServerName = "JLCeebs";

    /// <summary>Name shown in menus and dialog titles.</summary>
    public const string DisplayName = "JLCeebs";

    /// <summary>Command that opens the part search dialog.</summary>
    public const string RunCommand = "JLCeebsRun";

    /// <summary>Command that re-applies the symbol templates to every templated part.</summary>
    public const string ApplyTemplatesCommand = "JLCeebsApplyTemplates";

    /// <summary>Command that checks the open project against JLCPCB.</summary>
    public const string CheckProjectCommand = "JLCeebsCheckProject";

    /// <summary>Default folder (under Documents) holding the libraries and settings.</summary>
    public const string DefaultFolderName = "JLCeebs";

    /// <summary>The plugin's own schematic and footprint libraries.</summary>
    public const string SchLibName = "JLCeebs.SchLib";
    public const string PcbLibName = "JLCeebs.PcbLib";

    /// <summary>Earlier names: still recognised on placed parts and footprints, and migrated.</summary>
    public const string LegacyFolderName = "AltiumEEPlus";
    public const string LegacySchLibName = "EasyEDAPlus.SchLib";
    public const string LegacyPcbLibName = "EasyEDAPlus.PcbLib";
  }
}
