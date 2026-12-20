using System.Text.Json.Serialization;

namespace Insight.Desktop.Models;

/// <summary>Сообщение диалога «вопрос-ответ» по транскрипту.</summary>
public sealed class DialogMessage
{
    /// <summary>"user" или "assistant".</summary>
    public string Role { get; set; } = "user";

    public string Content { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public bool IsUser => string.Equals(Role, "user", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsAssistant => !IsUser;

    [JsonIgnore]
    public string DisplayRole => IsUser ? "Вы" : "Insight";
}
