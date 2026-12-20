using System.IO;
using System.Windows;
using Insight.Desktop.Models;
using Insight.Desktop.Services;
using Microsoft.Win32;

namespace Insight.Desktop.Views;

public partial class SettingsWindow : Window
{
    private bool _isImportingCookies;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        Settings = settings.Clone();

        DataDirectoryTextBox.Text = Settings.DataDirectory;

        if (Settings.Theme == AppTheme.Light)
            ThemeLightRadio.IsChecked = true;
        else
            ThemeDarkRadio.IsChecked = true;

        SelectWhisperModel(WhisperModelCatalog.Get(Settings.WhisperModel).Id);

        UseProxyCheckBox.IsChecked = Settings.UseProxy;
        ProxyUrlTextBox.Text = Settings.ProxyUrl;
        ProxyLoginTextBox.Text = Settings.ProxyLogin;
        ProxyPasswordBox.Password = Settings.ProxyPassword;
        CookiesFileTextBox.Text = Settings.CookiesFile;

        OpenAiApiKeyPasswordBox.Password = Settings.OpenAiApiKey;
        OpenAiBaseUrlTextBox.Text = Settings.OpenAiBaseUrl;
        ChatModelTextBox.Text = Settings.OpenAiChatModel;

        UpdateProxyFieldsEnabled();
    }

    public AppSettings Settings { get; private set; }

    private void SelectWhisperModel(string modelId)
    {
        WhisperTinyRadio.IsChecked = modelId == "tiny";
        WhisperBaseRadio.IsChecked = modelId == "base";
        WhisperSmallRadio.IsChecked = modelId == "small";
        WhisperMediumRadio.IsChecked = modelId == "medium";
        WhisperLargeTurboRadio.IsChecked = modelId == "large-v3-turbo";
    }

    private string GetSelectedWhisperModel()
    {
        if (WhisperTinyRadio.IsChecked == true) return "tiny";
        if (WhisperBaseRadio.IsChecked == true) return "base";
        if (WhisperMediumRadio.IsChecked == true) return "medium";
        if (WhisperLargeTurboRadio.IsChecked == true) return "large-v3-turbo";
        return "small";
    }

    private void UseProxyCheckBox_Changed(object sender, RoutedEventArgs e)
        => UpdateProxyFieldsEnabled();

    private void UpdateProxyFieldsEnabled()
    {
        var enabled = UseProxyCheckBox.IsChecked == true;
        ProxyFieldsPanel.IsEnabled = enabled;
        ProxyUrlTextBox.IsEnabled = enabled;
        ProxyLoginTextBox.IsEnabled = enabled;
        ProxyPasswordBox.IsEnabled = enabled;
    }

    private void BrowseDataDirectory_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выберите каталог для хранения данных",
            InitialDirectory = Directory.Exists(DataDirectoryTextBox.Text)
                ? DataDirectoryTextBox.Text
                : AppSettings.DefaultDataDirectory
        };

        if (dialog.ShowDialog(this) == true)
            DataDirectoryTextBox.Text = dialog.FolderName;
    }

    private void BrowseCookies_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите cookies.txt",
            Filter = "Cookies (*.txt)|*.txt|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };

        if (File.Exists(CookiesFileTextBox.Text))
            dialog.InitialDirectory = Path.GetDirectoryName(CookiesFileTextBox.Text);

        if (dialog.ShowDialog(this) == true)
            CookiesFileTextBox.Text = dialog.FileName;
    }

    private async void ImportCookies_Click(object sender, RoutedEventArgs e)
    {
        if (_isImportingCookies)
            return;

        var source = CookieYandexRadio.IsChecked == true ? BrowserCookieSource.Yandex
            : CookieChromeRadio.IsChecked == true ? BrowserCookieSource.Chrome
            : CookieEdgeRadio.IsChecked == true ? BrowserCookieSource.Edge
            : CookieFirefoxRadio.IsChecked == true ? BrowserCookieSource.Firefox
            : CookieOperaRadio.IsChecked == true ? BrowserCookieSource.Opera
            : BrowserCookieSource.Brave;

        var dataDirectory = DataDirectoryTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dataDirectory))
            dataDirectory = AppSettings.DefaultDataDirectory;

        try
        {
            dataDirectory = Path.GetFullPath(dataDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Некорректный путь каталога данных: {ex.Message}", "Импорт cookies",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var targetFile = Path.Combine(dataDirectory, "cookies.txt");

        _isImportingCookies = true;
        ImportCookiesButton.IsEnabled = false;
        ImportCookiesStatusText.Text = "Импорт cookies...";

        try
        {
            var count = await Task.Run(() => BrowserCookieImporter.Import(source, targetFile));
            CookiesFileTextBox.Text = targetFile;
            ImportCookiesStatusText.Text = $"Импортировано cookies: {count}";
            MessageBox.Show(this,
                $"Импортировано cookies: {count}.\nФайл: {targetFile}\n\nНажмите «Сохранить», чтобы применить настройки.",
                "Импорт cookies",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ImportCookiesStatusText.Text = "Ошибка импорта";
            MessageBox.Show(this,
                $"Не удалось импортировать cookies: {ex.Message}",
                "Импорт cookies",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _isImportingCookies = false;
            ImportCookiesButton.IsEnabled = true;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dataDir = DataDirectoryTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dataDir))
        {
            MessageBox.Show(this, "Укажите каталог для хранения данных.", "Настройки",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            dataDir = Path.GetFullPath(dataDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Некорректный путь: {ex.Message}", "Настройки",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cookiesFile = CookiesFileTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(cookiesFile) && !File.Exists(cookiesFile))
        {
            MessageBox.Show(this, $"Файл cookies не найден: {cookiesFile}", "Настройки",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var baseUrl = OpenAiBaseUrlTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = "https://routerai.ru/api/v1";

        var chatModel = ChatModelTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(chatModel))
            chatModel = "deepseek/deepseek-v4-flash-0731";

        Settings = new AppSettings
        {
            DataDirectory = dataDir,
            Theme = ThemeLightRadio.IsChecked == true ? AppTheme.Light : AppTheme.Dark,
            WhisperModel = GetSelectedWhisperModel(),
            UseProxy = UseProxyCheckBox.IsChecked == true,
            ProxyUrl = ProxyUrlTextBox.Text.Trim(),
            ProxyLogin = ProxyLoginTextBox.Text.Trim(),
            ProxyPassword = ProxyPasswordBox.Password,
            CookiesFile = cookiesFile,
            OpenAiApiKey = OpenAiApiKeyPasswordBox.Password.Trim(),
            OpenAiBaseUrl = baseUrl,
            OpenAiChatModel = chatModel
        };

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
