using System.Collections.Concurrent;
using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>The screen as live H.264 for a Camera widget's enlarged picture: FLV for the app's own player, fragmented MP4 for a WebView's.</summary>
public sealed class ScreenVideo(ConfigStore config, CameraFeeds cameras, ILogger<ScreenVideo> log)
{
    public const int Fps = 30, MaxStreams = 2;

    /// <summary>The panel steps down this ladder while the picture arrives late, and back up when the link allows.</summary>
    internal static readonly (int Width, int Kbps, int Fps)[] Levels = [(1920, 8000, 30), (1600, 4000, 30), (1280, 2000, 30), (960, 1000, 20)];
    private sealed record Viewer(string? Device, string? Widget, CancellationTokenSource Stop);
    private readonly List<Viewer> _viewers = []; // its own lock
    // one probe per ffmpeg, off the request threads; a probe that found nothing is tried again after a while (a driver
    // updated, a graphics card woken up) instead of turning video off until the agent restarts
    private readonly Dictionary<string, (Task<string[]?> Probe, long At)> _encoders = new();
    private readonly Lock _probing = new();
    internal const int RetryProbeMs = 120_000, ProbeTimeoutMs = 5_000;

    // fastest first; each is tried once on a tiny picture, since a listed encoder may have no device behind it.
    // No QSV: on an Intel laptop it ran at 2 frames a second from a screen capture, where Media Foundation ran at 28
    internal static IEnumerable<string[]> Candidates(int keyEvery)
    {
        var g = keyEvery.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (OperatingSystem.IsWindows())
        {
            // -delay 0: ffmpeg otherwise keeps two finished frames back
            yield return ["-c:v", "h264_nvenc", "-preset", "p1", "-tune", "ull", "-zerolatency", "1", "-delay", "0", "-b:v", "8M", "-bf", "0", "-g", g];
            yield return ["-c:v", "h264_amf", "-usage", "ultralowlatency", "-quality", "speed", "-b:v", "8M", "-bf", "0", "-g", g];
            yield return ["-c:v", "h264_mf", "-hw_encoding", "1", "-scenario", "display_remoting", "-b:v", "8M", "-g", g];
        }
        if (OperatingSystem.IsMacOS())
            yield return ["-c:v", "h264_videotoolbox", "-realtime", "1", "-b:v", "8M", "-bf", "0", "-g", g];
        yield return ["-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-crf", "26", "-g", g];
    }

    /// <summary>The probed encoder held to a level's bit rate: its own rate control where it has one, a cap on x264's quality mode.</summary>
    internal static string[] ForLevel(string[] encoder, int level)
    {
        var (_, kbps, fps) = Levels[Math.Clamp(level, 0, Levels.Length - 1)];
        var rate = N(kbps) + "k";
        var args = encoder.ToList();
        var g = args.IndexOf("-g");
        if (g >= 0) args[g + 1] = N(fps * 2);
        var b = args.IndexOf("-b:v");
        if (b >= 0) { args[b + 1] = rate; args.AddRange(["-maxrate", rate, "-bufsize", N(kbps / 2) + "k"]); }
        else args.AddRange(["-maxrate", rate, "-bufsize", N(kbps / 2) + "k"]);
        return [.. args];
    }

    internal static string[] Arguments(DisplayRect? area, int? output, string[] encoder, int level = 0, bool flv = false)
    {
        var (width, _, fps) = Levels[Math.Clamp(level, 0, Levels.Length - 1)];
        var f = fps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        encoder = ForLevel(encoder, level);
        string[] input;
        // fast_bilinear: the default scaler held a 4K display to about 32 frames a second
        // the level's 16:9 box, on its side for an upright display, and never larger than the display itself
        var (longSide, shortSide) = (N(width), N(width * 9 / 16));
        var filter = $"scale=w='min(iw,if(gte(iw,ih),{longSide},{shortSide}))':h='min(ih,if(gte(iw,ih),{shortSide},{longSide}))'"
            + ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=fast_bilinear,format=nv12";
        if (output is { } o)
        {
            // Desktop Duplication: several times faster than GDI on a large display
            input = ["-f", "lavfi", "-i", $"ddagrab=output_idx={o}:framerate={f}:draw_mouse=1"];
            filter = "hwdownload,format=bgra," + filter;
        }
        else
        {
            string[] region = area is { } a ? ["-offset_x", N(a.X), "-offset_y", N(a.Y), "-video_size", $"{N(a.Width)}x{N(a.Height)}"] : [];
            input = ["-f", "gdigrab", "-framerate", f, .. region, "-i", "desktop"];
        }
        // an MP4 fragment says how long its frame lasts, so each one waits for the next frame; FLV sends it at once
        string[] container = flv ? ["-f", "flv"] : ["-movflags", "empty_moov+default_base_moof+frag_every_frame", "-f", "mp4"];
        return ["-hide_banner", "-loglevel", "error", "-nostdin", .. input, "-vf", filter, .. encoder, "-an", "-flush_packets", "1", .. container, "pipe:1"];
    }

    private static string N(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal Task<string[]?> Encoder(string ffmpeg)
    {
        lock (_probing)
        {
            var now = Now();
            if (_encoders.TryGetValue(ffmpeg, out var known)
                && !(known.Probe.IsCompleted && known.Probe.Result is null && now - known.At >= RetryProbeMs)) return known.Probe;
            var probe = Task.Run(() => FindEncoder(ffmpeg));
            _encoders[ffmpeg] = (probe, now);
            return probe;
        }
    }

    internal Func<string, string[], bool> Probe { get; set; } = RunProbe;
    internal Func<long> Now { get; set; } = () => Environment.TickCount64;

    private string[]? FindEncoder(string path)
    {
        foreach (var e in Candidates(Fps * 2))
        {
            string[] args = ["-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=30",
                "-frames:v", "5", "-vf", "format=nv12", .. e, "-f", "null", "-"];
            if (Probe(path, args)) { log.LogInformation("screen video: encoding with {Encoder}", e[1]); return e; }
        }
        log.LogWarning("screen video: this ffmpeg has no H.264 encoder that works here");
        return null;
    }

    private static bool RunProbe(string ffmpeg, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return false;
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(ProbeTimeoutMs)) { try { p.Kill(entireProcessTree: true); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>The picture's rules, and the widget's "control" option: the video is only the enlarged view's.</summary>
    public (int Status, string State) Allowed(string? deviceId, string? widgetKey, CameraRoute route)
    {
        var shown = cameras.DesktopAllowed(deviceId, widgetKey, route);
        if (shown.Status != 200) return shown;
        var cfg = config.Get();
        return CameraFeeds.Controls(cfg, PanelWidgets.Find(cfg, deviceId, widgetKey, CameraFeeds.WidgetType), route)
            ? (200, "live") : (403, "no-control");
    }

    /// <summary>Streams until the panel hangs up, or until the screen may no longer be shown to it (<paramref name="stillAuthorized"/>:
    /// the phone itself was disconnected).</summary>
    public async Task Stream(HttpResponse res, string? deviceId, string? widgetKey, CameraRoute route, int display, int level,
        Func<bool> stillAuthorized, CancellationToken hungUp, bool flv = false)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(hungUp);
        var viewer = new Viewer(deviceId, widgetKey, stop);
        bool room;
        lock (_viewers)
        {
            // the same phone asking again has left the stream before, which can take seconds to show on its connection
            if (!string.IsNullOrEmpty(deviceId))
                foreach (var left in _viewers.Where(v => v.Device == deviceId && v.Widget == widgetKey).ToList())
                {
                    _viewers.Remove(left);
                    left.Stop.Cancel();
                }
            room = _viewers.Count < MaxStreams;
            if (room) _viewers.Add(viewer);
        }
        if (!room)
        {
            res.StatusCode = 503;
            await res.WriteAsJsonAsync(new { state = "busy" }, hungUp);
            return;
        }
        var ct = stop.Token;
        try
        {
            if (CameraFeeds.FindFfmpeg(config.Get().Cameras.Ffmpeg) is not { } ffmpeg || await Encoder(ffmpeg).WaitAsync(ct) is not { } encoder)
            {
                res.StatusCode = 503;
                await res.WriteAsJsonAsync(new { state = "no-video" }, ct);
                return;
            }
            // an unplugged display shows the whole desktop, like the pictures do
            var shown = DisplayLayout.Area(display);
            var visible = shown ?? DisplayLayout.Area(0);
            var area = display > 0 ? shown : null;
            var output = area is { } a ? DisplayLayout.CaptureOutput(a) : null;
            // a display moved or unplugged ends the stream too: taps are read on the layout of now, the next stream shows it
            bool MayShow() => Allowed(deviceId, widgetKey, route).Status == 200 && stillAuthorized() && SameLayout(display, shown, visible);
            DisplayLayout.Show(deviceId, display, visible);
            res.ContentType = flv ? "video/x-flv" : "video/mp4";
            res.Headers.CacheControl = "no-store";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            await res.StartAsync(ct);
            // Desktop Duplication can refuse a display it does list (another graphics card, a secure desktop): GDI then,
            // but never once the screen may no longer be shown
            if (await Run(ffmpeg, Arguments(area, output, encoder, level, flv), res, MayShow, ct) == Ran.Failed
                && output is not null && !ct.IsCancellationRequested)
                await Run(ffmpeg, Arguments(area, null, encoder, level, flv), res, MayShow, ct);
        }
        catch (OperationCanceledException) when (!hungUp.IsCancellationRequested)
        {
            if (!res.HasStarted) res.StatusCode = 503;
        }
        finally { lock (_viewers) _viewers.Remove(viewer); }
    }

    internal static bool SameLayout(int display, DisplayRect? shown, DisplayRect? visible)
    {
        var now = DisplayLayout.Area(display);
        return now == shown && (now ?? DisplayLayout.Area(0)) == visible;
    }

    internal enum Ran { Sent, Failed, Refused, TimedOut }

    // ffmpeg writes every frame as it is encoded, so a few seconds without one means it hangs; starting takes longer
    internal int StartMs { get; set; } = 10_000;
    internal int IdleMs { get; set; } = 5_000;

    internal async Task<Ran> Run(string ffmpeg, string[] args, HttpResponse res, Func<bool> mayShow, CancellationToken ct)
    {
        // the encoder probe can take seconds: the switch may have been turned off since the request was let in
        if (!mayShow()) return Ran.Refused;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var refused = false;
        var writeTimedOut = false;
        var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return Ran.Failed;
        if (OperatingSystem.IsWindows()) JobObject.Track(p);
        string? lastError = null;
        var errors = Task.Run(async () =>
        {
            try { while (await p.StandardError.ReadLineAsync() is { } line) if (line.Length > 0) lastError = line.Length > 500 ? line[..500] : line; }
            catch { }
        });
        // turning the screen switch (or Wi-Fi sharing) off, or disconnecting the phone, ends the stream within a second
        var watch = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    await Task.Delay(1000, stop.Token);
                    if (!mayShow()) { refused = true; stop.Cancel(); break; }
                }
            }
            catch (OperationCanceledException) { }
        });
        var sent = false;
        try
        {
            var buf = new byte[64 * 1024];
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                idle.CancelAfter(sent ? IdleMs : StartMs);
                int n;
                try { n = await p.StandardOutput.BaseStream.ReadAsync(buf, idle.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    lastError ??= "no picture for " + N((sent ? IdleMs : StartMs) / 1000) + " s";
                    break;
                }
                if (n == 0) break;
                using var writeIdle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                writeIdle.CancelAfter(IdleMs);
                try
                {
                    await res.Body.WriteAsync(buf.AsMemory(0, n), writeIdle.Token);
                    await res.Body.FlushAsync(writeIdle.Token);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    writeTimedOut = true;
                    lastError ??= "viewer stopped reading for " + N(IdleMs / 1000) + " s";
                    break;
                }
                sent = true;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { } // the panel hung up
        finally
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            stop.Cancel();
            await Task.WhenAll(errors, watch).ConfigureAwait(false);
        }
        if (refused) return Ran.Refused;
        if (writeTimedOut) return sent ? Ran.Sent : Ran.TimedOut;
        if (!sent && lastError is not null) log.LogWarning("screen video: ffmpeg stopped: {Error}", lastError);
        return sent ? Ran.Sent : Ran.Failed;
    }
}
