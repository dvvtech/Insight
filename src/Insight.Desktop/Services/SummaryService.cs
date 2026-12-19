using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

/// <summary>
/// Создаёт краткую выжимку транскрипта через OpenAI-совместимый API.
/// Длинные тексты разбиваются на части, каждая суммируется отдельно, затем результаты объединяются.
/// </summary>
public sealed class SummaryService
{
    private const string SystemPrompt =
        "Ты — профессиональный суммаризатор текста. Твоя задача — анализировать транскрипты видео и аудио " +
        "и создавать их краткое содержание. Всегда отвечай на русском языке, независимо от языка исходного текста.";

    private const string SummaryPrompt =
        "Проанализируй транскрипт видео/аудио ниже и выдели самые важные моменты.\n" +
        "Составь краткое содержание, которое передаёт основную суть материала.\n" +
        "Обычно используй 7–9 предложений, но если для сохранения ключевых мыслей требуется больше — увеличь объём.\n" +
        "Не теряй важные факты, аргументы и выводы.\n" +
        "Если материал содержит несколько ключевых идей, отрази каждую из них.\n" +
        "Если есть вывод или итог — обязательно включи его.\n" +
        "Избегай лишних деталей и повторов.\n" +
        "Пиши связно и логично.\n" +
        "Отвечай на русском языке.\n\n" +
        "Вот транскрипт:\n{0}";

    private const string MergePrompt =
        "Ниже приведены краткие содержания частей одного длинного транскрипта видео/аудио.\n" +
        "Объедини их в одну связную краткую выжимку всего материала: убери повторы, сохрани все ключевые мысли, " +
        "факты, аргументы и выводы. Обычно используй 7–12 предложений.\n" +
        "Пиши связно и логично. Отвечай на русском языке.\n\n" +
        "Части:\n{0}";

    private readonly OpenAiChatClient _openAiClient;
    private readonly TextChunker _textChunker = new();

    public SummaryService(OpenAiChatClient openAiClient)
    {
        _openAiClient = openAiClient;
    }

    public async Task<string> SummarizeAsync(
        string transcript,
        AppSettings settings,
        McpToolProvider? mcpProvider = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            throw new InvalidOperationException("Транскрипт пуст — нечего суммировать.");

        var chunks = _textChunker.Chunk(transcript.Trim());

        if (chunks.Count == 1)
        {
            log?.Invoke("Отправка транскрипта в модель для выжимки...");
            return await _openAiClient.ChatAsync(
                settings,
                SystemPrompt,
                new[] { new ChatTurn("user", string.Format(SummaryPrompt, chunks[0])) },
                mcpProvider,
                log,
                cancellationToken);
        }

        var partialSummaries = new List<string>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            log?.Invoke($"Выжимка: часть {i + 1} из {chunks.Count}...");
            var partSummary = await _openAiClient.ChatAsync(
                settings,
                SystemPrompt,
                new[] { new ChatTurn("user", string.Format(SummaryPrompt, chunks[i])) },
                mcpProvider,
                log,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(partSummary))
                partialSummaries.Add(partSummary.Trim());
        }

        log?.Invoke("Объединение частей в итоговую выжимку...");
        return await _openAiClient.ChatAsync(
            settings,
            SystemPrompt,
            new[] { new ChatTurn("user", string.Format(MergePrompt, string.Join("\n\n", partialSummaries))) },
            mcpProvider,
            log,
            cancellationToken);
    }
}
