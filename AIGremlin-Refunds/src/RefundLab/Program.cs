using AIGremlin;
using RefundLab;

if (args is ["--help" or "-h"])
{
    Console.WriteLine("Usage: RefundLab [--reports DIRECTORY]");
    return 0;
}
if (args is not ([] or ["--reports", _]))
{
    Console.Error.WriteLine("Usage: RefundLab [--reports DIRECTORY]");
    return 2;
}

var runs = new (string Name, MutationReport Report)[]
{
    ("01-answer", await Evaluations.AnswerOnly().RunAsync(RefundCase.FirstSix())),
    ("02-trace", await Evaluations.WithTrace().RunAsync(RefundCase.FirstSix())),
    ("03-new-case", await Evaluations.WithTrace().RunAsync(RefundCase.AllSeven())),
    ("04-arguments", await Evaluations.WithArguments().RunAsync(RefundCase.AllSeven()))
};

foreach (var (name, report) in runs)
{
    Console.WriteLine($"{name,-14} {report.Killed}/{report.Eligible}  {report.FormatScorePercent()}");
    foreach (var survivor in report.Survivors)
        Console.WriteLine($"  Survived  {survivor}");

    if (!report.Baseline.Passed)
        Console.Error.WriteLine(report.Baseline.FailureReason);
    if (report.Incomplete || report.Excluded != 0)
        Console.Error.WriteLine($"  Errors {report.Errors}, inconclusive {report.Inconclusive}, excluded {report.Excluded}");

    if (args is ["--reports", var directory])
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, name + ".md"), report.ToMarkdown());
        await File.WriteAllTextAsync(Path.Combine(directory, name + ".json"), report.ToJson());
    }
}

// Survivors are intentional in stages 1 and 3. Only the final suite must catch every case.
try
{
    foreach (var (_, report) in runs)
        ScoreGate.Require(report, minimumScore: 0);
    var final = runs[^1].Report;
    ScoreGate.Require(final, minimumScore: 1.0);
    if (final.Eligible != 7 || runs.Any(r => r.Report.Excluded != 0))
        throw new InvalidOperationException("Expected all seven final cases and no exclusions.");
    return 0;
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
