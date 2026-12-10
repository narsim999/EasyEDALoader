using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JLCeebs {
  /// <summary>A component on the PCB, as needed for the pick-and-place file.</summary>
  public sealed class Placement {
    public string Designator { get; set; }
    public string Comment { get; set; }
    public string Footprint { get; set; }

    /// <summary>
    /// The point JLCPCB places the part by, mm from the board origin: the footprint origin for
    /// EasyEDA footprints, otherwise the centre of the soldered pads.
    /// </summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; }
    public bool Bottom { get; set; }

    /// <summary>The footprint comes from this plugin's library, i.e. it is EasyEDA's footprint for the part.</summary>
    public bool EasyedaFootprint { get; set; }
  }

  /// <summary>A pick-and-place row and why it may need checking in JLCPCB's preview.</summary>
  public sealed class PlacementRow {
    public Placement Source { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; }
    public string Check { get; set; }
  }

  /// <summary>A rotation/offset fix for footprints whose name matches a pattern.</summary>
  public sealed class RotationRule {
    public Regex Pattern { get; set; }
    public double Rotation { get; set; }
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
  }

  /// <summary>
  /// The BOM and pick-and-place (CPL) files JLCPCB's assembly upload expects. Column names and
  /// limits follow kicad-jlcpcb-tools (MIT), which has been used for many JLCPCB orders. Pure
  /// logic, unit tested.
  /// </summary>
  public static class AssemblyFiles {
    /// <summary>
    /// A file name stem JLCPCB's uploader accepts: it refuses names containing the words
    /// eval, copy, convert or confirm, and special characters.
    /// </summary>
    public static string UploadSafeStem(string name) {
      string stem = Regex.Replace(name ?? "", "eval|copy|convert|confirm", "", RegexOptions.IgnoreCase);
      stem = Regex.Replace(stem, "[^A-Za-z0-9_-]+", "_");
      stem = Regex.Replace(stem, "_{2,}", "_").Trim('_', '-');
      return stem.Length == 0 ? "Project" : stem;
    }

    /// <summary>The rules file written the first time, explaining the format.</summary>
    public const string RulesTemplate =
        "# Rotation and position fixes for the JLCPCB pick-and-place file.\r\n" +
        "# One rule per line: footprint name pattern (regular expression), degrees to add\r\n" +
        "# (counter-clockwise), and optionally an X,Y offset in mm in the footprint's own axes.\r\n" +
        "# The longest match wins. Rules apply to top-side parts only. Example:\r\n" +
        "#   ^SOT-23,180\r\n" +
        "Pattern,Rotation,Offset X,Offset Y\r\n";

    /// <summary>JLCPCB rejects a BOM line longer than this many bytes.</summary>
    public const int MaxLineBytes = 2048;

    public static readonly string[] BomHeader = { "Comment", "Designator", "Footprint", "LCSC", "Quantity" };
    public static readonly string[] CplHeader = { "Designator", "Val", "Package", "Mid X", "Mid Y", "Rotation", "Layer" };

    /// <summary>
    /// The BOM file. A line whose designator list would be too long for JLCPCB is split into
    /// several lines with the same part.
    /// </summary>
    public static string Bom(IEnumerable<BomLine> lines) {
      var text = new StringBuilder();
      text.Append(Csv.Line(BomHeader));
      foreach (var line in lines) {
        foreach (var chunk in SplitDesignators(line)) {
          text.Append(Csv.Line(BomCells(line, chunk)));
        }
      }
      return text.ToString();
    }

    private static string[] BomCells(BomLine line, IReadOnlyList<string> designators) => new[] {
      line.Comment ?? "", string.Join(",", designators), line.Footprint ?? "", line.Lcsc ?? "",
      designators.Count.ToString(CultureInfo.InvariantCulture),
    };

    private static IEnumerable<List<string>> SplitDesignators(BomLine line) {
      var chunk = new List<string>();
      foreach (string designator in line.Designators) {
        chunk.Add(designator);
        if (chunk.Count > 1 && Csv.Bytes(BomCells(line, chunk)) > MaxLineBytes) {
          chunk.RemoveAt(chunk.Count - 1);
          yield return chunk;
          chunk = new List<string> { designator };
        }
      }
      if (chunk.Count > 0) {
        yield return chunk;
      }
    }

    /// <summary>
    /// Pick-and-place rows. A rule from <paramref name="rules"/> (the longest pattern match on the
    /// footprint name) corrects rotation and position of top-side parts; offsets are millimetres in
    /// the footprint's own axes (X right, Y up, as in Altium's footprint editor). Rows are flagged for checking in JLCPCB's
    /// preview unless the footprint is EasyEDA's own for the part (JLCPCB places parts by the same
    /// footprints) or a rule covers it; bottom-side parts are always flagged.
    /// </summary>
    public static List<PlacementRow> Placements(IEnumerable<Placement> placements, IReadOnlyList<RotationRule> rules) {
      var rows = new List<PlacementRow>();
      foreach (var p in placements.OrderBy(p => p.Designator, NaturalComparer.Instance)) {
        // Bottom-side angles are mirrored in ways that differ between tools, so no rule is applied
        // there: the row keeps Altium's own rotation (as Altium's pick-and-place file does) and is
        // always flagged.
        var rule = p.Bottom ? null : Match(rules, p.Footprint);
        double rotation = p.Rotation + (rule?.Rotation ?? 0);
        double x = p.X, y = p.Y;
        if (rule != null && (rule.OffsetX != 0 || rule.OffsetY != 0)) {
          // Offsets are in the footprint's own axes; turn them with the part (counter-clockwise).
          double a = p.Rotation * Math.PI / 180;
          x += rule.OffsetX * Math.Cos(a) - rule.OffsetY * Math.Sin(a);
          y += rule.OffsetX * Math.Sin(a) + rule.OffsetY * Math.Cos(a);
        }
        string check = p.Bottom ? "bottom side: check rotation in JLCPCB's preview"
            : rule != null ? null
            : p.EasyedaFootprint ? null
            : "own footprint: check rotation in JLCPCB's preview";
        rows.Add(new PlacementRow { Source = p, X = x, Y = y, Rotation = Normalise(rotation), Check = check });
      }
      return rows;
    }

    public static string Cpl(IEnumerable<PlacementRow> rows) {
      var text = new StringBuilder();
      text.Append(Csv.Line(CplHeader));
      foreach (var row in rows) {
        text.Append(Csv.Line(new[] {
          row.Source.Designator, row.Source.Comment ?? "", row.Source.Footprint ?? "",
          Mm(row.X), Mm(row.Y), row.Rotation.ToString("0.###", CultureInfo.InvariantCulture),
          row.Source.Bottom ? "bottom" : "top",
        }));
      }
      return text.ToString();
    }

    /// <summary>
    /// Reads rotation rules in the kicad-jlcpcb-tools CSV format: Pattern,Rotation[,Offset X,Offset Y];
    /// lines starting with # are comments.
    /// The whole file is rejected (with the line number) if any row is invalid.
    /// </summary>
    public static List<RotationRule> ReadRules(string text) {
      var rules = new List<RotationRule>();
      var rows = Csv.Parse(text ?? "");
      for (int i = 0; i < rows.Count; ++i) {
        var cells = rows[i];
        if (cells.All(string.IsNullOrWhiteSpace) || cells[0].TrimStart().StartsWith("#", StringComparison.Ordinal)) {
          continue;  // Blank lines and # comments.
        }
        if (cells[0].Trim().Equals("Pattern", StringComparison.OrdinalIgnoreCase)) {
          continue;  // The header row.
        }
        if (cells.Count < 2) {
          throw new FormatException($"line {i + 1}: expected Pattern,Rotation");
        }
        Regex pattern;
        try {
          pattern = new Regex(cells[0].Trim(), RegexOptions.CultureInvariant);
        } catch (ArgumentException ex) {
          throw new FormatException($"line {i + 1}: invalid pattern ({ex.Message})");
        }
        rules.Add(new RotationRule {
          Pattern = pattern,
          Rotation = Number(cells, 1, i, required: true),
          OffsetX = Number(cells, 2, i, required: false),
          OffsetY = Number(cells, 3, i, required: false),
        });
      }
      return rules;
    }

    private static double Number(List<string> cells, int index, int line, bool required) {
      if (index >= cells.Count || string.IsNullOrWhiteSpace(cells[index])) {
        if (required) {
          throw new FormatException($"line {line + 1}: missing value");
        }
        return 0;
      }
      if (!double.TryParse(cells[index].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ||
          double.IsNaN(v) || double.IsInfinity(v)) {
        throw new FormatException($"line {line + 1}: '{cells[index]}' is not a number");
      }
      return v;
    }

    private static RotationRule Match(IReadOnlyList<RotationRule> rules, string footprint) {
      if (rules == null || string.IsNullOrEmpty(footprint)) {
        return null;
      }
      RotationRule best = null;
      int bestLength = -1;
      foreach (var rule in rules) {
        var m = rule.Pattern.Match(footprint);
        if (m.Success && m.Length > bestLength) {
          best = rule;
          bestLength = m.Length;
        }
      }
      return best;
    }

    private static double Normalise(double degrees) {
      double r = degrees % 360;
      if (r < 0) {
        r += 360;
      }
      return Math.Abs(r - 360) < 1e-9 ? 0 : Math.Round(r, 3);
    }

    private static string Mm(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
  }

  /// <summary>Minimal RFC 4180 CSV reading and writing.</summary>
  public static class Csv {
    public static string Line(IEnumerable<string> cells) =>
        string.Join(",", cells.Select(Quote)) + "\r\n";

    /// <summary>UTF-8 length of a line as written, without its line break.</summary>
    public static int Bytes(IEnumerable<string> cells) => Encoding.UTF8.GetByteCount(Line(cells)) - 2;

    private static string Quote(string cell) {
      cell ??= "";
      return cell.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
    }

    /// <summary>Rows of cells. Quoted cells may contain commas, quotes and line breaks.</summary>
    public static List<List<string>> Parse(string text, char separator = ',') {
      var rows = new List<List<string>>();
      var row = new List<string>();
      var cell = new StringBuilder();
      bool quoted = false, any = false;
      for (int i = 0; i < text.Length; ++i) {
        char c = text[i];
        if (quoted) {
          if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') {
            cell.Append('"');
            ++i;
          } else if (c == '"') {
            quoted = false;
          } else {
            cell.Append(c);
          }
          continue;
        }
        if (c == '"' && cell.Length == 0) {
          quoted = true;
          any = true;
        } else if (c == separator) {
          row.Add(cell.ToString());
          cell.Clear();
          any = true;
        } else if (c == '\r' || c == '\n') {
          if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') {
            ++i;
          }
          row.Add(cell.ToString());
          cell.Clear();
          rows.Add(row);
          row = new List<string>();
          any = false;
        } else {
          cell.Append(c);
          any = true;
        }
      }
      if (any || cell.Length > 0) {
        row.Add(cell.ToString());
        rows.Add(row);
      }
      return rows;
    }

    /// <summary>Writes UTF-8 without a byte-order mark, as JLCPCB's uploader expects.</summary>
    public static void Write(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));
  }
}
