using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Insight.Desktop.Models;

/// <summary>
/// Беседа (одно видео/аудио): метаданные и результаты обработки.
/// Сохраняется в <DataDirectory>\conversations\{Id}\conversation.json.
/// </summary>
public sealed class Conversation : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private ConversationStatus _status = ConversationStatus.New;
    private string _statusMessage = string.Empty;
    private int _progress;
    private string _logText = string.Empty;
    private string? _audioFileName;
    private string? _errorMessage;
    private string? _transcript;
    private string? _summary;

    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Url { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string? Transcript
    {
        get => _transcript;
        set { if (_transcript != value) { _transcript = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasTranscript)); } }
    }

    public string? Summary
    {
        get => _summary;
        set { if (_summary != value) { _summary = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSummary)); } }
    }

    [JsonIgnore]
    public bool HasTranscript => !string.IsNullOrWhiteSpace(Transcript);

    [JsonIgnore]
    public bool HasSummary => !string.IsNullOrWhiteSpace(Summary);

    public string Title
    {
        get => _title;
        set { if (_title != value) { _title = value; OnPropertyChanged(); } }
    }

    public ConversationStatus Status
    {
        get => _status;
        set { if (_status != value) { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); } }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { if (_statusMessage != value) { _statusMessage = value; OnPropertyChanged(); } }
    }

    public int Progress
    {
        get => _progress;
        set { if (_progress != value) { _progress = value; OnPropertyChanged(); } }
    }

    public string LogText
    {
        get => _logText;
        set { if (_logText != value) { _logText = value; OnPropertyChanged(); } }
    }

    public string? AudioFileName
    {
        get => _audioFileName;
        set
        {
            if (_audioFileName != value)
            {
                _audioFileName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAudio));
                OnPropertyChanged(nameof(AudioPathDisplay));
            }
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set { if (_errorMessage != value) { _errorMessage = value; OnPropertyChanged(); } }
    }

    [JsonIgnore]
    public string ConversationDirectory { get; set; } = string.Empty;

    [JsonIgnore]
    public string AudioPathDisplay =>
        string.IsNullOrEmpty(AudioFileName) || string.IsNullOrEmpty(ConversationDirectory)
            ? string.Empty
            : Path.Combine(ConversationDirectory, AudioFileName);

    [JsonIgnore]
    public bool HasAudio => !string.IsNullOrEmpty(AudioFileName) && File.Exists(AudioPathDisplay);

    [JsonIgnore]
    public string StatusDisplay => Status switch
    {
        ConversationStatus.New => "Новая",
        ConversationStatus.Downloading => "Скачивание...",
        ConversationStatus.Downloaded => "Скачано",
        ConversationStatus.Transcribing => "Транскрибация...",
        ConversationStatus.Transcribed => "Транскрибировано",
        ConversationStatus.Summarizing => "Создание выжимки...",
        ConversationStatus.Summarized => "Готово",
        ConversationStatus.Error => "Ошибка",
        _ => Status.ToString()
    };

    [JsonIgnore]
    public string CreatedAtDisplay => CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    public void AppendLog(string line)
    {
        if (string.IsNullOrEmpty(line)) return;

        var text = string.IsNullOrEmpty(LogText) ? line : LogText + Environment.NewLine + line;
        const int maxLength = 30000;
        if (text.Length > maxLength)
            text = text[^maxLength..];
        LogText = text;
    }

    public void NotifyAudioStateChanged()
    {
        OnPropertyChanged(nameof(HasAudio));
        OnPropertyChanged(nameof(AudioPathDisplay));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
