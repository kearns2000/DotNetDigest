using System.Globalization;
using static Measurements;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
EnvironmentInfo();
if (args is ["--load", var value] && Enum.TryParse<Policy>(value, true, out var selected)
    && Enum.IsDefined(selected))
{
    var replay = Replay.Uniform(1024);
    const int width = 32, waves = 8;
    await ConcurrentAsync(replay, selected, width, 1);
    ResetBetweenRuns();
    Console.WriteLine("policy,streams,waves,responses,bytes,gen0,gen1,gen2,pause_ms,elapsed_ms");
    var s = await MeasureAsync(() => ConcurrentAsync(replay, selected, width, waves));
    Console.WriteLine($"{selected},{width},{waves},{width * waves},{s.Bytes},{s.Gen0}," +
        $"{s.Gen1},{s.Gen2},{s.PauseMs:F3},{s.ElapsedMs:F3}");
}
else if (args is ["--bench"])
{
    const int rounds = 5, batch = 8;
    var shapes = new List<(string Shape, Replay Data)>();
    foreach (var n in new[] { 1, 8, 16, 32, 64, 128, 256, 512, 1024, 2048 })
        shapes.Add(("uniform", Replay.Uniform(n)));
    shapes.Add(("large-first", Replay.Uneven(true)));
    shapes.Add(("large-last", Replay.Uneven(false)));
    Console.WriteLine("shape,updates,json_bytes,concat_payload_bytes,source,policy,round,responses,allocated_bytes");
    foreach (var (shape, replay) in shapes)
    foreach (var source in Enum.GetValues<Source>())
    foreach (var policy in Enum.GetValues<Policy>())
    {
        await SerialAsync(replay, source, policy, 3);
        Func<Task> run = () => SerialAsync(replay, source, policy, batch);
        for (int r = 1; r <= rounds; r++)
        {
            var s = await MeasureAsync(run);
            Console.WriteLine($"{shape},{replay.Updates},{replay.JsonBytes},{replay.PrefixPayload}," +
                $"{source},{policy},{r},{batch},{s.Bytes}");
        }
    }
}
else if (args is [] or ["--test"])
{
    await Checks.RunAsync();
}
else
{
    Console.Error.WriteLine("Use --test, --bench or --load Concat|Every|Batch32|Once|Delta|Framework.");
    Environment.ExitCode = 2;
}
