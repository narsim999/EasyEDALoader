using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace EasyEDA_Loader {
  /// <summary>One placed component of the design, as read from the project.</summary>
  public sealed class PlacedPart {
    public string Designator { get; set; }
    public string Lcsc { get; set; }
    public string Comment { get; set; }
    public string Footprint { get; set; }
    public string Mpn { get; set; }
    public string LibReference { get; set; }

    /// <summary>The schematic library the part was placed from (file name).</summary>
    public string SourceLibrary { get; set; }

    /// <summary>False for parts not fitted in the current variant or excluded from the BOM.</summary>
    public bool Fitted { get; set; } = true;
  }

  /// <summary>One BOM line: every fitted part with the same LCSC number (or the same comment and footprint).</summary>
  public sealed class BomLine {
    public List<string> Designators { get; } = new List<string>();
    public string Lcsc { get; set; }
    public string Comment { get; set; }
    public string Footprint { get; set; }
    public string Mpn { get; set; }
    public string LibReference { get; set; }
    public int PerBoard => Designators.Count;

    /// <summary>Groups fitted parts into BOM lines, designators in natural order (R2 before R10).</summary>
    public static List<BomLine> Group(IEnumerable<PlacedPart> parts) {
      var lines = new List<BomLine>();
      foreach (var group in parts.Where(p => p.Fitted && !string.IsNullOrWhiteSpace(p.Designator))
                                 .GroupBy(p => string.IsNullOrWhiteSpace(p.Lcsc)
                                     ? "\u0001" + (p.Comment ?? "") + "\u0001" + (p.Footprint ?? "")
                                     : p.Lcsc.Trim().ToUpperInvariant())) {
        var first = group.First();
        var line = new BomLine {
          Lcsc = string.IsNullOrWhiteSpace(first.Lcsc) ? null : first.Lcsc.Trim().ToUpperInvariant(),
          Comment = first.Comment,
          Footprint = first.Footprint,
          Mpn = first.Mpn,
          LibReference = first.LibReference,
        };
        line.Designators.AddRange(group.Select(p => p.Designator.Trim()).Distinct()
                                       .OrderBy(d => d, NaturalComparer.Instance));
        lines.Add(line);
      }
      return lines.OrderBy(l => l.Designators[0], NaturalComparer.Instance).ToList();
    }
  }

  public enum LineStatus {
    Ok,
    LowStock,
    OutOfStock,
    NotFound,
    NoLcscNumber,
    MpnMismatch,
  }

  /// <summary>A BOM line with its live JLCPCB data and cost.</summary>
  public sealed class CheckedLine {
    public BomLine Line { get; set; }
    public JlcPart Part { get; set; }
    public LineStatus Status { get; set; }
    public string Note { get; set; }

    /// <summary>Parts JLCPCB will buy: the boards' need plus attrition, at least the minimum order.</summary>
    public int OrderQuantity { get; set; }
    public double? UnitPrice { get; set; }
    public double? Cost { get; set; }
    public bool LoadingFee { get; set; }

    /// <summary>A replacement found for this line, with the comparison behind it.</summary>
    public JlcPart Replacement { get; set; }
    public SwapCheck ReplacementCheck { get; set; }
  }

  /// <summary>The whole check: lines, totals and the quantity where prices drop.</summary>
  public sealed class CheckResult {
    public List<CheckedLine> Lines { get; } = new List<CheckedLine>();
    public int Boards { get; set; }
    public double PartsCost { get; set; }
    public int LoadingFeeParts { get; set; }
    public double LoadingFees { get; set; }
    public double Total => PartsCost + LoadingFees;
    public double PerBoard => Boards > 0 ? Total / Boards : 0;

    /// <summary>True when some lines have no price, so the totals are incomplete.</summary>
    public bool Incomplete { get; set; }
  }

  /// <summary>One point of the price-break table.</summary>
  public sealed class PricePoint {
    public int Boards { get; set; }
    public double Total { get; set; }
    public double PerBoard { get; set; }
  }

  /// <summary>
  /// Compares a design's BOM with live JLCPCB data: stock, price, loading fees and problems such as
  /// an LCSC number that belongs to a different part. Pure logic, unit tested.
  /// </summary>
  public static class ProjectCheck {
    /// <summary>Stock below this many times the need is reported as low (as kicad-jlcpcb-tools does).</summary>
    public const int LowStockFactor = 10;

    public static CheckResult Evaluate(IEnumerable<BomLine> lines, IReadOnlyDictionary<string, JlcPart> parts,
                                       int boards, double loadingFee) {
      boards = Math.Max(1, boards);
      var result = new CheckResult { Boards = boards };
      foreach (var line in lines) {
        var checkedLine = new CheckedLine { Line = line };
        result.Lines.Add(checkedLine);
        if (line.Lcsc == null) {
          checkedLine.Status = LineStatus.NoLcscNumber;
          checkedLine.Note = "No LCSC part number: JLCPCB cannot assemble it";
          result.Incomplete = true;
          continue;
        }
        if (!parts.TryGetValue(line.Lcsc, out var part) || part == null) {
          checkedLine.Status = LineStatus.NotFound;
          checkedLine.Note = "Not in the JLCPCB parts library";
          result.Incomplete = true;
          continue;
        }
        checkedLine.Part = part;
        int needed = line.PerBoard * boards;
        checkedLine.OrderQuantity = Math.Max(needed + part.Attrition, part.MinimumOrder);
        checkedLine.UnitPrice = part.PriceAt(checkedLine.OrderQuantity);
        checkedLine.Cost = checkedLine.UnitPrice * checkedLine.OrderQuantity;
        checkedLine.LoadingFee = part.HasLoadingFee;
        if (checkedLine.Cost.HasValue) {
          result.PartsCost += checkedLine.Cost.Value;
        } else {
          result.Incomplete = true;
        }
        if (checkedLine.LoadingFee) {
          result.LoadingFeeParts++;
        }

        if (!MpnMatches(line.Mpn, part.Mpn)) {
          checkedLine.Status = LineStatus.MpnMismatch;
          checkedLine.Note = $"{line.Lcsc} is {part.Mpn}, but the design says {line.Mpn}";
        } else if (part.Stock < checkedLine.OrderQuantity) {
          checkedLine.Status = LineStatus.OutOfStock;
          checkedLine.Note = part.Stock == 0 ? "Out of stock"
              : $"Only {part.Stock.ToString("N0", CultureInfo.InvariantCulture)} in stock, {checkedLine.OrderQuantity.ToString("N0", CultureInfo.InvariantCulture)} needed";
        } else if (part.Stock < LowStockFactor * needed) {
          checkedLine.Status = LineStatus.LowStock;
          checkedLine.Note = $"Low stock ({part.Stock.ToString("N0", CultureInfo.InvariantCulture)})";
        } else {
          checkedLine.Status = LineStatus.Ok;
        }
      }
      result.LoadingFees = result.LoadingFeeParts * loadingFee;
      return result;
    }

    /// <summary>
    /// Parts and loading fees at each board quantity, so the quantities where prices drop stand
    /// out. Board fabrication and assembly labour are not included.
    /// </summary>
    public static List<PricePoint> PriceBreaks(IEnumerable<BomLine> lines, IReadOnlyDictionary<string, JlcPart> parts,
                                               IEnumerable<int> quantities, double loadingFee) {
      var list = lines.ToList();
      return quantities.Where(q => q > 0).Distinct().OrderBy(q => q).Select(q => {
        var result = Evaluate(list, parts, q, loadingFee);
        return new PricePoint { Boards = q, Total = result.Total, PerBoard = result.PerBoard };
      }).ToList();
    }

    /// <summary>The usual quantities JLCPCB offers.</summary>
    public static readonly int[] StandardQuantities = { 2, 5, 10, 15, 20, 25, 30, 50, 75, 100, 125, 150, 200, 250, 300, 400, 500 };

    /// <summary>
    /// The MPN stored in the design and JLCPCB's must name the same part. Comparison ignores case,
    /// spaces and punctuation, and allows a packaging suffix after a comma or slash ("BAT54C,215").
    /// An empty MPN in the design is not a mismatch.
    /// </summary>
    public static bool MpnMatches(string design, string jlc) {
      if (string.IsNullOrWhiteSpace(design) || string.IsNullOrWhiteSpace(jlc)) {
        return true;
      }
      string a = Normalise(design), b = Normalise(jlc);
      return a == b || a.StartsWith(b, StringComparison.Ordinal) && b.Length >= 4 ||
             b.StartsWith(a, StringComparison.Ordinal) && a.Length >= 4;
    }

    private static string Normalise(string mpn) => Regex.Replace(mpn.ToUpperInvariant(), @"[^A-Z0-9]", "");
  }

  /// <summary>Orders designators and names with numbers by value: R2 before R10.</summary>
  public sealed class NaturalComparer : IComparer<string> {
    public static readonly NaturalComparer Instance = new NaturalComparer();

    public int Compare(string x, string y) {
      if (ReferenceEquals(x, y)) {
        return 0;
      }
      if (x == null) {
        return -1;
      }
      if (y == null) {
        return 1;
      }
      var a = Regex.Split(x, @"(\d+)");
      var b = Regex.Split(y, @"(\d+)");
      for (int i = 0; i < Math.Min(a.Length, b.Length); ++i) {
        int c;
        if (i % 2 == 1 && long.TryParse(a[i], out long na) && long.TryParse(b[i], out long nb)) {
          c = na.CompareTo(nb);
        } else {
          c = string.Compare(a[i], b[i], StringComparison.OrdinalIgnoreCase);
        }
        if (c != 0) {
          return c;
        }
      }
      return a.Length.CompareTo(b.Length);
    }
  }
}
