using System;
using System.Collections.Generic;
using System.Linq;

namespace JLCeebs {
  /// <summary>
  /// When a passive placed from another library (the original EasyEDA Loader's, say) may be
  /// replaced by a part of the plugin's library. The placed symbol is kept, so only parts that
  /// cannot be connected the wrong way qualify: a single-part symbol with exactly two pins, pin
  /// 1 named "1" and pin 2 named "2", in the library it came from, on the sheet and in the new
  /// part, and a new part drawn from a non-polar two-pin template that maps pin 1 to pad 1 and pin
  /// 2 to pad 2. Polarised parts (diodes, tantalum and electrolytic capacitors) never qualify.
  /// Pure logic, unit tested.
  /// </summary>
  public static class ForeignPartRule {
    /// <summary>The plugin's templates for parts with two interchangeable ends.</summary>
    public static readonly IReadOnlyList<string> NonPolarTemplates =
        new[] { "_TEMPLATE_RES", "_TEMPLATE_CAP", "_TEMPLATE_IND", "_TEMPLATE_FB" };

    /// <summary>The only pins accepted, as "part:number:name".</summary>
    public static readonly IReadOnlyList<string> TwoPins = new[] { "1:1:1", "1:2:2" };

    /// <summary>Null when the swap is safe, otherwise the reason it is not.</summary>
    /// <param name="newTemplate">The new part's template parameter.</param>
    /// <param name="newPinMap">The new part's pin map parameter.</param>
    /// <param name="sourcePins">The pins of the placed part's own library part.</param>
    /// <param name="placedPins">The pins of the placed part on the sheet.</param>
    /// <param name="newPins">The pins of the new library part.</param>
    /// <param name="placedPartCount">The number of parts (A, B…) of the placed symbol.</param>
    public static string Problem(string newTemplate, string newPinMap, IEnumerable<string> sourcePins,
                                 IEnumerable<string> placedPins, IEnumerable<string> newPins, int placedPartCount) {
      if (!NonPolarTemplates.Contains((newTemplate ?? "").Trim(), StringComparer.Ordinal)) {
        return $"the new part's symbol ({(string.IsNullOrWhiteSpace(newTemplate) ? "no template" : newTemplate.Trim())}) " +
               "is not a non-polar two-pin template";
      }
      if (NormalizedMap(newPinMap) != "1=1;2=2") {
        return $"the new part's pin map ({newPinMap ?? "none"}) is not 1=1;2=2";
      }
      if (placedPartCount > 1) {
        return "the placed symbol has more than one part";
      }
      if (!IsTwoPins(sourcePins)) {
        return "the placed part's library symbol does not have exactly pins 1 and 2";
      }
      if (!IsTwoPins(placedPins)) {
        return "the placed part does not have exactly pins 1 and 2 (edited on the sheet?)";
      }
      if (!IsTwoPins(newPins)) {
        return "the new part does not have exactly pins 1 and 2";
      }
      return null;
    }

    private static bool IsTwoPins(IEnumerable<string> pins) =>
        pins != null && pins.Select(p => (p ?? "").Trim()).OrderBy(p => p, StringComparer.Ordinal)
                            .SequenceEqual(TwoPins, StringComparer.Ordinal);

    private static string NormalizedMap(string map) =>
        string.Join(";", (map ?? "").Split(';').Select(e => e.Replace(" ", "")).Where(e => e.Length > 0)
                                    .OrderBy(e => e, StringComparer.Ordinal));
  }
}
