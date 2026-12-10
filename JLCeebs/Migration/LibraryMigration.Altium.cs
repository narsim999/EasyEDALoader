using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DXP;
using PCB;
using SCH;
using TObjectId = SCH.TObjectId;
using TObjectSet = SCH.TObjectSet;

namespace JLCeebs {
  public static partial class LibraryMigration {
    /// <summary>
    /// Step 2, in Altium, the first time a JLCeebs command runs after step 1. In the copied
    /// JLCeebs.SchLib every footprint link that points at the old EasyEDAPlus.PcbLib is pointed at
    /// the copied JLCeebs.PcbLib, and the "EEL+ Template" / "EEL+ Pin Map" parameters are renamed
    /// to "JLCeebs Template" / "JLCeebs Pin Map". Before saving, every part is checked: same pins,
    /// same footprint names, same parameter values, every footprint present in JLCeebs.PcbLib, no
    /// link to the old library left. After saving, the file itself is searched for the old path
    /// and names. If anything does not check out, the copy is not saved (or not used) and JLCeebs
    /// goes back to the old folder, unchanged. Returns a message for the user, or null.
    /// </summary>
    public static string FinishInAltium(Settings settings) {
      string pendingPath = Path.Combine(settings.LibraryFolder ?? "", PendingFileName);
      if (!File.Exists(pendingPath)) {
        return null;
      }
      Pending pending;
      try {
        pending = JsonConvert.DeserializeObject<Pending>(File.ReadAllText(pendingPath));
      } catch (Exception ex) {
        return GoBack(settings, pendingPath, null, $"its notes could not be read ({ex.Message})");
      }
      if (pending == null || !SamePath(pending.NewSchLib, settings.SchLibPath) || !SamePath(pending.NewPcbLib, settings.PcbLibPath)) {
        return GoBack(settings, pendingPath, pending, "the settings do not name the copied libraries");
      }

      var client = AltiumApi.GlobalVars.Client;
      DXP.IServerDocument schDocument = null;
      try {
        var pcbDocument = client.OpenDocument("PcbLib", pending.NewPcbLib);
        var pcbLib = AltiumApi.GlobalVars.PCBServer.GetPCBLibraryByPath(pending.NewPcbLib);
        schDocument = client.OpenDocument("SchLib", pending.NewSchLib);
        var schLib = AltiumApi.GlobalVars.SCHServer.GetSchDocumentByPath(pending.NewSchLib) as ISch_Lib;
        if (pcbDocument == null || pcbLib == null || schDocument == null || schLib == null) {
          return GoBack(settings, pendingPath, pending, "the copied libraries could not be opened");
        }

        var parts = LibraryParts(schLib);
        var before = parts.ToDictionary(c => c.GetState_LibReference(), Snapshot, StringComparer.Ordinal);
        int links = 0;
        foreach (var part in parts) {
          links += Relink(part, pending);
          RenameParameter(part, SymbolTemplates.LegacyTemplateParameter, SymbolTemplates.TemplateParameter);
          RenameParameter(part, SymbolTemplates.LegacyPinMapParameter, SymbolTemplates.PinMapParameter);
        }

        string problem = Check(schLib, pcbLib, pending, before);
        if (problem != null) {
          schDocument.SetModified(false);
          client.CloseDocument(schDocument);
          return GoBack(settings, pendingPath, pending, problem);
        }
        schDocument.DoFileSave("SchLib");

        problem = CheckFile(pending, links);
        if (problem != null) {
          return GoBack(settings, pendingPath, pending, problem);
        }

        // Altium's installed libraries: the copies instead of the old files.
        var manager = EDP.Utils.LoadIntegratedLibraryManager();
        foreach (string old in new[] { pending.OldSchLib, pending.OldPcbLib }) {
          try {
            manager?.UninstallLibrary(old);
          } catch (Exception ex) {
            Log.Warn($"Could not remove {old} from Altium's installed libraries: {ex.Message}");
          }
        }
        File.Delete(pendingPath);
        Log.Info($"Library migration finished: {parts.Count} parts, {links} footprint links now point at {pending.NewPcbLib}.");
        return $"JLCeebs now keeps its libraries in {Path.GetDirectoryName(pending.NewSchLib)} as " +
               $"{PluginInfo.SchLibName} and {PluginInfo.PcbLibName} ({parts.Count} parts, checked).\n\n" +
               $"The old folder {pending.OldFolder} was not changed. Parts already placed in your designs still " +
               "point at it; once they have been updated (Tools » Update From Libraries, or placed again) it can be deleted.";
      } catch (Exception ex) {
        if (schDocument != null && File.Exists(pendingPath)) {
          try {
            schDocument.SetModified(false);
            client.CloseDocument(schDocument);
          } catch (Exception) {
            // already reported below
          }
        }
        return GoBack(settings, pendingPath, pending, ex.Message);
      }
    }

    /// <summary>Points the footprint links that name the old footprint library at the copy.</summary>
    private static int Relink(ISch_Component part, Pending pending) {
      int changed = 0;
      foreach (var model in Implementations(part)) {
        int count = model.GetState_DatafileLinkCount();
        var linksOf = Enumerable.Range(0, count).Select(i => model.GetState_SchDatafileLink(i))
                                .Where(l => l != null)
                                .Select(l => (Entity: l.GetState_EntityName(), Location: l.GetState_Location(), Kind: l.GetState_FileKind()))
                                .ToList();
        if (linksOf.Count != count || !linksOf.Any(l => IsOldPcbLibLink(l.Location, pending))) {
          continue;
        }
        model.ClearAllDatafileLinks();
        foreach (var link in linksOf) {
          string location = !IsOldPcbLibLink(link.Location, pending) ? link.Location
                          : link.Location.IndexOfAny(new[] { '\\', '/' }) < 0 ? PluginInfo.PcbLibName
                          : pending.NewPcbLib;
          model.AddDataFileLink(link.Entity, location, link.Kind);
          changed += location == link.Location ? 0 : 1;
        }
      }
      return changed;
    }

    private static void RenameParameter(ISch_Component part, string from, string to) {
      var legacy = part.GetState_SchParameterByName(from);
      if (legacy == null) {
        return;
      }
      var current = part.GetState_SchParameterByName(to);
      if (current == null) {
        legacy.SetState_Name(to);
      } else if (string.Equals(current.GetState_Text()?.Trim(), legacy.GetState_Text()?.Trim(), StringComparison.Ordinal)) {
        part.RemoveSchObject(legacy);
      }
      // Different values under both names: left alone, and Check refuses the migration.
    }

    /// <summary>What must not change: pins, footprint names, parameter values (by their new names).</summary>
    private static string Snapshot(ISch_Component part) {
      var text = new StringBuilder();
      foreach (var pin in SymbolTemplates.Children<ISch_Pin>(part, TObjectId.ePin)
                                         .Select(p => $"pin {p.GetState_OwnerPartId()}:{p.GetState_Designator()}:{p.GetState_Name()}")
                                         .OrderBy(s => s, StringComparer.Ordinal)) {
        text.AppendLine(pin);
      }
      foreach (var model in Implementations(part).Select(m => $"model {m.GetState_ModelType()}:{m.GetState_ModelName()}:{m.GetState_MapAsString()}")
                                                  .OrderBy(s => s, StringComparer.Ordinal)) {
        text.AppendLine(model);
      }
      foreach (var (name, value) in Parameters(part).Select(p => (Name: NewName(p.Name), p.Value))
                                                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)) {
        text.AppendLine($"param {name}={value}");
      }
      return text.ToString();
    }

    private static string NewName(string name) =>
        string.Equals(name, SymbolTemplates.LegacyTemplateParameter, StringComparison.OrdinalIgnoreCase) ? SymbolTemplates.TemplateParameter
        : string.Equals(name, SymbolTemplates.LegacyPinMapParameter, StringComparison.OrdinalIgnoreCase) ? SymbolTemplates.PinMapParameter
        : name;

    private static string Check(ISch_Lib schLib, IPCB_Library pcbLib, Pending pending, Dictionary<string, string> before) {
      var parts = LibraryParts(schLib);
      if (parts.Count != before.Count) {
        return $"the library has {parts.Count} parts after the change, {before.Count} before";
      }
      foreach (var part in parts) {
        string name = part.GetState_LibReference();
        if (!before.TryGetValue(name, out string was) || Snapshot(part) != was) {
          return $"{name} changed in more than its footprint link and parameter names";
        }
        foreach (string legacy in new[] { SymbolTemplates.LegacyTemplateParameter, SymbolTemplates.LegacyPinMapParameter }) {
          if (part.GetState_SchParameterByName(legacy) != null) {
            return $"{name} still has the parameter {legacy}";
          }
        }
        foreach (var model in Implementations(part)) {
          for (int i = 0; i < model.GetState_DatafileLinkCount(); ++i) {
            var link = model.GetState_SchDatafileLink(i);
            string location = link?.GetState_Location();
            if (IsOldPcbLibLink(location, pending)) {
              return $"{name} still links to {location}";
            }
            if (string.Equals(model.GetState_ModelType(), "PCBLIB", StringComparison.OrdinalIgnoreCase) &&
                (SamePath(location ?? "", pending.NewPcbLib) || string.Equals(location, PluginInfo.PcbLibName, StringComparison.OrdinalIgnoreCase)) &&
                pcbLib.GetComponentByName(link.GetState_EntityName()) == null) {
              return $"{name}: footprint {link.GetState_EntityName()} is not in {PluginInfo.PcbLibName}";
            }
          }
        }
      }
      return null;
    }

    /// <summary>The saved file itself must not mention the old footprint library or parameter names.</summary>
    private static string CheckFile(Pending pending, int links) {
      string text = Encoding.GetEncoding("ISO-8859-1").GetString(File.ReadAllBytes(pending.NewSchLib));
      if (text.IndexOf(pending.OldPcbLib, StringComparison.OrdinalIgnoreCase) >= 0 ||
          text.IndexOf("=" + PluginInfo.LegacyPcbLibName, StringComparison.OrdinalIgnoreCase) >= 0) {
        return "the saved library still links to the old footprint library";
      }
      if (text.IndexOf("EEL+ ", StringComparison.OrdinalIgnoreCase) >= 0) {
        return "the saved library still has EEL+ parameters";
      }
      if (links > 0 && text.IndexOf(pending.NewPcbLib, StringComparison.OrdinalIgnoreCase) < 0 &&
          text.IndexOf("=" + PluginInfo.PcbLibName, StringComparison.OrdinalIgnoreCase) < 0) {
        return "the saved library does not link to the new footprint library";
      }
      return null;
    }

    /// <summary>
    /// The copy is not used: JLCeebs keeps the old folder and library names, exactly as before.
    /// The copied folder stays for inspection; the next attempt starts from a fresh copy.
    /// </summary>
    private static string GoBack(Settings settings, string pendingPath, Pending pending, string reason) {
      Log.Warn($"Library migration not finished: {reason}. JLCeebs keeps using the old library folder.");
      try {
        string settingsFile = Path.Combine(Path.GetDirectoryName(pendingPath), SettingsFileName);
        var json = File.Exists(settingsFile) ? JObject.Parse(File.ReadAllText(settingsFile)) : new JObject();
        json["LibraryFolder"] = pending?.OldFolder ??
                                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), PluginInfo.LegacyFolderName);
        json["SchLibName"] = PluginInfo.LegacySchLibName;
        json["PcbLibName"] = PluginInfo.LegacyPcbLibName;
        File.WriteAllText(settingsFile, json.ToString(Formatting.Indented));
        File.Delete(pendingPath);
        Settings.Reload();
      } catch (Exception ex) {
        Log.Warn($"Could not point the settings back at the old folder: {ex.Message}");
      }
      return $"JLCeebs could not move its libraries to the new names ({reason}), so it keeps using " +
             $"{pending?.OldFolder ?? PluginInfo.LegacyFolderName} as before. Nothing in that folder was changed.";
    }

    private static List<ISch_Component> LibraryParts(ISch_Lib lib) {
      var list = new List<ISch_Component>();
      var iterator = lib.SchLibIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(new[] { TObjectId.eSchComponent }));
        for (var obj = iterator.FirstSchObject(); obj != null; obj = iterator.NextSchObject()) {
          if (obj.GetState_ObjectId() == TObjectId.eSchComponent) {
            list.Add((ISch_Component)obj);
          }
        }
      } finally {
        lib.SchIterator_Destroy(ref iterator);
      }
      return list;
    }

    private static List<ISch_Implementation> Implementations(ISch_Component part) {
      var list = new List<ISch_Implementation>();
      var iterator = part.SchIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(new[] { TObjectId.eImplementation }));
        for (var obj = iterator.FirstSchObject(); obj != null; obj = iterator.NextSchObject()) {
          if (obj.GetState_ObjectId() == TObjectId.eImplementation) {
            list.Add((ISch_Implementation)obj);
          }
        }
      } finally {
        part.SchIterator_Destroy(ref iterator);
      }
      return list;
    }

    private static List<(string Name, string Value)> Parameters(ISch_Component part) {
      var list = new List<(string, string)>();
      var iterator = part.SchIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(new[] { TObjectId.eParameter }));
        for (var obj = iterator.FirstSchObject(); obj != null; obj = iterator.NextSchObject()) {
          if (obj.GetState_ObjectId() == TObjectId.eParameter) {
            var p = (ISch_Parameter)obj;
            list.Add((p.GetState_Name() ?? "", p.GetState_Text() ?? ""));
          }
        }
      } finally {
        part.SchIterator_Destroy(ref iterator);
      }
      return list;
    }
  }
}
