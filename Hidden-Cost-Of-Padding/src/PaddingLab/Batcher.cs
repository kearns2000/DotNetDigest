using System.Threading.Channels;

namespace PaddingLab;

public enum Policy { Fifo, Bucketed }

public static class Batcher
{
    public const int BatchSize = 8;
    public const int Capacity = 32;

    public static int Bucket(int length) => length switch
    {
        < 1 or > 256 => throw new ArgumentOutOfRangeException(nameof(length)),
        <= 32 => 0,
        <= 64 => 1,
        <= 128 => 2,
        _ => 3
    };

    // Finite bulk import. Start the producer first; no artificial pauses.
    public static async Task RunAsync(IEnumerable<Row> input, Policy policy,
        Action<Row[]> dispatch, CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<Row>(new BoundedChannelOptions(Capacity)
        {
            SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.Wait
        });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var producer = FeedAsync();
        try
        {
            await DrainAsync(channel.Reader, policy, dispatch, ct: ct);
        }
        finally
        {
            // If dispatch fails, a writer blocked on a full channel must be released.
            await stop.CancelAsync();
            await producer;
        }

        async Task FeedAsync()
        {
            try
            {
                foreach (var row in input)
                    await channel.Writer.WriteAsync(row, stop.Token);
                channel.Writer.TryComplete();
            }
            catch (Exception ex) { channel.Writer.TryComplete(ex); }
        }
    }

    // One consumer owns all lists. maxHold measures age after admission to a list.
    public static async Task DrainAsync(ChannelReader<Row> reader, Policy policy,
        Action<Row[]> dispatch, TimeSpan? maxHold = null, TimeProvider? clock = null,
        CancellationToken ct = default)
    {
        if (maxHold is { } hold && (hold <= TimeSpan.Zero || hold > TimeSpan.FromDays(1)))
            throw new ArgumentOutOfRangeException(nameof(maxHold));
        clock ??= TimeProvider.System;
        int count = policy == Policy.Fifo ? 1 : 4;
        var pending = Enumerable.Range(0, count).Select(_ => new List<Row>(BatchSize)).ToArray();
        var opened = new long[count];

        void Flush(int k)
        {
            ct.ThrowIfCancellationRequested();
            if (pending[k].Count == 0) return;
            Row[] batch = pending[k].ToArray();
            pending[k].Clear();
            dispatch(batch);
        }

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan? wait = null;
            if (maxHold is { } limit)
            {
                int oldest = -1;
                for (int i = 0; i < count; i++)
                    if (pending[i].Count != 0 && (oldest < 0 || opened[i] < opened[oldest]))
                        oldest = i;
                if (oldest >= 0)
                {
                    wait = limit - clock.GetElapsedTime(opened[oldest]);
                    if (wait <= TimeSpan.Zero) { Flush(oldest); continue; }
                }
            }

            if (reader.TryRead(out var row))
            {
                int k = policy == Policy.Fifo ? 0 : Bucket(row.Length);
                if (pending[k].Count == 0 && maxHold.HasValue) opened[k] = clock.GetTimestamp();
                pending[k].Add(row);
                if (pending[k].Count == BatchSize) Flush(k);
                continue;
            }

            if (wait is null)
            {
                if (!await reader.WaitToReadAsync(ct)) break;
                continue;
            }

            // A quiet stream must wake up even if the next item never arrives.
            using var timeout = new CancellationTokenSource(wait.Value, clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            try
            {
                if (!await reader.WaitToReadAsync(linked.Token)) break;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // Recheck the oldest bucket on the next iteration.
            }
        }
        for (int k = 0; k < count; k++) Flush(k);
    }
}
