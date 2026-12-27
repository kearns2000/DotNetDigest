using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;

public enum Policy { Concat, Every, Batch32, Once, Delta, Framework }

public static class Readers
{
    public static Task<string> ReadAsync(Policy policy,
        IAsyncEnumerable<ChatResponseUpdate> stream,
        CancellationToken stopToken = default) => policy switch
    {
        Policy.Concat => ConcatAsync(stream, stopToken),
        Policy.Every => PreviewAsync(stream, 1, Observe, stopToken),
        Policy.Batch32 => PreviewAsync(stream, 32, Observe, stopToken),
        Policy.Once => OnceAsync(stream, stopToken),
        Policy.Delta => DeltaAsync(stream, ObserveAsync, stopToken),
        Policy.Framework => FrameworkAsync(stream, stopToken),
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };

    private static async Task<string> ConcatAsync(
        IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
    {
        string answer = "";
        await foreach (var update in stream.WithCancellation(stopToken))
            answer += update.Text;
        return answer;
    }

    public static async Task<string> PreviewAsync(
        IAsyncEnumerable<ChatResponseUpdate> stream, int interval,
        Action<string> publish, CancellationToken stopToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, 1);
        var buffer = new StringBuilder();
        string latest = "";
        int pending = 0;
        await foreach (var update in stream.WithCancellation(stopToken))
        {
            buffer.Append(update.Text);
            if (++pending != interval) continue;
            latest = buffer.ToString();
            publish(latest);
            pending = 0;
        }
        if (pending > 0)
        {
            latest = buffer.ToString();
            publish(latest);
        }
        return latest;
    }

    private static async Task<string> OnceAsync(
        IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
    {
        var buffer = new StringBuilder();
        await foreach (var update in stream.WithCancellation(stopToken))
            buffer.Append(update.Text);
        return buffer.ToString();
    }

    public static async Task<string> DeltaAsync(
        IAsyncEnumerable<ChatResponseUpdate> stream,
        Func<string, CancellationToken, ValueTask> send,
        CancellationToken stopToken)
    {
        var buffer = new StringBuilder();
        await foreach (var update in stream.WithCancellation(stopToken))
        {
            string delta = update.Text;
            if (string.IsNullOrEmpty(delta)) continue;
            buffer.Append(delta);
            await send(delta, stopToken);
        }
        return buffer.ToString();
    }

    private static ValueTask ObserveAsync(string delta, CancellationToken stopToken)
    {
        Observe(delta);
        return ValueTask.CompletedTask;
    }

    private static async Task<string> FrameworkAsync(
        IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
    {
        var response = await stream.ToChatResponseAsync(stopToken);
        return response.Text;
    }

    // Force the snapshot to escape the loop. No rendering, I/O or history.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Observe(string snapshot) => GC.KeepAlive(snapshot);
}
