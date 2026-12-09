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
    public string Package { get; set; }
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

    private static readonly string[] ChipSizes = { "0201", "0402", "0603", "0805", "1206", "1210", "1812", "2010", "2512" };

    public static readonly PassiveType[] All = {
      new PassiveType {
        Label = "Chip resistors (SMD)", Family = PassiveFamily.Resistor, FirstCategory = "Resistors",
        SecondCategory = "Chip Resistor - Surface Mount", Packages = ChipSizes,
      },
      new PassiveType {
        Label = "Ceramic MLCC (SMD)", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Multilayer Ceramic Capacitors MLCC - SMD/SMT", HasDielectric = true,
        Packages = new[] { "0201", "0402", "0603", "0805", "1206", "1210", "1812" },
      },
      new PassiveType {
        Label = "Tantalum", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Tantalum Capacitors",
        Packages = new[] { "CASE-A-3216-18(mm)", "CASE-A-3216-16(mm)", "CASE-B-3528-21(mm)", "CASE-B-3528-19(mm)",
                           "CASE-C-6032-28(mm)", "CASE-D-7343-31(mm)", "CASE-E-7343-43(mm)" },
      },
      new PassiveType {
        Label = "Aluminium electrolytic (SMD)", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Aluminum Electrolytic Capacitors - SMD",
        Packages = new[] { "SMD,D4xL5.4mm", "SMD,D5xL5.4mm", "SMD,D6.3xL5.4mm", "SMD,D6.3xL7.7mm",
                           "SMD,D8xL10.5mm", "SMD,D10xL10.5mm" },
      },
      new PassiveType {
        Label = "Polymer aluminium", Family = PassiveFamily.Capacitor, FirstCategory = "Capacitors",
        SecondCategory = "Polymer Aluminum Capacitors",
        Packages = new[] { "SMD,D6.3xL5.9mm", "SMD,D6.3xL6mm", "SMD,D6.3xL7.7mm", "SMD,D10xL10mm" },
      },
      new PassiveType {
        Label = "Inductors (SMD)", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Inductors (SMD)", Packages = new[] { "0201", "0402", "0603", "0805", "1206" },
      },
      new PassiveType {
        Label = "Power inductors", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Power Inductors",
        Packages = new[] { "0603", "0805", "1008", "1210", "SMD,3x3mm", "SMD,4x4mm", "SMD,5x5mm", "SMD,6x6mm", "SMD,8x8mm" },
      },
      new PassiveType {
        Label = "Moulded power inductors", Family = PassiveFamily.Inductor, FirstCategory = "Inductors, Coils, Chokes",
        SecondCategory = "Molding Power Inductors",
        Packages = new[] { "1008", "1210", "SMD,4.4x4.2mm", "SMD,5.4x5.2mm", "SMD,7x6.6mm", "SMD,11.5x10mm" },
      },
      new PassiveType {
        Label = "Ferrite beads", Family = PassiveFamily.FerriteBead, FirstCategory = "Filters",
        SecondCategory = "Ferrite Beads", Packages = new[] { "0201", "0402", "0603", "0805", "1206" },
      },
    };

    public static PassiveType[] Of(PassiveFamily family) => All.Where(t => t.Family == family).ToArray();
  }

  /// <summary>Filters for a resistor, capacitor, inductor or ferrite bead search. Null means "any".</summary>
  public sealed class PassiveQuery {
    public PassiveType Type { get; set; }

    /// <summary>Ohms, farads, henries, or ohms of impedance at 100 MHz for ferrite beads.</summary>
    public double? Value { get; set; }
    public string Package { get; set; }

    /// <summary>Tolerance as JLCPCB shows it, e.g. "±1%".</summary>
    public string Tolerance { get; set; }

    /// <summary>Minimum power (W), voltage (V) or current (A), depending on the family.</summary>
    public double? MinRating { get; set; }

    /// <summary>Dielectric ("X7R", "C0G") for capacitors, TCR ("±100ppm/℃") for resistors.</summary>
    public string Grade { get; set; }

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
      if (!string.IsNullOrEmpty(q.Package) &&
          !string.Equals(p.Package, q.Package, StringComparison.OrdinalIgnoreCase)) {
        return false;
      }
      if (!string.IsNullOrEmpty(q.Tolerance) &&
          EngValue.Tolerance(p.Attr("Tolerance")) != EngValue.Tolerance(q.Tolerance)) {
        return false;
      }
      if (q.MinRating.HasValue && !(EngValue.ParseQuantity(Rating(p, q.Family)) >= q.MinRating.Value * (1 - 1e-9))) {
        return false;
      }
      if (!string.IsNullOrEmpty(q.Grade)) {
        string grade = p.Attr("Temperature Coefficient");
        bool ok = q.Family == PassiveFamily.Resistor
            ? EngValue.TempCoefficient(grade) == EngValue.TempCoefficient(q.Grade)
            : EngValue.Dielectric(grade) == EngValue.Dielectric(q.Grade);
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
