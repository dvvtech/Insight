using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

/// <summary>
/// Ответы на вопросы пользователя по ПОЛНОМУ тексту транскрибации.
/// Полный транскрипт всегда передаётся модели в системном промпте.
/// </summary>
public sealed class QuestionAnswerService
{
    private const int MaxHistoryMessages = 24;

    private readonly OpenAiChatClient _openAiClient;

    public QuestionAnswerService(OpenAiChatClient openAiClient)
    {
        _openAiClient = openAiClient;
    }

    public async Task<string> AskAsync(
        string transcript,
        IReadOnlyList<DialogMessage> history,
        AppSettings settings,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            throw new InvalidOperationException("Транскрипт пуст — не по чему отвечать.");

        if (history.Count == 0)
            throw new InvalidOperationException("Вопрос не задан.");

        var systemPrompt =
            "Ты — умный помощник, который отвечает на вопросы пользователя по транскрибации видео или аудио.\n" +
            "Факты, детали и цитаты бери из приведённого ниже полного текста транскрибации. Не выдумывай факты, которых нет в тексте; " +
            "если ответа в тексте нет — прямо скажи об этом.\n" +
            "Если для ответа нужно найти информацию в разных частях текста — просмотри весь текст целиком.\n" +
            "При этом ты можешь высказывать собственное мнение, давать интерпретации и предположения — особенно если пользователь " +
            "спрашивает, что имел в виду автор, почему он так сказал, какой смысл он вкладывал, или просит оценить/проанализировать материал.\n" +
            "В таких случаях явно отделяй то, что прямо сказано в тексте, от своих интерпретаций и мнения (например: «В тексте говорится, что… " +
            "А я думаю / по моей интерпретации…»). Можешь рассуждать, предлагать варианты трактовки и аргументировать их, опираясь на текст.\n" +
            "Можешь цитировать или пересказывать нужные фрагменты.\n" +
            "Отвечай на русском языке, если пользователь не попросил другой язык. Пиши понятно и по делу.\n\n" +
            "ПОЛНЫЙ ТЕКСТ ТРАНСКРИБАЦИИ:\n" +
            transcript;

        // Берём последние сообщения диалога, но полный транскрипт всегда остаётся в системном промпте
        var recent = history.Count > MaxHistoryMessages
            ? history.Skip(history.Count - MaxHistoryMessages).ToList()
            : history.ToList();

        // Диалог должен начинаться с сообщения пользователя
        while (recent.Count > 0 && string.Equals(recent[0].Role, "assistant", StringComparison.OrdinalIgnoreCase))
            recent.RemoveAt(0);

        // Объединяем подряд идущие сообщения одной роли (например, если ответ был удалён)
        var turns = new List<ChatTurn>();
        foreach (var message in recent.Where(m => !string.IsNullOrWhiteSpace(m.Content)))
        {
            var role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";
            if (turns.Count > 0 && turns[^1].Role == role)
                turns[^1] = new ChatTurn(role, turns[^1].Content + "\n\n" + message.Content);
            else
                turns.Add(new ChatTurn(role, message.Content));
        }

        if (turns.Count == 0)
            throw new InvalidOperationException("Вопрос не задан.");

        log?.Invoke("Поиск ответа по полному тексту транскрипции...");
        return await _openAiClient.ChatAsync(settings, systemPrompt, turns, log, cancellationToken);
    }
}
