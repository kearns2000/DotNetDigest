# How Much Garbage Does a Single AI Response Generate in .NET?

I know exactly what comment I’d have left on this pull request.

> Could we use a `StringBuilder` here?

Having run the code, I’d change the question.

Imagine a build dashboard with a **Draft release notes** button. Click it and an AI assistant goes through the merged pull requests, groups the changes by component and writes a draft. I want to start reading the first few changes while it’s still working through the rest. When it finishes, I want the complete Markdown saved against the build.

If I only had to save the finished draft, I could start with a loop like this.

```csharp
private static async Task<string> ConcatAsync(
    IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
{
    string answer = "";
    await foreach (var update in stream.WithCancellation(stopToken))
        answer += update.Text;
    return answer;
}
```

That `+=` is the line I’d have picked out in review. Now let’s take my advice, add the live preview and give the user something to read.

```csharp
var buffer = new StringBuilder();
string draft = "";

await foreach (var update in stream.WithCancellation(stopToken))
{
    buffer.Append(update.Text);
    draft = buffer.ToString();
    publish(draft);
}

return draft;
```

I replayed the same 8 KiB of release notes through both approaches. Reading the JSON and assembling the draft with `+=` allocated **8.46 MiB** of managed memory. The version with the builder and the preview allocated **8.48 MiB**.

There’s an obvious objection. I’ve asked the second version to do an extra job. That’s exactly the job I wanted to price. How much does it cost to let somebody read the first bullet point before the last one arrives?

## What counts as one response?

I wanted to be able to change a line of C#, run the test again and know I’d received exactly the same answer. Calling a hosted model every time would complicate that comparison. Even if I got the same wording back, I’d still need to check where each update started and finished.

The sample project generates a set of fictional release notes in `ReleaseNotes.cs`. Here’s the first entry.

> **Build history**  
> The branch selector remembers your last choice when you return from a pull request. Select All branches to clear a saved filter. (PR #4810)

I generate the text once, take the first 8,192 characters and split that same string into different sequences of updates. I use ASCII for the measured runs so that 8,192 characters occupy exactly 8,192 UTF-8 bytes. The UTF-16 character data in the resulting .NET string occupies 16,384 bytes, before object overhead. The JSON input is larger again because it carries a separate object for each update.

Those are three different sizes before the application has done any work assembling the response.

There’s another distinction worth making early. An [`IChatClient`](https://learn.microsoft.com/en-us/dotnet/ai/ichatclient) can give you an `IAsyncEnumerable<ChatResponseUpdate>`. An update is whatever the client has made available at that point. A provider might deliver a few characters, several words or information about a tool call. Counting iterations of `await foreach` won’t give you the provider’s billable token count.

The replay behind that 8.46 MiB figure uses 1,024 text updates of eight characters each. I chose those sizes. I haven’t taken a trace from a particular provider and assumed every other deployment behaves the same way.

## I wanted two measurements

If I start the stopwatch after the SDK has created all the update objects, I can make the cost of streaming look fairly small. If I start with JSON and then attribute every allocation to `StringBuilder`, I can make it look fairly expensive.

I built two ways of replaying the answer so I could see where the difference came from.

![The prepared source replays existing updates. The JSON source also parses frames and creates new updates. Both pass through the same consumer and equality check.](diagrams/01-measurement.png)

**Ready** starts with an array of `ChatResponseUpdate` instances that I created before measuring anything. I reuse them as read-only inputs. The measured work still includes the async iterator, the consumer and the result it produces.

**JSON** starts with an existing UTF-8 byte array. Each response opens a `MemoryStream` over those bytes, reads a JSON array incrementally and creates a new update for every frame. This is the part of the iterator that handles that path.

```csharp
using var input = new MemoryStream(json, writable: false);
await foreach (var frame in JsonSerializer.DeserializeAsyncEnumerable<Frame>(
    input, cancellationToken: stopToken))
{
    if (cooperate && ++i % 32 == 0) await Task.Yield();
    stopToken.ThrowIfCancellationRequested();
    yield return new ChatResponseUpdate(ChatRole.Assistant,
        frame?.Text ?? throw new InvalidDataException("Missing text."));
}
```

A `Frame` is just `public sealed record Frame(string Text)`. I’m using [`JsonSerializer.DeserializeAsyncEnumerable`](https://learn.microsoft.com/en-us/dotnet/api/system.text.json.jsonserializer.deserializeasyncenumerable?view=net-10.0) so that I can consume the array as it’s read.

The JSON is deliberately much simpler than a provider’s protocol. There’s no HTTP connection, TLS, server-sent event parser, model inference, browser or SignalR hub in this test. The bytes are already in memory and serialising the fixture happens before measurement. I’ll come back to that `cooperate` flag when I run several streams together.

For the chat types I used [Microsoft.Extensions.AI.Abstractions 10.10.0](https://www.nuget.org/packages/Microsoft.Extensions.AI.Abstractions/10.10.0). The project runs on .NET 10 without an API key.

## Where the 8 MiB came from

Take four updates of eight characters each. After each iteration the application has a string containing 8, 16, 24 and finally 32 characters.

The first append is a handy little exception. When the left operand is empty, the two-string implementation of [`String.Concat`](https://source.dot.net/System.Private.CoreLib/src/runtime/src/libraries/System.Private.CoreLib/src/System/String.Manipulation.cs.html) can return the incoming string. After that, with two non-empty operands, it allocates the combined string and copies both parts.

![The first eight characters are reused. The next three newly allocated strings hold 16, 24 and 32 characters respectively.](diagrams/02-prefix-copies.png)

To finish with 32 characters, I’ve asked the runtime to put 16 + 24 + 32 characters into newly allocated strings. That’s 72 characters, even though I’m only holding on to the last 32 when I return.

It’s quite easy to do the same calculation for the full response. The second update creates a string with 16 characters, the third creates one with 24, and so on up to 8,192. Each character in this example takes two bytes in the string.

```csharp
long payloadBytes = 0;
int length = 0;

foreach (int size in updateLengths)
{
    if (length > 0)
        payloadBytes += 2L * (length + size);

    length += size;
}
```

For the 1,024 updates that comes to **8,396,784 bytes** of character data alone. The Ready run measured 8,421,632 allocated bytes. I can account for more than 99% of that reading with a sum I could have done before running the code.

That’s quite a useful sanity check. If I’d seen 80 MiB here I’d have gone looking for something else in the loop. If I’d seen 16 KiB I’d have questioned whether I was measuring the loop at all.

There are two different ways of increasing the work, and I think they’re often muddled together when people describe string concatenation as quadratic.

If I keep each update at eight characters and double the length of the answer, I get roughly four times the copying. I’ve doubled the number of additions and roughly doubled the average length of the string being copied.

If I keep the final answer at 8,192 characters and deliver it in twice as many equally sized pieces, I get roughly twice the copying. The final length hasn’t changed. I’ve just asked for twice as many intermediate versions.

That second experiment is the one I ran.

| Updates | Characters per update | Ready with `+=` | Ready with one final `ToString()` |
|---:|---:|---:|---:|
| 1 | 8,192 | 296 | 33,232 |
| 8 | 1,024 | 72,144 | 33,448 |
| 32 | 256 | 270,864 | 33,592 |
| 128 | 64 | 1,059,984 | 33,736 |
| 512 | 16 | 4,215,024 | 33,808 |
| 1,024 | 8 | 8,421,632 | 33,808 |
| 2,048 | 4 | 16,834,824 | 33,808 |

*Median managed bytes allocated per response. All rows return the same 8,192 characters.*

The single-update row is worth keeping. Concatenation gets to return a string that already exists. The builder still creates storage, copies the text into it and produces a string at the end. I wouldn’t replace a perfectly good assignment with a builder on the strength of the last row in that table.

## The same number of updates can give you a different result

There’s one thing about that table that bothers me. Every update in a run is the same size. If I’m going to suggest recording the number of updates in production, I ought to know what that number leaves out.

I tried two more runs. Each had one update containing 4,096 characters and another 512 updates containing eight characters each. In one run I took the large piece from the beginning of the text. In the other I took it from the end.

```csharp
public static Replay Uneven(bool largeFirst)
{
    var small = Enumerable.Repeat(8, 512);
    return new Replay(largeFirst ? small.Prepend(4096) : small.Append(4096));
}
```

I didn’t move any words around. The code slices the original answer from left to right using the supplied lengths. Both runs return identical text, both have 513 updates and even the serialised JSON comes to exactly 14,426 bytes in each.

![For 513 updates, sending 4,096 characters first adds 4,177,936 bytes of allocations compared with sending the large piece last.](diagrams/03-update-order.png)

| Where the large update arrives | Ready with `+=` | JSON with `+=` | JSON with one final string |
|:---|---:|---:|---:|
| First | 6,308,136 | 6,551,432 | 276,600 |
| Last | 2,130,200 | 2,373,496 | 277,104 |

That’s **4,177,936 additional bytes** in the Ready column simply because I received the large piece earlier. I get exactly the same difference in the JSON column.

Here’s why the number comes out so neatly. At update two the first run has 4,104 characters in its answer. The other run has 16. The gap stays at 4,088 characters all the way through update 512. The final update brings both strings to the same length.

There are 511 intermediate strings with that extra text. Multiply 511 by 4,088 by two bytes and you get 4,177,936.

If you’d given me the final answer length, the number of updates, the average update size and the largest update size, I’d have had no way to tell these two runs apart. All four figures are identical.

For a service that rebuilds the answer repeatedly, I’d be much more interested in the **sum of the lengths of the strings it publishes**. You can measure that with an integer counter. You don’t have to record a single word of the conversation.

## What does the live preview cost?

Here’s the version I’d normally use if the caller only wants the completed text.

```csharp
private static async Task<string> OnceAsync(
    IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
{
    var buffer = new StringBuilder();
    await foreach (var update in stream.WithCancellation(stopToken))
        buffer.Append(update.Text);
    return buffer.ToString();
}
```

With 1,024 prepared updates it allocated 33,808 bytes. Roughly speaking, I’ve paid for space to accumulate the characters and space for the final string. That’s a very different proposition from repeatedly allocating everything I’ve received so far.

Suppose the preview component exposes `ReplaceDraft(string markdown)`. I’ve already sent it the build history, the changes to the test explorer and the first few lines of the deployment log. The next update finishes a word in the deployment log. To show those eight characters I have to send the build history and the test explorer all over again.

The builder still does its job. Appending another eight characters is cheap. It’s the contract I’ve agreed with the caller that’s expensive. Every time I call [`ToString()`](https://learn.microsoft.com/en-us/dotnet/api/system.text.stringbuilder.tostring) on the growing, non-empty builder, I’m asking for a string containing the whole answer so far.

I wanted to see how much of that cost I could remove without changing the front end. This is the version that publishes a complete snapshot every few updates.

```csharp
public static async Task<string> PreviewAsync(
    IAsyncEnumerable<ChatResponseUpdate> stream, int interval,
    Action<string> publish, CancellationToken stopToken)
{
    ArgumentOutOfRangeException.ThrowIfLessThan(interval, 1);
    var buffer = new StringBuilder();
    string latest = "";
    int pending = 0;
    await foreach (var update in stream.WithCancellation(stopToken))
    {
        buffer.Append(update.Text);
        if (++pending != interval) continue;
        latest = buffer.ToString();
        publish(latest);
        pending = 0;
    }
    if (pending > 0)
    {
        latest = buffer.ToString();
        publish(latest);
    }
    return latest;
}
```

There are two fairly ordinary details in there that matter. The last batch can be shorter than the interval, so it needs flushing. If the last full batch landed exactly on the boundary, I return the string I’ve just published. Calling `ToString()` again would buy me another copy of the same answer.

I ran it with an interval of one and again with 32. The callback makes the string observable to the runtime and then lets it go. It doesn’t render anything or keep a history of snapshots.

### What each approach allocated

| Consumer | Ready updates | JSON replay |
|:---|---:|---:|
| String `+=` | 8,421,632 | 8,873,416 |
| Full snapshot every update | 8,438,776 | 8,890,560 |
| Full snapshot every 32 | 288,504 | 740,288 |
| One final `ToString()` | 33,808 | 485,592 |
| Forward each delta and keep the result | 33,808 | 485,592 |
| `ToChatResponseAsync` and `Text` | 91,760 | 543,544 |

*Median managed bytes per completed response, 1,024 updates. The two columns start at different points in the pipeline.*

The difference between `+=` and publishing every snapshot is about 17 KiB here. The interesting result is that they’re both doing over 8 MiB of work. Swapping the data structure left the expensive behaviour intact.

There’s another result in that table I’d be careful with if I was writing up a performance improvement for a pull request. On the prepared path, dividing 8,421,632 by 33,808 gives me a very impressive 249.1. On the JSON path, dividing 8,873,416 by 485,592 gives me 18.3.

They’re both valid allocation ratios. Neither tells me the endpoint got 18 or 249 times faster.

## What if the preview could append text?

Batching helped, but it made me wait for 32 updates before I could read anything. I’d like to see that first line as soon as it arrives. So I tried changing `ReplaceDraft` to `AppendText`.

```csharp
public static async Task<string> DeltaAsync(
    IAsyncEnumerable<ChatResponseUpdate> stream,
    Func<string, CancellationToken, ValueTask> send,
    CancellationToken stopToken)
{
    var buffer = new StringBuilder();
    await foreach (var update in stream.WithCancellation(stopToken))
    {
        string delta = update.Text;
        if (string.IsNullOrEmpty(delta)) continue;
        buffer.Append(delta);
        await send(delta, stopToken);
    }
    return buffer.ToString();
}
```

The preview gets the new characters as they arrive. I still have the complete Markdown to save against the build at the end. If I’m writing a pure relay and have no reason to keep the result, I can remove the buffer as well. I’ve kept it in the experiment so that every implementation has to return the same answer.

For a single assistant message where the provider sends text to append, this is where I’d connect the example to a real chat client.

```csharp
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
```

That wrapper compiles with the sample. The benchmark supplies the updates from the replay so it never calls a live provider.

In the serial test, forwarding the existing delta to a synchronously completing `ValueTask` callback gave me the same allocation figure as building the string once. There’s no real socket on the other end of that callback. If I serialise an event and flush it for every eight characters, I’ve introduced another cost that this test can’t see.

There’s a useful back-of-the-envelope calculation you can do before wiring this up to a browser. For this ASCII fixture, how much plain text would cross the callback boundary?

| What I send | Calls | Total characters supplied to the callback |
|:---|---:|---:|
| Whole answer so far, every update | 1,024 | 4,198,400 |
| Whole answer so far, every 32 updates | 32 | 135,168 |
| New text only, every update | 1,024 | 8,192 |

Those are character counts calculated from the update sizes. Actual traffic depends on framing, escaping, encoding and compression. The first and last rows make the same number of calls, yet one hands over **512.5 times** as much text.

In a UI I’d probably send the first useful text straight away, then combine small deltas until the next render or a short time limit. I’d flush what remained on successful completion. Awaiting `send` here means this loop stops reading while that operation is pending. If `send` simply queues an item and completes, I’d want to check what happens to that queue when the browser stops keeping up.

For a release notes editor I’d keep the incoming Markdown separate from any edits the user makes. If the browser renders Markdown, it also needs to handle syntax that spans updates. Half a link can arrive in one update and the closing bracket in the next. I’d keep the source text in order and let the renderer decide when to redraw.

If the connection can replay updates, I’d include a draft ID and an offset. Receiving the same full draft twice is usually harmless in a read-only preview. Appending the same bullet point twice is rather more obvious.

### What about ToChatResponseAsync?

If I need a `ChatResponse`, there’s already an [extension method that assembles the updates](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.chatresponseextensions.tochatresponseasync?view=net-10.0-pp).

```csharp
private static async Task<string> FrameworkAsync(
    IAsyncEnumerable<ChatResponseUpdate> stream, CancellationToken stopToken)
{
    var response = await stream.ToChatResponseAsync(stopToken);
    return response.Text;
}
```

The framework path allocated 543,544 bytes in the JSON test. It’s doing a more general job than my text-only loop. In a real agent conversation I may need tool calls, message boundaries, usage information or other content. The sample reads `response.Text` so I can check the same output in each test. In the application I’d keep the response object if I needed those other parts.

I wouldn’t recommend replacing that functionality with a string accumulator to save 57,952 bytes in this example. I’d first check whether my application is building its own copy of the message alongside the one the framework already assembles.

## Where did the rest of the allocations come from?

Once I’d removed the repeated copies, the difference between the two replay paths became much more interesting.

The builder that creates one final string allocated 33,808 bytes with prepared updates and 485,592 bytes when reading JSON. That’s an extra 451,784 bytes. The UTF-8 input to the second run is only 20,558 bytes and I allocated that byte array before the measurement began.

The difference includes the stream, the deserialiser, frame objects, decoded strings, chat updates and the associated machinery. I can’t split that 451,784 into individual object types from a process counter. I’d need an allocation trace to do that.

What I can do is change the number of frames while keeping the answer identical.

| JSON frames | Input bytes | Ready, one final string | JSON, one final string | Difference |
|---:|---:|---:|---:|---:|
| 1 | 8,282 | 33,232 | 51,120 | 17,888 |
| 128 | 9,806 | 33,736 | 105,544 | 71,808 |
| 512 | 14,414 | 33,808 | 268,480 | 234,672 |
| 1,024 | 20,558 | 33,808 | 485,592 | 451,784 |
| 2,048 | 32,846 | 33,808 | 903,384 | 869,576 |

Going from 512 to 1,024 frames costs another 217,112 bytes on that JSON path. Divide by the extra 512 frames and it works out at about 424 bytes each, even though the answer hasn’t grown by a single character.

That’s a local slope for this frame type, runtime and serialiser configuration. I wouldn’t turn it into a rule about the cost of a token. I would use it to decide what to profile next. If an SDK upgrade started emitting twice as many updates, I’d have a good reason to look at the allocation rate even if the token usage graph was perfectly flat.

## Measuring allocations around await foreach

There’s a trap here that’s easy to miss if your first test runs against a `MemoryStream`.

You can take a reading from [`GC.GetAllocatedBytesForCurrentThread()`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.getallocatedbytesforcurrentthread?view=net-10.0), await some work and take another reading. With buffered data, many of those awaits can complete synchronously. The figures can look perfectly sensible.

Put a network connection in the middle and the continuation may resume on a different worker. You’ve now subtracted one thread’s lifetime allocation count from another’s. Even if you happen to resume on the same thread, it may have done other work while you were waiting.

For the experiment I put the replay in its own console process and measured a whole batch using [`GC.GetTotalAllocatedBytes`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalallocatedbytes?view=net-10.0).

```csharp
public static async Task<Sample> MeasureAsync(Func<Task> batch)
{
    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
    var pause = GC.GetTotalPauseDuration();
    long start = Stopwatch.GetTimestamp();
    long before = GC.GetTotalAllocatedBytes(precise: true);
    await batch();
    long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
    var elapsed = Stopwatch.GetElapsedTime(start);
    return new Sample(bytes, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1,
        GC.CollectionCount(2) - g2, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds,
        elapsed.TotalMilliseconds);
}
```

That counter covers managed allocations across the process. It leaves out native allocations. Asking for a precise reading has a cost, which is why there are two readings per batch and none in the inner loop.

Each serial configuration gets three warm-up responses followed by five batches of eight. I divide the allocated bytes in each batch by eight and report the median of those five values. Every completed response is compared with the original text. The input objects, JSON bytes and CSV output are outside the measured region. The consumer, iterator and answer check are inside.

I used .NET SDK 10.0.405, runtime 10.0.16, Linux x64 and workstation GC. The process reported nine logical processors. I ran a Release build with [tiered compilation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation) disabled for the published measurements. The earlier exploratory run showed some variation in the framework path as the process warmed up, so I wanted to hold that setting steady. You can run it with your normal deployment settings too.

One important qualification about the title of this article. **Allocated bytes tell me how much managed storage the runtime handed out over an interval.** They don’t tell me how many bytes were live at the end, how many were reclaimed or how much the process’s working set grew.

If I keep the final answer and let the intermediate strings go, most of those strings will quickly become eligible for collection. If my progress callback stores every snapshot in a list for debugging, I’ve changed their lifetime. The same allocation figures could now accompany a very different heap.

## What happens with 32 streams?

There’s a very simple way to write a concurrency test that I don’t trust for this particular example.

```csharp
await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => ReadOneAsync()));
```

If the source is already in memory and every await completes synchronously, `ReadOneAsync` can finish before the next task is even created. I’d have a very tidy test named *32 concurrent streams* that processes one response at a time.

I put all 32 workers behind a common start signal. In this part of the test the replay also calls `Task.Yield()` every 32 updates, giving other work a chance to run.

```csharp
public static async Task ConcurrentAsync(Replay replay, Policy policy, int width, int waves)
{
    for (int wave = 0; wave < waves; wave++)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Worker()
        {
            await gate.Task;
            var stream = replay.Stream(Source.Json, cooperate: true);
            string answer = await Readers.ReadAsync(policy, stream);
            if (answer != Replay.Answer) throw new InvalidDataException("Answer changed.");
        }
        var workers = new Task[width];
        for (int i = 0; i < width; i++) workers[i] = Worker();
        gate.SetResult();
        await Task.WhenAll(workers);
    }
}
```

That creates opportunities for the streams to overlap. It doesn’t simulate the timing of a model or guarantee that 32 workers are running on 32 different cores.

I ran eight waves of 32 responses for each strategy, all using the JSON replay with 1,024 updates. Each process warmed up with one wave. I forced a collection after warm-up, outside the measurements, and let the runtime decide when to collect during the measured work. I repeated each strategy in five fresh processes, rotating their order.

### What the collector saw over 256 responses

| Consumer | Allocated MiB | Gen 0 | Gen 1 | Gen 2 | GC pause time |
|:---|---:|---:|---:|---:|---:|
| String `+=` | 2,166.5 | 759 | 32 | 9 | 609.3 ms |
| Full snapshot every update | 2,170.7 | 740 | 41 | 12 | 758.2 ms |
| Full snapshot every 32 | 180.8 | 33 | 20 | 1 | 70.6 ms |
| One final `ToString()` | 118.6 | 22 | 10 | 0 | 31.3 ms |
| Forward each delta and keep the result | 118.6 | 21 | 9 | 0 | 35.4 ms |
| `ToChatResponseAsync` and `Text` | 132.8 | 24 | 16 | 1 | 67.7 ms |

*Each column reports its own median across five processes. The generation columns are differences in [`GC.CollectionCount`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.collectioncount?view=net-10.0). Don’t add them together as independent pauses. The last column is the change in [`GC.GetTotalPauseDuration`](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalpauseduration?view=net-10.0) over the whole run.*

![Median allocations for 256 responses. Concatenation and per-update snapshots each exceed 2 GiB. Delta forwarding uses about 119 MiB.](diagrams/04-concurrent-allocations.png)

Across those 256 responses I asked the application to assemble a total of 2 MiB of plain UTF-8 answer text. The version publishing a full snapshot on every update allocated just over 2 GiB of managed memory doing it.

I’d be very wary of quoting the pause figures without the workload. For the single final string, the five readings ranged from 27.4 to 57.3 milliseconds. There’s enough variation there that I wouldn’t rank two close implementations on their median pause times. And 609.3 milliseconds of accumulated pauses across a batch tells me nothing on its own about the 99th percentile latency of an individual request.

The bigger point is how quickly I’m feeding the collector. In this test I can replay the next frame as soon as the application is ready. A model answering over several seconds spreads that work out. A busy service with many conversations in flight can bring it back together again.

Those Gen 2 counts are interesting, incidentally. The longest answer string in the fixture contains about 16 KiB of character data. Seeing a Gen 2 collection doesn’t establish that these strings landed on the large object heap. I’d want a trace before making that claim.

## What I’d measure in an ASP.NET Core application

I’d start with a small amount of information at the point where my application consumes the stream. I want the number of non-empty text updates, the final text length and the sum of the lengths of any full snapshots I hand to the next component. I’d also record whether the stream completed, failed or was cancelled.

I can get those numbers without creating an extra string to measure it.

```csharp
long updates = 0;
long textUnits = 0;
long snapshotUnits = 0;

await foreach (var update in stream.WithCancellation(stopToken))
{
    var delta = update.Text;
    if (string.IsNullOrEmpty(delta)) continue;

    updates++;
    textUnits += delta.Length;

    // What would it cost to publish the entire prefix here?
    snapshotUnits += textUnits;
}

double expansion = textUnits == 0 ? 0 : (double)snapshotUnits / textUnits;
```

That last value is the hypothetical expansion if I publish the whole answer on every text update. To measure a batched publisher I’d increment `snapshotUnits` only at the points where it actually publishes. The unit is UTF-16 code units, so this still works as a length comparison for multilingual text. I’d measure encoded bytes separately if my concern was network usage.

I’d keep the distributions by endpoint and deployment, with cancellations separate from successful completions. A slow implementation that causes more users to press Stop can look remarkably economical if you just average the size of the answers it managed to finish or partially produce.

Then I’d watch the runtime counters under comparable traffic. With [`dotnet-counters`](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-counters) installed, this is a useful starting point.

```bash
dotnet-counters monitor --process-id 12345 --counters System.Runtime
```

Replace 12345 with the service’s process ID. I’d compare the change in total allocated bytes over the same interval as completed responses, active streams and GC pauses. In a shared process that gives me a service-level view. I can’t subtract two process readings inside an ASP.NET Core request and attribute every byte in between to that user.

If the allocation rate follows the number of snapshots, I’d collect an allocation trace and look for the call sites creating those strings. If the managed heap keeps growing after traffic drops, I’d investigate which objects are still reachable. The allocation trace tells me where the strings came from. A heap dump can tell me what’s keeping them alive.

## Running the experiment yourself

The accompanying `StreamLab` project includes the replay, all six consumers, the measured CSV files and 96 checks. The checks cover the returned text, uneven batches, cancellation, Unicode and concurrent runs. They deliberately avoid asserting a particular number of allocated bytes on your machine.

From the directory containing `StreamLab.csproj`, use the .NET 10 SDK and run the following commands. The environment variable shown here uses Bash syntax.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
export DOTNET_TieredCompilation=0
dotnet bin/Release/net10.0/StreamLab.dll --test
dotnet bin/Release/net10.0/StreamLab.dll --bench > my-serial.csv
dotnet bin/Release/net10.0/StreamLab.dll --load Every
dotnet bin/Release/net10.0/StreamLab.dll --load Delta
```

If you want to try a variation, change the sequence of lengths in `Replay.Uneven`. Try a large update in the middle. If you have a distribution of text update sizes from your own application, you can replay those sizes against synthetic text of the same total length without taking a customer conversation out of production.

## The question I’d ask in the code review

I’d still flag `answer += update.Text`. I’d just change the comment.

> Can the preview take the new text as it arrives? We only need the full Markdown once, when we save the draft.

In the JSON replay, sending the new text and building one final string took the allocation figure from 8,890,560 bytes per response down to 485,592. Both versions made 1,024 calls to the preview callback. Both returned the same release notes.

Remember the first bullet about the branch selector? I added a check for the reference at the end of it, `(PR #4810)`. It first appeared in full on update 25.

By the time the draft was finished, I’d handed that same completed bullet to the preview **1,000 times**.

I only wanted to read it once.
