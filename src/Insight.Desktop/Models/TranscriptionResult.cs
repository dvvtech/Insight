namespace Insight.Desktop.Models;

public sealed record TranscriptionResult(
    string Text,
    TimeSpan MediaDuration,
    TimeSpan TranscriptionElapsed);
