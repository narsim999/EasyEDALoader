// Unit tests for the JLCPCB project check, part swaps, assembly files, BOM import and library
// search. The passive data in Data/jlc_passives.json is a live JLCPCB parts-library response
// (trimmed to the fields the plugin reads), captured 2026-12-09.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using JLCeebs;
using Newtonsoft.Json.Linq;

int failures = 0, passes = 0;

void Check(string name, bool ok, string detail = "") {
  if (ok) {
    passes++;
  } else {
    failures++;
    Console.WriteLine($"FAIL  {name}  {detail}");
  }
}

void Throws<T>(string name, Action action, string expectedText = null) where T : Exception {
  try {
    action();
    Check(name, false, "no exception");
  } catch (T ex) {
    Check(name, expectedText == null || ex.Message.Contains(expectedText), ex.Message);
  }
}

// -------------------------------------------------------------------------------------------------
// Live data
// -------------------------------------------------------------------------------------------------
var data = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "jlc_passives.json")));
var live = data.Properties()
    .SelectMany(p => p.Value.Select(JlcPart.FromJson))
    .ToDictionary(p => p.LcscCode, StringComparer.OrdinalIgnoreCase);
JlcPart P(string code) => live[code];

JlcPart Clone(string code, Action<JlcPart> change) {
  var token = data.Properties().SelectMany(p => p.Value).First(t => (string)t["componentCode"] == code).DeepClone();
  var part = JlcPart.FromJson(token);
  part.LcscCode = code + "X";
  change(part);
  return part;
}

// Parsing a live row
var c25744 = P("C25744");
Check("FromJson category order", c25744.FirstCategory == "Resistors" && c25744.SecondCategory == "Chip Resistor - Surface Mount");
Check("FromJson basic", c25744.IsBasic && !c25744.HasLoadingFee && c25744.PartClass == "Basic");
Check("FromJson extended", P("C60489").HasLoadingFee && P("C60489").PartClass == "Extended");
Check("FromJson attrition/min", c25744.Attrition == 15 && c25744.MinimumOrder == 20);
Check("FromJson price breaks", c25744.PriceBreaks.Count == 3 && c25744.UnitPrice == 0.001);
Check("Attr skips '-'", P("C394427").Attr("Current Rating") == null);
var c131394 = P("C131394");
Check("PriceAt below first break", c131394.PriceAt(1) == 0.0106);
Check("PriceAt 499", c131394.PriceAt(499) == 0.0106);
Check("PriceAt 500", c131394.PriceAt(500) == 0.0081);
Check("PriceAt 5000", c131394.PriceAt(5000) == 0.0067);

// -------------------------------------------------------------------------------------------------
// Passive swaps
// -------------------------------------------------------------------------------------------------
var all = live.Values.ToList();
(JlcPart Part, SwapCheck Check) Best(string code, int needed = 15) => PassiveSwap.Best(P(code), all, needed);

var best = Best("C60489");  // 10k ±5% Extended
Check("res ±5% ext -> basic ±1%", best.Part?.LcscCode == "C25744", best.Part?.LcscCode);
Check("res swap lists tolerance", best.Check?.Specs.Any(s => s.Name == "Tolerance" && s.Ok) == true);
Check("res ±1% ext -> basic ±1%", Best("C2906861").Part?.LcscCode == "C25744");
Check("res ±1% basic cannot become ±5%", !PassiveSwap.Check(P("C25744"), P("C2906885")).Allowed);
Check("res swap reason names tolerance", PassiveSwap.Check(P("C25744"), P("C2906885")).Reason?.Contains("tolerance") == true);
Check("no swap to the same part", !PassiveSwap.Check(P("C25744"), P("C25744")).Allowed);

Check("cap 50V ext -> basic 50V, not 16V", Best("C131394").Part?.LcscCode == "C307331", Best("C131394").Part?.LcscCode);
Check("cap 16V -> 16V basic: range from X7R", PassiveSwap.Check(P("C5137468"), P("C1525")).Allowed,
      PassiveSwap.Check(P("C5137468"), P("C1525")).Reason);
Check("cap 16V best is largest-stock basic", Best("C5137468").Part?.LcscCode == "C1525");
Check("cap ±20% -> ±10% allowed", PassiveSwap.Check(P("C5137487"), P("C1525")).Allowed);
Check("cap ±10% -> ±20% refused", !PassiveSwap.Check(P("C1525"), P("C5137487")).Allowed);
Check("cap 50V -> 16V refused", !PassiveSwap.Check(P("C131394"), P("C1525")).Allowed);
Check("X7R operating range", PassiveSwap.OperatingRange(P("C1525"), PassiveFamily.Capacitor) == "-55℃~+125℃");
var x5r = Clone("C1525", p => p.Attributes["Temperature Coefficient"] = "X5R");
Check("X5R -> X7R allowed", PassiveSwap.Check(x5r, P("C1525")).Allowed, PassiveSwap.Check(x5r, P("C1525")).Reason);
Check("X7R -> X5R refused", !PassiveSwap.Check(P("C1525"), x5r).Allowed);
var c0g = Clone("C1525", p => p.Attributes["Temperature Coefficient"] = "NP0");
Check("X7R -> C0G refused (not in table)", !PassiveSwap.Check(P("C1525"), c0g).Allowed);
var hot = Clone("C5137468", p => p.Attributes["Operating Temperature"] = "-55℃~+150℃");
Check("narrower temperature range refused", !PassiveSwap.Check(hot, P("C1525")).Allowed);
var otherValue = Clone("C1525", p => p.Attributes["Capacitance"] = "1uF");
Check("different value refused", !PassiveSwap.Check(P("C5137468"), otherValue).Allowed);
var otherPackage = Clone("C1525", p => p.Package = "0603");
Check("different package refused", !PassiveSwap.Check(P("C5137468"), otherPackage).Allowed);
var noVoltage = Clone("C1525", p => p.Attributes.Remove("Voltage Rating"));
Check("missing voltage refused", !PassiveSwap.Check(P("C5137468"), noVoltage).Allowed);
var noTolerance = Clone("C1525", p => p.Attributes.Remove("Tolerance"));
Check("missing tolerance refused", !PassiveSwap.Check(P("C5137468"), noTolerance).Allowed);

Check("bead 1A -> 200mA refused", Best("C107335").Part == null);
Check("bead with unknown current refused", !PassiveSwap.Check(P("C394427"), P("C1002")).Allowed);
var lowFreq = Clone("C1002", p => p.Attributes["Impedance @ Frequency"] = "600Ω@1MHz");
Check("bead at other test frequency refused", !PassiveSwap.Check(P("C1002"), lowFreq).Allowed);
var bigBead = Clone("C1002", p => { p.Attributes["Current Rating"] = "2A"; p.Attributes["DC Resistance(DCR)"] = "100mΩ"; });
Check("bead 1A -> 2A lower DCR allowed", PassiveSwap.Check(P("C107335"), bigBead).Allowed,
      PassiveSwap.Check(P("C107335"), bigBead).Reason);

Check("inductor shielded -> unknown type refused", !PassiveSwap.Check(P("C167874"), P("C602031")).Allowed);
Check("inductor package differs refused", !PassiveSwap.Check(P("C167874"), P("C167753")).Allowed);
Check("inductor lower current refused", !PassiveSwap.Check(P("C602031"), P("C167874")).Allowed);
Check("resistor -> capacitor refused", !PassiveSwap.Check(P("C25744"), P("C1525")).Allowed);
Check("best needs stock", Best("C60489", needed: 40_000_000).Part == null);
// A replacement needs at least 10,000 in stock and ten times the order quantity.
var others = all.Where(p => p.LcscCode != "C25744").ToList();
JlcPart Stocked(int stock) => Clone("C25744", p => p.Stock = stock);
Check("replacement with 9,999 refused", PassiveSwap.Best(P("C60489"), others.Append(Stocked(9_999)), 15).Part?.LcscCode != "C25744X");
Check("replacement with 10,000 allowed", PassiveSwap.Best(P("C60489"), others.Append(Stocked(10_000)), 15).Part?.LcscCode == "C25744X");
Check("replacement needs 10x the order", PassiveSwap.Best(P("C60489"), others.Append(Stocked(19_999)), 2_000).Part?.LcscCode != "C25744X" &&
      PassiveSwap.Best(P("C60489"), others.Append(Stocked(20_000)), 2_000).Part?.LcscCode == "C25744X");
Check("required stock", PassiveSwap.RequiredStock(15) == 10_000 && PassiveSwap.RequiredStock(5_000) == 50_000 &&
      PassiveSwap.RequiredStock(15, 50_000) == 50_000);
Check("best never picks Extended", all.Where(p => PassiveSwap.FamilyOf(p) != null)
    .Select(p => PassiveSwap.Best(p, all, 1).Part).All(r => r == null || !r.HasLoadingFee));
var zener = Clone("C25744", p => p.SecondCategory = "Zener Diodes");
Check("non-passive never swapped", !PassiveSwap.Check(zener, P("C25744")).Allowed);

var asym = Clone("C5137468", p => p.Attributes["Tolerance"] = "-5%~+20%");
Check("tolerance band lower edge refused", !PassiveSwap.Check(asym, P("C1525")).Allowed);
Check("tolerance band upper edge refused", !PassiveSwap.Check(P("C5137468"), Clone("C1525", p => p.Attributes["Tolerance"] = "-5%~+20%")).Allowed);
Check("tolerance band inside allowed", PassiveSwap.Check(Clone("C5137468", p => p.Attributes["Tolerance"] = "-20%~+80%"), P("C1525")).Allowed);
Check("tolerance unit mismatch refused", !PassiveSwap.Check(P("C5137468"), Clone("C1525", p => p.Attributes["Tolerance"] = "±0.25pF")).Allowed);

// The replacement search finds every live part of the same value and package.
foreach (var family in new[] { "res", "cap", "fb", "ind" }) {
  var sample = data[family].Select(t => P((string)t["componentCode"])).ToList();
  foreach (var part in sample) {
    var query = PassiveSwap.CandidateQuery(part);
    var expected = sample.Where(o => o.Package == part.Package).Select(o => o.LcscCode);
    var matched = sample.Where(o => PassiveSpecs.Matches(o, query)).Select(o => o.LcscCode);
    Check($"candidate query {part.LcscCode}", query != null && matched.SequenceEqual(expected), string.Join(" ", matched));
  }
}
Check("no query for a non-passive", PassiveSwap.CandidateQuery(zener) == null);
Check("bead keyword", PassiveSpecs.Keyword(PassiveSwap.CandidateQuery(P("C1002"))) == EngValue.JlcResistance(600));

// Multi-choice filters
PassiveQuery Q(string family) => new PassiveQuery { Type = PassiveType.All.First(t => t.SecondCategory == P(family).SecondCategory) };
var tq = Q("C25744");
tq.Tolerances.AddRange(new[] { "±1%", "±5%" });
Check("tolerance any of", PassiveSpecs.Matches(P("C25744"), tq) && PassiveSpecs.Matches(P("C60489"), tq));
tq.Tolerances.Clear();
tq.Tolerances.Add("±0.1%");
Check("tolerance not chosen", !PassiveSpecs.Matches(P("C25744"), tq));
var dq = Q("C1525");
dq.Grades.AddRange(new[] { "X5R", "C0G (NP0)" });
Check("dielectric not chosen", !PassiveSpecs.Matches(P("C1525"), dq));
Check("C0G (NP0) matches NP0", PassiveSpecs.Matches(Clone("C1525", p => p.Attributes["Temperature Coefficient"] = "NP0"), dq));
dq.Grades.Add("X7R");
Check("dielectric any of", PassiveSpecs.Matches(P("C1525"), dq));
var rq = Q("C25744");
rq.Grades.AddRange(new[] { "±50ppm/℃", "±100ppm/℃" });
Check("TCR any of", PassiveSpecs.Matches(P("C25744"), rq));
var pq = Q("C25744");
pq.Packages.AddRange(new[] { "0402", "0603" });
Check("package group 0402", PassiveSpecs.Matches(P("C25744"), pq));
Check("package spelled 0402(1005metric)", PassiveSpecs.Matches(Clone("C25744", p => p.Package = "0402(1005metric)"), pq));
Check("package spelled R0402", PassiveSpecs.Matches(Clone("C25744", p => p.Package = "R0402"), pq));
Check("package 0805 not chosen", !PassiveSpecs.Matches(Clone("C25744", p => p.Package = "0805"), pq));
Check("package 04025 is not 0402", !PassiveSpecs.Matches(Clone("C25744", p => p.Package = "04025"), pq));

// Package groups: every spelling of a chip size seen on jlcpcb.com (December 2026) is one entry,
// and the search asks JLCPCB for each spelling.
var seen = new[] {
  ("0402", "0402"), ("C0402", "0402"), ("R0402", "0402"), ("402", "0402"), ("0402 (1005 Metric)", "0402"),
  ("0603(1608metric)", "0603"), ("C0603", "0603"), ("R0603", "0603"), ("0805 (2012 Metric)", "0805"),
  ("0805(2012metric)", "0805"), ("C0805", "0805"), ("R1206", "1206"), ("C1206", "1206"), ("C1210", "1210"),
  ("R1210", "1210"), ("R2512", "2512"), ("R2010", "2010"), ("R0201", "0201"), ("R1218", "1218"),
  ("2225(5664metric)", "2225"), ("2225(5764metric)", "2225"), ("0405 (1012 Metric)", "0405"), ("R0306", "0306"),
};
foreach (var (spelling, size) in seen) {
  Check($"group {spelling}", PackageGroups.Key(spelling) == size, PackageGroups.Key(spelling));
  Check($"alias {spelling}", PackageGroups.Aliases(new[] { size }).Contains(spelling));
}
foreach (var other in new[] { "SMD,4x4mm", "SOT-23", "MELF-0204", "CASE-A-3216-18(mm)", "0402L", "0402x4", "1411(3528METRIC),1210", "TO-263(D2Pak)" }) {
  Check($"own entry {other}", PackageGroups.Key(other) == other);
}
Check("aliases round trip", new[] { "01005", "0201", "0402", "0603", "0805", "1206", "1210", "1812", "2010", "2512", "2225" }
    .All(k => PackageGroups.Aliases(new[] { k }).All(a => PackageGroups.Key(a) == k)));
Check("aliases of a package", PackageGroups.Aliases(new[] { "SMD,4x4mm" }).SequenceEqual(new[] { "SMD,4x4mm" }));
Check("every listed package is its own entry", PassiveType.All.All(t => t.Packages.All(p => PackageGroups.Key(p) == p) &&
      t.Packages.Distinct().Count() == t.Packages.Length));

// Ranges and tolerance bands
Check("range parse", PassiveSwap.Range("-55℃~+155℃") == (-55, 155));
Check("range parse °C", PassiveSwap.Range("-40°C ~ +85°C") == (-40, 85));
Check("band ±1%", PassiveSwap.ToleranceBand("±1%") == (-1, 1, "%"));
Check("band asym", PassiveSwap.ToleranceBand("-20%~+80%") == (-20, 80, "%"));
Check("band pF", PassiveSwap.ToleranceBand("±0.25pF") == (-0.25, 0.25, "pF"));

// -------------------------------------------------------------------------------------------------
// Project check
// -------------------------------------------------------------------------------------------------
var placed = new List<PlacedPart> {
  new() { Designator = "R10", Lcsc = "C25744", Comment = "10k" },
  new() { Designator = "R2", Lcsc = "c25744 ", Comment = "10k" },
  new() { Designator = "R1", Lcsc = "C25744", Comment = "10k" },
  new() { Designator = "R3", Lcsc = "C25744", Comment = "10k", Fitted = false },
  new() { Designator = "C2", Comment = "100nF", Footprint = "0402" },
  new() { Designator = "C1", Comment = "100nF", Footprint = "0402" },
  new() { Designator = "R4", Lcsc = "C2906885", Comment = "10k" },
};
var lines = BomLine.Group(placed);
Check("group count", lines.Count == 3, lines.Count.ToString());
Check("group order", lines[0].Designators[0] == "C1" && lines[1].Designators.SequenceEqual(new[] { "R1", "R2", "R10" }));
Check("not fitted excluded", lines.All(l => !l.Designators.Contains("R3")));
Check("no-LCSC grouped by comment+footprint", lines[0].Lcsc == null && lines[0].PerBoard == 2);

var result = ProjectCheck.Evaluate(lines, live, boards: 5, loadingFee: 3);
var r1 = result.Lines.First(l => l.Line.Lcsc == "C25744");
Check("order qty = need + attrition", r1.OrderQuantity == 3 * 5 + 15, r1.OrderQuantity.ToString());
Check("cost", Math.Abs(r1.Cost.Value - 30 * 0.001) < 1e-12);
Check("basic no fee", !r1.LoadingFee && r1.Status == LineStatus.Ok);
var r4 = result.Lines.First(l => l.Line.Lcsc == "C2906885");
Check("order qty min order", r4.OrderQuantity == 20, r4.OrderQuantity.ToString());
Check("extended fee", r4.LoadingFee && result.LoadingFeeParts == 1 && result.LoadingFees == 3);
Check("no LCSC status", result.Lines[0].Status == LineStatus.NoLcscNumber && result.Incomplete);
Check("total", Math.Abs(result.Total - (0.03 + 20 * 0.0007 + 3)) < 1e-9, result.Total.ToString());
Check("per board", Math.Abs(result.PerBoard - result.Total / 5) < 1e-12);

var stockParts = new Dictionary<string, JlcPart>(live, StringComparer.OrdinalIgnoreCase);
stockParts["C25744"] = Clone("C25744", p => p.Stock = 25);
var low = ProjectCheck.Evaluate(lines, stockParts, 5, 3).Lines.First(l => l.Line.Lcsc == "C25744");
Check("out of stock when below order qty", low.Status == LineStatus.OutOfStock, low.Status.ToString());
stockParts["C25744"] = Clone("C25744", p => p.Stock = 100);
low = ProjectCheck.Evaluate(lines, stockParts, 5, 3).Lines.First(l => l.Line.Lcsc == "C25744");
Check("low stock below 10x need", low.Status == LineStatus.LowStock, low.Status.ToString());
var notFound = ProjectCheck.Evaluate(new[] { new BomLine { Lcsc = "C999999999" } }, live, 5, 3);
Check("not found", notFound.Lines[0].Status == LineStatus.NotFound && notFound.Incomplete);
var mismatch = BomLine.Group(new[] { new PlacedPart { Designator = "R1", Lcsc = "C25744", Mpn = "RC0402JR-0710KL" } });
Check("mpn mismatch", ProjectCheck.Evaluate(mismatch, live, 5, 3).Lines[0].Status == LineStatus.MpnMismatch);
Check("mpn packaging suffix", ProjectCheck.MpnMatches("BAT54C,215", "BAT54C"));
Check("mpn punctuation", ProjectCheck.MpnMatches("RC0402JR-0710KL", "rc0402jr0710kl"));
Check("mpn different", !ProjectCheck.MpnMatches("AO3400A", "AO3401A"));
Check("mpn short prefix", !ProjectCheck.MpnMatches("AO3", "AO3400A"));
Check("mpn empty ok", ProjectCheck.MpnMatches("", "AO3400A"));
var breaks = ProjectCheck.PriceBreaks(lines, live, new[] { 10, 5, 5, 0 }, 3);
Check("price breaks sorted distinct", breaks.Select(b => b.Boards).SequenceEqual(new[] { 5, 10 }));
Check("natural order", new[] { "R10", "R2", "C1", "R1" }.OrderBy(x => x, NaturalComparer.Instance)
    .SequenceEqual(new[] { "C1", "R1", "R2", "R10" }));

// -------------------------------------------------------------------------------------------------
// Assembly files
// -------------------------------------------------------------------------------------------------
var bom = AssemblyFiles.Bom(new[] {
  new BomLine { Comment = "10k, 1%", Lcsc = "C25744", Footprint = "R0402", Designators = { "R1", "R2" } },
});
Check("bom header", bom.StartsWith("Comment,Designator,Footprint,LCSC,Quantity\r\n"));
Check("bom quoting", bom.Contains("\"10k, 1%\",\"R1,R2\",R0402,C25744,2\r\n"), bom);

var many = new BomLine { Comment = "100nF", Lcsc = "C1525", Footprint = "C0402" };
many.Designators.AddRange(Enumerable.Range(1, 800).Select(i => "C" + i));
var bigBom = Csv.Parse(AssemblyFiles.Bom(new[] { many }));
var bodyRows = bigBom.Skip(1).ToList();
Check("bom split into several lines", bodyRows.Count > 1, bodyRows.Count.ToString());
Check("bom lines within limit", AssemblyFiles.Bom(new[] { many }).Split("\r\n").All(l => Encoding.UTF8.GetByteCount(l) <= 2048));
Check("bom split keeps all designators", bodyRows.SelectMany(r => r[1].Split(',')).SequenceEqual(many.Designators));
Check("bom split quantities", bodyRows.Sum(r => int.Parse(r[4])) == 800 && bodyRows.All(r => int.Parse(r[4]) == r[1].Split(',').Length));

var rules = AssemblyFiles.ReadRules("Pattern,Rotation,Offset X,Offset Y\r\n^SOT,90\r\n^SOT-23-5,180,1,0\r\n");
var rows = AssemblyFiles.Placements(new[] {
  new Placement { Designator = "U1", Footprint = "SOT-23-5", X = 10, Y = 20, Rotation = 90 },
  new Placement { Designator = "Q1", Footprint = "SOT-23", X = 1, Y = 1, Rotation = 0 },
  new Placement { Designator = "Q2", Footprint = "SOT-23", X = 1, Y = 1, Rotation = 0, Bottom = true },
  new Placement { Designator = "R1", Footprint = "R0402", X = 2, Y = 2, Rotation = 0, EasyedaFootprint = true },
  new Placement { Designator = "R2", Footprint = "R0402", X = 2, Y = 2, Rotation = 0 },
  new Placement { Designator = "R3", Footprint = "R0402", X = 2, Y = 2, Rotation = 270, EasyedaFootprint = true, Bottom = true },
}, rules).ToDictionary(r => r.Source.Designator);
Check("longest rule wins", rows["U1"].Rotation == 270, rows["U1"].Rotation.ToString());
Check("offset turns with part", Math.Abs(rows["U1"].X - 10) < 1e-9 && Math.Abs(rows["U1"].Y - 21) < 1e-9, $"{rows["U1"].X},{rows["U1"].Y}");
Check("rule applied, not flagged", rows["Q1"].Rotation == 90 && rows["Q1"].Check == null);
Check("bottom: no rule, flagged", rows["Q2"].Rotation == 0 && rows["Q2"].Check?.Contains("bottom") == true);
Check("EasyEDA footprint not flagged", rows["R1"].Check == null);
Check("own footprint flagged", rows["R2"].Check?.Contains("own footprint") == true);
Check("EasyEDA bottom still flagged", rows["R3"].Check != null && rows["R3"].Rotation == 270);
var wrap = AssemblyFiles.Placements(new[] { new Placement { Designator = "U9", Footprint = "SOT-23-5", Rotation = 270 } }, rules);
Check("rotation wraps to 0..360", wrap[0].Rotation == 90, wrap[0].Rotation.ToString());
var cpl = AssemblyFiles.Cpl(rows.Values.Where(r => r.Source.Designator == "Q2"));
Check("cpl", cpl == "Designator,Val,Package,Mid X,Mid Y,Rotation,Layer\r\nQ2,,SOT-23,1,1,0,bottom\r\n", cpl);
Throws<FormatException>("rule bad regex", () => AssemblyFiles.ReadRules("([,90"), "line 1");
Throws<FormatException>("rule bad number", () => AssemblyFiles.ReadRules("^SOT,90\n^QFN,abc"), "line 2");
Throws<FormatException>("rule missing rotation", () => AssemblyFiles.ReadRules("^SOT"), "line 1");
Check("rule file empty", AssemblyFiles.ReadRules("").Count == 0);
Check("rules template has no rules", AssemblyFiles.ReadRules(AssemblyFiles.RulesTemplate).Count == 0);
Check("rule comments skipped", AssemblyFiles.ReadRules("# note, with comma\n^SOT,90\n").Single().Rotation == 90);

var parsed = Csv.Parse("a,\"b,c\",\"d\"\"e\"\r\n\"multi\nline\",x");
Check("csv quoted", parsed.Count == 2 && parsed[0][1] == "b,c" && parsed[0][2] == "d\"e" && parsed[1][0] == "multi\nline");
Check("csv round trip", Csv.Parse(Csv.Line(new[] { "a,b", "\"q\"", "" }))[0].SequenceEqual(new[] { "a,b", "\"q\"", "" }));

// -------------------------------------------------------------------------------------------------
// BOM file import
// -------------------------------------------------------------------------------------------------
var csvRows = BomFile.ReadText(
    "Comment,Designator,JLCPCB Part Class,LCSC Part #\n10k,\"R1,R2\",Basic Part,C25744\n100nF,\"C1,C12\",Basic Part,c1525\n" +
    "dup,R9,Basic Part,C25744\nmulti,U1,,\"C2040, C7519\"\n");
var codes = BomFile.Codes(csvRows);
Check("bom codes from LCSC column", codes.SequenceEqual(new[] { "C25744", "C1525", "C2040", "C7519" }), string.Join(" ", codes));
Throws<FormatException>("bom without LCSC column", () => BomFile.Codes(BomFile.ReadText("Designator,Value\nC12,100nF\n")), "No LCSC column");
Check("bom tab separated", BomFile.Codes(BomFile.ReadText("Ref\tLCSC\nR1\tC25744\n")).Single() == "C25744");
Check("bom semicolon", BomFile.Codes(BomFile.ReadText("Ref;Supplier Part\nR1;C25744\n")).Single() == "C25744");
Check("bom header below title", BomFile.Codes(BomFile.ReadText("My board\n\nRef,LCSC\nR1,C25744\n")).Single() == "C25744");

string xlsx = Path.Combine(Path.GetTempPath(), "jlctests.xlsx");
File.Delete(xlsx);
using (var zip = ZipFile.Open(xlsx, ZipArchiveMode.Create)) {
  void Entry(string name, string xml) {
    using var w = new StreamWriter(zip.CreateEntry(name).Open());
    w.Write(xml);
  }
  const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
  Entry("xl/sharedStrings.xml", $"<sst xmlns=\"{ns}\"><si><t>Designator</t></si><si><t>LCSC</t></si><si><r><t>C2</t></r><r><t>5744</t></r></si></sst>");
  Entry("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{ns}\"><sheetData>" +
        "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row>" +
        "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>C12</t></is></c><c r=\"C2\" t=\"s\"><v>2</v></c></row>" +
        "<row r=\"3\"><c r=\"A3\" t=\"inlineStr\"><is><t>R5</t></is></c><c r=\"C3\" t=\"inlineStr\"><is><t>C1525</t></is></c></row>" +
        "</sheetData></worksheet>");
}
var xlsxCodes = BomFile.ReadCodes(xlsx);
Check("xlsx codes, gap column, rich text", xlsxCodes.SequenceEqual(new[] { "C25744", "C1525" }), string.Join(" ", xlsxCodes));
File.Delete(xlsx);

// -------------------------------------------------------------------------------------------------
// My Library search, filters and sort
// -------------------------------------------------------------------------------------------------
var library = new List<LibraryEntry> {
  new() { Name = "CAP_100nF_10%_50V_X7R_0402", Lcsc = "C307331", Footprint = "C0402", PartClass = "Basic Part" },
  new() { Name = "CAP_10nF_10%_50V_X7R_0402", Lcsc = "C15195", Footprint = "C0402", PartClass = "Basic Part" },
  new() { Name = "RES_4k7_1%_0402", Lcsc = "C25900", Footprint = "R0402", PartClass = "Basic Part" },
  new() { Name = "RES_10k_1%_0603", Lcsc = "C25804", Footprint = "R0603", PartClass = "Extended Part" },
  new() { Name = "MOSFET_N_30V_5.8A_SOT-23", Lcsc = "C20917", Mpn = "AO3400A", Footprint = "SOT-23", Manufacturer = "AOS" },
};
string[] L(string v) => v == null ? Array.Empty<string>() : v.Split('|');
string[] Find(string query, string category = null, string package = null, string cls = null, bool inStock = false) =>
    LibraryCatalog.Filter(library, query, L(category), L(package), L(cls), inStock).Select(e => e.Name).ToArray();

Check("search name format", Find("cap_10nf").SequenceEqual(new[] { "CAP_10nF_10%_50V_X7R_0402" }), string.Join(" ", Find("cap_10nf")));
Check("10n does not find 100n", Find("cap 10n").SequenceEqual(new[] { "CAP_10nF_10%_50V_X7R_0402" }));
Check("100n", Find("cap 100n").SequenceEqual(new[] { "CAP_100nF_10%_50V_X7R_0402" }));
Check("4.7k finds 4k7", Find("res 4.7k").SequenceEqual(new[] { "RES_4k7_1%_0402" }));
Check("partial value finds nothing wrong", Find("res 1").Length == 0);
Check("4700 finds 4k7", Find("4700").SequenceEqual(new[] { "RES_4k7_1%_0402" }));
Check("package word", Find("0402").Length == 3);
Check("mpn", Find("ao3400").Single() == "MOSFET_N_30V_5.8A_SOT-23");
Check("lcsc", Find("C25804").Single() == "RES_10k_1%_0603");
Check("words all required", Find("cap 0603").Length == 0);
Check("empty query", Find("").Length == 5);
Check("category", Find("", "Capacitors").Length == 2 && Find("", "Transistors").Single().StartsWith("MOSFET"));
Check("several categories", Find("", "Capacitors|Transistors").Length == 3);
Check("several packages", Find("", null, "0402|SOT-23").Length == 4, string.Join(" ", Find("", null, "0402|SOT-23")));
Check("several classes", Find("", null, null, "Basic|Extended").Length == 4);
Check("library packages listed", LibraryCatalog.Packages(library).First() == "0402" && LibraryCatalog.Packages(library).Contains("SOT-23"));
Check("package filter", Find("", null, "0603").Single() == "RES_10k_1%_0603");
Check("class filter", Find("", null, null, "Extended").Single() == "RES_10k_1%_0603");
library[1].Live = new JlcPart { Stock = 5, IsBasic = true };
Check("in stock only", Find("", null, null, null, true).Single() == "CAP_10nF_10%_50V_X7R_0402");
var byValue = LibraryCatalog.Sort(library, LibrarySort.Value).Select(e => e.Name).ToList();
Check("sort by value", byValue.IndexOf("CAP_10nF_10%_50V_X7R_0402") < byValue.IndexOf("CAP_100nF_10%_50V_X7R_0402") &&
      byValue.IndexOf("RES_4k7_1%_0402") < byValue.IndexOf("RES_10k_1%_0603"), string.Join(" ", byValue));
Check("category names", LibraryCatalog.CategoryNames().First() == LibraryCatalog.AnyCategory &&
      LibraryCatalog.CategoryNames().Count(c => c == "Diodes") == 1);
Check("class of stored", LibraryCatalog.ClassOf("Extended Part") == "Extended" && LibraryCatalog.ClassOf(null) == null);

// -------------------------------------------------------------------------------------------------
// Polygon pads (live EasyEDA footprint of C49353146, PDFN3333-8 dual MOSFET: pads 5 and 6 are
// polygons joining each drain pad with its pins)
// -------------------------------------------------------------------------------------------------
var footprint = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "easyeda_polygon_pads.json")));
const double Unit = 0.254;  // EasyEDA unit in mm
double originX = (double)footprint["head"]["x"] * Unit, originY = (double)footprint["head"]["y"] * Unit;
Pt Altium(double x, double y) => new Pt(x * Unit - originX, originY - y * Unit);
PadGeometry ParsePad(string text) {
  var f = text.Split('~');
  double D(int i) => double.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
  var centre = Altium(D(2), D(3));
  var numbers = f[10].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToList();
  return new PadGeometry {
    Shape = f[1],
    X = centre.X,
    Y = centre.Y,
    XSize = D(4) * Unit,
    YSize = D(5) * Unit,
    Number = f[8].Trim(),
    HasHole = D(9) > 0,
    Rotation = D(11),
    Points = f[1] == "POLYGON" ? Enumerable.Range(0, numbers.Count / 2).Select(i => Altium(numbers[2 * i], numbers[2 * i + 1])).ToList() : new List<Pt>(),
  };
}
List<PadGeometry> Fresh() => footprint["pads"].Select(t => ParsePad((string)t)).ToList();
var pads = Fresh();
var pad5 = pads.Single(p => p.Number == "5");
var pad6 = pads.Single(p => p.Number == "6");
Check("polygon footprint passes", PolygonPads.Check(pads) == null, PolygonPads.Check(pads));
foreach (var pad in new[] { pad5, pad6 }) {
  var (plan, problem) = PolygonPads.Plan(pad);
  Check($"pad {pad.Number} plan", plan != null, problem);
  Check($"pad {pad.Number} anchor inside", PolygonPads.Contains(plan.Outline, plan.AnchorX, plan.AnchorY) &&
        PolygonPads.DistanceToOutline(plan.Outline, plan.AnchorX, plan.AnchorY) > plan.AnchorDiameter / 2,
        $"{plan.AnchorDiameter}");
  Check($"pad {pad.Number} anchor size", plan.AnchorDiameter >= 0.3 && plan.AnchorDiameter <= Math.Min(pad.XSize, pad.YSize), $"{plan.AnchorDiameter}");
  Check($"pad {pad.Number} duplicates removed", plan.Outline.Count < pad.Points.Count && plan.Outline.Count >= 70, $"{plan.Outline.Count}");
  Check($"pad {pad.Number} simple", PolygonPads.IsSimple(plan.Outline));
}
// The two drains are 0.25 mm apart and each 0.4 mm from the gate/source pads, as in the datasheet land pattern.
double gap = pad5.Points.Min(p => p.X) - pad6.Points.Max(p => p.X);
Check("drain gap", Math.Abs(gap - 0.2497) < 0.001, $"{gap}");
// Areas and corner counts computed independently (Python shoelace on the raw data): 74 corners each.
Check("pad 5 area", Math.Abs(Math.Abs(PolygonPads.Area(PolygonPads.Clean(pad5.Points))) - 3.0598180) < 1e-6);
Check("pad 6 area", Math.Abs(Math.Abs(PolygonPads.Area(PolygonPads.Clean(pad6.Points))) - 3.0585067) < 1e-6);
Check("corner counts", PolygonPads.Clean(pad5.Points).Count == 74 && PolygonPads.Clean(pad6.Points).Count == 74);

pads = Fresh();
pads.Single(p => p.Number == "6").Points = pad6.Points.Select(p => new Pt(p.X + 0.3, p.Y)).ToList();
Check("polygons overlapping refused", PolygonPads.Check(pads)?.Contains("would touch pad") == true, PolygonPads.Check(pads));
pads = Fresh();
pads.Single(p => p.Number == "6").Points = pad6.Points.Select(p => new Pt(p.X + gap, p.Y)).ToList();
Check("polygons just touching refused", PolygonPads.Check(pads) != null, PolygonPads.Check(pads));
pads = Fresh();
pads.Single(p => p.Number == "1").Y = pad6.Points.Max(p => p.Y);
Check("polygon touching a rect pad refused", PolygonPads.Check(pads)?.Contains("touch pad 1") == true, PolygonPads.Check(pads));
pads = Fresh();
pads.Single(p => p.Number == "1").Bottom = true;
pads.Single(p => p.Number == "1").Y = pad6.Y;
Check("pad on the other side ignored", PolygonPads.Check(pads) == null, PolygonPads.Check(pads));
pads = Fresh();
pads.Add(new PadGeometry { Number = "5", Shape = "RECT", X = pad5.X, Y = pad5.Y, XSize = 1, YSize = 1 });
Check("same number may overlap", PolygonPads.Check(pads) == null, PolygonPads.Check(pads));
pads = Fresh();
pads.Single(p => p.Number == "5").X += 3;
Check("centre outside outline refused", PolygonPads.Check(pads)?.Contains("centre lies outside") == true, PolygonPads.Check(pads));
pads = Fresh();
pads.Single(p => p.Number == "5").HasHole = true;
Check("polygon with hole refused", PolygonPads.Check(pads)?.Contains("hole") == true);

PadGeometry Poly(params double[] xy) => new PadGeometry {
  Number = "9",
  Shape = "POLYGON",
  XSize = 1,
  YSize = 1,
  Points = Enumerable.Range(0, xy.Length / 2).Select(i => new Pt(xy[2 * i], xy[2 * i + 1])).ToList(),
};
var bowtie = Poly(0, 0, 4, 2, 4, 0, 0, 3);
bowtie.X = 0.4;
bowtie.Y = 1.2;
Check("self-crossing refused", PolygonPads.Plan(bowtie).Problem?.Contains("crosses itself") == true, PolygonPads.Plan(bowtie).Problem);
var line = Poly(0, 0, 1, 0, 2, 0);
Check("no area refused", PolygonPads.Plan(line).Problem != null);
var two = Poly(0, 0, 1, 1, 0, 0);
Check("two corners refused", PolygonPads.Plan(two).Problem?.Contains("three corners") == true);
var thin = Poly(-1, -0.01, 1, -0.01, 1, 0.01, -1, 0.01);
Check("too thin for anchor refused", PolygonPads.Plan(thin).Problem?.Contains("too narrow") == true);
var spike = Poly(0, 0, 2, 0, 2, 2, 1, 2, 1, -1, 1, 2, 0, 2);
spike.X = 0.5;
spike.Y = 1;
Check("folded-back spike refused", !PolygonPads.IsSimple(PolygonPads.Clean(spike.Points)));
var square = Poly(0, 0, 2, 0, 2, 2, 0, 2, 0, 0, 0, 0);
square.X = 1;
square.Y = 1;
Check("closing corner removed", PolygonPads.Clean(square.Points).Count == 4);
Check("square anchor", Math.Abs(PolygonPads.Plan(square).Plan.AnchorDiameter - 1.0) < 1e-9, $"{PolygonPads.Plan(square).Plan?.AnchorDiameter}");

var outline = PolygonPads.Clean(pad5.Points);
var shifted = outline.Skip(7).Concat(outline.Take(7)).ToList();
Check("same outline shifted", PolygonPads.SameOutline(outline, shifted, 0.002));
Check("same outline reversed", PolygonPads.SameOutline(outline, Enumerable.Reverse(shifted).ToList(), 0.002));
Check("moved outline differs", !PolygonPads.SameOutline(outline, outline.Select(p => new Pt(p.X + 0.01, p.Y)).ToList(), 0.002));
Check("missing corner differs", !PolygonPads.SameOutline(outline, outline.Skip(1).ToList(), 0.002));

var rect = PolygonPads.Outline(new PadGeometry { Shape = "RECT", X = 1, Y = 1, XSize = 2, YSize = 1, Rotation = 90 });
Check("rect rotated", Math.Abs(rect.Max(p => p.Y) - 2) < 1e-9 && Math.Abs(rect.Max(p => p.X) - 1.5) < 1e-9);
var oval = PolygonPads.Outline(new PadGeometry { Shape = "OVAL", XSize = 3, YSize = 1 });
Check("obround covers its arcs", Enumerable.Range(0, 360).All(a => {
  double t = a * Math.PI / 180;
  return PolygonPads.Contains(oval, 1 + 0.5 * Math.Cos(t), 0.5 * Math.Sin(t)) && PolygonPads.Contains(oval, -1 + 0.5 * Math.Cos(t), 0.5 * Math.Sin(t));
}));
Check("obround length", Math.Abs(oval.Max(p => p.X) - 1.5) < 0.01 && Math.Abs(oval.Max(p => p.Y) - 0.5) < 0.01);
var round = PolygonPads.Outline(new PadGeometry { Shape = "ELLIPSE", XSize = 1, YSize = 1 });
Check("round pad covers its circle", Enumerable.Range(0, 360).All(a => PolygonPads.Contains(round, 0.5 * Math.Cos(a * Math.PI / 180), 0.5 * Math.Sin(a * Math.PI / 180))));

// Designator check: JLCPCB matches the BOM and the pick-and-place file by designator.
PlacedPart Part(string d, string lcsc = "C25744", string lib = "RES_10k", string fp = "R0402") =>
    new() { Designator = d, Lcsc = lcsc, LibReference = lib, Footprint = fp, Comment = "10k" };
Check("designators ok", DesignatorCheck.Problems(new[] { Part("R1"), Part("R2") },
                                                 new[] { new Placement { Designator = "R1" }, new Placement { Designator = "R2" } }).Count == 0);
var unannotatedProblems = DesignatorCheck.Problems(new[] { Part("R?"), Part("R?"), Part("C?", "C1525") }, null);
Check("unannotated refused", unannotatedProblems.Count == 1 && unannotatedProblems[0].Contains("3 schematic part(s) are not annotated"),
      string.Join(" | ", unannotatedProblems));
Check("unannotated multi-part refused", DesignatorCheck.Problems(new[] { Part("U?A") }, null).Count == 1);
Check("blank designator refused", DesignatorCheck.Problems(new[] { Part(" ") }, null).Count == 1);
Check("two parts one designator refused",
      DesignatorCheck.Problems(new[] { Part("R1"), Part("R1", "C25900", "RES_4k7") }, null).Any(p => p.Contains("R1")));
Check("same designator, same part (multi-part on two sheets) ok",
      DesignatorCheck.Problems(new[] { Part("U1", "C2830320", "MOSFET_2N", "SOT-23-6"), Part("U1", "C2830320", "MOSFET_2N", "SOT-23-6") }, null).Count == 0);
Check("designator case-insensitive clash", DesignatorCheck.Problems(new[] { Part("r1"), Part("R1", "C1525", "CAP") }, null).Count == 1);
Check("not fitted ignored", DesignatorCheck.Problems(new[] { new PlacedPart { Designator = "R?", Fitted = false } }, null).Count == 0);
Check("pcb unannotated refused",
      DesignatorCheck.Problems(new[] { Part("R1") }, new[] { new Placement { Designator = "R?" } }).Any(p => p.Contains("PCB component(s) are not annotated")));
Check("pcb duplicate refused",
      DesignatorCheck.Problems(new[] { Part("R1") }, new[] { new Placement { Designator = "R1" }, new Placement { Designator = "R1" } })
                    .Any(p => p.Contains("more than once on the PCB")));
Check("pcb blank refused", DesignatorCheck.Problems(new[] { Part("R1") }, new[] { new Placement { Designator = "" } }).Count == 1);
Check("no pcb ok", DesignatorCheck.Problems(new[] { Part("R1") }, null).Count == 0);
var manyUnannotated = Enumerable.Range(1, 40).Select(i => Part("R?")).ToList();
Check("long list shortened", DesignatorCheck.Problems(manyUnannotated, null)[0].Length < 300);

// Replacing a passive placed from another library (the original EasyEDA Loader's).
var twoPins = new[] { "1:1:1", "1:2:2" };
Check("foreign resistor ok", ForeignPartRule.Problem("_TEMPLATE_RES", "1=1;2=2", twoPins, twoPins, new[] { "1:2:2", "1:1:1" }, 1) == null);
Check("foreign map order/spaces ok", ForeignPartRule.Problem("_TEMPLATE_CAP", "2=2; 1=1", twoPins, twoPins, twoPins, 0) == null);
Check("foreign polar cap refused", ForeignPartRule.Problem("_TEMPLATE_CAP_POL", "+=1;-=2", twoPins, twoPins, twoPins, 1) != null);
Check("foreign diode refused", ForeignPartRule.Problem("_TEMPLATE_DIODE", "A=2;K=1", twoPins, twoPins, twoPins, 1) != null);
Check("foreign no template refused", ForeignPartRule.Problem(null, "1=1;2=2", twoPins, twoPins, twoPins, 1) != null);
Check("foreign swapped map refused", ForeignPartRule.Problem("_TEMPLATE_RES", "1=2;2=1", twoPins, twoPins, twoPins, 1) != null);
Check("foreign stacked pads refused", ForeignPartRule.Problem("_TEMPLATE_IND", "1=1,3;2=2", twoPins, twoPins, twoPins, 1) != null);
Check("foreign multi-part refused", ForeignPartRule.Problem("_TEMPLATE_RES", "1=1;2=2", twoPins, twoPins, twoPins, 2) != null);
Check("foreign diode-like source refused",
      ForeignPartRule.Problem("_TEMPLATE_RES", "1=1;2=2", new[] { "1:1:C", "1:2:A" }, twoPins, twoPins, 1) != null);
Check("foreign edited on sheet refused",
      ForeignPartRule.Problem("_TEMPLATE_RES", "1=1;2=2", twoPins, new[] { "1:1:1", "1:2:2", "1:3:3" }, twoPins, 1) != null);
Check("foreign new part pins refused", ForeignPartRule.Problem("_TEMPLATE_FB", "1=1;2=2", twoPins, twoPins, new[] { "1:1:1" }, 1) != null);
Check("foreign null pins refused", ForeignPartRule.Problem("_TEMPLATE_RES", "1=1;2=2", null, twoPins, twoPins, 1) != null);

Check("upload stem drops copy", AssemblyFiles.UploadSafeStem("BMS_JLCeebsCopy") == "BMS_JLCeebs", AssemblyFiles.UploadSafeStem("BMS_JLCeebsCopy"));
Check("upload stem specials", AssemblyFiles.UploadSafeStem("My Board (v2)") == "My_Board_v2", AssemblyFiles.UploadSafeStem("My Board (v2)"));
Check("upload stem empty", AssemblyFiles.UploadSafeStem("Copy") == "Project");
Check("upload stem plain", AssemblyFiles.UploadSafeStem("BMS") == "BMS");


// Moving an earlier AltiumEEPlus folder to the JLCeebs names (file step).
{
  string docs = Path.Combine(Path.GetTempPath(), "jlceebs-migration-" + Guid.NewGuid().ToString("N"));
  string oldDir = Path.Combine(docs, "AltiumEEPlus"), newDir = Path.Combine(docs, "JLCeebs");
  void Put(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text); }
  Dictionary<string, string> Snap(string dir) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
      .ToDictionary(f => f.Substring(dir.Length), f => Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
  Put(Path.Combine(oldDir, "settings.json"), "{ \"LibraryFolder\": \"" + oldDir.Replace("\\", "\\\\") + "\", \"SchLibName\": \"EasyEDAPlus.SchLib\", \"PcbLibName\": \"EasyEDAPlus.PcbLib\", \"DefaultBoards\": 7 }");
  Put(Path.Combine(oldDir, "EasyEDAPlus.SchLib"), "schlib-bytes");
  Put(Path.Combine(oldDir, "EasyEDAPlus.PcbLib"), "pcblib-bytes");
  Put(Path.Combine(oldDir, "jlc-rotations.csv"), "rot");
  Put(Path.Combine(oldDir, "import-errors.log"), "old log\n");
  Put(Path.Combine(oldDir, "settings.before-polygon.json"), "{}");
  Put(Path.Combine(oldDir, "cache", "easyeda", "C1.json"), "{c1}");
  Put(Path.Combine(oldDir, "History", "EasyEDAPlus.SchLib.~(1).SchLib"), "backup");
  Put(Path.Combine(newDir, "import-errors.log"), "new log\n");  // logged before the move
  var oldBefore = Snap(oldDir);
  var r = LibraryMigration.CopyFiles(docs);
  Check("migration: done", r.Migrated, string.Join(" | ", r.Messages));
  Check("migration: old folder untouched", Snap(oldDir).OrderBy(k => k.Key).SequenceEqual(oldBefore.OrderBy(k => k.Key)));
  Check("migration: SchLib renamed, same bytes", File.ReadAllText(Path.Combine(newDir, "JLCeebs.SchLib")) == "schlib-bytes");
  Check("migration: PcbLib renamed, same bytes", File.ReadAllText(Path.Combine(newDir, "JLCeebs.PcbLib")) == "pcblib-bytes");
  Check("migration: no old names in new folder", !Directory.GetFiles(newDir, "*", SearchOption.AllDirectories).Any(f => f.Contains("EasyEDAPlus")),
        string.Join(",", Directory.GetFiles(newDir, "*", SearchOption.AllDirectories)));
  Check("migration: other files copied", File.ReadAllText(Path.Combine(newDir, "jlc-rotations.csv")) == "rot" &&
                                         File.ReadAllText(Path.Combine(newDir, "cache", "easyeda", "C1.json")) == "{c1}");
  Check("migration: log merged, old first", File.ReadAllText(Path.Combine(newDir, "import-errors.log")).StartsWith("old log\nnew log\n"));
  Check("migration: backups left behind", !File.Exists(Path.Combine(newDir, "settings.before-polygon.json")) && !Directory.Exists(Path.Combine(newDir, "History")) &&
                                          r.LeftBehind.Contains("settings.before-polygon.json"), string.Join(",", r.LeftBehind));
  var js = JObject.Parse(File.ReadAllText(Path.Combine(newDir, "settings.json")));
  Check("migration: settings rewritten", (string)js["SchLibName"] == "JLCeebs.SchLib" && (string)js["PcbLibName"] == "JLCeebs.PcbLib" &&
                                         js["LibraryFolder"].Type == JTokenType.Null && (int)js["DefaultBoards"] == 7, js.ToString());
  var pend = Newtonsoft.Json.JsonConvert.DeserializeObject<LibraryMigration.Pending>(File.ReadAllText(Path.Combine(newDir, LibraryMigration.PendingFileName)));
  Check("migration: pending notes", pend.OldPcbLib == Path.Combine(oldDir, "EasyEDAPlus.PcbLib") && pend.NewPcbLib == Path.Combine(newDir, "JLCeebs.PcbLib") &&
                                    pend.NewSchLib == Path.Combine(newDir, "JLCeebs.SchLib") && pend.OldFolder == oldDir);
  Check("migration: no temp folder left", !Directory.Exists(newDir + ".migrating"));
  var newBefore = Snap(newDir);
  var again = LibraryMigration.CopyFiles(docs);
  Check("migration: runs once", !again.Migrated && Snap(newDir).OrderBy(k => k.Key).SequenceEqual(newBefore.OrderBy(k => k.Key)));
  Check("migration: old link by path", LibraryMigration.IsOldPcbLibLink(Path.Combine(oldDir, "EasyEDAPlus.PcbLib"), pend));
  Check("migration: old link by name", LibraryMigration.IsOldPcbLibLink("EasyEDAPlus.PcbLib", pend));
  Check("migration: new link is not old", !LibraryMigration.IsOldPcbLibLink(pend.NewPcbLib, pend) && !LibraryMigration.IsOldPcbLibLink("JLCeebs.PcbLib", pend));
  Check("migration: other folder's EasyEDAPlus.PcbLib is not ours", !LibraryMigration.IsOldPcbLibLink(Path.Combine(docs, "Else", "EasyEDAPlus.PcbLib"), pend));
  Directory.Delete(docs, true);

  // Libraries kept elsewhere: only settings move; names and folder unchanged; nothing to relink.
  docs = Path.Combine(Path.GetTempPath(), "jlceebs-migration-" + Guid.NewGuid().ToString("N"));
  oldDir = Path.Combine(docs, "AltiumEEPlus"); newDir = Path.Combine(docs, "JLCeebs");
  string elsewhere = Path.Combine(docs, "MyLibs");
  Put(Path.Combine(oldDir, "settings.json"), "{ \"LibraryFolder\": \"" + elsewhere.Replace("\\", "\\\\") + "\", \"SchLibName\": \"EasyEDAPlus.SchLib\" }");
  r = LibraryMigration.CopyFiles(docs);
  js = JObject.Parse(File.ReadAllText(Path.Combine(newDir, "settings.json")));
  Check("migration: custom folder kept", r.Migrated && (string)js["LibraryFolder"] == elsewhere && (string)js["SchLibName"] == "EasyEDAPlus.SchLib" &&
                                         !File.Exists(Path.Combine(newDir, LibraryMigration.PendingFileName)), js.ToString());
  Directory.Delete(docs, true);

  // Only one of the two libraries: neither is moved; the old folder stays the library folder.
  docs = Path.Combine(Path.GetTempPath(), "jlceebs-migration-" + Guid.NewGuid().ToString("N"));
  oldDir = Path.Combine(docs, "AltiumEEPlus"); newDir = Path.Combine(docs, "JLCeebs");
  Put(Path.Combine(oldDir, "EasyEDAPlus.SchLib"), "s");
  r = LibraryMigration.CopyFiles(docs);
  js = JObject.Parse(File.ReadAllText(Path.Combine(newDir, "settings.json")));
  Check("migration: half pair not moved", r.Migrated && !File.Exists(Path.Combine(newDir, "JLCeebs.SchLib")) && (string)js["LibraryFolder"] == oldDir &&
                                          !File.Exists(Path.Combine(newDir, LibraryMigration.PendingFileName)), js.ToString());
  Directory.Delete(docs, true);

  // No old folder: nothing happens.
  docs = Path.Combine(Path.GetTempPath(), "jlceebs-migration-" + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(docs);
  Check("migration: nothing to move", !LibraryMigration.CopyFiles(docs).Migrated && !Directory.Exists(Path.Combine(docs, "JLCeebs")));
  Directory.Delete(docs, true);
}

Console.WriteLine($"{passes} passed, {failures} failed");
return failures == 0 ? 0 : 1;
