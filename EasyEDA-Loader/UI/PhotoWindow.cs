using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static EasyEDA_Loader.UiKit;

namespace EasyEDA_Loader {
  /// <summary>A part's product photo, large. Esc or a click closes it.</summary>
  public sealed class PhotoWindow : Window {
    private readonly CancellationTokenSource _cancel = new CancellationTokenSource();

    public PhotoWindow(ResultRow row) {
      Title = $"{row.Lcsc}  {row.Mpn}";
      Width = 640;
      Height = 640;
      WindowStartupLocation = WindowStartupLocation.CenterOwner;
      ShowInTaskbar = false;
      var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
      var text = new TextBlock {
        Text = "Loading photo…",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
      };
      var root = new Grid();
      root.Children.Add(text);
      root.Children.Add(image);
      Content = root;
      KeyDown += (s, e) => {
        if (e.Key == Key.Escape) {
          Close();
        }
      };
      image.MouseLeftButtonUp += (s, e) => Close();
      Loaded += async (s, e) => {
        ApplyAltiumTheme(this);
        try {
          var photo = await PhotoCache.LoadAsync(row.Lcsc, row.Jlc?.PhotoUrl, large: true, _cancel.Token) ??
                      row.Thumbnail;
          image.Source = photo;
          text.Text = photo == null ? "JLCPCB has no photo of this part." : "";
        } catch (OperationCanceledException) {
        }
      };
      Closed += (s, e) => _cancel.Cancel();
    }
  }
}
