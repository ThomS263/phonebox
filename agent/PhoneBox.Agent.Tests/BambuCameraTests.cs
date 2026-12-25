using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// A Bambu Lab printer's camera: the stream's address, what ffmpeg is told, the states, who may ask for a picture, when
/// it stops, and the printer's own stream on port 6000 against a printer that stands in for one inside the test process.
/// Nothing here reaches a network but the loopback.
/// </summary>
public sealed class BambuCameraTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-bambu-camera-{Guid.NewGuid():N}.json");
    private const string Code = "12345678";
    private const string Host = "127.0.0.1";
    private const string Serial = "01P00A123456789";

    public void Dispose() { File.Delete(_path); File.Delete(_path + ".bak"); }

    private static byte[] Jpeg(byte fill, int size = 16)
    {
        var b = new byte[size];
        b[0] = 0xFF; b[1] = 0xD8;
        for (var i = 2; i < size - 2; i++) b[i] = fill;
        b[^2] = 0xFF; b[^1] = 0xD9;
        return b;
    }

    /// <summary>The settings: a printer on the local network and, unless it is left out, a Bambu widget on an enabled page.</summary>
    private ConfigStore Store(string camera = "snapshot", bool pageEnabled = true, string? code = Code, string host = Host,
        string widgetPrinter = "X2D", bool withLive = false)
    {
        var live = withLive ? @",{""id"":""l"",""type"":""bambu"",""x"":0,""y"":4,""w"":4,""h"":3,""options"":{""camera"":""live"",""printer"":""X2D""}}" : "";
        File.WriteAllText(_path, $$$"""
            {"bambu":{"enabled":true,"printers":[{"name":"X2D","host":"{{{host}}}","serial":"{{{Serial}}}","accessCode":"{{{code ?? ""}}}"}]},
             "pages":[{"id":"p","title":"P","enabled":{{{(pageEnabled ? "true" : "false")}}},"widgets":[{"id":"w","type":"bambu","x":0,"y":0,"w":4,"h":3,"options":{"camera":"{{{camera}}}","printer":"{{{widgetPrinter}}}"}}{{{live}}}]},
                      {"id":"q","title":"Q","widgets":[{"id":"c","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}
            """);
        return new ConfigStore(_path);
    }

    /// <summary>Waits until the agent has started its streams: the printer's address is checked first, so it takes a moment.</summary>
    private static async Task WaitForRuns(List<(FakeRun Run, Action<byte[]> Frame, string[] Args)> runs, int count)
    {
        for (var i = 0; i < 200 && runs.Count < count; i++) await Task.Delay(25);
    }

    private sealed class FakeRun : ICameraRun
    {
        public bool HasEnded { get; set; }
        public string? LastError { get; set; }
        private volatile bool _disposed;
        public bool Disposed => _disposed;
        public void Dispose() => _disposed = true;
    }

    private (BambuCamera Camera, List<(FakeRun Run, Action<byte[]> Frame, string[] Args)> Runs, Action<int> Advance) Make(ConfigStore store, string? ffmpeg = "ffmpeg", Func<string?, string?>? cameraStream = null, BambuCamera.Resolver? resolve = null, int jpegPort = BambuCamera.JpegPort)
    {
        var runs = new List<(FakeRun, Action<byte[]>, string[])>();
        long now = 1_000_000;
        var camera = new BambuCamera(store, NullLogger<BambuCamera>.Instance, (_, args, onFrame) =>
        {
            var r = new FakeRun();
            runs.Add((r, onFrame, args));
            return r;
        }, () => now, () => ffmpeg, timer: false, cameraStream: cameraStream, resolve: resolve, jpegPort: jpegPort);
        return (camera, runs, ms => now += ms);
    }

    // ---------------------------------------------------------------- the stream

    [Fact]
    public void TheStreamIsThePrintersOwnOnItsPort()
    {
        var url = BambuCamera.Url(new BambuPrinter { Name = "X2D", Host = "192.168.1.20", AccessCode = Code });
        Assert.Equal($"rtsps://bblp:{Code}@192.168.1.20:322/streaming/live/1", url);
    }

    [Fact]
    public void AnIpv6AddressIsWrittenInBrackets()
    {
        var url = BambuCamera.Url(new BambuPrinter { Host = "fd00::20", AccessCode = Code });
        Assert.Equal($"rtsps://bblp:{Code}@[fd00::20]:322/streaming/live/1", url);
    }

    [Fact]
    public async Task AnOldPictureIsNotServedAsTheLiveOne()
    {
        var (camera, runs, advance) = Make(Store());
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        Assert.Single(runs).Frame(Jpeg(1));
        Assert.Equal(200, camera.Frame(null, "p/w", "X2D").Status);
        // the stream sends nothing more: the picture it sent is too old to be shown as live
        advance((int)BambuCamera.FreshMs + 1000);
        var stuck = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((503, "no-picture"), (stuck.Status, stuck.State));
    }

    [Fact]
    public void TheAccessCodeIsEscapedInTheAddress()
    {
        var url = BambuCamera.Url(new BambuPrinter { Host = "192.168.1.20", AccessCode = "a b&c" });
        Assert.Equal("rtsps://bblp:a%20b%26c@192.168.1.20:322/streaming/live/1", url);
    }

    [Fact]
    public void FfmpegIsToldToTakeTheStreamOverTcpAndToSkipThePrintersOwnCertificate()
    {
        var url = "rtsps://bblp:x@10.0.0.2:322/streaming/live/1";
        var args = BambuCamera.Arguments(url, 3);
        Assert.Equal("tcp", args[Array.IndexOf(args, "-rtsp_transport") + 1]);
        Assert.Equal("0", args[Array.IndexOf(args, "-tls_verify") + 1]);
        Assert.Contains(url, args);
        Assert.Contains("mjpeg", args);
        var line = string.Join(' ', args);
        Assert.Contains("fps=3", line);
        // a snapshot asks for fewer pictures than the live view
        Assert.Contains("fps=1", string.Join(' ', BambuCamera.Arguments(url, 1)));
    }

    [Theory]
    [InlineData("[rtsp @ 0x1] method DESCRIBE failed: 401 Unauthorised", "auth")]
    [InlineData("[rtsp @ 0x1] method DESCRIBE failed: 404 Not Found", "liveview")]
    [InlineData("Connection to tcp://10.0.0.9:322 failed: Connection timed out", "unreachable")]
    [InlineData("Connection refused", "unreachable")]
    [InlineData("Invalid data found when processing input", "no-picture")]
    [InlineData(null, "no-picture")]
    // a status number inside a pointer or a port is not a status
    [InlineData("[rtsp @ 0x55d4401a2b0c] Connection refused", "unreachable")]
    [InlineData("Connection to tcp://10.0.0.9:5404 failed: Connection timed out", "unreachable")]
    public void FfmpegsMessagesBecomeAFixedState(string? error, string state) => Assert.Equal(state, BambuCamera.Classify(error));

    [Fact]
    public void TheLogNeverGetsTheAddressOrTheCode()
    {
        var url = BambuCamera.Url(new BambuPrinter { Host = "192.168.1.20", AccessCode = Code });
        var masked = CameraFeeds.Mask($"[rtsp @ 0x1] {url}: 401 Unauthorised", url);
        Assert.DoesNotContain(Code, masked);
        Assert.DoesNotContain("192.168.1.20", masked);
    }

    [Fact]
    public void TheAccessCodeNeverReachesThePhone()
    {
        var pub = JsonSerializer.Serialize(Store().Get().ToPublic());
        Assert.DoesNotContain(Code, pub);
    }

    // ---------------------------------------------------------------- the pictures

    [Fact]
    public async Task ABambuWidgetWithItsCameraOnGetsThePicture()
    {
        var (camera, runs, _) = Make(Store());
        using var _ = camera;
        var first = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((503, "starting"), (first.Status, first.State));
        await WaitForRuns(runs, 1);
        var (run, frame, args) = Assert.Single(runs);
        Assert.Contains($"rtsps://bblp:{Code}@{Host}:322/streaming/live/1", args);
        frame(Jpeg(1));
        var live = camera.Frame("phone1", "p/w", "X2D");
        Assert.Equal(200, live.Status);
        Assert.Equal(Jpeg(1), live.Jpeg);
        // the same phone asking again has nothing new
        Assert.Equal(204, camera.Frame("phone1", "p/w", "X2D").Status);
        // another phone has not had this picture yet
        Assert.Equal(200, camera.Frame("phone2", "p/w", "X2D").Status);
        // a widget that lost its picture asks for it again
        Assert.Equal(200, camera.Frame("phone1", "p/w", "X2D", fresh: true).Status);
        // a panel without a device id (a browser tab) cannot be told apart from another one: it always gets the picture
        Assert.Equal(200, camera.Frame(null, "p/w", "X2D").Status);
        Assert.Equal(200, camera.Frame(null, "p/w", "X2D").Status);
        // asking again does not start a second ffmpeg
        camera.Frame(null, "p/w", "X2D");
        Assert.Single(runs);
    }

    [Fact]
    public async Task ASnapshotAndALiveWidgetShareOneStream()
    {
        var (camera, runs, _) = Make(Store("snapshot", withLive: true));
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        // the live widget asks for the same printer: the stream that runs is not started again
        camera.Frame(null, "p/l", "X2D");
        await Task.Delay(100);
        Assert.Single(runs);
        Assert.Contains("fps=3", string.Join(' ', Assert.Single(runs).Args));
    }

    [Theory]
    [InlineData("off", "p/w", "X2D", 404, "off")]           // the camera option is off
    [InlineData("snapshot", "p/nope", "X2D", 404, "unknown")] // no such widget
    [InlineData("snapshot", "q/c", "X2D", 404, "unknown")]    // a widget, but not a Bambu one
    [InlineData("snapshot", "p/w", "Nope", 404, "notFound")]  // no printer with this name
    public void OnlyABambuWidgetWithItsCameraOnGetsAPicture(string option, string widget, string printer, int status, string state)
    {
        var (camera, runs, _) = Make(Store(option));
        using var _ = camera;
        var answer = camera.Frame(null, widget, printer);
        Assert.Equal((status, state), (answer.Status, answer.State));
        Assert.Empty(runs); // no stream is pulled for a widget that may not have one
    }

    [Fact]
    public async Task OnlyThePrinterTheWidgetNamesIsServed()
    {
        var (camera, runs, _) = Make(Store());
        using var _ = camera;
        // another printer's camera is not served, and nothing is pulled for it
        var other = camera.Frame(null, "p/w", "Y2D");
        Assert.Equal((404, "notFound"), (other.Status, other.State));
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        Assert.Single(runs);
        // the stream goes to the printer the widget names
        Assert.Contains($"{Host}:322", string.Join(' ', Assert.Single(runs).Args));
    }

    [Fact]
    public async Task AWidgetThatNamesNoPrinterHasNoCamera()
    {
        var (camera, runs, _) = Make(Store(widgetPrinter: ""));
        using var _ = camera;
        var answer = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((404, "notFound"), (answer.Status, answer.State));
        await Task.Delay(100);
        Assert.Empty(runs);
    }

    [Fact]
    public void ACameraOptionThatIsNeitherSnapshotNorLiveIsOff()
    {
        var (camera, runs, _) = Make(Store("movie"));
        using var _ = camera;
        var answer = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((404, "off"), (answer.Status, answer.State));
        Assert.Empty(runs);
    }

    [Fact]
    public async Task APrinterOutsideTheLocalNetworkIsNeverSentTheAccessCode()
    {
        // the printer's name resolves to an address on the internet: the camera is refused
        var (camera, runs, _) = Make(Store(), resolve: (_, _) => Task.FromException<BambuPrinter>(new MqttFailure("notLocal")));
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        // the address is checked before anything is sent: the printer is never asked for anything
        var state = "";
        for (var i = 0; i < 100 && state != "notLocal"; i++)
        {
            state = camera.Frame(null, "p/w", "X2D").State;
            if (state == "notLocal") break;
            await Task.Delay(25);
        }
        Assert.Equal("notLocal", state);
        Assert.Empty(runs);
    }

    [Fact]
    public void TheCameraKeepsRunningLongerThanTheSnapshotInterval()
    {
        // the phone asks for a picture every ten seconds: the stream has to outlive that
        Assert.True(BambuCamera.KeepMs > 10_000);
    }

    [Fact]
    public void APictureIsNotBiggerThanFourMegabytes()
    {
        Assert.Equal(4 * 1024 * 1024, BambuJpegStream.MaxPictureBytes);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("code")]
    [InlineData("off")]
    public async Task ASaveThatRemovesThePrinterChangesItsCodeOrSwitchesBambuOffEndsTheStreamAtOnce(string change)
    {
        var store = Store();
        var (camera, runs, _) = Make(store);
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        var run = Assert.Single(runs).Run;
        // a save that changes nothing for this printer keeps the stream
        camera.SettingsSaved();
        Assert.False(run.Disposed);
        var text = File.ReadAllText(_path);
        text = change switch
        {
            "removed" => text.Replace($$"""{"name":"X2D","host":"{{Host}}","serial":"{{Serial}}","accessCode":"{{Code}}"}""", ""),
            "code" => text.Replace(Code, "87654321"),
            _ => text.Replace("""{"enabled":true""", """{"enabled":false"""),
        };
        Assert.NotEqual(File.ReadAllText(_path), text);
        File.WriteAllText(_path, text);
        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddSeconds(5));
        camera.SettingsSaved();
        Assert.True(run.Disposed); // at once, not when the 30 s lease runs out
    }

    [Fact]
    public async Task AStreamThatBringsNoPictureIsTriedAgain()
    {
        var (camera, runs, advance) = Make(Store());
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        var first = Assert.Single(runs).Run;
        // the handshake hangs: no picture comes
        advance((int)BambuCamera.FirstFrameMs + 1000);
        camera.Tick();
        Assert.True(first.Disposed);
        // and the stream is started again after the wait
        advance(3000);
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 2);
        Assert.Equal(2, runs.Count);
    }

    [Fact]
    public async Task AFeedThatWaitsForItsRetryIsTriedAgain()
    {
        var (camera, runs, advance) = Make(Store());
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        // the handshake hangs: no picture comes
        advance((int)BambuCamera.FirstFrameMs + 1000);
        camera.Tick();
        // the feed waits for its next try: the timer must not push that moment further away
        for (var i = 0; i < 5; i++) { advance(1000); camera.Tick(); }
        // and the stream is started again after the wait
        advance(3000);
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 2);
        Assert.Equal(2, runs.Count);
    }

    [Fact]
    public async Task ALateAddressCheckDoesNotStartAStreamNobodyStops()
    {
        // the address is checked first, and that check takes its time
        var gate = new TaskCompletionSource<BambuPrinter>();
        var (camera, runs, advance) = Make(Store(), resolve: async (_, _) => await gate.Task);
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await Task.Delay(50);
        // nobody wants the camera any more: the feed is gone
        advance((int)BambuCamera.KeepMs + 1000);
        camera.Tick();
        // the check ends after that: no stream may be started for a feed that is gone
        gate.SetResult(new BambuPrinter { Name = "X2D", Host = Host, Serial = Serial, AccessCode = Code });
        await Task.Delay(200);
        Assert.Empty(runs);
    }

    [Fact]
    public async Task APrinterThatChangedItsAddressDoesNotStartTheOldStream()
    {
        var gate = new TaskCompletionSource<BambuPrinter>();
        var calls = 0;
        var (camera, runs, advance) = Make(Store(), resolve: async (printer, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1) return await gate.Task;
            return printer;
        });
        using var _ = camera;
        // the first address is checked, and that check takes its time
        camera.Frame(null, "p/w", "X2D");
        await Task.Delay(50);
        // the printer gets another address: the old feed is gone and a new one is started
        Store(host: "127.0.0.2");
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        Assert.Contains("127.0.0.2", string.Join(' ', Assert.Single(runs).Args));
        // the late check of the old address must not start a second stream
        gate.SetResult(new BambuPrinter { Name = "X2D", Host = Host, Serial = Serial, AccessCode = Code });
        await Task.Delay(200);
        Assert.Single(runs);
    }

    [Fact]
    public void APrinterWithoutAnAccessCodeHasNoStream()
    {
        var (camera, runs, _) = Make(Store(code: null));
        using var _ = camera;
        var answer = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((404, "config"), (answer.Status, answer.State));
        Assert.Empty(runs);
    }

    [Fact]
    public void APageThatIsTurnedOffShowsNoCamera()
    {
        var (camera, runs, _) = Make(Store(pageEnabled: false));
        using var _ = camera;
        var answer = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((404, "unknown"), (answer.Status, answer.State));
        Assert.Empty(runs);
    }

    [Fact]
    public async Task TheStreamStopsAFewSecondsAfterTheLastRequest()
    {
        var (camera, runs, advance) = Make(Store());
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        var run = Assert.Single(runs).Run;
        advance((int)BambuCamera.KeepMs + 1000);
        camera.Tick();
        Assert.True(run.Disposed);
        // and a new request starts it again
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 2);
        Assert.Equal(2, runs.Count);
    }

    [Fact]
    public async Task APrinterWithoutFfmpegIsToldSo()
    {
        // The printer's own stream is tried too, and there is no printer: nothing is left to try. "No printer" is one that
        // hangs up at once, so the stream ends for certain on every system. Not the real port 6000: a program of the
        // machine's own may take the connection there and never answer. Nor a port bound without listening: macOS drops
        // a connection to it without a word, and this test's clock stands still, so nothing would end that wait.
        using var noPrinter = new TcpListener(IPAddress.Loopback, 0);
        noPrinter.Start();
        using var stop = new CancellationTokenSource();
        var hangUp = Task.Run(async () =>
        {
            try { while (true) (await noPrinter.AcceptTcpClientAsync(stop.Token)).Dispose(); }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        });
        var (camera, runs, _) = Make(Store(), ffmpeg: null, jpegPort: ((IPEndPoint)noPrinter.LocalEndpoint).Port);
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        // the limit only keeps a hang from running for ever
        var until = Environment.TickCount64 + 60_000;
        while (camera.Frame(null, "p/w", "X2D").State == "starting" && Environment.TickCount64 < until)
        {
            camera.Tick();
            await Task.Delay(50);
        }
        var answer = camera.Frame(null, "p/w", "X2D");
        stop.Cancel();
        await hangUp;
        Assert.Equal((503, "no-ffmpeg"), (answer.Status, answer.State));
        Assert.Empty(runs);
    }

    // ---------------------------------------------------------------- the printer's own stream (port 6000)

    [Fact]
    public void TheLoginPacketIsTheUserAndTheCode()
    {
        var login = BambuJpegStream.Login(Code);
        Assert.Equal(BambuJpegStream.LoginSize, login.Length);
        Assert.Equal(0x40u, BitConverter.ToUInt32(login, 0));
        Assert.Equal(0x3000u, BitConverter.ToUInt32(login, 4));
        Assert.Equal(0u, BitConverter.ToUInt32(login, 8));
        Assert.Equal(0u, BitConverter.ToUInt32(login, 12));
        Assert.Equal("bblp", Encoding.ASCII.GetString(login, 16, 32).TrimEnd('\0'));
        Assert.Equal(Code, Encoding.ASCII.GetString(login, 48, 32).TrimEnd('\0'));
    }

    [Fact]
    public async Task ThePrintersOwnStreamLogsInAndWaitsForPictures()
    {
        using var printer = new FakePrinter(Jpeg(1), Jpeg(2));
        var stream = new BambuJpegStream(new BambuPrinter { Name = "X2D", Host = Host, Serial = Serial, AccessCode = Code }, _ => { }, printer.Port);
        var login = await printer.WaitForLogin();
        Assert.NotNull(login);
        Assert.Null(stream.LastError);
        Assert.Null(printer.Error);
    }

    [Fact]
    public async Task ThePrintersOwnStreamIsPulledAndItsFirstBufferedPictureIsDropped()
    {
        // the printer sends the picture it had buffered first, which can be old, and then a live one
        using var printer = new FakePrinter(Jpeg(1), Jpeg(2));
        var (camera, runs, _) = Make(Store(), jpegPort: printer.Port);
        using var _ = camera;
        var first = camera.Frame(null, "p/w", "X2D");
        Assert.Equal((503, "starting"), (first.Status, first.State));
        var login = await printer.WaitForLogin();
        Assert.NotNull(login);
        Assert.Equal("bblp", Encoding.ASCII.GetString(login!, 16, 32).TrimEnd('\0'));
        Assert.Equal(Code, Encoding.ASCII.GetString(login!, 48, 32).TrimEnd('\0'));
        // the live picture is the one the phone gets, not the buffered one
        var picture = await WaitForPicture(camera);
        Assert.Equal(Jpeg(2), picture);
        // the other way of serving a camera is closed then: right after the picture is taken, so it is waited for
        var rtsp = Assert.Single(runs).Run;
        for (var i = 0; i < 100 && !rtsp.Disposed; i++) await Task.Delay(50);
        Assert.True(rtsp.Disposed);
    }

    [Fact]
    public void OnlyAJpegIsAPicture()
    {
        Assert.True(BambuJpegStream.IsJpeg(Jpeg(1)));
        Assert.False(BambuJpegStream.IsJpeg(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }));
        Assert.False(BambuJpegStream.IsJpeg(new byte[] { 0x00, 0x01 }));
    }

    [Fact]
    public async Task APrinterThatRefusesTheStreamSendsNoPicture()
    {
        // the X1, H2, P2S and X2D series serve no camera on port 6000: they refuse the stream there
        using var printer = new FakePrinter(refuse: true);
        var pictures = 0;
        var stream = new BambuJpegStream(new BambuPrinter { Name = "X2D", Host = Host, Serial = Serial, AccessCode = Code },
            _ => Interlocked.Increment(ref pictures), printer.Port);
        Assert.NotNull(await printer.WaitForLogin());
        for (var i = 0; i < 100 && !stream.HasEnded; i++) await Task.Delay(50);
        Assert.True(stream.HasEnded);
        Assert.Equal("unsupported", stream.State);
        // what came back is not a picture and never reaches the phone
        Assert.Equal(0, Volatile.Read(ref pictures));
    }

    [Fact]
    public async Task APrinterThatSaysItServesNoStreamIsToldSo()
    {
        var (camera, runs, _) = Make(Store(), cameraStream: _ => "disable");
        using var _ = camera;
        var answer = camera.Frame(null, "p/w", "X2D");
        Assert.Equal(503, answer.Status);
        // the stream is pulled anyway: the printer's answer can be an old one
        await WaitForRuns(runs, 1);
        Assert.Single(runs);
        // and the widget is told the camera is off on the printer
        Assert.Equal("liveview", camera.Frame(null, "p/w", "X2D").State);
    }

    [Fact]
    public async Task ThePrinterChangingItsMindIsNoticed()
    {
        var hint = "disable";
        var (camera, runs, _) = Make(Store(), cameraStream: _ => hint);
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        Assert.Equal("liveview", camera.Frame(null, "p/w", "X2D").State);
        // the user turns LAN Mode Liveview on and the printer says so: the widget is no longer told the camera is off
        hint = "rtsps://192.168.1.20:322/streaming/live/1";
        camera.Tick();
        Assert.NotEqual("liveview", camera.Frame(null, "p/w", "X2D").State);
        // and the stream that runs is not stopped for it
        Assert.False(Assert.Single(runs).Run.Disposed);
    }

    [Fact]
    public async Task APrinterThatSaysNothingIsTriedBothWays()
    {
        // the A1 and P1 series say nothing about a stream: their camera is on port 6000
        var (camera, runs, _) = Make(Store(), cameraStream: _ => null);
        using var _ = camera;
        camera.Frame(null, "p/w", "X2D");
        await WaitForRuns(runs, 1);
        Assert.Single(runs);
        Assert.Equal("starting", camera.Frame(null, "p/w", "X2D").State);
    }

    private static async Task<byte[]?> WaitForPicture(BambuCamera camera)
    {
        for (var i = 0; i < 100; i++)
        {
            var (status, jpeg, _) = camera.Frame(null, "p/w", "X2D");
            if (status == 200 && jpeg is not null) return jpeg;
            await Task.Delay(50);
        }
        return null;
    }

    /// <summary>A printer that stands in for one on port 6000: TLS, the login packet and then the pictures it was given.</summary>
    private sealed class FakePrinter : IDisposable
    {
        // a port of its own, so a service on the printer's real port on this computer cannot get in the way
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _cert = Certificate();
        private readonly byte[][] _pictures;
        /// <summary>Whether the printer refuses the stream the way it does when it serves no camera on this port.</summary>
        private readonly bool _refuse;
        private readonly CancellationTokenSource _stop = new();
        private byte[]? _login;
        /// <summary>The port it listens on.</summary>
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        /// <summary>What went wrong on the printer's side, if anything.</summary>
        public Exception? Error { get; private set; }

        public FakePrinter(params byte[][] pictures) : this(false, pictures) { }

        public FakePrinter(bool refuse, params byte[][] pictures)
        {
            _pictures = pictures;
            _refuse = refuse;
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        /// <summary>The login packet the printer got, once it has it.</summary>
        public async Task<byte[]?> WaitForLogin()
        {
            for (var i = 0; i < 100; i++)
            {
                lock (_pictures) if (_login is not null) return _login;
                await Task.Delay(50);
            }
            return null;
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                using var ssl = new SslStream(client.GetStream(), false);
                await ssl.AuthenticateAsServerAsync(_cert, false, SslProtocols.None, false);
                var login = new byte[BambuJpegStream.LoginSize];
                if (!await ReadExact(ssl, login)) return;
                lock (_pictures) _login = login;
                if (_refuse)
                {
                    // the printer refuses: a 16-byte header with the status LVL_Local and the eight bytes that follow it
                    await ssl.WriteAsync(Refusal());
                    await ssl.FlushAsync(_stop.Token);
                    return;
                }
                foreach (var picture in _pictures)
                {
                    var header = new byte[BambuJpegStream.HeaderSize];
                    BitConverter.GetBytes((uint)picture.Length).CopyTo(header, 0);
                    BitConverter.GetBytes(1u).CopyTo(header, 8);
                    await ssl.WriteAsync(header);
                    await ssl.WriteAsync(picture);
                    await ssl.FlushAsync(_stop.Token);
                }
                // the connection stays open: the printer keeps sending
                while (!_stop.IsCancellationRequested) await Task.Delay(100, _stop.Token);
            }
            catch (Exception ex) { Error = ex; }
        }

        /// <summary>The printer's refusal, as it sends it: the header with the status LVL_Local and eight bytes of payload.</summary>
        private static byte[] Refusal()
        {
            var bytes = new byte[24];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0), 8);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), BambuJpegStream.Refused);
            // the four bytes the printer puts there, as it puts them
            bytes[12] = 0x74; bytes[13] = 0x61; bytes[14] = 0x74; bytes[15] = 0x65;
            return bytes;
        }

        private static async Task<bool> ReadExact(Stream stream, byte[] buffer)
        {
            var read = 0;
            while (read < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read));
                if (n <= 0) return false;
                read += n;
            }
            return true;
        }

        public void Dispose()
        {
            try { _stop.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
            _cert.Dispose();
        }
    }

    /// <summary>The printer's own certificate: its own, made for its serial number.</summary>
    private static X509Certificate2 Certificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={Serial}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        // Windows' TLS wants the key in the user's store, not an ephemeral one (as in Lan.Certificate)
        var pfx = made.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
    }
}
