using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace JLCeebs {
  /// <summary>
  /// Moves an earlier installation's folder (Documents\AltiumEEPlus, libraries EasyEDAPlus.SchLib and
  /// EasyEDAPlus.PcbLib, parameters "EEL+ ...") to the JLCeebs names. Nothing in the old folder is
  /// changed or deleted: parts already placed in designs keep pointing at it until they are updated.
  ///
  /// Step 1 (this file, plain file copying, unit tested) runs before the settings are read: the
  /// files are copied to a temporary folder, the libraries renamed, settings.json rewritten, then
  /// everything is moved into Documents\JLCeebs with settings.json last, so a step that fails part
  /// way is simply done again. Step 2 (<see cref="FinishInAltium"/>) points every footprint link of
  /// the copied schematic library at the copied footprint library and renames the parameters,
  /// checks the result, and only then saves.
  /// </summary>
  public static partial class LibraryMigration {
    public const string PendingFileName = "migration-pending.json";
    private const string SettingsFileName = "settings.json";
    private const string LogFileName = "import-errors.log";

    /// <summary>What step 2 has to do, written by step 1 next to the copied libraries.</summary>
    public sealed class Pending {
      public string OldFolder { get; set; }
      public string OldSchLib { get; set; }
      public string NewSchLib { get; set; }
      public string OldPcbLib { get; set; }
      public string NewPcbLib { get; set; }
    }

    public sealed class FileResult {
      public bool Migrated { get; set; }
      public List<string> Messages { get; } = new List<string>();
      public List<string> LeftBehind { get; } = new List<string>();
    }

    /// <summary>
    /// Step 1. <paramref name="documents"/> is the Documents folder. Does nothing when there is no
    /// old folder or when Documents\JLCeebs already has its settings file.
    /// </summary>
    public static FileResult CopyFiles(string documents) {
      var result = new FileResult();
      try {
        CopyFilesCore(documents, result);
      } catch (Exception ex) {
        result.Migrated = false;
        result.Messages.Add($"WARNING Could not move the library folder: {ex.Message}");
      }
      foreach (string message in result.Messages) {
        if (message.StartsWith("WARNING ", StringComparison.Ordinal)) {
          Log.Warn(message.Substring(8));
        } else {
          Log.Info(message);
        }
      }
      return result;
    }

    private static void CopyFilesCore(string documents, FileResult result) {
      string oldDir = Path.Combine(documents, PluginInfo.LegacyFolderName);
      string newDir = Path.Combine(documents, PluginInfo.DefaultFolderName);
      if (!Directory.Exists(oldDir) || File.Exists(Path.Combine(newDir, SettingsFileName))) {
        return;
      }

      // The old settings decide what is moved: libraries kept elsewhere, or under other names,
      // stay where they are.
      JObject settings = null;
      string oldSettings = Path.Combine(oldDir, SettingsFileName);
      if (File.Exists(oldSettings)) {
        try {
          settings = JObject.Parse(File.ReadAllText(oldSettings));
        } catch (JsonException ex) {
          result.Messages.Add($"WARNING {oldSettings} could not be read ({ex.Message}); defaults are used.");
        }
      }
      settings ??= new JObject();
      string libraryFolder = (string)settings["LibraryFolder"];
      bool ownFolder = string.IsNullOrWhiteSpace(libraryFolder) || SamePath(libraryFolder, oldDir);
      bool renameSch = ownFolder && SameName((string)settings["SchLibName"] ?? PluginInfo.LegacySchLibName, PluginInfo.LegacySchLibName) &&
                       File.Exists(Path.Combine(oldDir, PluginInfo.LegacySchLibName));
      bool renamePcb = ownFolder && SameName((string)settings["PcbLibName"] ?? PluginInfo.LegacyPcbLibName, PluginInfo.LegacyPcbLibName) &&
                       File.Exists(Path.Combine(oldDir, PluginInfo.LegacyPcbLibName));
      if (renameSch != renamePcb) {
        // Footprint links name the footprint library; moving one library without the other would
        // leave the parts pointing at a file that is not moved with them.
        renameSch = renamePcb = false;
        result.Messages.Add("WARNING Only one of EasyEDAPlus.SchLib and EasyEDAPlus.PcbLib is in the old folder: " +
                            "the libraries are left where they are.");
      }

      string temp = newDir + ".migrating";
      if (Directory.Exists(temp)) {
        Directory.Delete(temp, true);  // a copy of ours left by an earlier attempt
      }
      Directory.CreateDirectory(temp);

      foreach (string file in Directory.GetFiles(oldDir)) {
        string name = Path.GetFileName(file);
        if (SameName(name, SettingsFileName)) {
          continue;  // written below
        }
        if (renameSch && SameName(name, PluginInfo.LegacySchLibName)) {
          File.Copy(file, Path.Combine(temp, PluginInfo.SchLibName));
        } else if (renamePcb && SameName(name, PluginInfo.LegacyPcbLibName)) {
          File.Copy(file, Path.Combine(temp, PluginInfo.PcbLibName));
        } else if (IsLeftBehind(name)) {
          result.LeftBehind.Add(name);
        } else {
          File.Copy(file, Path.Combine(temp, name));
        }
      }
      string cache = Path.Combine(oldDir, "cache");
      if (Directory.Exists(cache)) {
        CopyTree(cache, Path.Combine(temp, "cache"));
      }
      foreach (string dir in Directory.GetDirectories(oldDir)) {
        if (!SameName(Path.GetFileName(dir), "cache")) {
          result.LeftBehind.Add(Path.GetFileName(dir) + Path.DirectorySeparatorChar);
        }
      }

      if (renameSch) {
        settings["SchLibName"] = PluginInfo.SchLibName;
        settings["PcbLibName"] = PluginInfo.PcbLibName;
      }
      if (renameSch) {
        settings["LibraryFolder"] = null;  // the default: Documents\JLCeebs
      } else if (ownFolder) {
        settings["LibraryFolder"] = oldDir;  // libraries not moved: keep using them where they are
      }
      if (renameSch) {
        var pending = new Pending {
          OldFolder = oldDir,
          OldSchLib = Path.Combine(oldDir, PluginInfo.LegacySchLibName),
          NewSchLib = Path.Combine(newDir, PluginInfo.SchLibName),
          OldPcbLib = Path.Combine(oldDir, PluginInfo.LegacyPcbLibName),
          NewPcbLib = Path.Combine(newDir, PluginInfo.PcbLibName),
        };
        File.WriteAllText(Path.Combine(temp, PendingFileName), JsonConvert.SerializeObject(pending, Formatting.Indented));
      }

      // Into place, settings.json last: until it exists the copy is not finished and is redone.
      Directory.CreateDirectory(newDir);
      foreach (string file in Directory.GetFiles(temp, "*", SearchOption.AllDirectories)) {
        string relative = file.Substring(temp.Length + 1);
        string target = Path.Combine(newDir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        if (SameName(relative, LogFileName) && File.Exists(target)) {
          // Lines logged in the new folder before the move come after the old log.
          File.WriteAllText(target, File.ReadAllText(file) + File.ReadAllText(target));
        } else {
          File.Copy(file, target, true);
        }
      }
      File.WriteAllText(Path.Combine(newDir, SettingsFileName), settings.ToString(Formatting.Indented));
      Directory.Delete(temp, true);

      result.Migrated = true;
      result.Messages.Add($"Copied {oldDir} to {newDir}" +
                          (renameSch ? $" ({PluginInfo.LegacySchLibName} → {PluginInfo.SchLibName}, " +
                                       $"{PluginInfo.LegacyPcbLibName} → {PluginInfo.PcbLibName})" : "") +
                          (result.LeftBehind.Count > 0 ? $"; left in the old folder: {string.Join(", ", result.LeftBehind)}" : "") +
                          ". The old folder was not changed.");
    }

    /// <summary>
    /// Files that stay in the old folder: backups of the settings and anything else still named
    /// after the old libraries (Altium backups, say).
    /// </summary>
    private static bool IsLeftBehind(string name) =>
        name.IndexOf("EasyEDAPlus", StringComparison.OrdinalIgnoreCase) >= 0 ||
        (name.StartsWith("settings.", StringComparison.OrdinalIgnoreCase) && !SameName(name, SettingsFileName));

    private static void CopyTree(string from, string to) {
      Directory.CreateDirectory(to);
      foreach (string file in Directory.GetFiles(from)) {
        File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
      }
      foreach (string dir in Directory.GetDirectories(from)) {
        CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
      }
    }

    public static bool SamePath(string a, string b) {
      try {
        return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                             StringComparison.OrdinalIgnoreCase);
      } catch (Exception) {
        return false;
      }
    }

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a footprint link points at the old footprint library: by its full path, or (a link
    /// that names the library only) by its file name.
    /// </summary>
    public static bool IsOldPcbLibLink(string location, Pending pending) {
      if (string.IsNullOrWhiteSpace(location)) {
        return false;
      }
      if (location.IndexOfAny(new[] { '\\', '/' }) < 0) {
        return SameName(location.Trim(), PluginInfo.LegacyPcbLibName);
      }
      return SamePath(location, pending.OldPcbLib);
    }
  }
}
