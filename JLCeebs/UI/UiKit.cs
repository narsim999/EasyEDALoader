using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DevExpress.Xpf.Core;
using DevExpress.Xpf.Grid;

namespace JLCeebs {
  /// <summary>Small helpers shared by the plugin's windows.</summary>
  public static class UiKit {
    public static TextBlock Label(string text) =>
        new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    /// <summary>
    /// JLCPCB's blue (sampled from the buttons on jlcpcb.com's quote page), used sparingly for the
    /// main action of each window, section titles and the selected column of a table.
    /// </summary>
    public static readonly Brush Accent = Frozen(Color.FromRgb(0x0A, 0x70, 0xF8));

    /// <summary>The accent as a light tint, for highlighted cells.</summary>
    public static readonly Brush AccentTint = Frozen(Color.FromArgb(0x48, 0x0A, 0x70, 0xF8));

    /// <summary>Hairlines between table cells and around sections.</summary>
    public static readonly Brush Rule = Frozen(Color.FromArgb(0x55, 0x80, 0x80, 0x80));

    /// <summary>Secondary text (hints, notes).</summary>
    public static readonly Brush Muted = Frozen(Color.FromRgb(0xA8, 0xA8, 0xA8));

    /// <summary>Elements with this Tag keep their own text colour when the theme is applied.</summary>
    public const string KeepColour = "jlceebs-keep-colour";

    public const double ButtonHeight = 26;

    public static SimpleButton Button(string text, double width) =>
        new SimpleButton { Content = text, Width = width, Height = ButtonHeight };

    private static readonly Brush AccentHover = Frozen(Color.FromRgb(0x2E, 0x86, 0xFA));

    /// <summary>
    /// The window's main action, in the accent colour. Altium's button theme ignores Background,
    /// so these buttons draw themselves: a rounded accent block, lighter under the mouse, faded
    /// when disabled. Clicks, IsEnabled and Content work as on any other button.
    /// </summary>
    public static SimpleButton PrimaryButton(string text, double width) {
      var border = new FrameworkElementFactory(typeof(Border)) { Name = "Block" };
      border.SetValue(Border.BackgroundProperty, Accent);
      border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
      var content = new FrameworkElementFactory(typeof(ContentPresenter));
      content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
      content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
      content.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.White);
      border.AppendChild(content);
      var template = new ControlTemplate(typeof(SimpleButton)) { VisualTree = border };
      var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
      hover.Setters.Add(new Setter(Border.BackgroundProperty, AccentHover, "Block"));
      template.Triggers.Add(hover);
      var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
      disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4, "Block"));
      template.Triggers.Add(disabled);
      return new SimpleButton {
        Content = text,
        Width = width,
        Height = ButtonHeight,
        Template = template,
        Foreground = Brushes.White,
        FontWeight = FontWeights.SemiBold,
        Cursor = System.Windows.Input.Cursors.Hand,
        Tag = KeepColour,
      };
    }

    /// <summary>A section title with a short accent bar on its left.</summary>
    public static Border SectionTitle(string text, Thickness margin) =>
        new Border {
          BorderBrush = Accent,
          BorderThickness = new Thickness(3, 0, 0, 0),
          Padding = new Thickness(8, 1, 0, 1),
          Margin = margin,
          Child = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold },
        };

    /// <summary>
    /// Altium's theme draws the selected tab's line in its orange (#F78A09) and offers no setting
    /// for it. Every tab carries that orange as its inner border colour (only the selected tab's
    /// border has thickness, so only it shows); this sets those borders to the accent instead,
    /// inside <paramref name="root"/> only. Called again after a tab change to catch any border
    /// the theme has redrawn in orange.
    /// </summary>
    public static void AccentTabs(DependencyObject root, List<(DependencyObject Element, DependencyProperty Property)> changed) {
      int before = changed.Count;
      Recolour(root, changed);
      if (changed.Count > before) {
        Log.Info($"Tab accent: {changed.Count - before} tab border(s) set to the accent.");
      }
    }

    private static readonly DependencyProperty[] BrushProperties = {
      Border.BackgroundProperty, Border.BorderBrushProperty, System.Windows.Shapes.Shape.FillProperty,
      System.Windows.Shapes.Shape.StrokeProperty, Panel.BackgroundProperty, Control.BackgroundProperty,
      Control.BorderBrushProperty,
    };

    private static void Recolour(DependencyObject parent, List<(DependencyObject, DependencyProperty)> changed) {
      int count = VisualTreeHelper.GetChildrenCount(parent);
      for (int i = 0; i < count; ++i) {
        var child = VisualTreeHelper.GetChild(parent, i);
        foreach (var property in BrushProperties) {
          if (property.OwnerType.IsInstanceOfType(child) && child.GetValue(property) is SolidColorBrush brush && IsThemeOrange(brush.Color)) {
            child.SetValue(property, Accent);
            changed.Add((child, property));
          }
        }
        Recolour(child, changed);
      }
    }

    private static bool IsThemeOrange(Color c) =>
        Math.Abs(c.R - 0xF7) <= 12 && Math.Abs(c.G - 0x8A) <= 16 && Math.Abs(c.B - 0x09) <= 24;

    public static Brush Frozen(Color color) {
      var brush = new SolidColorBrush(color);
      brush.Freeze();
      return brush;
    }

    /// <summary>Opens an https link in the default browser; any other link is ignored.</summary>
    public static void OpenLink(string url) {
      string safe = PartClassifier.SafeUrl(url);
      if (safe != null) {
        Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
      }
    }

    /// <summary>Matches the window background and text colour to Altium's current skin.</summary>
    public static void ApplyAltiumTheme(Window window) {
      Brush background;
      Brush foreground;
      try {
        var skin = DevExpress.Skins.CommonSkins.GetSkin(new DevExpress.LookAndFeel.UserLookAndFeel(window));
        var back = skin.Colors.GetColor("Window");
        var text = skin.Colors.GetColor("WindowText");
        background = new SolidColorBrush(Color.FromArgb(back.A, back.R, back.G, back.B));
        foreground = new SolidColorBrush(Color.FromArgb(text.A, text.R, text.G, text.B));
      } catch (Exception ex) {
        Log.Debug($"Theme detection failed, using dark defaults: {ex.Message}");
        background = new SolidColorBrush(Color.FromRgb(45, 45, 48));
        foreground = new SolidColorBrush(Color.FromRgb(241, 241, 241));
      }
      if (window.Content is Panel panel) {
        panel.Background = background;
      }
      window.Resources[SystemColors.WindowTextBrushKey] = foreground;
      ApplyForeground(window, foreground);
    }

    private static void ApplyForeground(DependencyObject parent, Brush brush) {
      int count = VisualTreeHelper.GetChildrenCount(parent);
      for (int i = 0; i < count; ++i) {
        var child = VisualTreeHelper.GetChild(parent, i);
        if (child is FrameworkElement { Tag: KeepColour }) {
          continue;  // an accent button: white text on blue
        }
        if (child is TextBlock text) {
          text.Foreground = brush;
        } else if (child is ContentControl content && child is not GridControl) {
          content.Foreground = brush;
        }
        ApplyForeground(child, brush);
      }
    }
  }
}
