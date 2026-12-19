using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Insight.Desktop.Models;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Insight.Desktop.Services;

/// <summary>
/// Подключает MCP-серверы из файла <DataDirectory>\mcp.json (формат как в MCP-конфигах:
/// { "mcpServers": { "name": { "command": "...", "args": [...], "env": {...} } } }
/// или { "mcpServers": { "name": { "url": "http://..." } } }).
/// Инструменты серверов передаются в OpenAI-совместимый API.
/// </summary>
public sealed class McpToolProvider : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly List<McpClient> _clients = new();
    private readonly List<McpClientTool> _tools = new();
    private string? _loadedConfigPath;

    public async Task<McpSession> GetSessionAsync(AppSettings settings, Action<string>? log, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var configPath = Path.Combine(settings.DataDirectory, "mcp.json");
            if (!File.Exists(configPath))
                return McpSession.Empty;

            if (!string.Equals(_loadedConfigPath, configPath, StringComparison.OrdinalIgnoreCase))
            {
                await DisposeConnectionsAsync();
                _loadedConfigPath = configPath;
                await LoadServersAsync(configPath, log, cancellationToken);
            }

            return _tools.Count == 0 ? McpSession.Empty : new McpSession(_tools);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task LoadServersAsync(string configPath, Action<string>? log, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(configPath, cancellationToken));
            if (!document.RootElement.TryGetProperty("mcpServers", out var servers) ||
                servers.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var server in servers.EnumerateObject())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = server.Name;
                var config = server.Value;
                try
                {
                    IClientTransport transport;
                    if (config.TryGetProperty("url", out var urlElement) &&
                        urlElement.ValueKind == JsonValueKind.String &&
                        Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var url))
                    {
                        transport = new HttpClientTransport(new HttpClientTransportOptions
                        {
                            Endpoint = url,
                            Name = name
                        });
                    }
                    else if (config.TryGetProperty("command", out var commandElement) &&
                             commandElement.ValueKind == JsonValueKind.String)
                    {
                        var options = new StdioClientTransportOptions
                        {
                            Name = name,
                            Command = commandElement.GetString() ?? string.Empty,
                            Arguments = ReadStringArray(config, "args"),
                            WorkingDirectory = config.TryGetProperty("cwd", out var cwd) &&
                                               cwd.ValueKind == JsonValueKind.String
                                ? cwd.GetString()
                                : null,
                            InheritEnvironmentVariables = true,
                            StandardErrorLines = line => log?.Invoke($"[MCP {name}] {line}")
                        };

                        if (config.TryGetProperty("env", out var envElement) &&
                            envElement.ValueKind == JsonValueKind.Object)
                        {
                            var env = new Dictionary<string, string?>();
                            foreach (var variable in envElement.EnumerateObject())
                            {
                                if (variable.Value.ValueKind == JsonValueKind.String)
                                    env[variable.Name] = variable.Value.GetString();
                            }
                            if (env.Count > 0)
                                options.EnvironmentVariables = env;
                        }

                        transport = new StdioClientTransport(options);
                    }
                    else
                    {
                        log?.Invoke($"[MCP {name}] пропущен: не указан command или url.");
                        continue;
                    }

                    log?.Invoke($"[MCP] Подключение к серверу «{name}»...");
                    var client = await McpClient.CreateAsync(
                        transport,
                        new McpClientOptions
                        {
                            ClientInfo = new Implementation
                            {
                                Name = "Insight",
                                Version = "1.0.0"
                            }
                        },
                        cancellationToken: cancellationToken);

                    var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
                    _clients.Add(client);
                    _tools.AddRange(tools);
                    log?.Invoke($"[MCP] Сервер «{name}» подключён, инструментов: {tools.Count}.");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[MCP {name}] ошибка подключения: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[MCP] Не удалось прочитать mcp.json: {ex.Message}");
        }
    }

    private static List<string> ReadStringArray(JsonElement config, string propertyName)
    {
        var result = new List<string>();
        if (!config.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                result.Add(item.GetString() ?? string.Empty);
        }

        return result;
    }

    private async Task DisposeConnectionsAsync()
    {
        foreach (var client in _clients)
        {
            try { await client.DisposeAsync(); } catch { /* ignore */ }
        }
        _clients.Clear();
        _tools.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await DisposeConnectionsAsync();
            _loadedConfigPath = null;
        }
        finally
        {
            _lock.Release();
            _lock.Dispose();
        }
    }
}

/// <summary>
/// Сессия с MCP-инструментами для одного запроса/диалога.
/// </summary>
public sealed class McpSession
{
    private static readonly Regex InvalidNameChars = new(@"[^a-zA-Z0-9_-]", RegexOptions.Compiled);

    private readonly Dictionary<string, McpClientTool> _toolsByOpenAiName;

    public static McpSession Empty { get; } = new(new List<McpClientTool>());

    public McpSession(IReadOnlyList<McpClientTool> tools)
    {
        _toolsByOpenAiName = new Dictionary<string, McpClientTool>(StringComparer.Ordinal);
        var usedNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var tool in tools)
        {
            var baseName = InvalidNameChars.Replace(tool.Name ?? "tool", "_");
            if (baseName.Length > 64)
                baseName = baseName[..64];
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "tool";

            var name = baseName;
            var index = 2;
            while (!usedNames.Add(name))
            {
                var suffix = "_" + index++;
                name = baseName.Length + suffix.Length > 64
                    ? baseName[..(64 - suffix.Length)] + suffix
                    : baseName + suffix;
            }

            _toolsByOpenAiName[name] = tool;
            OpenAiNames.Add(name);
        }
    }

    public List<string> OpenAiNames { get; } = new();

    public bool HasTools => _toolsByOpenAiName.Count > 0;

    public IEnumerable<(string OpenAiName, McpClientTool Tool)> Tools
        => _toolsByOpenAiName.Select(pair => (pair.Key, pair.Value));

    public async Task<string> CallToolAsync(string openAiName, string argumentsJson, CancellationToken cancellationToken)
    {
        if (!_toolsByOpenAiName.TryGetValue(openAiName, out var tool))
            return $"Инструмент «{openAiName}» не найден.";

        Dictionary<string, object?>? arguments = null;
        if (!string.IsNullOrWhiteSpace(argumentsJson))
        {
            try
            {
                arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson);
            }
            catch (JsonException)
            {
                arguments = null;
            }
        }

        var result = await tool.CallAsync(
            (IReadOnlyDictionary<string, object?>?)arguments ?? new Dictionary<string, object?>(),
            null,
            null,
            cancellationToken);

        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        if (string.IsNullOrWhiteSpace(text) && result.StructuredContent is { } structured)
            text = structured.ToString();

        return result.IsError == true ? "Ошибка инструмента: " + text : text;
    }
}
