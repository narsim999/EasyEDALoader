using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyEDA_Loader {
  /// <summary>A part already in the user's library.</summary>
  public sealed class LibraryEntry {
    public string Name { get; set; }
    public string Description { get; set; }
    public string Comment { get; set; }
    public string Lcsc { get; set; }
    public string Mpn { get; set; }
    public string Manufacturer { get; set; }
    public string PartClass { get; set; }
    public string Footprint { get; set; }

    /// <summary>Live JLCPCB data, once looked up.</summary>
    public JlcPart Live { get; set; }

    public string Category => LibraryCatalog.CategoryOf(Name);
    public double? Value => LibraryCatalog.ValueOf(Name);
    public int? Stock => Live?.Stock;
    public double? UnitPrice => Live?.UnitPrice;
  }

  public enum LibrarySort {
    Name,
    Value,
    StockHighToLow,
    PriceLowToHigh,
  }

  /// <summary>
  /// Search, filters and sorting for the My Library tab. Names follow the plugin's format
  /// (CAP_100nF_10%_50V_X7R_0402), so "cap 100n 0402" or "res_4k7" find parts the way they are
  /// named. Pure logic, unit tested.
  /// </summary>
  public static class LibraryCatalog {
    public const string AnyCategory = "All categories";

    /// <summary>Categories by the first part of the name, in the order the tab lists them.</summary>
    public static readonly (string Prefix, string Category)[] Categories = {
      ("RES", "Resistors"),
      ("CAP", "Capacitors"),
      ("IND", "Inductors"),
      ("FB", "Ferrite beads"),
      ("DIODE", "Diodes"),
      ("SCHOTTKY", "Diodes"),
      ("ZENER", "Diodes"),
      ("TVS", "Diodes"),
      ("LED", "LEDs"),
      ("MOSFET", "Transistors"),
      ("BJT", "Transistors"),
      ("IC", "ICs"),
    };

    public static string CategoryOf(string name) {
      string first = Segments(name).FirstOrDefault() ?? "";
      foreach (var (prefix, category) in Categories) {
        if (first.Equals(prefix, StringComparison.OrdinalIgnoreCase)) {
          return category;
        }
      }
      return "Other";
    }

    public static IEnumerable<string> CategoryNames() =>
        new[] { AnyCategory }.Concat(Categories.Select(c => c.Category).Distinct()).Concat(new[] { "Other" });

    /// <summary>The value in a passive's name (CAP_100nF_… → 1e-7), or null.</summary>
    public static double? ValueOf(string name) {
      var parts = Segments(name).ToList();
      if (parts.Count < 2) {
        return null;
      }
      string category = CategoryOf(name);
      if (category != "Resistors" && category != "Capacitors" && category != "Inductors" && category != "Ferrite beads") {
        return null;
      }
      return EngValue.Parse(parts[1].Split('@')[0]);
    }

    /// <summary>True when every word of <paramref name="query"/> matches the entry.</summary>
    public static bool Matches(LibraryEntry entry, string query) {
      if (string.IsNullOrWhiteSpace(query)) {
        return true;
      }
      var segments = Segments(entry.Name).ToList();
      foreach (string token in query.Split(new[] { ' ', '_', '\t' }, StringSplitOptions.RemoveEmptyEntries)) {
        bool hit;
        if (IsValue(token)) {
          // "10n" must find 10nF, not 100nF: values compare by value, never by prefix.
          hit = segments.Any(s => SameValue(s, token)) || Contains(entry.Mpn, token) || Contains(entry.Lcsc, token);
        } else {
          hit = segments.Any(s => s.StartsWith(token, StringComparison.OrdinalIgnoreCase)) ||
                Contains(entry.Mpn, token) || Contains(entry.Lcsc, token) || Contains(entry.Footprint, token) ||
                Contains(entry.Manufacturer, token) || Contains(entry.Description, token);
        }
        if (!hit) {
          return false;
        }
      }
      return true;
    }

    /// <summary>
    /// The entries matching the search words and every filter. An empty filter list means any;
    /// several choices in one filter mean any of them (0402 or 0603).
    /// </summary>
    public static IEnumerable<LibraryEntry> Filter(IEnumerable<LibraryEntry> entries, string query,
                                                   IReadOnlyCollection<string> categories,
                                                   IReadOnlyCollection<string> packages,
                                                   IReadOnlyCollection<string> classes, bool inStockOnly) {
      var categorySet = new HashSet<string>((categories ?? Array.Empty<string>()).Where(c => c != AnyCategory));
      var packageSet = new HashSet<string>((packages ?? Array.Empty<string>()).Select(PackageGroups.Key),
                                           StringComparer.OrdinalIgnoreCase);
      var classSet = new HashSet<string>((classes ?? Array.Empty<string>()).Where(c => c != "Any"),
                                         StringComparer.OrdinalIgnoreCase);
      return entries.Where(e => Matches(e, query))
                    .Where(e => categorySet.Count == 0 || categorySet.Contains(e.Category))
                    .Where(e => packageSet.Count == 0 || packageSet.Contains(PackageOf(e) ?? ""))
                    .Where(e => classSet.Count == 0 || classSet.Contains((e.Live?.PartClass ?? ClassOf(e.PartClass)) ?? ""))
                    .Where(e => !inStockOnly || (e.Live != null && e.Live.Stock > 0));
    }

    /// <summary>
    /// The entry's package: JLCPCB's, once looked up, otherwise the last part of its name
    /// ("CAP_100nF_10%_50V_X7R_0402" → 0402); chip sizes in their plain form.
    /// </summary>
    public static string PackageOf(LibraryEntry e) => PackageGroups.Key(e.Live?.Package ?? Segments(e.Name).LastOrDefault());

    /// <summary>The packages in the library, most used first, for the package filter.</summary>
    public static List<string> Packages(IEnumerable<LibraryEntry> entries) =>
        entries.Select(PackageOf).Where(p => !string.IsNullOrEmpty(p))
               .GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
               .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, NaturalComparer.Instance)
               .Select(g => g.Key).ToList();

    public static IEnumerable<LibraryEntry> Sort(IEnumerable<LibraryEntry> entries, LibrarySort sort) => sort switch {
      LibrarySort.Value => entries.OrderBy(e => e.Category).ThenBy(e => e.Value ?? double.MaxValue)
                                  .ThenBy(e => e.Name, NaturalComparer.Instance),
      LibrarySort.StockHighToLow => entries.OrderByDescending(e => e.Stock ?? -1).ThenBy(e => e.Name, NaturalComparer.Instance),
      LibrarySort.PriceLowToHigh => entries.OrderBy(e => e.UnitPrice ?? double.MaxValue).ThenBy(e => e.Name, NaturalComparer.Instance),
      _ => entries.OrderBy(e => e.Name, NaturalComparer.Instance),
    };

    /// <summary>"Basic Part" / "Extended Part" (stored parameter) → "Basic" / "Extended".</summary>
    public static string ClassOf(string stored) {
      if (string.IsNullOrWhiteSpace(stored)) {
        return null;
      }
      string s = stored.Trim();
      return s.StartsWith("Basic", StringComparison.OrdinalIgnoreCase) ? "Basic"
          : s.StartsWith("Preferred", StringComparison.OrdinalIgnoreCase) ? "Preferred"
          : s.StartsWith("Extended", StringComparison.OrdinalIgnoreCase) ? "Extended" : s;
    }

    private static IEnumerable<string> Segments(string name) =>
        (name ?? "").Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);

    private static bool Contains(string text, string token) =>
        !string.IsNullOrEmpty(text) && text.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>A query word that is a number with an optional prefix and unit: "10n", "4k7", "50V".</summary>
    private static bool IsValue(string token) =>
        (char.IsDigit(token[0]) || token[0] == '.') && EngValue.Parse(token).HasValue;

    /// <summary>"4k7" and "4.7k", "100n" and "100nF" are the same value.</summary>
    private static bool SameValue(string segment, string token) {
      double? a = EngValue.Parse(segment.Split('@')[0]), b = EngValue.Parse(token);
      return a.HasValue && b.HasValue && Math.Abs(a.Value - b.Value) <= Math.Max(Math.Abs(a.Value), Math.Abs(b.Value)) * 1e-6;
    }
  }
}
