# How Much Garbage Does a Single AI Response Generate in .NET?

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![GitHub](https://img.shields.io/badge/GitHub-kearns2000%2FDotNetDigest-181717)](https://github.com/kearns2000/DotNetDigest)

Start with the HTML file for the interactive article. The Markdown file uses the illustrations in `diagrams/`. Each has a PNG and an editable SVG. Keep that folder next to the Markdown file. The diagrams and tables reproduce the supplied measurements.

## Run the experiment

Install the .NET 10 SDK. The first restore needs NuGet. There are no API keys or web requests in the replay. Run from the directory containing this README.

```bash
dotnet restore StreamLab/StreamLab.csproj --locked-mode
dotnet build StreamLab/StreamLab.csproj -c Release --no-restore
export DOTNET_TieredCompilation=0
dotnet StreamLab/bin/Release/net10.0/StreamLab.dll --test
dotnet StreamLab/bin/Release/net10.0/StreamLab.dll --bench > my-serial.csv
dotnet StreamLab/bin/Release/net10.0/StreamLab.dll --load Every
dotnet StreamLab/bin/Release/net10.0/StreamLab.dll --load Delta
```

In PowerShell use `$env:DOTNET_TieredCompilation = "0"` in place of the export line. The lab writes environment information to standard error so that standard output can be captured as CSV.

The test command checks the 1,000 appearances of the first PR reference in complete snapshots, output equality, the arithmetic for prefix sizes, cancellation, Unicode, incomplete snapshot batches and concurrent consumption. It should finish with 96 checks. The measured byte counts can vary with platform, runtime, warm-up, working set and GC configuration.

## Read the source

| File | Purpose |
|:---|:---|
| [ReleaseNotes.cs](StreamLab/ReleaseNotes.cs) | Generates a fixed 8,192-character Markdown draft from synthetic build dashboard changes. |
| [Replay.cs](StreamLab/Replay.cs) | Splits the draft into different update sizes and produces the in-memory JSON array. |
| [Readers.cs](StreamLab/Readers.cs) | Implements six strategies. The callbacks observe strings without keeping or transmitting them. |
| [Example.cs](StreamLab/Example.cs) | Shows where to supply a real IChatClient for a text-only application. The benchmark never calls this method. |
| [Measurements.cs](StreamLab/Measurements.cs) | Takes process-wide snapshots and orchestrates the batches. |
| [Program.cs](StreamLab/Program.cs) | Defines the warm-up and measurement loops. |
| [Checks.cs](StreamLab/Checks.cs) | Runs the executable checks without a separate test framework. |

## Reproduce the tables

The article uses .NET SDK 10.0.405, .NET 10.0.16 on Debian 13 x64, workstation GC, nine reported logical processors, tiered compilation disabled and Microsoft.Extensions.AI.Abstractions 10.10.0. Run in an otherwise quiet process. Ready inputs reuse updates. JSON inputs construct them from UTF-8 bytes. No live model, HTTP, rendering or network backpressure is measured.

* [serial.csv](serial.csv) contains five batches of eight responses per configuration after three warm-ups. Each row gives the total allocation for that batch. The output length and decoded content are held constant in all 144 configurations.
* [medians.csv](medians.csv) reports the median, minimum and maximum of the five per-response values for each configuration. The prefix payload is a calculation of the character bytes created by the concatenation loop, excluding object overhead.
* [runs/summary.csv](runs/summary.csv) summarises 30 fresh processes. Each raw CSV in that folder has one measured batch of eight waves of 32 workers. A warm-up wave and forced collections happen before the counters start. Each strategy runs five times, with the run order rotated. Columns are summarised independently. Do not add the generation counts or interpret the pause total as request latency.

To recalculate from your own data, optionally use Bash and Python 3. No third-party Python packages are needed.

```bash
python3 summarise.py my-serial.csv my-medians.csv
bash load.sh my-runs
python3 load_summary.py my-runs
```

Calling `--load` manually accepts Concat, Every, Batch32, Once, Delta or Framework. The concurrent workload is intentionally CPU intensive. A wave starts all workers behind a common signal, then yields once per 32 updates to permit interleaving. The operating system and runtime determine how much work overlaps.
