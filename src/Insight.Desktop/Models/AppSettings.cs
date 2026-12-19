namespace Insight.Desktop.Models;

/// <summary>
/// Настройки приложения. Хранятся в %AppData%\Insight\settings.json.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultDataDirectory = @"C:\DVV\Github2026\Insight\Data";

    /// <summary>Каталог для хранения бесед, скачанных файлов, транскриптов и т.д.</summary>
    public string DataDirectory { get; set; } = DefaultDataDirectory;

    /// <summary>Использовать ли прокси для yt-dlp. По умолчанию выключен.</summary>
    public bool UseProxy { get; set; } = false;

    public string ProxyUrl { get; set; } = string.Empty;
    public string ProxyLogin { get; set; } = string.Empty;
    public string ProxyPassword { get; set; } = string.Empty;

    /// <summary>
    /// Путь к cookies.txt для yt-dlp. Если пусто — используется cookies.txt из каталога данных (если он есть).
    /// </summary>
    public string CookiesFile { get; set; } = string.Empty;

    public AppSettings Clone() => new()
    {
        DataDirectory = DataDirectory,
        UseProxy = UseProxy,
        ProxyUrl = ProxyUrl,
        ProxyLogin = ProxyLogin,
        ProxyPassword = ProxyPassword,
        CookiesFile = CookiesFile
    };
}
