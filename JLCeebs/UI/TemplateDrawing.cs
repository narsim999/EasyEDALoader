using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace JLCeebs {
  /// <summary>
  /// Draws a symbol laid out by <see cref="SymbolPlan"/> (the user's template, as the import will
  /// draw it) on a preview canvas, with each pin labelled with the pads it connects to.
  /// </summary>
  internal static class TemplateDrawing {
    private static readonly Brush Body = Frozen(Color.FromRgb(0x6F, 0xA8, 0xFF));
    private static readonly Brush PinBrush = Frozen(Color.FromRgb(0xE0, 0xE0, 0xE0));
    private static readonly Brush PadBrush = Frozen(Color.FromRgb(0xFF, 0xC0, 0x00));
    private static readonly Brush TextBrush = Frozen(Color.FromRgb(0xA8, 0xA8, 0xA8));
    private const double Margin = 60;

    public static void Draw(Canvas canvas, TemplateModel template, SymbolPlan plan) {
      canvas.Children.Clear();
      var pins = template.Pins.GroupBy(p => (p.Name ?? "").Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First());
      var (minX, minY, maxX, maxY) = template.Bounds();
      double last = plan.ChannelOffsets.Count > 0 ? plan.ChannelOffsets.Max() : 0;
      maxX += last;
      Point P(double x, double y) => new Point(x - minX + Margin, maxY - y + Margin);

      foreach (double dx in plan.ChannelOffsets) {
        foreach (var shape in template.Shapes) {
          var element = Shape(shape, dx, P);
          if (element != null) {
            canvas.Children.Add(element);
          }
        }
      }
      foreach (var line in plan.Lines) {
        canvas.Children.Add(Segment(P(line.X1, line.Y1), P(line.X2, line.Y2), PinBrush));
      }
      foreach (var placed in plan.Pins) {
        var pin = placed.Source ?? pins[placed.SourceName.Trim().ToUpperInvariant()];
        var a = P(pin.X + placed.Dx, pin.Y);
        var b = P(pin.HotX + placed.Dx, pin.HotY);
        canvas.Children.Add(Segment(a, b, PinBrush));
        var label = Label(string.Join(",", placed.Pads ?? Array.Empty<string>()), PadBrush, 34);
        var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        if (pin.Vertical) {
          Place(label, mid.X + 10, mid.Y - label.DesiredSize.Height / 2);
        } else {
          Place(label, mid.X - label.DesiredSize.Width / 2, mid.Y - label.DesiredSize.Height - 4);
        }
        canvas.Children.Add(label);
      }
      foreach (var text in new[] { template.Designator, template.Comment }.Where(t => t != null)) {
        var label = Label(text.Text, TextBrush, 34);
        var at = P(text.X + plan.TextDx, text.Y);
        Place(label, at.X, at.Y - label.DesiredSize.Height);
        canvas.Children.Add(label);
      }
    }

    private static UIElement Shape(TplShape shape, double dx, Func<double, double, Point> p) {
      switch (shape) {
        case TplPoly poly when poly.Points.Count >= 2: {
          var points = new PointCollection(poly.Points.Select(q => p(q.X + dx, q.Y)));
          if (poly.Closed) {
            return new Polygon { Points = points, Stroke = Body, StrokeThickness = 6, Fill = poly.Filled ? Body : null };
          }
          return new Polyline { Points = points, Stroke = Body, StrokeThickness = 6, StrokeLineJoin = PenLineJoin.Round };
        }
        case TplRect rect: {
          var a = p(Math.Min(rect.X1, rect.X2) + dx, Math.Max(rect.Y1, rect.Y2));
          var element = new Rectangle {
            Width = Math.Abs(rect.X2 - rect.X1), Height = Math.Abs(rect.Y2 - rect.Y1),
            RadiusX = rect.Radius, RadiusY = rect.Radius,
            Stroke = Body, StrokeThickness = 6, Fill = rect.Filled ? Body : null,
          };
          Place(element, a.X, a.Y);
          return element;
        }
        case TplArc arc: {
          double sweep = ((arc.End - arc.Start) % 360 + 360) % 360;
          if (arc.FullEllipse || sweep == 0) {
            var a = p(arc.Cx - arc.Rx + dx, arc.Cy + arc.Ry);
            var ellipse = new Ellipse { Width = 2 * arc.Rx, Height = 2 * arc.Ry, Stroke = Body, StrokeThickness = 6, Fill = arc.Filled ? Body : null };
            Place(ellipse, a.X, a.Y);
            return ellipse;
          }
          double s = arc.Start * Math.PI / 180, e = arc.End * Math.PI / 180;
          var start = p(arc.Cx + dx + arc.Rx * Math.Cos(s), arc.Cy + arc.Ry * Math.Sin(s));
          var end = p(arc.Cx + dx + arc.Rx * Math.Cos(e), arc.Cy + arc.Ry * Math.Sin(e));
          // Counter-clockwise with Y up is clockwise on the screen (Y down).
          var figure = new PathFigure { StartPoint = start, IsClosed = false };
          figure.Segments.Add(new ArcSegment(end, new Size(arc.Rx, arc.Ry), 0, sweep > 180, SweepDirection.Clockwise, true));
          var geometry = new PathGeometry();
          geometry.Figures.Add(figure);
          return new Path { Data = geometry, Stroke = Body, StrokeThickness = 6 };
        }
        case TplText text: {
          var label = Label(text.Text, Body, 34);
          var at = p(text.X + dx, text.Y);
          Place(label, at.X, at.Y - label.DesiredSize.Height);
          return label;
        }
      }
      return null;
    }

    private static Line Segment(Point a, Point b, Brush brush) => new Line {
      X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = brush, StrokeThickness = 6,
      StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };

    private static TextBlock Label(string text, Brush brush, double size) {
      var label = new TextBlock { Text = text ?? "", Foreground = brush, FontSize = size };
      label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      return label;
    }

    private static void Place(UIElement element, double left, double top) {
      Canvas.SetLeft(element, left);
      Canvas.SetTop(element, top);
    }

    private static Brush Frozen(Color color) {
      var brush = new SolidColorBrush(color);
      brush.Freeze();
      return brush;
    }
  }
}
