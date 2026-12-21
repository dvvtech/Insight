using System.Collections.ObjectModel;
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
    private double? _mediaDurationSeconds;
    private double? _transcriptionElapsedSeconds;
    private bool _isAnswering;

    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Для URL — ссылка на видео/аудио, для локального файла — путь к исходному файлу.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Откуда взята беседа: ссылка или локальный файл.</summary>
    public ConversationSourceType SourceType { get; set; } = ConversationSourceType.Url;

    [JsonIgnore]
    public bool IsLocalFile => SourceType == ConversationSourceType.LocalFile;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>История вопросов и ответов по этой беседе.</summary>
    public ObservableCollection<DialogMessage> Messages { get; set; } = new();

    [JsonIgnore]
    public bool IsAnswering
    {
        get => _isAnswering;
        set
        {
            if (_isAnswering != value)
            {
                _isAnswering = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAsk));
            }
        }
    }

    /// <summary>Длительность видео/аудио в секундах.</summary>
    public double? MediaDurationSeconds
    {
        get => _mediaDurationSeconds;
        set
        {
            if (_mediaDurationSeconds != value)
            {
                _mediaDurationSeconds = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMetrics));
                OnPropertyChanged(nameof(MetricsDisplay));
            }
        }
    }

    /// <summary>Сколько времени заняла транскрибация (в секундах).</summary>
    public double? TranscriptionElapsedSeconds
    {
        get => _transcriptionElapsedSeconds;
        set
        {
            if (_transcriptionElapsedSeconds != value)
            {
                _transcriptionElapsedSeconds = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMetrics));
                OnPropertyChanged(nameof(MetricsDisplay));
            }
        }
    }

    public string? Transcript
    {
        get => _transcript;
        set
        {
            if (_transcript != value)
            {
                _transcript = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTranscript));
                OnPropertyChanged(nameof(CanAsk));
            }
        }
    }

    public string? Summary
    {
        get => _summary;
        set { if (_summary != value) { _summary = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSummary)); } }
    }

    [JsonIgnore]
    public bool HasTranscript => !string.IsNullOrWhiteSpace(Transcript);

    [JsonIgnore]
    public bool CanAsk => HasTranscript && !IsAnswering;

    [JsonIgnore]
    public bool HasSummary => !string.IsNullOrWhiteSpace(Summary);

    [JsonIgnore]
    public bool HasMetrics => MediaDurationSeconds.HasValue || TranscriptionElapsedSeconds.HasValue;

    [JsonIgnore]
    public string MetricsDisplay
    {
        get
        {
            var parts = new List<string>();
            if (MediaDurationSeconds.HasValue)
                parts.Add("Длительность: " + FormatDuration(TimeSpan.FromSeconds(MediaDurationSeconds.Value)));
            if (TranscriptionElapsedSeconds.HasValue)
                parts.Add("Транскрибация: " + FormatDuration(TimeSpan.FromSeconds(TranscriptionElapsedSeconds.Value)));
            return string.Join("   ·   ", parts);
        }
    }

    public static string FormatDuration(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
            value = TimeSpan.Zero;
        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes:00}:{value.Seconds:00}";
    }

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
