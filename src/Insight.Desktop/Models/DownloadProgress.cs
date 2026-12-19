namespace Insight.Desktop.Models;

public sealed record DownloadProgress(int Percent, string Message, string? LogLine = null);
