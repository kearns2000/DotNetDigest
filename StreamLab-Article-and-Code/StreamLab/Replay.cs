using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

public enum Source { Ready, Json }
public sealed record Frame(string Text);

public sealed class Replay
{
    public const int Length = 8192;
    public static readonly string Answer = ReleaseNotes.Create(Length);
    private readonly ChatResponseUpdate[] ready;
    private readonly byte[] json;

    public int Updates => ready.Length;
    public int JsonBytes => json.Length;
    public long PrefixPayload { get; }

    public Replay(IEnumerable<int> lengths)
    {
        var frames = new List<Frame>();
        int offset = 0;
        foreach (int length in lengths)
        {
            if (length <= 0 || length > Answer.Length - offset)
                throw new ArgumentOutOfRangeException(nameof(lengths));
            frames.Add(new Frame(Answer.Substring(offset, length)));
            if (offset > 0) PrefixPayload += 2L * (offset + length);
            offset += length;
        }
        if (offset != Answer.Length) throw new ArgumentException("Incomplete answer.");
        ready = frames.Select(f => new ChatResponseUpdate(ChatRole.Assistant, f.Text)).ToArray();
        json = JsonSerializer.SerializeToUtf8Bytes(frames);
    }

    public static Replay Uniform(int count) =>
        count > 0 && Length % count == 0
            ? new Replay(Enumerable.Repeat(Length / count, count))
            : throw new ArgumentOutOfRangeException(nameof(count));

    public static Replay Uneven(bool largeFirst)
    {
        var small = Enumerable.Repeat(8, 512);
        return new Replay(largeFirst ? small.Prepend(4096) : small.Append(4096));
    }

    // One source reuses text-only updates. The other constructs them from UTF-8.
    public async IAsyncEnumerable<ChatResponseUpdate> Stream(
        Source source, bool cooperate = false,
        [EnumeratorCancellation] CancellationToken stopToken = default)
    {
        stopToken.ThrowIfCancellationRequested();
        int i = 0;
        if (source == Source.Ready)
        {
            foreach (var update in ready)
            {
                if (cooperate && ++i % 32 == 0) await Task.Yield();
                stopToken.ThrowIfCancellationRequested();
                yield return update;
            }
            yield break;
        }

        using var input = new MemoryStream(json, writable: false);
        await foreach (var frame in JsonSerializer.DeserializeAsyncEnumerable<Frame>(
            input, cancellationToken: stopToken))
        {
            if (cooperate && ++i % 32 == 0) await Task.Yield();
            stopToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant,
                frame?.Text ?? throw new InvalidDataException("Missing text."));
        }
    }
}
