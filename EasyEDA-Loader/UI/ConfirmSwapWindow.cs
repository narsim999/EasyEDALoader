using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static EasyEDA_Loader.UiKit;

namespace EasyEDA_Loader {
  /// <summary>
  /// Lists every part a replacement run will change, with the specifications compared side by
  /// side, and asks for confirmation.
  /// </summary>
  public sealed class ConfirmSwapWindow : Window {
    // ✓ and ✗ cells, coloured after the theme has set every text colour.
    private readonly List<TextBlock> _marks = new List<TextBlock>();

    public ConfirmSwapWindow(IReadOnlyList<CheckedLine> lines) {
      int parts = lines.Sum(l => l.Line.PerBoard);
      Title = $"{PluginInfo.DisplayName} — Replace {parts} part(s)";
      Width = 760;
      Height = 600;
      MinWidth = 560;
      MinHeight = 360;
      WindowStartupLocation = WindowStartupLocation.CenterOwner;
      ShowInTaskbar = false;

      var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
      foreach (var line in lines) {
        list.Children.Add(new TextBlock {
          Text = $"{string.Join(", ", line.Line.Designators)}  ({line.Line.PerBoard} part(s))",
          FontWeight = FontWeights.SemiBold,
          Margin = new Thickness(0, 10, 0, 2),
        });
        list.Children.Add(new TextBlock {
          Text = $"{line.Part.LcscCode} {line.Part.Manufacturer} {line.Part.Mpn} ({line.Part.PartClass})  →  " +
                 $"{line.Replacement.LcscCode} {line.Replacement.Manufacturer} {line.Replacement.Mpn} " +
                 $"({line.Replacement.PartClass}, {line.Replacement.Stock:N0} in stock)",
          TextWrapping = TextWrapping.Wrap,
          Margin = new Thickness(0, 0, 0, 4),
        });
        list.Children.Add(SpecTable(line.ReplacementCheck, _marks));
      }

      var root = new DockPanel { Margin = new Thickness(14) };
      var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
      var ok = Button($"Replace {parts} part(s)", 150);
      var cancel = Button("Cancel", 80);
      ok.Margin = new Thickness(0, 0, 8, 0);
      ok.Click += (s, e) => {
        DialogResult = true;
        Close();
      };
      cancel.Click += (s, e) => Close();
      buttons.Children.Add(ok);
      buttons.Children.Add(cancel);
      DockPanel.SetDock(buttons, Dock.Bottom);
      root.Children.Add(buttons);

      var explanation = new TextBlock {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 10, 0, 10),
        Text = "Each replacement has the same value and package, and every rating the same or better. " +
               "The replacement parts are added to your library, then only the library link, parameters and " +
               "footprint of the parts above change: symbols, pins and wiring stay as they are. The sheets " +
               "are left unsaved, so you can check them and save, or close them without saving to undo. " +
               "Then run Design » Update PCB to apply the new footprints.",
      };
      DockPanel.SetDock(explanation, Dock.Bottom);
      root.Children.Add(explanation);
      root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
      Content = root;
      Loaded += (s, e) => {
        ApplyAltiumTheme(this);
        foreach (var mark in _marks) {
          mark.Foreground = mark.Text == "✓" ? Brushes.LimeGreen : Brushes.OrangeRed;
        }
      };
    }

    private static UIElement SpecTable(SwapCheck check, List<TextBlock> marks) {
      var grid = new Grid { Margin = new Thickness(12, 0, 0, 0) };
      foreach (double width in new[] { 140.0, 200, 200, 40 }) {
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
      }
      var rows = new List<string[]> { new[] { "", "Now", "Replacement", "" } };
      rows.AddRange((check?.Specs ?? new List<SpecComparison>())
          .Select(s => new[] { s.Name, s.Old, s.New, s.Ok ? "✓" : "✗" }));
      for (int r = 0; r < rows.Count; ++r) {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < 4; ++c) {
          var cell = new TextBlock { Text = rows[r][c], Margin = new Thickness(0, 1, 8, 1), TextTrimming = TextTrimming.CharacterEllipsis };
          if (r == 0) {
            cell.Opacity = 0.6;
          }
          if (c == 3 && r > 0) {
            marks.Add(cell);
          }
          Grid.SetRow(cell, r);
          Grid.SetColumn(cell, c);
          grid.Children.Add(cell);
        }
      }
      return grid;
    }
  }
}
