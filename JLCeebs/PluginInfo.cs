namespace JLCeebs {
  /// <summary>
  /// Identity of this plugin. These values differ from the original EasyEDA Loader so that both
  /// plugins can be installed in Altium Designer at the same time.
  /// </summary>
  public static class PluginInfo {
    // The plugin was called EasyEDA Loader+ (server "EasyEDA-Loader-Plus"); the installer replaces
    // that copy. The library folder and file names are unchanged, because parts already placed in
    // designs refer to them.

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
    public const string DefaultFolderName = "AltiumEEPlus";
  }
}
