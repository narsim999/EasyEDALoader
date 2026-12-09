using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyEDA_Loader {
  /// <summary>A point in millimetres, in Altium's footprint frame (X right, Y up).</summary>
  public readonly record struct Pt(double X, double Y);

  /// <summary>A pad as the plugin draws it in Altium, in millimetres from the footprint origin.</summary>
  public sealed class PadGeometry {
    public string Number { get; set; }

    /// <summary>EasyEDA's shape: RECT, OVAL, ELLIPSE or POLYGON.</summary>
    public string Shape { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double XSize { get; set; }
    public double YSize { get; set; }

    /// <summary>Degrees counter-clockwise (Altium's sense, as the plugin sets it).</summary>
    public double Rotation { get; set; }
    public bool Bottom { get; set; }
    public bool HasHole { get; set; }

    /// <summary>The outline of a POLYGON pad (EasyEDA stores it with the rotation applied).</summary>
    public List<Pt> Points { get; set; } = new List<Pt>();
  }

  /// <summary>How a polygon pad is built: a small round pad for the connection, inside a copper area.</summary>
  public sealed class PolygonPadPlan {
    public List<Pt> Outline { get; set; }
    public double AnchorX { get; set; }
    public double AnchorY { get; set; }
    public double AnchorDiameter { get; set; }
  }

  /// <summary>
  /// Polygon (custom-shaped) pads. Altium draws one as a normal round pad, which carries the pad
  /// number and the net, inside a copper area of the exact outline, with solder mask and paste
  /// openings of the same outline. A polygon pad is only drawn when its outline is a plain closed
  /// shape around its own centre and its copper touches no pad with another number; any doubt and
  /// the part is refused. Pure geometry, unit tested.
  /// </summary>
  public static class PolygonPads {
    /// <summary>Smallest anchor pad drawn; a pad whose centre is closer to its edge is refused.</summary>
    public const double MinAnchorDiameter = 0.05;
    private const double Epsilon = 1e-9;

    /// <summary>The anchor pad and outline for one polygon pad, or the reason it cannot be drawn.</summary>
    public static (PolygonPadPlan Plan, string Problem) Plan(PadGeometry pad) {
      if (pad.HasHole) {
        return (null, "is a polygon pad with a hole, which the plugin does not draw");
      }
      var outline = Clean(pad.Points);
      if (outline.Count < 3) {
        return (null, "is a polygon pad with fewer than three corners");
      }
      if (Math.Abs(Area(outline)) < 1e-6) {
        return (null, "is a polygon pad with no area");
      }
      if (!IsSimple(outline)) {
        return (null, "is a polygon pad whose outline crosses itself");
      }
      if (!Contains(outline, pad.X, pad.Y)) {
        return (null, "is a polygon pad whose centre lies outside its outline");
      }
      // The anchor stays well inside the outline so it adds no copper of its own.
      double clearance = DistanceToOutline(outline, pad.X, pad.Y);
      double diameter = 1.6 * clearance;
      if (pad.XSize > 0 && pad.YSize > 0) {
        diameter = Math.Min(diameter, Math.Min(pad.XSize, pad.YSize));
      }
      diameter = Math.Floor(diameter * 1000) / 1000;  // whole micrometres
      if (diameter < MinAnchorDiameter) {
        return (null, "is a polygon pad too narrow at its centre for a connection point");
      }
      return (new PolygonPadPlan { Outline = outline, AnchorX = pad.X, AnchorY = pad.Y, AnchorDiameter = diameter }, null);
    }

    /// <summary>
    /// Null when every polygon pad of the footprint can be drawn and touches no pad with another
    /// number; otherwise the first problem.
    /// </summary>
    public static string Check(IReadOnlyList<PadGeometry> pads) {
      foreach (var pad in pads.Where(p => p.Shape == "POLYGON")) {
        var (plan, problem) = Plan(pad);
        if (problem != null) {
          return $"pad {pad.Number} {problem}";
        }
        foreach (var other in pads) {
          if (ReferenceEquals(other, pad) || other.Bottom != pad.Bottom ||
              string.Equals((other.Number ?? "").Trim(), (pad.Number ?? "").Trim(), StringComparison.Ordinal)) {
            continue;
          }
          var otherOutline = other.Shape == "POLYGON" ? Clean(other.Points) : Outline(other);
          if (otherOutline.Count >= 3 && Overlaps(plan.Outline, otherOutline)) {
            return $"pad {pad.Number}'s copper would touch pad {other.Number}";
          }
        }
      }
      return null;
    }

    /// <summary>
    /// The copper outline Altium draws for a RECT, OVAL or ELLIPSE pad. Round ends are drawn
    /// slightly outside the true arc, so the overlap test errs towards refusing.
    /// </summary>
    public static List<Pt> Outline(PadGeometry pad) {
      double w = pad.XSize / 2, h = pad.YSize / 2;
      var local = new List<Pt>();
      if (pad.Shape == "RECT") {
        local.AddRange(new[] { new Pt(-w, -h), new Pt(w, -h), new Pt(w, h), new Pt(-w, h) });
      } else {
        // Altium's round pad: an obround with semicircular ends on the shorter axis.
        const int Steps = 16;
        double r = Math.Min(w, h), grow = 1 / Math.Cos(Math.PI / Steps / 2);
        bool wide = w >= h;
        double half = (wide ? w : h) - r;
        for (int end = 0; end < 2; ++end) {
          double cx = wide ? (end == 0 ? half : -half) : 0, cy = wide ? 0 : (end == 0 ? half : -half);
          double start = wide ? (end == 0 ? -90 : 90) : (end == 0 ? 0 : 180);
          for (int i = 0; i <= Steps; ++i) {
            double a = (start + 180.0 * i / Steps) * Math.PI / 180;
            local.Add(new Pt(cx + r * grow * Math.Cos(a), cy + r * grow * Math.Sin(a)));
          }
        }
      }
      double t = pad.Rotation * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t);
      return local.Select(p => new Pt(pad.X + p.X * c - p.Y * s, pad.Y + p.X * s + p.Y * c)).ToList();
    }

    /// <summary>
    /// The same outline as <paramref name="expected"/>, allowing another starting corner or the
    /// other direction (Altium may store either), every corner within <paramref name="tolerance"/>.
    /// </summary>
    public static bool SameOutline(IReadOnlyList<Pt> expected, IReadOnlyList<Pt> actual, double tolerance) {
      var a = Clean(expected);
      var b = Clean(actual);
      if (a.Count != b.Count || a.Count == 0) {
        return false;
      }
      for (int direction = 0; direction < 2; ++direction) {
        var candidate = direction == 0 ? b : Enumerable.Reverse(b).ToList();
        for (int shift = 0; shift < candidate.Count; ++shift) {
          bool all = true;
          for (int i = 0; i < a.Count && all; ++i) {
            var p = candidate[(i + shift) % candidate.Count];
            all = Math.Abs(p.X - a[i].X) <= tolerance && Math.Abs(p.Y - a[i].Y) <= tolerance;
          }
          if (all) {
            return true;
          }
        }
      }
      return false;
    }

    // ---------------------------------------------------------------------------------------------
    // Geometry
    // ---------------------------------------------------------------------------------------------

    /// <summary>Drops repeated corners and a closing corner equal to the first.</summary>
    public static List<Pt> Clean(IEnumerable<Pt> points) {
      var list = new List<Pt>();
      foreach (var p in points ?? Enumerable.Empty<Pt>()) {
        if (list.Count == 0 || !Same(list[list.Count - 1], p)) {
          list.Add(p);
        }
      }
      while (list.Count > 1 && Same(list[0], list[list.Count - 1])) {
        list.RemoveAt(list.Count - 1);
      }
      return list;
    }

    /// <summary>Signed area (positive when the corners run counter-clockwise).</summary>
    public static double Area(IReadOnlyList<Pt> polygon) {
      double sum = 0;
      for (int i = 0; i < polygon.Count; ++i) {
        var a = polygon[i];
        var b = polygon[(i + 1) % polygon.Count];
        sum += a.X * b.Y - b.X * a.Y;
      }
      return sum / 2;
    }

    /// <summary>True when no two edges cross or touch, other than neighbours at their shared corner.</summary>
    public static bool IsSimple(IReadOnlyList<Pt> polygon) {
      int n = polygon.Count;
      for (int i = 0; i < n; ++i) {
        for (int j = i + 1; j < n; ++j) {
          bool neighbours = j == i + 1 || (i == 0 && j == n - 1);
          var a1 = polygon[i];
          var a2 = polygon[(i + 1) % n];
          var b1 = polygon[j];
          var b2 = polygon[(j + 1) % n];
          if (neighbours) {
            // Neighbours may only share their corner: folding back onto each other is not simple.
            var shared = j == i + 1 ? a2 : a1;
            var p = j == i + 1 ? a1 : a2;
            var q = j == i + 1 ? b2 : b1;
            if (Math.Abs(Cross(shared, p, q)) < Epsilon && Dot(shared, p, q) > 0) {
              return false;
            }
          } else if (SegmentsTouch(a1, a2, b1, b2)) {
            return false;
          }
        }
      }
      return true;
    }

    /// <summary>Inside or on the outline.</summary>
    public static bool Contains(IReadOnlyList<Pt> polygon, double x, double y) {
      var point = new Pt(x, y);
      bool inside = false;
      for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++) {
        var a = polygon[i];
        var b = polygon[j];
        if (OnSegment(a, b, point)) {
          return true;
        }
        if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) {
          inside = !inside;
        }
      }
      return inside;
    }

    /// <summary>The shortest distance from a point to the outline's edges.</summary>
    public static double DistanceToOutline(IReadOnlyList<Pt> polygon, double x, double y) {
      double best = double.MaxValue;
      for (int i = 0; i < polygon.Count; ++i) {
        var a = polygon[i];
        var b = polygon[(i + 1) % polygon.Count];
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length = dx * dx + dy * dy;
        double t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / length));
        double px = a.X + t * dx - x, py = a.Y + t * dy - y;
        best = Math.Min(best, Math.Sqrt(px * px + py * py));
      }
      return best;
    }

    /// <summary>True when the shapes share any point: crossing or touching edges, or one inside the other.</summary>
    public static bool Overlaps(IReadOnlyList<Pt> a, IReadOnlyList<Pt> b) {
      for (int i = 0; i < a.Count; ++i) {
        for (int j = 0; j < b.Count; ++j) {
          if (SegmentsTouch(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count])) {
            return true;
          }
        }
      }
      return Contains(b, a[0].X, a[0].Y) || Contains(a, b[0].X, b[0].Y);
    }

    private static bool SegmentsTouch(Pt a1, Pt a2, Pt b1, Pt b2) {
      double d1 = Cross(b1, b2, a1), d2 = Cross(b1, b2, a2), d3 = Cross(a1, a2, b1), d4 = Cross(a1, a2, b2);
      if (((d1 > Epsilon && d2 < -Epsilon) || (d1 < -Epsilon && d2 > Epsilon)) &&
          ((d3 > Epsilon && d4 < -Epsilon) || (d3 < -Epsilon && d4 > Epsilon))) {
        return true;
      }
      return OnSegment(b1, b2, a1) || OnSegment(b1, b2, a2) || OnSegment(a1, a2, b1) || OnSegment(a1, a2, b2);
    }

    private static bool OnSegment(Pt a, Pt b, Pt p) =>
        Math.Abs(Cross(a, b, p)) < Epsilon &&
        p.X >= Math.Min(a.X, b.X) - Epsilon && p.X <= Math.Max(a.X, b.X) + Epsilon &&
        p.Y >= Math.Min(a.Y, b.Y) - Epsilon && p.Y <= Math.Max(a.Y, b.Y) + Epsilon;

    private static double Cross(Pt o, Pt a, Pt b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static double Dot(Pt o, Pt a, Pt b) => (a.X - o.X) * (b.X - o.X) + (a.Y - o.Y) * (b.Y - o.Y);

    private static bool Same(Pt a, Pt b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;
  }
}
