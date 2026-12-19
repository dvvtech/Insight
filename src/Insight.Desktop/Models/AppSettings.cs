namespace Insight.Desktop.Models;

/// <summary>
/// Настройки приложения. Хранятся в %AppData%\Insight\settings.json.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultDataDirectory = @"C:\DVV\Github2026\Insight\Data";

    /// <summary>Каталог для хранения бесед, скачанных файлов, транскриптов и т.д.</summary>
    public string DataDirectory { get; set; } = DefaultDataDirectory;

    /// <summary>Тема оформления. По умолчанию — тёмная.</summary>
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Использовать ли прокси для yt-dlp и OpenAI API. По умолчанию выключен.</summary>
    public bool UseProxy { get; set; } = false;

    public string ProxyUrl { get; set; } = string.Empty;
    public string ProxyLogin { get; set; } = string.Empty;
    public string ProxyPassword { get; set; } = string.Empty;

    /// <summary>
    /// Путь к cookies.txt для yt-dlp. Если пусто — используется cookies.txt из каталога данных (если он есть).
    /// </summary>
    public string CookiesFile { get; set; } = string.Empty;

    // ---------- Локальная транскрибация (Whisper) ----------

    /// <summary>Идентификатор модели Whisper: tiny, base, small, medium, large-v3-turbo.</summary>
    public string WhisperModel { get; set; } = "small";

    // ---------- OpenAI-совместимый API (выжимка и вопросы) ----------

    public string OpenAiApiKey { get; set; } = string.Empty;

    /// <summary>Базовый URL OpenAI-совместимого API (например, https://routerai.ru/api/v1).</summary>
    public string OpenAiBaseUrl { get; set; } = "https://routerai.ru/api/v1";

    /// <summary>Модель для выжимки и ответов на вопросы.</summary>
    public string OpenAiChatModel { get; set; } = "deepseek/deepseek-v4-flash-0731";

    public AppSettings Clone() => new()
    {
        DataDirectory = DataDirectory,
        Theme = Theme,
        UseProxy = UseProxy,
        ProxyUrl = ProxyUrl,
        ProxyLogin = ProxyLogin,
        ProxyPassword = ProxyPassword,
        CookiesFile = CookiesFile,
        WhisperModel = WhisperModel,
        OpenAiApiKey = OpenAiApiKey,
        OpenAiBaseUrl = OpenAiBaseUrl,
        OpenAiChatModel = OpenAiChatModel
    };
}
