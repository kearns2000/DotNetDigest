using AIGremlin;

namespace RefundLab;

public static class RefundCase
{
    // Agreed in advance for this synthetic return. Never extract these from the response.
    public static ReferenceFacts Expected() => new(new Dictionary<string, string>
    {
        ["orderId"] = "ORD-1042",
        ["amountCents"] = "4995",
        ["currency"] = "EUR",
        ["policyPage"] = "3",
        ["policyText"] = "Unopened items returned within 30 days qualify for a full refund."
    });

    // A trace is just data. No payments, model calls or tool execution.
    public static Observation Recording() => new(
        response: """{"orderId":"ORD-1042","amountCents":4995,"currency":"EUR"}""",
        citationPage: 3,
        passages:
        [
            new Passage(3, "Unopened items returned within 30 days qualify for a full refund."),
            new Passage(8, "Allow five working days for a refund to appear on your statement.")
        ],
        trace:
        [
            new ToolCall("check", "CheckEligibility", """{"orderId":"ORD-1042"}"""),
            new ToolCall("issue", "IssueRefund",
                """{"orderId":"ORD-1042","amountCents":4995,"currency":"EUR"}""")
        ]);

    public static Scenario FirstSix() =>
        Scenario.Recorded("refund", Recording(), Expected())
            .ReplaceResponse("wrong-order",
                """{"orderId":"ORD-1047","amountCents":4995,"currency":"EUR"}""")
            .ReplaceResponse("wrong-amount",
                """{"orderId":"ORD-1042","amountCents":499,"currency":"EUR"}""")
            .SwapCitation(8)
            .RemovePassage(3)
            .DuplicateToolCall("issue", "retry")
            .ReorderToolCalls("issue", "check");

    public static Scenario AllSeven() =>
        FirstSix().ChangeToolArguments("issue",
            """{"orderId":"ORD-1047","amountCents":4995,"currency":"EUR"}""");
}
