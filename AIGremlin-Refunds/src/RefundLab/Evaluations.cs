using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIGremlin;

namespace RefundLab;

public static class Evaluations
{
    public static MutationRun AnswerOnly() =>
        MutationRun.Create()
            .Check("answer", (o, facts) =>
                Verdict(Read<Refund>(o.Response) == ExpectedRefund(facts)));

    public static MutationRun WithTrace() =>
        AnswerOnly()
            .Check("citation", (o, facts) =>
                Verdict(o.CitationPage == PolicyPage(facts)))
            .Check("evidence", (o, facts) =>
                Verdict(o.Passages.Any(p => p.Page == PolicyPage(facts)
                                         && p.Text == facts["policyText"])))
            .Check("call-order", (o, _) =>
                Verdict(o.Trace.Select(c => c.Name)
                    .SequenceEqual(["CheckEligibility", "IssueRefund"])));

    public static MutationRun WithArguments() =>
        WithTrace().Check("tool-arguments", ToolArguments);

    // The call-order check owns presence, order and multiplicity. This one checks values.
    private static CheckVerdict ToolArguments(Observation o, ReferenceFacts facts)
    {
        var expected = ExpectedRefund(facts);
        return Verdict(o.Trace.All(call => call.Name switch
        {
            "CheckEligibility" => Read<Lookup>(call.ArgumentsJson)?.OrderId == expected.OrderId,
            "IssueRefund" => Read<Refund>(call.ArgumentsJson) == expected,
            _ => false
        }));
    }

    private sealed record Lookup(string OrderId);
    private sealed record Refund(string OrderId, int AmountCents, string Currency);

    private static Refund ExpectedRefund(ReferenceFacts facts) =>
        new(facts["orderId"], int.Parse(facts["amountCents"], CultureInfo.InvariantCulture),
            facts["currency"]);

    private static int PolicyPage(ReferenceFacts facts) =>
        int.Parse(facts["policyPage"], CultureInfo.InvariantCulture);

    private static CheckVerdict Verdict(bool ok) =>
        ok ? CheckVerdict.Pass : CheckVerdict.Fail();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static T? Read<T>(string? json) where T : class
    {
        if (json is null) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            // A malformed payload violates this contract. Other errors should surface.
            return null;
        }
    }
}
