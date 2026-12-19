using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

/// <summary>
/// Обёртка над yt-dlp.exe: получение названия и скачивание аудио в mp3.
/// </summary>
public sealed class YtDlpService
{
    private static readonly Regex ProgressRegex = new(@"^\[download\]\s+(\d+(?:[.,]\d+)?)%", RegexOptions.Compiled);

    private readonly string _ytDlpPath;

    public YtDlpService(string? ytDlpPath = null)
    {
        _ytDlpPath = ytDlpPath ?? FindYtDlp();
        if (!File.Exists(_ytDlpPath))
            throw new FileNotFoundException("yt-dlp.exe не найден", _ytDlpPath);
    }

    public string YtDlpPath => _ytDlpPath;

    public static string FindYtDlp()
    {
        // 1. Рядом с приложением
        var besideExe = Path.Combine(AppContext.BaseDirectory, "Tool", "yt-dlp.exe");
        if (File.Exists(besideExe))
            return besideExe;

        // 2. Поднимаемся к корню решения/проекта
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "Tool", "yt-dlp.exe");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        var projectCandidate = @"C:\DVV\Github2026\Insight\insight-back\Insight\src\Insight.Desktop\Tool\yt-dlp.exe";
        return projectCandidate;
    }

    public async Task<string?> GetTitleAsync(string url, AppSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            var startInfo = CreateStartInfo(settings);
            startInfo.ArgumentList.Add("--get-title");
            AddCommonArguments(startInfo, settings);
            startInfo.ArgumentList.Add(url);

            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            _ = await errorTask;

            if (process.ExitCode != 0)
                return null;

            var title = output.Trim();
            return string.IsNullOrWhiteSpace(title) ? null : title;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string> DownloadAudioAsync(
        string url,
        string outputDirectory,
        AppSettings settings,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var outputTemplate = Path.Combine(outputDirectory, "audio.%(ext)s");

        var startInfo = CreateStartInfo(settings);
        startInfo.ArgumentList.Add("-x");
        startInfo.ArgumentList.Add("--audio-format");
        startInfo.ArgumentList.Add("mp3");
        startInfo.ArgumentList.Add("--audio-quality");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("bestaudio/best");
        startInfo.ArgumentList.Add("--newline");
        AddCommonArguments(startInfo, settings);
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(outputTemplate);
        startInfo.ArgumentList.Add(url);

        var errorLines = new List<string>();
        var errorSync = new object();

        void HandleLine(string? line, bool isError)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            if (isError)
            {
                lock (errorSync)
                {
                    errorLines.Add(line);
                    if (errorLines.Count > 30)
                        errorLines.RemoveAt(0);
                }
            }

            var match = ProgressRegex.Match(line);
            if (match.Success)
            {
                var value = double.Parse(match.Groups[1].Value.Replace(',', '.'),
                    System.Globalization.CultureInfo.InvariantCulture);
                var percent = Math.Clamp((int)Math.Round(value), 0, 100);
                progress?.Report(new DownloadProgress(percent, "Скачивание аудио...", line));
            }
            else if (line.Contains("[ExtractAudio]", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new DownloadProgress(100, "Конвертация в mp3...", line));
            }
            else
            {
                progress?.Report(new DownloadProgress(-1, string.Empty, line));
            }
        }

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => HandleLine(e.Data, isError: false);
        process.ErrorDataReceived += (_, e) => HandleLine(e.Data, isError: true);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* уже завершён */ }
            throw;
        }

        if (process.ExitCode != 0)
        {
            string errorText;
            lock (errorSync)
            {
                errorText = string.Join(Environment.NewLine, errorLines);
            }
            if (string.IsNullOrWhiteSpace(errorText))
                errorText = $"yt-dlp завершился с кодом {process.ExitCode}";
            throw new InvalidOperationException(errorText.Trim());
        }

        var mp3Path = Path.Combine(outputDirectory, "audio.mp3");
        if (File.Exists(mp3Path))
            return mp3Path;

        // На случай, если формат отличается — берём любой готовый аудиофайл
        var fallback = Directory.GetFiles(outputDirectory, "audio.*")
            .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                     && !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => new FileInfo(f).LastWriteTime)
            .FirstOrDefault();

        return fallback ?? throw new InvalidOperationException("Файл не найден после завершения загрузки");
    }

    private ProcessStartInfo CreateStartInfo(AppSettings settings)
    {
        return new ProcessStartInfo
        {
            FileName = _ytDlpPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
    }

    private void AddCommonArguments(ProcessStartInfo startInfo, AppSettings settings)
    {
        startInfo.ArgumentList.Add("--no-playlist");
        startInfo.ArgumentList.Add("--no-warnings");
        startInfo.ArgumentList.Add("--encoding");
        startInfo.ArgumentList.Add("utf-8");

        if (FindOnPath("node.exe") != null)
        {
            startInfo.ArgumentList.Add("--js-runtimes");
            startInfo.ArgumentList.Add("node");
        }

        if (settings.UseProxy && !string.IsNullOrWhiteSpace(settings.ProxyUrl))
        {
            startInfo.ArgumentList.Add("--proxy");
            startInfo.ArgumentList.Add(BuildProxyUrl(settings));
        }

        var cookiesPath = ResolveCookiesPath(settings);
        if (!string.IsNullOrWhiteSpace(cookiesPath))
        {
            startInfo.ArgumentList.Add("--cookies");
            startInfo.ArgumentList.Add(cookiesPath);
        }
    }

    private static string? ResolveCookiesPath(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.CookiesFile))
        {
            if (!File.Exists(settings.CookiesFile))
                throw new InvalidOperationException($"Файл cookies не найден: {settings.CookiesFile}");
            return settings.CookiesFile;
        }

        if (!string.IsNullOrWhiteSpace(settings.DataDirectory))
        {
            var defaultCookies = Path.Combine(settings.DataDirectory, "cookies.txt");
            if (File.Exists(defaultCookies))
                return defaultCookies;
        }

        var besideExe = Path.Combine(AppContext.BaseDirectory, "cookies.txt");
        return File.Exists(besideExe) ? besideExe : null;
    }

    private static string BuildProxyUrl(AppSettings settings)
    {
        var raw = settings.ProxyUrl.Trim();
        var scheme = "http";
        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "https";
            raw = raw["https://".Length..];
        }
        else if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw["http://".Length..];
        }
        else if (raw.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "socks5";
            raw = raw["socks5://".Length..];
        }

        raw = raw.TrimEnd('/');

        var credentials = string.Empty;
        if (!string.IsNullOrWhiteSpace(settings.ProxyLogin))
        {
            credentials = string.IsNullOrWhiteSpace(settings.ProxyPassword)
                ? $"{Uri.EscapeDataString(settings.ProxyLogin)}@"
                : $"{Uri.EscapeDataString(settings.ProxyLogin)}:{Uri.EscapeDataString(settings.ProxyPassword)}@";
        }

        return $"{scheme}://{credentials}{raw}";
    }

    private static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(full)) return full;
            }
            catch (ArgumentException)
            {
                // некорректный элемент PATH
            }
        }
        return null;
    }
}
