using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DevExpress.Xpf.Core;
using DevExpress.Xpf.Editors;
using DevExpress.Xpf.Editors.Settings;
using DevExpress.Xpf.Grid;
using static JLCeebs.UiKit;

namespace JLCeebs {
  /// <summary>One BOM line in the project check grid.</summary>
  public sealed class CheckRow : INotifyPropertyChanged {
    private bool _replace;

    public event PropertyChangedEventHandler PropertyChanged;

    public CheckedLine Checked { get; init; }

    /// <summary>Ticked to replace this line's parts with <see cref="CheckedLine.Replacement"/>.</summary>
    public bool Replace {
      get => _replace;
      set {
        bool v = value && Checked.Replacement != null;
        if (_replace != v) {
          _replace = v;
          PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Replace)));
          Changed?.Invoke();
        }
      }
    }

    public Action Changed { get; set; }
    public string Designators => string.Join(", ", Checked.Line.Designators);
    public int PerBoard => Checked.Line.PerBoard;
    public string Lcsc => Checked.Line.Lcsc ?? "–";
    public string Mpn => Checked.Part?.Mpn ?? Checked.Line.Mpn ?? Checked.Line.Comment;
    public string PartClass => Checked.Part?.PartClass;
    public int? Stock => Checked.Part?.Stock;
    public int? OrderQuantity => Checked.Part == null ? null : Checked.OrderQuantity;
    public double? UnitPrice => Checked.UnitPrice;
    public double? Cost => Checked.Cost;

    public string Status {
      get {
        string text = Checked.Status == LineStatus.Ok ? "OK" : Checked.Note;
        return Checked.LoadingFee ? $"{text} · Extended: loading fee" : text;
      }
    }

    public string Replacement => Checked.Replacement == null ? null
        : $"{Checked.Replacement.LcscCode} {Checked.Replacement.Mpn} ({Checked.Replacement.PartClass}, " +
          $"{Checked.Replacement.Stock.ToString("N0", CultureInfo.InvariantCulture)} in stock)";
  }

  /// <summary>
  /// Checks the open project against live JLCPCB data: stock, price, part class and loading fees
  /// per BOM line, totals and price breaks; finds Basic replacements for passives; exports the
  /// JLCPCB BOM and pick-and-place files. Replacements are confirmed here and applied by the
  /// caller after the window closes.
  /// </summary>
  public sealed class ProjectCheckWindow : Window {
    private static readonly string[] Layers = { "1", "2", "4", "6", "8", "10" };
    private static readonly string[] Thicknesses = { "0.6 mm", "0.8 mm", "1.0 mm", "1.2 mm", "1.6 mm", "2.0 mm" };
    private static readonly string[] Finishes = { "HASL (with lead)", "Lead-free HASL", "ENIG" };
    private static readonly string[] Deliveries = { "Standard", "Express" };

    private readonly ProjectData _project;
    private readonly Settings _settings;
    private readonly List<BomLine> _lines;
    private readonly JlcpcbApi _jlcpcb = new JlcpcbApi();
    private readonly EasyedaApi _easyeda = new EasyedaApi();
    private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
    private readonly ObservableCollection<CheckRow> _rows = new ObservableCollection<CheckRow>();
    private readonly Dictionary<string, (JlcPart Part, SwapCheck Check)> _replacements =
        new Dictionary<string, (JlcPart, SwapCheck)>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, JlcPart> _parts = new Dictionary<string, JlcPart>(StringComparer.OrdinalIgnoreCase);
    private CheckResult _result;
    private DateTime _fetchedAt;

    /// <summary>Faults that make the files or a replacement unsafe; while any exist they are refused.</summary>
    private readonly List<string> _blocking;

    private readonly SpinEdit _boards = new SpinEdit { Width = 80, Height = 24, MinValue = 1, MaxValue = 100000, IsFloatValue = false };
    private readonly SpinEdit _fee = new SpinEdit { Width = 80, Height = 24, MinValue = 0, MaxValue = 100, Increment = 0.5m, IsFloatValue = true };
    private readonly TextBlock _status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly TextBlock _notes = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(12, 0, 12, 6) };
    private readonly GridControl _grid = new GridControl();
    private readonly Grid _totals = new Grid { Margin = new Thickness(12, 0, 12, 6) };
    private readonly Grid _breaks = new Grid();
    private readonly TextBlock _costNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 12, 6) };
    private readonly ComboBoxEdit _layers = Combo(Layers, 55, 1);
    private readonly ComboBoxEdit _thickness = Combo(Thicknesses, 75, 4);
    private readonly ComboBoxEdit _finish = Combo(Finishes, 130, 1);
    private readonly CheckEdit _impedance = new CheckEdit { Content = "Impedance control", Margin = new Thickness(0, 0, 14, 0) };
    private readonly ComboBoxEdit _delivery = Combo(Deliveries, 85, 0);
    private readonly SimpleButton _refresh = Button("Refresh", 75);
    private readonly SimpleButton _find = Button("Find Basic replacements", 165);
    private readonly SimpleButton _replace = Button("Replace ticked…", 120);
    private readonly SimpleButton _export = Button("Export JLCPCB files…", 140);
    private readonly SimpleButton _quote = Button("Open JLCPCB quote", 130);
    private readonly SimpleButton _close = Button("Close", 75);

    /// <summary>The confirmed replacements, set when the window closes with OK.</summary>
    public List<SwapRequest> Swaps { get; } = new List<SwapRequest>();

    /// <summary>The downloaded replacement parts, ready to import.</summary>
    public List<ComponentSelection> Selections { get; } = new List<ComponentSelection>();

    public ProjectCheckWindow(ProjectData project, Settings settings) {
      _project = project;
      _settings = settings;
      _lines = BomLine.Group(project.Parts);
      Title = $"{PluginInfo.DisplayName} — Check {project.Name} with JLCPCB";
      Width = 1300;
      Height = 800;
      MinWidth = 900;
      MinHeight = 520;
      WindowStartupLocation = WindowStartupLocation.CenterScreen;
      ShowInTaskbar = false;
      _boards.Value = Math.Max(1, settings.DefaultBoards);
      _fee.Value = (decimal)Math.Max(0, settings.ExtendedPartFee);
      _blocking = project.Blocking.Concat(DesignatorCheck.Problems(project.Parts, project.Placements)).ToList();
      ShowNotes();
      ConfigureGrid();
      Content = BuildLayout();
      WireEvents();
      Loaded += async (s, e) => {
        ApplyAltiumTheme(this);
        await LookUpAsync();
      };
    }

    // ---------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------

    private UIElement BuildLayout() {
      var root = new Grid();
      foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star),
                                     GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto }) {
        root.RowDefinitions.Add(new RowDefinition { Height = height });
      }

      var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 12, 12, 8) };
      top.Children.Add(Label("Boards"));
      top.Children.Add(_boards);
      top.Children.Add(new Border { Width = 16 });
      top.Children.Add(Label("Extended part fee $"));
      top.Children.Add(_fee);
      top.Children.Add(new Border { Width = 16 });
      top.Children.Add(_refresh);
      top.Children.Add(_status);
      Add(root, top, 0);
      Add(root, _notes, 1);
      _grid.Margin = new Thickness(12, 0, 12, 8);
      Add(root, _grid, 2);
      var costs = new StackPanel();
      costs.Children.Add(_totals);
      costs.Children.Add(_costNote);
      costs.Children.Add(Section("Parts and loading fees by number of boards", new ScrollViewer {
        Content = _breaks,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
      }));
      Add(root, costs, 3);

      var options = new WrapPanel();
      foreach (var (label, control) in new (string, FrameworkElement)[] {
                 ("Layers", _layers), ("Thickness", _thickness), ("Finish", _finish), ("Delivery", _delivery) }) {
        var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4) };
        pair.Children.Add(Label(label));
        pair.Children.Add(control);
        options.Children.Add(pair);
      }
      _impedance.Margin = new Thickness(0, 0, 18, 4);
      _impedance.VerticalAlignment = VerticalAlignment.Center;
      options.Children.Add(_impedance);
      _quote.Margin = new Thickness(0, 0, 0, 4);
      options.Children.Add(_quote);
      var quote = new StackPanel();
      quote.Children.Add(options);
      quote.Children.Add(new TextBlock {
        Text = "JLCPCB prices the board, assembly labour and delivery on its quote page. These choices and a summary " +
               "of the parts are copied to the clipboard for it.",
        Opacity = 0.6,
        TextWrapping = TextWrapping.Wrap,
      });
      Add(root, Section("JLCPCB board quote", quote), 4);

      var buttons = new DockPanel { Margin = new Thickness(12, 0, 12, 12), LastChildFill = false };
      foreach (var button in new[] { _find, _replace, _export }) {
        button.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(button, Dock.Left);
        buttons.Children.Add(button);
      }
      DockPanel.SetDock(_close, Dock.Right);
      buttons.Children.Add(_close);
      Add(root, buttons, 6);
      return root;
    }

    // ---------------------------------------------------------------------------------------------
    // Cost tables
    // ---------------------------------------------------------------------------------------------

    private static readonly System.Windows.Media.Brush Rule = Frozen(System.Windows.Media.Color.FromArgb(0x55, 0x80, 0x80, 0x80));
    private static readonly System.Windows.Media.Brush HeaderFill = Frozen(System.Windows.Media.Color.FromArgb(0x30, 0x80, 0x80, 0x80));
    private static readonly System.Windows.Media.Brush Muted = Frozen(System.Windows.Media.Color.FromRgb(0xA8, 0xA8, 0xA8));
    private static readonly System.Windows.Media.Brush Highlight = Frozen(System.Windows.Media.Color.FromArgb(0x55, 0x3A, 0x8E, 0xE6));

    private static System.Windows.Media.Brush Frozen(System.Windows.Media.Color color) {
      var brush = new System.Windows.Media.SolidColorBrush(color);
      brush.Freeze();
      return brush;
    }

    /// <summary>A titled, outlined block.</summary>
    private static UIElement Section(string title, UIElement content) {
      var panel = new StackPanel();
      panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
      panel.Children.Add(content);
      return new Border {
        BorderBrush = Rule,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(10, 8, 10, 8),
        Margin = new Thickness(12, 0, 12, 8),
        Child = panel,
      };
    }

    private static Border Cell(string text, bool header = false, bool right = true, bool strong = false,
                               System.Windows.Media.Brush fill = null) =>
        new Border {
          BorderBrush = Rule,
          BorderThickness = new Thickness(0, 0, 1, 1),
          Background = fill ?? (header ? HeaderFill : null),
          Padding = new Thickness(6, 3, 6, 3),
          Child = new TextBlock {
            Text = text,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            FontWeight = header || strong ? FontWeights.SemiBold : FontWeights.Normal,
          },
        };

    private static void Place(Grid grid, UIElement element, int row, int column) {
      Grid.SetRow(element, row);
      Grid.SetColumn(element, column);
      grid.Children.Add(element);
    }

    private static string Money(double value) => "$" + value.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>The cost of this order: one row of labelled figures.</summary>
    private void ShowTotals() {
      _totals.Children.Clear();
      _totals.ColumnDefinitions.Clear();
      _totals.RowDefinitions.Clear();
      _totals.RowDefinitions.Add(new RowDefinition());
      _totals.RowDefinitions.Add(new RowDefinition());
      var figures = new[] {
        ("Parts", Money(_result.PartsCost)),
        ("Extended loading fees", $"{_result.LoadingFeeParts} × {Money(Fee)} = {Money(_result.LoadingFees)}"),
        ($"Total for {Boards} board(s)", Money(_result.Total)),
        ("Per board", Money(_result.PerBoard)),
      };
      for (int i = 0; i < figures.Length; ++i) {
        _totals.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bool last = i >= 2;
        Place(_totals, Cell(figures[i].Item1, header: true, right: false), 0, i);
        Place(_totals, Cell(figures[i].Item2, right: false, strong: last), 1, i);
      }
      var outline = new Border { BorderBrush = Rule, BorderThickness = new Thickness(1, 1, 0, 0) };
      Grid.SetRowSpan(outline, 2);
      Grid.SetColumnSpan(outline, figures.Length);
      _totals.Children.Add(outline);

      _costNote.Inlines.Clear();
      if (_result.Incomplete) {
        int unpriced = _result.Lines.Count(l => l.Cost == null);
        _costNote.Inlines.Add(new System.Windows.Documents.Run(
            $"Incomplete: {unpriced} line(s) have no price (see Status), so the real cost is higher. ") {
          Foreground = System.Windows.Media.Brushes.Orange,
          FontWeight = FontWeights.SemiBold,
        });
      }
      _costNote.Inlines.Add(new System.Windows.Documents.Run(
          "Parts and loading fees only: the board, assembly labour and delivery are priced by JLCPCB.") { Foreground = Muted });
    }

    /// <summary>The price breaks as a table: one column per board quantity, the chosen one highlighted.</summary>
    private void ShowBreaks(List<PricePoint> points) {
      _breaks.Children.Clear();
      _breaks.ColumnDefinitions.Clear();
      _breaks.RowDefinitions.Clear();
      for (int r = 0; r < 3; ++r) {
        _breaks.RowDefinitions.Add(new RowDefinition());
      }
      _breaks.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
      Place(_breaks, Cell("Boards", header: true, right: false), 0, 0);
      Place(_breaks, Cell("Per board", header: true, right: false), 1, 0);
      Place(_breaks, Cell("Total", header: true, right: false), 2, 0);
      for (int i = 0; i < points.Count; ++i) {
        var p = points[i];
        bool chosen = p.Boards == Boards;
        _breaks.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Place(_breaks, Cell(p.Boards.ToString(CultureInfo.InvariantCulture), header: true, fill: chosen ? Highlight : null), 0, i + 1);
        Place(_breaks, Cell(Money(p.PerBoard), strong: chosen, fill: chosen ? Highlight : null), 1, i + 1);
        Place(_breaks, Cell(Money(p.Total), strong: chosen, fill: chosen ? Highlight : null), 2, i + 1);
      }
      var outline = new Border { BorderBrush = Rule, BorderThickness = new Thickness(1, 1, 0, 0) };
      Grid.SetRowSpan(outline, 3);
      Grid.SetColumnSpan(outline, points.Count + 1);
      _breaks.Children.Add(outline);
    }

    private void ShowNotes() {
      _notes.Inlines.Clear();
      if (_blocking.Count > 0) {
        _notes.Inlines.Add(new System.Windows.Documents.Run(
            "Export and replacement are off until this is fixed: " + string.Join(" ", _blocking)) {
          Foreground = System.Windows.Media.Brushes.OrangeRed,
          FontWeight = FontWeights.SemiBold,
        });
        if (_project.Notes.Count > 0) {
          _notes.Inlines.Add(new System.Windows.Documents.LineBreak());
        }
      }
      if (_project.Notes.Count > 0) {
        _notes.Inlines.Add(new System.Windows.Documents.Run(string.Join(" ", _project.Notes)));
      }
      _notes.Visibility = _blocking.Count > 0 || _project.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Add(Grid grid, UIElement element, int row) {
      Grid.SetRow(element, row);
      grid.Children.Add(element);
    }

    private static ComboBoxEdit Combo(string[] items, double width, int selected) =>
        new ComboBoxEdit { Width = width, Height = 24, IsTextEditable = false, ItemsSource = items, SelectedIndex = selected };

    private void ConfigureGrid() {
      _grid.AutoGenerateColumns = AutoGenerateColumnsMode.None;
      _grid.ItemsSource = _rows;
      _grid.View = new TableView {
        ShowGroupPanel = false,
        ShowIndicator = false,
        AllowEditing = false,
        AllowSorting = true,
        AutoWidth = false,
        NavigationStyle = GridViewNavigationStyle.Row,
      };
      void Column(string field, string header, double width, BaseEditSettings settings = null) =>
          _grid.Columns.Add(new GridColumn {
            FieldName = field,
            Header = header,
            Width = new GridColumnWidth(width),
            ReadOnly = true,
            EditSettings = settings,
          });
      var right = EditSettingsHorizontalAlignment.Right;
      Column(nameof(CheckRow.Replace), "Replace", 58, new CheckEditSettings());
      Column(nameof(CheckRow.Designators), "Designators", 150);
      Column(nameof(CheckRow.PerBoard), "Qty", 40, new TextEditSettings { HorizontalContentAlignment = right });
      Column(nameof(CheckRow.Lcsc), "LCSC", 80);
      Column(nameof(CheckRow.Mpn), "MPN / comment", 150);
      Column(nameof(CheckRow.PartClass), "Class", 70);
      Column(nameof(CheckRow.Stock), "Stock", 85, new TextEditSettings { DisplayFormat = "N0", HorizontalContentAlignment = right });
      Column(nameof(CheckRow.OrderQuantity), "Order", 60, new TextEditSettings { DisplayFormat = "N0", HorizontalContentAlignment = right });
      Column(nameof(CheckRow.UnitPrice), "Unit $", 65, new TextEditSettings { DisplayFormat = "0.0000", HorizontalContentAlignment = right });
      Column(nameof(CheckRow.Cost), "Cost $", 65, new TextEditSettings { DisplayFormat = "0.00", HorizontalContentAlignment = right });
      Column(nameof(CheckRow.Status), "Status", 230);
      Column(nameof(CheckRow.Replacement), "Basic replacement", 300);
    }

    private void WireEvents() {
      _boards.EditValueChanged += (s, e) => Recalculate();
      _fee.EditValueChanged += (s, e) => Recalculate();
      _refresh.Click += async (s, e) => await LookUpAsync();
      _find.Click += async (s, e) => await FindReplacementsAsync();
      _replace.Click += async (s, e) => await ReplaceAsync();
      _export.Click += (s, e) => Export();
      _quote.Click += (s, e) => OpenQuote();
      _close.Click += (s, e) => Close();
      if (_grid.View is TableView view) {
        view.PreviewMouseLeftButtonUp += (s, e) => {
          var hit = view.CalcHitInfo(e.OriginalSource as DependencyObject);
          if (hit.InRowCell && hit.Column?.FieldName == nameof(CheckRow.Replace) && _grid.GetRow(hit.RowHandle) is CheckRow row) {
            row.Replace = !row.Replace;
            e.Handled = true;
          }
        };
        view.PreviewKeyDown += (s, e) => {
          if (e.Key == Key.Space && _grid.CurrentItem is CheckRow row) {
            row.Replace = !row.Replace;
            e.Handled = true;
          }
        };
      }
      UpdateButtons();
    }

    private void UpdateButtons() {
      int ticked = _rows.Count(r => r.Replace);
      bool safe = _blocking.Count == 0;
      _replace.IsEnabled = safe && ticked > 0;
      _replace.Content = ticked > 1 ? $"Replace {ticked} lines…" : "Replace ticked…";
      _export.IsEnabled = safe && _result != null;
      _find.IsEnabled = safe && _result != null;
    }

    // ---------------------------------------------------------------------------------------------
    // Checking
    // ---------------------------------------------------------------------------------------------

    private async Task LookUpAsync() {
      var codes = _lines.Where(l => l.Lcsc != null).Select(l => l.Lcsc).ToList();
      SetBusy(true, $"Looking up {codes.Count} parts on JLCPCB…");
      try {
        var progress = new Progress<int>(n => _status.Text = $"Looking up parts on JLCPCB… {n} of {codes.Count}");
        _parts = await Task.Run(() => _jlcpcb.LookupAsync(codes, _lifetime.Token, progress), _lifetime.Token);
        _fetchedAt = DateTime.Now;
        Recalculate();
      } catch (OperationCanceledException) {
      } catch (Exception ex) {
        _status.Text = "Lookup failed";
        Error($"Looking up the parts failed: {ex.Message}");
      } finally {
        SetBusy(false, null);
      }
    }

    private int Boards => (int)Math.Max(1, _boards.Value);
    private double Fee => (double)Math.Max(0, _fee.Value);

    private void Recalculate() {
      if (_parts == null || !IsLoaded) {
        return;
      }
      _result = ProjectCheck.Evaluate(_lines, _parts, Boards, Fee);
      foreach (var line in _result.Lines) {
        // A replacement found earlier still has to cover this quantity.
        if (line.Line.Lcsc != null && _replacements.TryGetValue(line.Line.Lcsc, out var r) &&
            r.Part.Stock >= PassiveSwap.RequiredStock(line.OrderQuantity, _settings.MinReplacementStock)) {
          line.Replacement = r.Part;
          line.ReplacementCheck = r.Check;
        }
      }
      _rows.Clear();
      foreach (var line in _result.Lines) {
        var row = new CheckRow { Checked = line };
        row.Replace = line.Line.Lcsc != null && _ticked.Contains(line.Line.Lcsc);
        row.Changed = () => {
          if (row.Replace) {
            _ticked.Add(row.Checked.Line.Lcsc);
          } else {
            _ticked.Remove(row.Checked.Line.Lcsc);
          }
          UpdateButtons();
        };
        _rows.Add(row);
      }

      int problems = _result.Lines.Count(l => l.Status != LineStatus.Ok);
      ShowTotals();
      ShowBreaks(ProjectCheck.PriceBreaks(_lines, _parts, ProjectCheck.StandardQuantities.Append(Boards), Fee));
      _status.Text = $"{_result.Lines.Count} lines, {problems} need attention · live {_fetchedAt:HH:mm}";
      UpdateButtons();
    }

    // ---------------------------------------------------------------------------------------------
    // Replacements
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Looks for a Basic part for every passive line that has a loading fee or too little stock.
    /// Only lines whose parts all came from this plugin's library can be replaced.
    /// </summary>
    private async Task FindReplacementsAsync() {
      if (RefuseWhenBlocked()) {
        return;
      }
      // A line whose MPN disagrees with its LCSC number is left alone: which part is meant is unclear.
      var lines = _result.Lines.Where(l => l.Part != null && PassiveSwap.FamilyOf(l.Part) != null &&
                                           l.Status != LineStatus.MpnMismatch &&
                                           (l.LoadingFee || l.Status == LineStatus.OutOfStock || l.Status == LineStatus.LowStock))
                               .ToList();
      var notOurs = lines.Where(l => !FromReplaceableLibrary(l.Line)).ToList();
      lines = lines.Except(notOurs).ToList();
      if (lines.Count == 0) {
        Info(notOurs.Count > 0
            ? $"{notOurs.Count} passive line(s) could use a Basic part, but they were not placed from {ReplaceableNames}, so they cannot be replaced automatically."
            : "No resistor, capacitor, inductor or ferrite bead line has a loading fee or a stock problem.");
        return;
      }
      SetBusy(true, "Searching JLCPCB for replacements…");
      int found = 0;
      try {
        for (int i = 0; i < lines.Count; ++i) {
          _status.Text = $"Searching JLCPCB for replacements… {i + 1} of {lines.Count}";
          var line = lines[i];
          var candidates = await Task.Run(() => _jlcpcb.ReplacementCandidatesAsync(line.Part, _lifetime.Token), _lifetime.Token);
          var best = PassiveSwap.Best(line.Part, candidates, line.OrderQuantity, _settings.MinReplacementStock);
          if (best.Part != null) {
            _replacements[line.Line.Lcsc] = best;
            ++found;
          }
        }
      } catch (OperationCanceledException) {
        return;
      } catch (Exception ex) {
        Error($"The replacement search stopped: {ex.Message}");
      } finally {
        SetBusy(false, null);
      }
      Recalculate();
      string skipped = notOurs.Count > 0 ? $" {notOurs.Count} line(s) were skipped: not placed from {ReplaceableNames}." : "";
      Info(found == 0
          ? $"No Basic part with the same value and package, equal or better ratings and at least " +
            $"{_settings.MinReplacementStock:N0} in stock (and ten times the order) was found." + skipped
          : $"Found {found} replacement(s): each has the same value and package, and every rating the same or " +
            $"better. Tick the ones to use, then click Replace.{skipped}");
    }

    /// <summary>
    /// Whether every part of the line came from the plugin's library or from a listed one (the
    /// original EasyEDA Loader's). The swap itself checks again, pin by pin, before changing anything.
    /// </summary>
    private bool FromReplaceableLibrary(BomLine line) {
      var designators = new HashSet<string>(line.Designators, StringComparer.OrdinalIgnoreCase);
      var parts = _project.Parts.Where(p => designators.Contains(p.Designator ?? "")).ToList();
      return parts.Count > 0 && parts.All(p => _settings.IsReplaceableSource(p.SourceLibrary));
    }

    private string ReplaceableNames =>
        string.Join(" or ", new[] { _settings.SchLibName }.Concat(_settings.ReplaceableLibraryPaths.Select(Path.GetFileName)));

    private async Task ReplaceAsync() {
      if (RefuseWhenBlocked()) {
        return;
      }
      var chosen = _rows.Where(r => r.Replace && r.Checked.Replacement != null).Select(r => r.Checked).ToList();
      if (chosen.Count == 0) {
        return;
      }
      var confirm = new ConfirmSwapWindow(chosen) { Owner = this };
      if (confirm.ShowDialog() != true) {
        return;
      }
      SetBusy(true, "Downloading the replacement parts…");
      try {
        Selections.Clear();
        Swaps.Clear();
        var missing = new List<string>();
        foreach (var line in chosen) {
          var selection = await Task.Run(() => PartDownload.SelectionAsync(_easyeda, line.Replacement.LcscCode,
                                                                           line.Replacement, _lifetime.Token), _lifetime.Token);
          if (selection == null) {
            missing.Add(line.Replacement.LcscCode);
            continue;
          }
          Selections.Add(selection);
          Swaps.Add(new SwapRequest { Line = line.Line, Old = line.Part, New = line.Replacement });
        }
        if (missing.Count > 0) {
          Info($"EasyEDA has no symbol or footprint for {string.Join(", ", missing)}; those lines are not replaced.");
        }
        if (Swaps.Count > 0) {
          DialogResult = true;
          Close();
        }
      } catch (OperationCanceledException) {
      } catch (Exception ex) {
        Error($"Downloading the replacement parts failed: {ex.Message}");
      } finally {
        if (IsLoaded) {
          SetBusy(false, null);
        }
      }
    }

    // ---------------------------------------------------------------------------------------------
    // Export and quote
    // ---------------------------------------------------------------------------------------------

    private void Export() {
      if (RefuseWhenBlocked()) {
        return;
      }
      if (_project.Placements == null) {
        Info(_project.Notes.FirstOrDefault(n => n.Contains("pick-and-place")) ??
             "The project has no PCB, so no pick-and-place file can be made.");
        return;
      }
      List<RotationRule> rules;
      try {
        if (!File.Exists(_settings.RotationRulesPath)) {
          Csv.Write(_settings.RotationRulesPath, AssemblyFiles.RulesTemplate);
        }
        rules = AssemblyFiles.ReadRules(File.ReadAllText(_settings.RotationRulesPath));
      } catch (Exception ex) when (ex is FormatException || ex is IOException) {
        Error($"{Path.GetFileName(_settings.RotationRulesPath)}: {ex.Message}. Fix the file and export again.");
        return;
      }

      using var dialog = new System.Windows.Forms.FolderBrowserDialog {
        Description = "Folder for the JLCPCB BOM and pick-and-place files",
        SelectedPath = _project.Folder ?? "",
        UseDescriptionForTitle = true,
      };
      if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) {
        return;
      }

      var lines = _result.Lines.Where(l => l.Line.Lcsc != null).Select(l => l.Line).ToList();
      var notAssembled = _result.Lines.Where(l => l.Line.Lcsc == null).SelectMany(l => l.Line.Designators).ToList();
      var designators = new HashSet<string>(lines.SelectMany(l => l.Designators), StringComparer.OrdinalIgnoreCase);
      var placements = _project.Placements.Where(p => p.Designator != null && designators.Contains(p.Designator)).ToList();
      var notOnPcb = designators.Except(placements.Select(p => p.Designator), StringComparer.OrdinalIgnoreCase)
                                .OrderBy(d => d, NaturalComparer.Instance).ToList();
      var rows = AssemblyFiles.Placements(placements, rules);
      string stem = AssemblyFiles.UploadSafeStem(_project.Name);
      string bomPath = Path.Combine(dialog.SelectedPath, $"{stem}_BOM_JLCPCB.csv");
      string cplPath = Path.Combine(dialog.SelectedPath, $"{stem}_CPL_JLCPCB.csv");
      try {
        Csv.Write(bomPath, AssemblyFiles.Bom(lines));
        Csv.Write(cplPath, AssemblyFiles.Cpl(rows));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        Error($"Could not write the files: {ex.Message}");
        return;
      }

      var report = new List<string> {
        $"Saved {Path.GetFileName(bomPath)} ({lines.Count} lines) and {Path.GetFileName(cplPath)} ({rows.Count} parts).",
      };
      var flagged = rows.Where(r => r.Check != null).ToList();
      if (flagged.Count > 0) {
        report.Add($"Check the rotation of these {flagged.Count} part(s) in JLCPCB's placement preview:");
        report.AddRange(flagged.Take(25).Select(r => $"  • {r.Source.Designator} ({r.Source.Footprint}): {r.Check}"));
        if (flagged.Count > 25) {
          report.Add($"  • …and {flagged.Count - 25} more");
        }
      }
      if (notAssembled.Count > 0) {
        report.Add($"Not in the files (no LCSC number): {string.Join(", ", notAssembled)}");
      }
      if (notOnPcb.Count > 0) {
        report.Add($"In the BOM but not on the PCB (update the PCB first): {string.Join(", ", notOnPcb)}");
      }
      report.Add($"Rotation fixes are read from {_settings.RotationRulesPath}.");
      Info(string.Join("\n", report));
    }

    private void OpenQuote() {
      int unique = _result?.Lines.Count(l => l.Line.Lcsc != null) ?? 0;
      int extended = _result?.LoadingFeeParts ?? 0;
      int placed = _result?.Lines.Where(l => l.Line.Lcsc != null).Sum(l => l.Line.PerBoard) ?? 0;
      string summary = $"{_project.Name}: {Boards} boards, {_layers.EditValue} layers, {_thickness.EditValue}, " +
                       $"{_finish.EditValue}, impedance control {(_impedance.IsChecked == true ? "yes" : "no")}, " +
                       $"{_delivery.EditValue} delivery. Assembly: {unique} unique parts ({extended} Extended), " +
                       $"{placed} placements per board.";
      try {
        Clipboard.SetText(summary);
      } catch (Exception ex) {
        Log.Debug($"Clipboard unavailable: {ex.Message}");
      }
      OpenLink("https://cart.jlcpcb.com/quote");
      _status.Text = "Board options copied to the clipboard";
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>Says why and returns true when the designators or the compiled design are not safe to use.</summary>
    private bool RefuseWhenBlocked() {
      if (_blocking.Count == 0) {
        return false;
      }
      Error("Nothing was exported or replaced:\n" + string.Join("\n", _blocking.Select(b => "  • " + b)));
      return true;
    }

    private void SetBusy(bool busy, string text) {
      foreach (var button in new[] { _refresh, _find, _replace, _export }) {
        button.IsEnabled = !busy;
      }
      Mouse.OverrideCursor = busy ? Cursors.Wait : null;
      if (text != null) {
        _status.Text = text;
      }
      if (!busy) {
        UpdateButtons();
      }
    }

    private void Info(string text) =>
        MessageBox.Show(this, text, PluginInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);

    private void Error(string text) =>
        MessageBox.Show(this, text, PluginInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Error);

    protected override void OnClosing(CancelEventArgs e) {
      int boards = Boards;
      double fee = Fee;
      if (_settings.DefaultBoards != boards || Math.Abs(_settings.ExtendedPartFee - fee) > 1e-9) {
        _settings.DefaultBoards = boards;
        _settings.ExtendedPartFee = fee;
        _settings.Save();
      }
      _lifetime.Cancel();
      Mouse.OverrideCursor = null;
      base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e) {
      _lifetime.Dispose();
      base.OnClosed(e);
    }
  }
}
