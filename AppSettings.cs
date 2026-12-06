using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuotaTray;

public enum CloseAction
{
    HideToTray,
    Exit
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public int RefreshMinutes { get; set; } = 5;
    public CloseAction CloseAction { get; set; } = CloseAction.HideToTray;
    public bool ShowOnTaskbar { get; set; } = true;
    public bool OpenAtLogin { get; set; } = true;
    public bool StartMinimized { get; set; } = true;
    public bool ExitAfterFailures { get; set; }
    public int StripOffsetX { get; set; } = 96;
    public bool FirstRunDone { get; set; }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "QuotaTray",
        "settings.json");

    public void Normalize()
    {
        RefreshMinutes = Math.Clamp(RefreshMinutes, 1, 240);
        StripOffsetX = Math.Clamp(StripOffsetX, 0, 3000);
        if (!Enum.IsDefined(CloseAction))
        {
            CloseAction = CloseAction.HideToTray;
        }
    }

    public static AppSettings Load()
    {
        try
        {
            string path = SettingsPath;
            if (!File.Exists(path))
            {
                var defaults = new AppSettings();
                defaults.Normalize();
                return defaults;
            }

            string json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            loaded.Normalize();
            return loaded;
        }
        catch
        {
            var defaults = new AppSettings();
            defaults.Normalize();
            return defaults;
        }
    }

    public void Save()
    {
        Normalize();

        try
        {
            string path = SettingsPath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(this, JsonOptions);
            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Program.LogError("AppSettings.Save", ex);
        }
    }
}
