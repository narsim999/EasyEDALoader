using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyEDA_Loader {
  /// <summary>Symbol pins and footprint pads that do not meet. Pure logic, unit tested.</summary>
  public static class PinPadMatch {
    /// <summary>
    /// Symbol pin numbers with no footprint pad of that number. Such a pin would connect to nothing
    /// on the PCB, so a part with any is refused.
    /// </summary>
    public static List<string> PinsWithoutPad(IReadOnlyList<SymbolData> parts, FootprintData footprint) {
      var pads = Pads(footprint);
      if (pads == null) {
        return new List<string>();
      }
      return SymbolParts.AllPins(parts).Select(p => p.number).Distinct(StringComparer.Ordinal)
          .Where(n => !pads.Contains(n)).OrderBy(n => n, PinAssignment.PadOrder.Instance).ToList();
    }

    /// <summary>Footprint pads no symbol pin connects to (often a thermal pad EasyEDA leaves unconnected).</summary>
    public static List<string> PadsWithoutPin(IReadOnlyList<SymbolData> parts, FootprintData footprint) {
      var pads = Pads(footprint);
      if (pads == null) {
        return new List<string>();
      }
      var pins = SymbolParts.AllPins(parts).Select(p => p.number).ToHashSet(StringComparer.Ordinal);
      return pads.Where(n => !pins.Contains(n)).OrderBy(n => n, PinAssignment.PadOrder.Instance).ToList();
    }

    private static HashSet<string> Pads(FootprintData footprint) {
      var pads = footprint?.Shapes?.OfType<EeFootprintPad>()
          .Select(p => p.Number?.Trim()).Where(n => !string.IsNullOrEmpty(n))
          .ToHashSet(StringComparer.Ordinal);
      return pads == null || pads.Count == 0 ? null : pads;
    }
  }
}
