using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EasyEDA_Loader {
  /// <summary>
  /// One row of the results grid. Rows come either from the EasyEDA keyword search or from the
  /// JLCPCB parametric search; the EasyEDA data needed for import is fetched lazily.
  /// </summary>
  public sealed class ResultRow : INotifyPropertyChanged {
    private bool _addToLibrary;
    private bool _hasFootprint;
    private bool _has3d;
    private string _importNote;
    private System.Windows.Media.ImageSource _thumbnail;

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Invoked whenever a row's check box changes.</summary>
    public System.Action<ResultRow> CheckedChanged { get; set; }

    public bool AddToLibrary {
      get => _addToLibrary;
      set {
        if (Set(ref _addToLibrary, value)) {
          CheckedChanged?.Invoke(this);
        }
      }
    }

    /// <summary>JLCPCB's small product photo, loaded in the background.</summary>
    public System.Windows.Media.ImageSource Thumbnail { get => _thumbnail; set => Set(ref _thumbnail, value); }

    /// <summary>What adding the part will do ("Uses your RES template", "Can't add: …"), once known.</summary>
    public string ImportNote { get => _importNote; set => Set(ref _importNote, value); }

    /// <summary>The part's name in the plugin's library, for My Library rows.</summary>
    public string LibraryName { get; init; }

    /// <summary>The LCSC datasheet, when known.</summary>
    public string Datasheet => Jlc?.Datasheet ?? PartInfo?.Facts?.Datasheet;

    public bool HasFootprint { get => _hasFootprint; set => Set(ref _hasFootprint, value); }
    public bool Has3d { get => _has3d; set => Set(ref _has3d, value); }

    public string Lcsc { get; init; }
    public string Mpn { get; init; }
    public string Manufacturer { get; init; }
    public string Value { get; init; }
    public string Tolerance { get; init; }
    public string Rating { get; init; }
    public string Grade { get; init; }
    public string Package { get; init; }
    public int Stock { get; init; }
    public string PartClass { get; init; }
    public string Category { get; init; }

    /// <summary>Unit price in USD at the smallest quantity break; null when JLCPCB shows none.</summary>
    public double? UnitPrice { get; init; }
    public string Description { get; init; }

    /// <summary>EasyEDA search data (part facts and parameters); null until fetched.</summary>
    public EasyedaApi.PartInfo PartInfo { get; set; }

    /// <summary>EasyEDA symbol/footprint JSON; null until fetched.</summary>
    public Root Component { get; set; }

    public static ResultRow FromEasyeda(EasyedaApi.PartInfo p) {
      var naming = p.Facts != null ? PartClassifier.Name(p.Facts) : null;
      var f = p.Facts ?? new PartFacts();
      string tcr = f.Attr("Temperature Coefficient");
      return new ResultRow {
        Tolerance = f.Attr("Tolerance"),
        Rating = f.Attr("Voltage Rating", "Voltage Rated", "Power(Watts)", "Voltage - DC Reverse(Vr)",
                        "Zener Voltage(Nom)", "Reverse Stand-Off Voltage (Vrwm)", "Drain to Source Voltage"),
        Grade = tcr,
        PartInfo = p,
        Lcsc = p.Part,
        Mpn = p.Name,
        Manufacturer = PartClassifier.CleanManufacturer(p.Facts?.Manufacturer),
        Value = naming?.Value,
        Package = p.Facts?.Package,
        Stock = p.Stock,
        PartClass = p.Facts?.PartClass?.Replace(" Part", ""),
        Category = p.Facts?.SubCategory,
        Description = p.Description,
        HasFootprint = p.HasFootprint,
        Has3d = p.Has3d,
      };
    }

    /// <summary>The JLCPCB listing the row came from, if any.</summary>
    public JlcPart Jlc { get; set; }

    /// <summary>
    /// A row from the JLCPCB library. <paramref name="family"/> picks which specs fill the Value,
    /// Rating and Grade columns; without it the most common specs of any part are used.
    /// </summary>

    public static ResultRow FromJlcpcb(JlcPart p, PassiveFamily? family = null) => new ResultRow {
      Jlc = p,
      Lcsc = p.LcscCode,
      Mpn = p.Mpn,
      Manufacturer = PartClassifier.CleanManufacturer(p.Manufacturer),
      Value = family.HasValue
          ? p.Attr("Resistance", "Capacitance", "Inductance", "Impedance @ Frequency")
          : p.Attr("Resistance", "Capacitance", "Inductance", "Impedance @ Frequency", "Frequency",
                   "Illumination Color"),
      Tolerance = p.Attr("Tolerance"),
      Rating = family.HasValue
          ? PassiveSpecs.Rating(p, family.Value)
          : p.Attr("Voltage Rating", "Power(Watts)", "Drain to Source Voltage", "Voltage - DC Reverse(Vr)",
                   "Reverse Stand-Off Voltage (Vrwm)", "Zener Voltage(Nom)", "Current Rating"),
      Grade = family.HasValue
          ? PassiveSpecs.Grade(p, family.Value)
          : p.Attr("Temperature Coefficient", "Type"),
      Package = p.Package,
      Stock = p.Stock,
      PartClass = p.PartClass,
      Category = p.SecondCategory,
      UnitPrice = p.UnitPrice,
      Description = p.Description,
      HasFootprint = true,
      Has3d = true,
    };

    /// <summary>A part already in the plugin's library, with live JLCPCB data once looked up.</summary>
    public static ResultRow FromLibrary(LibraryEntry e) => new ResultRow {
      Jlc = e.Live,
      LibraryName = e.Name,
      Lcsc = e.Lcsc,
      Mpn = e.Mpn,
      Manufacturer = e.Manufacturer,
      Value = e.Comment,
      Package = e.Live?.Package ?? e.Footprint,
      Stock = e.Live?.Stock ?? 0,
      UnitPrice = e.Live?.UnitPrice,
      PartClass = e.Live?.PartClass ?? LibraryCatalog.ClassOf(e.PartClass),
      Category = e.Category,
      Description = e.Description,
    };

    private bool Set<T>(ref T field, T value, [CallerMemberName] string name = null) {
      if (Equals(field, value)) {
        return false;
      }
      field = value;
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
      return true;
    }
  }
}
