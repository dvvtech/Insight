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

    // ---------- OpenAI API ----------

    public string OpenAiApiKey { get; set; } = string.Empty;

    /// <summary>Модель транскрибации (whisper-1, gpt-4o-mini-transcribe, gpt-4o-transcribe).</summary>
    public string OpenAiTranscriptionModel { get; set; } = "whisper-1";

    /// <summary>Модель для выжимки и ответов на вопросы.</summary>
    public string OpenAiChatModel { get; set; } = "gpt-4o";

    public AppSettings Clone() => new()
    {
        DataDirectory = DataDirectory,
        Theme = Theme,
        UseProxy = UseProxy,
        ProxyUrl = ProxyUrl,
        ProxyLogin = ProxyLogin,
        ProxyPassword = ProxyPassword,
        CookiesFile = CookiesFile,
        OpenAiApiKey = OpenAiApiKey,
        OpenAiTranscriptionModel = OpenAiTranscriptionModel,
        OpenAiChatModel = OpenAiChatModel
    };
}
