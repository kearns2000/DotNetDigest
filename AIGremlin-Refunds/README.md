# RefundLab

Companion to **Mutation Testing AI Evals in .NET with AIGremlin** on [DotNetDigest](https://www.dotnetdigest.com).

A customer returns an unopened item after ten days. The agent should request a €49.95 refund on `ORD-1042`. What if the customer sees the correct answer but the refund tool receives `ORD-1047`?

This .NET 10 console project uses [AIGremlin 0.1.0-preview.1](https://www.nuget.org/packages/AIGremlin/0.1.0-preview.1) to test the checks that evaluate an agent. The exchange is synthetic. The tools are recorded data. No model, payment service, credentials or external data files are needed.

## Run the experiment

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Start in the folder containing `RefundLab.slnx`. NuGet needs network access or a populated package cache for the restore.

```bash
dotnet restore RefundLab.slnx --locked-mode -m:1
dotnet test RefundLab.slnx -c Release --no-restore -m:1
dotnet run --project src/RefundLab -c Release --no-build
```

The test command builds both projects. To run just the console app from a fresh checkout, use `dotnet run --project src/RefundLab -c Release`.

| Run and recorded report | What changed | Caught | Missed | Score |
| --- | --- | ---: | ---: | ---: |
| [01-answer](results/01-answer.md) | Compare the three fields in the response with fixed facts | 2/6 | 4 | 33.3% |
| [02-trace](results/02-trace.md) | Also check the citation, evidence and call sequence | 6/6 | 0 | 100% |
| [03-new-case](results/03-new-case.md) | Keep the checks and change the order ID in one more case | 6/7 | 1 | 85.7% |
| [04-arguments](results/04-arguments.md) | Also validate the arguments against the original facts | 7/7 | 0 | 100% |

Runs 1 and 3 intentionally let faults through. The console prints the IDs of those survivors. It returns 0 for the expected demonstration, 1 for a failed gate or unexpected exclusion, and 2 for invalid arguments. The xUnit tests verify the individual outcomes, including the identity of the check responsible for each rejection.

## Inspect the results

Compare [the survivor](results/03-new-case.json) with [the final result](results/04-arguments.json). Search for `change-tool-arguments:issue`. The final report names `tool-arguments` as the check that rejected it.

To generate fresh Markdown and JSON reports in a separate folder after the build, run the following command. This replaces files with matching names in that folder.

```bash
dotnet run --project src/RefundLab -c Release --no-build -- --reports artifacts
```

The checked-in results came from a Release run on Linux x64 using SDK 10.0.405. A score of 100% covers the eligible faults in that run. It gives no estimate of the probability of a real agent making a mistake.

## Follow the code

| File | What to look for |
| --- | --- |
| [RefundCase.cs](src/RefundLab/RefundCase.cs) | The expected facts, correct recording and seven independent changes |
| [Evaluations.cs](src/RefundLab/Evaluations.cs) | Three versions of the suite, strict JSON parsing and record comparisons |
| [Program.cs](src/RefundLab/Program.cs) | The four runs, report export and CI gate |
| [RefundTests.cs](tests/RefundLab.Tests/RefundTests.cs) | The survivor, excluded case, valid alternative JSON, invalid baselines and evaluator errors |

The exact text comparison and fixed call sequence are deliberate rules for this fixture. They make it easy to isolate each fault. Choose the supported evidence and permitted call patterns for your own workflow.

## Try changing one line

In `RefundCase.AllSeven()`, replace the first argument of `ChangeToolArguments` with `"IssueRefund"`. This is the name of the tool. Its call ID is `"issue"`. Run `dotnet run --project src/RefundLab -c Release` again so the edit is compiled.

With this preview, the missing ID leaves the recording unchanged. Run 3 now shows 6/6, one exclusion and a perfect score. The console returns 1 because the lab expects seven eligible cases in its final run. Restore the original ID to get back to green. The test `Using_the_tool_name_instead_of_its_id_silently_loses_a_case` reproduces this independently without editing the source.

To try an additional fault, introduce a new scenario in a test. For instance, change the ID passed to `CheckEligibility` using `ChangeToolArguments("check", ...)`. The existing argument check should reject it. Keep the expected facts independent of the recorded values.

See [AIGremlin on GitHub](https://github.com/kearns2000/AIGremlin) for the library source, pipeline scenarios and the optional Microsoft evaluator adapter.
