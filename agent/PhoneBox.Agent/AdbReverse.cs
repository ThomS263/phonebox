using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// While a phone is connected over USB, keeps an "adb reverse tcp:8765 tcp:&lt;USB port&gt;" rule in place so that
/// 127.0.0.1:8765 on the phone reaches this agent's USB port, and reads the key the phone's app sends there (see
/// <see cref="UsbLink"/>). When a phone is newly plugged in, wakes it and opens the panel
/// (unless Settings › Display › open on connect is off).
/// </summary>
public sealed partial class AdbReverse(ConfigStore cfg, ILogger<AdbReverse> log, AgentEndpoint? endpoint = null, UsbLink? usb = null,
    IHostApplicationLifetime? lifetime = null, AdbAutoConnect? auto = null, UsbTrust? trust = null) : BackgroundService
{
    public const string PanelActivity = "net.oxog.phonebox.deskpanel/.MainActivity";
    private const string HomeAlias = "net.oxog.phonebox.deskpanel/.HomeAlias";
    private readonly HashSet<string> _homeSet = [];
    private readonly HashSet<string> _awakeSet = [];
    /// <summary>
    /// Keep-awake writes a phone refused (applied-state key -> Clock time). Some ROMs (ColorOS, MIUI) refuse "settings
    /// put" from adb unless a developer option allows it: adb exits 255 every time, and the round used to try again,
    /// starting adb and throwing, every few seconds for as long as the phone stayed connected. A refusal is tried again
    /// after <see cref="AwakeRetryMs"/>, at once when the setting (and so the key) changes, or when the phone reconnects.
    /// </summary>
    private readonly Dictionary<string, long> _awakeRefused = [];
    internal const long AwakeRetryMs = 10 * 60_000;
    /// <summary>
    /// Other steps a phone refused ("serial:step" -> Clock time): setting the reverse rule (tried again after
    /// <see cref="ReverseRetryMs"/>) and putting stay_on_while_plugged_in back (after <see cref="AwakeRetryMs"/>, the same
    /// ROMs refuse it). Without it each round, every few seconds, started adb for the same refusal again. Forgotten when the
    /// phone leaves, so a phone plugged in again is asked at once.
    /// </summary>
    private readonly Dictionary<string, long> _stepRefused = [];
    internal const long ReverseRetryMs = 60_000;
    /// <summary>
    /// "set-home-activity" refused (the app has not enabled its home entry yet) and a USB role the phone still keeps after
    /// the script's swap (UsbSwapPending): both are asked again after this, not every round. The swap's stop command alone
    /// waits up to five seconds on the phone.
    /// </summary>
    internal const long HomeRetryMs = 30_000, SwapRetryMs = 30_000;

    private bool StepRefused(string device, string step, long retryMs) =>
        _stepRefused.TryGetValue($"{device}:{step}", out var at) && Clock() - at < retryMs;

    /// <returns>Whether it is the first refusal of this step since the phone came (said once; the retries stay quiet).</returns>
    private bool NoteStepRefused(string device, string step)
    {
        var first = !_stepRefused.ContainsKey($"{device}:{step}");
        _stepRefused[$"{device}:{step}"] = Clock();
        return first;
    }
    /// <summary>Phones this agent process has already woken since it started (see LightPanel).</summary>
    private readonly HashSet<string> _seen = [];
    private volatile string[] _missingApp = [];

    /// <summary>Connected phones that do not have the PhoneBox app yet (installed from Settings, e.g. after winget / Scoop).</summary>
    public string[] MissingApp => _missingApp;
    private const string Rule = "tcp:8765";
    private string TargetRule => $"tcp:{usb?.Port ?? endpoint?.Port ?? 8765}";
    private readonly Dictionary<string, long> _keyTriedAt = []; // serial -> when its key was last asked for (Ensure only)
    private readonly HashSet<string> _oldApp = [];              // phones already told that their app is too old
    private readonly HashSet<string> _reverseSet = [];          // phones whose reverse rule this agent set (read only for Android 5 and 6)
    private readonly Dictionary<string, int> _sdk = [];         // serial -> Android API level, asked once per connection
    private readonly Dictionary<string, string> _transport = []; // serial -> adb transport id its remembered rule was set on
    // serial -> API level of each attached phone this agent set its rule on, kept when Settings › Phone connection
    // selects another phone (_reverseSet and _sdk follow the selection), so a stop can still take that rule off
    private readonly Dictionary<string, int> _setHere = [];
    // phones a "reverse" command was sent to that has not answered (cancelled by a stop, or timed out): the adb server
    // may have applied it, so a stop removes it too (removing a rule that isn't there does no harm)
    private readonly HashSet<string> _pending = [];
    private readonly string _originalsPath = Path.Combine(cfg.DataDir, "standby-originals.json");
    private Dictionary<string, string>? _originals;
    private Dictionary<string, string> Originals => _originals ??= LoadOriginals();
    internal const long KeyRetryMs = 30_000;
    // asked again now and then even when known: an app whose data was cleared has a new key and no pin, and can't say so
    internal const long KeyRefreshMs = 120_000;

    private string _lastState = "";
    // adb serial -> when its own rule was last seen in "reverse --list" or set (see RuleCheckInterval); rounds only
    private readonly Dictionary<string, long> _ruleSeenAt = [];
    // when "adb devices -l" last answered for the remembered Wi-Fi phones' serial numbers (see ReadHwSerialsAsync); rounds only
    private long _hwCheckedAt = long.MinValue / 2; // "long ago" without overflowing Clock() - it
    private int _recheck; // 1: the next round asks every phone again (set from outside the rounds)

    /// <summary>
    /// Makes the next round ask each phone for its rules again instead of trusting what it saw within
    /// <see cref="RuleCheckInterval"/>: the USB panel stream dropped, so the rule may be gone.
    /// </summary>
    public void Recheck() => Interlocked.Exchange(ref _recheck, 1);

    private readonly AdbTransports _transports = new();
    private volatile string[] _posing = []; // attached, but not confirmed as what they look like

    /// <summary>What adb says about its devices of one kind ("-d" USB, "-e" TCP). No answer in time says nothing.</summary>
    private static async Task<AdbTransports.Kind> AskKind(string adb, string kind, CancellationToken ct)
    {
        if (SessionEnding) throw new OperationCanceledException("the session is ending");
        var psi = new ProcessStartInfo(adb)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppPaths.NeutralCwd,
        };
        psi.ArgumentList.Add(kind);
        psi.ArgumentList.Add("get-serialno");
        try
        {
            var r = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(8), ct);
            return AdbTransports.Kind.Parse(r.ExitCode == 0, r.Output, r.Error);
        }
        catch (TimeoutException) { return default; }
    }

    /// <summary>The listed devices with adb's number of each connection, null when adb failed or did not answer.</summary>
    private static async Task<IReadOnlyDictionary<string, string>?> Connections(string adb, CancellationToken ct)
    {
        try { return AdbTransports.ParseConnections(await Adb(adb, ["devices", "-l"], ct)); }
        catch (Exception ex) when (ex is IOException or TimeoutException) { return null; }
    }

    private void ForgetChecks()
    {
        _ruleSeenAt.Clear();
        _hwCheckedAt = long.MinValue / 2;
    }

    private bool Fresh(long seenAt) => Clock() - seenAt < (long)RuleCheckInterval.TotalMilliseconds;

    private sealed record AdbLocation(string? Configured, string Path);
    internal Func<string?, string?> Finder { get; init; } = FindAdb; // tests count the lookups
    private volatile AdbLocation? _adbFound;

    /// <summary>
    /// <see cref="FindAdb"/>, remembered (#1620: each round looked in every PATH folder and the WinGet packages): found
    /// again only when Settings' adb path changes or the file it found is gone. Not finding it is not remembered, so an
    /// adb installed meanwhile is found at the next round.
    /// </summary>
    internal string? ResolveAdb()
    {
        var configured = cfg.Get().AdbPath;
        if (_adbFound is { } known && known.Configured == configured && File.Exists(known.Path)) return known.Path;
        var found = Finder(configured);
        _adbFound = found is null ? null : new AdbLocation(configured, found);
        return found;
    }
    private volatile string[] _devices = [];
    private volatile string[] _all = [];
    private volatile string[] _unauthorized = [];
    // adb serial -> the phone's own serial number (ro.serialno), read once per connection, only while phones are
    // remembered for Wi-Fi ADB (see AdbAutoConnect): it ties a phone's USB and Wi-Fi serials together
    private readonly Dictionary<string, string> _hw = [];
    // adb serial -> the adb transport id the serial number in _hw was read on: a new connection under the same adb serial
    // (replugged between two rounds, or another phone given the same Wi-Fi address) gets a new id, and is read again
    private readonly Dictionary<string, string> _hwTransport = [];
    // adb serial -> failed serial-number reads in a row and when to ask again: a device that doesn't answer getprop (each
    // try can take the whole adb timeout) must not stall every round
    private readonly Dictionary<string, (int Failures, long NextAt)> _hwRetry = [];
    private volatile IReadOnlyDictionary<string, string> _hwView = new Dictionary<string, string>();

    public bool Connected => _devices.Length > 0;
    /// <summary>Why the phone is missing from adb although it reports in over Wi-Fi (see <see cref="UsbDoctor"/>), or null.</summary>
    public string? UsbProblem => UsbDoctor.Diagnose(ChargeGuard.LastReport, Connected, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private string? _lastProblem;
    public string Devices => string.Join(", ", _devices);
    /// <summary>Connected phones after the deviceSerial filter (the phone mic picks the first one).</summary>
    public string[] DeviceList => _devices;
    /// <summary>All attached devices, before the deviceSerial filter (for the settings page).</summary>
    public string[] AllDevices => _all;
    /// <summary>Attached devices that haven't accepted this computer's adb key yet ("unauthorized"), for the settings page.</summary>
    public string[] Unauthorized => _unauthorized;
    /// <summary>USB phones attached now that wait for Trust on this computer (see <see cref="UsbTrust"/>).</summary>
    public string[] Untrusted => trust?.Pending ?? [];

    /// <summary>
    /// <see cref="Untrusted"/> with the name and model each phone reports, as far as read (the settings page asks for
    /// <see cref="DeviceEntries"/> first, which reads them). A phone that is not trusted chooses those words itself: they
    /// are cut short here and the page shows them as text.
    /// </summary>
    internal DeviceEntry[] UntrustedEntries()
    {
        var pending = Untrusted;
        if (pending.Length == 0) return [];
        var names = Names.Snapshot();
        static string? Cut(string? s) => s is null ? null : s.Length > 64 ? s[..64] : s;
        return pending.Select(s => names.TryGetValue(s, out var i)
            ? new DeviceEntry(s, [s], Cut(i.Name), Cut(i.Model), null)
            : new DeviceEntry(s, [s], null, null, null)).ToArray();
    }

    internal AdbDeviceNames Names { get; init; } = new();

    /// <summary>
    /// One entry per attached phone for the settings page (#951), with the names read so far; starts reading the missing ones
    /// in the background (see <see cref="AdbDeviceNames"/>), so the first answer may have serials alone.
    /// </summary>
    internal DeviceEntry[] DeviceEntries()
    {
        var all = _all;
        Names.Observe(ResolveAdb(), all);
        return AdbDeviceNames.Group(all, Names.Snapshot(), cfg.Get().DeviceSerial);
    }

    /// <summary>
    /// Whether the agent uses this attached device now, by the same rule as its own round (<see cref="AdbAutoConnect.Choose"/>):
    /// "Phone to use" naming a remembered phone's serial number, its USB / Wi-Fi choice and its Wi-Fi connection all count.
    /// For whoever acts on a phone outside the round (installing and updating the app), checked again just before acting.
    /// </summary>
    public bool UsesDevice(string serial) => !_posing.Contains(serial, StringComparer.Ordinal)
        && Uses(serial, _all, cfg.Get(), _hwView, auto?.Phones ?? [])
        && (trust is null || UsbTrust.IsTrusted(cfg.Get(), serial)); // a USB phone nobody trusted here is not installed to either

    internal static bool Uses(string serial, string[] all, AgentConfig settings, IReadOnlyDictionary<string, string> hw,
        IReadOnlyList<RememberedPhone> phones)
    {
        if (!all.Contains(serial, StringComparer.Ordinal)) all = [.. all, serial];
        return AdbAutoConnect.Choose(all, settings, hw, phones).Contains(serial, StringComparer.Ordinal);
    }

    /// <summary>"Phone to use" names this device: by its adb serial, or by the serial number of the remembered phone it is.</summary>
    private bool Pinned(AgentConfig c, string device) =>
        !string.IsNullOrEmpty(c.DeviceSerial) && (c.DeviceSerial == device
            || (_hwView.TryGetValue(device, out var hw) && hw == c.DeviceSerial && (auto?.Phones.Any(p => p.HwSerial == hw) ?? false)));

    /// <summary>
    /// Whether "Phone to use" names the phone behind any of these adb serials (a tunnel request's, from
    /// <see cref="UsbLink.SerialsOf"/>): by an adb serial, or by the serial number of the remembered phone it is.
    /// </summary>
    public bool PinnedAny(AgentConfig c, IEnumerable<string> serials) => serials.Any(s => Pinned(c, s));

    /// <summary>
    /// The name that stays with a phone across connections: a remembered phone's serial number (its Wi-Fi address and port
    /// change), else the adb serial itself, as before. For what is kept about a phone between rounds.
    /// </summary>
    public string StableIdOf(string serial) =>
        _hwView.TryGetValue(serial, out var hw) && (auto?.Phones.Any(p => p.HwSerial == hw) ?? false) ? hw : serial;

    /// <summary>The Wi-Fi ADB serials adb has for the phone with this serial number (to disconnect them).</summary>
    internal string[] NetworkSerialsOf(string hwSerial)
    {
        var hw = _hwView;
        return _all.Where(s => AgentConfig.IsNetworkSerial(s) && hw.TryGetValue(s, out var h) && h == hwSerial).ToArray();
    }

    /// <summary>All attached ADB serials (USB or Wi-Fi) known to belong to the phone with this hardware serial number.</summary>
    internal string[] SerialsForHw(string hwSerial)
    {
        var hw = _hwView;
        return _all.Where(s => hw.TryGetValue(s, out var h) && string.Equals(h, hwSerial, StringComparison.Ordinal)).ToArray();
    }
    public event Action? StateChanged;
    private static readonly byte[] TrackDevicesRequest = "0012host:track-devices"u8.ToArray();

    /// <summary>
    /// True for a minute after Windows starts ending the session (shutdown, restart, sign-out). A process started then
    /// can't initialize, and Windows shows "adb.exe - Application Error (0xc0000142)" for it (#179), so no adb is
    /// started. Windows sends no event when a shutdown is cancelled (an app refused to close); if the agent is still
    /// running after the minute, the session went on, and adb runs again. Also true for as long as Windows itself says
    /// the session is shutting down (SM_SHUTTINGDOWN, <see cref="ShuttingDown"/>): the SessionEnding event can reach this
    /// process after the first adb has already been started or has lost its server (#1658).
    /// </summary>
    internal static bool SessionEnding
    {
        get
        {
            var since = Interlocked.Read(ref _endingSince);
            return (since != 0 && Clock() - since < EndingWindowMs) || ShuttingDown();
        }
    }

    /// <summary>Whether Windows reports the session as shutting down; a seam for the tests. Always false elsewhere.</summary>
    internal static Func<bool> ShuttingDown { get; set; } = SystemShuttingDown;

    private static bool SystemShuttingDown() => OperatingSystem.IsWindows() && GetSystemMetrics(0x2000 /* SM_SHUTTINGDOWN */) != 0;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    internal static void MarkSessionEnding() => Interlocked.Exchange(ref _endingSince, Math.Max(1, Clock()));
    internal static Func<long> Clock { get; set; } = () => Environment.TickCount64;
    internal const long EndingWindowMs = 60_000;
    internal static void ResetSessionEnding() => Interlocked.Exchange(ref _endingSince, 0); // tests
    private static long _endingSince;

    internal bool UseTrackDevices { get; init; } = true;
    /// <summary>
    /// How long a phone's own rule, once seen in "reverse --list" (or set by this agent), is taken as still there without
    /// asking again (#1620: one adb process per phone every round). Only while track-devices runs: adb then reports every
    /// unplug, replug and server restart, and each of those, a new tracker connection and a dropped USB panel stream (see
    /// <see cref="Recheck"/>) make the next round ask again. The "adb devices" fallback has no such signal and asks every round.
    /// </summary>
    internal TimeSpan RuleCheckInterval { get; init; } = TimeSpan.FromSeconds(60);
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(4);
    /// <summary>
    /// How long to wait after the adb server's tracker connection is lost before asking adb anything: when the loss is
    /// Windows ending the session (it kills the adb server first), the SessionEnding event or SM_SHUTTINGDOWN may not be
    /// set yet, and "adb devices" would start a new server that cannot initialize (#1658). Only after a lost tracker.
    /// </summary>
    internal TimeSpan TrackerLossGrace { get; init; } = TimeSpan.FromSeconds(1);
    internal TimeSpan TrackHandshakeTimeout { get; init; } = TimeSpan.FromSeconds(8);
    internal TimeSpan TrackHealthInterval { get; init; } = TimeSpan.FromMinutes(1);
    internal Func<IPEndPoint?> ResolveTrackEndpoint { get; init; } = AdbServerEndpoint;
    internal Func<IPEndPoint, CancellationToken, Task<Stream>>? ConnectTrackServer { get; init; }
    /// <summary>
    /// Starts the local adb server in its own transient systemd user scope on Linux so stopping, restarting or updating
    /// phonebox.service does not kill the shared adb daemon under systemd's default KillMode=control-group.
    /// </summary>
    internal Func<string, CancellationToken, Task> StartDetachedServer { get; init; } = StartDetachedServerAsync;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
#if WINDOWS
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => MarkSessionEnding();
#endif
        // rounds end on their own token too: a stop cancels the one that is running, so the rule can come off before
        // the agent's port closes instead of after it (RemoveBeforeThePortCloses)
        using var rounds = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _rounds = rounds;
        lifetime?.ApplicationStopping.Register(RemoveBeforeThePortCloses);
        TakeHandoff(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        Stream? trackStream = null;
        CancellationTokenSource? trackCts = null;
        Task<(string Serial, string State)[]?>? pendingTrackRead = null;
        (string Serial, string State)[]? trackedDevices = null;
        long validateTrackerAt = 0;
        var trackerLost = false; // a tracker was open and has been closed since: the next fallback round waits a moment first

        async Task CloseTrackerAsync()
        {
            if (trackStream is not null) { trackerLost = true; _transports.Forget(); } // the server that comes next may be another one
            try { trackCts?.Cancel(); }
            catch (ObjectDisposedException) { }
            trackStream?.Dispose();
            if (pendingTrackRead is { } read)
            {
                try { await read; }
                catch (Exception) { }
            }
            trackCts?.Dispose();
            trackStream = null;
            trackCts = null;
            pendingTrackRead = null;
            trackedDevices = null;
            Recheck(); // changes in the gap went unreported
        }

        async Task<bool> RunRoundAsync((string Serial, string State)[]? prelisted)
        {
            await _round.WaitAsync(ct);
            try
            {
                if (_stopping) return false;
                try { return await EnsureCoreAsync(rounds.Token, prelisted); }
                catch (OperationCanceledException) when (SessionEnding && !ct.IsCancellationRequested
                    && !rounds.IsCancellationRequested && !_stopping)
                {
                    return false;
                }
                catch (TimeoutException ex) when (prelisted is not null)
                {
                    Report($"adb error: {ex.Message}");
                    return false;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Report($"adb error: {ex.Message}");
                    return true;
                }
            }
            finally { _round.Release(); }
        }

        async Task DelayNextRoundAsync() => await Task.Delay(PollInterval, rounds.Token);

        // The round without a tracker ("adb devices" starts a server when none runs). Right after a tracker was lost it waits
        // a moment and looks at the session again, because the loss may be Windows ending the session (#1658).
        async Task<bool> FallbackRoundAsync()
        {
            if (trackerLost)
            {
                trackerLost = false;
                await Task.Delay(TrackerLossGrace, rounds.Token);
            }
            if (SessionEnding) return false;
            return await RunRoundAsync(prelisted: null);
        }

        bool TryFindAdb(out string? adbExe)
        {
            try
            {
                adbExe = ResolveAdb();
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                adbExe = null;
                Report($"adb error: {ex.Message}");
                return false;
            }
        }

        try
        {
            while (!ct.IsCancellationRequested && !_stopping)
            {
                // while the session is ending nothing is started; the loop goes on, for a shutdown that is cancelled
                if (SessionEnding)
                {
                    await CloseTrackerAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                var endpoint = UseTrackDevices ? ResolveTrackEndpoint() : null;
                if (endpoint is null)
                {
                    await CloseTrackerAsync();
                    await FallbackRoundAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                if (!TryFindAdb(out var preflightAdb))
                {
                    await CloseTrackerAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                if (preflightAdb is null)
                {
                    await CloseTrackerAsync();
                    await FallbackRoundAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                if (trackStream is null)
                {
                    try
                    {
                        (trackStream, trackCts, trackedDevices) = await OpenTrackerAsync(endpoint, rounds.Token);
                        trackerLost = false;
                        Recheck();
                        Watchdog.Answered();
                        validateTrackerAt = Environment.TickCount64 + (long)TrackHealthInterval.TotalMilliseconds;
                    }
                    catch (TimeoutException ex)
                    {
                        await CloseTrackerAsync();
                        await _round.WaitAsync(ct);
                        try
                        {
                            if (_stopping) return;
                            if (_restarted) { _restarted = false; log.LogWarning("adb server still does not answer after the restart"); }
                            if (TryFindAdb(out var adbExe) && adbExe is not null && RestartDue(Environment.TickCount64))
                                await RestartAdbServerAsync(adbExe, rounds.Token);
                            Report($"adb error: {ex.Message}");
                        }
                        finally { _round.Release(); }
                        await DelayNextRoundAsync();
                        continue;
                    }
                    catch (Exception ex) when (ex is IOException or SocketException)
                    {
                        // the connect failed: the server may be gone because the session is ending, so the grace applies here too
                        trackerLost = true;
                        _transports.Forget(); // the server that comes next may be another one
                        await CloseTrackerAsync();
                        if (ex is SocketException && !_stopping) await StartDetachedServer(preflightAdb, rounds.Token);
                        await FallbackRoundAsync();
                        await DelayNextRoundAsync();
                        continue;
                    }
                }

                if (!await RunRoundAsync(trackedDevices))
                {
                    await CloseTrackerAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                pendingTrackRead ??= ReadTrackFrameAsync(trackStream, trackCts!.Token);
                var emptySnapshot = DevicesOf(trackedDevices!).Length == 0;
                (string Serial, string State)[]? nextDevices;
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(rounds.Token);
                var delayTask = Task.Delay(emptySnapshot
                    ? TimeSpan.FromMilliseconds(Math.Clamp(validateTrackerAt - Environment.TickCount64, 0, int.MaxValue))
                    : PollInterval, delayCts.Token);
                if (await Task.WhenAny(pendingTrackRead, delayTask) == delayTask)
                {
                    await delayTask;
                    // Selected phones answer maintenance calls below; an empty or filtered cache must periodically prove the tracker still answers.
                    if (emptySnapshot || (Environment.TickCount64 >= validateTrackerAt
                        && !Connected
                        && !DevicesOf(trackedDevices).Any(d => OriginalKey(d) is not null && !StandbyOn(d))))
                        await CloseTrackerAsync();
                    continue;
                }
                delayCts.Cancel();
                try { await delayTask; }
                catch (OperationCanceledException) when (!rounds.IsCancellationRequested) { }
                var completedRead = pendingTrackRead;
                pendingTrackRead = null;
                try { nextDevices = await completedRead; }
                catch (Exception ex) when (ex is IOException or SocketException)
                {
                    Report($"adb error: {ex.Message}");
                    await CloseTrackerAsync();
                    await DelayNextRoundAsync();
                    continue;
                }

                if (nextDevices is not null)
                {
                    Recheck(); // a phone came, went or changed state: its rule may be gone (adb binds it to the connection)
                    Watchdog.Answered();
                    validateTrackerAt = Environment.TickCount64 + (long)TrackHealthInterval.TotalMilliseconds;
                    trackedDevices = nextDevices;
                    continue;
                }

                // Keep the last snapshot until a new connection reports its first frame, avoiding a false unplug/replug.
                await CloseTrackerAsync();
                await DelayNextRoundAsync();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || rounds.IsCancellationRequested || _stopping) { }
        finally { await CloseTrackerAsync(); }
    }

    private async Task<(Stream Stream, CancellationTokenSource Cts, (string Serial, string State)[] Devices)> OpenTrackerAsync(
        IPEndPoint endpoint, CancellationToken ct)
    {
        var tracker = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(tracker.Token);
        handshake.CancelAfter(TrackHandshakeTimeout);
        Stream? stream = null;
        try
        {
            stream = await (ConnectTrackServer ?? ConnectTrackServerAsync)(endpoint, handshake.Token);
            await stream.WriteAsync(TrackDevicesRequest, handshake.Token);
            await stream.FlushAsync(handshake.Token);

            var status = new byte[4];
            await ReadRequiredAsync(stream, status, "track-devices status", handshake.Token);
            var answer = Encoding.ASCII.GetString(status);
            if (answer == "FAIL")
            {
                var lengthBytes = new byte[4];
                await ReadRequiredAsync(stream, lengthBytes, "track-devices error length", handshake.Token);
                if (!TryParseHexLength(lengthBytes, out var length)) throw new IOException("ADB returned an invalid error length");
                var message = new byte[length];
                await ReadRequiredAsync(stream, message, "track-devices error", handshake.Token);
                throw new IOException($"ADB track-devices failed: {Encoding.UTF8.GetString(message)}");
            }
            if (answer != "OKAY") throw new IOException($"ADB returned an invalid track-devices status: {answer}");
            var devices = await ReadTrackFrameAsync(stream, handshake.Token)
                ?? throw new IOException("ADB closed track-devices before the first snapshot");
            return (stream, tracker, devices);
        }
        catch (OperationCanceledException ex) when (handshake.IsCancellationRequested && !tracker.IsCancellationRequested)
        {
            stream?.Dispose();
            tracker.Dispose();
            throw new TimeoutException("ADB track-devices handshake timed out", ex);
        }
        catch
        {
            stream?.Dispose();
            tracker.Dispose();
            throw;
        }
    }

    private static async Task<Stream> ConnectTrackServerAsync(IPEndPoint endpoint, CancellationToken ct)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<(string Serial, string State)[]?> ReadTrackFrameAsync(Stream stream, CancellationToken ct)
    {
        var lengthBytes = new byte[4];
        if (!await ReadExactlyOrEofAsync(stream, lengthBytes, ct)) return null;
        if (!TryParseHexLength(lengthBytes, out var length)) throw new IOException("ADB returned an invalid track-devices length");
        var payload = new byte[length];
        if (length > 0 && !await ReadExactlyOrEofAsync(stream, payload, ct))
            throw new IOException("ADB closed track-devices in the middle of a snapshot");
        return ParseDeviceEntries(Encoding.UTF8.GetString(payload));
    }

    private static async Task ReadRequiredAsync(Stream stream, Memory<byte> buffer, string part, CancellationToken ct)
    {
        if (!await ReadExactlyOrEofAsync(stream, buffer, ct)) throw new IOException($"ADB closed while reading {part}");
    }

    private static async Task<bool> ReadExactlyOrEofAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[read..], ct);
            if (count == 0)
            {
                if (read == 0) return false;
                throw new IOException("ADB closed in the middle of a track-devices frame");
            }
            read += count;
        }
        return true;
    }

    private volatile bool _stopping;
    private volatile CancellationTokenSource? _rounds;
    private readonly SemaphoreSlim _round = new(1, 1); // one Ensure round at a time, and none while the rule comes off

    /// <summary>
    /// A regular stop (Quit in the tray, an update, a restart) takes this agent's rule off the phone. Left behind, it
    /// points at a port nobody listens on any more; the panel keeps connecting there, and the adb server stops
    /// answering everyone (the next agent included) until it is restarted. It has to happen when the stop begins:
    /// the agent's port closes before the services are stopped, and the adb server hung within a second of that.
    /// </summary>
    private void RemoveBeforeThePortCloses()
    {
        _stopping = true; // a round that is still running sets no rule from here on (see Ensure)
        // That round also uses _reverseSet and _sdk, which are not shared safely, so it is cancelled (its adb calls end
        // at once) and the rule comes off once it has stopped. The callbacks of the cancel run on the thread pool, not
        // on this thread (the tray's UI thread on Quit). Should it still not have stopped within the (bounded) wait,
        // the rule is tried again in StopAsync, after the loop ended.
        try { _ = _rounds?.CancelAsync(); }
        catch (ObjectDisposedException) { } // the loop has already ended
        if (!_round.Wait(RoundStopWait)) return;
        try
        {
            // on the thread pool: Quit in the tray stops the agent from the UI thread, whose context the awaits
            // inside would wait for while this blocks it. Not done within StopBudget and a second (a busy thread
            // pool), StopAsync waits for the rest; no round can start meanwhile, the loop ends on _stopping.
            _cleanup = Task.Run(() => RemoveOwnRulesAsync(CancellationToken.None));
            _cleanup.Wait(StopBudget + TimeSpan.FromSeconds(1));
        }
        catch (AggregateException) { }
        finally { _round.Release(); }
    }

    private volatile Task? _cleanup; // the removal started when the stop began

    /// <summary>How long a stop may spend taking the rule off the phones, all of them together (tests give more).</summary>
    internal TimeSpan StopBudget { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>How long the start of a stop waits for a cancelled round to end before leaving the rule to StopAsync.</summary>
    internal TimeSpan RoundStopWait { get; init; } = TimeSpan.FromSeconds(2);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping = true;
        await base.StopAsync(cancellationToken);
        if (_cleanup is { } started)
        {
            try { await started.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { } // the host's own shutdown deadline
        }
        // no lifetime (the tests), or a round was still running when the stop began: the loop has ended now
        else await RemoveOwnRulesAsync(cancellationToken);
    }

    internal async Task RemoveOwnRulesAsync(CancellationToken ct)
    {
        // The selected phones, and any other attached phone this agent set its rule on: Settings › Phone connection may
        // have switched to another phone since, which leaves the earlier one out of _devices with the rule still on it.
        var attached = _all.Union(_posing).ToArray(); // the rule may be from before adb stopped confirming the connection
        var phones = _devices.Union(_setHere.Keys.Where(attached.Contains)).Union(_pending.Where(attached.Contains)).ToArray();
        if (SessionEnding || phones.Length == 0 || ResolveAdb() is not { } adb) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(StopBudget); // the agent is closing: never hold that up for long
        // Android 5 and 6 can't list their rules (see Ensure; asking even drops the connection): the one this agent set
        // is remembered instead. So is the rule on a phone whose version isn't known (its version read was cancelled):
        // it may be one of those. Only a phone known to be newer is asked. A phone no longer selected keeps its level
        // in _setHere. Read here, before the phones run side by side: the sets are only ever touched from one thread
        // at a time.
        var remembered = phones.ToDictionary(d => d, RememberedRule);
        // all phones at once, each with the whole budget: a slow phone must not leave the next one its stale rule
        var removed = await Task.WhenAll(phones.Select(d => RemoveOwnedRuleAsync(adb, d, remembered[d], limit.Token)));
        var handedOver = phones.Where((_, index) => removed[index]).ToArray();
        foreach (var d in handedOver) ForgetRule(d);
        if (handedOver.Length > 0) WriteHandoff(handedOver);
    }

    private bool? RememberedRule(string device)
    {
        var sdk = _sdk.GetValueOrDefault(device);
        return (sdk > 0 ? sdk : _setHere.GetValueOrDefault(device)) > 23 ? null
            : _reverseSet.Contains(device) || _setHere.ContainsKey(device) || _pending.Contains(device);
    }

    private void ForgetRule(string device)
    {
        _reverseSet.Remove(device);
        _setHere.Remove(device);
        _pending.Remove(device);
    }

    private async Task<bool> RemoveOwnedRuleAsync(string adb, string device, bool? remembered, CancellationToken ct)
    {
        try
        {
            // A newer agent may have taken the phone over. Never remove that agent's rule.
            if (!(remembered ?? HasOwnRule(await Adb(adb, ["-s", device, "reverse", "--list"], ct)))) return false;
            await Adb(adb, ["-s", device, "reverse", "--remove", Rule], ct);
            log.LogInformation("{Device}: adb reverse removed", device);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            log.LogInformation("{Device}: could not remove adb reverse ({Message})", device, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The phones whose rule a stop took off, for the agent that starts next (a restart, an update): it sets the rule
    /// again without waking the phone or opening the panel, as it did when the rule was still there. Kept only briefly.
    /// </summary>
    internal string HandoffPath => Path.Combine(Path.GetDirectoryName(cfg.Path) ?? AppPaths.ConfigDir, "usb-handoff.json");

    private sealed record Handoff(long Until, string[] Serials);

    private void WriteHandoff(string[] serials)
    {
        try
        {
            var until = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + QuietAfterRestartMs;
            AppPaths.WriteAllTextPrivate(HandoffPath, System.Text.Json.JsonSerializer.Serialize(new Handoff(until, serials)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogInformation("could not note the phones for the next start ({Message})", ex.Message);
        }
    }

    /// <summary>Reads (and deletes) what the previous agent left in <see cref="HandoffPath"/>.</summary>
    internal void TakeHandoff(long nowUnixMs)
    {
        Handoff? handoff;
        try
        {
            if (!File.Exists(HandoffPath)) return;
            handoff = System.Text.Json.JsonSerializer.Deserialize<Handoff>(File.ReadAllText(HandoffPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { handoff = null; }
        try { File.Delete(HandoffPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // expired, or from a clock that has jumped: the phones count as newly plugged in
        if (handoff?.Serials is not { } serials || handoff.Until - nowUnixMs is not (> 0 and <= QuietAfterRestartMs) || serials.Length == 0) return;
        _quiet.UnionWith(serials.Where(x => !string.IsNullOrEmpty(x)));
        _quietUntil = Environment.TickCount64 + (handoff.Until - nowUnixMs);
    }

    internal AdbWatchdog Watchdog { get; init; } = new();

    /// <summary>
    /// The adb server took the "devices" call but never answered it for a minute: it is hung (an agent that was killed
    /// left its rule behind, for one) and nothing gets through until it is restarted. adb's own kill-server asks the
    /// server itself, which a hung one may never answer, so its process is ended too; the next round's adb starts a
    /// fresh server, which also drops every reverse rule.
    /// </summary>
    internal async Task RestartAdbServerAsync(string adb, CancellationToken ct)
    {
        if (AdbServerPort() is not { } port)
        {
            // ADB_SERVER_SOCKET or ANDROID_ADB_SERVER_ADDRESS: a server somewhere else, not ours to restart
            if (!_remoteLogged) log.LogWarning("adb server has not answered for a minute; it is not a local one (ADB_SERVER_SOCKET or "
                + "ANDROID_ADB_SERVER_ADDRESS is set), so the agent doesn't restart it");
            _remoteLogged = true;
            return;
        }
        var pid = await FindServerPid(port, ct);
        // an install may have begun meanwhile (the lookup takes a moment): ending the server would cut it short. Nor
        // is adb started while the session ends (see SessionEnding; RunAdb doesn't cover the kill-server below).
        // Nothing awaits between here and kill-server.
        if (CalledOffForInstall()) return;
        if (SessionEnding) { log.LogInformation("the session is ending: the adb server restart is called off"); return; }
        if (pid is null)
            // kill-server is all that is left, and a hung server may not answer it: the log must not claim a restart
            log.LogWarning("adb server has not answered for a minute, and its process on port {Port} could not be found: "
                + "only asking it to stop (adb kill-server)", port);
        else log.LogWarning("adb server has not answered for a minute: restarting it (process {Pid})", pid);
        // the phones that had their rule keep their screen as it is when it is set again: not woken, no panel opened
        _quietUntil = Environment.TickCount64 + QuietAfterRestartMs;
        _quiet.Clear();
        _quiet.UnionWith(_all);
        _quiet.UnionWith(_setHere.Keys);
        // A fresh server has no reverse rules and numbers its transports from 1 again, so with one phone the transport
        // id can come back unchanged: on Android 5 and 6 nothing else would tell that the remembered rule is gone.
        _reverseSet.Clear();
        ForgetChecks();
        _transport.Clear();
        _transports.Forget();
        _hw.Clear(); // for the same reason: a phone's serial number is read again on the new server's connection
        _hwTransport.Clear();
        _hwRetry.Clear();
        _setHere.Clear();
        _pending.Clear();
        _restarted = true;
        try { await ToolProcess.RunAsync(new ProcessStartInfo(adb) { ArgumentList = { "kill-server" } }, TimeSpan.FromSeconds(3), ct); }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception) { }
        if (pid is not { } id || CalledOffForInstall()) return;
        try
        {
            using var process = Process.GetProcessById(id);
            // only adb itself: whatever else may hold the port is left alone
            if (!process.HasExited && process.ProcessName.Equals("adb", StringComparison.OrdinalIgnoreCase)) process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            log.LogInformation("could not end the adb server ({Message})", ex.Message);
        }
    }

    private bool _remoteLogged;

    /// <summary>An app install started after the restart was decided on: the restart (or what is left of it) is called off.</summary>
    private bool CalledOffForInstall()
    {
        if (!InstallRunning) return false;
        log.LogInformation("an app install started: the adb server restart is called off");
        return true;
    }

    /// <summary>
    /// The adb server's port as adb itself picks it, or null when ADB_SERVER_SOCKET or a non-local
    /// ANDROID_ADB_SERVER_ADDRESS points adb at a server elsewhere.
    /// </summary>
    internal static int? AdbServerPort()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ADB_SERVER_SOCKET"))) return null;
        if (Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_ADDRESS") is { Length: > 0 } address
            && address.Trim() is not ("localhost" or "127.0.0.1" or "::1" or "[::1]")) return null;
        return int.TryParse(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var p) && p is > 0 and < 65536 ? p : 5037;
    }

    internal static IPEndPoint? AdbServerEndpoint()
    {
        if (AdbServerPort() is not { } port) return null;
        var address = Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_ADDRESS")?.Trim();
        return new IPEndPoint(address is "::1" or "[::1]" ? IPAddress.IPv6Loopback : IPAddress.Loopback, port);
    }

    internal static bool TryParseHexLength(ReadOnlySpan<byte> hex, out int length)
    {
        length = 0;
        if (hex.Length != 4) return false;
        foreach (var b in hex)
        {
            var digit = b switch
            {
                >= (byte)'0' and <= (byte)'9' => b - '0',
                >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
                _ => -1,
            };
            if (digit < 0) { length = 0; return false; }
            length = length * 16 + digit;
        }
        return true;
    }

    internal static string[] ParseTrackedDevices(string payload) => DevicesOf(ParseDeviceEntries(payload));

    /// <summary>Each listed device with its state ("device", "unauthorized", "offline"...): "serial\tstate" lines, as both
    /// "adb devices" (after its header) and track-devices print them.</summary>
    internal static (string Serial, string State)[] ParseDeviceEntries(string payload) => payload
        .Split('\n')
        .Select(line => line.Trim().Split('\t'))
        .Where(parts => parts.Length == 2 && parts[0].Length > 0)
        .Select(parts => (Serial: parts[0], State: parts[1]))
        .ToArray();

    /// <summary>The devices ready for use: those in the "device" state.</summary>
    internal static string[] DevicesOf(IEnumerable<(string Serial, string State)> entries) =>
        entries.Where(e => e.State == "device").Select(e => e.Serial).ToArray();

    private bool _restarted; // the next "devices" answer (or its absence) is logged: did the restart help?

    // Phones attached when the adb server was restarted: their rule is set again without waking them (an automatic
    // restart at night must not light up the phones). Kept for a while rather than until the first "devices" answer,
    // which may come before a phone is listed again; one plugged in again meanwhile is not woken either.
    private readonly HashSet<string> _quiet = [];
    private long _quietUntil;
    internal const long QuietAfterRestartMs = 120_000;

    private int _installs;
    private bool _heldForInstall;

    /// <summary>An "adb install" is running (see <see cref="UpdateService"/>): a restart of the adb server would end it.</summary>
    public bool InstallRunning => Volatile.Read(ref _installs) > 0;

    /// <summary>Marks an "adb install" as running until the returned scope is disposed.</summary>
    internal IDisposable Installing()
    {
        Interlocked.Increment(ref _installs);
        return new InstallScope(this);
    }

    private sealed class InstallScope(AdbReverse owner) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref owner._installs); }
    }

    /// <summary>
    /// "devices" timed out: whether the adb server is restarted now. Not while an app install is running: the restart
    /// would cut it short, and an install streaming to an old phone can keep the server busy for a while.
    /// </summary>
    internal bool RestartDue(long now)
    {
        if (InstallRunning)
        {
            if (!_heldForInstall) log.LogInformation("adb server does not answer, but an app install is running: not restarting it meanwhile");
            _heldForInstall = true;
            Watchdog.Answered(); // time spent installing doesn't count: the minute starts again after the install
            return false;
        }
        _heldForInstall = false;
        return Watchdog.Silent(now);
    }

    /// <summary>Finds the adb server's process (the tests replace it, so they never touch a real adb server).</summary>
    internal static Func<int, CancellationToken, Task<int?>> FindServerPid { get; set; } = AdbServerPidAsync;

    /// <summary>The process listening on the adb server's port, or null when that can't be told.</summary>
    private static async Task<int?> AdbServerPidAsync(int port, CancellationToken ct)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // by its full path: a lookup on PATH starts in the agent's own folder, where a planted netstat.exe would win
                var netstat = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netstat.exe"))
                {
                    ArgumentList = { "-ano", "-p", "TCP" },
                    WorkingDirectory = AppPaths.NeutralCwd,
                };
                return ListenerFromNetstat((await ToolProcess.RunAsync(netstat, TimeSpan.FromSeconds(5), ct)).Output, port);
            }
            // by their full paths too (a bare name is looked up in the agent's folder first); many Linux distributions
            // don't install lsof, while ss comes with iproute2
            if (FirstExisting("/usr/sbin/lsof", "/usr/bin/lsof", "/sbin/lsof", "/bin/lsof") is { } lsofPath)
            {
                var lsof = new ProcessStartInfo(lsofPath) { ArgumentList = { "-nP", $"-iTCP:{port}", "-sTCP:LISTEN", "-t" } };
                // lsof that can't start or hangs leaves ss to try (a stop's cancellation still ends the lookup)
                try
                {
                    var output = (await ToolProcess.RunAsync(lsof, TimeSpan.FromSeconds(5), ct)).Output;
                    if (int.TryParse(output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim(), out var pid)) return pid;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception) { }
            }
            if (OperatingSystem.IsLinux() && FirstExisting("/usr/bin/ss", "/bin/ss", "/usr/sbin/ss", "/sbin/ss") is { } ssPath)
            {
                var ss = new ProcessStartInfo(ssPath) { ArgumentList = { "-Hltnp", "sport", "=", $":{port}" } };
                return ListenerFromSs((await ToolProcess.RunAsync(ss, TimeSpan.FromSeconds(5), ct)).Output);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception) { return null; }
    }

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

    /// <summary>
    /// The process in "ss -Hltnp" output: users:(("adb",pid=1234,fd=6)). ss shows it only for the user's own processes
    /// (the adb server normally is one); an empty answer, or one without a process, gives null.
    /// </summary>
    internal static int? ListenerFromSs(string output) =>
        System.Text.RegularExpressions.Regex.Match(output, @"\bpid=(\d+)") is { Success: true } m
        && int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid)
        && pid > 0 ? pid : null;

    /// <summary>
    /// The listener on <paramref name="port"/> in "netstat -ano" output. The state column is translated on a Windows
    /// in another language (ABHÖREN …), so a listener is told by its remote address instead, which is all zeros.
    /// </summary>
    internal static int? ListenerFromNetstat(string output, int port)
    {
        foreach (var line in output.Split('\n'))
        {
            var p = line.Split((char[])[' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 5 && p[0] == "TCP" && p[1].EndsWith(":" + port, StringComparison.Ordinal)
                && p[2] is "0.0.0.0:0" or "[::]:0" && int.TryParse(p[^1], out var pid) && pid > 0)
                return pid;
        }
        return null;
    }

    public async Task OpenPanelAsync()
    {
        var adb = ResolveAdb();
        if (adb is null) return;
        foreach (var d in _devices)
        {
            await Adb(adb, ["-s", d, "shell", "input", "keyevent", "KEYCODE_WAKEUP"], CancellationToken.None);
            await Adb(adb, ["-s", d, "shell", "am", "start", "-n", PanelActivity], CancellationToken.None);
        }
    }

    private ScreenSynchronizer? _screenSync;
    private ScreenSynchronizer ScreenSync => LazyInitializer.EnsureInitialized(ref _screenSync,
        () => new ScreenSynchronizer(ComputerLocked, ApplyScreenAsync));
    /// <summary>Whether this computer is locked, null when that can't be read (tests answer it themselves).</summary>
    internal Func<CancellationToken, bool?> ComputerLocked { get; init; } = OperatingSystem.IsLinux() ? LinuxSessionLock.IsLocked : _ => MacSessionLock.IsLocked();

    public Task<bool> SyncSessionAsync(CancellationToken ct, bool force = false) =>
        ScreenSync.ReconcileAsync(OperatingSystem.IsLinux() ? ChosenUsbPhones() : _devices, ct, force);

    /// <summary>
    /// A phone that connects while the computer lock is followed: true when the lock decided about its screen. On Linux a
    /// lock that can't be read (no systemd, no known compositor) decides nothing, and the phone opens as without the option.
    /// </summary>
    private async Task<bool> FollowedOnConnectAsync(string device, CancellationToken ct)
    {
        if (!cfg.Get().Display.FollowComputerLock) return false;
        if (OperatingSystem.IsMacOS()) { await SyncSessionAsync(ct, force: true); return true; }
        return OperatingSystem.IsLinux() && ChosenUsbPhones().Contains(device) && await SyncSessionAsync(ct, force: true);
    }
    public Task ResetSessionAsync(CancellationToken ct) => ScreenSync.ResetAsync(ct);

    /// <summary>
    /// Light a phone this agent has not woken yet in this session and bring the panel to the front. The trio
    /// (wake key, wm dismiss-keyguard, am start) mirrors the session-sync path below: an app cannot dismiss
    /// its own keyguard while the display is off, and Android 10+ may refuse the sleeping app's request to
    /// come forward ("Background activity start" is logged and blocked) - shell commands via adb are neither.
    /// </summary>


    private async Task LightPanel(
        string device,
        string adb,
        string why,
        CancellationToken ct)
    {
        var standby = StandbyOn(device);

        // Waking the display is independent of the standby setting.
        await Adb(adb,
            ["-s", device, "shell", "input", "keyevent", "KEYCODE_WAKEUP"],
            ct);

        // WakeOnUnlock controls whether we check for and dismiss
        // a swipe-only keyguard.
        if (cfg.Get().Display.WakeOnUnlock &&
            await KeyguardShowingAsync(adb, device, ct))
            await StepOverKeyguardAsync(adb, device, ct);

        var startArguments = new List<string> { "-s", device, "shell", "am", "start", "-n", PanelActivity };
        // Only a standby wake with Wake on unlock on may let the app dismiss the keyguard.
        if (standby && cfg.Get().Display.WakeOnUnlock)
            startArguments.AddRange(["--ez", "agentWake", "true"]);

        await Adb(adb, startArguments, ct);

        log.LogInformation("{Device}: {Why}, panel opened", device, why);
    }

    /// <summary>
    /// Lights a phone only the first time this agent process sees it, and only while standby is on. With
    /// standby off nothing here touches the phone; it is still remembered, so turning standby on later does
    /// not wake a panel that is already running.
    /// </summary>
    private async Task LightIfNew(
    string device,
    string adb,
    string why,
    CancellationToken ct)
    {
        // Remember the phone even when standby or OpenOnConnect is off.
        if (!_seen.Add(device))
            return;

        if (!StandbyOn(device) || !cfg.Get().Display.OpenOnConnect)
            return;

        try
        {
            if (await FollowedOnConnectAsync(device, ct))
            {
                // the phone's screen follows the computer's lock
            }
            else if (await HoldWhileLockedAsync(device, ct))
            {
                // a locked Windows session with the option on: the phone is not lit (see WindowsSessionPolicy)
            }
            else
            {
                await LightPanel(device, adb, why, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _seen.Remove(device);
            throw;
        }
        catch (Exception ex)
        {
            log.LogWarning(
                ex,
                "{Device}: failed to wake phone ({Why})",
                device,
                why);

            _seen.Remove(device);
        }
    }

    private bool _standbyNoSerialLogged;
    /// <summary>
    /// Standby changes a phone's system power setting and dismisses its keyguard, so it only ever acts on the
    /// phone the user named in Settings (deviceSerial). With no phone named it does nothing at all.
    /// </summary>
    private bool StandbyOn(string device)
    {
        var c = cfg.Get();
        return c.Display.Standby != "off" && Pinned(c, device) && UsesDevice(device);
    }

    private async Task ApplyScreenAsync(string device, bool locked, CancellationToken ct)
    {
        var adb = ResolveAdb();
        if (adb is null) throw new IOException("ADB is not available");
        if (locked) await Adb(adb, ["-s", device, "shell", "input", "keyevent", "KEYCODE_SLEEP"], ct);
        else
        {
            await Adb(adb, ["-s", device, "shell", "input", "keyevent", "KEYCODE_WAKEUP"], ct);
            // A secure PIN/password keyguard still needs the user's unlock.
            await StepOverKeyguardAsync(adb, device, ct);
            await Adb(adb, ["-s", device, "shell", "am", "start", "-n", PanelActivity], ct);
        }
        log.LogInformation("{Device}: phone screen {State}", device, locked ? "asleep" : "awake");
    }

    /// <summary>Puts connected phone screens to sleep immediately (e.g. when the lock shortcut is triggered).</summary>
    public async Task SleepPhonesAsync(CancellationToken ct = default)
    {
        var adb = ResolveAdb();
        if (adb is null) return;
        // after the running round: a phone it just connected gets its wake-up before this sleep, not after.
        // A round that hangs does not hold the lock shortcut back for long.
        var held = await _round.WaitAsync(SleepRoundWait, ct);
        try
        {
            // the stop cancels the rounds' token: these calls end with it, so the stop gets the round in time to take
            // the rule off before the port closes (RemoveBeforeThePortCloses)
            CancellationToken stop;
            try { stop = _rounds?.Token ?? CancellationToken.None; }
            catch (ObjectDisposedException) { return; } // the loop has ended: the agent is stopping
            using var calls = CancellationTokenSource.CreateLinkedTokenSource(ct, stop);
            foreach (var d in _devices)
            {
                if (_stopping) return;
                try
                {
                    await Adb(adb, ["-s", d, "shell", "input", "keyevent", "KEYCODE_SLEEP"], calls.Token);
                    log.LogInformation("{Device}: phone screen asleep (lock shortcut)", d);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "{Device}: failed to sleep phone screen", d);
                }
            }
        }
        finally { if (held) _round.Release(); }
    }
    internal TimeSpan SleepRoundWait { get; init; } = TimeSpan.FromSeconds(30);
    private Dictionary<string, string> LoadOriginals()
    {
        if (!File.Exists(_originalsPath)) return [];   // nothing recorded yet: not worth a warning
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_originalsPath)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogWarning("could not read standby-originals.json ({Message}); the phone's own stay_on_while_plugged_in value is lost and the next standby round records whatever it holds now", ex.Message);
            return [];
        }
    }

    private bool SaveOriginals()
    {
        try
        {
            AppPaths.WriteAllTextPrivate(
                _originalsPath,
                JsonSerializer.Serialize(Originals));

            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(
                "could not save standby-originals.json ({Message})",
                ex.Message);

            return false;
        }
    }

    /// <summary>
    /// The key the phone's saved stay_on_while_plugged_in is under, or null when none is saved: its stable name
    /// (<see cref="StableIdOf"/>, so a Wi-Fi phone's backup follows it to a new address and port, and never goes to another
    /// phone given its old address), else its adb serial, as backups were saved before.
    /// </summary>
    private string? OriginalKey(string d) =>
        StableIdOf(d) is var id && Originals.ContainsKey(id) ? id : Originals.ContainsKey(d) ? d : null;

    private async Task<bool> RememberStayOn(string adb, string d, CancellationToken ct)
    {
        if (OriginalKey(d) is not null) return true;     // already recorded, safe to write 0
        var v = (await Adb(adb, ["-s", d, "shell", "settings", "get", "global", "stay_on_while_plugged_in"], ct, anyExit: true)).Trim();
        if (v != "null" && !int.TryParse(v, out _))
        {
            log.LogWarning("{Device}: could not read stay_on_while_plugged_in ({Value}); leaving it alone", d, v);
            return false;                                // an error text is not a value
        }
        var key = StableIdOf(d);
        Originals[key] = v;

        if (SaveOriginals())
            return true;

        // Don't leave an unsaved value looking like a durable backup.
        Originals.Remove(key);

        return false;
    }

    /// <summary>Whether the keep-awake writes for <paramref name="key"/> were refused less than <see cref="AwakeRetryMs"/> ago.</summary>
    internal bool AwakeRefused(string key) => _awakeRefused.TryGetValue(key, out var at) && Clock() - at < AwakeRetryMs;

    private void NoteAwakeRefused(string key, string device, IOException ex)
    {
        var first = !_awakeRefused.ContainsKey(key);
        _awakeRefused[key] = Clock();
        // said once per phone and setting; the retries every ten minutes stay quiet
        if (first)
            log.LogWarning("{Device}: the phone refused the keep-awake settings ({Msg}); trying again every {Min} min. On ColorOS or MIUI, allow it in Developer options (Disable permission monitoring / USB debugging (Security settings))",
                device, ex.Message, AwakeRetryMs / 60_000);
    }

    private async Task<bool> RestoreStayOn(string adb, string d, CancellationToken ct)
    {
        if (OriginalKey(d) is not { } key || !Originals.TryGetValue(key, out var v)) return true;
        _awakeSet.RemoveWhere(
            k => k.StartsWith(d + ":", StringComparison.Ordinal));
        if (StepRefused(d, "restore", AwakeRetryMs)) return true; // refused a moment ago: the entry stays, asked again later
        try
        {
            string[] restore = v == "null"
                ? ["-s", d, "shell", "settings", "delete", "global", "stay_on_while_plugged_in"]
                : ["-s", d, "shell", "settings", "put", "global", "stay_on_while_plugged_in", v];
            await Adb(adb, restore, ct);
        }
        catch (IOException ex)
        {
            // keep the entry and try again later, not every round
            if (NoteStepRefused(d, "restore"))
                log.LogWarning("{Device}: the phone refused to put stay_on_while_plugged_in back ({Msg}); trying again every {Min} min",
                    d, ex.Message, AwakeRetryMs / 60_000);
            return true;
        }
        catch (TimeoutException) { return false; }
        _stepRefused.Remove($"{d}:restore");
        Originals.Remove(key);
        SaveOriginals();
        log.LogInformation("{Device}: stay_on_while_plugged_in restored", d);
        return true;
    }

    private Task Ensure(CancellationToken ct) => EnsureCoreAsync(ct, prelisted: null);

    private async Task<bool> EnsureCoreAsync(CancellationToken ct, (string Serial, string State)[]? prelisted)
    {
        var adb = ResolveAdb();
        if (adb is null)
        {
            SetDevices([]);
            Report("adb not found: " + (OperatingSystem.IsWindows() ? "run 'winget install Google.PlatformTools'"
                : OperatingSystem.IsMacOS() ? "run 'brew install android-platform-tools'" : "run 'sudo apt install adb' (or your distribution's package)") + " or set adbPath in the settings");
            return false;
        }

        // only track-devices reports the changes that drop a rule; without it every round asks again (see RuleCheckInterval)
        var cameOrWent = Interlocked.Exchange(ref _recheck, 0) == 1 || prelisted is null;
        if (cameOrWent) ForgetChecks();
        (string Serial, string State)[] entries;
        if (prelisted is null)
        {
            string listed;
            try { listed = await Adb(adb, ["devices"], ct); }
            catch (TimeoutException)
            {
                if (_restarted) { _restarted = false; log.LogWarning("adb server still does not answer after the restart"); }
                if (RestartDue(Environment.TickCount64)) await RestartAdbServerAsync(adb, ct);
                throw;
            }
            entries = ParseDeviceEntries(string.Join('\n', listed.Split('\n').Skip(1)));
            Watchdog.Answered();
        }
        else entries = prelisted;
        // every state (unauthorized phones for the page, the remembered phones' links), but only "device" is set up
        var devices = DevicesOf(entries);
        // a phone on the cable that calls itself a network address is not used at all (see AdbTransports)
        var real = await _transports.Filter(devices, cameOrWent, kind => AskKind(adb, kind, ct),
            () => Connections(adb, ct));
        var posing = devices.Except(real, StringComparer.Ordinal).ToArray();
        foreach (var d in posing.Except(_posing, StringComparer.Ordinal))
            log.LogWarning("adb: {Serial} looks like a Wi-Fi connection, but adb does not confirm that it is one: it is left alone", d);
        _posing = posing;
        if (posing.Length > 0)
        {
            devices = real;
            entries = [.. entries.Where(e => !posing.Contains(e.Serial, StringComparer.Ordinal))];
        }
        if (_restarted) { _restarted = false; log.LogInformation("adb server answers again after the restart"); }
        _all = devices;
        foreach (var key in _stepRefused.Keys.Where(k => !devices.Any(d => k.StartsWith(d + ":", StringComparison.Ordinal))).ToList())
            _stepRefused.Remove(key);
        Names.Retain(devices); // a serial that left takes its name with it, whether or not a settings page is open
        usb?.Attached(devices); // before Retain below drops an unchosen Wireless-debugging phone's key
        _unauthorized = entries.Where(e => e.State == "unauthorized").Select(e => e.Serial).ToArray();
        await ReadHwSerialsAsync(adb, devices, ct);
        foreach (var gone in _setHere.Keys.Except(devices).Except(posing).ToList()) _setHere.Remove(gone); // unplugged: adb dropped its rule
        var settings = cfg.Get();
        var serial = settings.DeviceSerial;
        var ignored = devices.Where(d => settings.IgnoredDeviceSerials.Contains(d, StringComparer.Ordinal)
            && (_setHere.ContainsKey(d) || _reverseSet.Contains(d) || _pending.Contains(d))).ToArray();
        ignored = [.. ignored, .. posing.Where(d => _setHere.ContainsKey(d) || _reverseSet.Contains(d) || _pending.Contains(d))];
        devices = AdbAutoConnect.Choose(devices, settings, _hwView, auto?.Phones ?? []);
        if (trust is not null)
        {
            // a USB phone nobody trusted on this computer is not set up at all (see UsbTrust): no key read, no rule, no
            // writes. One that lost its trust (the settings file edited) has its rule taken off, like an ignored one.
            var chosen = devices;
            devices = trust.Filter(chosen, settings);
            ignored = [.. ignored, .. chosen.Except(devices).Where(d => _setHere.ContainsKey(d) || _reverseSet.Contains(d) || _pending.Contains(d))];
        }
        if (!_stopping) auto?.Tick(adb, entries, _hwView, _rounds?.Token ?? ct);

        SetDevices(devices);
        // _seen shrinks with the list here, before the empty-list return below: after an unplug the
        // phone must count as "not yet woken by this process" again, or the reconnect wake further
        // down is skipped while the adb server silently re-applies its cached reverse rules.
        _seen.IntersectWith(devices);
        _usbScriptAsked.IntersectWith(devices); // plugged in again: the phone may have restarted without the script
        foreach (var gone in _usbScriptFailed.Keys.Except(devices).ToList()) _usbScriptFailed.Remove(gone);
        usb?.Retain(devices);
        foreach (var d in ignored)
            if (await RemoveOwnedRuleAsync(adb, d, RememberedRule(d), ct)) ForgetRule(d);
        foreach (var gone in _keyTriedAt.Keys.Except(devices).ToList()) _keyTriedAt.Remove(gone); // plugged in again: ask at once
        // A phone that left is asked again at once when it comes back, even if a later step of this round fails and
        // skips the pruning at the end (the key starts with the serial; a Wi-Fi serial has a colon of its own).
        foreach (var key in _awakeRefused.Keys.Where(k => !devices.Any(d => k.StartsWith(d + ":", StringComparison.Ordinal))).ToList()) _awakeRefused.Remove(key);
        _oldApp.IntersectWith(devices);
        // a request came with a key the agent doesn't know (the app was reinstalled, its data cleared): ask again
        var refreshKeys = usb?.TakeUnknownKey() ?? false;
        var problem = UsbProblem;
        if (problem != _lastProblem)
        {
            _lastProblem = problem;
            if (problem is not null) log.LogWarning("USB: {Problem}", problem);
            if (problem is null && devices.Length > 0) log.LogInformation("USB: the phone is back on USB");
        }
        _missingApp = _missingApp.Where(devices.Contains).ToArray();

        var unreachable = new HashSet<string>();
        var keepTracker = true;

        // Restore every attached phone that is no longer in standby.
        // Use _all, not devices: devices has the selected-phone filter.
        foreach (var d in _all.Where(d => OriginalKey(d) is not null && !StandbyOn(d)))
            if (!await RestoreStayOn(adb, d, ct)) keepTracker = false;
        if (!await StopUsbReconnectAsync(adb, devices, ct)) keepTracker = false;

        if (devices.Length == 0)
        {
            // the round ends here, before the keep-awake pass prunes refusals: a phone that left must be asked at once
            // when it comes back (the user may have allowed the setting in the meantime), not after the back-off
            _awakeRefused.Clear();
            Report("no phone connected, waiting...");
            return keepTracker;
        }

        // A phone that did not answer "reverse --list" sits out the rest of this round (home screen, keep awake): one
        // more failure there would end the round before the phones after it. The next round tries it again.
        Dictionary<string, string>? transports = null; // read at most once a round, only for Android 5 and 6
        foreach (var d in devices)
        {
            // adb refused its reverse rule a moment ago: sits out until the back-off ends, without the reads that lead there
            if (StepRefused(d, "reverse", ReverseRetryMs)) { unreachable.Add(d); continue; }
            // adbd on Android 5 and 6 (API 21-23) answers "reverse --list" with "protocol fault", and adb then drops and
            // re-attaches the phone (the phone's own USB dialog covers the panel); later calls list nothing although the
            // rule is there. Those phones are never asked: the agent remembers the rule it set on them instead.
            if (!_sdk.TryGetValue(d, out var sdk))
            {
                try
                {
                    var answer = await Adb(adb, ["-s", d, "shell", "getprop", "ro.build.version.sdk"], ct, anyExit: true);
                    if (int.TryParse(answer.Trim(), out sdk)) _sdk[d] = sdk;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException)
                {
                    log.LogWarning("{Device}: could not read the Android version ({Message})", d, ex.Message);
                    if (ex is TimeoutException) keepTracker = false;
                    unreachable.Add(d);
                    continue;
                }
            }
            var listable = sdk is <= 0 or > 23;
            var list = "";
            // its rule was there a moment ago and nothing since says it went: not asked again yet (#1620)
            var seen = listable && _ruleSeenAt.TryGetValue(d, out var seenAt) && Fresh(seenAt);
            if (listable && !seen)
            {
                try { list = await Adb(adb, ["-s", d, "reverse", "--list"], ct); }
                catch (Exception ex) when (ex is IOException or TimeoutException)
                {
                    log.LogWarning("{Device}: could not list adb reverse rules ({Message})", d, ex.Message);
                    if (ex is TimeoutException) keepTracker = false;
                    unreachable.Add(d);
                    continue;
                }
            }
            if (!listable)
            {
                // A phone unplugged and plugged in again between two rounds keeps its serial but loses its rule (adb binds
                // reverse rules to the connection). adb gives each connection a new transport id: a new one means set it again.
                if (transports is null)
                {
                    var found = await Transports(adb, ct);
                    transports = found.Map;
                    if (found.TimedOut) keepTracker = false;
                }
                // no id on record (adb could not say when the rule was set): set it once more to have one
                if (transports.TryGetValue(d, out var now) && (!_transport.TryGetValue(d, out var then) || now != then))
                {
                    _reverseSet.Remove(d);
                    _setHere.Remove(d);
                }
            }
            var ruled = listable ? seen || HasOwnRule(list) : _reverseSet.Contains(d);
            if (listable && ruled) { if (!seen) _ruleSeenAt[d] = Clock(); }
            else _ruleSeenAt.Remove(d);
            var keyed = usb is null || KeyAskedRecently(d, usb.HasKey(d) && !refreshKeys ? KeyRefreshMs : KeyRetryMs);
            if (ruled && keyed && !_missingApp.Contains(d))
            {
                // A re-plug inside one live agent keeps the adb server's cached rules, so "rule missing" never
                // fires; any phone this process has not lit yet gets woken once.
                await LightIfNew(d, adb, "phone reconnected", ct);
                continue;
            }
            // is the app there at all? (the agent may have been installed on its own, with winget or Scoop)
            var installed = (await Adb(adb, ["-s", d, "shell", "pm", "path", "net.oxog.phonebox.deskpanel"], ct, anyExit: true)).Contains("package:");
            _missingApp = installed ? _missingApp.Where(x => x != d).ToArray() : _missingApp.Union([d]).ToArray();
            if (!installed) { Report($"{d}: the PhoneBox app is not installed (Settings › General › Install the phone app)"); continue; }
            if (!keyed) await ReadKeyAsync(adb, d, ct);
            if (ruled) { await LightIfNew(d, adb, "phone reconnected", ct); continue; }
            // the phone had a rule already: this agent restarted (its USB port changed), the phone was not plugged in now
            var moved = HasAnyRule(list);
            if (_stopping) return false; // the agent is closing: a rule set now would be left behind (RemoveBeforeThePortCloses)
            // noted before it is sent: a stop that cancels it may come after the adb server applied it
            _pending.Add(d);
            try { await Adb(adb, ["-s", d, "reverse", Rule, TargetRule], ct); }
            catch (IOException ex)
            {
                // adb refused it: no rule was set. The phones after it are still set up, and this one is asked again
                // after the back-off.
                _pending.Remove(d);
                if (NoteStepRefused(d, "reverse"))
                    log.LogWarning("{Device}: adb refused the reverse rule ({Msg}); trying again every minute", d, ex.Message);
                unreachable.Add(d);
                continue;
            }
            _stepRefused.Remove($"{d}:reverse");
            _pending.Remove(d);
            _reverseSet.Add(d);
            _setHere[d] = sdk;
            if (listable) _ruleSeenAt[d] = Clock();
            if (transports?.TryGetValue(d, out var transport) == true) _transport[d] = transport;
            if (moved) { log.LogInformation("{Device}: adb reverse moved to this agent", d); await LightIfNew(d, adb, "phone reconnected", ct); continue; }
            // the adb server was restarted: the phone was set up already, and is left as it is
            if (_quiet.Remove(d) && Environment.TickCount64 < _quietUntil)
            {
                log.LogInformation("{Device}: adb reverse set again after the adb server restart", d);
                _seen.Add(d);
                continue;
            }
            // A newly plugged-in phone must not light up while the computer is locked.
            if (await FollowedOnConnectAsync(d, ct))
            {
                // the phone's screen follows the computer's lock
            }
            else if (await HoldWhileLockedAsync(d, ct))
            {
                // a locked Windows session with the option on: the phone is not lit (see WindowsSessionPolicy)
            }
            else if (cfg.Get().Display.OpenOnConnect)
            {
                await LightPanel(d, adb, "adb reverse set up", ct);
            }
            // Settings › Display › open on connect is off: the phone stays as it is (the panel opens when the user starts it).
            else log.LogInformation("{Device}: adb reverse set up", d);
            _seen.Add(d);
        }
        // Settings › Display › home screen: the app offers itself as a home app; make it the default one (no root needed).
        if (cfg.Get().Display.HomeScreen)
        {
            foreach (var d in devices.Where(d => !_homeSet.Contains(d) && !unreachable.Contains(d) && !StepRefused(d, "home", HomeRetryMs)))
            {
                // Android answers a refusal with exit code 1; that must not end the round for the other phones and keep-awake.
                var r = await Adb(adb, ["-s", d, "shell", "cmd", "package", "set-home-activity", HomeAlias], ct, anyExit: true);
                // the app has not enabled its home entry yet: asked again in a while
                if (!r.Contains("Success")) { NoteStepRefused(d, "home"); continue; }
                _stepRefused.Remove($"{d}:home");
                _homeSet.Add(d);
                log.LogInformation("{Device}: PhoneBox is now the home app", d);
            }
        }
        else _homeSet.Clear();
        // Settings › Display › keep awake: Android's screen saver (Daydream) starts on the dock or charger and covers the
        // panel; turn it off and keep the screen on while plugged in (plain adb settings, no root). One exception:
        // a standby panel must stay able to sleep while 5 V is alive (ErP off, a charge-capped port), and
        // stay_on_while_plugged_in is system-level - PowerManagerService would outvote the app releasing its own
        // keep-awake flag (measured: the app released the hold, the timeout fired, the screen stayed up until the
        // setting was 0). The app cannot clear it (WRITE_SETTINGS), so the agent writes 7 while standby is off -
        // today's behaviour, unchanged - and 0 the moment standby is on. The value rides in the key, so flipping
        // the setting re-applies it without restarting the agent.
        var keepAwake = cfg.Get().Display.KeepAwake;
        // Standby only acts on a phone the user named. devices was filtered by deviceSerial above, so with a
        // serial set it holds exactly that phone, and with none set standby stays off for everyone.
        var standby = cfg.Get().Display.Standby != "off" && !string.IsNullOrEmpty(serial);
        if (cfg.Get().Display.Standby != "off" && string.IsNullOrEmpty(serial))
        {
            if (!_standbyNoSerialLogged)
                log.LogWarning("Standby is on but no phone is chosen (deviceSerial): standby does nothing until one is");
            _standbyNoSerialLogged = true;
        }
        else _standbyNoSerialLogged = false;
        var stayOn = standby ? "0" : "7";
        // the applied-state key carries which branch applied it: the keep-awake-off branch writes only
        // stay_on, and sharing one key would let that half-apply silence the screen-saver writes later
        if (keepAwake)
        {
            foreach (var d in devices.Where(d => !_awakeSet.Contains($"{d}:{stayOn}:on") && !AwakeRefused($"{d}:{stayOn}:on") && !_missingApp.Contains(d) && !unreachable.Contains(d)))
            {
                try
                {
                    await Adb(adb, ["-s", d, "shell", "settings", "put", "secure", "screensaver_enabled", "0"], ct);
                    await Adb(adb, ["-s", d, "shell", "settings", "put", "secure", "screensaver_activate_on_dock", "0"], ct);
                    await Adb(adb, ["-s", d, "shell", "settings", "put", "secure", "screensaver_activate_on_sleep", "0"], ct);
                    if (!standby || await RememberStayOn(adb, d, ct))
                    {
                        await Adb(adb, ["-s", d, "shell", "settings", "put", "global", "stay_on_while_plugged_in", stayOn], ct);
                        _awakeSet.Add($"{d}:{stayOn}:on");
                        log.LogInformation("{Device}: screen saver off, stay_on_while_plugged_in={StayOn}", d, stayOn);
                    }
                }
                catch (IOException ex) { NoteAwakeRefused($"{d}:{stayOn}:on", d, ex); }
            }
        }
        else if (standby)
        {
            // "keep awake off" used to mean "never touch the phone's power settings" - but one stale value
            // still breaks standby with that off: stay_on_while_plugged_in survives reboots, an earlier
            // keepAwake=true run may have left 7 behind, and some stock ROMs ship it non-zero. While the
            // phone reports plugged, that system flag outvotes the app releasing its own hold even though
            // the app was never the one holding the screen on. The standby override therefore lands
            // independently of KeepAwake; the screen-saver writes stay the optional part.
            foreach (var d in devices.Where(d => !_awakeSet.Contains($"{d}:{stayOn}:off") && !AwakeRefused($"{d}:{stayOn}:off") && !_missingApp.Contains(d) && !unreachable.Contains(d)))
            {
                try
                {
                    if (await RememberStayOn(adb, d, ct))
                    {
                        await Adb(adb, ["-s", d, "shell", "settings", "put", "global", "stay_on_while_plugged_in", stayOn], ct);
                        _awakeSet.Add($"{d}:{stayOn}:off");
                        log.LogInformation("{Device}: standby cleared stay_on_while_plugged_in (keep awake off)", d);
                    }
                }
                catch (IOException ex) { NoteAwakeRefused($"{d}:{stayOn}:off", d, ex); }
            }
        }
        else _awakeSet.Clear();
        _awakeSet.IntersectWith(devices.Select(d => $"{d}:{stayOn}:{(keepAwake ? "on" : "off")}"));
        // a phone that left (or a setting that changed the key) is asked again next time, not after the back-off
        var current = devices.Select(d => $"{d}:{stayOn}:{(keepAwake ? "on" : "off")}").ToHashSet();
        foreach (var key in _awakeRefused.Keys.Where(k => !current.Contains(k)).ToList()) _awakeRefused.Remove(key);
        if (!await StartUsbReconnectAsync(adb, devices, unreachable, ct)) keepTracker = false;
        Report($"phone connected: {Devices}");
        return keepTracker;
    }

    /// <summary>
    /// Reads the phone app's USB key and gives the app this agent's certificate fingerprint (see <see cref="UsbLink"/>),
    /// once the key provider is known to be the app's own. An app from before the key has no provider: it can't use
    /// USB until it is updated, which the settings page offers once it knows the app's version.
    /// </summary>
    private async Task ReadKeyAsync(string adb, string d, CancellationToken ct)
    {
        if (usb is null) return;
        _keyTriedAt[d] = Environment.TickCount64;
        var dump = await Adb(adb, ["-s", d, "shell", "dumpsys", "package", UsbLink.Package], ct, anyExit: true);
        var key = UsbLink.OwnsKeyProvider(dump)
            ? UsbLink.ParseKey(await Adb(adb, ["-s", d, "shell", "content", "query", "--uri", UsbLink.KeyUri], ct, anyExit: true))
            : null;
        if (key is not null)
        {
            await Adb(adb, ["-s", d, "shell", "content", "insert", "--uri", UsbLink.PinUri, "--bind", $"fp:s:{usb.Pin}"], ct, anyExit: true);
            usb.SetKey(d, key);
            _oldApp.Remove(d);
            return;
        }
        usb.Forget(d);
        if (!_oldApp.Add(d)) return;
        log.LogWarning("{Device}: the PhoneBox app on the phone is too old for this agent's USB connection; update it from the settings page", d);
        // it can't report its version over USB any more, so the update check takes it from here
        if (UsbLink.ParseVersionName(dump) is { } version && !UpdateService.AppFromPlayOn(dump)) UpdateService.AppVersion ??= version;
    }

    private bool KeyAskedRecently(string d, long window) =>
        _keyTriedAt.TryGetValue(d, out var at) && Environment.TickCount64 - at < window;

    internal const long ChargeLimitMs = 30_000;
    private readonly SemaphoreSlim _chargeLimitGate = new(1, 1);
    private (string Phones, long At, bool Limited)? _chargeLimit; // which phones were asked, when, and the answer

    /// <summary>
    /// Whether Android itself limits charging on the phone in use (on a Pixel, the 80 % limit in its battery settings), so
    /// the settings page doesn't call a protected battery unprotected. With several phones, only when each of them does.
    /// Read over adb, for the settings page only, and kept for <see cref="ChargeLimitMs"/>; a phone without this setting,
    /// or one that doesn't answer within two seconds, reads false.
    /// </summary>
    internal async Task<bool> AndroidLimitsChargeAsync(CancellationToken ct)
    {
        await _chargeLimitGate.WaitAsync(ct);
        try
        {
            var phones = _devices;
            var asked = string.Join('\n', phones);
            if (_chargeLimit is { } known && known.Phones == asked && Clock() - known.At < ChargeLimitMs) return known.Limited;
            var limited = phones.Length > 0;
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
            patience.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                var adb = limited ? ResolveAdb() : null;
                foreach (var d in phones)
                    if (limited) limited = adb is not null && (await Adb(adb, ["-s", d, "shell", "settings", "get", "secure", "charge_optimization_mode"], patience.Token, anyExit: true)).Trim() == "1";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception) { limited = false; }
            _chargeLimit = (asked, Clock(), limited);
            return limited;
        }
        finally { _chargeLimitGate.Release(); }
    }

    /// <summary>
    /// Steps over a swipe-only lock screen: "wm dismiss-keyguard", which the phone itself refuses for a PIN, pattern or
    /// password. Huawei's EMUI takes the command and leaves even a swipe lock up (#1472), where the menu key opens it; so
    /// when the phone says that its lock screen is still there and has no code, that key is sent, once. A phone that does
    /// not say so gets nothing more. A failure is not an error: the panel is opened all the same.
    /// </summary>
    private async Task StepOverKeyguardAsync(string adb, string d, CancellationToken ct)
    {
        try
        {
            await Adb(adb, ["-s", d, "shell", "wm", "dismiss-keyguard"], ct);
            for (var look = 0; look < 2; look++) // the lock screen takes a moment to slide away where the command worked
            {
                if (look > 0) await Task.Delay(KeyguardSettle, ct);
                if (!SwipeLockShowing(await Adb(adb, ["-s", d, "shell", "dumpsys", "window"], ct, anyExit: true))) return;
            }
            await Adb(adb, ["-s", d, "shell", "input", "keyevent", "82"], ct);
            log.LogInformation("{Device}: the swipe lock stayed up, menu key sent", d);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            log.LogInformation("{Device}: the lock screen could not be stepped over ({Why})", d, ex.Message);
        }
    }
    internal TimeSpan KeyguardSettle { get; init; } = TimeSpan.FromMilliseconds(700);

    /// <summary>Whether a lock screen is up that the phone itself calls not secure (no PIN, pattern or password). A dump
    /// that does not say so, or says both, reads false.</summary>
    internal static bool SwipeLockShowing(string dumpsysWindow)
    {
        if (!KeyguardShowing(dumpsysWindow)) return false;
        var lines = dumpsysWindow.Split('\n').Select(l => l.Trim()).ToHashSet();
        return lines.Contains("secure=false") && !lines.Contains("secure=true");
    }

    /// <summary>Whether the phone shows a keyguard; a dump that fails or takes too long reads false, so the unlock is
    /// skipped and the panel still opens.</summary>
    private async Task<bool> KeyguardShowingAsync(string adb, string d, CancellationToken ct)
    {
        try { return KeyguardShowing(await Adb(adb, ["-s", d, "shell", "dumpsys", "window"], ct, anyExit: true)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            log.LogInformation("{Device}: could not read the lock screen state ({Why}); not unlocking", d, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// True when a "dumpsys window" dump says a keyguard is on screen. Which flag says so depends on the build:
    /// "mShowingLockscreen=true" (Android 11 and older), "isKeyguardShowing=true" (Android 12 and newer), or only
    /// "showing=true" on devices whose window service prints neither — measured on a Redmi Note 7 (MIUI 12.5, Android
    /// 10), which when locked printed just "showing=true", "showingAndNotOccluded=true", "secure=false" and
    /// "mDreamingLockscreen=true", and when unlocked printed "showing=false". "showing=" is therefore compared as a
    /// whole trimmed line, so MIUI's "showingAndNotOccluded=true", which is not a keyguard state, cannot match. A dump
    /// that names no flag reads false: the unlock is then skipped, which is the safe direction, the phone being left as
    /// it is rather than acted on blindly.
    /// </summary>
    internal static bool KeyguardShowing(string dumpsysWindow) =>
        dumpsysWindow.Contains("mShowingLockscreen=true", StringComparison.Ordinal) ||
        dumpsysWindow.Contains("isKeyguardShowing=true", StringComparison.Ordinal) ||
        dumpsysWindow.Split('\n').Any(line => line.Trim() == "showing=true");

    /// <summary>True when "reverse --list" has any rule for the phone's tcp:8765, whatever it points at.</summary>
    internal static bool HasAnyRule(string list) => list.Split('\n')
        .Select(l => l.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
        .Any(p => p.Length >= 2 && p[^2] == Rule);

    /// <summary>
    /// True when "reverse --list" has this agent's rule: phone tcp:8765 to this agent's port. A rule left by an agent on
    /// another port (--port) points the phone at a dead port; lines read "&lt;transport&gt; &lt;phone&gt; &lt;computer&gt;".
    /// </summary>
    private bool HasOwnRule(string list) => list.Split('\n')
        .Select(l => l.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
        .Any(p => p.Length >= 2 && p[^2] == Rule && p[^1] == TargetRule);

    private void SetDevices(string[] devices)
    {
        _awakeSet.RemoveWhere(k => !devices.Any(d => k.StartsWith(d + ":")));
        _reverseSet.IntersectWith(devices); // plugged in again: the rule has to be set again
        // A timed-out reverse command may still have installed the rule. Keep its API level until cleanup.
        foreach (var gone in _sdk.Keys.Except(devices).Where(d => !_pending.Contains(d)).ToList()) _sdk.Remove(gone);
        foreach (var gone in _transport.Keys.Except(devices).ToList()) _transport.Remove(gone);
        foreach (var gone in _ruleSeenAt.Keys.Except(devices).ToList()) _ruleSeenAt.Remove(gone);
        var changed = string.Join(",", devices) != string.Join(",", _devices);
        _devices = devices;
        if (changed) StateChanged?.Invoke();
    }

    /// <summary>
    /// Reads the serial number of each newly attached device, only while Wi-Fi ADB phones are remembered (otherwise nothing
    /// needs it, and the round runs no extra adb). Read once per connection, ignored devices too (an ignored USB serial that
    /// isn't the serial number must still tie the phone's Wi-Fi connection to it, or the phone could come back over Wi-Fi);
    /// one that doesn't answer is asked again after a growing wait (<see cref="HwReadDue"/>), so it can't stall each round.
    /// </summary>
    private async Task ReadHwSerialsAsync(string adb, string[] devices, CancellationToken ct)
    {
        foreach (var gone in _hw.Keys.Except(devices).ToList()) { _hw.Remove(gone); _hwTransport.Remove(gone); }
        foreach (var gone in _hwRetry.Keys.Except(devices).ToList()) _hwRetry.Remove(gone); // plugged in again: ask at once
        // asked only when a device's serial number is due, or now and then (see RuleCheckInterval): not every round (#1620)
        if (auto?.HasPhones == true && devices.Length > 0
            && (!Fresh(_hwCheckedAt) || devices.Any(d => !_hw.ContainsKey(d) && HwReadDue(d, _hwRetry, Clock()))))
        {
            // adb serials stay the same across connections (a Wi-Fi address can even pass to another phone): what was read
            // on an earlier connection is dropped when adb reports another transport id (adb 1.0.40 and later say)
            var (transports, timedOut) = await Transports(adb, ct); // timed out: an empty map, so nothing is dropped
            if (!timedOut) _hwCheckedAt = Clock();
            DropStaleHw(_hw, _hwTransport, transports);
            foreach (var d in devices.Where(d => !_hw.ContainsKey(d) && HwReadDue(d, _hwRetry, Clock())))
            {
                string serial;
                try { serial = (await Adb(adb, ["-s", d, "shell", "getprop", "ro.serialno"], ct, anyExit: true)).Trim(); }
                catch (Exception ex) when (ex is IOException or TimeoutException) { serial = ""; }
                if (!AdbAutoConnect.IsHwSerial(serial))
                {
                    HwReadFailed(d, _hwRetry, Clock());
                    continue;
                }
                _hwRetry.Remove(d);
                _hw[d] = serial;
                if (transports.TryGetValue(d, out var id)) _hwTransport[d] = id;
            }
        }
        _hwView = new Dictionary<string, string>(_hw);
    }

    /// <summary>Whether to ask this device for its serial number now: not while it waits out a failure.</summary>
    internal static bool HwReadDue(string serial, IReadOnlyDictionary<string, (int Failures, long NextAt)> retry, long now) =>
        !retry.TryGetValue(serial, out var r) || now >= r.NextAt;

    /// <summary>A read that failed or gave no serial number: the next one waits 5 s, doubling, at most 5 minutes.</summary>
    internal static void HwReadFailed(string serial, Dictionary<string, (int Failures, long NextAt)> retry, long now)
    {
        var failures = (retry.TryGetValue(serial, out var r) ? r.Failures : 0) + 1;
        retry[serial] = (failures, now + AdbAutoConnect.RetryMs(failures));
    }

    /// <summary>Drops the serial numbers read on an earlier connection than the one adb now reports for the same adb serial.</summary>
    internal static void DropStaleHw(Dictionary<string, string> hw, Dictionary<string, string> readOn, IReadOnlyDictionary<string, string> transports)
    {
        foreach (var (serial, then) in readOn.ToList())
            if (transports.TryGetValue(serial, out var now) && now != then)
            {
                hw.Remove(serial);
                readOn.Remove(serial);
            }
    }

    private void Report(string state)
    {
        if (state == _lastState) return;
        _lastState = state;
        log.LogInformation("{State}", state);
    }

    public static string? FindAdb(string? configured)
    {
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
        var candidates = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(dir, "adb"));
            candidates.AddRange([Path.Combine(home, "Android", "Sdk", "platform-tools", "adb"), Path.Combine(home, "Library", "Android", "sdk", "platform-tools", "adb"),
                "/opt/homebrew/bin/adb", "/usr/local/bin/adb", "/usr/bin/adb", "/usr/lib/android-sdk/platform-tools/adb"]);
            return candidates.FirstOrDefault(File.Exists);
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir.Trim().Trim('"'), "adb.exe")); // PATH entries may be quoted
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Android", "Sdk", "platform-tools", "adb.exe"));
        var winget = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(winget))
            candidates.AddRange(Directory.GetDirectories(winget, "Google.PlatformTools*")
                .Select(d => Path.Combine(d, "platform-tools", "adb.exe")));
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>serial -> transport id from "adb devices -l" (adb 1.0.40 and later); empty when adb does not say.</summary>
    private static async Task<(Dictionary<string, string> Map, bool TimedOut)> Transports(string adb, CancellationToken ct)
    {
        var map = new Dictionary<string, string>();
        try
        {
            foreach (var line in (await Adb(adb, ["devices", "-l"], ct)).Split('\n').Skip(1))
            {
                var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1 && parts.FirstOrDefault(x => x.StartsWith("transport_id:", StringComparison.Ordinal)) is { } id)
                    map[parts[0]] = id["transport_id:".Length..];
            }
        }
        catch (IOException) { }
        catch (TimeoutException) { return (map, true); }
        return (map, false);
    }

    /// <summary>
    /// Builds a <c>systemd-run --user --scope</c> invocation to start the local adb server outside the agent's systemd
    /// service cgroup. Returns null outside Linux, when not running under systemd (<c>INVOCATION_ID</c> unset), or when
    /// <c>systemd-run</c> is absent.
    /// </summary>
    internal static ProcessStartInfo? DetachedServerStartInfo(string adb, string? systemdRun, string? invocationId, bool isLinux)
    {
        if (!isLinux || string.IsNullOrEmpty(invocationId) || string.IsNullOrEmpty(systemdRun)) return null;
        var psi = new ProcessStartInfo(systemdRun);
        psi.ArgumentList.Add("--user");
        psi.ArgumentList.Add("--scope");
        psi.ArgumentList.Add("--quiet");
        psi.ArgumentList.Add("--collect");
        psi.ArgumentList.Add("--description=adb server");
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(adb);
        psi.ArgumentList.Add("start-server");
        return psi;
    }

    internal static Task StartDetachedServerAsync(string adb, CancellationToken ct) =>
        StartDetachedServerCoreAsync(adb, FirstExisting("/usr/bin/systemd-run", "/bin/systemd-run", "/run/current-system/sw/bin/systemd-run"),
            Environment.GetEnvironmentVariable("INVOCATION_ID"), OperatingSystem.IsLinux(), ct);

    internal static async Task StartDetachedServerCoreAsync(string adb, string? systemdRun, string? invocationId,
        bool isLinux, CancellationToken ct)
    {
        if (SessionEnding) return;
        if (DetachedServerStartInfo(adb, systemdRun, invocationId, isLinux) is not { } psi) return;
        try { await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(8), ct); }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception) { }
    }

    internal static Task<string> Adb(string adb, string args, CancellationToken ct, bool anyExit = false) =>
        RunAdb(new ProcessStartInfo(adb, args), ct, anyExit);

    /// <summary>The same with each argument kept separate (a serial is passed as it is).</summary>
    /// <param name="stdin">Text for the command's standard input, or null for none.</param>
    internal static Task<string> Adb(string adb, IEnumerable<string> args, CancellationToken ct, bool anyExit = false, string? stdin = null)
    {
        var psi = new ProcessStartInfo(adb);
        foreach (var a in args) psi.ArgumentList.Add(a);
        return RunAdb(psi, ct, anyExit, stdin);
    }

    private static async Task<string> RunAdb(ProcessStartInfo psi, CancellationToken ct, bool anyExit, string? stdin = null)
    {
        if (SessionEnding) throw new OperationCanceledException("the session is ending");
        psi.RedirectStandardOutput = psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = AppPaths.NeutralCwd;
        var result = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(8), ct, stdin);
        if (result.ExitCode != 0 && !anyExit) throw new IOException($"ADB exited with code {result.ExitCode}");
        return result.Output;
    }
}

/// <summary>
/// When the adb server counts as hung: its "devices" call has timed out for <paramref name="silentMs"/> in a row. A
/// restart is not repeated within <paramref name="cooldownMs"/>, so a server that is slow for some other reason is
/// not restarted over and over.
/// </summary>
internal sealed class AdbWatchdog(long silentMs = 60_000, long cooldownMs = 300_000)
{
    private long? _silentSince, _restartedAt;

    /// <summary>The server answered (or the silence doesn't count, as during an install): the minute starts over. The
    /// cooldown after a restart is kept.</summary>
    public void Answered() => _silentSince = null;

    /// <returns>True when the server should be restarted now.</returns>
    public bool Silent(long now)
    {
        _silentSince ??= now;
        if (now - _silentSince < silentMs || now - _restartedAt < cooldownMs) return false;
        _restartedAt = now;
        _silentSince = null; // a fresh minute before the next one
        return true;
    }
}
