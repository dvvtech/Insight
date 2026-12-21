using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

/// <summary>
/// Хранилище бесед в <DataDirectory>\conversations\{Id}\.
/// </summary>
public sealed class ConversationStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly string _conversationsRoot;

    public ConversationStore(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        _conversationsRoot = Path.Combine(DataDirectory, "conversations");
        Directory.CreateDirectory(_conversationsRoot);
    }

    public string DataDirectory { get; }
    public string ConversationsRoot => _conversationsRoot;

    public string GetConversationDirectory(string conversationId)
        => Path.Combine(_conversationsRoot, conversationId);

    public List<Conversation> LoadAll()
    {
        var result = new List<Conversation>();
        if (!Directory.Exists(_conversationsRoot))
            return result;

        foreach (var dir in Directory.GetDirectories(_conversationsRoot))
        {
            var metadataPath = Path.Combine(dir, "conversation.json");
            if (!File.Exists(metadataPath))
                continue;

            try
            {
                var json = File.ReadAllText(metadataPath);
                var conversation = JsonSerializer.Deserialize<Conversation>(json, JsonOptions);
                if (conversation == null)
                    continue;

                conversation.ConversationDirectory = dir;

                // Если приложение было закрыто во время процесса — помечаем как ошибку
                if (conversation.Status is ConversationStatus.Downloading
                    or ConversationStatus.Transcribing
                    or ConversationStatus.Summarizing)
                {
                    conversation.Status = ConversationStatus.Error;
                    conversation.StatusMessage = "Процесс был прерван (приложение закрыто)";
                    conversation.ErrorMessage = conversation.StatusMessage;
                    Save(conversation);
                }

                result.Add(conversation);
            }
            catch
            {
                // Повреждённый файл метаданных пропускаем
            }
        }

        return result.OrderByDescending(c => c.CreatedAt).ToList();
    }

    public Conversation Create(string url)
        => Create(url, ConversationSourceType.Url);

    public Conversation Create(string source, ConversationSourceType sourceType)
    {
        var title = sourceType == ConversationSourceType.LocalFile
            ? Path.GetFileNameWithoutExtension(source)
            : source;

        var conversation = new Conversation
        {
            Id = Guid.NewGuid().ToString(),
            Url = source,
            SourceType = sourceType,
            Title = string.IsNullOrWhiteSpace(title) ? source : title,
            CreatedAt = DateTime.UtcNow,
            Status = ConversationStatus.New
        };
        conversation.ConversationDirectory = GetConversationDirectory(conversation.Id);
        Directory.CreateDirectory(conversation.ConversationDirectory);
        Save(conversation);
        return conversation;
    }

    public void Save(Conversation conversation)
    {
        lock (_sync)
        {
            var dir = string.IsNullOrEmpty(conversation.ConversationDirectory)
                ? GetConversationDirectory(conversation.Id)
                : conversation.ConversationDirectory;
            Directory.CreateDirectory(dir);
            conversation.ConversationDirectory = dir;

            var metadataPath = Path.Combine(dir, "conversation.json");
            var json = JsonSerializer.Serialize(conversation, JsonOptions);
            File.WriteAllText(metadataPath, json);
        }
    }

    public void Delete(Conversation conversation)
    {
        lock (_sync)
        {
            var dir = string.IsNullOrEmpty(conversation.ConversationDirectory)
                ? GetConversationDirectory(conversation.Id)
                : conversation.ConversationDirectory;
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
