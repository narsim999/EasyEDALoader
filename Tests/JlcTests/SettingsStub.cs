namespace JLCeebs {
  /// <summary>Test stand-in for the plugin's Settings, which needs Altium (only ImportLog uses it).</summary>
  public class Settings {
    public static Settings Current { get; } = new Settings();
    public string LogPath => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jlceebs-test.log");
  }
}
