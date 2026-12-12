using System.Text.Json;

namespace GaomonAnnotator;

/// <summary>
/// User preferences persisted to %LOCALAPPDATA%\GaomonAnnotator\settings.json
/// (toolbar position / collapsed state, pen colour and widths, auto pen switch).
/// </summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int? ToolbarX { get; set; }
    public int? ToolbarY { get; set; }
    public bool ToolbarCollapsed { get; set; }
    public int PenColorArgb { get; set; } = Color.FromArgb(255, 239, 68, 68).ToArgb();
    public float PenWidth { get; set; } = 6f;
    public float EraserWidth { get; set; } = 28f;
    public EraserMode EraserMode { get; set; } = EraserMode.Stroke;
    public bool AutoPenSwitch { get; set; } = true;

    private static string FilePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GaomonAnnotator");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                if (loaded != null)
                    return loaded;
            }
        }
        catch
        {
            // Corrupt or unreadable settings: fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Preferences are best-effort.
        }
    }
}
