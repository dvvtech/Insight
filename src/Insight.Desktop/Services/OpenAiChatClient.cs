using System.ClientModel;
using System.ClientModel.Primitives;
using Insight.Desktop.Models;
using OpenAI;
using OpenAI.Chat;

namespace Insight.Desktop.Services;

/// <summary>
/// Работа с OpenAI-совместимым Chat Completions API через официальную библиотеку OpenAI.
/// </summary>
public sealed class OpenAiChatClient
{
    public async Task<string> ChatAsync(
        AppSettings settings,
        string systemPrompt,
        IReadOnlyList<ChatTurn> dialog,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.OpenAiApiKey))
            throw new InvalidOperationException(
                "Не задан API Key. Откройте «Настройки» и укажите ключ для выбранного API.");

        var baseUrl = string.IsNullOrWhiteSpace(settings.OpenAiBaseUrl)
            ? "https://routerai.ru/api/v1"
            : settings.OpenAiBaseUrl.Trim();
        var model = string.IsNullOrWhiteSpace(settings.OpenAiChatModel)
            ? "deepseek/deepseek-v4-flash-0731"
            : settings.OpenAiChatModel.Trim();

        using var httpClient = ProxyHelper.CreateHttpClient(settings, TimeSpan.FromMinutes(5));
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(baseUrl),
            Transport = new HttpClientPipelineTransport(httpClient),
            NetworkTimeout = TimeSpan.FromMinutes(5)
        };

        var chatClient = new ChatClient(model, new ApiKeyCredential(settings.OpenAiApiKey.Trim()), clientOptions);

        var messages = new List<ChatMessage> { new SystemChatMessage(systemPrompt) };
        foreach (var turn in dialog)
        {
            if (string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                messages.Add(new AssistantChatMessage(turn.Content));
            else
                messages.Add(new UserChatMessage(turn.Content));
        }

        var completionOptions = new ChatCompletionOptions
        {
            Temperature = 0.3f
        };

        log?.Invoke("Отправка запроса в модель...");
        ClientResult<ChatCompletion> result = await chatClient.CompleteChatAsync(
            messages, completionOptions, cancellationToken);
        var completion = result.Value;

        if (!string.IsNullOrWhiteSpace(completion.Refusal))
            throw new InvalidOperationException(completion.Refusal);

        var text = string.Concat(completion.Content.Select(part => part.Text));
        return text.Trim();
    }
}
