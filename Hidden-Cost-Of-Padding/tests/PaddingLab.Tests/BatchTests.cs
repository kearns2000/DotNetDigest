using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace PaddingLab.Tests;

public class BatchTests
{
    static Row Make(int id, int length) => new(id, Enumerable.Repeat(1L + id, length).ToArray());

    [Fact]
    public void TheShapeUsesTheLongestRowAndMasksOnlyTheTail()
    {
        var input = Inputs.Pack([new(1, [101, 102]), new(2, [101, 42, 102])]);
        Assert.Equal(3, input.Width);
        Assert.Equal(new long[] { 101, 102, 0, 101, 42, 102 }, input.Ids);
        Assert.Equal(new long[] { 1, 1, 0, 1, 1, 1 }, input.Mask);
        Assert.Equal(new long[6], input.Types);
    }

    [Fact]
    public void MaskedMeanMustIgnoreNonZeroStatesAtPadPositions()
    {
        var states = new float[3 * Encoder.Dim];
        states[0] = 3;
        states[Encoder.Dim + 1] = 4;
        states[2 * Encoder.Dim + 2] = 100;
        var vector = Encoder.Pool(states, 2);
        Assert.Equal(.6f, vector[0], 6);
        Assert.Equal(.8f, vector[1], 6);
        Assert.Equal(0f, vector[2]);
        Assert.True(Encoder.Cosine(vector, Encoder.Pool(states, 3)) < .1);
    }

    [Fact]
    public void BoundariesIncludeTheUpperLimit()
    {
        int[] lengths = [1, 32, 33, 64, 65, 128, 129, 256];
        Assert.Equal(new[] { 0, 0, 1, 1, 2, 2, 3, 3 }, lengths.Select(Batcher.Bucket));
        Assert.Throws<ArgumentOutOfRangeException>(() => Batcher.Bucket(257));
        Assert.Throws<ArgumentOutOfRangeException>(() => Batcher.Bucket(0));
    }

    [Theory]
    [InlineData(Policy.Fifo, false, 30720)]
    [InlineData(Policy.Bucketed, false, 6400)]
    [InlineData(Policy.Fifo, true, 6400)]
    [InlineData(Policy.Bucketed, true, 6400)]
    public async Task OrderChangesTheNumberOfSlots(Policy policy, bool sorted, int expected)
    {
        int[] lengths = [16, 16, 16, 16, 16, 16, 64, 240];
        var rows = Enumerable.Range(0, 128).Select(i => Make(i, lengths[i % 8])).ToArray();
        if (sorted) rows = rows.OrderBy(r => r.Length).ToArray();
        var batches = new List<Row[]>();
        await Batcher.RunAsync(rows, policy, batches.Add);
        Assert.Equal(16, batches.Count);
        Assert.Equal(6400, batches.SelectMany(b => b).Sum(r => r.Length));
        Assert.Equal(expected, batches.Sum(b => b.Length * b.Max(r => r.Length)));
        Assert.Equal(Enumerable.Range(0, 128), batches.SelectMany(b => b).Select(r => r.Id).Order());
    }

    [Theory]
    [InlineData(Policy.Fifo, 24640)]
    [InlineData(Policy.Bucketed, 30720)]
    public async Task CoarseBucketsCanIncreasePadding(Policy policy, int expectedSlots)
    {
        int[] block = [129, 129, 129, 129, 129, 129, 129, 128,
                       256, 256, 256, 256, 256, 256, 256, 128];
        var rows = Enumerable.Range(0, 128).Select(i => Make(i, block[i % 16]));
        var batches = new List<Row[]>();
        await Batcher.RunAsync(rows, policy, batches.Add);
        Assert.Equal(16, batches.Count);
        Assert.Equal(23608, batches.SelectMany(b => b).Sum(r => r.Length));
        Assert.Equal(expectedSlots, batches.Sum(b => b.Length * b.Max(r => r.Length)));
    }

    [Fact]
    public async Task APartialBatchDrainsOnCompletionAndResultsCanBeRestoredById()
    {
        var rows = Enumerable.Range(0, 10).Select(i => Make(i, i == 0 ? 240 : 12)).ToArray();
        var batches = new List<Row[]>();
        await Batcher.RunAsync(rows, Policy.Bucketed, batches.Add);
        Assert.Equal(new[] { 8, 1, 1 }, batches.Select(b => b.Length));
        var emitted = batches.SelectMany(b => b).ToArray();
        Assert.Equal(1, emitted[0].Id);
        Assert.Equal(0, emitted[^1].Id);
        Assert.Equal(rows, emitted.OrderBy(r => r.Id));
    }

    [Fact]
    public async Task TheFirstLongRowCanWaitForFiftySixMoreArrivals()
    {
        int[] lengths = [16, 16, 16, 16, 16, 16, 64, 240];
        var channel = Channel.CreateUnbounded<Row>();
        var batches = new List<Row[]>();
        for (int i = 0; i < 63; ++i) channel.Writer.TryWrite(Make(i, lengths[i % 8]));
        var draining = Batcher.DrainAsync(channel.Reader, Policy.Bucketed, batches.Add);
        // All 63 prefilled rows are read synchronously before waiting for more.
        Assert.DoesNotContain(batches.SelectMany(b => b), r => r.Id == 7);
        channel.Writer.TryWrite(Make(63, 240));
        channel.Writer.Complete();
        await draining;
        Assert.Equal(Enumerable.Range(1, 8).Select(i => i * 8 - 1), batches[^1].Select(r => r.Id));
    }

    [Fact]
    public async Task QuietBucketFlushesWithoutAnotherWrite()
    {
        var clock = new FakeTimeProvider();
        var ch = Channel.CreateUnbounded<Row>();
        ch.Writer.TryWrite(Make(1, 240));
        var dispatched = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = Batcher.DrainAsync(ch.Reader, Policy.Bucketed,
            b => dispatched.SetResult(b.Single().Id), TimeSpan.FromMilliseconds(20), clock);
        clock.Advance(TimeSpan.FromMilliseconds(19));
        Assert.False(dispatched.Task.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        ch.Writer.Complete();
        await task;
    }

    [Fact]
    public async Task CancellationWhileWaitingDoesNotDispatchLeftovers()
    {
        using var cts = new CancellationTokenSource();
        var ch = Channel.CreateUnbounded<Row>();
        ch.Writer.TryWrite(Make(0, 12));
        var task = Batcher.DrainAsync(ch.Reader, Policy.Bucketed, _ => Assert.Fail("Unexpected callback"),
            TimeSpan.FromMinutes(1), ct: cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task FailureReleasesTheBoundedWriter()
    {
        var task = Batcher.RunAsync(Enumerable.Range(0, 1000).Select(i => Make(i, 16)),
            Policy.Fifo, _ => throw new InvalidOperationException("dispatch failed"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("dispatch failed", error.Message);
    }

    [Fact]
    public async Task EmptyInputNeverDispatches()
    {
        await Batcher.RunAsync([], Policy.Bucketed, _ => Assert.Fail("Unexpected callback"));
    }

    [Fact]
    public async Task ProducerFailurePropagates()
    {
        static IEnumerable<Row> Fault()
        {
            yield return Make(0, 33);
            throw new InvalidDataException("source failed");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Batcher.RunAsync(Fault(), Policy.Bucketed, _ => Assert.Fail("Unexpected callback")));
    }
}
