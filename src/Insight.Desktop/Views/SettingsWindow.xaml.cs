using System.IO;
using System.Windows;
using Insight.Desktop.Models;
using Microsoft.Win32;

namespace Insight.Desktop.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        Settings = settings.Clone();

        DataDirectoryTextBox.Text = Settings.DataDirectory;

        if (Settings.Theme == AppTheme.Light)
            ThemeLightRadio.IsChecked = true;
        else
            ThemeDarkRadio.IsChecked = true;

        UseProxyCheckBox.IsChecked = Settings.UseProxy;
        ProxyUrlTextBox.Text = Settings.ProxyUrl;
        ProxyLoginTextBox.Text = Settings.ProxyLogin;
        ProxyPasswordBox.Password = Settings.ProxyPassword;
        CookiesFileTextBox.Text = Settings.CookiesFile;

        OpenAiApiKeyPasswordBox.Password = Settings.OpenAiApiKey;
        TranscriptionModelTextBox.Text = Settings.OpenAiTranscriptionModel;
        ChatModelTextBox.Text = Settings.OpenAiChatModel;

        UpdateProxyFieldsEnabled();
    }

    public AppSettings Settings { get; private set; }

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

        var transcriptionModel = TranscriptionModelTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(transcriptionModel))
            transcriptionModel = "whisper-1";

        var chatModel = ChatModelTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(chatModel))
            chatModel = "gpt-4o";

        Settings = new AppSettings
        {
            DataDirectory = dataDir,
            Theme = ThemeLightRadio.IsChecked == true ? AppTheme.Light : AppTheme.Dark,
            UseProxy = UseProxyCheckBox.IsChecked == true,
            ProxyUrl = ProxyUrlTextBox.Text.Trim(),
            ProxyLogin = ProxyLoginTextBox.Text.Trim(),
            ProxyPassword = ProxyPasswordBox.Password,
            CookiesFile = cookiesFile,
            OpenAiApiKey = OpenAiApiKeyPasswordBox.Password.Trim(),
            OpenAiTranscriptionModel = transcriptionModel,
            OpenAiChatModel = chatModel
        };

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
