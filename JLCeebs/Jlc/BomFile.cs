using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace JLCeebs {
  /// <summary>
  /// Finds the LCSC part numbers in a BOM file: CSV, TSV, text or Excel (.xlsx). Only the column
  /// whose header names it ("LCSC", "LCSC Part #", "JLCPCB Part #", "Supplier Part") is read:
  /// capacitor designators such as C12 look exactly like LCSC numbers, so a file without such a
  /// column is refused rather than guessed at. Pure logic, unit tested.
  /// </summary>
  public static class BomFile {
    private static readonly Regex Code = new Regex(@"^C\d{2,}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Header = new Regex(@"lcsc|jlc|supplier\s*part", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The LCSC numbers in the file, upper case, each once, in file order.</summary>
    public static List<string> ReadCodes(string path) {
      var rows = Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
          ? ReadXlsx(path)
          : ReadText(File.ReadAllText(path, Encoding.UTF8));
      return Codes(rows);
    }

    /// <summary>
    /// The codes in the LCSC column. The header row is the first of the top ten rows with a
    /// matching column; when several columns match ("JLCPCB Part Class", "LCSC Part #"), the one
    /// holding the most LCSC numbers is used.
    /// </summary>
    public static List<string> Codes(List<List<string>> rows) {
      for (int r = 0; r < Math.Min(rows.Count, 10); ++r) {
        var columns = Enumerable.Range(0, rows[r].Count)
            .Where(i => rows[r][i] != null && Header.IsMatch(rows[r][i]) && !Code.IsMatch(rows[r][i].Trim()))
            .ToList();
        if (columns.Count == 0) {
          continue;
        }
        var body = rows.Skip(r + 1).ToList();
        return columns.Select(c => CodesIn(body, c)).OrderByDescending(codes => codes.Count).First();
      }
      throw new FormatException(
          "No LCSC column found. Name the column LCSC, LCSC Part #, JLCPCB Part # or Supplier Part.");
    }

    private static List<string> CodesIn(List<List<string>> rows, int column) {
      var found = new List<string>();
      foreach (string cell in rows.Select(row => column < row.Count ? row[column] : null).Where(c => c != null)) {
        // A cell may hold several numbers ("C1525, C307331").
        foreach (string token in Regex.Split(cell, @"[\s,;/]+")) {
          string t = token.Trim().ToUpperInvariant();
          if (Code.IsMatch(t) && !found.Contains(t)) {
            found.Add(t);
          }
        }
      }
      return found;
    }

    /// <summary>CSV, or tab/semicolon separated when the first line has more of those than commas.</summary>
    public static List<List<string>> ReadText(string text) {
      string first = text.Split('\n')[0];
      char separator = new[] { ',', '\t', ';' }.OrderByDescending(c => first.Count(x => x == c)).First();
      return Csv.Parse(text, separator);
    }

    /// <summary>The cells of the first worksheet of an .xlsx file.</summary>
    public static List<List<string>> ReadXlsx(string path) {
      using var zip = ZipFile.OpenRead(path);
      var shared = new List<string>();
      var sharedEntry = zip.GetEntry("xl/sharedStrings.xml");
      if (sharedEntry != null) {
        using var stream = sharedEntry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = doc.Root.Name.Namespace;
        shared.AddRange(doc.Root.Elements(ns + "si").Select(si => string.Concat(si.Descendants(ns + "t").Select(t => t.Value))));
      }
      var sheet = zip.Entries
          .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) &&
                      e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
          .OrderBy(e => e.FullName, NaturalComparer.Instance)
          .FirstOrDefault();
      var rows = new List<List<string>>();
      if (sheet == null) {
        return rows;
      }
      using (var stream = sheet.Open()) {
        var doc = XDocument.Load(stream);
        XNamespace ns = doc.Root.Name.Namespace;
        foreach (var row in doc.Descendants(ns + "row")) {
          var cells = new List<string>();
          foreach (var c in row.Elements(ns + "c")) {
            int column = ColumnIndex((string)c.Attribute("r"));
            while (column >= 0 && cells.Count < column) {
              cells.Add("");
            }
            string type = (string)c.Attribute("t");
            string value = type == "inlineStr"
                ? string.Concat(c.Descendants(ns + "t").Select(t => t.Value))
                : (string)c.Element(ns + "v") ?? "";
            if (type == "s" && int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index) && index >= 0 && index < shared.Count) {
              value = shared[index];
            }
            cells.Add(value);
          }
          rows.Add(cells);
        }
      }
      return rows;
    }

    /// <summary>"C7" → 2 (zero-based column); -1 without a reference.</summary>
    private static int ColumnIndex(string reference) {
      if (string.IsNullOrEmpty(reference)) {
        return -1;
      }
      int column = 0;
      foreach (char ch in reference.TakeWhile(char.IsLetter)) {
        column = column * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
      }
      return column - 1;
    }
  }
}
