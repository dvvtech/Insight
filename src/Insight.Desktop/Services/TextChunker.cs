using System.Text;

namespace Insight.Desktop.Services;

/// <summary>
/// Разбивает длинный текст на части для отправки в модель (адаптировано из LinkSummary).
/// </summary>
public sealed class TextChunker
{
    private const int SingleChunkThreshold = 21_000;
    private const int TargetChunkSize = 15_000;

    public List<string> Chunk(string text)
    {
        if (string.IsNullOrEmpty(text))
            return new List<string> { text ?? string.Empty };

        if (text.Length <= SingleChunkThreshold)
            return new List<string> { text };

        var numChunks = (int)Math.Ceiling((double)text.Length / TargetChunkSize);
        var targetChunkSize = (int)Math.Ceiling((double)text.Length / numChunks);

        var paragraphs = text.Split(new[] { "\n\n" }, StringSplitOptions.None);
        var chunks = new List<string>(numChunks);
        var currentChunk = new StringBuilder();
        var currentLength = 0;

        void Flush()
        {
            if (currentLength > 0)
            {
                chunks.Add(currentChunk.ToString());
                currentChunk.Clear();
                currentLength = 0;
            }
        }

        foreach (var paragraph in paragraphs)
        {
            // Если один абзац сам больше целевого размера — режем его по частям
            if (paragraph.Length > targetChunkSize)
            {
                Flush();
                for (var offset = 0; offset < paragraph.Length; offset += targetChunkSize)
                {
                    var length = Math.Min(targetChunkSize, paragraph.Length - offset);
                    chunks.Add(paragraph.Substring(offset, length));
                }
                continue;
            }

            var newLength = currentLength + (currentLength > 0 ? 2 : 0) + paragraph.Length;
            if (currentLength > 0 && newLength > targetChunkSize && chunks.Count < numChunks - 1)
                Flush();

            if (currentLength > 0)
            {
                currentChunk.Append("\n\n");
                currentLength += 2;
            }

            currentChunk.Append(paragraph);
            currentLength += paragraph.Length;
        }

        Flush();
        return chunks;
    }
}
