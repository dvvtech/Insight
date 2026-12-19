using System.ClientModel;
using System.ClientModel.Primitives;
using Insight.Desktop.Models;
using OpenAI;
using OpenAI.Chat;

namespace Insight.Desktop.Services;

/// <summary>
/// Работа с OpenAI-совместимым Chat Completions API через официальную библиотеку OpenAI.
/// Поддерживает MCP-инструменты (ModelContextProtocol) через function calling.
/// </summary>
public sealed class OpenAiChatClient
{
    private const int MaxToolIterations = 8;

    public async Task<string> ChatAsync(
        AppSettings settings,
        string systemPrompt,
        IReadOnlyList<ChatTurn> dialog,
        McpToolProvider? mcpProvider = null,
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

        var mcpSession = mcpProvider != null
            ? await mcpProvider.GetSessionAsync(settings, log, cancellationToken)
            : McpSession.Empty;

        var completionOptions = new ChatCompletionOptions
        {
            Temperature = 0.3f
        };

        if (mcpSession.HasTools)
        {
            foreach (var (openAiName, tool) in mcpSession.Tools)
            {
                var schema = tool.JsonSchema.ValueKind == System.Text.Json.JsonValueKind.Object
                    ? tool.JsonSchema.GetRawText()
                    : "{\"type\":\"object\",\"properties\":{}}";
                var description = string.IsNullOrWhiteSpace(tool.Description) ? openAiName : tool.Description!;

                completionOptions.Tools.Add(ChatTool.CreateFunctionTool(
                    openAiName,
                    description,
                    BinaryData.FromString(schema),
                    false));
            }

            completionOptions.ToolChoice = ChatToolChoice.CreateAutoChoice();
            log?.Invoke($"Доступно MCP-инструментов: {completionOptions.Tools.Count}.");
        }

        for (var iteration = 0; iteration < MaxToolIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ClientResult<ChatCompletion> result = await chatClient.CompleteChatAsync(
                messages, completionOptions, cancellationToken);
            var completion = result.Value;

            if (completion.ToolCalls.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(completion.Refusal))
                    throw new InvalidOperationException(completion.Refusal);

                var text = string.Concat(completion.Content.Select(part => part.Text));
                return text.Trim();
            }

            log?.Invoke($"Модель запросила вызов инструментов: {completion.ToolCalls.Count}.");
            messages.Add(new AssistantChatMessage(completion));

            foreach (var toolCall in completion.ToolCalls)
            {
                cancellationToken.ThrowIfCancellationRequested();
                log?.Invoke($"Вызов MCP-инструмента «{toolCall.FunctionName}»...");

                string toolResult;
                try
                {
                    toolResult = await mcpSession.CallToolAsync(
                        toolCall.FunctionName,
                        toolCall.FunctionArguments?.ToString() ?? "{}",
                        cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    toolResult = "Ошибка выполнения инструмента: " + ex.Message;
                }

                if (string.IsNullOrWhiteSpace(toolResult))
                    toolResult = "(пустой ответ инструмента)";

                messages.Add(new ToolChatMessage(toolCall.Id, toolResult));
            }
        }

        throw new InvalidOperationException("Превышено максимальное количество вызовов MCP-инструментов.");
    }
}
