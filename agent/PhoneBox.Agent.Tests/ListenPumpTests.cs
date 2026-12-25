using System.Threading.Channels;
using PhoneBox.Agent;
using Xunit;

/// <summary>Listen to PC audio ends when its output goes, instead of sending silence for ever.</summary>
public sealed class ListenPumpTests
{
    private static readonly DeckAudioPacket Alive = new(48000, 2, 32, "IeeeFloat", null);
    private static DeckAudioPacket Sound(string data) => new(48000, 2, 32, "IeeeFloat", data);

    private static async Task<List<DeckAudioPacket>> Read(Channel<DeckAudioPacket> queue, Task stopped, Func<bool> moved, TimeSpan limit)
    {
        using var cts = new CancellationTokenSource(limit);
        var got = new List<DeckAudioPacket>();
        try { await foreach (var p in ListenPump.Run(queue.Reader, Alive, stopped, moved, cts.Token, checkMs: 50)) got.Add(p); }
        catch (OperationCanceledException) { }
        // the limit ran out (the loop may also see it and end without an exception): told apart from an end of its own
        if (cts.IsCancellationRequested) got.Add(Sound("cancelled"));
        return got;
    }

    [Fact]
    public async Task ACaptureThatStoppedByItselfEndsTheStream_AfterWhatItCaptured()
    {
        var queue = Channel.CreateUnbounded<DeckAudioPacket>();
        queue.Writer.TryWrite(Sound("a"));
        var got = await Read(queue, Task.CompletedTask, () => false, TimeSpan.FromSeconds(10));
        Assert.Equal(["a"], got.Select(p => p.Data)); // ended, not cancelled at the limit
    }

    /// <summary>A queue whose capture puts its last packet in and stops right after the loop found it empty.</summary>
    private sealed class LastPacketReader(Channel<DeckAudioPacket> queue, TaskCompletionSource stopped) : ChannelReader<DeckAudioPacket>
    {
        private bool _done;
        public override bool TryRead(out DeckAudioPacket item)
        {
            if (queue.Reader.TryRead(out item!)) return true;
            if (!_done) { _done = true; queue.Writer.TryWrite(Sound("last")); stopped.TrySetResult(); }
            return false;
        }
        public override ValueTask<bool> WaitToReadAsync(CancellationToken ct = default) => queue.Reader.WaitToReadAsync(ct);
    }

    [Fact]
    public async Task APacketQueuedAsTheCaptureStopsIsStillSent()
    {
        var queue = Channel.CreateUnbounded<DeckAudioPacket>();
        var stopped = new TaskCompletionSource();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var got = new List<DeckAudioPacket>();
        await foreach (var p in ListenPump.Run(new LastPacketReader(queue, stopped), Alive, stopped.Task, () => false, cts.Token, checkMs: 50))
            got.Add(p);
        Assert.Equal(["last"], got.Select(p => p.Data));
        Assert.False(cts.IsCancellationRequested); // it ended because the capture stopped
    }

    [Fact]
    public async Task ANewDefaultOutputEndsTheStream()
    {
        var queue = Channel.CreateUnbounded<DeckAudioPacket>();
        var moved = false;
        var stopped = new TaskCompletionSource();
        var reading = Read(queue, stopped.Task, () => moved, TimeSpan.FromSeconds(10));
        queue.Writer.TryWrite(Sound("a"));
        await Task.Delay(200);
        moved = true;
        var got = await reading;
        Assert.Equal("a", got[0].Data);
        Assert.DoesNotContain(got, p => p.Data == "cancelled");
    }

    [Fact]
    public async Task AQuietOutputKeepsTheStreamAliveUntilItIsClosed()
    {
        var queue = Channel.CreateUnbounded<DeckAudioPacket>();
        var got = await Read(queue, new TaskCompletionSource().Task, () => false, TimeSpan.FromMilliseconds(1300));
        Assert.Contains(got, p => p.Data is null); // the "still here" packet of a silent half second
        Assert.Equal("cancelled", got[^1].Data); // it ran until the phone stopped listening
    }
}
