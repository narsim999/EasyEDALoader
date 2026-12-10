using System;
using System.Collections.Generic;
using System.Linq;

namespace JLCeebs {
  /// <summary>
  /// A symbol template as plain geometry, in mils with Y pointing up (Altium's convention). Read
  /// from the library by <c>TemplateReader</c>; used to lay out the symbol (<see cref="SymbolPlan"/>)
  /// and to draw the preview. Pure data, unit tested.
  /// </summary>
  public sealed class TemplateModel {
    public List<TplPin> Pins { get; } = new List<TplPin>();
    public List<TplShape> Shapes { get; } = new List<TplShape>();

    /// <summary>Text positions of the designator and comment, when the template shows them.</summary>
    public TplText Designator { get; set; }
    public TplText Comment { get; set; }

    /// <summary>
    /// The first primitive the preview cannot draw (for example a bezier or an image), or null. The
    /// layout does not depend on it; only the preview falls back to EasyEDA's drawing.
    /// </summary>
    public string Unsupported { get; set; }

    /// <summary>The extent of the pins and the drawable shapes.</summary>
    public (double MinX, double MinY, double MaxX, double MaxY) Bounds() {
      var xs = new List<double>();
      var ys = new List<double>();
      foreach (var p in Pins) {
        xs.Add(p.X);
        xs.Add(p.HotX);
        ys.Add(p.Y);
        ys.Add(p.HotY);
      }
      foreach (var s in Shapes) {
        var (x0, y0, x1, y1) = s.Bounds();
        xs.Add(x0);
        xs.Add(x1);
        ys.Add(y0);
        ys.Add(y1);
      }
      if (xs.Count == 0) {
        return (0, 0, 0, 0);
      }
      return (xs.Min(), ys.Min(), xs.Max(), ys.Max());
    }
  }

  /// <summary>A template pin. (X, Y) is where it joins the body; it points <see cref="Angle"/> degrees.</summary>
  public sealed class TplPin {
    public string Name { get; set; }

    /// <summary>The pin's own designator (its first pad); used when drawing a library part.</summary>
    public string Designator { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Length { get; set; }

    /// <summary>0 = right, 90 = up, 180 = left, 270 = down.</summary>
    public int Angle { get; set; }

    /// <summary>The electrical end, where a wire connects.</summary>
    public double HotX => X + Length * Math.Round(Math.Cos(Angle * Math.PI / 180));
    public double HotY => Y + Length * Math.Round(Math.Sin(Angle * Math.PI / 180));
    public bool Vertical => Angle == 90 || Angle == 270;
  }

  public abstract class TplShape {
    public bool Filled { get; set; }
    public abstract (double MinX, double MinY, double MaxX, double MaxY) Bounds();
  }

  /// <summary>A line, polyline or polygon.</summary>
  public sealed class TplPoly : TplShape {
    public List<(double X, double Y)> Points { get; } = new List<(double, double)>();
    public bool Closed { get; set; }

    public override (double, double, double, double) Bounds() =>
        Points.Count == 0 ? (0, 0, 0, 0)
                          : (Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y));
  }

  public sealed class TplRect : TplShape {
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public double Radius { get; set; }

    public override (double, double, double, double) Bounds() =>
        (Math.Min(X1, X2), Math.Min(Y1, Y2), Math.Max(X1, X2), Math.Max(Y1, Y2));
  }

  /// <summary>An ellipse, or an arc of one (angles in degrees, counter-clockwise from +X).</summary>
  public sealed class TplArc : TplShape {
    public double Cx { get; set; }
    public double Cy { get; set; }
    public double Rx { get; set; }
    public double Ry { get; set; }
    public double Start { get; set; }
    public double End { get; set; } = 360;
    public bool FullEllipse { get; set; }

    public override (double, double, double, double) Bounds() => (Cx - Rx, Cy - Ry, Cx + Rx, Cy + Ry);
  }

  public sealed class TplText : TplShape {
    public double X { get; set; }
    public double Y { get; set; }
    public string Text { get; set; }

    public override (double, double, double, double) Bounds() => (X, Y, X + 10 * (Text?.Length ?? 0), Y + 10);
  }

  /// <summary>
  /// How a template becomes a symbol: which template pins appear where, with which name and pads.
  /// A dual MOSFET is drawn as ONE part: the template twice, side by side, with pins named G1, D1,
  /// S1, G2, D2, S2. A pin whose pads are the same in both channels (the common drain of an
  /// FS8205A) appears once, on channel 1; channel 2 gets the same pin drawn as a plain line,
  /// joined to channel 1's pin end by a line. Pure logic, unit tested.
  /// </summary>
  public sealed class SymbolPlan {
    public sealed class PlacedPin {
      public string SourceName { get; set; }
      public int Channel { get; set; }
      public string Name { get; set; }
      public IReadOnlyList<string> Pads { get; set; }
      public double Dx { get; set; }

      /// <summary>The pin itself, when names are not unique (a library part drawn as is).</summary>
      public TplPin Source { get; set; }
    }

    public sealed class PlacedLine {
      public double X1 { get; set; }
      public double Y1 { get; set; }
      public double X2 { get; set; }
      public double Y2 { get; set; }
    }

    public List<PlacedPin> Pins { get; } = new List<PlacedPin>();
    public List<PlacedLine> Lines { get; } = new List<PlacedLine>();

    /// <summary>X offset of each copy of the template graphics (one entry per channel).</summary>
    public List<double> ChannelOffsets { get; } = new List<double>();

    /// <summary>X offset for the designator and comment (past the last channel).</summary>
    public double TextDx { get; set; }

    public bool Dual => ChannelOffsets.Count > 1;
  }

  public static class DualChannels {
    /// <summary>Space between the two channels of a dual part, in mils.</summary>
    public const double Gap = 200;

    /// <summary>
    /// Turns a two-part assignment (parts A and B with the same pin names) into a one-part
    /// assignment: a pin with the same pads in both channels keeps its name ("D"), other pins get
    /// the channel number ("G1", "G2"). Returns null, with the reason, when the channels share only
    /// some pads of a pin, or when the result would give one pad to two pins.
    /// </summary>
    public static PinAssignment Merge(PinAssignment twoPart, out string problem) {
      problem = null;
      if (twoPart == null || twoPart.PartCount != 2) {
        problem = "not a two-channel part";
        return null;
      }
      var names1 = twoPart.PinNames(1).ToHashSet();
      var names2 = twoPart.PinNames(2).ToHashSet();
      if (!names1.SetEquals(names2)) {
        problem = "the two channels have different pins";
        return null;
      }
      var merged = new PinAssignment();
      foreach (string name in names1.OrderBy(n => n, StringComparer.Ordinal)) {
        if (name.Length == 0 || char.IsDigit(name[name.Length - 1])) {
          problem = $"pin name '{name}' ends in a digit";
          return null;
        }
        var a = twoPart.PadsFor(1, name);
        var b = twoPart.PadsFor(2, name);
        var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        if (setA.SetEquals(b)) {
          merged.Add(1, name, a);
        } else if (!setA.Overlaps(b)) {
          merged.Add(1, name + "1", a);
          merged.Add(1, name + "2", b);
        } else {
          problem = $"the channels share some but not all pads of pin {name}";
          return null;
        }
      }
      string conflict = merged.Conflict();
      if (conflict != null) {
        problem = conflict;
        return null;
      }
      var before = new HashSet<string>(twoPart.AllPads, StringComparer.OrdinalIgnoreCase);
      if (!before.SetEquals(merged.AllPads)) {
        problem = "the merged pins do not cover the same pads";
        return null;
      }
      return merged;
    }

    /// <summary>
    /// Lays out a template for a one-part assignment. When the assignment's pin names are the
    /// template's, the template is used once; when they are the template's names with 1 and 2
    /// (see <see cref="Merge"/>), it is used twice side by side. Returns null, with the reason, when
    /// the names do not fit the template or a shared pin does not point up or down.
    /// </summary>
    public static SymbolPlan Plan(TemplateModel template, PinAssignment assignment, out string problem) {
      problem = null;
      if (template == null || assignment == null) {
        problem = "no template or pin map";
        return null;
      }
      if (assignment.PartCount != 1) {
        problem = "the pin map has more than one part";
        return null;
      }
      var templatePins = template.Pins.GroupBy(p => Norm(p.Name)).ToList();
      if (templatePins.Any(g => g.Count() != 1)) {
        problem = $"template pin '{templatePins.First(g => g.Count() != 1).Key}' appears more than once";
        return null;
      }
      var byName = template.Pins.ToDictionary(p => Norm(p.Name));
      var wanted = assignment.PinNames(1).ToHashSet();
      var plan = new SymbolPlan();

      if (wanted.SetEquals(byName.Keys)) {
        plan.ChannelOffsets.Add(0);
        foreach (var pin in template.Pins) {
          plan.Pins.Add(new SymbolPlan.PlacedPin {
            SourceName = pin.Name, Channel = 1, Name = Norm(pin.Name), Pads = assignment.PadsFor(1, pin.Name), Dx = 0,
          });
        }
        return plan;
      }

      // Two channels: every template pin is either shared ("D") or split ("D1" and "D2").
      var (minX, _, maxX, _) = template.Bounds();
      double offset = Math.Ceiling((maxX - minX + Gap) / 100) * 100;
      plan.ChannelOffsets.Add(0);
      plan.ChannelOffsets.Add(offset);
      plan.TextDx = offset;
      var used = new HashSet<string>();
      foreach (var pin in template.Pins) {
        string name = Norm(pin.Name);
        if (wanted.Contains(name)) {
          if (!pin.Vertical) {
            problem = $"shared pin {name} of the template must point up or down";
            return null;
          }
          // The joining line runs along the pin ends; it must lie outside everything else in the
          // template (above it for a pin pointing up, below for one pointing down), so it can never
          // cross or touch another pin or line.
          var (_, minY, _, maxY) = template.Bounds();
          if ((pin.Angle == 90 && pin.HotY < maxY - 0.5) || (pin.Angle == 270 && pin.HotY > minY + 0.5)) {
            problem = $"shared pin {name} of the template must be the {(pin.Angle == 90 ? "highest" : "lowest")} point of the symbol";
            return null;
          }
          used.Add(name);
          plan.Pins.Add(new SymbolPlan.PlacedPin {
            SourceName = pin.Name, Channel = 1, Name = name, Pads = assignment.PadsFor(1, name), Dx = 0,
          });
          // Channel 2 draws the pin as a line and joins its end to channel 1's.
          plan.Lines.Add(new SymbolPlan.PlacedLine { X1 = pin.X + offset, Y1 = pin.Y, X2 = pin.HotX + offset, Y2 = pin.HotY });
          plan.Lines.Add(new SymbolPlan.PlacedLine { X1 = pin.HotX, Y1 = pin.HotY, X2 = pin.HotX + offset, Y2 = pin.HotY });
        } else if (wanted.Contains(name + "1") && wanted.Contains(name + "2")) {
          used.Add(name + "1");
          used.Add(name + "2");
          for (int channel = 1; channel <= 2; ++channel) {
            plan.Pins.Add(new SymbolPlan.PlacedPin {
              SourceName = pin.Name, Channel = channel, Name = name + channel,
              Pads = assignment.PadsFor(1, name + channel), Dx = plan.ChannelOffsets[channel - 1],
            });
          }
        } else {
          problem = $"template pin {name} has no pads in the pin map";
          return null;
        }
      }
      var left = wanted.Except(used).ToList();
      if (left.Count > 0) {
        problem = $"pin map pin {left[0]} has no template pin";
        return null;
      }
      // A joining line must not touch any other pin's end: on a sheet it would look connected.
      foreach (var join in plan.Lines.Where((l, i) => i % 2 == 1)) {
        foreach (var placed in plan.Pins) {
          var source = byName[Norm(placed.SourceName)];
          double x = source.HotX + placed.Dx, y = source.HotY;
          bool own = Math.Abs(x - join.X1) < 0.5 && Math.Abs(y - join.Y1) < 0.5 && wanted.Contains(placed.Name) &&
                     placed.Name == Norm(placed.SourceName);
          bool touches = Math.Abs(y - join.Y1) < 0.5 && x > Math.Min(join.X1, join.X2) - 0.5 &&
                         x < Math.Max(join.X1, join.X2) + 0.5;
          if (touches && !own) {
            problem = $"the line joining the shared pins would touch pin {placed.Name}";
            return null;
          }
        }
      }
      return plan;
    }

    private static string Norm(string name) => (name ?? "").Trim().ToUpperInvariant();
  }
}

namespace JLCeebs {
  /// <summary>A component read from the plugin's schematic library, for the preview.</summary>
  public sealed class LibrarySymbol {
    public TemplateModel Model { get; set; }

    /// <summary>The template the part was drawn with ("JLCeebs Template"), or null.</summary>
    public string Template { get; set; }

    /// <summary>The stored pin to pad map ("JLCeebs Pin Map"), or null.</summary>
    public string PinMap { get; set; }

    public int PartCount { get; set; } = 1;

    /// <summary>
    /// A plan that draws this library part exactly as it is (part A only for a multi-part part),
    /// each pin labelled with the pads the stored pin map gives it, else with its designator.
    /// </summary>
    public SymbolPlan AsIs() {
      var plan = new SymbolPlan();
      plan.ChannelOffsets.Add(0);
      var map = PartCount == 1 && !string.IsNullOrEmpty(PinMap) ? PinAssignment.Parse(PinMap) : null;
      foreach (var pin in Model.Pins) {
        var pads = map?.PadsFor(1, pin.Name);
        plan.Pins.Add(new SymbolPlan.PlacedPin {
          SourceName = pin.Name, Channel = 1, Name = pin.Name, Source = pin,
          Pads = pads ?? new[] { pin.Designator ?? "" }, Dx = 0,
        });
      }
      return plan;
    }
  }
}
