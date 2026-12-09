using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EasyEDA_Loader {
  /// <summary>
  /// Product photos from JLCPCB, kept on disk by LCSC number (the links JLCPCB sends expire after
  /// about 30 minutes, the photos do not change). At most four downloads run at once, so photos
  /// never hold up searching.
  /// </summary>
  public static class PhotoCache {
    private static readonly SemaphoreSlim Gate = new SemaphoreSlim(4);
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>The photo, or null when there is none or it cannot be loaded.</summary>
    /// <param name="large">The large photo instead of the thumbnail.</param>
    public static async Task<ImageSource> LoadAsync(string lcsc, string url, bool large, CancellationToken token) {
      string path = PathFor(lcsc, large);
      if (path == null) {
        return null;
      }
      byte[] bytes = null;
      try {
        if (File.Exists(path) && DateTime.Now - File.GetLastWriteTime(path) < MaxAge) {
          bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        } else if (url != null) {
          await Gate.WaitAsync(token).ConfigureAwait(false);
          try {
            bytes = await Http.Client.GetByteArrayAsync(url, token).ConfigureAwait(false);
          } finally {
            Gate.Release();
          }
          if (!IsImage(bytes)) {
            return null;
          }
          Directory.CreateDirectory(Path.GetDirectoryName(path));
          string temp = path + ".tmp";
          await File.WriteAllBytesAsync(temp, bytes, token).ConfigureAwait(false);
          File.Move(temp, path, overwrite: true);
        }
        return bytes == null ? null : Decode(bytes, large ? 0 : 96);
      } catch (OperationCanceledException) {
        throw;
      } catch (Exception ex) {
        Log.Debug($"Photo of {lcsc}: {ex.Message}");
        return null;
      }
    }

    /// <summary>JPEG, PNG, GIF or WebP by their first bytes; anything else is not saved.</summary>
    private static bool IsImage(byte[] b) =>
        b != null && b.Length > 12 &&
        ((b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) ||
         (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) || (b[0] == 0x52 && b[1] == 0x49 && b[8] == 0x57 && b[9] == 0x45));

    private static ImageSource Decode(byte[] bytes, int width) {
      var image = new BitmapImage();
      using (var stream = new MemoryStream(bytes)) {
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 0) {
          image.DecodePixelWidth = width;
        }
        image.StreamSource = stream;
        image.EndInit();
      }
      image.Freeze();  // Usable from the UI thread although decoded on another.
      return image;
    }

    private static string PathFor(string lcsc, bool large) {
      string code = lcsc?.Trim().ToUpperInvariant();
      if (string.IsNullOrEmpty(code) || code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
        return null;
      }
      return Path.Combine(Settings.Current.LibraryFolder, "cache", "photos", $"{code}{(large ? "" : "-small")}.jpg");
    }
  }
}
