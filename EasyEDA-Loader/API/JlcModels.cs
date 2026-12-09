using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EasyEDA_Loader {
  /// <summary>Result orders offered by the JLCPCB parts library.</summary>
  public enum JlcSort {
    /// <summary>Basic parts first, then Preferred, then by stock.</summary>
    BasicFirst,
    StockHighToLow,
    PriceLowToHigh,
    PriceHighToLow,
  }

  /// <summary>One search against the JLCPCB parts library. Null or empty fields mean "any".</summary>
  public sealed class JlcSearch {
    /// <summary>A copy of this search for another page.</summary>
    public JlcSearch ForPage(int page) {
      var copy = (JlcSearch)MemberwiseClone();
      copy.Page = page;
      return copy;
    }

    public string Keyword { get; set; }
    public string FirstCategory { get; set; }
    public string SecondCategory { get; set; }

    /// <summary>Exact JLCPCB package names; empty means any package.</summary>
    public List<string> Packages { get; set; } = new List<string>();
    public bool InStockOnly { get; set; } = true;
    public bool BasicOnly { get; set; }
    public JlcSort Sort { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
  }

  /// <summary>One page of search results and the total number of matching parts.</summary>
  public sealed class JlcPage {
    public List<JlcPart> Parts { get; set; } = new List<JlcPart>();
    public int Total { get; set; }
  }

  /// <summary>A part as listed by the JLCPCB parts library, with live stock and price.</summary>
  public sealed class JlcPart {
    public string LcscCode { get; set; }
    public string Mpn { get; set; }
    public string Manufacturer { get; set; }
    public string Package { get; set; }
    public string Description { get; set; }
    public string FirstCategory { get; set; }
    public string SecondCategory { get; set; }
    public int Stock { get; set; }
    public bool IsBasic { get; set; }
    public bool IsPreferred { get; set; }
    public double? UnitPrice { get; set; }

    /// <summary>Price breaks: from this quantity, this unit price (USD), lowest quantity first.</summary>
    public List<(int Quantity, double Price)> PriceBreaks { get; } = new List<(int, double)>();

    /// <summary>The LCSC datasheet, when there is one.</summary>
    public string Datasheet { get; set; }

    /// <summary>Small and large product photos (signed links that expire after about 30 minutes).</summary>
    public string ThumbnailUrl { get; set; }
    public string PhotoUrl { get; set; }

    /// <summary>Extra parts JLCPCB adds to an assembly order to cover losses (attrition).</summary>
    public int Attrition { get; set; }

    /// <summary>The smallest quantity JLCPCB orders for an assembly.</summary>
    public int MinimumOrder { get; set; }

    public Dictionary<string, string> Attributes { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string PartClass => IsBasic ? "Basic" : IsPreferred ? "Preferred" : "Extended";

    /// <summary>Basic and Preferred parts carry no JLCPCB feeder-loading fee.</summary>
    public bool HasLoadingFee => !IsBasic && !IsPreferred;

    /// <summary>The unit price at <paramref name="quantity"/>, or null without price data.</summary>
    public double? PriceAt(int quantity) {
      double? price = null;
      foreach (var (from, value) in PriceBreaks) {
        if (from <= Math.Max(1, quantity)) {
          price = value;
        }
      }
      return price ?? (PriceBreaks.Count > 0 ? PriceBreaks[0].Price : UnitPrice);
    }

    private static string HttpsOrNull(string url) =>
        url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url.Trim() : null;

    /// <summary>A part from one row of the parts library API.</summary>
    public static JlcPart FromJson(JToken item) {
      var breaks = (item["componentPrices"] as JArray ?? new JArray())
          .Select(p => (Quantity: (int?)p["startNumber"] ?? 0, Price: (double?)p["productPrice"]))
          .Where(p => p.Price.HasValue)
          .OrderBy(p => p.Quantity)
          .ToList();
      var part = new JlcPart {
        LcscCode = (string)item["componentCode"],
        Mpn = (string)item["componentModelEn"],
        Manufacturer = (string)item["componentBrandEn"],
        Package = (string)item["componentSpecificationEn"],
        Description = (string)item["describe"],
        // Result rows name the categories the other way round from search requests.
        FirstCategory = (string)item["secondSortName"],
        SecondCategory = (string)item["firstSortName"],
        Stock = (int?)item["stockCount"] ?? 0,
        IsBasic = string.Equals((string)item["componentLibraryType"], "base", StringComparison.OrdinalIgnoreCase),
        IsPreferred = (bool?)item["preferredComponentFlag"] ?? false,
        UnitPrice = breaks.Count > 0 ? breaks[0].Price : null,
        Datasheet = string.IsNullOrWhiteSpace((string)item["dataManualUrl"]) ? null : ((string)item["dataManualUrl"]).Trim(),
        Attrition = Math.Max(0, (int?)item["lossNumber"] ?? 0),
        MinimumOrder = Math.Max(1, (int?)item["leastPatchNumber"] ?? 1),
        ThumbnailUrl = HttpsOrNull((string)item["minImageAccessIdUrl"]),
        PhotoUrl = HttpsOrNull((string)item["productBigImageAccessIdUrl"]),
      };
      foreach (var (quantity, price) in breaks) {
        part.PriceBreaks.Add((quantity, price.Value));
      }
      if (item["attributes"] is JArray attributes) {
        foreach (var a in attributes) {
          string name = (string)a["attribute_name_en"];
          if (!string.IsNullOrEmpty(name)) {
            part.Attributes[name.Trim()] = (string)a["attribute_value_name"];
          }
        }
      }
      return part;
    }

    /// <summary>The first attribute among <paramref name="names"/> that has a real value.</summary>
    public string Attr(params string[] names) =>
        names.Select(n => Attributes.TryGetValue(n, out var v) ? v : null)
             .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && v.Trim() != "-");
  }

  /// <summary>A category of the parts library and its sub-categories.</summary>
  public sealed class JlcCategory {
    public string Name { get; set; }
    public int Count { get; set; }
    public bool Popular { get; set; }
    public JlcCategory Parent { get; set; }
    public List<JlcCategory> Children { get; } = new List<JlcCategory>();

    public string Label => $"{Name}  ({Count.ToString("N0", CultureInfo.InvariantCulture)})";
  }

  // -----------------------------------------------------------------------------------------------
  // Resistor / capacitor / inductor / ferrite bead filters
  // -----------------------------------------------------------------------------------------------

  /// <summary>The part families with dedicated filter tabs.</summary>
  public enum PassiveFamily {
    Resistor,
    Capacitor,
    Inductor,
    FerriteBead,
  }

  /// <summary>A JLCPCB category searched by one of the filter tabs, and its common packages.</summary>
  public sealed class PassiveType {
    public string Label { get; init; }
    public PassiveFamily Family { get; init; }
    public string FirstCategory { get; init; }
    public string SecondCategory { get; init; }
    public string[] Packages { get; init; }
    public bool HasDielectric { get; init; }

    public override string ToString() => Label;

    // Package lists: the packages with the most parts in each JLCPCB category (counted from
    // jlcpcb.com, December 2026), chip sizes first in size order. Metric, prefixed and other
    // spellings of a chip size are one entry (see PackageGroups).
    private static readonly string[] ResistorPackages = {
      "01005", "0201", "0402", "0603", "0805", "1206", "1210", "1812", "2010", "2512", "0505", "0612", "0705",
      "1020", "1218", "MELF-0204", "MELF-0207",
    };

    public static readonly PassiveType[] All = {
      new PassiveType {
        Label = "Chip resistors (SMD)", Family = PassiveFamily.Resistor, FirstCategory = "Resistors",
        SecondCategory = "Chip Resistor - Surface Mount", Packages = ResistorPackages,
      },
      new PassiveType {
        Label = "Ceramic MLCC (SMD)", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Multilayer Ceramic Capacitors MLCC - SMD/SMT", HasDielectric = true,
        Packages = new[] { "008004", "01005", "0201", "0402", "0603", "0805", "1206", "1210", "1808", "1812", "1825",
                           "2220", "2225", "0505", "1111", "2211" },
      },
      new PassiveType {
        Label = "Tantalum", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Tantalum Capacitors",
        // JLCPCB lists the same case sizes both ways: 1206 = case A (3216), 1411 = B (3528),
        // 2312 = C (6032), 2917 = D (7343).
        Packages = new[] { "0603", "0805", "1206", "1210", "1411", "2312", "2917", "2824", "2910", "1507",
                           "CASE-A-3216-18(mm)", "CASE-A-3216-16(mm)", "CASE-B-3528-21(mm)", "CASE-B-3528-19(mm)",
                           "CASE-C-6032-28(mm)", "CASE-D-7343-31(mm)", "CASE-E-7343-43(mm)" },
      },
      new PassiveType {
        Label = "Aluminium electrolytic (SMD)", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Aluminum Electrolytic Capacitors - SMD",
        Packages = new[] { "SMD,D4xL5.4mm", "SMD,D4xL5.5mm", "SMD,D4xL5.8mm", "SMD,D5xL5.4mm", "SMD,D5xL5.5mm",
                           "SMD,D5xL5.7mm", "SMD,D5xL5.8mm", "SMD,D6.3xL4.5mm", "SMD,D6.3xL5.4mm", "SMD,D6.3xL5.5mm",
                           "SMD,D6.3xL5.7mm", "SMD,D6.3xL5.8mm", "SMD,D6.3xL6.1mm", "SMD,D6.3xL7.7mm", "SMD,D6.3xL8mm",
                           "SMD,D8xL6.2mm", "SMD,D8xL6.5mm", "SMD,D8xL10mm", "SMD,D8xL10.2mm", "SMD,D8xL10.5mm",
                           "SMD,D10xL10mm", "SMD,D10xL10.2mm", "SMD,D10xL10.5mm", "SMD,D12.5xL13.5mm", "SMD,D16xL16.5mm" },
      },
      new PassiveType {
        Label = "Polymer aluminium", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Polymer Aluminum Capacitors",
        Packages = new[] { "SMD,D6.3xL5.8mm", "SMD,D6.3xL5.9mm", "SMD,D6.3xL6mm", "SMD,D6.3xL7.7mm", "SMD,D6.3xL8mm",
                           "SMD,D8xL7mm", "SMD,D8xL12mm", "SMD,D10xL10mm", "SMD,D10xL12.7mm", "SMD,7.3x4.3mm",
                           "SMD,4.3x7.3mm" },
      },
      new PassiveType {
        Label = "Inductors (SMD)", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Inductors (SMD)",
        Packages = new[] { "01005", "0201", "0402", "0603", "0805", "1206", "1210", "1008", "1812", "0806", "03015",
                           "SMD,1.8x1mm", "SMD,2.9x2.5mm", "SMD,2.9x2.8mm", "SMD,3x3mm", "SMD,4.5x3.6mm" },
      },
      new PassiveType {
        Label = "Power inductors", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Power Inductors",
        Packages = new[] { "0402", "0603", "0805", "0806", "1007", "1008", "1210", "1212", "1616", "1812", "2424",
                           "SMD,2.5x2.5mm", "SMD,2.9x2.7mm", "SMD,3x3mm", "SMD,4x4mm", "SMD,4.5x4mm", "SMD,4.7x4.7mm",
                           "SMD,5x5mm", "SMD,5.8x5.2mm", "SMD,6x6mm", "SMD,7x7mm", "SMD,7.3x7.3mm", "SMD,7.8x7mm",
                           "SMD,8x8mm", "SMD,10x10mm", "SMD,12x12mm", "SMD,12.5x12.5mm", "SMD,13.2x6.4mm" },
      },
      new PassiveType {
        Label = "Moulded power inductors", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Molding Power Inductors",
        Packages = new[] { "0603", "0805", "0806", "1008", "1210", "SMD,3x3mm", "SMD,4x4mm", "SMD,4.1x4.1mm",
                           "SMD,4.4x4.2mm", "SMD,4.5x4.1mm", "SMD,5.2x5mm", "SMD,5.4x5.2mm", "SMD,5.5x5.3mm",
                           "SMD,5.7x5.2mm", "SMD,6.6x6.4mm", "SMD,7x6.6mm", "SMD,7.1x6.6mm", "SMD,7.3x6.6mm",
                           "SMD,7.7x6.6mm", "SMD,8.5x8mm", "SMD,11x10mm", "SMD,11.5x10mm", "SMD,13.5x12.6mm" },
      },
      new PassiveType {
        Label = "Ferrite beads", Family = PassiveFamily.FerriteBead, FirstCategory = "Filters",
        SecondCategory = "Ferrite Beads",
        Packages = new[] { "01005", "0201", "0402", "0603", "0805", "1206", "1210", "0806", "1008", "1806", "1812", "2220" },
      },
    };

    public static PassiveType[] Of(PassiveFamily family) => All.Where(t => t.Family == family).ToArray();
  }

  /// <summary>Filters for a resistor, capacitor, inductor or ferrite bead search. Null means "any".</summary>
  public sealed class PassiveQuery {
    public PassiveType Type { get; set; }

    /// <summary>Ohms, farads, henries, or ohms of impedance at 100 MHz for ferrite beads.</summary>
    public double? Value { get; set; }

    /// <summary>Package groups (<see cref="PackageGroups.Key"/>); empty means any package.</summary>
    public List<string> Packages { get; set; } = new List<string>();

    /// <summary>Tolerances as JLCPCB shows them, e.g. "±1%"; empty means any.</summary>
    public List<string> Tolerances { get; set; } = new List<string>();

    /// <summary>Minimum power (W), voltage (V) or current (A), depending on the family.</summary>
    public double? MinRating { get; set; }

    /// <summary>Dielectrics ("X7R", "C0G") for capacitors, TCRs ("±100ppm/℃") for resistors; empty means any.</summary>
    public List<string> Grades { get; set; } = new List<string>();

    public bool InStockOnly { get; set; } = true;
    public bool BasicOnly { get; set; }
    public JlcSort Sort { get; set; }

    public PassiveFamily Family => Type.Family;
  }

  /// <summary>Value, rating and filter rules for resistors, capacitors, inductors and beads.</summary>
  public static class PassiveSpecs {
    /// <summary>Orders parts the way <paramref name="sort"/> asks (used after client-side filtering).</summary>
    public static IEnumerable<JlcPart> Order(IEnumerable<JlcPart> parts, JlcSort sort) => sort switch {
      JlcSort.StockHighToLow => parts.OrderByDescending(p => p.Stock),
      JlcSort.PriceLowToHigh => parts.OrderBy(p => p.UnitPrice ?? double.MaxValue),
      JlcSort.PriceHighToLow => parts.OrderByDescending(p => p.UnitPrice ?? -1),
      _ => parts.OrderByDescending(p => p.IsBasic).ThenByDescending(p => p.IsPreferred)
                .ThenByDescending(p => p.Stock),
    };

    /// <summary>The value as JLCPCB writes it, used as the search keyword.</summary>
    public static string Keyword(PassiveQuery q) {
      if (!q.Value.HasValue) {
        return null;
      }
      return q.Family switch {
        PassiveFamily.Resistor or PassiveFamily.FerriteBead => EngValue.JlcResistance(q.Value.Value),
        PassiveFamily.Capacitor => EngValue.FormatCapacitance(q.Value.Value),
        _ => EngValue.FormatInductance(q.Value.Value),
      };
    }

    /// <summary>The part's primary value in base units (ohms, farads, henries).</summary>
    public static double? PrimaryValue(JlcPart p, PassiveFamily family) => family switch {
      PassiveFamily.Resistor => EngValue.Parse(p.Attr("Resistance")),
      PassiveFamily.Capacitor => EngValue.Parse(p.Attr("Capacitance")),
      PassiveFamily.Inductor => EngValue.Parse(p.Attr("Inductance")),
      _ => EngValue.Parse(p.Attr("Impedance @ Frequency")?.Split('@')[0]),
    };

    /// <summary>The rating the "≥" filter compares: power, voltage or current.</summary>
    public static string Rating(JlcPart p, PassiveFamily family) => family switch {
      PassiveFamily.Resistor => p.Attr("Power(Watts)"),
      PassiveFamily.Capacitor => p.Attr("Voltage Rating", "Voltage Rated"),
      _ => p.Attr("Current Rating", "Rated Current"),
    };

    /// <summary>The second spec column: TCR, dielectric or ESR, DC resistance.</summary>
    public static string Grade(JlcPart p, PassiveFamily family) => family switch {
      PassiveFamily.Resistor => p.Attr("Temperature Coefficient"),
      PassiveFamily.Capacitor => p.Attr("Temperature Coefficient") ?? p.Attr("Equivalent Series Resistance(ESR)"),
      _ => p.Attr("DC Resistance(DCR)"),
    };

    /// <summary>Applies the filters that a keyword search cannot express exactly.</summary>
    public static bool Matches(JlcPart p, PassiveQuery q) {
      if (q.Value.HasValue) {
        double? v = PrimaryValue(p, q.Family);
        if (!v.HasValue || !NearlyEqual(v.Value, q.Value.Value)) {
          return false;
        }
      }
      if (q.Packages.Count > 0 && !q.Packages.Select(PackageGroups.Key).Contains(PackageGroups.Key(p.Package))) {
        return false;
      }
      if (q.Tolerances.Count > 0 &&
          !q.Tolerances.Select(EngValue.Tolerance).Contains(EngValue.Tolerance(p.Attr("Tolerance")))) {
        return false;
      }
      if (q.MinRating.HasValue && !(EngValue.ParseQuantity(Rating(p, q.Family)) >= q.MinRating.Value * (1 - 1e-9))) {
        return false;
      }
      if (q.Grades.Count > 0) {
        string grade = p.Attr("Temperature Coefficient");
        bool ok = q.Family == PassiveFamily.Resistor
            ? q.Grades.Any(g => EngValue.TempCoefficient(grade) is { } t && t == EngValue.TempCoefficient(g))
            : q.Grades.Any(g => EngValue.Dielectric(grade) is { } d && d == EngValue.Dielectric(g));
        if (!ok) {
          return false;
        }
      }
      return true;
    }

    private static bool NearlyEqual(double a, double b) =>
        Math.Abs(a - b) <= Math.Max(Math.Abs(a), Math.Abs(b)) * 1e-6;
  }
}

namespace EasyEDA_Loader {
  /// <summary>
  /// JLCPCB spells many chip sizes several ways: "0402", "R0402", "C0402", "402",
  /// "0402 (1005 Metric)", "0402(1005metric)". They are one size, so the filters show and match
  /// them as one entry. Every other package is its own entry.
  /// </summary>
  public static class PackageGroups {
    // Imperial chip size → metric size, for the "(1005 Metric)" spellings.
    private static readonly Dictionary<string, string[]> Metric = new Dictionary<string, string[]> {
      ["008004"] = new[] { "0201" },
      ["01005"] = new[] { "0402" },
      ["0201"] = new[] { "0603" },
      ["0402"] = new[] { "1005" },
      ["0603"] = new[] { "1608" },
      ["0805"] = new[] { "2012" },
      ["0806"] = new[] { "2016" },
      ["1008"] = new[] { "2520" },
      ["1206"] = new[] { "3216" },
      ["1210"] = new[] { "3225" },
      ["1806"] = new[] { "4516" },
      ["1808"] = new[] { "4520" },
      ["1812"] = new[] { "4532" },
      ["2010"] = new[] { "5025" },
      ["2220"] = new[] { "5750" },
      ["2225"] = new[] { "5664", "5764" },
      ["2512"] = new[] { "6332" },
      ["0306"] = new[] { "0816" },
      ["0405"] = new[] { "1012" },
      ["0508"] = new[] { "1220" },
      ["0612"] = new[] { "1632" },
      ["1020"] = new[] { "2550" },
      ["1218"] = new[] { "3246" },
      ["1825"] = new[] { "4564" },
    };

    private static readonly System.Text.RegularExpressions.Regex Chip = new System.Text.RegularExpressions.Regex(
        @"^[RCL]?(\d{4,6})(\s*\(\s*\d{4}\s*metric\s*\))?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Three-digit spellings JLCPCB uses for a few sizes.
    private static readonly Dictionary<string, string> Short = new Dictionary<string, string> {
      ["201"] = "0201",
      ["402"] = "0402",
      ["603"] = "0603",
      ["805"] = "0805",
    };

    /// <summary>The entry a package belongs to: the plain chip size, or the package itself.</summary>
    public static string Key(string package) {
      string text = package?.Trim();
      if (string.IsNullOrEmpty(text)) {
        return text;
      }
      if (Short.TryGetValue(text, out string size)) {
        return size;
      }
      var m = Chip.Match(text);
      return m.Success ? m.Groups[1].Value : text;
    }

    /// <summary>
    /// Every JLCPCB spelling of the given entries, for the search request (which matches exact
    /// names). Results are also checked with <see cref="Key"/>, so a spelling missing here only
    /// means fewer results from JLCPCB, never a wrong one.
    /// </summary>
    public static List<string> Aliases(IEnumerable<string> keys) {
      var list = new List<string>();
      foreach (string key in keys.Select(Key).Where(k => !string.IsNullOrEmpty(k)).Distinct()) {
        list.Add(key);
        if (!Chip.IsMatch(key) || key.Length < 4) {
          continue;
        }
        list.AddRange(new[] { "R" + key, "C" + key, "L" + key });
        list.AddRange(Short.Where(s => s.Value == key).Select(s => s.Key));
        if (Metric.TryGetValue(key, out var metrics)) {
          foreach (string metric in metrics) {
            list.AddRange(new[] {
              $"{key} ({metric} Metric)", $"{key}({metric}metric)", $"{key}({metric}Metric)", $"{key} ({metric} metric)",
            });
          }
        }
      }
      return list.Distinct().ToList();
    }
  }
}
