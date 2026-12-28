using Microsoft.ML.OnnxRuntime;

namespace PaddingLab;

public sealed record Inputs(long[] Ids, long[] Mask, long[] Types, int Width)
{
    public static Inputs Pack(Row[] batch)
    {
        if (batch.Length == 0 || batch.Any(r => r.Length is < 1 or > 256))
            throw new ArgumentException("Expected 1 to 256 tokens per row.");
        int width = batch.Max(r => r.Length);
        int size = checked(width * batch.Length);
        var ids = new long[size];  // [PAD] is zero in this vocabulary
        var mask = new long[size];
        for (int i = 0; i < batch.Length; i++)
        {
            int offset = i * width;
            batch[i].Tokens.CopyTo(ids, offset);
            mask.AsSpan(offset, batch[i].Length).Fill(1);
        }
        return new Inputs(ids, mask, new long[size], width);
    }
}

public sealed class Encoder : IDisposable
{
    public const int Dim = 384;
    private readonly InferenceSession session;
    private readonly RunOptions run = new();
    public Encoder()
    {
        using var settings = new SessionOptions
        {
            IntraOpNumThreads = 2,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        session = new InferenceSession(Assets.Model, settings);
        if (!session.OutputMetadata.ContainsKey("last_hidden_state"))
            throw new InvalidDataException("Expected token-level model output.");
    }

    public float[][] Embed(Row[] batch, bool includePadsInMean = false)
    {
        var input = Inputs.Pack(batch);
        long[] shape = [batch.Length, input.Width];
        using var ids = OrtValue.CreateTensorValueFromMemory(input.Ids, shape);
        using var mask = OrtValue.CreateTensorValueFromMemory(input.Mask, shape);
        using var types = OrtValue.CreateTensorValueFromMemory(input.Types, shape);
        var values = new Dictionary<string, OrtValue>
        {
            ["input_ids"] = ids,
            ["attention_mask"] = mask,
            ["token_type_ids"] = types
        };
        using var output = session.Run(run, values, ["last_hidden_state"]);
        var states = output[0].GetTensorDataAsSpan<float>();
        if (states.Length != batch.Length * input.Width * Dim)
            throw new InvalidDataException("Unexpected hidden state shape.");
        var vectors = new float[batch.Length][];
        for (int i = 0; i < batch.Length; i++)
        {
            var row = states.Slice(i * input.Width * Dim, input.Width * Dim);
            // The deliberately wrong option is used only for the negative control.
            int used = includePadsInMean ? input.Width : batch[i].Length;
            vectors[i] = Pool(row, used);
        }
        return vectors;
    }

    public static float[] Pool(ReadOnlySpan<float> row, int used)
    {
        if (used < 1 || used > row.Length / Dim) throw new ArgumentOutOfRangeException(nameof(used));
        var mean = new float[Dim];
        for (int t = 0; t < used; t++)
            for (int j = 0; j < Dim; j++)
                mean[j] += row[t * Dim + j];

        double sumSquares = 0;
        for (int j = 0; j < Dim; j++)
        {
            mean[j] /= used;
            sumSquares += (double)mean[j] * mean[j];
        }
        double norm = Math.Sqrt(sumSquares);
        if (norm == 0 || !double.IsFinite(norm)) throw new ArithmeticException("Invalid embedding.");
        for (int j = 0; j < Dim; j++) mean[j] = (float)(mean[j] / norm);
        return mean;
    }

    public static double Cosine(float[] a, float[] b)
    {
        double dot = 0, aa = 0, bb = 0;
        if (a.Length != Dim || b.Length != Dim) throw new ArgumentException("Wrong dimension.");
        for (int i = 0; i < Dim; i++)
        {
            dot += (double)a[i] * b[i];
            aa += (double)a[i] * a[i];
            bb += (double)b[i] * b[i];
        }
        double c = dot / Math.Sqrt(aa * bb);
        if (!double.IsFinite(c)) throw new ArithmeticException("Invalid cosine.");
        return Math.Clamp(c, -1, 1);
    }

    public void Dispose() { run.Dispose(); session.Dispose(); }
}
