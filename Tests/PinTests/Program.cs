using JLCeebs; using System; using System.Linq; using System.Collections.Generic;
SymbolData Sym(string pins, params string[] polylines) { var s = new SymbolData(); foreach (var p in pins.Split(' ')) { var kv = p.Split('='); s.Shapes.Add(new EeSymbolPin { Settings = { SpicePinNumber = kv[0] }, Name = { Text = kv[1] } }); } foreach (var pl in polylines) s.Shapes.Add(new EeSymbolPolyline { Points = pl }); return s; }
FootprintData Fp(string pads) { var f = new FootprintData(); foreach (var p in pads.Split(',')) f.Shapes.Add(new EeFootprintPad { Number = p }); return f; }
PartFacts Mos(string number, string desc = "") { var f = new PartFacts { Category = "Transistors/Thyristors", SubCategory = "MOSFETs", Mpn = "X", Package = "SOT-23", Description = desc }; f.Attributes["Number"] = number; f.Attributes["Drain to Source Voltage"] = "30V"; f.Attributes["Current - Continuous Drain(Id)"] = "5.8A"; return f; }
void T(string label, PartFacts facts, string pins, string pads) {
  var n = PartClassifier.Name(facts);
  var r = PinAssigner.Build(n, pins.Split('|').Select(x => Sym(x)).ToList(), Fp(pads));
  Console.WriteLine($"{label,-34} {n.DesignItemId,-40} tpl={n.TemplateName ?? "-",-16} ch={n.Channels} -> {(r.Assignment?.Format() ?? "FALLBACK")}  {(r.Problem != null ? "[" + r.Problem + "]" : "")}  multi={string.Join("|", r.Assignment?.MultiPadGroups.Select(g => string.Join(",", g)) ?? new string[0])}");
}
// Real EasyEDA pin data pulled from easyeda.com
T("AO3400A SOT-23 (C20917)", Mos("1 N-channel"), "3=D 1=G 2=S", "1,2,3");
T("AO3400A-MS (C19632011)", Mos("1 N-channel"), "3=D 2=G 1=S", "1,2,3");
T("AO3401A P (C15127)", Mos("1 P-Channel"), "3=D 1=G 2=S", "2,3,1");
T("HKTG150N03 PDFN5x6 (C5364298)", Mos("1 N-channel"), "9=D 8=D 7=D 6=D 5=D 4=G 3=S 2=S 1=S", "9,5,6,7,8,1,2,3,4");
T("100N03DF PDFN3x3 (C49353146)", Mos("1 N-channel"), "5=D 4=G 1=S 2=S 3=S 6=D", "4,3,2,1,5,6");
T("FS8205A dual (C2830320)", Mos("2 N-Channel"), "1=S1 2=D1/D2 3=S2 4=G2 5=D1/D2 6=G1", "3,2,1,6,5,4");
T("AP2003 N+P (C2849575)", Mos("1 N-Channel + 1 P-Channel"), "1=G1 2=S2 3=G2 4=D2 5=S1 6=D1", "3,2,1,6,5,4");
T("30N06 TO-252 (C369599)", Mos("1 N-channel"), "2=D 1=G 3=S", "1,3,2");
T("Kelvin TO-247-4 (synthetic)", Mos("1 N-channel"), "1=D 2=S 3=KS 4=G", "1,2,3,4");
T("Pins named by number (synthetic)", Mos("1 N-channel"), "1=1 2=2 3=3", "1,2,3");
T("Pad 9 missing in symbol (synth)", Mos("1 N-channel"), "8=D 7=D 6=D 5=D 4=G 3=S 2=S 1=S", "1,2,3,4,5,6,7,8,9");
T("Symbol pad not in footprint (syn)", Mos("1 N-channel"), "3=D 1=G 2=S", "1,2");
T("Unknown channel type (synthetic)", Mos(""), "3=D 1=G 2=S", "1,2,3");
T("Dual common drain 'D' (synthetic)", Mos("2 P-Channel"), "1=S1 2=G1 3=S2 4=G2 5=D 6=D", "1,2,3,4,5,6");
// Two-terminal families
var diode = new PartFacts { Category = "Diodes", SubCategory = "Schottky Diodes", Mpn = "SS34" };
T("SS34 SMA", diode, "1=K 2=A", "1,2");
T("SAFETY 3-pad diode (2 x K)", diode, "1=K 2=A 3=K", "1,2,3");
T("SAFETY common-cathode A,A,K", diode, "1=A 2=A 3=K", "1,2,3");
T("Diode unnamed pins", diode, "1=1 2=2", "1,2");
T("Diode K/A only one name", diode, "1=K 2=2", "1,2");
PartFacts Tvs(string pol) { var f = new PartFacts { Category = "Circuit Protection", SubCategory = "TVS Diodes", Mpn = "SMAJ5.0" }; if (pol != null) f.Attributes["Polarity"] = pol; f.Attributes["Reverse Stand-Off Voltage (Vrwm)"] = "5V"; return f; }
T("TVS uni named", Tvs("Unidirectional"), "1=K 2=A", "1,2");
T("SAFETY TVS uni unnamed", Tvs("Unidirectional"), "1=1 2=2", "1,2");
T("TVS bidirectional", Tvs("Bidirectional"), "1=1 2=2", "1,2");
T("TVS polarity unknown", Tvs(null), "1=K 2=A", "1,2");
var mlcc = new PartFacts { Category = "Capacitors", SubCategory = "Multilayer Ceramic Capacitors MLCC - SMD/SMT", Mpn = "C" };
T("MLCC", mlcc, "1=1 2=2", "1,2");
T("SAFETY 'MLCC' with +/- names", mlcc, "1=+ 2=-", "1,2");
var depl = Mos("1 N-channel", "Depletion mode MOSFET"); 
T("Depletion MOSFET", depl, "3=D 1=G 2=S", "1,2,3");
var tant = new PartFacts { Category = "Capacitors", SubCategory = "Tantalum Capacitors", Mpn = "T" };
T("Tantalum +/-", tant, "1=+ 2=-", "1,2");
T("Tantalum no names, no mark", tant, "1=1 2=2", "1,2");
T("SAFETY tantalum + and +", tant, "1=+ 2=+", "1,2");
var res = new PartFacts { Category = "Resistors", SubCategory = "Chip Resistor - Surface Mount", Mpn = "R" };
T("Resistor", res, "2=2 1=1", "1,2");
// Round-trip of the stored map
var rt = PinAssignment.Parse("1:G=6;1:S=1;1:D=2,5;2:G=4;2:S=3;2:D=2,5");
Console.WriteLine("roundtrip: " + rt.Format() + " parts=" + rt.PartCount + " old=" + PinAssignment.Parse("A=2;K=1").Format());
// "+" mark tests: two pins at x=0 and x=40, mark near pin 1, ambiguous mark in the middle, two marks.
SymbolData PlusSym(double markX) { var s = new SymbolData(); s.Shapes.Add(new EeSymbolPin { Settings = { SpicePinNumber = "1", PosX = 0, PosY = 0 }, Name = { Text = "1" } }); s.Shapes.Add(new EeSymbolPin { Settings = { SpicePinNumber = "2", PosX = 40, PosY = 0 }, Name = { Text = "2" } }); s.Shapes.Add(new EeSymbolPolyline { Points = $"{markX - 2} 5 {markX + 2} 5" }); s.Shapes.Add(new EeSymbolPolyline { Points = $"{markX} 3 {markX} 7" }); return s; }
foreach (var (label, x) in new[] { ("plus near pin 1", 6.0), ("plus near pin 2", 34.0), ("SAFETY plus in middle", 20.0) }) {
  var n = PartClassifier.Name(tant);
  var r = PinAssigner.Build(n, new List<SymbolData> { PlusSym(x) }, Fp("1,2"));
  Console.WriteLine($"{label,-34} -> {(r.Assignment?.Format() ?? "FALLBACK")} {(r.Problem != null ? "[" + r.Problem + "]" : "")}");
}
foreach (var mpn in new[] { "BSS126H6327", "LBSS139LT1G", "BSS139", "AO3400A", "2N7002", "DN2540N5-G", "BSS138" }) {
  var f = Mos("1 N-channel"); f.Mpn = mpn;
  Console.WriteLine($"{mpn,-14} template={PartClassifier.Name(f).TemplateName ?? "- (EasyEDA symbol)"}");
}

// Multi-part EasyEDA symbols: "|" separates sub-parts.
T("APM4953 sub-parts (C5224316)", Mos("2 P-Channel"), "1=S 2=G 7=D 8=D|3=S 4=G 5=D 6=D", "1,2,3,4,5,6,7,8");
T("Sub-parts numbered G1.. (synth)", Mos("2 N-Channel"), "1=S1 2=G1 7=D1 8=D1|3=S2 4=G2 5=D2 6=D2", "1,2,3,4,5,6,7,8");
T("SAFETY sub-part digit mismatch", Mos("2 N-Channel"), "1=S2 2=G2 7=D2 8=D2|3=S1 4=G1 5=D1 6=D1", "1,2,3,4,5,6,7,8");
T("SAFETY sub-parts but single MOSFET", Mos("1 N-Channel"), "1=S 2=G 3=D|4=S 5=G 6=D", "1,2,3,4,5,6");
T("SAFETY sub-parts resistor", res, "1=1|2=2", "1,2");
T("SAFETY single 'G/S' on one pad", Mos("1 N-Channel"), "1=G/S 2=D 3=S", "1,2,3");
T("SAFETY single G and S same pad", Mos("1 N-Channel"), "1=G 1=S 2=D", "1,2");
T("Half bridge S1/D2 shared (synth)", Mos("2 N-Channel"), "1=D1 2=G1 3=S1/D2 4=G2 5=S2", "1,2,3,4,5");
T("NC pin ignored (synth)", Mos("1 N-Channel"), "1=G 2=S 3=D 4=NC", "1,2,3,4");
// SymbolParts.Of
SymbolData S(string pins, string no = null) { var s = pins == "" ? new SymbolData() : Sym(pins); s.Head.Parameters.SubpartNo = no; return s; }
void P(string label, ComponentInfo c) {
  try { var parts = SymbolParts.Of(c); Console.WriteLine($"{label,-34} parts={parts.Count} pins={string.Join(" | ", parts.Select(p => string.Join(",", SymbolParts.Pins(p).Select(x => x.Settings.SpicePinNumber))))}"); }
  catch (InvalidOperationException e) { Console.WriteLine($"{label,-34} REFUSED: {e.Message}"); }
}
P("single", new ComponentInfo { Symbol = S("1=A 2=K") });
P("SAFETY no pins at all", new ComponentInfo { Symbol = S("") });
P("SAFETY null symbol", new ComponentInfo { });
P("shell + 2 sub-parts", new ComponentInfo { Symbol = S(""), SubParts = new() { new SubPart { Symbol = S("1=S 2=G", "1") }, new SubPart { Symbol = S("3=S 4=G", "2") } } });
P("sub-parts out of order", new ComponentInfo { Symbol = S(""), SubParts = new() { new SubPart { Symbol = S("3=S 4=G", "2") }, new SubPart { Symbol = S("1=S 2=G", "1") } } });
P("sub-parts duplicate numbers", new ComponentInfo { Symbol = S(""), SubParts = new() { new SubPart { Symbol = S("3=S 4=G", "1") }, new SubPart { Symbol = S("1=S 2=G", "1") } } });
P("pinless sub-part dropped", new ComponentInfo { Symbol = S(""), SubParts = new() { new SubPart { Symbol = S("", "1") }, new SubPart { Symbol = S("1=S 2=G", "2") } } });
P("SAFETY main + sub-parts both pins", new ComponentInfo { Symbol = S("1=A"), SubParts = new() { new SubPart { Symbol = S("1=S", "1") } } });
P("SAFETY sub-parts all pinless", new ComponentInfo { Symbol = S(""), SubParts = new() { new SubPart { Symbol = S("", "1") } } });
var mism = S("1=A 2=K"); ((EeSymbolPin)mism.Shapes[0]).Designator.Text = "2";
P("SAFETY number vs label differ", new ComponentInfo { Symbol = mism });
var same = S("1=A 2=K"); ((EeSymbolPin)same.Shapes[0]).Designator.Text = "1";
P("number and label agree", new ComponentInfo { Symbol = same });
var nonum = S("1=A 2=K"); ((EeSymbolPin)nonum.Shapes[1]).Settings.SpicePinNumber = " ";
P("SAFETY pin without number", new ComponentInfo { Symbol = nonum });
// Pins that would connect to nothing (refused) and pads without a pin (allowed, noted).
int padFailures = 0;
void Expect(string label, bool ok) { if (!ok) { padFailures++; Console.WriteLine("FAIL " + label); } }
Expect("all pins have pads", PinPadMatch.PinsWithoutPad(new List<SymbolData> { Sym("1=G 2=S 3=D") }, Fp("1,2,3")).Count == 0);
Expect("pin 9 has no pad", PinPadMatch.PinsWithoutPad(new List<SymbolData> { Sym("1=S 9=EP") }, Fp("1,2")).SequenceEqual(new[] { "9" }));
Expect("pad numbers match exactly", PinPadMatch.PinsWithoutPad(new List<SymbolData> { Sym("a1=X") }, Fp("A1")).SequenceEqual(new[] { "a1" }));
Expect("thermal pad without pin", PinPadMatch.PadsWithoutPin(new List<SymbolData> { Sym("1=A 2=K") }, Fp("1,2,3")).SequenceEqual(new[] { "3" }));
Expect("pins across sub-parts", PinPadMatch.PinsWithoutPad(new List<SymbolData> { Sym("1=A"), Sym("2=B") }, Fp("1,2")).Count == 0);
Expect("no pads: nothing reported", PinPadMatch.PinsWithoutPad(new List<SymbolData> { Sym("1=A") }, new FootprintData()).Count == 0);
Console.WriteLine($"pin/pad match checks: {(padFailures == 0 ? "all passed" : padFailures + " FAILED")}");

// Dual MOSFETs as one part: merging the channels and laying out the template twice.
int dualFailures = 0;
void D(string label, bool ok, string detail = "") { if (!ok) { dualFailures++; Console.WriteLine("FAIL " + label + " " + detail); } }
TemplateModel Mosfet(int dAngle = 90, int sAngle = 270, int gAngle = 180) {
  var t = new TemplateModel();
  t.Pins.Add(new TplPin { Name = "G", X = 140, Y = 0, Length = 140, Angle = gAngle });
  t.Pins.Add(new TplPin { Name = "D", X = 300, Y = 100, Length = 100, Angle = dAngle });
  t.Pins.Add(new TplPin { Name = "S", X = 300, Y = -100, Length = 100, Angle = sAngle });
  var body = new TplPoly(); body.Points.Add((140, -60)); body.Points.Add((380, 60)); t.Shapes.Add(body);
  return t;
}
string Pads(SymbolPlan p, string name) => string.Join(",", p.Pins.Single(x => x.Name == name).Pads);
// FS8205A: common drain on pads 2 and 5.
var fs = PinAssigner.Build(PartClassifier.Name(Mos("2 N-Channel")), new List<SymbolData> { Sym("1=S1 2=D1/D2 3=S2 4=G2 5=D1/D2 6=G1") }, Fp("3,2,1,6,5,4")).Assignment;
D("FS8205A is two parts", fs?.PartCount == 2, fs?.Format());
var fsm = DualChannels.Merge(fs, out var why);
D("FS8205A merges", fsm != null, why);
D("FS8205A merged map", fsm?.Format() == "D=2,5;G1=6;G2=4;S1=1;S2=3", fsm?.Format());
var fsp = DualChannels.Plan(Mosfet(), fsm, out why);
D("FS8205A plan", fsp != null, why);
if (fsp != null) {
  D("FS8205A dual", fsp.Dual && fsp.ChannelOffsets[1] == 600, string.Join(",", fsp.ChannelOffsets));
  D("FS8205A pins", string.Join(" ", fsp.Pins.Select(x => x.Name).OrderBy(x => x)) == "D G1 G2 S1 S2");
  D("FS8205A pads", Pads(fsp, "D") == "2,5" && Pads(fsp, "G1") == "6" && Pads(fsp, "G2") == "4" && Pads(fsp, "S1") == "1" && Pads(fsp, "S2") == "3");
  D("FS8205A channel 2 offset", fsp.Pins.Single(x => x.Name == "G2").Dx == 600 && fsp.Pins.Single(x => x.Name == "G1").Dx == 0);
  D("FS8205A stub+join", fsp.Lines.Count == 2 && fsp.Lines[1].Y1 == 200 && fsp.Lines[1].X1 == 300 && fsp.Lines[1].X2 == 900,
    string.Join(" ", fsp.Lines.Select(l => $"({l.X1},{l.Y1})-({l.X2},{l.Y2})")));
  D("FS8205A every pad once", fsp.Pins.SelectMany(x => x.Pads).OrderBy(x => x).SequenceEqual(new[] { "1", "2", "3", "4", "5", "6" }));
}
// SI4909DY-style dual with nothing shared: S1=1 G1=2 S2=3 G2=4 D2=5,6 D1=7,8.
var si = PinAssigner.Build(PartClassifier.Name(Mos("2 P-Channel")), new List<SymbolData> { Sym("1=S1 2=G1 3=S2 4=G2 5=D2 6=D2 7=D1 8=D1") }, Fp("1,2,3,4,5,6,7,8")).Assignment;
var sim = DualChannels.Merge(si, out why);
D("SI4909 merges", sim?.Format() == "D1=7,8;D2=5,6;G1=2;G2=4;S1=1;S2=3", sim?.Format() ?? why);
var sip = DualChannels.Plan(Mosfet(), sim, out why);
D("SI4909 plan, no lines", sip != null && sip.Lines.Count == 0 && sip.Pins.Count == 6, why);
// Sub-part EasyEDA symbol (APM4953): same result as a flat one.
var apm = PinAssigner.Build(PartClassifier.Name(Mos("2 P-Channel")), new List<SymbolData> { Sym("1=S 2=G 7=D 8=D"), Sym("3=S 4=G 5=D 6=D") }, Fp("1,2,3,4,5,6,7,8")).Assignment;
D("APM4953 merges", DualChannels.Merge(apm, out why)?.Format() == "D1=7,8;D2=5,6;G1=2;G2=4;S1=1;S2=3", why);
// SAFETY: half bridge, S1 and D2 share pad 3 -> one pad on two pins: refused.
var hb = PinAssigner.Build(PartClassifier.Name(Mos("2 N-Channel")), new List<SymbolData> { Sym("1=D1 2=G1 3=S1/D2 4=G2 5=S2") }, Fp("1,2,3,4,5")).Assignment;
D("SAFETY half bridge not merged", hb == null || DualChannels.Merge(hb, out why) == null, hb?.Format());
// SAFETY: channels share some but not all drain pads.
var part = PinAssignment.Parse("1:G=1;1:S=2;1:D=5,6;2:G=3;2:S=4;2:D=6,7");
D("SAFETY partial share refused", DualChannels.Merge(part, out why) == null && why.Contains("some but not all"), why);
// SAFETY: same pad for two pins after merging (G of ch1 = S of ch2).
var cross = PinAssignment.Parse("1:G=1;1:S=2;1:D=5;2:G=3;2:S=1;2:D=6");
D("SAFETY cross-channel shared pad refused", DualChannels.Merge(cross, out why) == null, why);
// SAFETY: single-part map never merged.
D("SAFETY single not merged", DualChannels.Merge(PinAssignment.Parse("G=1;S=2;D=3"), out why) == null);
// SAFETY: shared pin pointing sideways is refused (the joining line would cross the symbol).
D("SAFETY sideways shared pin", DualChannels.Plan(Mosfet(dAngle: 0), fsm, out why) == null && why.Contains("up or down"), why);
// SAFETY: join line touching another pin end (gate pointing up to the drain's height).
var touching = Mosfet(gAngle: 90); touching.Pins[0].Y = 100; touching.Pins[0].X = 300 - 600 + 600; touching.Pins[0].Length = 100;
touching.Pins[0].Y = 0;  // gate ends at y=100, below the join at y=200
D("gate end below join is fine", DualChannels.Plan(touching, fsm, out why) != null, why);
touching.Pins[0].Y = 100;
touching.Pins[0].X = 500;  // gate end at (500,200), under the join line
D("SAFETY join touching gate refused", DualChannels.Plan(touching, fsm, out why) == null && why.Contains("touch"), why);
// Single-part template use is unchanged.
var one = DualChannels.Plan(Mosfet(), PinAssignment.Parse("G=4;S=1,2,3;D=5,6"), out why);
D("single plan", one != null && !one.Dual && one.Pins.Count == 3 && Pads(one, "S") == "1,2,3" && one.Lines.Count == 0, why);
D("SAFETY template/map mismatch", DualChannels.Plan(Mosfet(), PinAssignment.Parse("A=1;K=2"), out why) == null, why);
var dupTpl = Mosfet(); dupTpl.Pins.Add(new TplPin { Name = "g", X = 0, Y = 0, Length = 10 });
D("SAFETY duplicate template pin", DualChannels.Plan(dupTpl, fsm, out why) == null, why);
D("SAFETY two-part map not planned", DualChannels.Plan(Mosfet(), fs, out why) == null, why);
var tall = Mosfet(); var mark = new TplPoly(); mark.Points.Add((150, 150)); mark.Points.Add((160, 250)); tall.Shapes.Add(mark);
D("SAFETY graphics above shared drain end", DualChannels.Plan(tall, fsm, out why) == null && why.Contains("highest"), why);
var both = DualChannels.Merge(PinAssignment.Parse("1:G=1;1:S=3;1:D=4;2:G=2;2:S=3;2:D=4"), out why);
D("common drain and source merge", both?.Format() == "D=4;G1=1;G2=2;S=3", both?.Format() ?? why);
var bothPlan = DualChannels.Plan(Mosfet(), both, out why);
D("common drain and source plan", bothPlan != null && bothPlan.Lines.Count == 4 && bothPlan.Pins.Count == 4, why);
Console.WriteLine($"dual MOSFET checks: {(dualFailures == 0 ? "all passed" : dualFailures + " FAILED")}");
