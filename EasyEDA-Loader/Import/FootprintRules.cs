using System.Collections.Generic;
using System.Linq;

namespace EasyEDA_Loader {
  /// <summary>Which EasyEDA pads the plugin can draw exactly. Pure logic, unit tested.</summary>
  public static class FootprintRules {
    private static readonly HashSet<string> PadShapes = new HashSet<string> { "RECT", "OVAL", "ELLIPSE" };
    private static readonly HashSet<string> CopperLayers = new HashSet<string> { "TopLayer", "BottomLayer", "Multi-Layer" };

    /// <summary>The first pad the plugin cannot create exactly, described for the user, or null.</summary>
    public static string UnsupportedPad(FootprintData footprint) {
      foreach (var pad in Pads(footprint)) {
        if (!PadShapes.Contains(pad.Shape ?? "")) {
          return $"pad {pad.Number} has a {pad.Shape?.ToLowerInvariant() ?? "unknown"} shape, which the plugin cannot draw";
        }
        // Altium has no elliptical pad: a "round" pad with unequal sides is an obround, which is
        // larger than the ellipse at its corners and could reach a neighbouring pad.
        if (pad.Shape == "ELLIPSE" && System.Math.Abs(pad.Width - pad.Height) > 1e-6) {
          return $"pad {pad.Number} is an ellipse, which Altium cannot draw exactly";
        }
        string layer = footprint.Layers?.GetLayer(pad.Layer ?? "")?.Name;
        if (layer == null || !CopperLayers.Contains(layer)) {
          return $"pad {pad.Number} is on layer '{layer ?? pad.Layer}', not a copper layer";
        }
      }
      return null;
    }


    private static IEnumerable<EeFootprintPad> Pads(FootprintData footprint) =>
        footprint?.Shapes?.OfType<EeFootprintPad>() ?? Enumerable.Empty<EeFootprintPad>();
  }
}
