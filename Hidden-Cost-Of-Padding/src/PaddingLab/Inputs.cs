using System.Security.Cryptography;
using Microsoft.ML.Tokenizers;

namespace PaddingLab;

public sealed record Row(int Id, long[] Tokens)
{
    public int Length => Tokens.Length;
}

public static class Assets
{
    const string Root = "https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2/resolve/"
                      + "1110a243fdf4706b3f48f1d95db1a4f5529b4d41/";
    public const string Model = "models/model.onnx";
    public const string Vocab = "models/vocab.txt";

    public static async Task PrepareAsync(CancellationToken ct)
    {
        Directory.CreateDirectory("models");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        await Fetch("vocab.txt", Vocab, "07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3");
        await Fetch("onnx/model.onnx", Model, "6fd5d72fe4589f189f8ebc006442dbb529bb7ce38f8082112682524616046452");

        async Task Fetch(string remote, string path, string expected)
        {
            if (File.Exists(path)) { Verify(path); return; }
            Console.Error.WriteLine($"Downloading {remote}");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                await using (var file = File.Create(temp))
                {
                    // GetAsync with a bounded timeout includes the response body.
                    using var res = await http.GetAsync(Root + remote, ct);
                    res.EnsureSuccessStatusCode();
                    await res.Content.CopyToAsync(file, ct);
                }
                Verify(temp);
                File.Move(temp, path);
            }
            finally { File.Delete(temp); }

            void Verify(string file)
            {
                using var input = File.OpenRead(file);
                if (Convert.ToHexStringLower(SHA256.HashData(input)) != expected)
                    throw new InvalidDataException($"Unexpected SHA-256 for {file}. Check the file before retrying.");
            }
        }
    }
}

public sealed class Corpus
{
    private readonly BertTokenizer tokenizer = BertTokenizer.Create(Assets.Vocab, new BertOptions
    {
        LowerCaseBeforeTokenization = true
    });

    public Row Encode(int id, string text, int limit = 256)
    {
        if (limit is < 2 or > 256) throw new ArgumentOutOfRangeException(nameof(limit));
        if (tokenizer.PaddingTokenId != 0) throw new InvalidDataException("This lab expects [PAD] = 0.");
        var ids = tokenizer.EncodeToIds(text, addSpecialTokens: false,
            considerPreTokenization: true, considerNormalization: true);
        return new Row(id, [tokenizer.ClassificationTokenId,
            .. ids.Take(limit - 2).Select(x => (long)x), tokenizer.SeparatorTokenId]);
    }

    public const string Question = "Can I change my delivery address after the order has left the warehouse?";
    const string Note = " The customer contacted the delivery team about the parcel. The tracking page still shows the old address."
                      + " Please check the latest scan and call the driver before the next delivery attempt."
                      + " The order was placed on Monday and the warehouse printed the label on Tuesday."
                      + " The customer can collect from the local shop if a new label cannot be issued.";

    Row Make(int id, int length)
    {
        var row = id == 0 && length == 16 ? Encode(0, Question)
            : Encode(id, $"Ticket {id}. " + string.Concat(Enumerable.Repeat(Note, 6)), length);
        if (row.Length != length) throw new InvalidDataException($"Unexpected token count for {id}");
        return row;
    }

    public IEnumerable<(string Name, Row[] Rows)> Generate()
    {
        // The first two cases share the very same token arrays, just permuted.
        int[] pattern = [16, 16, 16, 16, 16, 16, 64, 240];
        var striped = Enumerable.Range(0, 128).Select(i => Make(i, pattern[i % 8])).ToArray();
        yield return ("striped", striped);
        yield return ("ordered", striped.OrderBy(r => r.Length).ToArray());

        // Uneven counts force partial batches at end of input.
        var random = new Random(1807);
        var lengths = Enumerable.Range(0, 128).Select(i => i switch
        {
            < 83 => random.Next(12, 33),
            < 106 => random.Next(33, 65),
            < 119 => random.Next(65, 129),
            _ => random.Next(129, 257)
        }).ToArray();
        random.Shuffle(lengths);
        yield return ("uneven", lengths.Select((length, i) => Make(i, length)).ToArray());

        // The 128s sit just across a bucket boundary from the 129s.
        // Pulling them out of FIFO groups 129s with 256s instead.
        int[] edge = [129, 129, 129, 129, 129, 129, 129, 128,
                      256, 256, 256, 256, 256, 256, 256, 128];
        yield return ("boundary", Enumerable.Range(0, 128).Select(i => Make(i, edge[i % 16])).ToArray());
    }
}
