using System;
using System.Collections.Generic;
using System.Linq;

namespace JLCeebs {
  /// <summary>
  /// Finds designator faults that make the JLCPCB BOM and pick-and-place files unsafe. JLCPCB
  /// matches the two files by designator, so an unannotated designator ("R?") or one used by two
  /// different parts puts a part at the wrong place on the board. While any of these is found,
  /// nothing is exported and no part is replaced. Pure logic, unit tested.
  /// </summary>
  public static class DesignatorCheck {
    private const int MaxListed = 12;

    /// <summary>
    /// The blocking problems, each as one sentence, or an empty list. <paramref name="placements"/>
    /// may be null (the project has no PCB).
    /// </summary>
    public static List<string> Problems(IEnumerable<PlacedPart> parts, IEnumerable<Placement> placements) {
      var problems = new List<string>();
      var fitted = (parts ?? Enumerable.Empty<PlacedPart>()).Where(p => p != null && p.Fitted).ToList();

      int blank = fitted.Count(p => string.IsNullOrWhiteSpace(p.Designator));
      if (blank > 0) {
        problems.Add($"{blank} schematic part(s) have no designator.");
      }
      var unannotated = fitted.Where(p => !string.IsNullOrWhiteSpace(p.Designator) && IsUnannotated(p.Designator))
                              .Select(p => p.Designator.Trim()).ToList();
      if (unannotated.Count > 0) {
        problems.Add($"{unannotated.Count} schematic part(s) are not annotated ({List(unannotated.Distinct())}). " +
                     "Annotate the schematics (Tools » Annotation) and update the PCB, then check again.");
      }
      // The same designator twice is only one part when every entry is the same part (a multi-part
      // component whose parts sit on different sheets). Anything else is two parts.
      var clashes = fitted.Where(p => !string.IsNullOrWhiteSpace(p.Designator) && !IsUnannotated(p.Designator))
                          .GroupBy(p => p.Designator.Trim(), StringComparer.OrdinalIgnoreCase)
                          .Where(g => g.Select(Identity).Distinct(StringComparer.Ordinal).Count() > 1)
                          .Select(g => g.Key)
                          .OrderBy(d => d, NaturalComparer.Instance)
                          .ToList();
      if (clashes.Count > 0) {
        problems.Add($"{clashes.Count} designator(s) are used by different schematic parts ({List(clashes)}).");
      }

      if (placements != null) {
        var onBoard = placements.Where(p => p != null).ToList();
        int blankOnBoard = onBoard.Count(p => string.IsNullOrWhiteSpace(p.Designator));
        if (blankOnBoard > 0) {
          problems.Add($"{blankOnBoard} PCB component(s) have no designator.");
        }
        var unannotatedOnBoard = onBoard.Where(p => !string.IsNullOrWhiteSpace(p.Designator) && IsUnannotated(p.Designator))
                                        .Select(p => p.Designator.Trim()).ToList();
        if (unannotatedOnBoard.Count > 0) {
          problems.Add($"{unannotatedOnBoard.Count} PCB component(s) are not annotated ({List(unannotatedOnBoard.Distinct())}). " +
                       "Update the PCB from the annotated schematics.");
        }
        var twiceOnBoard = onBoard.Where(p => !string.IsNullOrWhiteSpace(p.Designator) && !IsUnannotated(p.Designator))
                                  .GroupBy(p => p.Designator.Trim(), StringComparer.OrdinalIgnoreCase)
                                  .Where(g => g.Count() > 1)
                                  .Select(g => g.Key)
                                  .OrderBy(d => d, NaturalComparer.Instance)
                                  .ToList();
        if (twiceOnBoard.Count > 0) {
          problems.Add($"{twiceOnBoard.Count} designator(s) appear more than once on the PCB ({List(twiceOnBoard)}).");
        }
      }
      return problems;
    }

    /// <summary>True for a designator Altium has not annotated yet, such as "R?" or "U?A".</summary>
    public static bool IsUnannotated(string designator) => designator != null && designator.IndexOf('?') >= 0;

    private static string Identity(PlacedPart p) =>
        string.Join("\u0001", (p.LibReference ?? "").Trim(), (p.Footprint ?? "").Trim(),
                    (p.Lcsc ?? "").Trim().ToUpperInvariant(), (p.Comment ?? "").Trim());

    private static string List(IEnumerable<string> designators) {
      var all = designators.ToList();
      string shown = string.Join(", ", all.Take(MaxListed));
      return all.Count > MaxListed ? $"{shown}, …" : shown;
    }
  }
}
