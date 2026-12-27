using Microsoft.Extensions.AI;
using System.Text;

public static class Checks
{
    public static async Task RunAsync()
    {
        int count = 0;
        void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
            count++;
        }

        Require(Replay.Answer.Length == 8192 && Encoding.UTF8.GetByteCount(Replay.Answer) == 8192, "Fixture");
        var uniform = Replay.Uniform(1024);
        Require(uniform.PrefixPayload == 8396784, "Expected prefix bytes");
        int callbacks = 0, firstComplete = 0, copies = 0;
        await Readers.PreviewAsync(uniform.Stream(Source.Json), 1, snapshot =>
        {
            callbacks++;
            if (!snapshot.Contains("(PR #4810)", StringComparison.Ordinal)) return;
            if (firstComplete == 0) firstComplete = callbacks;
            copies++;
        }, default);
        Require(callbacks == 1024 && firstComplete == 25 && copies == 1000,
            "The complete first bullet appears in exactly 1,000 snapshots");
        var early = Replay.Uneven(true);
        var late = Replay.Uneven(false);
        Require(early.JsonBytes == late.JsonBytes && early.Updates == late.Updates, "Matched input sizes");
        Require(early.PrefixPayload - late.PrefixPayload == 4177936, "Uneven stream difference");

        foreach (Source source in Enum.GetValues<Source>())
        {
            foreach (var replay in new[] { Replay.Uniform(1), uniform, Replay.Uniform(2048), early, late })
            foreach (Policy policy in Enum.GetValues<Policy>())
            {
                string result = await Readers.ReadAsync(policy, replay.Stream(source));
                Require(result == Replay.Answer, $"{source} {policy} count {replay.Updates}");
            }

            var snapshots = new List<string>();
            string final = await Readers.PreviewAsync(early.Stream(source), 32, snapshots.Add, default);
            Require(snapshots.Count == 17 && snapshots[^1] == final && final == Replay.Answer,
                "Flush a partial batch");
            Require(snapshots.All(s => Replay.Answer.StartsWith(s, StringComparison.Ordinal)),
                "All snapshots are prefixes");
            var seen = new StringBuilder();
            var received = await Readers.DeltaAsync(late.Stream(source),
                (delta, ct) => { seen.Append(delta); return ValueTask.CompletedTask; }, default);
            Require(received == seen.ToString() && received == Replay.Answer, "Delta delivery");

            foreach (Policy policy in Enum.GetValues<Policy>())
            {
                using var cancel = new CancellationTokenSource();
                cancel.Cancel();
                bool cancelled = false;
                try { await Readers.ReadAsync(policy, uniform.Stream(source), cancel.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                Require(cancelled, $"Cancellation for {source} {policy}");
            }
        }

        foreach (Policy policy in Enum.GetValues<Policy>())
        {
            Require(await Readers.ReadAsync(policy, TrickyAsync()) == "Déployé 🚀", $"Unicode {policy}");
            await Measurements.ConcurrentAsync(Replay.Uniform(64), policy, 4, 2);
            count++; // ConcurrentAsync checks each completed answer and throws on failure.
        }

        int calls = 0;
        using var cts = new CancellationTokenSource();
        bool stopped = false;
        try
        {
            await Readers.DeltaAsync(uniform.Stream(Source.Json), (text, ct) =>
            {
                if (++calls == 5) cts.Cancel();
                return ValueTask.CompletedTask;
            }, cts.Token);
        }
        catch (OperationCanceledException) { stopped = true; }
        Require(stopped && calls == 5, "Midstream cancellation");

        Console.WriteLine($"{count} checks passed.");
    }


    private static async IAsyncEnumerable<ChatResponseUpdate> TrickyAsync()
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "Déployé ");
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "");
        yield return new ChatResponseUpdate(ChatRole.Assistant, "🚀");
    }
}
