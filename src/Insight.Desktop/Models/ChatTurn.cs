namespace Insight.Desktop.Models;

/// <summary>Одно сообщение диалога: Role = "user" или "assistant".</summary>
public sealed record ChatTurn(string Role, string Content);
