using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PCB;

namespace JLCeebs {
  /// <summary>
  /// Checks footprints pad by pad. A footprint that is missing a pad, has a pad in the wrong place
  /// or has a pad of a shape the plugin cannot draw is never used: the pins of the symbol would
  /// then connect to the wrong copper, and nothing in Altium would point at the cause.
  /// </summary>
  internal static class FootprintCheck {
    /// <summary>A pad: its number, position relative to the centre of all pads, size and rotation.</summary>
    internal sealed class Pad {
      public string Name { get; set; }
      public double X { get; set; }
      public double Y { get; set; }
      public double XSize { get; set; }
      public double YSize { get; set; }
      public double Rotation { get; set; }

      public override string ToString() =>
          string.Format(CultureInfo.InvariantCulture, "{0} at ({1:0.###}, {2:0.###}) mm", Name, X, Y);
    }

    /// <summary>A copper, solder mask or paste area: its layer and outline in mm from the footprint origin.</summary>
    internal sealed class Region {
      public uint Layer { get; set; }
      public string LayerName { get; set; }
      public List<Pt> Outline { get; set; }
    }

    /// <summary>
    /// The first pad the plugin cannot create exactly, described for the user, or null. With
    /// polygon pads on, their outlines must also pass <see cref="PolygonPads.Check"/>.
    /// </summary>
    public static string UnsupportedPad(FootprintData footprint, bool polygonPads) {
      string problem = FootprintRules.UnsupportedPad(footprint, polygonPads);
      if (problem != null || !polygonPads || !Pads(footprint).Any(p => p.Shape == "POLYGON")) {
        return problem;
      }
      var ctx = new EeFootprintContext { Box = footprint.BoundingBox, Layers = footprint.Layers };
      ctx.UseFootprintOrigin(footprint);
      return PolygonPads.Check(Geometry(footprint, ctx));
    }

    /// <summary>Every pad as the plugin draws it, in mm from the footprint origin.</summary>
    public static List<PadGeometry> Geometry(FootprintData footprint, EeFootprintContext ctx) =>
        Pads(footprint).Select(p => Geometry(p, ctx)).ToList();

    public static PadGeometry Geometry(EeFootprintPad p, EeFootprintContext ctx) => new PadGeometry {
      Number = (p.Number ?? "").Trim(),
      Shape = p.Shape,
      X = EeFootprintShape.ConvertX(p.CenterX, ctx),
      Y = EeFootprintShape.ConvertY(p.CenterY, ctx),
      XSize = p.Width,
      YSize = p.Height,
      Rotation = p.Rotation,
      Bottom = ctx.Layers?.GetLayer(p.Layer ?? "")?.Name == "BottomLayer",
      HasHole = p.HoleRadius > 0,
      Points = (p.Points ?? new List<EePoint>())
          .Select(q => new Pt(EeFootprintShape.ConvertX(q.X, ctx), EeFootprintShape.ConvertY(q.Y, ctx))).ToList(),
    };

    /// <summary>
    /// The pads the footprint should have, from the EasyEDA data. A polygon pad is its round
    /// anchor pad.
    /// </summary>
    public static List<Pad> Expected(FootprintData footprint, EeFootprintContext ctx) =>
        Centre(Geometry(footprint, ctx).Select(p => {
          var plan = p.Shape == "POLYGON" ? PolygonPads.Plan(p).Plan : null;
          return new Pad {
            Name = p.Number,
            X = p.X,
            Y = p.Y,
            XSize = plan?.AnchorDiameter ?? p.XSize,
            YSize = plan?.AnchorDiameter ?? p.YSize,
            Rotation = plan != null ? 0 : p.Rotation,
          };
        }).ToList());

    /// <summary>The copper, mask and paste areas the polygon pads need.</summary>
    public static List<Region> ExpectedRegions(FootprintData footprint, EeFootprintContext ctx) {
      var list = new List<Region>();
      foreach (var pad in Geometry(footprint, ctx).Where(p => p.Shape == "POLYGON")) {
        var (plan, problem) = PolygonPads.Plan(pad);
        if (problem != null) {
          throw new InvalidOperationException($"pad {pad.Number} {problem}");
        }
        foreach (var layer in PolygonLayers(pad.Bottom)) {
          list.Add(new Region { Layer = new V7_Layer(layer).ID, LayerName = layer.ToString(), Outline = plan.Outline });
        }
      }
      return list;
    }

    /// <summary>Copper, solder mask and paste of one side.</summary>
    public static TLayerConstant[] PolygonLayers(bool bottom) => bottom
        ? new[] { TLayerConstant.eBottomLayer, TLayerConstant.eBottomSolder, TLayerConstant.eBottomPaste }
        : new[] { TLayerConstant.eTopLayer, TLayerConstant.eTopSolder, TLayerConstant.eTopPaste };

    /// <summary>The areas an Altium footprint has on the copper, solder mask and paste layers.</summary>
    public static List<Region> ActualRegions(IPCB_LibComponent footprint) {
      var layers = PolygonLayers(false).Concat(PolygonLayers(true)).ToDictionary(l => new V7_Layer(l).ID, l => l.ToString());
      var list = new List<Region>();
      var seen = new HashSet<string>(StringComparer.Ordinal);
      int visits = 0, byShape = 0;
      int x0 = footprint.GetState_XLocation(), y0 = footprint.GetState_YLocation();
      var iterator = footprint.GroupIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(TObjectId.eRegionObject));
        for (var obj = iterator.FirstPCBObject(); obj != null; obj = iterator.NextPCBObject()) {
          if (obj.GetState_ObjectID() != TObjectId.eRegionObject || obj is not IPCB_Region region) {
            continue;
          }
          uint layer = region.GetState_V7Layer()?.ID ?? 0;
          if (!layers.TryGetValue(layer, out string name)) {
            continue;
          }
          ++visits;
          var contour = region.GetMainContour();
          var outline = new List<Pt>();
          var shape = new System.Text.StringBuilder().Append(layer);
          for (int i = 0; i < (contour?.GetState_Count() ?? 0); ++i) {
            int px = contour.GetState_PointX(i), py = contour.GetState_PointY(i);
            shape.Append(';').Append(px).Append(',').Append(py);
            outline.Add(new Pt(AltiumApi.CoordToMm(px - x0), AltiumApi.CoordToMm(py - y0)));
          }
          // The iterator returns each region twice (it is registered with the library and with the
          // footprint), like the pads. Regions have no handle or unique id here, so a region with
          // exactly the same layer and corners is the same area: a second copy would not change
          // the copper, mask or paste anyway.
          string handle = obj.GetState_Handle();
          if (string.IsNullOrEmpty(handle)) {
            handle = obj.GetState_UniqueId();
          }
          if (string.IsNullOrEmpty(handle)) {
            handle = "shape:" + shape;
            ++byShape;
          }
          if (!seen.Add(handle)) {
            continue;
          }
          list.Add(new Region { Layer = layer, LayerName = name, Outline = outline });
        }
      } finally {
        footprint.GroupIterator_Destroy(ref iterator);
      }
      Log.Info($"Footprint {footprint.GetState_Pattern()}: {list.Count} copper/mask/paste areas ({visits} visits, {byShape} told apart by shape)");
      return list;
    }

    /// <summary>
    /// Null when the footprint has exactly the expected areas on its copper, mask and paste
    /// layers, every corner within 2 µm; otherwise the first difference.
    /// </summary>
    public static string CompareRegions(List<Region> expected, List<Region> actual) {
      const double Tolerance = 0.002;  // mm
      if (expected.Count != actual.Count) {
        return $"it has {actual.Count} copper/mask/paste areas, {expected.Count} were expected";
      }
      var unused = new List<Region>(actual);
      foreach (var want in expected) {
        var match = unused.FirstOrDefault(r => r.Layer == want.Layer && PolygonPads.SameOutline(want.Outline, r.Outline, Tolerance));
        if (match == null) {
          return $"the {want.LayerName} area of a polygon pad is missing or different";
        }
        unused.Remove(match);
      }
      return null;
    }

    /// <summary>The pads an Altium footprint actually has.</summary>
    public static List<Pad> Actual(IPCB_LibComponent footprint) {
      var list = new List<Pad>();
      // The iterator can return a primitive more than once (the importer registers each one with
      // the library and with the footprint), so pads are told apart by their object handle.
      var seen = new HashSet<string>(StringComparer.Ordinal);
      int visits = 0;
      var iterator = footprint.GroupIterator_Create();
      try {
        iterator.AddFilter_ObjectSet(new TObjectSet(TObjectId.ePadObject));
        for (var obj = iterator.FirstPCBObject(); obj != null; obj = iterator.NextPCBObject()) {
          if (obj.GetState_ObjectID() != TObjectId.ePadObject || obj is not IPCB_Pad pad) {
            continue;
          }
          ++visits;
          string handle = obj.GetState_Handle();
          if (string.IsNullOrEmpty(handle)) {
            handle = obj.GetState_UniqueId();
          }
          if (!string.IsNullOrEmpty(handle) && !seen.Add(handle)) {
            continue;
          }
          list.Add(new Pad {
            Name = (pad.GetState_Name() ?? "").Trim(),
            X = AltiumApi.CoordToMm(pad.GetState_XLocation() - footprint.GetState_XLocation()),
            Y = AltiumApi.CoordToMm(pad.GetState_YLocation() - footprint.GetState_YLocation()),
            XSize = AltiumApi.CoordToMm(pad.GetState_TopXSize()),
            YSize = AltiumApi.CoordToMm(pad.GetState_TopYSize()),
            Rotation = pad.GetState_Rotation(),
          });
        }
      } finally {
        footprint.GroupIterator_Destroy(ref iterator);
      }
      Log.Info($"Footprint {footprint.GetState_Pattern()}: {list.Count} pads ({visits} visits)");
      return Centre(list);
    }

    /// <summary>
    /// Returns null when every expected pad is present once, with its number, in its place (and,
    /// with <paramref name="sizes"/>, with its size and rotation); otherwise the first difference.
    /// </summary>
    public static string Compare(List<Pad> expected, List<Pad> actual, bool sizes) {
      const double Tolerance = 0.01;  // mm
      if (expected.Count == 0) {
        return "the EasyEDA footprint has no pads";
      }
      if (expected.Count != actual.Count) {
        return $"it has {actual.Count} pads, the EasyEDA footprint has {expected.Count}";
      }
      var unused = new List<Pad>(actual);
      foreach (var want in expected) {
        var match = unused.FirstOrDefault(p =>
            string.Equals(p.Name, want.Name, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs(p.X - want.X) <= Tolerance && Math.Abs(p.Y - want.Y) <= Tolerance &&
            (!sizes || (Math.Abs(p.XSize - want.XSize) <= Tolerance && Math.Abs(p.YSize - want.YSize) <= Tolerance &&
                        AngleDifference(p.Rotation, want.Rotation) <= 0.01)));
        if (match == null) {
          return $"pad {want} is missing or different";
        }
        unused.Remove(match);
      }
      return null;
    }

    private static IEnumerable<EeFootprintPad> Pads(FootprintData footprint) =>
        footprint?.Shapes?.OfType<EeFootprintPad>() ?? Enumerable.Empty<EeFootprintPad>();

    /// <summary>Positions relative to the centre of all pads, so the footprint origin does not matter.</summary>
    private static List<Pad> Centre(List<Pad> pads) {
      if (pads.Count == 0) {
        return pads;
      }
      double cx = pads.Average(p => p.X), cy = pads.Average(p => p.Y);
      foreach (var pad in pads) {
        pad.X -= cx;
        pad.Y -= cy;
      }
      return pads;
    }

    private static double AngleDifference(double a, double b) {
      double d = Math.Abs(((a - b) % 360 + 360) % 360);
      return Math.Min(d, 360 - d);
    }
  }
}
