using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsDirectory;
    private readonly string _settingsFilePath;

    public SettingsService()
    {
        _settingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Insight");
        _settingsFilePath = Path.Combine(_settingsDirectory, "settings.json");
    }

    public string SettingsFilePath => _settingsFilePath;

    public AppSettings Load()
    {
        AppSettings settings;
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
            else
            {
                settings = new AppSettings();
            }
        }
        catch
        {
            settings = new AppSettings();
        }

        if (string.IsNullOrWhiteSpace(settings.DataDirectory))
            settings.DataDirectory = AppSettings.DefaultDataDirectory;
        if (string.IsNullOrWhiteSpace(settings.WhisperModel))
            settings.WhisperModel = "small";
        if (string.IsNullOrWhiteSpace(settings.OpenAiBaseUrl))
            settings.OpenAiBaseUrl = "https://routerai.ru/api/v1";
        if (string.IsNullOrWhiteSpace(settings.OpenAiChatModel))
            settings.OpenAiChatModel = "deepseek/deepseek-v4-flash-0731";

        Directory.CreateDirectory(settings.DataDirectory);
        return settings;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(_settingsDirectory);
        Directory.CreateDirectory(settings.DataDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsFilePath, json);
    }
}
