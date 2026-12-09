using System.Threading;
using System.Threading.Tasks;

namespace EasyEDA_Loader {
  /// <summary>Downloads what the importer needs for one part.</summary>
  public static class PartDownload {
    /// <summary>
    /// The part's facts and its EasyEDA symbol and footprint, ready to import; null when EasyEDA
    /// has no symbol or footprint for it. <paramref name="jlc"/> fills in facts EasyEDA's product
    /// search does not return.
    /// </summary>
    public static async Task<ComponentSelection> SelectionAsync(EasyedaApi api, string lcsc, JlcPart jlc,
                                                                CancellationToken token) {
      var infoTask = api.GetPartAsync(lcsc, token);
      var jsonTask = api.GetComponentJsonAsync(lcsc, token);
      await Task.WhenAll(infoTask, jsonTask).ConfigureAwait(false);
      var info = infoTask.Result ?? (jlc != null ? EasyedaApi.FromJlcPart(jlc) : null);
      if (info?.Facts != null && info.Facts.Datasheet == null) {
        info.Facts.Datasheet = jlc?.Datasheet;
      }
      var component = jsonTask.Result?.Component;
      if (component == null || info == null) {
        return null;
      }
      var footprint = component.PackageDetail?.Footprint;
      return new ComponentSelection {
        RequestedLcsc = lcsc,
        PartInfo = info,
        Root = jsonTask.Result,
        IncludeFootprint = footprint != null,
        Include3dModel = footprint?.GetModel() != null,
      };
    }
  }
}
