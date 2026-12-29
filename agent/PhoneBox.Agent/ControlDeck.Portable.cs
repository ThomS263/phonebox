#if !WINDOWS
using System.Diagnostics;
using System.Globalization;

namespace PhoneBox.Agent;

/// <summary>Existing master/media controls remain available; portable radio/sound uses installed CLI players and native-only features report unavailable explicitly.</summary>
internal sealed class PortableDeckNative(
    AudioControl audio,
    MediaMonitor media,
    Func<bool, (string Kind, string Path)?>? findPlayer = null,
    PulseDeckAudio? pulse = null,
    KdeBrightness? brightness = null,
    Func<IReadOnlyList<string>, PortableDeckNative.Capture?>? captureStarter = null,
    Func<string?>? pipeWireDefaultSink = null,
    Func<IReadOnlyList<string>, PortableDeckNative.Capture?>? pipeWireCaptureStarter = null,
    MacDeckAudio? mac = null) : IDeckNative
{
    private const long PlayerCacheTtlMs = 15_000;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Process> _sounds = [];
    private (long At, (string Kind, string Path)? Player)? _filePlayerCache;
    private (long At, (string Kind, string Path)? Player)? _streamPlayerCache;

    /// <summary>
    /// Every device and application stream on Linux (pactl), every device on macOS (Core Audio); without those backends
    /// (Linux without pactl, or Core Audio not answering) the system output's master volume only. Until pactl has
    /// answered once it may have no Pulse server to talk to (PipeWire without pipewire-pulse), so the system output stays. Once it (or Core Audio) has, a failed listing is reported unavailable rather than
    /// falling back to the system output: panic and "Mics off" must not take a list without microphones for the full one.
    /// </summary>
    public DeckAudio Audio() => pulse?.Read() is { } listed ? listed
        : pulse is { HasAnswered: true } ? new(false, "The sound server did not answer (pactl)", [], [])
        : mac?.Read() is { } macListed ? macListed
        : mac is { HasAnswered: true } ? new(false, "Core Audio did not answer", [], [])
        : audio.Snapshot() is { } a ? new(true, null,
            [new("default", "System output", "output", true, a.Volume, a.Muted, 0, 1, a.CanControl)], [])
        : new(false, "Audio backend is unavailable", [], []);
    /// <summary>Push-to-talk's restore target: read fresh, not from the listing pactl keeps for a moment, so a mute another
    /// application made just before the hold is not lost. Core Audio answers null for a mute it could not read.</summary>
    public bool? MicrophoneMuted(string id) =>
        pulse?.Read(fresh: true) is { } listed ? InputMuted(listed, id)
        : mac is not null ? mac.MicrophoneMuted(id)
        : InputMuted(Audio(), id);
    private static bool? InputMuted(DeckAudio audio, string id) =>
        audio.Devices.FirstOrDefault(d => d.Id == id && d.Direction == "input")?.Muted;
    public bool Device(string id, int? volume, bool? muted, int? channel = null)
    {
        // "default" is the synthetic system output only while pactl has not listed anything: a Pulse sink or source can
        // itself be named "default", and once pactl has answered every id is one of its devices
        if (pulse is not null && (id != "default" || pulse.Read() is not null || pulse.HasAnswered))
            return pulse.Device(id, volume, muted, channel);
        // Core Audio's ids are "output:<UID>" / "input:<UID>"; "default" stays the master volume below
        if (mac is not null && id != "default") return mac.Device(id, volume, muted, channel);
        if (id != "default" || channel is not null || audio.Current() is not { CanControl: true } current) return false;
        if (volume is { } v && !audio.SetVolume(v)) return false;
        return muted is not { } m || m == current.Muted || audio.ToggleMute();
    }
    public bool Session(string id, int? volume, bool? muted) => pulse?.Session(id, volume, muted) ?? false;
    public bool DefaultDevice(string id, int? role = null) => pulse?.DefaultDevice(id, role) ?? mac?.DefaultDevice(id, role) ?? false;
    /// <summary>On macOS: until the Core Audio devices were listed, the system output was the device "default".</summary>
    public bool SavedDefaultIsTheDefaultOutput => mac is not null;
    /// <summary>With pactl talking to a sound server; pactl without one (PipeWire without pipewire-pulse) can't route.</summary>
    public bool CanRouteApplications => pulse is not null && (pulse.HasAnswered || pulse.Read() is not null);
    public int? RouteApplication(string application, string deviceId, CancellationToken ct = default) =>
        pulse?.Route(application, deviceId, ct);
    public int? RouteStreams(IReadOnlyCollection<(string Id, int Pid)> streams, string deviceId, CancellationToken ct = default) =>
        pulse?.RouteStreams(streams, deviceId, ct);
    /// <summary>KDE Plasma's displays (PowerDevil's brightness service); none elsewhere.</summary>
    public IReadOnlyList<DeckMonitor> Monitors() => brightness?.List() ?? [];
    public bool Brightness(string id, int value) => brightness?.Set(id, value) ?? false;
    public IReadOnlyList<DeckItem> PowerPlans() => [];
    public Task<bool> PlatformAction(string kind, string target, string? argument, int value, CancellationToken ct) => Task.FromResult(false);
    public Task<IReadOnlyList<DeckMedia>> Media(CancellationToken ct) => PanelMedia(ct, false);
    public Task<IReadOnlyList<DeckMedia>> PanelMedia(CancellationToken ct, bool artwork)
    {
        var (m, art) = media.SnapshotWithArtwork();
        return Task.FromResult<IReadOnlyList<DeckMedia>>(m is null ? [] :
        [new("current", m.App, m.Title, m.Playing, m.PosMs, m.DurMs, m.CanSeek, false, false, false, "None")
        {
            Cover = artwork && m.ArtId != 0 && art is not null
                ? new(m.Artist, m.Album, _ => Task.FromResult<byte[]?>(art.Bytes), m.ArtId) : null
        }]);
    }
    public Task<bool> MediaAction(string id, string action, long value, CancellationToken ct) =>
        id != "current" ? Task.FromResult(false) : action == "pause" ? media.PauseAsync() : media.Control(action, value);
    public Task<bool> PauseCurrentMedia(CancellationToken ct) => media.PauseAsync();

    /// <summary>A player that ended by itself (stream dropped, file finished), so a radio shows as stopped at once.</summary>
    public event Action<string>? SoundStopped;

    public string? ActionState(DeckAction action)
    {
        if (action.Kind is not ("sound" or "radio")) return null;
        if (ResolvePlayer(isStream: action.Kind == "radio") is null) return null;
        lock (_gate) return _sounds.ContainsKey(action.Id) ? "Playing" : "Stopped";
    }

    public void Play(string id, string file, string? device, int volume)
    {
        if (string.IsNullOrWhiteSpace(file)) throw new ArgumentException("Playback target is empty", nameof(file));
        var isStream = Uri.TryCreate(file, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        if (!isStream)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("Sound file not found", file);
            file = Path.GetFullPath(file);
        }
        var player = ResolvePlayer(isStream) ?? throw new NotSupportedException("Install ffplay, mpv, or vlc for audio playback");
        var vol = Math.Clamp(volume, 0, 100);
        var start = BuildStartInfo(player.Kind, player.Path, file, vol, OutputSink(device));

        lock (_gate)
        {
            StopSoundLocked(id);
            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.Exited += (_, _) => _ = Task.Run(() =>
            {
                var ended = false;
                lock (_gate)
                    if (_sounds.TryGetValue(id, out var current) && ReferenceEquals(current, process))
                    {
                        StopSoundLocked(id);
                        ended = true;
                    }
                if (ended) SoundStopped?.Invoke(id);
            });
            try
            {
                if (!process.Start())
                {
                    process.Dispose();
                    throw new IOException("Could not start audio player");
                }
            }
            catch
            {
                process.Dispose();
                throw;
            }
            _ = DrainPipeAsync(process.StandardOutput.BaseStream);
            _ = DrainPipeAsync(process.StandardError.BaseStream);
            _sounds[id] = process;
        }
    }

    public void StopSound(string? id)
    {
        lock (_gate) StopSoundLocked(id);
    }

    private void StopSoundLocked(string? id)
    {
        foreach (var key in _sounds.Keys.Where(k => id is null || k == id).ToArray())
        {
            var process = _sounds[key];
            _sounds.Remove(key);
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            process.Dispose();
        }
    }

    private (string Kind, string Path)? ResolvePlayer(bool isStream)
    {
        if (findPlayer is not null) return findPlayer(isStream);
        var now = Environment.TickCount64;
        lock (_gate)
        {
            var cached = isStream ? _streamPlayerCache : _filePlayerCache;
            if (cached is { } hit && now - hit.At < PlayerCacheTtlMs) return hit.Player;
            var found = FindInstalledPlayer(isStream);
            if (isStream) _streamPlayerCache = (now, found);
            else _filePlayerCache = (now, found);
            return found;
        }
    }

    private static (string Kind, string Path)? FindInstalledPlayer(bool isStream)
    {
        foreach (var tool in new[] { "ffplay", "mpv", "cvlc", "vlc" })
            if (ToolProcess.Find(tool) is { } found) return (tool, found);
        if (!isStream && OperatingSystem.IsMacOS() && ToolProcess.Find("afplay") is { } afplay)
            return ("afplay", afplay);
        return null;
    }

    /// <summary>The Pulse sink to play on: the control's output when pactl lists it as an output right now, else null
    /// (the default output, as before). Windows plays on the chosen device itself.</summary>
    internal string? OutputSink(string? device) =>
        // the listing decides, not the name: a Pulse sink may itself be called "default", while the synthetic system
        // output of the same name exists only when pactl lists nothing (and then Read() is null)
        pulse is not null && !string.IsNullOrWhiteSpace(device)
        && pulse.Read()?.Devices.Any(d => d.Id == device && d.Direction == "output") == true ? device : null;

    /// <summary>The player's command line. <paramref name="sink"/> (Linux) picks the output: PULSE_SINK for every
    /// Pulse client (ffplay through SDL's Pulse driver, VLC's pulse output), and mpv's own --audio-device, which also
    /// covers its PipeWire output.</summary>
    internal static ProcessStartInfo BuildStartInfo(string kind, string executable, string target, int volume, string? sink = null)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppPaths.NeutralCwd,
        };
        var normalizedVolume = (clamped / 100.0).ToString("0.##", CultureInfo.InvariantCulture);
        string[] args = kind switch
        {
            "ffplay" => ["-nodisp", "-autoexit", "-vn", "-sn", "-loglevel", "error", "-volume", clamped.ToString(CultureInfo.InvariantCulture), "-i", target],
            "mpv" => ["--no-config", "--no-terminal", "--no-video", "--really-quiet", $"--volume={clamped.ToString(CultureInfo.InvariantCulture)}",
                .. sink is null ? Array.Empty<string>() : ["--audio-device=pulse/" + sink], "--", target],
            "afplay" => ["-v", normalizedVolume, target],
            _ => ["--intf", "dummy", "--no-one-instance", "--play-and-exit", "--no-video", "--quiet", $"--gain={normalizedVolume}",
                .. sink is null ? Array.Empty<string>() : ["--aout=pulse"], "--", target],
        };
        if (sink is not null && kind != "afplay") start.Environment["PULSE_SINK"] = sink;
        // SDL's PipeWire driver ignores PULSE_SINK, so ffplay with a chosen output uses SDL's Pulse driver
        if (sink is not null && kind == "ffplay") start.Environment["SDL_AUDIODRIVER"] = "pulseaudio";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    private static async Task DrainPipeAsync(Stream stream)
    {
        var buffer = new byte[2048];
        try { while (await stream.ReadAsync(buffer) > 0) { } } catch { }
    }

    public IReadOnlyList<DeckItem> MidiPorts() => [];
    public void Midi(int port, string message, int value) => throw new NotSupportedException("Native MIDI requires Windows");

    private (long At, PipeWireTarget Target)? _pwDefaultCache;
    private int _pwDefaultGeneration;

    private readonly record struct PipeWireTarget(string? Sink, bool ConnectionFailed = false);

    public void InvalidateListenTarget()
    {
        lock (_gate)
        {
            _pwDefaultCache = null;
            _pwDefaultGeneration++;
        }
    }

    public string? ListenUnavailableReason() => ListenUnavailableReasonAsync(CancellationToken.None).GetAwaiter().GetResult();

    public async Task<string?> ListenUnavailableReasonAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux())
            return "Listen to PC audio is only available on Windows and Linux (PipeWire).";

        var hasPwTools = HasPipeWireTools();
        var hasPulseTools = HasPulseTools();
        if (!hasPwTools && !hasPulseTools)
            return "Listen to PC audio on Linux requires PipeWire (pw-cat and wpctl) or pulseaudio-utils (pactl and parec).";

        var target = hasPwTools ? await ProbePipeWireTargetAsync(ct) : default;
        if (target.Sink is not null) return null;
        if (hasPulseTools && pulse!.DefaultMonitor() is not null)
            return null;
        if (target.ConnectionFailed)
            return "Listen to PC audio could not connect to PipeWire. Make sure PipeWire is running.";

        return "Listen to PC audio on Linux could not find the default PipeWire output monitor.";
    }

    /// <summary>
    /// Linux "Listen to PC audio": prefers native PipeWire (pw-cat --record on the default output sink) when available,
    /// falling back to parec on the default output's Pulse monitor (PipeWire only, never a microphone) if pw-cat is
    /// unavailable or exits immediately with no data, or if no sink was named because every probe of the default
    /// overlapped a change of it (ProbePipeWireTargetAsync); without parec nothing is captured then, and the phone gets
    /// a 503. As 16-bit stereo PCM in 40 ms packets. Silence is not sent; a packet
    /// without data every half second keeps the phone's player waiting, as on Windows. A slow phone gets the newest audio:
    /// a small queue drops its oldest packet when full, so the delay can't build up. The capture is stopped as soon as the
    /// phone leaves (the token), not when a read next returns. ControlDeck.Listen checks the opt-in and the widget first.
    /// </summary>
    public async IAsyncEnumerable<DeckAudioPacket> Listen([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (HasPipeWireTools() && (await ProbePipeWireTargetAsync(ct)).Sink is { } pwSink)
        {
            ct.ThrowIfCancellationRequested();
            if (startPipeWireCapture(PipeWireListenArgs(pwSink)) is { } pwCapture)
            {
                var sawBytes = false;
                await foreach (var packet in StreamCaptureAsync(pwCapture, () => sawBytes = true, ct))
                    yield return packet;
                if (sawBytes || ct.IsCancellationRequested) yield break;
            }
            // pw-cat failed to start or exited immediately with no data (e.g. older PipeWire without --raw or
            // stream.capture.sink): fall back to parec on the Pulse monitor when available.
        }
        ct.ThrowIfCancellationRequested();
        if (HasPulseTools() && pulse?.DefaultMonitor() is { } target)
        {
            ct.ThrowIfCancellationRequested();
            if (startCapture(ListenArgs(target.Monitor)) is { } pulseCapture)
            {
                await foreach (var packet in StreamCaptureAsync(pulseCapture, null, ct))
                    yield return packet;
            }
        }
    }

    private async IAsyncEnumerable<DeckAudioPacket> StreamCaptureAsync(
        Capture capture,
        Action? onDataRead,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var stopped = 0;
        void Stop() { if (Interlocked.Exchange(ref stopped, 1) == 0) capture.Stop(); }
        // capture process is killed when the phone leaves, which also ends a read that does not honour cancellation
        using var leaving = ct.Register(Stop);
        var queue = System.Threading.Channels.Channel.CreateBounded<(DeckAudioPacket Packet, long At)>(
            new System.Threading.Channels.BoundedChannelOptions(ListenQueue) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        var reading = Task.Run(async () =>
        {
            try
            {
                var heard = Environment.TickCount64;
                while (!ct.IsCancellationRequested)
                {
                    var buffer = new byte[ListenRate / 25 * 4]; // 40 ms of 16-bit stereo
                    var filled = 0;
                    while (filled < buffer.Length)
                    {
                        var n = await capture.Output.ReadAsync(buffer.AsMemory(filled), ct);
                        if (n <= 0) return; // the output went away
                        onDataRead?.Invoke();
                        filled += n;
                    }
                    if (buffer.AsSpan().ContainsAnyExcept((byte)0)) { heard = Environment.TickCount64; queue.Writer.TryWrite((new(ListenRate, 2, 16, "Pcm", Convert.ToBase64String(buffer)), ListenClock())); }
                    else if (Environment.TickCount64 - heard > 500) { heard = Environment.TickCount64; queue.Writer.TryWrite((new(ListenRate, 2, 16, "Pcm", null), ListenClock())); }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
            finally { queue.Writer.TryComplete(); }
        }, CancellationToken.None);
        try
        {
            await foreach (var (packet, at) in queue.Reader.ReadAllAsync(ct))
            {
                // a write that stalled through a silence: the heartbeats pushed out only some of the sound queued before
                // it, and the phone plays whatever it gets, so sound older than a full queue is dropped rather than late
                if (packet.Data is not null && ListenClock() - at > ListenMaxAgeMs) continue;
                yield return packet;
            }
        }
        finally
        {
            Stop();
            try { await reading; } catch { }
        }
    }

    /// <summary>Packets queued for a slow phone before the oldest is dropped (about half a second), as on Windows.</summary>
    internal const int ListenQueue = 12;

    /// <summary>The oldest sound sent: about what a full queue holds (12 packets of 40 ms).</summary>
    internal const int ListenMaxAgeMs = 500;

    /// <summary>When a packet was captured and when it is sent; a test moves it on.</summary>
    internal Func<long> ListenClock { get; init; } = () => Environment.TickCount64;

    internal const int ListenRate = 48000;

    internal static IReadOnlyList<string> ListenArgs(string monitor) =>
    [
        "--raw", "--format=s16le", $"--rate={ListenRate}", "--channels=2", "--latency-msec=40",
        "--client-name=PhoneBox", "--stream-name=PhoneBox listening",
        "--property=node.dont-reconnect=true", "--property=node.dont-fallback=true", $"--device={monitor}",
    ];

    internal static IReadOnlyList<string> PipeWireListenArgs(string sinkName) =>
    [
        "--record", "--raw", "--format=s16", $"--rate={ListenRate}", "--channels=2", "--latency=40ms",
        $"--target={sinkName}",
        "-P", "{ stream.capture.sink=true node.dont-reconnect=true node.dont-fallback=true application.name=\"PhoneBox\" node.description=\"PhoneBox listening\" }",
        "-",
    ];

    /// <summary>A running capture: its output and how to stop it.</summary>
    internal sealed record Capture(Stream Output, Action Stop);

    private readonly Func<IReadOnlyList<string>, Capture?> startCapture = captureStarter ?? StartParec;
    private readonly Func<IReadOnlyList<string>, Capture?> startPipeWireCapture = pipeWireCaptureStarter ?? StartPwCat;

    private bool HasPipeWireTools()
    {
        // When a test injects only the Pulse captureStarter (LinuxListenTests), stay on the Pulse/parec path.
        if (pipeWireDefaultSink is null && pipeWireCaptureStarter is null && captureStarter is not null)
            return false;
        var hasRecorder = pipeWireCaptureStarter is not null || Sh.Which("pw-cat") is not null;
        var hasInspector = pipeWireDefaultSink is not null || Sh.Which("wpctl") is not null;
        return hasRecorder && hasInspector;
    }

    private bool HasPulseTools() => pulse is not null && (captureStarter is not null || Sh.Which("parec") is not null);

    private async Task<PipeWireTarget> ProbePipeWireTargetAsync(CancellationToken ct)
    {
        // a probe that finishes after the target was invalidated saw a default that may already be gone (the silence sink
        // removed by its last lease): probe again instead of handing that name to the capture. Bounded, so a default
        // that keeps changing cannot hold a listener forever
        const int maxAttempts = 4;
        PipeWireTarget target = default;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var now = Environment.TickCount64;
            int generation;
            lock (_gate)
            {
                if (_pwDefaultCache is { } cached && now - cached.At < 2000)
                    return cached.Target;
                generation = _pwDefaultGeneration;
            }
            target = await InspectPipeWireTargetAsync(ct);
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (generation == _pwDefaultGeneration)
                {
                    _pwDefaultCache = (Environment.TickCount64, target);
                    return target;
                }
            }
        }
        // the budget is spent and every probe overlapped an invalidation: that sink may already be gone, so name none and
        // let the capture use the default (or the Pulse path) rather than a removed sink; the connection flag still holds
        return target with { Sink = null };
    }

    private async Task<PipeWireTarget> InspectPipeWireTargetAsync(CancellationToken ct)
    {
        PipeWireTarget target = default;
        if (pipeWireDefaultSink is not null)
        {
            var custom = pipeWireDefaultSink();
            target = new(!string.IsNullOrWhiteSpace(custom) && !custom.StartsWith('-') ? custom.Trim() : null);
        }
        else if (Sh.Which("wpctl") is { } wpctl)
        {
            try
            {
                var psi = new ProcessStartInfo(wpctl)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = AppPaths.NeutralCwd,
                };
                psi.Environment["LC_ALL"] = "C";
                psi.ArgumentList.Add("inspect");
                psi.ArgumentList.Add("@DEFAULT_AUDIO_SINK@");
                var res = await ToolProcess.RunAsync(psi, TimeSpan.FromMilliseconds(3000), ct);
                if (res.ExitCode == 0)
                    target = new(LinuxSilenceSink.ParseDefaultSinkNameFromWpctl(res.Output));
                else if (res.Error.Contains("connect to PipeWire", StringComparison.OrdinalIgnoreCase))
                    target = new(null, ConnectionFailed: true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        return target;
    }

    private static Capture? StartPwCat(IReadOnlyList<string> args) => StartCaptureProcess("pw-cat", args);

    private static Capture? StartParec(IReadOnlyList<string> args) => StartCaptureProcess("parec", args);

    private static Capture? StartCaptureProcess(string tool, IReadOnlyList<string> args)
    {
        if (Sh.Which(tool) is not { } path) return null;
        var psi = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppPaths.NeutralCwd };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process? process;
        // parec removed since it was found, or not startable: no capture, and Listen ends its stream as when unavailable
        try { process = Process.Start(psi); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
        if (process is null) return null;
        // stderr drained and dropped, not kept in memory; both pipes closed on Stop, since Process.Dispose leaves the
        // streams it handed out open until they are collected
        var output = process.StandardOutput.BaseStream;
        var errors = process.StandardError.BaseStream;
        _ = errors.CopyToAsync(Stream.Null).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        return new(output, () =>
        {
            try { if (!process.HasExited) process.Kill(); } catch { }
            try { output.Dispose(); } catch { }
            try { errors.Dispose(); } catch { }
            process.Dispose();
        });
    }
    public void WantLevels() => pulse?.WantLevels();
    /// <summary>Linux with pactl: the last listing with the running meters' peaks (no pactl, no parec started here).
    /// Without pactl: the system output, whose peak is not read.</summary>
    public DeckAudio? Levels() => pulse is not null ? pulse.LevelsNow() : Audio();
    public void DropLevels() => pulse?.DropLevels();
    public void Dispose()
    {
        StopSound(null);
        pulse?.Dispose();
    }
}
#endif
