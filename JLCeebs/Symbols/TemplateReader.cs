using System;
using System.Collections.Generic;
using System.Linq;
using SCH;

namespace JLCeebs {
  /// <summary>Reads a symbol template from Altium into a plain <see cref="TemplateModel"/> (mils, Y up).</summary>
  internal static class TemplateReader {
    private static readonly HashSet<TObjectId> Drawn = new HashSet<TObjectId> {
      TObjectId.ePin, TObjectId.eLine, TObjectId.ePolyline, TObjectId.ePolygon, TObjectId.eRectangle,
      TObjectId.eRoundRectangle, TObjectId.eArc, TObjectId.eEllipticalArc, TObjectId.eEllipse, TObjectId.eLabel,
      TObjectId.eBezier, TObjectId.eImage, TObjectId.ePie, TObjectId.eTextFrame, TObjectId.eNote,
    };

    public static TemplateModel Read(ISch_Component template) {
      var model = new TemplateModel();
      double perMil = AltiumApi.MilsToCoord(1);
      double M(int coord) => coord / perMil;

      foreach (var child in SymbolTemplates.Children(template)) {
        var kind = child.GetState_ObjectId();
        // Parameters and models are children too; only pins and drawing primitives are read.
        // (Altium's wrappers claim every interface, so the kind is checked, never "is".)
        if (!Drawn.Contains(kind)) {
          continue;
        }
        if (((ISch_GraphicalObject)child).GetState_OwnerPartId() > 1) {
          continue;  // only part 1 (and part 0, common to all parts) is used
        }
        switch (kind) {
          case TObjectId.ePin: {
            var pin = (ISch_Pin)child;
            var at = pin.GetState_Location();
            model.Pins.Add(new TplPin {
              Name = (pin.GetState_Name() ?? "").Trim(),
              Designator = (pin.GetState_Designator() ?? "").Trim(),
              X = M(at.X),
              Y = M(at.Y),
              Length = M(pin.GetState_PinLength()),
              Angle = pin.GetState_Orientation() switch {
                TRotationBy90.eRotate90 => 90,
                TRotationBy90.eRotate180 => 180,
                TRotationBy90.eRotate270 => 270,
                _ => 0,
              },
            });
            break;
          }
          case TObjectId.eLine: {
            var line = (ISch_Line)child;
            var a = line.GetState_Location();
            var b = line.GetState_Corner();
            var poly = new TplPoly();
            poly.Points.Add((M(a.X), M(a.Y)));
            poly.Points.Add((M(b.X), M(b.Y)));
            model.Shapes.Add(poly);
            break;
          }
          case TObjectId.ePolyline:
          case TObjectId.ePolygon: {
            var polygon = (ISch_Polygon)child;
            var poly = new TplPoly { Closed = kind == TObjectId.ePolygon };
            poly.Filled = poly.Closed && polygon.GetState_IsSolid();
            int n = polygon.GetState_VerticesCount();
            for (int i = 1; i <= n; ++i) {
              var v = polygon.GetState_Vertex(i);
              poly.Points.Add((M(v.X), M(v.Y)));
            }
            model.Shapes.Add(poly);
            break;
          }
          case TObjectId.eRectangle:
          case TObjectId.eRoundRectangle: {
            var rect = (ISch_Rectangle)child;
            var a = rect.GetState_Location();
            var b = rect.GetState_Corner();
            model.Shapes.Add(new TplRect {
              X1 = M(a.X), Y1 = M(a.Y), X2 = M(b.X), Y2 = M(b.Y),
              Filled = rect.GetState_IsSolid(),
              Radius = kind == TObjectId.eRoundRectangle ? M(((ISch_RoundRectangle)child).GetState_CornerXRadius()) : 0,
            });
            break;
          }
          case TObjectId.eArc:
          case TObjectId.eEllipticalArc: {
            var arc = (ISch_Arc)child;
            var c = arc.GetState_Location();
            double r = M(arc.GetState_Radius());
            model.Shapes.Add(new TplArc {
              Cx = M(c.X), Cy = M(c.Y), Rx = r,
              Ry = kind == TObjectId.eEllipticalArc ? M(((ISch_EllipticalArc)child).GetState_SecondaryRadius()) : r,
              Start = arc.GetState_StartAngle(), End = arc.GetState_EndAngle(),
            });
            break;
          }
          case TObjectId.eEllipse: {
            var ellipse = (ISch_Ellipse)child;
            var c = ellipse.GetState_Location();
            model.Shapes.Add(new TplArc {
              Cx = M(c.X), Cy = M(c.Y), Rx = M(ellipse.GetState_Radius()), Ry = M(ellipse.GetState_SecondaryRadius()),
              FullEllipse = true, Filled = false,
            });
            break;
          }
          case TObjectId.eLabel: {
            var at = ((ISch_GraphicalObject)child).GetState_Location();
            model.Shapes.Add(new TplText { X = M(at.X), Y = M(at.Y), Text = child.GetState_Text() });
            break;
          }
          case TObjectId.eBezier:
          case TObjectId.eImage:
          case TObjectId.ePie:
          case TObjectId.eTextFrame:
          case TObjectId.eNote:
            model.Unsupported ??= kind.ToString().Substring(1).ToLowerInvariant();
            break;
        }
      }
      model.Designator = Text(template.GetState_SchDesignator(), "Q?", M);
      model.Comment = Text(template.GetState_SchComment(), null, M);
      return model;
    }

    private static TplText Text(ISch_Parameter parameter, string fallback, Func<int, double> m) {
      if (parameter == null || parameter.GetState_IsHidden()) {
        return null;
      }
      var at = parameter.GetState_Location();
      return new TplText { X = m(at.X), Y = m(at.Y), Text = parameter.GetState_Text() ?? fallback };
    }
  }
}
