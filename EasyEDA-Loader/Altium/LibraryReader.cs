using System;
using System.Collections.Generic;
using System.IO;
using DXP;
using SCH;

namespace EasyEDA_Loader {
  /// <summary>Reads the parts in the plugin's schematic library for the My Library tab.</summary>
  public static class LibraryReader {
    public static List<LibraryEntry> Read(Settings settings) {
      var entries = new List<LibraryEntry>();
      if (!File.Exists(settings.SchLibPath)) {
        return entries;
      }
      var server = AltiumApi.GlobalVars.SCHServer;
      if (server.GetSchDocumentByPath(settings.SchLibPath) is not ISch_Lib lib) {
        AltiumApi.GlobalVars.Client.OpenDocument("SchLib", settings.SchLibPath);
        lib = server.GetSchDocumentByPath(settings.SchLibPath) as ISch_Lib;
      }
      if (lib == null) {
        throw new InvalidOperationException($"Could not open {settings.SchLibName}.");
      }
      foreach (var component in ComponentImporter.LibraryComponents(lib)) {
        string name = component.GetState_LibReference();
        if (string.IsNullOrEmpty(name) || name.StartsWith("_TEMPLATE_", StringComparison.Ordinal) || name == "Component_1") {
          continue;
        }
        string Parameter(string n) => component.GetState_SchParameterByName(n)?.GetState_Text()?.Trim();
        entries.Add(new LibraryEntry {
          Name = name,
          Description = component.GetState_ComponentDescription(),
          Comment = component.GetState_SchComment()?.GetState_Text(),
          Lcsc = Parameter("LCSC Part #"),
          Mpn = Parameter("Manufacturer Part Number"),
          Manufacturer = Parameter("Manufacturer"),
          PartClass = Parameter("JLCPCB Part Class"),
          Footprint = PadMapping.FootprintModel(component)?.GetState_ModelName(),
        });
      }
      return entries;
    }
  }
}
