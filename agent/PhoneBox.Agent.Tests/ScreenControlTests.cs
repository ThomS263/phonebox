using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The Camera widget as this computer's mouse and keyboard, behind its own switch.</summary>
[Collection("Mouse sink")] // KeySender.TestMouseSink and DisplayLayout.Fake are static, like in TrackpadTests
public sealed class ScreenControlTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-screenctl-{Guid.NewGuid():N}.json");
    private readonly List<KeySender.MouseCall> _calls = [];
    private readonly List<string> _typed = [];
    private readonly List<string> _keys = [];

    // a 2560x1440 main display with a 1920x1080 one to its left
    private static readonly DisplayRect Main = new(0, 0, 2560, 1440), Left = new(-1920, 360, 1920, 1080);

    public ScreenControlTests()
    {
        KeySender.TestMouseSink = call => _calls.Add(call);
        DisplayLayout.Fake = () => [Main, Left];
        DisplayLayout.ForgetShown();
        CameraFeeds.ControlSupported = true; // these run on every system
    }

    public void Dispose()
    {
        KeySender.TestMouseSink = null;
        DisplayLayout.Fake = null;
        DisplayLayout.ForgetShown();
        CameraFeeds.ControlSupported = OperatingSystem.IsWindows();
        File.Delete(_path);
        File.Delete(_path + ".bak");
    }

    private ConfigStore Store(bool control = true, bool desktop = true, string camera = "screen0001", bool wifi = true)
    {
        File.WriteAllText(_path, $$$"""
            {"cameras":{"desktop":{{{(desktop ? "true" : "false")}}},"desktopOverWifi":{{{(wifi ? "true" : "false")}}},
              "sources":[{"id":"screen0001","kind":"desktop","name":""},{"id":"cam000001","name":"Door","url":"rtsp://10.0.0.3/a"}]},
             "pages":[{"id":"p","title":"P","widgets":[
               {"id":"s","type":"camera","x":0,"y":0,"w":4,"h":3,"options":{"camera":"{{{camera}}}","control":{{{(control ? "true" : "false")}}}}},
               {"id":"d","type":"dictate","x":4,"y":0,"w":4,"h":3,"options":{"control":true}}]}]}
            """);
        return new ConfigStore(_path);
    }

    private Dictation Typing(ConfigStore store) => new(store, NullLogger<Dictation>.Instance)
    {
        TypeText = (text, _) => { _typed.Add(text); return true; },
        SendCombo = combo => { _keys.Add(string.Join("+", combo)); return true; },
        Focused = () => new FocusedApp("notepad", false),
        CheckElevation = false,
    };

    [Fact]
    public void DisplaysAreTheMainOneFirstThenLeftToRight()
    {
        Assert.Equal([Main, Left], DisplayLayout.Order([(Left, false), (Main, true)]));
        Assert.Equal(Main, DisplayLayout.Area(1));
        Assert.Equal(Left, DisplayLayout.Area(2));
        Assert.Null(DisplayLayout.Area(3));
        // 0 is the whole desktop, the bounding box of every display
        Assert.Equal(new DisplayRect(-1920, 0, 4480, 1440), DisplayLayout.Area(0));
    }

    [Fact]
    public void ATouchPointsAtThatSpotOfTheDisplayShown()
    {
        DisplayLayout.Show(null, 1, Main);
        DisplayLayout.Show(null, 2, Left);
        DisplayLayout.Show(null, 0, DisplayLayout.Area(0));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.25, 1));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0, 1, 2));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 1, 1, 0));
        Assert.Equal([new("moveto", 1280, 360, 0), new("moveto", -1920, 1439, 0), new("moveto", 2559, 1439, 0)], _calls);
    }

    [Fact]
    public void APointOutsideThePictureStaysOnItsEdge()
    {
        DisplayLayout.Show(null, 1, Main);
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, -3, 7, 1));
        Assert.Equal([new KeySender.MouseCall("moveto", 0, 1439, 0)], _calls);
    }

    [Fact]
    public void ADisplayThatIsGoneIsReadOnTheWholeDesktopLikeItsPicture()
    {
        DisplayLayout.Show(null, 3, DisplayLayout.Area(0));
        DisplayLayout.Show(null, 0, DisplayLayout.Area(0));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 3));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 0));
        Assert.Equal(2, _calls.Count);
        Assert.Equal(_calls[1], _calls[0]);
    }

    [Fact]
    public void NoMoveForANumberThatIsNotOrWithNoDisplayLeft()
    {
        DisplayLayout.Show(null, 1, Main);
        DisplayLayout.Show(null, 0, DisplayLayout.Area(0));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, double.NaN, 0.5, 1));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, null, 1));
        DisplayLayout.Fake = () => [];
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 0));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 3));
        Assert.Empty(_calls);
    }

    [Fact]
    public void OnlyACameraOnTheDesktopWithItsSwitchControlsTheComputer()
    {
        Assert.True(TrackpadHandler.IsAllowed(Store().Get(), CameraRoute.Usb));
        Assert.False(TrackpadHandler.IsAllowed(Store(control: false).Get(), CameraRoute.Usb));
        // the screen switch off: nothing on show, nothing to control
        Assert.False(TrackpadHandler.IsAllowed(Store(desktop: false).Get(), CameraRoute.Usb));
        // an IP camera is not this computer
        Assert.False(TrackpadHandler.IsAllowed(Store(camera: "cam000001").Get(), CameraRoute.Usb));
    }

    [Fact]
    public async Task TheScreensWifiSwitchAppliesToControlToo()
    {
        var typing = Typing(Store(wifi: false));
        typing.ReadClipboard = () => ("secret", false);
        Assert.Equal(403, typing.CopyFromComputer(null, "p/s", CameraRoute.Wifi).Status);
        Assert.Equal(403, (await typing.TypeAsync(null, "p/s", "x", default, CameraRoute.Wifi)).Status);
        Assert.Equal(403, (await typing.PressAsync(null, "p/s", "enter", null, default, CameraRoute.Wifi)).Status);
        Assert.Equal(403, (await typing.PasteAsync(null, "p/s", "x", default, CameraRoute.Wifi)).Status);
        Assert.False(TrackpadHandler.IsAllowed(Store(wifi: false).Get(), CameraRoute.Wifi));
        Assert.Empty(_typed);
        // the cable still controls it
        Assert.Equal(200, typing.CopyFromComputer(null, "p/s", CameraRoute.Usb).Status);
        Assert.True(TrackpadHandler.IsAllowed(Store(wifi: false).Get(), CameraRoute.Usb));
    }

    [Fact]
    public void OnlyAPhoneThatShowsTheCameraMovesThePointer()
    {
        var cfg = Store().Get();
        cfg.Pages.Add(new PageConfig { Id = "other", Title = "Other" });
        cfg.Phones = [new PhoneConfig { Id = "with", Pages = ["p"] }, new PhoneConfig { Id = "without", Pages = ["other"] }];
        Assert.True(TrackpadHandler.IsAllowed(cfg, CameraRoute.Usb, "with"));
        Assert.False(TrackpadHandler.IsAllowed(cfg, CameraRoute.Usb, "without"));
    }

    [Fact]
    public async Task NothingIsControlledWhereTheScreenCannotBeShown()
    {
        // a config edited by hand on macOS or Linux
        CameraFeeds.ControlSupported = false;
        var store = Store();
        var typing = Typing(store);
        typing.ReadClipboard = () => throw new InvalidOperationException("read");
        Assert.Equal(403, typing.CopyFromComputer(null, "p/s").Status);
        Assert.Equal(403, (await typing.PasteAsync(null, "p/s", "x", default)).Status);
        Assert.Equal(403, (await typing.PressAsync(null, "p/s", "enter", null, default)).Status);
        Assert.Equal(403, (await typing.TypeAsync(null, "p/s", "x", default)).Status);
        Assert.False(TrackpadHandler.IsAllowed(store.Get(), CameraRoute.Usb));
        Assert.Empty(_keys);
        Assert.Empty(_typed);
    }

    [Fact]
    public void AButtonHeldWhenTheSwitchGoesOffIsStillLetGo()
    {
        var store = Store();
        TrackpadHandler.ProcessPayload("{\"type\":\"mousedown\"}"u8, store);
        CameraFeeds.ControlSupported = false;
        TrackpadHandler.ProcessPayload("{\"type\":\"click\"}"u8, store);
        TrackpadHandler.ProcessPayload("{\"type\":\"mouseup\"}"u8, store);
        TrackpadHandler.ProcessPayload("{\"type\":\"mouseup\"}"u8, store); // nothing held any more
        Assert.Equal(["mouseDown", "mouseUp"], _calls.Select(c => c.Action));
    }

    private static async Task<int> Post(ConfigStore store, string device, string type)
    {
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddSingleton(store).BuildServiceProvider(),
        };
        var body = System.Text.Encoding.UTF8.GetBytes($"{{\"type\":\"{type}\"}}");
        ctx.Request.Method = "POST";
        ctx.Request.Headers["X-PhoneBox-Device"] = device;
        ctx.Request.ContentLength = body.Length;
        ctx.Request.Body = new MemoryStream(body);
        await TrackpadHandler.HandleEndpoint(ctx);
        return ctx.Response.StatusCode;
    }

    [Fact]
    public async Task OverUsbToo_OnlyThePhoneHoldingTheButtonLetsGoOfIt()
    {
        // every event is a POST of its own there
        var store = Store();
        Assert.Equal(200, await Post(store, "a", "mousedown"));
        CameraFeeds.ControlSupported = false;
        Assert.Equal(403, await Post(store, "a", "click"));
        Assert.Equal(403, await Post(store, "b", "mouseup"));
        Assert.Equal(200, await Post(store, "a", "mouseup"));
        Assert.Equal(403, await Post(store, "a", "mouseup"));
        Assert.Equal(["mouseDown", "mouseUp"], _calls.Select(c => c.Action));
    }

    [Fact]
    public void ATapOnAPictureOfTheOldDisplaysDoesNothing()
    {
        void Send(string type, string phone = "a") => TrackpadHandler.Execute(new TrackpadPayload(type, null, 0.5, 0.5, 2), deviceId: phone);
        DisplayLayout.Show("a", 2, Left);
        Send("moveto"); Send("click");
        Assert.Equal(2, _calls.Count);
        var moved = Left with { X = 2560, Y = 0 };
        DisplayLayout.Fake = () => [Main, moved];
        Send("moveto"); Send("mousedown"); Send("rightClick"); Send("click");
        Assert.Equal(2, _calls.Count);
        // another phone, whose picture is of now, is not held back
        DisplayLayout.Show("b", 2, moved);
        DisplayLayout.Show("b", 2, moved);
        Send("moveto", "b"); Send("click", "b");
        Assert.Equal(4, _calls.Count);
        Send("click", "a");
        Assert.Equal(4, _calls.Count);
        DisplayLayout.Show("a", 2, moved);
        Send("moveto"); Send("click");
        Assert.Equal(6, _calls.Count);
    }

    [Fact]
    public void ATapWithoutARecordedLayoutDoesNothing()
    {
        Assert.Null(DisplayLayout.Touched("a", 1));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 1), deviceId: "a");
        TrackpadHandler.Execute(new TrackpadPayload("click", null, null, null, null), deviceId: "a");
        Assert.Empty(_calls);

        DisplayLayout.Show("a", 1, Main);
        Assert.Equal(Main, DisplayLayout.Touched("a", 1));
        // once the table is cleared (or evicted), the missing record is rejected rather than assumed current
        DisplayLayout.ForgetShown();
        Assert.Null(DisplayLayout.Touched("a", 1));
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 1), deviceId: "a");
        TrackpadHandler.Execute(new TrackpadPayload("click", null, null, null, null), deviceId: "a");
        Assert.Empty(_calls);

        DisplayLayout.Show("a", 1, Main);
        TrackpadHandler.Execute(new TrackpadPayload("moveto", null, 0.5, 0.5, 1), deviceId: "a");
        TrackpadHandler.Execute(new TrackpadPayload("click", null, null, null, null), deviceId: "a");
        Assert.Equal(2, _calls.Count);
    }

    [Fact]
    public async Task ClosingAnotherPhonesSocketDoesNotReleaseAHeldButton()
    {
        var store = Store();
        var holder = new FakeSocket(["{\"type\":\"mousedown\"}"]);
        var bystander = new FakeSocket([]);
        var holderTask = TrackpadHandler.HandleWebSocketAsync(holder, store, null, default, deviceId: "holder");
        await holder.Drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["mouseDown"], _calls.Select(c => c.Action));

        // another phone's socket opens and closes: the holder's drag stays held
        bystander.CloseNow();
        await TrackpadHandler.HandleWebSocketAsync(bystander, store, null, default, deviceId: "other");
        Assert.Equal(["mouseDown"], _calls.Select(c => c.Action));

        // closing the holding socket itself releases the button
        holder.CloseNow();
        await holderTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["mouseDown", "mouseUp"], _calls.Select(c => c.Action));

        // an HTTP fallback press (no socket owner) is still released when that same phone's socket closes,
        // but never when an unrelated phone's socket closes
        _calls.Clear();
        Assert.Equal(200, await Post(store, "holder", "mousedown"));
        var otherFallback = new FakeSocket([]);
        otherFallback.CloseNow();
        await TrackpadHandler.HandleWebSocketAsync(otherFallback, store, null, default, deviceId: "other");
        Assert.Equal(["mouseDown"], _calls.Select(c => c.Action));

        var holderReconnect = new FakeSocket([]);
        holderReconnect.CloseNow();
        await TrackpadHandler.HandleWebSocketAsync(holderReconnect, store, null, default, deviceId: "holder");
        Assert.Equal(["mouseDown", "mouseUp"], _calls.Select(c => c.Action));
    }

    private sealed class FakeSocket(IEnumerable<string> messages) : System.Net.WebSockets.WebSocket
    {
        private readonly Queue<byte[]> _inbox = new(messages.Select(System.Text.Encoding.UTF8.GetBytes));
        private readonly TaskCompletionSource _close = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private System.Net.WebSockets.WebSocketState _state = System.Net.WebSockets.WebSocketState.Open;
        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void CloseNow() => _close.TrySetResult();

        public override System.Net.WebSockets.WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override System.Net.WebSockets.WebSocketState State => _state;
        public override string? SubProtocol => null;
        public override void Abort() => _state = System.Net.WebSockets.WebSocketState.Aborted;
        public override Task CloseAsync(System.Net.WebSockets.WebSocketCloseStatus s, string? d, CancellationToken ct) { _state = System.Net.WebSockets.WebSocketState.Closed; return Task.CompletedTask; }
        public override Task CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus s, string? d, CancellationToken ct) { _state = System.Net.WebSockets.WebSocketState.Closed; return Task.CompletedTask; }
        public override void Dispose() { }
        public override Task SendAsync(ArraySegment<byte> b, System.Net.WebSockets.WebSocketMessageType t, bool e, CancellationToken ct) => Task.CompletedTask;
        public override async Task<System.Net.WebSockets.WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            if (_inbox.Count > 0)
            {
                var bytes = _inbox.Dequeue();
                bytes.CopyTo(buffer.Array!, buffer.Offset);
                return new(bytes.Length, System.Net.WebSockets.WebSocketMessageType.Text, true);
            }
            Drained.TrySetResult();
            await _close.Task.WaitAsync(ct);
            _state = System.Net.WebSockets.WebSocketState.CloseReceived;
            return new(0, System.Net.WebSockets.WebSocketMessageType.Close, true);
        }
    }

    [Fact]
    public void APasswordManagersCopyStaysOnTheComputer()
    {
        var typing = Typing(Store());
        typing.ReadClipboard = () => ("", true);
        var (status, text, error) = typing.CopyFromComputer(null, "p/s", CameraRoute.Usb);
        Assert.Equal(403, status);
        Assert.Null(text);
        Assert.Contains("private", error);
    }

    [Fact]
    public void TheVideoNeedsTheControlOptionAndThePicturesRules()
    {
        // each store is written to the same file, so each is made only when its turn comes
        foreach (var (make, route, status) in new (Func<ConfigStore>, CameraRoute, int)[] {
            (() => Store(), CameraRoute.Usb, 200), (() => Store(control: false), CameraRoute.Usb, 403),
            (() => Store(wifi: false), CameraRoute.Wifi, 403), (() => Store(desktop: false), CameraRoute.Usb, 403) })
        {
            var store = make();
            using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
                () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
            Assert.Equal(status, new ScreenVideo(store, feeds, NullLogger<ScreenVideo>.Instance).Allowed(null, "p/s", route).Status);
        }
    }

    [Fact]
    public async Task AnEncoderProbeThatFoundNothingIsTriedAgainLater()
    {
        var store = Store();
        using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
            () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        long now = 0;
        var probes = 0;
        var works = false;
        var video = new ScreenVideo(store, feeds, NullLogger<ScreenVideo>.Instance)
        {
            Probe = (_, _) => { Interlocked.Increment(ref probes); return works; },
            Now = () => now,
        };
        Assert.Null(await video.Encoder("ffmpeg"));
        var tried = probes;
        Assert.Null(await video.Encoder("ffmpeg")); // remembered for a while: no probe on every request
        Assert.Equal(tried, probes);
        works = true;
        now += ScreenVideo.RetryProbeMs;
        Assert.NotNull(await video.Encoder("ffmpeg"));
        Assert.True(probes > tried);
    }

    [Fact]
    public async Task NoCaptureStartsOnceTheScreenMayNoLongerBeShown()
    {
        var store = Store(desktop: false);
        using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
            () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        var video = new ScreenVideo(store, feeds, NullLogger<ScreenVideo>.Instance);
        var res = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        // a program that does not exist: starting it would throw, so Refused means nothing was launched
        var ran = await video.Run(Path.Combine(Path.GetTempPath(), "no-such-ffmpeg-" + Guid.NewGuid().ToString("N") + ".exe"),
            [], res, () => video.Allowed(null, "p/s", CameraRoute.Usb).Status == 200, default);
        Assert.Equal(ScreenVideo.Ran.Refused, ran);
    }

    // writes once, so it surely ran, and hangs
    private static readonly (string File, string[] Args) Stalls = OperatingSystem.IsWindows()
        ? ("powershell.exe", ["-NoProfile", "-Command", "[Console]::Out.Write('x'); [Console]::Out.Flush(); Start-Sleep 60"])
        : ("sh", ["-c", "printf x; sleep 60"]);

    // a program that keeps running and writes nothing
    private static readonly (string File, string[] Args) Silent = OperatingSystem.IsWindows()
        ? ("powershell.exe", ["-NoProfile", "-Command", "Start-Sleep 60"]) : ("sleep", ["60"]);

    private static ScreenVideo Video(ConfigStore store, CameraFeeds feeds) =>
        new(store, feeds, NullLogger<ScreenVideo>.Instance) { StartMs = 500, IdleMs = 500 };

    [Fact]
    public async Task ACaptureThatStopsWritingIsEnded()
    {
        var store = Store();
        using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
            () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        var video = Video(store, feeds);
        video.StartMs = 40_000;
        var ran = video.Run(Stalls.File, Stalls.Args, new Microsoft.AspNetCore.Http.DefaultHttpContext().Response, () => true, default);
        Assert.Equal(ScreenVideo.Ran.Sent, await ran.WaitAsync(TimeSpan.FromSeconds(45)));
    }

    [Fact]
    public async Task AViewerThatStopsReadingEndsTheStream()
    {
        var store = Store();
        using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
            () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        var video = Video(store, feeds);
        video.StartMs = 40_000;
        video.IdleMs = 300;
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var body = new BlockingBody();
        ctx.Response.Body = body;
        var ran = video.Run(Stalls.File, Stalls.Args, ctx.Response, () => true, default);
        Assert.Equal(ScreenVideo.Ran.TimedOut, await ran.WaitAsync(TimeSpan.FromSeconds(45)));
        Assert.True(body.WriteCanceled);
    }

    [Fact]
    public void AnUnpluggedDisplayEndsTheStreamWhenTheDesktopBoundsChange()
    {
        var shown = DisplayLayout.Area(3); // unplugged: falls back to the whole desktop
        var visible = shown ?? DisplayLayout.Area(0);
        Assert.Null(shown);
        Assert.True(ScreenVideo.SameLayout(3, shown, visible));
        // another display is unplugged: display 3 is still absent, but the fallback desktop bounds changed
        DisplayLayout.Fake = () => [Main];
        Assert.False(ScreenVideo.SameLayout(3, shown, visible));
        // display 3 comes back: the fallback stream must also end to switch to it
        DisplayLayout.Fake = () => [Main, Left, new DisplayRect(2560, 0, 1920, 1080)];
        Assert.False(ScreenVideo.SameLayout(3, shown, visible));
    }

    private sealed class BlockingBody : Stream
    {
        public bool WriteCanceled { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin or) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { WriteCanceled = true; throw; }
        }
    }

    [Fact]
    public async Task APhoneThatOpensTheVideoAgainTakesThePlaceOfItsOwnBefore()
    {
        var ffmpeg = Path.GetTempFileName();
        using var probing = new ManualResetEventSlim();
        try
        {
            var store = Store();
            using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
                () => 1_000_000, () => ffmpeg, timer: false, desktopSupported: true);
            store.Get().Cameras.Ffmpeg = ffmpeg;
            var video = Video(store, feeds);
            video.Probe = (_, _) => { probing.Wait(); return false; };
            (Task Ends, Microsoft.AspNetCore.Http.HttpResponse Answer) Watch(string phone)
            {
                var res = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
                return (video.Stream(res, phone, "p/s", CameraRoute.Usb, 1, 0, () => true, default), res);
            }
            var first = Watch("a");
            var second = Watch("a");
            await first.Ends.WaitAsync(TimeSpan.FromSeconds(10));
            var other = Watch("b");
            var third = Watch("a");
            await second.Ends.WaitAsync(TimeSpan.FromSeconds(10));
            // two phones hold both places: a third one is told so
            var late = Watch("c");
            await late.Ends.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(503, late.Answer.StatusCode);
            Assert.False(other.Ends.IsCompleted);
            Assert.False(third.Ends.IsCompleted);
            probing.Set();
            await Task.WhenAll(other.Ends, third.Ends).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { probing.Set(); File.Delete(ffmpeg); }
    }

    [Fact]
    public async Task AViewerThatLeavesDuringTheEncoderProbeFreesItsPlace()
    {
        var ffmpeg = Path.GetTempFileName();
        using var probing = new ManualResetEventSlim();
        try
        {
            var store = Store();
            using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
                () => 1_000_000, () => ffmpeg, timer: false, desktopSupported: true);
            store.Get().Cameras.Ffmpeg = ffmpeg;
            var video = Video(store, feeds);
            video.Probe = (_, _) => { probing.Wait(); return false; };
            Task Watch(CancellationToken ct) => video.Stream(new Microsoft.AspNetCore.Http.DefaultHttpContext().Response, null, "p/s",
                CameraRoute.Usb, 1, 0, () => true, ct);
            using var gone = new CancellationTokenSource();
            var first = Enumerable.Range(0, ScreenVideo.MaxStreams).Select(_ => Watch(gone.Token)).ToArray();
            gone.Cancel();
            foreach (var t in first) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.WaitAsync(TimeSpan.FromSeconds(10)));
            // the next one waits for the same probe instead of being told "busy"
            var next = Watch(default);
            await Task.Delay(100);
            Assert.False(next.IsCompleted);
            probing.Set();
            await next.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { probing.Set(); File.Delete(ffmpeg); }
    }

    [Fact]
    public async Task ADisconnectedPhoneOrAMovedDisplayEndsTheStream()
    {
        var store = Store();
        using var feeds = new CameraFeeds(store, NullLogger<CameraFeeds>.Instance, (_, _, _, _) => new Run(),
            () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        var video = Video(store, feeds);
        video.StartMs = 60_000;
        var asked = 0;
        var ran = video.Run(Silent.File, Silent.Args, new Microsoft.AspNetCore.Http.DefaultHttpContext().Response, () => asked++ == 0, default);
        Assert.Equal(ScreenVideo.Ran.Refused, await ran.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void EachDisplayIsAFeedOfItsOwnCapturingOnlyThatDisplay()
    {
        var areas = new List<DisplayRect?>();
        using var feeds = new CameraFeeds(Store(), NullLogger<CameraFeeds>.Instance, (_, _, area, _) =>
        {
            areas.Add(area);
            return new Run();
        }, () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        Assert.Equal("starting", feeds.Frame(null, "p/s", display: 2).State);
        Assert.Equal("starting", feeds.Frame(null, "p/s", display: 0).State);
        Assert.Equal("starting", feeds.Frame(null, "p/s", display: 2).State);
        // an unplugged display shows the whole desktop: the feed that already runs for it
        Assert.Equal("starting", feeds.Frame(null, "p/s", display: 9).State);
        Assert.Equal([Left, null], areas);
    }

    [Fact]
    public void ADisplayNobodyWatchesAnyMoreIsLetGoOfAtOnce()
    {
        var runs = new List<Run>();
        using var feeds = new CameraFeeds(Store(), NullLogger<CameraFeeds>.Instance, (_, _, _, _) =>
        {
            var r = new Run();
            runs.Add(r);
            return r;
        }, () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        feeds.Frame("a", "p/s", display: 1);
        feeds.Frame("a", "p/s", display: 2);
        Assert.True(runs[0].Disposed);
        feeds.Frame("b", "p/s", display: 2);
        feeds.Frame("a", "p/s", display: 1);
        Assert.False(runs[1].Disposed); // the other phone still shows it
    }

    [Fact]
    public void AFeedStartsOverWhenItsDisplayMoves()
    {
        var runs = new List<Run>();
        using var feeds = new CameraFeeds(Store(), NullLogger<CameraFeeds>.Instance, (_, _, _, _) =>
        {
            var r = new Run();
            runs.Add(r);
            return r;
        }, () => 1_000_000, () => "ffmpeg", timer: false, desktopSupported: true);
        feeds.Frame(null, "p/s", display: 2);
        DisplayLayout.Fake = () => [Main, Left with { X = 2560, Y = 0 }];
        feeds.Frame(null, "p/s", display: 2);
        Assert.Equal(2, runs.Count);
        Assert.True(runs[0].Disposed);
    }

    [Fact]
    public void FfmpegCapturesOnlyTheDisplayAsked()
    {
        var args = CameraFeeds.Arguments(new CameraSource { Kind = CameraFeeds.DesktopKind, Fps = 5 }, Left);
        var input = Array.IndexOf(args, "-i");
        Assert.Equal(["-offset_x", "-1920", "-offset_y", "360", "-video_size", "1920x1080", "-i", "desktop"], args[(input - 6)..(input + 2)]);
        // an RTSP camera never gets a region
        Assert.DoesNotContain("-offset_x", CameraFeeds.Arguments(new CameraSource { Url = "rtsp://10.0.0.3/a" }, Left));
    }

    [Fact]
    public async Task TheScreensKeyboardTypesTheTextAsItIs()
    {
        var typing = Typing(Store());
        Assert.Equal((200, (string?)null), await typing.TypeAsync(null, "p/s", "a  b", default));
        Assert.Equal((200, (string?)null), await typing.TypeAsync(null, "p/s", " ", default));
        // no trailing space and no collapsed spaces, unlike a dictation; control characters still never get through
        Assert.Equal(["a  b", " "], _typed);
        Assert.Equal((400, "nothing to type"), await typing.TypeAsync(null, "p/s", "\n", default));
    }

    [Fact]
    public async Task TheScreensKeyboardHasTheComputersKeys()
    {
        var typing = Typing(Store());
        foreach (var (key, mods) in new[] { ("c", "ctrl"), ("win", ""), ("delete", ""), ("f5", ""), ("r", "win"), ("7", "") })
            Assert.Equal((200, (string?)null), await typing.PressAsync(null, "p/s", key, mods, default));
        Assert.Equal(["ctrl+c", "win", "delete", "f5", "win+r", "7"], _keys);
        Assert.Equal(400, (await typing.PressAsync(null, "p/s", "f13", null, default)).Status);
        Assert.Equal(400, (await typing.PressAsync(null, "p/s", "ctrl", "ctrl", default)).Status);
        // the dictation widget keeps its own short list
        Assert.Equal(400, (await typing.PressAsync(null, "p/d", "c", "ctrl", default)).Status);
        Assert.Equal(400, (await typing.PressAsync(null, "p/d", "win", null, default)).Status);
    }

    [Fact]
    public async Task NoTypingWithoutTheCamerasSwitchOrTheScreen()
    {
        Assert.Equal(403, (await Typing(Store(control: false)).TypeAsync(null, "p/s", "x", default)).Status);
        Assert.Equal(403, (await Typing(Store(desktop: false)).PressAsync(null, "p/s", "enter", null, default)).Status);
        Assert.Equal(403, (await Typing(Store(camera: "cam000001")).TypeAsync(null, "p/s", "x", default)).Status);
        Assert.Empty(_typed);
        Assert.Empty(_keys);
    }

    [Fact]
    public async Task TheClipboardGoesBothWaysForTheScreenOnly()
    {
        var clipboard = "from the computer";
        var typing = Typing(Store());
        typing.ReadClipboard = () => (clipboard, false);
        typing.WriteClipboard = text => clipboard = text;
        Assert.Equal((200, "from the computer", (string?)null), typing.CopyFromComputer(null, "p/s"));
        Assert.Equal((200, (string?)null), await typing.PasteAsync(null, "p/s", "from the phone\nline two", default));
        // put on the clipboard as it is, line breaks and all, then pasted with the platform's shortcut
        Assert.Equal("from the phone\nline two", clipboard);
        Assert.Equal([OperatingSystem.IsMacOS() ? "win+v" : "ctrl+v"], _keys);
        Assert.Equal(400, (await typing.PasteAsync(null, "p/s", "", default)).Status);
        Assert.Equal(413, (await typing.PasteAsync(null, "p/s", new string('x', Dictation.MaxClipboard + 1), default)).Status);
    }

    [Fact]
    public async Task APasteGivenUpWhileTheClipboardWasWrittenPressesNothing()
    {
        using var cts = new CancellationTokenSource();
        var typing = Typing(Store());
        typing.WriteClipboard = _ => cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => typing.PasteAsync(null, "p/s", "x", cts.Token));
        Assert.Empty(_keys);
    }

    [Fact]
    public async Task NoClipboardForTheDictationWidgetOrWithoutControl()
    {
        // each store is written to the same file, so each is made only when its turn comes
        foreach (var (make, widget) in new (Func<ConfigStore>, string)[] { (() => Store(), "p/d"), (() => Store(control: false), "p/s"),
            (() => Store(camera: "cam000001"), "p/s") })
        {
            var typing = Typing(make());
            typing.ReadClipboard = () => throw new InvalidOperationException("read");
            typing.WriteClipboard = _ => throw new InvalidOperationException("written");
            Assert.Equal(403, typing.CopyFromComputer(null, widget).Status);
            Assert.Equal(403, (await typing.PasteAsync(null, widget, "x", default)).Status);
        }
        Assert.Empty(_keys);
    }

    [Fact]
    public void AVideoLevelSetsTheSizeTheRateAndTheFrameRate()
    {
        string[] mf = ["-c:v", "h264_mf", "-hw_encoding", "1", "-scenario", "display_remoting", "-b:v", "8M", "-g", "60"];
        var top = ScreenVideo.Arguments(null, 0, mf, 0);
        // held to 1920x1080, or 1080x1920 for an upright display
        Assert.Contains("scale=w='min(iw,if(gte(iw,ih),1920,1080))':h='min(ih,if(gte(iw,ih),1080,1920))'", string.Join(' ', top));
        Assert.Equal("8000k", top[Array.IndexOf(top, "-b:v") + 1]);
        var last = ScreenVideo.Arguments(null, 0, mf, ScreenVideo.Levels.Length - 1);
        var joined = string.Join(' ', last);
        Assert.Contains("if(gte(iw,ih),960,540)", joined);
        Assert.Contains("framerate=20", joined);
        Assert.Equal("1000k", last[Array.IndexOf(last, "-b:v") + 1]);
        Assert.Equal("1000k", last[Array.IndexOf(last, "-maxrate") + 1]);
        Assert.Equal("40", last[Array.IndexOf(last, "-g") + 1]);
        // x264 keeps its quality mode, held under the level's rate
        string[] x264 = ["-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-crf", "26", "-g", "60"];
        var capped = ScreenVideo.ForLevel(x264, 2);
        Assert.DoesNotContain("-b:v", capped);
        Assert.Equal("2000k", capped[Array.IndexOf(capped, "-maxrate") + 1]);
        Assert.Equal("1000k", capped[Array.IndexOf(capped, "-bufsize") + 1]);
        // a level out of range is the nearest one
        Assert.Equal<string>(ScreenVideo.ForLevel(mf, 0), ScreenVideo.ForLevel(mf, -3));
        Assert.Equal("8M", mf[7]); // not changed in place
    }

    [Fact]
    public void TheAppsOwnPlayerGetsEachFrameWithoutWaitingForTheNext()
    {
        string[] mf = ["-c:v", "h264_mf", "-b:v", "8M", "-g", "60"];
        Assert.EndsWith("-f flv pipe:1", string.Join(' ', ScreenVideo.Arguments(null, 0, mf, 0, flv: true)));
        Assert.EndsWith("frag_every_frame -f mp4 pipe:1", string.Join(' ', ScreenVideo.Arguments(null, 0, mf, 0)));
        // NVENC keeps finished frames back unless told not to
        if (ScreenVideo.Candidates(60).FirstOrDefault(e => e[1] == "h264_nvenc") is { } nvenc)
            Assert.Equal("0", nvenc[Array.IndexOf(nvenc, "-delay") + 1]);
    }

    private sealed class Run : ICameraRun
    {
        public bool HasEnded => false;
        public string? LastError => null;
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }
}

[Collection("Macro recorders")] // Clipboard.TestBackend is static, like in ClipboardHistoryTests
public sealed class ScreenClipboardTests
{
    private sealed class Recorder : Clipboard.IBackend
    {
        public bool? Sensitive;
        public string? Get() => "";
        public void Set(string text, bool sensitive) => Sensitive = sensitive;
    }

    [Fact]
    public void ThePhonesTextIsPutOnTheClipboardAsSensitive()
    {
        var clip = new Recorder();
        Clipboard.TestBackend = clip;
        try
        {
            new Dictation(new ConfigStore(Path.Combine(Path.GetTempPath(), "pb-" + Guid.NewGuid().ToString("N") + ".json")),
                NullLogger<Dictation>.Instance).WriteClipboard("a password");
            Assert.True(clip.Sensitive);
        }
        finally { Clipboard.TestBackend = null; }
    }
}
