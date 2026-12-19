using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

/// <summary>
/// Транскрибация аудио через OpenAI Audio Transcriptions API.
/// Файлы больше ~24 МБ автоматически разбиваются на части через ffmpeg.
/// </summary>
public sealed class OpenAiTranscriptionService
{
    private const long MaxUploadBytes = 24L * 1024 * 1024;
    private const int SplitSegmentSeconds = 300;
    private const string BaseUrl = "https://api.openai.com/v1";

    public async Task<string> TranscribeAsync(
        string audioPath,
        AppSettings settings,
        IProgress<string>? status = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.OpenAiApiKey))
            throw new InvalidOperationException(
                "Не задан OpenAI API Key. Откройте «Настройки» и укажите ключ OpenAI.");

        if (!File.Exists(audioPath))
            throw new FileNotFoundException("Аудиофайл не найден", audioPath);

        var model = string.IsNullOrWhiteSpace(settings.OpenAiTranscriptionModel)
            ? "whisper-1"
            : settings.OpenAiTranscriptionModel.Trim();

        string? chunksDirectory = null;
        try
        {
            List<string> chunks;
            if (new FileInfo(audioPath).Length > MaxUploadBytes)
            {
                status?.Report("Файл больше 24 МБ — разбиваю на части...");
                (chunks, chunksDirectory) = await SplitAudioAsync(audioPath, cancellationToken);
            }
            else
            {
                chunks = new List<string> { audioPath };
            }

            var results = new List<string>();
            for (var i = 0; i < chunks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var partInfo = chunks.Count > 1
                    ? $"Транскрибация (часть {i + 1} из {chunks.Count})..."
                    : "Транскрибация...";
                status?.Report(partInfo);
                progress?.Report((int)(i * 100.0 / chunks.Count));

                var text = await TranscribeFileAsync(chunks[i], model, settings, cancellationToken);
                if (!string.IsNullOrWhiteSpace(text))
                    results.Add(text.Trim());

                progress?.Report((int)((i + 1) * 100.0 / chunks.Count));
            }

            return string.Join("\n\n", results);
        }
        finally
        {
            if (!string.IsNullOrEmpty(chunksDirectory) && Directory.Exists(chunksDirectory))
            {
                try { Directory.Delete(chunksDirectory, recursive: true); } catch { /* ignore */ }
            }
        }
    }

    private static async Task<string> TranscribeFileAsync(
        string filePath,
        string model,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        using var httpClient = ProxyHelper.CreateHttpClient(settings, TimeSpan.FromMinutes(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/audio/transcriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.OpenAiApiKey.Trim());

        await using var stream = File.OpenRead(filePath);
        using var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");

        using var form = new MultipartFormDataContent();
        form.Add(fileContent, "file", Path.GetFileName(filePath));
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("json"), "response_format");
        request.Content = form;

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"OpenAI API вернул ошибку {(int)response.StatusCode}: {ExtractErrorMessage(body)}");
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("text", out var textElement))
                return textElement.GetString() ?? string.Empty;
        }
        catch (JsonException)
        {
            // неожиданный формат — вернём как есть
        }

        return body;
    }

    private static string ExtractErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("message", out var message))
            {
                return message.GetString() ?? body;
            }
        }
        catch (JsonException)
        {
            // ignore
        }

        return string.IsNullOrWhiteSpace(body) ? "неизвестная ошибка" : body;
    }

    private static async Task<(List<string> Chunks, string? TempDirectory)> SplitAudioAsync(
        string audioPath,
        CancellationToken cancellationToken)
    {
        var ffmpegPath = FindOnPath("ffmpeg.exe") ?? FindOnPath("ffmpeg");
        if (ffmpegPath == null)
            throw new InvalidOperationException(
                "Файл больше 24 МБ, а ffmpeg не найден в PATH — невозможно разбить аудио на части.");

        var directory = Path.Combine(Path.GetDirectoryName(audioPath)!, "transcribe_chunks");
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);

        var outputPattern = Path.Combine(directory, "chunk_%03d.mp3");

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
        startInfo.ArgumentList.Add(audioPath);
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("segment");
        startInfo.ArgumentList.Add("-segment_time");
        startInfo.ArgumentList.Add(SplitSegmentSeconds.ToString());
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("copy");
        startInfo.ArgumentList.Add("-reset_timestamps");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add(outputPattern);

        using var process = new Process { StartInfo = startInfo };
        var error = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                error.AppendLine(e.Data);
        };

        process.Start();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            try { Directory.Delete(directory, recursive: true); } catch { /* ignore */ }
            throw new InvalidOperationException($"ffmpeg не смог разбить аудио: {error}");
        }

        var chunks = Directory.GetFiles(directory, "chunk_*.mp3")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (chunks.Count == 0)
        {
            try { Directory.Delete(directory, recursive: true); } catch { /* ignore */ }
            throw new InvalidOperationException("ffmpeg не создал ни одного фрагмента аудио.");
        }

        return (chunks, directory);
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
