using System;
using System.Collections.Generic;

namespace EasyEDA_Loader {
  /// <summary>
  /// What adding a part will do, worked out from the downloaded data with the same checks the
  /// import runs, so problems show before Add is clicked. Pure logic, unit tested.
  /// </summary>
  public static class ImportPreview {
    /// <summary>A short line for the results list and preview, e.g. "Uses your NMOS template".</summary>
    public static string Describe(ComponentInfo component, PartFacts facts, bool useTemplates, bool polygonPads) {
      if (component == null) {
        return "No EasyEDA symbol/footprint";
      }
      List<SymbolData> parts;
      try {
        parts = SymbolParts.Of(component);
      } catch (InvalidOperationException ex) {
        return "Can't add: " + FirstSentence(ex.Message);
      }
      var footprint = component.PackageDetail?.Footprint;
      if (footprint == null) {
        return "Can't add: no footprint";
      }
      string pad = FootprintCheck.UnsupportedPad(footprint, polygonPads);
      if (pad != null) {
        return "Can't add: " + pad;
      }
      var orphans = PinPadMatch.PinsWithoutPad(parts, footprint);
      if (orphans.Count > 0) {
        return $"Can't add: symbol pin(s) {string.Join(", ", orphans)} have no footprint pad";
      }
      if (!useTemplates || facts == null) {
        return "Uses EasyEDA's symbol";
      }
      var naming = PartClassifier.Name(facts);
      if (naming.TemplateName == null) {
        return "Uses EasyEDA's symbol";
      }
      var result = PinAssigner.Build(naming, parts, footprint);
      string template = naming.TemplateName.Replace("_TEMPLATE_", "");
      return result.Assignment != null
          ? $"Uses your {template} template"
          : $"Uses EasyEDA's symbol ({result.Problem})";
    }

    private static string FirstSentence(string text) {
      int dot = text.IndexOf(". ", StringComparison.Ordinal);
      return dot > 0 ? text.Substring(0, dot) : text.TrimEnd('.');
    }
  }
}
