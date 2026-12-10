namespace EasyEDA_Loader {
  /// <summary>
  /// Identity of this plugin. These values differ from the original EasyEDA Loader so that both
  /// plugins can be installed in Altium Designer at the same time.
  /// </summary>
  public static class PluginInfo {
    // The plugin is called JLCeebs (it was EasyEDA Loader+). The server name, command names,
    // DLL and library folder keep their original identifiers: Altium and existing designs refer
    // to them, so renaming them would break installed copies and placed parts.

    /// <summary>Server name; must match EditorName in the .Ins file.</summary>
    public const string ServerName = "EasyEDA-Loader-Plus";

    /// <summary>Name shown in menus and dialog titles.</summary>
    public const string DisplayName = "JLCeebs";

    /// <summary>Command that opens the part search dialog.</summary>
    public const string RunCommand = "EasyEDAPlusRun";

    /// <summary>Command that re-applies the symbol templates to every templated part.</summary>
    public const string ApplyTemplatesCommand = "EasyEDAPlusApplyTemplates";

    /// <summary>Command that checks the open project against JLCPCB.</summary>
    public const string CheckProjectCommand = "EasyEDAPlusCheckProject";

    /// <summary>Default folder (under Documents) holding the libraries and settings.</summary>
    public const string DefaultFolderName = "AltiumEEPlus";
  }
}
