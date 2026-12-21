using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Insight.Desktop.Models;
using Insight.Desktop.Services;
using Insight.Desktop.Views;
using Microsoft.Win32;

namespace Insight.Desktop;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly ObservableCollection<Conversation> _conversations = new();
    private readonly Dictionary<string, CancellationTokenSource> _activeDownloads = new();
    private readonly Dictionary<string, Task> _downloadTasks = new();
    private readonly WhisperTranscriptionService _transcriptionService = new();
    private readonly OpenAiChatClient _openAiChatClient = new();
    private readonly SummaryService _summaryService;
    private readonly QuestionAnswerService _questionAnswerService;

    private AppSettings _settings;
    private ConversationStore _store;
    private YtDlpService? _ytDlp;
    private Conversation? _selectedConversation;

    public MainWindow()
    {
        InitializeComponent();
        _summaryService = new SummaryService(_openAiChatClient);
        _questionAnswerService = new QuestionAnswerService(_openAiChatClient);

        _settings = _settingsService.Load();
        ThemeManager.Apply(_settings.Theme);
        _store = new ConversationStore(_settings.DataDirectory);
        ConversationsList.ItemsSource = _conversations;

        try
        {
            _ytDlp = new YtDlpService();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось найти yt-dlp.exe: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        LoadConversations();
        ShowWelcome();
    }

    private void LoadConversations()
    {
        _conversations.Clear();
        foreach (var conversation in _store.LoadAll())
            _conversations.Add(conversation);
    }

    private void ShowWelcome()
    {
        _selectedConversation = null;
        ConversationsList.SelectedItem = null;
        DetailPanel.DataContext = null;
        DetailPanel.Visibility = Visibility.Collapsed;
        AddPanel.Visibility = Visibility.Collapsed;
        WelcomePanel.Visibility = Visibility.Visible;
    }

    // ---------- Добавление беседы ----------

    private void AddConversation_Click(object sender, RoutedEventArgs e)
    {
        _selectedConversation = null;
        ConversationsList.SelectedItem = null;
        DetailPanel.DataContext = null;
        DetailPanel.Visibility = Visibility.Collapsed;
        WelcomePanel.Visibility = Visibility.Collapsed;
        AddPanel.Visibility = Visibility.Visible;

        SourceUrlRadio.IsChecked = true;
        UrlTextBox.Text = string.Empty;
        LocalFileTextBox.Text = string.Empty;
        AddErrorText.Visibility = Visibility.Collapsed;
        UpdateAddSourceVisibility();
        UrlTextBox.Focus();
    }

    private void CancelAdd_Click(object sender, RoutedEventArgs e)
    {
        ShowWelcome();
    }

    private void AddSource_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateAddSourceVisibility();
    }

    private void UpdateAddSourceVisibility()
    {
        var useFile = SourceFileRadio.IsChecked == true;
        UrlTextBox.Visibility = useFile ? Visibility.Collapsed : Visibility.Visible;
        LocalFilePanel.Visibility = useFile ? Visibility.Visible : Visibility.Collapsed;
        AddErrorText.Visibility = Visibility.Collapsed;

        if (!useFile)
            UrlTextBox.Focus();
    }

    private void BrowseLocalFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите аудио или видео файл",
            Filter =
                "Аудио и видео|*.mp3;*.wav;*.m4a;*.aac;*.ogg;*.oga;*.flac;*.opus;*.wma;*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.ts;*.3gp;*.mpg;*.mpeg|" +
                "Аудио|*.mp3;*.wav;*.m4a;*.aac;*.ogg;*.flac;*.opus;*.wma|" +
                "Видео|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.ts;*.3gp;*.mpg;*.mpeg|" +
                "Все файлы|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            LocalFileTextBox.Text = dialog.FileName;
            AddErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private void UrlTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Continue_Click(sender, e);
        }
    }

    private async void Continue_Click(object sender, RoutedEventArgs e)
    {
        Conversation conversation;

        if (SourceFileRadio.IsChecked == true)
        {
            var filePath = LocalFileTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                AddErrorText.Text = "Выберите существующий локальный аудио- или видеофайл";
                AddErrorText.Visibility = Visibility.Visible;
                return;
            }

            conversation = _store.Create(filePath, ConversationSourceType.LocalFile);
        }
        else
        {
            var url = UrlTextBox.Text.Trim();
            if (!IsValidUrl(url))
            {
                AddErrorText.Text = "Введите корректную ссылку, начинающуюся с http:// или https://";
                AddErrorText.Visibility = Visibility.Visible;
                return;
            }

            if (_ytDlp == null)
            {
                AddErrorText.Text = "yt-dlp.exe не найден.";
                AddErrorText.Visibility = Visibility.Visible;
                return;
            }

            conversation = _store.Create(url);
        }

        AddErrorText.Visibility = Visibility.Collapsed;
        _conversations.Insert(0, conversation);

        AddPanel.Visibility = Visibility.Collapsed;
        WelcomePanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        DetailPanel.DataContext = conversation;
        ConversationsList.SelectedItem = conversation;
        _selectedConversation = conversation;

        var task = conversation.IsLocalFile
            ? StartLocalFileAsync(conversation)
            : StartDownloadAsync(conversation);
        _downloadTasks[conversation.Id] = task;
        try
        {
            await task;
        }
        finally
        {
            _downloadTasks.Remove(conversation.Id);
        }
    }

    private static bool IsValidUrl(string url)
    {
        return !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    // ---------- Локальный файл / скачивание + транскрибация ----------

    private async Task StartLocalFileAsync(Conversation conversation)
    {
        var cts = new CancellationTokenSource();
        _activeDownloads[conversation.Id] = cts;

        conversation.Status = ConversationStatus.Downloading;
        conversation.Progress = 5;
        conversation.StatusMessage = "Подготовка локального файла...";
        conversation.ErrorMessage = null;
        conversation.LogText = string.Empty;
        conversation.Transcript = null;
        conversation.Summary = null;
        conversation.Messages.Clear();
        conversation.AudioFileName = null;
        conversation.NotifyAudioStateChanged();
        conversation.AppendLog("--- Локальный файл ---");
        conversation.AppendLog("Файл: " + conversation.Url);
        conversation.AppendLog("Извлечение аудио в mp3 (ffmpeg)...");
        SaveConversation(conversation);

        try
        {
            var audioPath = await LocalMediaConverter.ConvertToMp3Async(
                conversation.Url,
                conversation.ConversationDirectory,
                cts.Token);

            conversation.AudioFileName = Path.GetFileName(audioPath);
            conversation.Progress = 100;
            conversation.Status = ConversationStatus.Downloaded;
            conversation.StatusMessage = "Аудио подготовлено. Запускаю транскрибацию...";
            conversation.AppendLog("Аудио подготовлено.");
            conversation.NotifyAudioStateChanged();
            SaveConversation(conversation);

            await RunTranscriptionAsync(conversation, cts.Token);
        }
        catch (OperationCanceledException)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.StatusMessage = "Обработка локального файла отменена";
            conversation.ErrorMessage = conversation.StatusMessage;
            conversation.AppendLog("Обработка локального файла отменена.");
            SaveConversation(conversation);
        }
        catch (Exception ex)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.Progress = 0;
            conversation.ErrorMessage = ex.Message;
            conversation.StatusMessage = "Не удалось обработать локальный файл: " + ex.Message;
            conversation.AppendLog("ОШИБКА: " + ex.Message);
            SaveConversation(conversation);
        }
        finally
        {
            _activeDownloads.Remove(conversation.Id);
            cts.Dispose();
        }
    }

    private async Task StartDownloadAsync(Conversation conversation)
    {
        if (_ytDlp == null)
            return;

        var cts = new CancellationTokenSource();
        _activeDownloads[conversation.Id] = cts;

        conversation.Status = ConversationStatus.Downloading;
        conversation.Progress = 2;
        conversation.StatusMessage = "Получение информации о видео...";
        conversation.ErrorMessage = null;
        conversation.LogText = string.Empty;
        conversation.Transcript = null;
        conversation.Summary = null;
        conversation.Messages.Clear();
        conversation.AudioFileName = null;
        conversation.NotifyAudioStateChanged();
        SaveConversation(conversation);

        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.Percent >= 0)
                conversation.Progress = p.Percent;
            if (!string.IsNullOrEmpty(p.Message))
                conversation.StatusMessage = p.Message;
            if (p.LogLine != null)
                conversation.AppendLog(p.LogLine);
        });

        try
        {
            var title = await _ytDlp.GetTitleAsync(conversation.Url, _settings, cts.Token);
            if (!string.IsNullOrWhiteSpace(title))
            {
                conversation.Title = title;
                SaveConversation(conversation);
            }

            conversation.StatusMessage = "Скачивание аудио...";
            var audioPath = await _ytDlp.DownloadAudioAsync(
                conversation.Url,
                conversation.ConversationDirectory,
                _settings,
                progress,
                cts.Token);

            conversation.AudioFileName = Path.GetFileName(audioPath);
            conversation.Progress = 100;
            conversation.Status = ConversationStatus.Downloaded;
            conversation.StatusMessage = "Аудио скачано. Запускаю транскрибацию...";
            conversation.NotifyAudioStateChanged();
            SaveConversation(conversation);

            await RunTranscriptionAsync(conversation, cts.Token);
        }
        catch (OperationCanceledException)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.StatusMessage = "Загрузка отменена";
            conversation.ErrorMessage = conversation.StatusMessage;
            conversation.AppendLog("Загрузка отменена пользователем.");
            SaveConversation(conversation);
        }
        catch (Exception ex)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.Progress = 0;
            conversation.ErrorMessage = ex.Message;
            conversation.StatusMessage = "Не удалось скачать аудио: " + ex.Message;
            conversation.AppendLog("ОШИБКА: " + ex.Message);
            SaveConversation(conversation);
        }
        finally
        {
            _activeDownloads.Remove(conversation.Id);
            cts.Dispose();
        }
    }

    private async Task RunTranscriptionAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        conversation.Status = ConversationStatus.Transcribing;
        conversation.Progress = 3;
        conversation.StatusMessage = "Подготовка к транскрибации...";
        conversation.ErrorMessage = null;
        conversation.AppendLog("--- Транскрибация (Whisper, локально) ---");
        SaveConversation(conversation);

        var status = new Progress<string>(s =>
        {
            conversation.StatusMessage = s;
            conversation.AppendLog(s);
        });

        var percent = new Progress<int>(p =>
        {
            if (p >= 0)
                conversation.Progress = Math.Clamp(p, 0, 100);
        });

        try
        {
            var result = await _transcriptionService.TranscribeAsync(
                conversation.AudioPathDisplay,
                _settings,
                status,
                percent,
                cancellationToken);

            var transcript = result.Text;
            conversation.Transcript = transcript;
            conversation.MediaDurationSeconds = result.MediaDuration.TotalSeconds;
            conversation.TranscriptionElapsedSeconds = result.TranscriptionElapsed.TotalSeconds;
            conversation.Progress = 100;
            conversation.Status = ConversationStatus.Transcribed;
            conversation.StatusMessage =
                $"Транскрипция готова ({transcript.Length:N0} символов, длительность аудио {Conversation.FormatDuration(result.MediaDuration)}, " +
                $"время транскрибации {Conversation.FormatDuration(result.TranscriptionElapsed)}).";
            conversation.AppendLog(
                $"Длительность аудио: {Conversation.FormatDuration(result.MediaDuration)}, " +
                $"время транскрибации: {Conversation.FormatDuration(result.TranscriptionElapsed)}.");
            conversation.AppendLog("Транскрибация завершена.");
            SaveConversation(conversation);

            await RunSummaryAsync(conversation, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.StatusMessage = "Транскрибация отменена";
            conversation.ErrorMessage = conversation.StatusMessage;
            conversation.AppendLog("Транскрибация отменена.");
            SaveConversation(conversation);
        }
        catch (Exception ex)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.Progress = 0;
            conversation.ErrorMessage = ex.Message;
            conversation.StatusMessage = "Не удалось выполнить транскрибацию: " + ex.Message;
            conversation.AppendLog("ОШИБКА транскрибации: " + ex.Message);
            SaveConversation(conversation);
        }
    }

    private async Task RunSummaryAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(conversation.Transcript))
            return;

        // Перечитываем настройки с диска, чтобы подхватить изменения, даже если файл правили вручную
        _settings = _settingsService.Load();

        conversation.Status = ConversationStatus.Summarizing;
        conversation.Progress = 10;
        conversation.StatusMessage = "Создание краткой выжимки...";
        conversation.ErrorMessage = null;
        conversation.AppendLog("--- Краткая выжимка (OpenAI) ---");
        SaveConversation(conversation);

        void Log(string line) => AppendLogOnUi(conversation, line, updateStatus: true);

        try
        {
            var summary = await _summaryService.SummarizeAsync(
                conversation.Transcript,
                _settings,
                Log,
                cancellationToken);

            conversation.Summary = summary;
            conversation.Progress = 100;
            conversation.Status = ConversationStatus.Summarized;
            conversation.StatusMessage = "Готово: транскрипция и краткая выжимка готовы.";
            conversation.AppendLog("Выжимка готова.");
            SaveConversation(conversation);
        }
        catch (OperationCanceledException)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.StatusMessage = "Создание выжимки отменено";
            conversation.ErrorMessage = conversation.StatusMessage;
            conversation.AppendLog("Создание выжимки отменено.");
            SaveConversation(conversation);
        }
        catch (Exception ex)
        {
            conversation.Status = ConversationStatus.Error;
            conversation.Progress = 0;
            conversation.ErrorMessage = ex.Message;
            conversation.StatusMessage = "Не удалось создать краткую выжимку: " + ex.Message;
            conversation.AppendLog("ОШИБКА выжимки: " + ex.Message);
            SaveConversation(conversation);
        }
    }

    private void AppendLogOnUi(Conversation conversation, string line, bool updateStatus)
    {
        void Apply()
        {
            conversation.AppendLog(line);
            if (updateStatus)
                conversation.StatusMessage = line;
        }

        if (Dispatcher.CheckAccess())
            Apply();
        else
            Dispatcher.Invoke(Apply);
    }

    private async void Summarize_Click(object sender, RoutedEventArgs e)
    {
        var conversation = _selectedConversation;
        if (conversation == null || !conversation.HasTranscript)
            return;

        if (_activeDownloads.ContainsKey(conversation.Id))
        {
            MessageBox.Show(this, "Для этой беседы уже выполняется обработка.", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var cts = new CancellationTokenSource();
        _activeDownloads[conversation.Id] = cts;

        var task = RunSummaryAsync(conversation, cts.Token);
        _downloadTasks[conversation.Id] = task;
        try
        {
            await task;
        }
        finally
        {
            _downloadTasks.Remove(conversation.Id);
            if (_activeDownloads.TryGetValue(conversation.Id, out var current) && current == cts)
                _activeDownloads.Remove(conversation.Id);
            cts.Dispose();
        }
    }

    // ---------- Вопросы по видео/аудио ----------

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        await SendQuestionAsync();
    }

    private void QuestionTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            _ = SendQuestionAsync();
        }
    }

    private async Task SendQuestionAsync()
    {
        var conversation = _selectedConversation;
        if (conversation == null || !conversation.HasTranscript || conversation.IsAnswering)
            return;

        if (_activeDownloads.ContainsKey(conversation.Id))
        {
            MessageBox.Show(this, "Для этой беседы уже выполняется обработка. Дождитесь завершения.", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var question = QuestionTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(question))
            return;

        QuestionTextBox.Text = string.Empty;

        conversation.Messages.Add(new DialogMessage
        {
            Role = "user",
            Content = question
        });
        SaveConversation(conversation);
        ScrollChatToEnd();

        await RunAskAsync(conversation);
    }

    private async void ResendQuestion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DialogMessage message } || !message.IsUser)
            return;

        var conversation = _selectedConversation;
        if (conversation == null || !conversation.HasTranscript || conversation.IsAnswering)
            return;

        if (_activeDownloads.ContainsKey(conversation.Id))
        {
            MessageBox.Show(this, "Для этой беседы уже выполняется обработка. Дождитесь завершения.", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var index = conversation.Messages.IndexOf(message);
        if (index < 0)
            return;

        // Убираем старый ответ и последующие сообщения — вопрос снова становится последним
        while (conversation.Messages.Count > index + 1)
            conversation.Messages.RemoveAt(conversation.Messages.Count - 1);

        conversation.AppendLog("Повторная отправка вопроса...");
        SaveConversation(conversation);
        ScrollChatToEnd();

        await RunAskAsync(conversation);
    }

    private async Task RunAskAsync(Conversation conversation)
    {
        conversation.IsAnswering = true;

        var cts = new CancellationTokenSource();
        _activeDownloads[conversation.Id] = cts;

        var task = AskCoreAsync(conversation, cts.Token);
        _downloadTasks[conversation.Id] = task;
        try
        {
            await task;
        }
        finally
        {
            _downloadTasks.Remove(conversation.Id);
            if (_activeDownloads.TryGetValue(conversation.Id, out var current) && current == cts)
                _activeDownloads.Remove(conversation.Id);
            cts.Dispose();
            conversation.IsAnswering = false;
            ScrollChatToEnd();
        }
    }

    private async Task AskCoreAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        _settings = _settingsService.Load();
        void Log(string line) => AppendLogOnUi(conversation, line, updateStatus: false);

        try
        {
            var answer = await _questionAnswerService.AskAsync(
                conversation.Transcript!,
                conversation.Messages.ToList(),
                _settings,
                Log,
                cancellationToken);

            if (string.IsNullOrWhiteSpace(answer))
                answer = "Модель не вернула ответ.";

            conversation.Messages.Add(new DialogMessage
            {
                Role = "assistant",
                Content = answer
            });
            conversation.AppendLog("Ответ на вопрос получен.");
            SaveConversation(conversation);
        }
        catch (OperationCanceledException)
        {
            conversation.Messages.Add(new DialogMessage
            {
                Role = "assistant",
                Content = "Получение ответа отменено."
            });
            SaveConversation(conversation);
        }
        catch (Exception ex)
        {
            conversation.Messages.Add(new DialogMessage
            {
                Role = "assistant",
                Content = "Ошибка при получении ответа: " + ex.Message
            });
            conversation.AppendLog("ОШИБКА ответа на вопрос: " + ex.Message);
            SaveConversation(conversation);
        }
    }

    private void DeleteAnswer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DialogMessage message })
            return;

        var conversation = _selectedConversation;
        if (conversation == null || message.IsUser)
            return;

        if (conversation.Messages.Remove(message))
        {
            conversation.AppendLog("Ответ удалён.");
            SaveConversation(conversation);
        }
    }

    private void ScrollChatToEnd()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            // Прокручиваем именно ScrollViewer вниз (важно для длинных ответов)
            var scrollViewer = FindVisualChild<ScrollViewer>(ChatList);
            if (scrollViewer != null)
                scrollViewer.ScrollToEnd();
            else if (ChatList.Items.Count > 0)
                ChatList.ScrollIntoView(ChatList.Items[ChatList.Items.Count - 1]);
        }));
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
                return typed;

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
                return descendant;
        }
        return null;
    }

    private async void Transcribe_Click(object sender, RoutedEventArgs e)
    {
        var conversation = _selectedConversation;
        if (conversation == null || !conversation.HasAudio)
            return;

        if (_activeDownloads.ContainsKey(conversation.Id))
        {
            MessageBox.Show(this, "Для этой беседы уже выполняется обработка.", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var cts = new CancellationTokenSource();
        _activeDownloads[conversation.Id] = cts;

        var task = RunTranscriptionAsync(conversation, cts.Token);
        _downloadTasks[conversation.Id] = task;
        try
        {
            await task;
        }
        finally
        {
            _downloadTasks.Remove(conversation.Id);
            if (_activeDownloads.TryGetValue(conversation.Id, out var current) && current == cts)
                _activeDownloads.Remove(conversation.Id);
            cts.Dispose();
        }
    }

    private void SaveConversation(Conversation conversation)
    {
        try
        {
            _store.Save(conversation);
        }
        catch (Exception ex)
        {
            conversation.AppendLog("Ошибка сохранения: " + ex.Message);
        }
    }

    // ---------- Выбор беседы и действия ----------

    private void ConversationsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConversationsList.SelectedItem is not Conversation conversation)
            return;

        _selectedConversation = conversation;
        conversation.NotifyAudioStateChanged();

        AddPanel.Visibility = Visibility.Collapsed;
        WelcomePanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        DetailPanel.DataContext = conversation;
        QuestionTextBox.Text = string.Empty;
        ScrollChatToEnd();
    }

    private void OpenAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedConversation == null || !_selectedConversation.HasAudio)
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _selectedConversation.AudioPathDisplay,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось открыть файл: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedConversation == null)
            return;

        var dir = _selectedConversation.ConversationDirectory;
        if (!Directory.Exists(dir))
        {
            MessageBox.Show(this, "Каталог беседы не найден.", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { dir },
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось открыть папку: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void DeleteConversation_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedConversation == null)
            return;

        await DeleteConversationAsync(_selectedConversation);
    }

    private async void DeleteConversationFromList_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Conversation conversation })
            await DeleteConversationAsync(conversation);
    }

    private async Task DeleteConversationAsync(Conversation conversation)
    {
        var answer = MessageBox.Show(this,
            $"Вы действительно хотите удалить беседу «{conversation.Title}»?\n\n" +
            "Будут удалены скачанные файлы, транскрипт, выжимка и история вопросов. Это действие нельзя отменить.",
            "Удаление беседы",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
            return;

        if (_activeDownloads.TryGetValue(conversation.Id, out var cts))
        {
            try { cts.Cancel(); } catch { /* ignore */ }
        }

        // Дожидаемся остановки обработки/ответа, чтобы задача не пересоздала удалённую папку
        if (_downloadTasks.TryGetValue(conversation.Id, out var downloadTask))
        {
            try { await downloadTask; } catch { /* ошибка уже обработана */ }
        }

        try
        {
            _store.Delete(conversation);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось удалить беседу: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var wasSelected = _selectedConversation?.Id == conversation.Id;
        _conversations.Remove(conversation);
        if (wasSelected || ConversationsList.SelectedItem == null)
            ShowWelcome();
    }

    // ---------- Настройки ----------

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_settings) { Owner = this };
        if (window.ShowDialog() != true)
            return;

        ApplySettings(window.Settings);
    }

    private void ApplySettings(AppSettings newSettings)
    {
        try
        {
            newSettings.DataDirectory = Path.GetFullPath(newSettings.DataDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Некорректный путь каталога данных: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var oldDirectory = Path.GetFullPath(_settings.DataDirectory);
        if (!string.Equals(oldDirectory, newSettings.DataDirectory, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                DataMigration.MoveData(oldDirectory, newSettings.DataDirectory);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Не удалось перенести данные в новый каталог: {ex.Message}", "Insight",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        _settings = newSettings;
        try
        {
            _settingsService.Save(_settings);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось сохранить настройки: {ex.Message}", "Insight",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        ThemeManager.Apply(_settings.Theme);

        _store = new ConversationStore(_settings.DataDirectory);
        LoadConversations();
        ShowWelcome();
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var cts in _activeDownloads.Values)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
        }
        base.OnClosed(e);
    }
}
