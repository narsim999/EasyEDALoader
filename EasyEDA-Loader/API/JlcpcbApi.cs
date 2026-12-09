using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EasyEDA_Loader {
  /// <summary>
  /// Client for the public JLCPCB parts library API, the same API behind jlcpcb.com/parts. Every
  /// search is live, so stock and prices are current as of the search.
  /// </summary>
  public sealed class JlcpcbApi {
    private const string SearchUrl =
        "https://jlcpcb.com/api/overseas-pcb-order/v1/shoppingCart/smtGood/selectSmtComponentList/v2";

    private const int FirstPassivePages = 3;
    private const int MaxPassivePages = 5;
    private static readonly TimeSpan CategoryCacheAge = TimeSpan.FromDays(1);
    private static List<JlcCategory> _categories;

    // ---------------------------------------------------------------------------------------------
    // Search
    // ---------------------------------------------------------------------------------------------

    public async Task<JlcPage> SearchAsync(JlcSearch search, CancellationToken token) {
      var body = new JObject {
        ["currentPage"] = search.Page,
        ["pageSize"] = search.PageSize,
        ["searchSource"] = "search",
        ["searchType"] = 3,
        ["keyword"] = string.IsNullOrWhiteSpace(search.Keyword) ? null : search.Keyword.Trim(),
        ["firstSortName"] = search.FirstCategory,
        ["secondSortName"] = search.SecondCategory,
        ["componentAttributeList"] = new JArray(),
        ["componentBrandList"] = new JArray(),
        ["paramList"] = new JArray(),
        ["componentSpecificationList"] = new JArray(search.Packages.Where(p => !string.IsNullOrWhiteSpace(p))
                                                                   .Select(p => p.Trim()).Distinct()),
        ["stockFlag"] = search.InStockOnly,
      };
      if (search.BasicOnly) {
        body["componentLibraryType"] = "base";
      }
      // JLCPCB cannot sort by part class, so "Basic first" asks for the best-stocked parts and
      // Order() then puts Basic and Preferred parts first.
      switch (search.Sort) {
        case JlcSort.BasicFirst:
        case JlcSort.StockHighToLow:
          body["sortMode"] = "STOCK_SORT";
          body["sortASC"] = "DESC";
          break;
        case JlcSort.PriceLowToHigh:
          body["sortMode"] = "PRICE_SORT";
          body["sortASC"] = "ASC";
          break;
        case JlcSort.PriceHighToLow:
          body["sortMode"] = "PRICE_SORT";
          body["sortASC"] = "DESC";
          break;
      }

      var json = await PostAsync(body, token).ConfigureAwait(false);
      var pageInfo = json["data"]?["componentPageInfo"];
      if (pageInfo == null) {
        throw new InvalidOperationException(
            $"JLCPCB search failed: {(string)json["message"] ?? "unexpected response"}");
      }
      return new JlcPage {
        Total = (int?)pageInfo["total"] ?? 0,
        Parts = (pageInfo["list"] as JArray)?.Select(JlcPart.FromJson).ToList() ?? new List<JlcPart>(),
      };
    }

    /// <summary>
    /// Looks up LCSC numbers, two at a time (JLCPCB limits bursts). The result holds the exact
    /// matches only, keyed by code; a code JLCPCB does not list is absent.
    /// </summary>
    public async Task<Dictionary<string, JlcPart>> LookupAsync(IEnumerable<string> codes, CancellationToken token,
                                                               IProgress<int> progress = null) {
      var list = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant())
                      .Distinct().ToList();
      using var gate = new SemaphoreSlim(2);
      int done = 0;
      var found = await Task.WhenAll(list.Select(async code => {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try {
          var page = await SearchAsync(new JlcSearch {
            Keyword = code,
            InStockOnly = false,
            Sort = JlcSort.StockHighToLow,
            PageSize = 25,
          }, token).ConfigureAwait(false);
          return page.Parts.FirstOrDefault(p => string.Equals(p.LcscCode, code, StringComparison.OrdinalIgnoreCase));
        } finally {
          gate.Release();
          progress?.Report(Interlocked.Increment(ref done));
        }
      })).ConfigureAwait(false);
      return found.Where(p => p != null)
                  .GroupBy(p => p.LcscCode, StringComparer.OrdinalIgnoreCase)
                  .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parts that could replace a resistor, ceramic capacitor, inductor or ferrite bead: the same
    /// category, value and package, in stock. <see cref="PassiveSwap.Check"/> decides which may.
    /// </summary>
    public async Task<List<JlcPart>> ReplacementCandidatesAsync(JlcPart old, CancellationToken token) {
      var query = PassiveSwap.CandidateQuery(old);
      return query == null ? new List<JlcPart>()
          : await SearchPassivesAsync(query, 100, token).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------
    // Categories
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The category tree, alphabetical at every level. Cached for the session and on disk for a
    /// day so the browser opens instantly.
    /// </summary>
    public async Task<List<JlcCategory>> GetCategoriesAsync(CancellationToken token) {
      if (_categories != null) {
        return _categories;
      }
      string cache = Path.Combine(Settings.Current.LibraryFolder, "categories.json");
      try {
        if (File.Exists(cache) && DateTime.Now - File.GetLastWriteTime(cache) < CategoryCacheAge) {
          _categories = ParseCategories(JArray.Parse(await File.ReadAllTextAsync(cache, token).ConfigureAwait(false)));
          return _categories;
        }
      } catch (Exception ex) when (ex is IOException || ex is JsonException) {
        Log.Debug($"Ignoring category cache: {ex.Message}");
      }

      var json = await PostAsync(new JObject { ["searchType"] = 1, ["pageSize"] = 0 }, token).ConfigureAwait(false);
      if (json["data"]?["sortAndCountVoList"] is not JArray list) {
        throw new InvalidOperationException("JLCPCB did not return its category list.");
      }
      var compact = new JArray(list.Select(Compact));
      _categories = ParseCategories(compact);
      try {
        Directory.CreateDirectory(Path.GetDirectoryName(cache));
        await File.WriteAllTextAsync(cache, compact.ToString(Formatting.None), token).ConfigureAwait(false);
      } catch (IOException ex) {
        Log.Debug($"Could not cache categories: {ex.Message}");
      }
      return _categories;
    }

    /// <summary>Keeps only the fields the browser uses (the API returns many more).</summary>
    private static JObject Compact(JToken item) => new JObject {
      ["n"] = item["sortName"],
      ["c"] = item["componentCount"],
      ["h"] = item["hotFlag"],
      ["s"] = new JArray((item["childSortList"] as JArray ?? new JArray()).Select(Compact)),
    };

    private static List<JlcCategory> ParseCategories(JArray list) {
      var result = new List<JlcCategory>();
      foreach (var item in list) {
        string name = ((string)item["n"])?.Trim();
        if (string.IsNullOrEmpty(name)) {
          continue;
        }
        var category = new JlcCategory {
          Name = name,
          Count = (int?)item["c"] ?? 0,
          Popular = (bool?)item["h"] ?? false,
        };
        foreach (var child in ParseCategories(item["s"] as JArray ?? new JArray())) {
          child.Parent = category;
          category.Children.Add(child);
        }
        result.Add(category);
      }
      return result.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---------------------------------------------------------------------------------------------
    // Resistors, capacitors, inductors and ferrite beads
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Searches one passive category with the value as keyword, follows up to five pages in
    /// parallel, and keeps the parts that match every filter exactly.
    /// </summary>
    public async Task<List<JlcPart>> SearchPassivesAsync(PassiveQuery query, int maxResults,
                                                         CancellationToken token) {
      var search = new JlcSearch {
        Keyword = PassiveSpecs.Keyword(query),
        FirstCategory = query.Type.FirstCategory,
        SecondCategory = query.Type.SecondCategory,
        Packages = PackageGroups.Aliases(query.Packages),
        InStockOnly = query.InStockOnly,
        BasicOnly = query.BasicOnly,
        Sort = query.Sort,
      };
      // The value keyword usually narrows a category to a few hundred parts, so the first three
      // pages are requested together; pages 4 and 5 only when there are more and too few matched.
      var batch = await Task.WhenAll(Enumerable.Range(1, FirstPassivePages)
          .Select(page => SearchAsync(search.ForPage(page), token))).ConfigureAwait(false);
      var results = batch.SelectMany(b => b.Parts).Where(p => PassiveSpecs.Matches(p, query)).ToList();
      int pages = Math.Min(MaxPassivePages, (batch[0].Total + search.PageSize - 1) / search.PageSize);
      if (pages > FirstPassivePages && results.Count < maxResults) {
        var rest = await Task.WhenAll(Enumerable.Range(FirstPassivePages + 1, pages - FirstPassivePages)
            .Select(page => SearchAsync(search.ForPage(page), token))).ConfigureAwait(false);
        results.AddRange(rest.SelectMany(r => r.Parts).Where(p => PassiveSpecs.Matches(p, query)));
      }
      return PassiveSpecs.Order(results.GroupBy(r => r.LcscCode).Select(g => g.First()), query.Sort)
          .Take(maxResults)
          .ToList();
    }

    // ---------------------------------------------------------------------------------------------
    // HTTP
    // ---------------------------------------------------------------------------------------------

    // JLCPCB answers 429 (too many requests) to a quick burst; such a request is retried briefly.
    private static readonly int[] JlcRetryDelaysMs = { 1500, 4000, 10000 };

    private static async Task<JObject> PostAsync(JObject body, CancellationToken token) {
      for (int attempt = 0; ; ++attempt) {
        using var request = new HttpRequestMessage(HttpMethod.Post, SearchUrl) {
          Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", "https://jlcpcb.com");
        request.Headers.Add("Referer", "https://jlcpcb.com/parts");
        Log.Debug($"POST {SearchUrl} {body.ToString(Formatting.None)}");
        using var response = await Http.Client.SendAsync(request, token).ConfigureAwait(false);
        if ((int)response.StatusCode == 429 && attempt < JlcRetryDelaysMs.Length) {
          await Task.Delay(JlcRetryDelaysMs[attempt], token).ConfigureAwait(false);
          continue;
        }
        if ((int)response.StatusCode == 429) {
          throw new InvalidOperationException(
              "JLCPCB is limiting requests right now (too many in a short time). Wait a minute and try again.");
        }
        response.EnsureSuccessStatusCode();
        return JObject.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
      }
    }
  }
}
