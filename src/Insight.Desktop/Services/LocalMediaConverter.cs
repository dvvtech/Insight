using System.Diagnostics;
using System.IO;
using System.Text;

namespace Insight.Desktop.Services;

/// <summary>
/// Подготавливает локальный аудио/видео файл: извлекает аудиодорожку и конвертирует её в audio.mp3.
/// </summary>
public static class LocalMediaConverter
{
    public static async Task<string> ConvertToMp3Async(
        string inputPath,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FileNotFoundException("Локальный файл не найден", inputPath);

        var ffmpegPath = FindOnPath("ffmpeg.exe") ?? FindOnPath("ffmpeg");
        if (ffmpegPath == null)
            throw new InvalidOperationException("ffmpeg не найден в PATH. Он нужен для обработки локальных файлов.");

        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, "audio.mp3");

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-vn");
        startInfo.ArgumentList.Add("-c:a");
        startInfo.ArgumentList.Add("libmp3lame");
        startInfo.ArgumentList.Add("-q:a");
        startInfo.ArgumentList.Add("2");
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process { StartInfo = startInfo };
        var error = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                error.AppendLine(e.Data);
        };

        process.Start();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw;
        }

        if (process.ExitCode != 0)
        {
            var text = error.ToString();
            if (text.Length > 1200)
                text = text[^1200..];
            throw new InvalidOperationException(
                $"ffmpeg не смог обработать файл: {text.Trim()}");
        }

        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            throw new InvalidOperationException("ffmpeg не создал аудиофайл (возможно, в файле нет аудиодорожки).");

        return outputPath;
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
