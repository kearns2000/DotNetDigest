using System.Diagnostics;
using System.Runtime;

public readonly record struct Sample(
    long Bytes, int Gen0, int Gen1, int Gen2, double PauseMs, double ElapsedMs);

public static class Measurements
{
    public static void EnvironmentInfo() => Console.Error.WriteLine(
        $".NET {Environment.Version} | {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} | " +
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} | " +
        $"GC={(GCSettings.IsServerGC ? "server" : "workstation")} | logical CPUs={Environment.ProcessorCount}");

    public static async Task<Sample> MeasureAsync(Func<Task> batch)
    {
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        long start = Stopwatch.GetTimestamp();
        long before = GC.GetTotalAllocatedBytes(precise: true);
        await batch();
        long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
        var elapsed = Stopwatch.GetElapsedTime(start);
        return new Sample(bytes, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1,
            GC.CollectionCount(2) - g2, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds,
            elapsed.TotalMilliseconds);
    }

    public static async Task SerialAsync(Replay replay, Source source, Policy policy, int count)
    {
        for (int i = 0; i < count; i++)
        {
            string answer = await Readers.ReadAsync(policy, replay.Stream(source));
            if (answer != Replay.Answer) throw new InvalidDataException("Answer changed.");
        }
    }

    public static async Task ConcurrentAsync(Replay replay, Policy policy, int width, int waves)
    {
        for (int wave = 0; wave < waves; wave++)
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Worker()
            {
                await gate.Task;
                var stream = replay.Stream(Source.Json, cooperate: true);
                string answer = await Readers.ReadAsync(policy, stream);
                if (answer != Replay.Answer) throw new InvalidDataException("Answer changed.");
            }
            var workers = new Task[width];
            for (int i = 0; i < width; i++) workers[i] = Worker();
            gate.SetResult();
            await Task.WhenAll(workers);
        }
    }

    public static void ResetBetweenRuns()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
