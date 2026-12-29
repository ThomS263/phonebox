using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

// Now Playing on macOS and Linux is read by starting a tool (nowplaying-cli, playerctl, osascript); it is read every
// second only while a panel or a rule asks for it.
public sealed class MediaPollingTests
{
    [Fact]
    public void ReadsEverySecondOnlyWhileSomethingAskedRecently()
    {
        const long asked = 100_000;
        Assert.False(MediaMonitor.IsIdle(asked, asked));
        Assert.False(MediaMonitor.IsIdle(asked, asked + MediaMonitor.WantedForMs - 1));
        Assert.True(MediaMonitor.IsIdle(asked, asked + MediaMonitor.WantedForMs));
        Assert.True(MediaMonitor.IdlePoll > MediaMonitor.ActivePoll);
    }

    [Fact]
    public void AControlReadsAgainWhenTheLastReadingIsOldEvenIfSomethingJustAsked()
    {
        const long read = 100_000;
        Assert.False(MediaMonitor.IsStale(read, read + MediaMonitor.FreshForMs));
        Assert.True(MediaMonitor.IsStale(read, read + MediaMonitor.FreshForMs + 1));
        Assert.True(MediaMonitor.IsStale(long.MinValue / 2, read)); // never read yet
        Assert.True(MediaMonitor.FreshForMs < MediaMonitor.IdlePoll.TotalMilliseconds);
    }

    [Fact]
    public void TheFirstRequestAfterAQuietSpellReadsAtOnce()
    {
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        Assert.False(monitor.ReadingDue);
        monitor.Snapshot(); // nobody had asked before: the panel must not wait out the idle interval
        Assert.True(monitor.ReadingDue);
        monitor.Snapshot(); // asked again at once: still one reading due, and the wake does not overflow
        Assert.True(monitor.ReadingDue);
    }

    [Fact]
    public void ThePanelsStateFrameDoesNotAskForReadings()
    {
        // #523: every panel on screen gets the state frame each second; it takes the last reading with Peek,
        // so only a widget that shows the media (GET /api/media) or a rule keeps the reader at ActivePoll
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        for (var i = 0; i < 3; i++) Assert.Null(monitor.Peek());
        Assert.False(monitor.ReadingDue);
        monitor.Snapshot();
        Assert.True(monitor.ReadingDue);
    }

    [Fact]
    public async Task PublishedSnapshotKeepsItsCoverWhileTheNextImageIsBeingPrepared()
    {
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1];
        using var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ReadPlatform = () => (new MediaSnapshot("Music", "First", "", "", true, 0, 1000, 0, true),
                "data:image/png;base64," + Convert.ToBase64String(png))
        };
        await monitor.StartAsync(default);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (monitor.Peek() is null) await Task.Delay(10, timeout.Token);
        }
        finally { await monitor.StopAsync(default); }
        var first = monitor.SnapshotWithArtwork();
        Assert.Equal(png, first.Cover?.Bytes);
        // The platform decoder updates its working image before Poll publishes the next pair.
        monitor.ReadMacSystemMedia("""{"kMRMediaRemoteNowPlayingInfoTitle":"Second","kMRMediaRemoteNowPlayingInfoClientBundleIdentifier":"test.player"}""");
        Assert.Null(monitor.Art);
        var shown = monitor.SnapshotWithArtwork();
        Assert.Equal("First", shown.Snapshot?.Title);
        Assert.Same(first.Cover, shown.Cover);
    }

    [Fact]
    public async Task SnapshotWakesIdleMonitorForExactlyOneReading()
    {
        var playing = true;
        var reads = 0;
        using var polled = new SemaphoreSlim(0);
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ActivePollInterval = TimeSpan.FromSeconds(30),
            IdlePollInterval = TimeSpan.FromSeconds(30),
            ReadPlatform = () =>
            {
                Interlocked.Increment(ref reads);
                var snap = new MediaSnapshot("Spotify", "Track", "Artist", "Album", Volatile.Read(ref playing), 10_000, 120_000, 0, true);
                polled.Release();
                return (snap, "");
            },
        };

        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(1, Volatile.Read(ref reads));

            Volatile.Write(ref playing, false);
            monitor.Snapshot(); // wakes from idle for one reading
            monitor.Snapshot(); // already active: no extra wake or reading

            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
            while (monitor.Peek()?.Playing != false && DateTimeOffset.UtcNow < deadline) await Task.Delay(5);
            Assert.False(monitor.Peek()?.Playing);

            Assert.False(await polled.WaitAsync(TimeSpan.FromMilliseconds(150)));
            Assert.Equal(2, Volatile.Read(ref reads));
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Stands in for <c>playerctl --follow</c>: the test sends its lines and its end.</summary>
    private sealed class FakeFollow
    {
        public int Starts;
        public bool Fails;
        public volatile bool Disposed;
        public Action<string>? Line;
        public Action? Ended;

        public IDisposable? Start(Action<string> line, Action ended)
        {
            Interlocked.Increment(ref Starts);
            if (Fails) return null;
            Disposed = false;
            Line = line;
            Ended = ended;
            return new Stop(this);
        }

        private sealed class Stop(FakeFollow f) : IDisposable { public void Dispose() => f.Disposed = true; }
    }

    private static MediaMonitor FollowedBy(FakeFollow follow, SemaphoreSlim polled) => new(NullLogger<MediaMonitor>.Instance)
    {
        ActivePollInterval = TimeSpan.FromMilliseconds(100),
        IdlePollInterval = TimeSpan.FromSeconds(30),
        ReadPlatform = () =>
        {
            polled.Release();
            return (new MediaSnapshot("Spotify", "Track", "Artist", "Album", true, 10_000, 120_000, 0, true), "");
        },
        Follow = follow.Start,
    };

    [Fact]
    public void ARecoveredPlayerctlCrashCanRestartTheFollowerImmediately()
    {
        var follow = new FakeFollow();
        using var watch = new ChangeWatch(follow.Start, _ => { }, 10_000, MediaMonitor.FollowRetryMs,
            now: () => 1_000, retryDelay: () => 0);
        Assert.True(watch.Ask());
        follow.Ended!();
        Assert.True(watch.Ask());
        Assert.Equal(2, follow.Starts);
    }

    private const string PlayingLine = "p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t";

    [Fact]
    public async Task WhilePlayerctlFollowRunsAWidgetsPlayerIsReadOnItsChangesNotEverySecond()
    {
        using var polled = new SemaphoreSlim(0);
        var follow = new FakeFollow();
        var monitor = FollowedBy(follow, polled);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, follow.Starts); // nobody asks: no follower
            monitor.Snapshot(); // a widget shows the media
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(SpinWait.SpinUntil(() => monitor.FollowRunning, TimeSpan.FromSeconds(5)));
            monitor.Snapshot();
            Assert.False(await polled.WaitAsync(TimeSpan.FromMilliseconds(500))); // not every ActivePollInterval

            follow.Line!(PlayingLine); // the first line says what plays
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            follow.Line!(PlayingLine.Replace("10000000", "10400000")); // playback: no reading
            Assert.False(await polled.WaitAsync(TimeSpan.FromMilliseconds(500)));
            follow.Line!(PlayingLine.Replace("Playing", "Paused")); // paused
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(1, follow.Starts);
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None);
        }
        Assert.True(follow.Disposed); // stopped with the agent
    }

    [Fact]
    public async Task WhenPlayerctlFollowEndsOrCannotStartTheWidgetsPlayerIsReadEverySecondAgain()
    {
        using var polled = new SemaphoreSlim(0);
        var follow = new FakeFollow();
        var monitor = FollowedBy(follow, polled);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            monitor.Snapshot();
            Assert.True(SpinWait.SpinUntil(() => monitor.FollowRunning, TimeSpan.FromSeconds(5)));
            while (polled.CurrentCount > 0) await polled.WaitAsync(0);

            follow.Ended!(); // playerctl ended (the session bus went away)
            for (var i = 0; i < 3; i++) // at once, then every ActivePollInterval, while the widget still asks
            {
                monitor.Snapshot();
                Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            Assert.True(follow.Disposed);
            Assert.False(monitor.FollowRunning);
            Assert.Equal(1, follow.Starts); // tried again only after FollowRetryMs
            follow.Line!(PlayingLine); // a late line of the old one wakes nothing
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None);
        }

        using var polled2 = new SemaphoreSlim(0);
        var failing = new FakeFollow { Fails = true };
        var monitor2 = FollowedBy(failing, polled2);
        await monitor2.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled2.WaitAsync(TimeSpan.FromSeconds(5)));
            for (var i = 0; i < 4; i++) // every ActivePollInterval
            {
                monitor2.Snapshot();
                Assert.True(await polled2.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(1, failing.Starts); // not started again on every reading
            Assert.False(monitor2.FollowRunning);
        }
        finally
        {
            await monitor2.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AReadingThatFailsWhilePlayerctlFollowRunsIsTriedAgainAfterASecond()
    {
        using var polled = new SemaphoreSlim(0);
        var fail = 0;
        var follow = new FakeFollow();
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ActivePollInterval = TimeSpan.FromMilliseconds(100),
            IdlePollInterval = TimeSpan.FromSeconds(30),
            ReadPlatform = () =>
            {
                polled.Release();
                if (Interlocked.Exchange(ref fail, 0) == 1) throw new TimeoutException("playerctl timed out");
                return (new MediaSnapshot("Spotify", "Track", "Artist", "Album", true, 10_000, 120_000, 0, true), "");
            },
            Follow = follow.Start,
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            monitor.Snapshot();
            Assert.True(SpinWait.SpinUntil(() => monitor.FollowRunning, TimeSpan.FromSeconds(5)));
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(await polled.WaitAsync(TimeSpan.FromMilliseconds(500)));

            Volatile.Write(ref fail, 1);
            follow.Line!(PlayingLine); // the next track; its reading fails
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5))); // ActivePollInterval later, not IdlePollInterval
            Assert.True(SpinWait.SpinUntil(() => monitor.Peek() is not null, TimeSpan.FromSeconds(5)));
            Assert.False(await polled.WaitAsync(TimeSpan.FromMilliseconds(500))); // then only on changes again
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    // instance, status, title, artist, album, position (µs), length, art, player name, kde:pid; one second apart
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPlaying\tA\tX\tY\t11000000\t180000000\t\tp\t", false)] // playback
    [InlineData("p\tPaused\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPaused\tA\tX\tY\t10000000\t180000000\t\tp\t", false)]
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPaused\tA\tX\tY\t10200000\t180000000\t\tp\t", true)] // paused
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPlaying\tB\tX\tY\t0\t200000000\t\tp\t", true)] // next track
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPlaying\tA\tX\tY\t10000000\t180000000\thttp://a/b.jpg\tp\t", true)] // artwork
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "p\tPlaying\tA\tX\tY\t60000000\t180000000\t\tp\t", true)] // a seek
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "q\tPlaying\tA\tX\tY\t10000000\t180000000\t\tq\t", true)] // another player
    [InlineData("p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", "", true)] // no player left
    [InlineData(null, "p\tPlaying\tA\tX\tY\t10000000\t180000000\t\tp\t", true)]
    // a stream without a length (Firefox's own player stays at 0): no position to keep right
    [InlineData("p\tPlaying\tA\tX\tY\t0\t\t\tp\t", "p\tPlaying\tA\tX\tY\t0\t\t\tp\t", false)]
    public void OnlyAPlayerctlFollowLineThatSaysSomethingNewWakesTheReader(string? before, string line, bool changed) =>
        Assert.Equal(changed, MediaMonitor.FollowLineChanged(before, 100_000, line, 101_000));

    [Fact]
    public void APlayerThatStallsWhileItSaysItPlaysWakesTheReaderOnceItIsThreeSecondsOff()
    {
        // compared with the line that last woke the reader: each line is only a second off the one before
        Assert.False(MediaMonitor.FollowLineChanged(PlayingLine, 100_000, PlayingLine, 102_000));
        Assert.True(MediaMonitor.FollowLineChanged(PlayingLine, 100_000, PlayingLine, 103_500));
    }

    [Fact]
    public void AReadingKeptWhileFollowingIsCarriedForwardSoThePanelsBarDoesNotJumpBack()
    {
        var freq = System.Diagnostics.Stopwatch.Frequency;
        var read = 1_000 * freq;
        var playing = new MediaSnapshot("Spotify", "Track", "Artist", "Album", true, 10_000, 120_000, 0, true) { SampledAt = read };

        var later = MediaMonitor.AsOfNow(playing, read + 8 * freq)!; // 8 s old: the panel would count only 5 of them
        Assert.Equal(18_000, later.PosMs);
        Assert.Equal(read + 8 * freq, later.SampledAt);

        Assert.Same(playing, MediaMonitor.AsOfNow(playing, read + freq / 2)); // fresh: as read
        Assert.Equal(120_000, MediaMonitor.AsOfNow(playing, read + 200 * freq)!.PosMs); // not past the end
        var paused = playing with { Playing = false };
        Assert.Same(paused, MediaMonitor.AsOfNow(paused, read + 8 * freq));
        var faster = playing with { PlaybackRate = 2 };
        Assert.Equal(26_000, MediaMonitor.AsOfNow(faster, read + 8 * freq)!.PosMs);
        var live = playing with { DurMs = 0 }; // no length: the panel shows no position
        Assert.Same(live, MediaMonitor.AsOfNow(live, read + 8 * freq));
    }
}
