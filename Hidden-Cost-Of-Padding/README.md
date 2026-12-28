# PaddingLab

Companion to **The Hidden Cost of Padding in Local Embedding Generation with .NET**. Compare arrival-order batching with grouping by actual input length. This is a CPU lab using ONNX Runtime, Microsoft.ML.Tokenizers and System.Threading.Channels. No hosted model or account is required.

## Quick start

Use a .NET 10 SDK and a machine supported by the ONNX Runtime CPU package. Tested on Linux x64. Start in the directory containing `PaddingLab.slnx`. NuGet restore needs access to nuget.org or a suitable cache. The unit tests work without downloading the model.

```bash
dotnet restore PaddingLab.slnx --locked-mode -m:1
dotnet test PaddingLab.slnx -c Release --no-restore -m:1
dotnet run --project src/PaddingLab -c Release --no-build -- --check
```

The first console run downloads the [all-MiniLM-L6-v2 model and vocabulary](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2/tree/1110a243fdf4706b3f48f1d95db1a4f5529b4d41) from Hugging Face into `models/` relative to the working directory. Allow roughly 91 MB for the two assets. Subsequent runs reuse verified files. If you have an offline machine, copy the following files from the same revision into this folder. The runner checks SHA-256 on every start. Review the [upstream model card and licence](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2) for the model. The archive contains no weights or third-party binaries.

| Upstream path | Local file | SHA-256 |
| --- | --- | --- |
| `onnx/model.onnx` | `models/model.onnx` | `6fd5d72fe4589f189f8ebc006442dbb529bb7ce38f8082112682524616046452` |
| `vocab.txt` | `models/vocab.txt` | `07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3` |

The control compares a 16-position question with the same row beside a 240-position note. Correct mean pooling produced cosine 1.000000 and deliberately averaging the pads produced 0.556222 on the reference run. The latter is a negative control. The model still receives the correct attention mask. The command exits with an error on unexpected similarity.

## Run the experiment

```bash
dotnet src/PaddingLab/bin/Release/net10.0/PaddingLab.dll --rounds 6 > my-runs.csv
dotnet src/PaddingLab/bin/Release/net10.0/PaddingLab.dll --file sample.txt --rounds 1 > custom.csv
```

Control diagnostics go to standard error. The full command writes 48 data rows and a header. Allow several minutes depending on the machine. The console displays no progress when standard output is redirected. For a quick smoke test, use one round. The sample text file exercises the custom loader. Replace it with 1 to 4,096 non-blank lines of representative text in real arrival order. The loader keeps non-blank lines, truncates content to 254 IDs and adds [CLS] and [SEP]. It retains all input and reference arrays in memory. Prefer small fixtures. No custom text is sent to a model service.

## Navigating the code

| File in `src/PaddingLab` | Responsibility |
| --- | --- |
| `Inputs.cs` | Fetch and verify assets, tokenise, construct four reproducible fixtures |
| `Batcher.cs` | Bounded producer, single reader, FIFO and buckets, optional age-based flush, cancellation |
| `Encoder.cs` | Create masks and tensors, call the ONNX session, mean-pool right-padded states and L2-normalise |
| `Program.cs` | Controls, warm-up, alternative execution order, reference checks and timed CSV export |

`tests/PaddingLab.Tests/BatchTests.cs` covers shape arithmetic, bucket boundaries, a padding regression, order, partial flushes, virtual time, termination, cancellation and producer/consumer failure. Use the console command `--check` for the separate real-model integration check.

## Reading the results

The input IDs are precomputed from synthetic English snippets. The chosen lengths deliberately isolate shape effects. For each workload the lab prepares a solo reference per row and warms both policies. Each timed pass includes producing the rows through a bounded channel, grouping, construction of model inputs, ONNX inference, pooling, normalising and placing each result back by ID. Comparison with the reference is outside the timer. The same session runs both policies with two intra-op threads, sequential graph execution and full optimisations. No artificial pauses or hold timer are used in timed runs. The benchmark models a finite bulk import. The optional time limit in `Batcher.DrainAsync` starts at bucket admission and cannot interrupt synchronous inference.

- `striped` repeats six lengths of 16, one of 64 and one of 240 sixteen times. `ordered` sorts the very same rows by length before timing.
- `uneven` uses seed 1807 and counts 83, 23, 13 and 9 across four bands. `boundary` mixes 128, 129 and 256 to expose an unfavourable cut-off. Each workload has 128 rows.
- `position` is 1 or 2 within a pair. The first policy alternates. `real` includes special tokens, `slots` sums batch size times actual width, `pads` is the difference and `pad_pct` is 100 times the difference divided by slots.
- `elapsed_ms` is per complete workload. `rows_s` and `real_tokens_s` use the same elapsed time. `min_cosine` and `max_abs_delta` cover all rows against their solo references. A missing or duplicate ID or cosine below 0.99999 aborts the run.

`results/runs.csv` contains the full measured run. `results/summary.csv` groups it by workload and policy. Each median is the mean of the third and fourth ordered values among six observations. Divide the two median throughputs to reproduce the ratios. `results/first-pass.csv` is the earlier three-workload run, before the boundary case was added. `results/control.txt` includes the actual token IDs and similarity readings.

Recorded with .NET SDK 10.0.405, runtime 10.0.16, Linux x64, AMD EPYC 9V74, nine logical processors exposed to .NET. Speeds are machine-specific. The shape counts and the direction of the negative control are better smoke tests than wall-clock thresholds.

