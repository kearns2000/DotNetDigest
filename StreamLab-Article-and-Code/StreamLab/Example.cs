using Microsoft.Extensions.AI;

// For a single, append-only assistant text response. No request in the lab calls a live provider.
public static class Example
{
    public static Task<string> RelayAsync(
        IChatClient client, string question,
        Func<string, CancellationToken, ValueTask> appendText,
        CancellationToken stopToken)
    {
        ChatMessage[] messages = [new(ChatRole.User, question)];
        var updates = client.GetStreamingResponseAsync(
            messages, cancellationToken: stopToken);

        return Readers.DeltaAsync(updates, appendText, stopToken);
    }
}
