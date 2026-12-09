using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DevExpress.Xpf.Core;
using DevExpress.Xpf.Grid;

namespace EasyEDA_Loader {
  /// <summary>Small helpers shared by the plugin's windows.</summary>
  public static class UiKit {
    public static TextBlock Label(string text) =>
        new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    public static SimpleButton Button(string text, double width) =>
        new SimpleButton { Content = text, Width = width, Height = 24 };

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
