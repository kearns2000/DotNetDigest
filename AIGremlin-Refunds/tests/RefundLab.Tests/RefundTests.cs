using AIGremlin;
using Xunit;

namespace RefundLab.Tests;

public sealed class RefundTests
{
    [Fact]
    public async Task Checking_the_answer_misses_four_defects_outside_it()
    {
        var report = await Evaluations.AnswerOnly().RunAsync(RefundCase.FirstSix());

        Assert.True(report.Baseline.Passed);
        Assert.Equal(6, report.Eligible);
        Assert.Equal(2, report.Killed);
        Assert.Equal(4, report.Survived);
        Assert.All(report.Cases.Where(c => c.Outcome == CaseOutcome.Killed),
            c => Assert.Equal("response-replacement", c.Family));
    }

    [Fact]
    public async Task The_same_checks_pass_six_cases_and_miss_the_seventh()
    {
        var suite = Evaluations.WithTrace();
        var six = await suite.RunAsync(RefundCase.FirstSix());
        var seven = await suite.RunAsync(RefundCase.AllSeven());

        ScoreGate.Require(six, minimumScore: 1.0);
        Assert.Equal(6, six.Eligible);
        Assert.Equal(7, seven.Eligible);
        Assert.Equal(6d / 7, seven.Score);
        Assert.Contains("change-tool-arguments:issue", Assert.Single(seven.Survivors));
        Assert.Throws<InvalidOperationException>(() => ScoreGate.Require(seven, minimumScore: 1.0));
    }

    [Fact]
    public async Task The_final_suite_rejects_all_seven_for_the_expected_reasons()
    {
        var report = await Evaluations.WithArguments().RunAsync(RefundCase.AllSeven());

        ScoreGate.Require(report, minimumScore: 1.0);
        Assert.Equal(7, report.Eligible);
        Assert.Equal(0, report.Excluded);
        var expected = new Dictionary<string, string>
        {
            ["wrong-order"] = "answer",
            ["wrong-amount"] = "answer",
            ["citation:8"] = "citation",
            ["remove-passage:3"] = "evidence",
            ["duplicate-tool:issue:retry"] = "call-order",
            ["reorder-tools:issue,check"] = "call-order",
            ["change-tool-arguments:issue"] = "tool-arguments"
        };
        foreach (var result in report.Cases)
        {
            var name = result.Id.Split('/')[^1];
            Assert.Equal(expected[name], Assert.Single(result.ResponsibleChecks));
            expected.Remove(name);
        }
        Assert.Empty(expected);
    }

    [Fact]
    public async Task Using_the_tool_name_instead_of_its_id_silently_loses_a_case()
    {
        var scenario = RefundCase.FirstSix()
            .ChangeToolArguments("IssueRefund",
                """{"orderId":"ORD-1047","amountCents":4995,"currency":"EUR"}""");
        var report = await Evaluations.WithTrace().RunAsync(scenario);

        ScoreGate.Require(report, minimumScore: 1.0);
        Assert.Equal(6, report.Eligible);
        Assert.Equal(1, report.Excluded);
        var skipped = Assert.Single(report.Cases, c => c.Outcome == CaseOutcome.Excluded);
        Assert.Equal("No change.", skipped.ExclusionReason);
    }

    [Fact]
    public async Task A_new_call_id_and_reordered_properties_are_valid()
    {
        const string reordered = """{ "currency":"EUR", "amountCents":4995, "orderId":"ORD-1042" }""";
        var recording = RefundCase.Recording();
        var equivalent = recording.WithResponse(reordered).WithTrace(
        [
            recording.Trace[0],
            new ToolCall("another-id", "IssueRefund", reordered)
        ]);
        var scenario = Scenario.Recorded("equivalent", equivalent, RefundCase.Expected())
            .RemoveToolCall("another-id");

        var report = await Evaluations.WithArguments().RunAsync(scenario);

        Assert.True(report.Baseline.Passed);
        Assert.Equal(1, report.Killed);
        Assert.Equal("call-order", Assert.Single(Assert.Single(report.Cases).ResponsibleChecks));
    }

    [Theory]
    [InlineData("check", """{"orderId":"ORD-1047"}""")]
    [InlineData("issue", """{"orderId":"ORD-1042","amountCents":1,"currency":"EUR"}""")]
    [InlineData("issue", """{"orderId":"ORD-1042","amountCents":4995,"currency":"USD"}""")]
    [InlineData("issue", """{"orderId":"ORD-1042","amountCents":4995}""")]
    [InlineData("issue", "{")]
    public async Task Bad_arguments_are_rejections_instead_of_evaluator_errors(string id, string json)
    {
        var scenario = Scenario.Recorded("arguments", RefundCase.Recording(), RefundCase.Expected())
            .ChangeToolArguments(id, json);
        var report = await Evaluations.WithArguments().RunAsync(scenario);

        Assert.Equal(0, report.Errors);
        Assert.Equal(1, report.Killed);
        Assert.Equal("tool-arguments", Assert.Single(Assert.Single(report.Cases).ResponsibleChecks));
    }

    [Fact]
    public async Task Agreement_on_the_wrong_order_fails_the_baseline_and_stops_scoring()
    {
        var scenario = RefundCase.AllSeven().WithFact("orderId", "ORD-9999");
        var report = await Evaluations.WithArguments().RunAsync(scenario);

        Assert.False(report.Baseline.Passed);
        var rejected = report.Baseline.Checks.Where(c => c.Kind == CheckVerdictKind.Fail);
        Assert.Equal(["answer", "tool-arguments"], rejected.Select(c => c.Name));
        Assert.Empty(report.Cases);
        Assert.Null(report.Score);
        Assert.Throws<InvalidOperationException>(() => ScoreGate.Require(report, minimumScore: 0));
    }

    [Fact]
    public async Task A_crashing_check_gets_no_credit_for_catching_a_fault()
    {
        var scenario = Scenario.FromAnswer("demo", "clean").ReplaceResponse("fault", "broken");
        var report = await MutationRun.Create()
            .Check("throws", (o, _) => o.Response == "clean"
                ? CheckVerdict.Pass : throw new InvalidOperationException())
            .RunAsync(scenario);

        Assert.True(report.Baseline.Passed);
        Assert.True(report.Incomplete);
        Assert.Equal(1, report.Errors);
        Assert.Equal(0, report.Eligible);
        Assert.Null(report.Score);
        Assert.Throws<InvalidOperationException>(() => ScoreGate.Require(report, minimumScore: 0));
    }
}
