using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using Insight.Desktop.Models;
using Whisper.net;

namespace Insight.Desktop.Services;

/// <summary>
/// Локальная транскрибация аудио через Whisper.net (whisper.cpp).
/// Модель при необходимости скачивается в <DataDirectory>\models.
/// </summary>
public sealed class WhisperTranscriptionService
{
    public string GetModelPath(AppSettings settings)
    {
        var model = WhisperModelCatalog.Get(settings.WhisperModel);
        return Path.Combine(settings.DataDirectory, "models", model.FileName);
    }

    public async Task<TranscriptionResult> TranscribeAsync(
        string audioPath,
        AppSettings settings,
        IProgress<string>? status = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(audioPath))
            throw new FileNotFoundException("Аудиофайл не найден", audioPath);

        var model = WhisperModelCatalog.Get(settings.WhisperModel);
        var modelsDirectory = Path.Combine(settings.DataDirectory, "models");
        Directory.CreateDirectory(modelsDirectory);
        var modelPath = Path.Combine(modelsDirectory, model.FileName);

        // Проверяем наличие модели и её целостность (по размеру)
        if (File.Exists(modelPath) && new FileInfo(modelPath).Length != model.SizeBytes)
        {
            try { File.Delete(modelPath); } catch { /* перезапишем при скачивании */ }
        }

        if (!File.Exists(modelPath))
        {
            status?.Report($"Скачивание модели Whisper {model.Id} ({model.SizeDisplay})...");
            progress?.Report(0);
            await DownloadModelAsync(model, modelPath, settings, status, progress, cancellationToken);
        }

        var tempDirectory = Path.Combine(Path.GetDirectoryName(audioPath)!, "whisper_tmp");
        if (Directory.Exists(tempDirectory))
            Directory.Delete(tempDirectory, recursive: true);
        Directory.CreateDirectory(tempDirectory);

        var wavPath = Path.Combine(tempDirectory, "audio_16k.wav");

        try
        {
            status?.Report("Подготовка аудио (ffmpeg)...");
            progress?.Report(0);
            await ConvertToWavAsync(audioPath, wavPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var durationSeconds = GetWavDurationSeconds(wavPath);

            status?.Report($"Транскрибация (Whisper {model.Id})...");
            progress?.Report(1);

            var stopwatch = Stopwatch.StartNew();
            using var factory = WhisperFactory.FromPath(modelPath);
            using var processor = factory.CreateBuilder()
                .WithLanguage("auto")
                .WithThreads(Math.Clamp(Environment.ProcessorCount, 1, 16))
                .Build();

            var builder = new StringBuilder();
            await using var stream = File.OpenRead(wavPath);

            await foreach (var segment in processor.ProcessAsync(stream, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var text = segment.Text?.Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    if (builder.Length > 0)
                        builder.Append(' ');
                    builder.Append(text);
                }

                if (durationSeconds > 0)
                {
                    var percent = (int)Math.Clamp(
                        segment.End.TotalSeconds / durationSeconds * 100.0, 0, 99);
                    progress?.Report(percent);
                }
            }

            stopwatch.Stop();
            progress?.Report(100);
            return new TranscriptionResult(
                builder.ToString().Trim(),
                TimeSpan.FromSeconds(durationSeconds),
                stopwatch.Elapsed);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDirectory))
                    Directory.Delete(tempDirectory, recursive: true);
            }
            catch
            {
                // не критично
            }
        }
    }

    private static async Task DownloadModelAsync(
        WhisperModelInfo model,
        string modelPath,
        AppSettings settings,
        IProgress<string>? status,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var partPath = modelPath + ".part";
        if (File.Exists(partPath))
            File.Delete(partPath);

        try
        {
            using var httpClient = ProxyHelper.CreateHttpClient(settings, Timeout.InfiniteTimeSpan);
            using var response = await httpClient.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? model.SizeBytes;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);

            long downloaded = 0;
            var lastPercent = -1;
            var lastReportAt = DateTime.MinValue;

            await using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    downloaded += read;

                    var percent = (int)Math.Clamp(downloaded * 100 / totalBytes, 0, 100);
                    var now = DateTime.UtcNow;
                    if (percent != lastPercent && ((now - lastReportAt).TotalMilliseconds >= 200 || percent == 100))
                    {
                        lastPercent = percent;
                        lastReportAt = now;
                        status?.Report(
                            $"Скачивание модели Whisper {model.Id}: {percent}% ({FormatBytes(downloaded)} из {model.SizeDisplay})");
                        progress?.Report(percent);
                    }
                }
            }

            if (File.Exists(modelPath))
                File.Delete(modelPath);
            File.Move(partPath, modelPath);

            status?.Report($"Модель Whisper {model.Id} скачана.");
            progress?.Report(100);
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { /* ignore */ }
            throw;
        }
    }

    private static async Task ConvertToWavAsync(string inputPath, string outputWavPath, CancellationToken cancellationToken)
    {
        var ffmpegPath = FindOnPath("ffmpeg.exe") ?? FindOnPath("ffmpeg");
        if (ffmpegPath == null)
            throw new InvalidOperationException("ffmpeg не найден в PATH. Он нужен для подготовки аудио к транскрибации.");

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
        startInfo.ArgumentList.Add("-ar");
        startInfo.ArgumentList.Add("16000");
        startInfo.ArgumentList.Add("-ac");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("-c:a");
        startInfo.ArgumentList.Add("pcm_s16le");
        startInfo.ArgumentList.Add(outputWavPath);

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
            if (text.Length > 1000)
                text = text[^1000..];
            throw new InvalidOperationException($"ffmpeg не смог подготовить аудио: {text.Trim()}");
        }

        if (!File.Exists(outputWavPath))
            throw new InvalidOperationException("ffmpeg не создал WAV-файл.");
    }

    private static double GetWavDurationSeconds(string wavPath)
    {
        const int wavHeaderSize = 44;
        const int sampleRate = 16000;
        const int channels = 1;
        const int bytesPerSample = 2;

        var length = new FileInfo(wavPath).Length;
        if (length <= wavHeaderSize)
            return 0;

        var dataBytes = length - wavHeaderSize;
        return dataBytes / (double)(sampleRate * channels * bytesPerSample);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} ГБ";
        return $"{bytes / (1024.0 * 1024.0):0} МБ";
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
