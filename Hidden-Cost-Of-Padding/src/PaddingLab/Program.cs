using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using PaddingLab;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int rounds = 6;
bool checkOnly = false;
string? textFile = null;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--check": checkOnly = true; break;
        case "--rounds" when i + 1 < args.Length && int.TryParse(args[++i], out rounds) && rounds is >= 1 and <= 100: break;
        case "--file" when i + 1 < args.Length: textFile = args[++i]; break;
        default: Console.Error.WriteLine("Usage: PaddingLab [--check] [--rounds 1..100] [--file path]"); return 2;
    }
}
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
await Assets.PrepareAsync(stop.Token);
var corpus = new Corpus();
var sets = corpus.Generate().ToArray();
using var model = new Encoder();

var firstBatch = sets[0].Rows[..8];
var solo = model.Embed([firstBatch[0]])[0];
var good = model.Embed(firstBatch)[0];
var bad = model.Embed(firstBatch, includePadsInMean: true)[0];
double similarity = Encoder.Cosine(solo, good);
double wrong = Encoder.Cosine(solo, bad);
Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier} CPUs={Environment.ProcessorCount}");
Console.Error.WriteLine($"First query: {Corpus.Question}");
Console.Error.WriteLine($"IDs: {string.Join(" ", firstBatch[0].Tokens)}");
Console.Error.WriteLine($"Cosine vs solo: masked={similarity:F12} unmasked={wrong:F12}");
if (similarity < .99999 || wrong >= .99) throw new InvalidDataException("Pooling control failed.");
if (checkOnly) return 0;

if (textFile != null)
{
    var rows = File.ReadLines(textFile).Where(s => !string.IsNullOrWhiteSpace(s))
        .Take(4097).Select((s, i) => corpus.Encode(i, s)).ToArray();
    if (rows.Length is < 1 or > 4096) throw new ArgumentException("Supply 1..4096 nonblank lines.");
    sets = [("custom", rows)];
}
Console.WriteLine("workload,round,position,policy,rows,batches,real,slots,pads,pad_pct,elapsed_ms,rows_s,real_tokens_s,min_cosine,max_abs_delta");
foreach (var (name, rows) in sets)
{
    // One-row inference is the independent reference, outside the measured interval.
    var expected = new float[rows.Length][];
    foreach (var row in rows)
    {
        stop.Token.ThrowIfCancellationRequested();
        expected[row.Id] = model.Embed([row])[0];
    }
    await Measure(Policy.Fifo, 0, 0);
    await Measure(Policy.Bucketed, 0, 0);
    for (int round = 1; round <= rounds; round++)
    {
        bool fifoFirst = round % 2 == 1;
        await Measure(fifoFirst ? Policy.Fifo : Policy.Bucketed, round, 1);
        await Measure(fifoFirst ? Policy.Bucketed : Policy.Fifo, round, 2);
    }

    async Task Measure(Policy policy, int round, int position)
    {
        int calls = 0;
        long real = 0, slots = 0;
        var actual = new float[rows.Length][];
        long start = Stopwatch.GetTimestamp();
        await Batcher.RunAsync(rows, policy, batch =>
        {
            var vectors = model.Embed(batch);
            calls++;
            slots += batch.Length * batch.Max(r => r.Length);
            for (int i = 0; i < batch.Length; i++)
            {
                int id = batch[i].Id;
                if (actual[id] != null) throw new InvalidDataException($"Duplicate document {id}.");
                actual[id] = vectors[i];
                real += batch[i].Length;
            }
        }, stop.Token);
        double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;

        double min = 1, maxDiff = 0;
        for (int i = 0; i < actual.Length; i++)
        {
            if (actual[i] == null) throw new InvalidDataException($"Missing document {i}.");
            min = Math.Min(min, Encoder.Cosine(expected[i], actual[i]));
            for (int j = 0; j < Encoder.Dim; j++)
                maxDiff = Math.Max(maxDiff, Math.Abs(expected[i][j] - actual[i][j]));
        }
        if (min < .99999) throw new InvalidDataException($"Cosine too low: {min}");
        if (round == 0) return;
        Console.WriteLine($"{name},{round},{position},{policy},{rows.Length},{calls},{real},{slots},{slots - real},{100.0 * (slots - real) / slots:F4},{seconds * 1000:F4},{rows.Length / seconds:F4},{real / seconds:F4},{min:F12},{maxDiff:G7}");
    }
}
return 0;
