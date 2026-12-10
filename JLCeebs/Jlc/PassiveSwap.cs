using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace JLCeebs {
  /// <summary>One specification compared between the part in the design and its replacement.</summary>
  public sealed class SpecComparison {
    public string Name { get; set; }
    public string Old { get; set; }
    public string New { get; set; }

    /// <summary>True when the replacement is the same or better on this specification.</summary>
    public bool Ok { get; set; }
  }

  /// <summary>Whether a replacement is allowed, and the comparison that decided it.</summary>
  public sealed class SwapCheck {
    public bool Allowed { get; set; }
    public string Reason { get; set; }
    public List<SpecComparison> Specs { get; } = new List<SpecComparison>();
  }

  /// <summary>
  /// Decides whether one resistor, ceramic capacitor, inductor or ferrite bead can replace another
  /// without a review: the same category, value and package, and every rating the same or better.
  /// Anything that cannot be compared (a rating missing from either part) blocks the swap. Pure
  /// logic, unit tested.
  /// </summary>
  public static class PassiveSwap {
    /// <summary>The families that can be swapped, by JLCPCB sub-category.</summary>
    public static PassiveFamily? FamilyOf(JlcPart part) {
      string category = part?.SecondCategory ?? "";
      if (category.Equals("Chip Resistor - Surface Mount", StringComparison.OrdinalIgnoreCase)) {
        return PassiveFamily.Resistor;
      }
      if (category.Equals("Multilayer Ceramic Capacitors MLCC - SMD/SMT", StringComparison.OrdinalIgnoreCase)) {
        return PassiveFamily.Capacitor;
      }
      if (category.Equals("Ferrite Beads", StringComparison.OrdinalIgnoreCase)) {
        return PassiveFamily.FerriteBead;
      }
      if (category.Equals("Inductors (SMD)", StringComparison.OrdinalIgnoreCase) ||
          category.Equals("Power Inductors", StringComparison.OrdinalIgnoreCase) ||
          category.Equals("Molding Power Inductors", StringComparison.OrdinalIgnoreCase)) {
        return PassiveFamily.Inductor;
      }
      return null;
    }

    /// <summary>Compares a candidate with the part in the design.</summary>
    public static SwapCheck Check(JlcPart old, JlcPart candidate) {
      var check = new SwapCheck();
      var family = FamilyOf(old);
      if (family == null) {
        check.Reason = "only chip resistors, ceramic capacitors, inductors and ferrite beads are swapped";
        return check;
      }
      if (!string.Equals(old.SecondCategory, candidate.SecondCategory, StringComparison.OrdinalIgnoreCase)) {
        check.Reason = "different category";
        return check;
      }
      if (string.Equals(old.LcscCode, candidate.LcscCode, StringComparison.OrdinalIgnoreCase)) {
        check.Reason = "same part";
        return check;
      }

      double? oldValue = PassiveSpecs.PrimaryValue(old, family.Value);
      double? newValue = PassiveSpecs.PrimaryValue(candidate, family.Value);
      bool sameValue = oldValue.HasValue && newValue.HasValue && SameNumber(oldValue.Value, newValue.Value);
      if (family == PassiveFamily.FerriteBead) {
        // A bead's impedance only means something at its test frequency, so both must match.
        double? oldHz = TestFrequency(old), newHz = TestFrequency(candidate);
        sameValue &= oldHz.HasValue && newHz.HasValue && SameNumber(oldHz.Value, newHz.Value);
      }
      Add(check, "Value", ValueText(old, family.Value), ValueText(candidate, family.Value), sameValue);
      Add(check, "Package", old.Package, candidate.Package,
          !string.IsNullOrWhiteSpace(old.Package) &&
          string.Equals(old.Package.Trim(), candidate.Package?.Trim(), StringComparison.OrdinalIgnoreCase));
      Tolerance(check, old, candidate, required: family != PassiveFamily.FerriteBead);
      TemperatureRange(check, old, candidate, family.Value);

      switch (family.Value) {
        case PassiveFamily.Resistor:
          AtLeast(check, "Power", old.Attr("Power(Watts)"), candidate.Attr("Power(Watts)"), required: true);
          AtLeast(check, "Voltage", old.Attr("Voltage-Supply(Max)", "Overload Voltage (Max)"),
                  candidate.Attr("Voltage-Supply(Max)", "Overload Voltage (Max)"), required: false);
          AtMost(check, "Temp. coefficient", old.Attr("Temperature Coefficient"),
                 candidate.Attr("Temperature Coefficient"), required: false, parse: Ppm);
          ResistorType(check, old.Attr("Type"), candidate.Attr("Type"));
          break;
        case PassiveFamily.Capacitor:
          AtLeast(check, "Voltage", old.Attr("Voltage Rating", "Voltage Rated"),
                  candidate.Attr("Voltage Rating", "Voltage Rated"), required: true);
          Dielectric(check, old.Attr("Temperature Coefficient"), candidate.Attr("Temperature Coefficient"));
          break;
        case PassiveFamily.Inductor:
          AtLeast(check, "Current", old.Attr("Current Rating", "Rated Current"),
                  candidate.Attr("Current Rating", "Rated Current"), required: true);
          AtLeast(check, "Saturation current", old.Attr("Saturation Current (Isat)", "Current - Saturation (Isat)"),
                  candidate.Attr("Saturation Current (Isat)", "Current - Saturation (Isat)"), required: false);
          AtMost(check, "DC resistance", old.Attr("DC Resistance(DCR)"), candidate.Attr("DC Resistance(DCR)"),
                 required: true, parse: Ohms);
          Same(check, "Shielding", old.Attr("Shielding", "Type"), candidate.Attr("Shielding", "Type"));
          break;
        case PassiveFamily.FerriteBead:
          AtLeast(check, "Current", old.Attr("Current Rating", "Rated Current"),
                  candidate.Attr("Current Rating", "Rated Current"), required: true);
          AtMost(check, "DC resistance", old.Attr("DC Resistance(DCR)"), candidate.Attr("DC Resistance(DCR)"),
                 required: true, parse: Ohms);
          break;
      }

      var failed = check.Specs.FirstOrDefault(s => !s.Ok);
      check.Allowed = failed == null;
      check.Reason = failed == null ? null : $"{failed.Name.ToLowerInvariant()} is not the same or better";
      return check;
    }

    /// <summary>
    /// The search that finds possible replacements: the same category, value and package, in
    /// stock. Null for parts that are never swapped or lack a value or package.
    /// </summary>
    public static PassiveQuery CandidateQuery(JlcPart old) {
      var family = FamilyOf(old);
      var type = PassiveType.All.FirstOrDefault(t => string.Equals(t.SecondCategory, old?.SecondCategory,
                                                                   StringComparison.OrdinalIgnoreCase));
      double? value = family == null ? null : PassiveSpecs.PrimaryValue(old, family.Value);
      if (type == null || value == null || string.IsNullOrWhiteSpace(old.Package)) {
        return null;
      }
      // The exact package: Check requires the same package text, not just the same size.
      return new PassiveQuery {
        Type = type,
        Value = value,
        Packages = { old.Package },
        InStockOnly = true,
        Sort = JlcSort.BasicFirst,
      };
    }

    /// <summary>
    /// A replacement needs at least this much stock, whatever the order: Basic resistors and
    /// capacitors normally have hundreds of thousands to millions in stock, so one with less than
    /// a reel or two is likely to run out before the order is placed.
    /// </summary>
    public const int MinReplacementStock = 10_000;

    /// <summary>A replacement also needs ten times its order quantity, so it is never "low stock" itself.</summary>
    public static int RequiredStock(int needed, int minimum = MinReplacementStock) =>
        Math.Max(minimum, ProjectCheck.LowStockFactor * Math.Max(0, needed));

    /// <summary>
    /// The best replacement among <paramref name="candidates"/>: allowed by <see cref="Check"/>,
    /// Basic or Preferred (no loading fee), with at least <see cref="RequiredStock"/> in stock for
    /// an order of <paramref name="needed"/>; Basic first, then the most stock, then the lowest price.
    /// </summary>
    public static (JlcPart Part, SwapCheck Check) Best(JlcPart old, IEnumerable<JlcPart> candidates, int needed,
                                                       int minimumStock = MinReplacementStock) =>
        candidates
            .Where(c => !c.HasLoadingFee && c.Stock >= RequiredStock(needed, minimumStock))
            .Select(c => (Part: c, Check: Check(old, c)))
            .Where(c => c.Check.Allowed)
            .OrderByDescending(c => c.Part.IsBasic)
            .ThenByDescending(c => c.Part.Stock)
            .ThenBy(c => c.Part.UnitPrice ?? double.MaxValue)
            // A last, fixed tie-break, so the choice never depends on the order JLCPCB lists parts in.
            .ThenBy(c => c.Part.LcscCode, StringComparer.Ordinal)
            .FirstOrDefault();

    // ---------------------------------------------------------------------------------------------
    // Rules
    // ---------------------------------------------------------------------------------------------

    private static void Add(SwapCheck check, string name, string old, string candidate, bool ok) =>
        check.Specs.Add(new SpecComparison { Name = name, Old = old ?? "–", New = candidate ?? "–", Ok = ok });

    /// <summary>The candidate's value must be at least the old one. Missing on the old part: skipped unless required.</summary>
    private static void AtLeast(SwapCheck check, string name, string old, string candidate, bool required) {
      double? a = EngValue.ParseQuantity(old), b = EngValue.ParseQuantity(candidate);
      if (!a.HasValue && !required) {
        return;
      }
      Add(check, name, old, candidate, a.HasValue && b.HasValue && b.Value >= a.Value * (1 - 1e-9));
    }

    /// <summary>The candidate's value must be at most the old one (resistance, TCR).</summary>
    private static void AtMost(SwapCheck check, string name, string old, string candidate, bool required,
                               Func<string, double?> parse) {
      double? a = parse(old), b = parse(candidate);
      if (!a.HasValue && !required) {
        return;
      }
      Add(check, name, old, candidate, a.HasValue && b.HasValue && b.Value <= a.Value * (1 + 1e-9));
    }

    private static void Same(SwapCheck check, string name, string old, string candidate) {
      if (string.IsNullOrWhiteSpace(old)) {
        return;
      }
      Add(check, name, old, candidate, string.Equals(old.Trim(), candidate?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The candidate's tolerance band must lie inside the old one, in the same unit.</summary>
    private static void Tolerance(SwapCheck check, JlcPart old, JlcPart candidate, bool required) {
      string a = old.Attr("Tolerance"), b = candidate.Attr("Tolerance");
      var oldBand = ToleranceBand(a);
      if (oldBand == null && !required) {
        return;
      }
      var newBand = ToleranceBand(b);
      bool ok = oldBand != null && newBand != null && oldBand.Value.Unit == newBand.Value.Unit &&
                newBand.Value.Low >= oldBand.Value.Low - 1e-9 && newBand.Value.High <= oldBand.Value.High + 1e-9;
      Add(check, "Tolerance", a, b, ok);
    }

    /// <summary>"±1%" → (-1, 1, "%"); "-20%~+80%" → (-20, 80, "%"); "±0.25pF" → (-0.25, 0.25, "pF").</summary>
    public static (double Low, double High, string Unit)? ToleranceBand(string text) {
      string t = EngValue.FirstOf(text);
      if (t == null) {
        return null;
      }
      t = t.Replace("+/-", "±");
      var symmetric = Regex.Match(t, @"^±([\d.]+)(%|pF|nF)$");
      if (symmetric.Success) {
        double v = double.Parse(symmetric.Groups[1].Value, CultureInfo.InvariantCulture);
        return (-v, v, symmetric.Groups[2].Value);
      }
      var asymmetric = Regex.Match(t, @"^([-+]?[\d.]+)%?~\+?([\d.]+)%$");
      if (asymmetric.Success) {
        return (double.Parse(asymmetric.Groups[1].Value, CultureInfo.InvariantCulture),
                double.Parse(asymmetric.Groups[2].Value, CultureInfo.InvariantCulture), "%");
      }
      return null;
    }

    /// <summary>
    /// The candidate's operating range must cover the old part's. A ceramic capacitor without a
    /// listed range uses the range its EIA dielectric code defines (X7R: -55 to +125 °C).
    /// </summary>
    private static void TemperatureRange(SwapCheck check, JlcPart old, JlcPart candidate, PassiveFamily family) {
      string a = OperatingRange(old, family), b = OperatingRange(candidate, family);
      var oldRange = Range(a);
      if (oldRange == null) {
        return;
      }
      var newRange = Range(b);
      Add(check, "Temperature range", a, b,
          newRange != null && newRange.Value.Min <= oldRange.Value.Min && newRange.Value.Max >= oldRange.Value.Max);
    }

    /// <summary>"-55℃~+125℃" → (-55, 125).</summary>
    public static (double Min, double Max)? Range(string text) {
      if (string.IsNullOrWhiteSpace(text)) {
        return null;
      }
      var m = Regex.Match(text.Replace(" ", ""), @"^([-+]?[\d.]+)(?:℃|°C|C)?~([-+]?[\d.]+)(?:℃|°C|C)?$");
      if (!m.Success) {
        return null;
      }
      return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
              double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    // The temperature range each EIA ceramic dielectric code defines.
    private static readonly Dictionary<string, string> DielectricRanges =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
          ["C0G"] = "-55℃~+125℃",
          ["X8R"] = "-55℃~+150℃",
          ["X7R"] = "-55℃~+125℃",
          ["X7S"] = "-55℃~+125℃",
          ["X6S"] = "-55℃~+105℃",
          ["X5R"] = "-55℃~+85℃",
          ["Y5V"] = "-30℃~+85℃",
          ["Z5U"] = "+10℃~+85℃",
        };

    /// <summary>The listed operating range, or for a ceramic capacitor the range of its dielectric.</summary>
    public static string OperatingRange(JlcPart part, PassiveFamily family) {
      string listed = part.Attr("Operating Temperature");
      if (listed != null || family != PassiveFamily.Capacitor) {
        return listed;
      }
      string dielectric = EngValue.Dielectric(part.Attr("Temperature Coefficient"));
      return dielectric != null && DielectricRanges.TryGetValue(dielectric, out var range) ? range : null;
    }

    /// <summary>"600Ω@100MHz" → 1e8.</summary>
    private static double? TestFrequency(JlcPart part) {
      string text = part.Attr("Impedance @ Frequency");
      int at = text?.IndexOf('@') ?? -1;
      return at < 0 ? null : EngValue.ParseQuantity(text.Substring(at + 1));
    }

    // Ceramic dielectrics, each with the ones that may replace it (same or better stability).
    private static readonly Dictionary<string, string[]> DielectricUpgrades =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
          ["C0G"] = new[] { "C0G" },
          ["X8R"] = new[] { "X8R" },
          ["X7R"] = new[] { "X7R", "X8R" },
          ["X7S"] = new[] { "X7S", "X7R", "X8R" },
          ["X6S"] = new[] { "X6S", "X7S", "X7R", "X8R" },
          ["X5R"] = new[] { "X5R", "X6S", "X7S", "X7R", "X8R" },
          ["Y5V"] = new[] { "Y5V", "X5R", "X7R" },
          ["Z5U"] = new[] { "Z5U", "Y5V", "X5R", "X7R" },
        };

    private static void Dielectric(SwapCheck check, string old, string candidate) {
      string a = EngValue.Dielectric(old), b = EngValue.Dielectric(candidate);
      bool ok = a != null && b != null && DielectricUpgrades.TryGetValue(a, out var allowed) &&
                allowed.Contains(b, StringComparer.OrdinalIgnoreCase);
      Add(check, "Dielectric", old, candidate, ok);
    }

    /// <summary>Thick film may become thin film or metal film; any other type must stay the same.</summary>
    private static void ResistorType(SwapCheck check, string old, string candidate) {
      if (string.IsNullOrWhiteSpace(old)) {
        return;
      }
      bool same = string.Equals(old.Trim(), candidate?.Trim(), StringComparison.OrdinalIgnoreCase);
      bool upgrade = old.IndexOf("Thick Film", StringComparison.OrdinalIgnoreCase) >= 0 && candidate != null &&
                     (candidate.IndexOf("Thin Film", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      candidate.IndexOf("Metal Film", StringComparison.OrdinalIgnoreCase) >= 0);
      Add(check, "Type", old, candidate, same || upgrade);
    }

    private static double? Ppm(string text) {
      string t = EngValue.TempCoefficient(text);
      if (t == null) {
        return null;
      }
      var m = Regex.Match(t, @"^([\d.]+)ppm$", RegexOptions.IgnoreCase);
      return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    private static double? Ohms(string text) => EngValue.Parse(EngValue.FirstOf(text));

    private static string ValueText(JlcPart p, PassiveFamily family) => family switch {
      PassiveFamily.Resistor => p.Attr("Resistance"),
      PassiveFamily.Capacitor => p.Attr("Capacitance"),
      PassiveFamily.Inductor => p.Attr("Inductance"),
      _ => p.Attr("Impedance @ Frequency"),
    };

    private static bool SameNumber(double a, double b) =>
        Math.Abs(a - b) <= Math.Max(Math.Abs(a), Math.Abs(b)) * 1e-6;
  }
}
