namespace Insight.Desktop.Models;

public sealed record WhisperModelInfo(
    string Id,
    string DisplayName,
    string FileName,
    long SizeBytes,
    string Url)
{
    public string SizeDisplay
    {
        get
        {
            const double mb = 1024.0 * 1024.0;
            return SizeBytes >= 1000L * 1024 * 1024
                ? $"{SizeBytes / (1024.0 * 1024.0 * 1024.0):0.00} ГБ"
                : $"{SizeBytes / mb:0} МБ";
        }
    }
}

public static class WhisperModelCatalog
{
    private const string BaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    public static readonly IReadOnlyList<WhisperModelInfo> Models = new List<WhisperModelInfo>
    {
        new("tiny", "tiny — ~74 МБ (самая быстрая, низкое качество)", "ggml-tiny.bin", 77_691_713, BaseUrl + "ggml-tiny.bin"),
        new("base", "base — ~141 МБ (быстрая, базовое качество)", "ggml-base.bin", 147_951_465, BaseUrl + "ggml-base.bin"),
        new("small", "small — ~465 МБ (рекомендуется: баланс скорости и качества)", "ggml-small.bin", 487_601_967, BaseUrl + "ggml-small.bin"),
        new("medium", "medium — ~1.43 ГБ (выше качество, медленнее)", "ggml-medium.bin", 1_533_763_059, BaseUrl + "ggml-medium.bin"),
        new("large-v3-turbo", "large-v3-turbo — ~1.51 ГБ (лучшее качество, медленнее)", "ggml-large-v3-turbo.bin", 1_624_555_275, BaseUrl + "ggml-large-v3-turbo.bin")
    };

    public static WhisperModelInfo Get(string? modelId)
    {
        if (!string.IsNullOrWhiteSpace(modelId))
        {
            var found = Models.FirstOrDefault(m =>
                string.Equals(m.Id, modelId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found != null)
                return found;
        }

        return Models.First(m => m.Id == "small");
    }
}
