using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace JLCeebs {
  /// <summary>
  /// User settings, stored as JSON next to the libraries
  /// (Documents\JLCeebs\settings.json by default). Missing or invalid files fall back to
  /// defaults, and a default file is written the first time so it is easy to find and edit.
  /// </summary>
  public sealed class Settings {
    private const string FileName = "settings.json";

    /// <summary>Folder that holds the schematic and PCB libraries.</summary>
    public string LibraryFolder { get; set; }

    /// <summary>Schematic library file name.</summary>
    public string SchLibName { get; set; } = PluginInfo.SchLibName;

    /// <summary>PCB library file name.</summary>
    public string PcbLibName { get; set; } = PluginInfo.PcbLibName;

    /// <summary>Use the _TEMPLATE_ symbols for passives, diodes and LEDs.</summary>
    public bool UseSymbolTemplates { get; set; } = true;

    /// <summary>Remembered dialog option: close the libraries after adding parts.</summary>
    public bool CloseDocumentsAfterAdding { get; set; }

    /// <summary>Remembered dialog option: place the last added part in the open schematic.</summary>
    public bool PlaceInSchematic { get; set; } = true;

    /// <summary>
    /// How parts are placed: "Cursor" attaches the part to the cursor exactly like the Place
    /// button in the SCH Library panel; "Click" asks for a location.
    /// </summary>
    public string PlacementMode { get; set; } = "Cursor";

    /// <summary>
    /// Draw EasyEDA polygon pads (a round pad inside a copper area of the exact outline, with
    /// matching mask and paste openings). Off: parts with polygon pads are refused.
    /// </summary>
    public bool PolygonPads { get; set; }

    /// <summary>
    /// Draw a dual MOSFET as ONE symbol (both channels side by side, pins G1/D1/S1/G2/D2/S2)
    /// instead of parts A and B. Off: the older two-part symbol.
    /// </summary>
    public bool SingleSymbolDuals { get; set; } = true;

    /// <summary>JLCPCB's feeder-loading fee per Extended part, in USD (Economic assembly).</summary>
    public double ExtendedPartFee { get; set; } = 3.0;

    /// <summary>
    /// Least stock a Basic replacement must have (it also needs ten times the order quantity).
    /// </summary>
    public int MinReplacementStock { get; set; } = PassiveSwap.MinReplacementStock;

    /// <summary>Boards the project check prices by default.</summary>
    public int DefaultBoards { get; set; } = 5;

    /// <summary>The search window's filter choices, kept between openings (filter name → values).</summary>
    public Dictionary<string, List<string>> SearchFilters { get; set; } = new Dictionary<string, List<string>>();

    /// <summary>
    /// Other schematic libraries whose passives the project check may replace (full paths). Not set:
    /// the original EasyEDA Loader's library, Documents\AltiumEE\EasyEDA.schlib. Parts placed from
    /// these must still pass <see cref="ForeignPartRule"/>.
    /// </summary>
    public List<string> ReplaceableLibraries { get; set; }

    [JsonIgnore]
    public IReadOnlyList<string> ReplaceableLibraryPaths =>
        ReplaceableLibraries ?? new List<string> {
          Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AltiumEE", "EasyEDA.schlib"),
        };

    /// <summary>The library a placed part may be replaced from: the plugin's own or a listed one.</summary>
    public bool IsReplaceableSource(string sourceLibraryName) {
      string name = Path.GetFileName(sourceLibraryName ?? "");
      return name.Length > 0 &&
             (IsOwnSchLib(name) ||
              ReplaceableLibraryPaths.Any(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Whether a placed part came from the plugin's schematic library: its current name, or the
    /// earlier name (EasyEDAPlus.SchLib), which the migration renamed without changing any part.
    /// </summary>
    public bool IsOwnSchLib(string sourceLibraryName) {
      string name = Path.GetFileName(sourceLibraryName ?? "");
      return name.Length > 0 &&
             (string.Equals(name, SchLibName, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(name, PluginInfo.LegacySchLibName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The same for a footprint's library (current name or EasyEDAPlus.PcbLib).</summary>
    public bool IsOwnPcbLib(string sourceLibraryName) {
      string name = Path.GetFileName(sourceLibraryName ?? "");
      return name.Length > 0 &&
             (string.Equals(name, PcbLibName, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(name, PluginInfo.LegacyPcbLibName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the search window was maximized when last closed.</summary>
    public bool WindowMaximized { get; set; }

    [JsonIgnore]
    public string SchLibPath => Path.Combine(LibraryFolder, SchLibName);

    [JsonIgnore]
    public string PcbLibPath => Path.Combine(LibraryFolder, PcbLibName);

    /// <summary>Rotation and offset fixes for the pick-and-place file (kicad-jlcpcb-tools format).</summary>
    [JsonIgnore]
    public string RotationRulesPath => Path.Combine(LibraryFolder, "jlc-rotations.csv");

    [JsonIgnore]
    public string LogPath => Path.Combine(LibraryFolder, "import-errors.log");

    private static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                     PluginInfo.DefaultFolderName);

    private static string SettingsPath => Path.Combine(DefaultFolder, FileName);

    private static Settings _current;

    /// <summary>The current settings, loaded on first use.</summary>
    public static Settings Current => _current ??= Load();

    /// <summary>Re-reads the settings file so edits apply without restarting Altium.</summary>
    public static Settings Reload() => _current = Load();

    /// <summary>Loads the settings file, creating it with defaults when it does not exist.</summary>
    public static Settings Load() {
      // Before anything creates Documents\JLCeebs: move an earlier Documents\AltiumEEPlus over.
      LibraryMigration.CopyFiles(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
      Settings settings = null;
      try {
        if (File.Exists(SettingsPath)) {
          settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath));
        }
      } catch (Exception ex) {
        Log.Warn($"Could not read {SettingsPath}, using defaults: {ex.Message}");
      }

      settings ??= new Settings();
      if (string.IsNullOrWhiteSpace(settings.LibraryFolder)) {
        settings.LibraryFolder = DefaultFolder;
      }
      Directory.CreateDirectory(settings.LibraryFolder);
      if (!File.Exists(SettingsPath)) {
        settings.Save();
      }
      return settings;
    }

    /// <summary>Writes the settings file. Failures are logged, never thrown.</summary>
    public void Save() {
      try {
        Directory.CreateDirectory(DefaultFolder);
        File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(this, Formatting.Indented));
      } catch (Exception ex) {
        Log.Warn($"Could not save {SettingsPath}: {ex.Message}");
      }
    }
  }
}
