using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Now playing on Linux (MPRIS through playerctl) and macOS (a persistent native reader, with the existing
/// nowplaying-cli and AppleScript fallbacks). Same API as the Windows MediaMonitor.
/// </summary>
public sealed class MediaMonitor : BackgroundService
{
    private readonly ILogger<MediaMonitor> log;
    private readonly ConfigStore? _config;
    private readonly MacMediaStream _macMedia;
    internal const int MaxArtBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan ArtDeadline = TimeSpan.FromSeconds(5);
    private static readonly HttpClient Http = CreatePublicHttpClient();
    // A user can trust one origin. A redirect from it must not inherit that trust.
    private static readonly HttpClient TrustedArtHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
    });
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    /// <summary>What the phone sees and, on Linux, the player it came from, published together: a control reads both
    /// from one value, so it can't pair one player's snapshot with another player that a poll just switched to.</summary>
    // MacSystem: read from the Mac's Now Playing (controlled through it), not from an app's AppleScript; kept with the
    // snapshot, so a control asks the same backend as the reading it acts on
    private sealed record Shown(MediaSnapshot Snap, string? Player, bool MacSystem = false);
    private volatile Shown? _shown;
    private MediaSnapshot? _snap => _shown?.Snap;
    private string _artUrl = "";
    private bool _trustedArt;
    /// <summary>A trusted server's artwork that failed is asked for again from then on (TickCount64), with a growing wait; 0 when none failed.</summary>
    private long _artRetryAt;
    private long _artBackoff;
    private int _artId;
    private bool _warned;
    private volatile bool _macSystemMedia;
    private volatile bool _macStreamAvailable;
    private string? _macHelperForPath;
    private (string Script, string Dylib)? _macHelper;
    private string _macArtKey = "";
    private string _macArtEncoded = "";
    private DateTimeOffset? _macArtMissingSince;
    // Deezer (Electron) republishes the same track's now-playing info without its artwork in about one reading of five,
    // so the cover blinked; it is only cleared once it has been missing for this long
    private static readonly TimeSpan ArtMissingGrace = TimeSpan.FromSeconds(3);
    private string _macPositionKey = "";
    private long _macPositionMs;
    private long _macLastRawPositionMs;
    private DateTimeOffset _macPositionAt;
    private DateTimeOffset? _macLastPublishedAt;
    private DateTimeOffset? _macHeldPublishedAt;
    private bool _macLastPlaying;
    private double _macLastRate;
    private string _macAnchorKey = "";
    private bool _macAnchorPlaying;
    private DateTimeOffset _macAnchorAt;
    private static readonly TimeSpan AnchorEvery = TimeSpan.FromSeconds(5);

    /// <summary>The clock reading (Stopwatch ticks) at which the last now-playing position was computed.</summary>
    internal long LastSampleTicks { get; private set; }

    /// <summary>Where the player itself says playback is (ms), or null when it cannot be asked. Replaced in tests.</summary>
    internal Func<string, long?> AppPosition { get; set; } = ReadAppPosition;
    /// <summary>Replaces host tool calls in polling tests.</summary>
    internal Func<(MediaSnapshot?, string)>? ReadPlatform { get; set; }
    /// <summary>The cover embedded in a local file with these tags (title, artist, album); a test supplies its own.</summary>
    internal Func<string, string, string, CancellationToken, AlbumArt?> FindLocalArt { get; set; } =
        (title, artist, album, ct) => LocalFileArt.Find(title, artist, album, ct);
    /// <summary>Whether a Now playing widget on an enabled page has "Cover from your music files" on; a test sets its own.</summary>
    internal Func<bool> LocalArtWanted { get; set; }
    /// <summary>The whole lookup, the Spotlight search and the reading of the files together, ends after this.</summary>
    internal static readonly TimeSpan LocalArtDeadline = TimeSpan.FromSeconds(3);
    // the local file's cover for the track under _macLocalArtKey, looked up once per track, in the background
    private string _macLocalArtKey = "";
    /// <summary>The lookup for the current track (null before the first one); a test waits for it.</summary>
    internal Task<AlbumArt?>? LocalArtLookup { get; private set; }
    internal TimeSpan ActivePollInterval { get; set; } = ActivePoll;
    internal TimeSpan IdlePollInterval { get; set; } = IdlePoll;
    private string _macSourceKey = "";
    private string _macSource = "";
    // which apps count (Settings › Now playing, #1826): the Now Playing app's bundle id on macOS, as its key
    private string _macKey = "";
    // the Mac app itself (Chrome), also while a YouTube tab's reading names the track's source (YouTube) as its app
    private string _macAppName = "";
    private (string Key, string Name)? _macSeen; // the last app the Mac's Now Playing named, for Settings to offer
    // the last reading found only players that don't count: play/pause then sends nothing (the system would pick one of them)
    private volatile bool _leftOut, _linuxLeftOut;
    /// <summary>The last reading found players, but none that counts: a control then asks none of them.</summary>
    internal bool OnlyIgnoredPlay => _shown is null && _leftOut;
    /// <summary>For tests: the reading that is under way failed, as playerctl's crash exit makes it.</summary>
    internal bool ReadFailed { set => _readFailed = value; }

    /// <summary>The player on screen still counts (or none is): by its instance and its name, as KeepCounted judges it
    /// (not by the mixer session a browser's player is matched to).</summary>
    private bool ShownCounts() =>
        _shown is not { } shown || MediaApps.Counts(_config?.Get().MediaApps, [shown.Player, shown.Snap.App]);
    private DateTimeOffset _macSourceAt;

    // Every reading starts nowplaying-cli or playerctl (and osascript when nothing is in Now Playing), and on macOS .NET
    // forks the whole agent to start each one. A panel on screen asks for the snapshot every second (the live stream's
    // state), and so does a "media-playing" rule while one exists. With nobody asking (the phone's screen is off, it is
    // unplugged, no panel is open) a reading every IdlePoll is enough, and the first request after that reads at once.
    internal static readonly TimeSpan ActivePoll = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(10);
    internal const long WantedForMs = 15_000;
    private long _lastRequest = -WantedForMs; // nobody has asked yet
    // when the last reading finished; a control acts on that reading, so it reads again first when this is old
    private long _lastReading = long.MinValue / 2;
    internal const long FreshForMs = 2_000;
    private readonly SemaphoreSlim _wake = new(0, 1);
    // Linux: while something asks (Snapshot), one `playerctl --follow` reports changes and wakes the reader, which then
    // reads every IdlePoll instead of every second. It stops once nothing asked for WantedForMs; one that could not start,
    // or ended, is tried again after FollowRetryMs.
    internal const long FollowRetryMs = 30_000;
    /// <summary>
    /// Starts the follower: lines to the first callback, the second once it ended; disposing the result stops it. Null
    /// when it cannot start. Replaced in tests; by default <c>playerctl --follow</c> when the real tools read (Linux).
    /// </summary>
    internal Func<Action<string>, Action, IDisposable?>? Follow { get; set; }
    private readonly Func<Action<string>, Action, IDisposable?>? _linuxFollow;
    private ChangeWatch? _follow; // made on the first request once the loop runs (tests set Follow after construction)
    private volatile bool _looping;
    private string? _followWoke; // the line that last woke the reader, and when (only the follower's reader thread)
    private long _followWokeAt;
    private volatile bool _disposed;
    private readonly object _ignoredPlayersGate = new();
    private readonly HashSet<string> _ignoredPlayers = [];
    private readonly HashSet<string> _probedMprisMetadataPlayers = new(StringComparer.Ordinal);
    private sealed record PlayerctlStatuses(string Lines, bool Complete);
    private PlayerctlStatuses? _playerctlStatuses;
    private long _playerctlStatusReadAt = long.MinValue / 2;
    private int _playerctlFollowerCrashed;

    public MediaMonitor(ILogger<MediaMonitor> log, ConfigStore? config = null) : this(log, null, config) { }

    internal MediaMonitor(ILogger<MediaMonitor> log, MacMediaStream? macMedia, ConfigStore? config = null)
    {
        this.log = log;
        _config = config;
        LocalArtWanted = () => LocalArtWantedBy(_config?.Get());
        _macMedia = macMedia ?? new MacMediaStream(log);
        _linuxFollow = LinuxFollow();
        _macMedia.Updated += Wake;
    }

    public AlbumArt? Art { get; private set; }

    /// <summary>
    /// The last reading (carried forward to now while a follower runs, see <see cref="AsOfNow"/>), without asking for
    /// the next one: the state frame every panel gets each second uses this,
    /// so a panel on screen does not keep the reader at ActivePoll by itself. A widget that shows the media asks
    /// through Snapshot (GET /api/media) while it is on screen (#523).
    /// </summary>
    public MediaSnapshot? Peek() => Reading();

    public MediaSnapshot? Snapshot()
    {
        var now = Environment.TickCount64;
        var wasIdle = IsIdle(Interlocked.Exchange(ref _lastRequest, now), now);
        FollowWatch()?.Ask(); // first: the reading it wakes then knows a follower reports changes
        if (wasIdle) Wake();
        return Reading();
    }

    // while a follower runs, the reading can be up to IdlePoll old; carried forward also once it stopped or ended, until
    // the next reading replaces it, so the bar does not jump back meanwhile
    private MediaSnapshot? Reading() =>
        Volatile.Read(ref _follow) is not null ? AsOfNow(_snap, System.Diagnostics.Stopwatch.GetTimestamp()) : _snap;

    /// <summary>
    /// A playing reading carried forward to <paramref name="now"/> (Stopwatch ticks) once it is over a second old. The panel
    /// adds the age it is sent only up to 5 s (a bogus age must not jump its bar), so a reading kept for 10 s while
    /// <c>playerctl --follow</c> reports no change would move the bar back; the follower wakes the reader for a seek or a stall.
    /// </summary>
    internal static MediaSnapshot? AsOfNow(MediaSnapshot? s, long now)
    {
        if (s is not { Playing: true, SampledAt: not 0, DurMs: > 0 }) return s;
        var ageMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(s.SampledAt, now).TotalMilliseconds;
        if (ageMs < 1000) return s;
        var pos = s.PosMs + (long)(ageMs * MediaTimeline.NormalizePlaybackRate(s.PlaybackRate));
        return s with { PosMs = Math.Min(pos, s.DurMs), SampledAt = now };
    }

    internal static bool IsIdle(long lastRequest, long now) => now - lastRequest >= WantedForMs;
    internal static bool IsStale(long lastReading, long now) => now - lastReading > FreshForMs;
    private bool Idle => IsIdle(Interlocked.Read(ref _lastRequest), Environment.TickCount64);

    /// <summary>A request came back after a quiet spell and the next reading will not wait out IdlePoll.</summary>
    internal bool ReadingDue => _wake.CurrentCount > 0;

    private void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    /// <summary>
    /// While nobody watches, the last reading can be up to IdlePoll old: read again before acting on it. Keyed on the
    /// reading, not the last request, because the phone's /api/media asks for the snapshot just before it acts.
    /// </summary>
    private async Task RefreshIfIdle()
    {
        if (!IsStale(Interlocked.Read(ref _lastReading), Environment.TickCount64)) return;
        try { await Poll(onlyIfStale: true); }
        catch (Exception ex) { log.LogDebug("media: {Msg}", ex.Message); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _looping = true; // a monitor that never runs (a unit test) starts no follower
        while (!ct.IsCancellationRequested)
        {
            var failed = false;
            try { await Poll(ct: ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogDebug("media: {Msg}", ex.Message); _shown = null; failed = true; }
            // while a follower reports changes, a reading every IdlePoll only covers what it did not report; without one
            // (no playerctl, it failed or ended) the reader reads every second, as before, and so it does after a reading
            // that failed (playerctl timed out): the follower already reported that change
            var following = !failed && !_readFailed && Volatile.Read(ref _follow) is { Reporting: true };
            await _wake.WaitAsync(Idle || following ? IdlePollInterval : ActivePollInterval, ct);
        }
    }

    private ChangeWatch? FollowWatch()
    {
        if (Volatile.Read(ref _follow) is { } made) return made;
        if (Follow is null && ReadPlatform is null) DiscoverMprisMetadataPlayers();
        var start = Follow ?? (ReadPlatform is null ? _linuxFollow : null);
        if (start is null || !_looping || _disposed) return null;
        // an end reads every second again at once
        var watch = new ChangeWatch(start, FollowLine, WantedForMs, FollowRetryMs, started: () => _followWoke = null, ended: Wake,
            retryDelay: () => Interlocked.Exchange(ref _playerctlFollowerCrashed, 0) != 0 ? 0 : FollowRetryMs);
        if (Interlocked.CompareExchange(ref _follow, watch, null) is { } other) return other;
        if (_disposed) { watch.Dispose(); return null; } // stopped meanwhile
        return watch;
    }

    private void FollowLine(string line)
    {
        var now = Environment.TickCount64;
        if (!FollowLineChanged(_followWoke, _followWokeAt, line, now)) return;
        _followWoke = line;
        _followWokeAt = now;
        Wake();
    }

    /// <summary>Whether a follower runs; for tests.</summary>
    internal bool FollowRunning => Volatile.Read(ref _follow) is { Running: true };

    private async Task Poll(bool onlyIfStale = false, CancellationToken ct = default)
    {
        await _pollGate.WaitAsync(ct);
        // a control that waited here for the loop's own reading uses that one instead of starting the tools again
        if (onlyIfStale && !IsStale(Interlocked.Read(ref _lastReading), Environment.TickCount64)) { _pollGate.Release(); return; }
        var before = Reading(); // carried forward while following: a reading 10 s later is not a seek
        // fresh from when the players were asked, not from when the artwork finished loading
        var asked = Environment.TickCount64;
        try
        {
            _linuxLeftOut = false;
            _macKey = "";
            _macAppName = "";
            var (snap, art) = ReadPlatform is not null
                ? ReadPlatform()
                : OperatingSystem.IsMacOS() ? await ReadMac(ct) : ReadLinux();
            // macOS names one app only: one that doesn't count leaves nothing to show. Linux left its players out above.
            var leftOut = _linuxLeftOut;
            if (snap is not null && (OperatingSystem.IsMacOS() || ReadPlatform is not null))
            {
                var key = _macKey.Length > 0 ? _macKey : snap.SourceId ?? "";
                // the app's own name, not the source a YouTube tab is labelled with: every tab of a browser is one app
                var appName = _macAppName.Length > 0 ? _macAppName : snap.App;
                // offered by the name the Mac shows: the AppleScript reading, when Now Playing has none, knows the app by
                // that name only (no bundle id), so a choice by name holds for both readings
                if (OperatingSystem.IsMacOS()) _macSeen = (appName, appName);
                if (!MediaApps.Counts(_config?.Get().MediaApps, [key, appName, snap.App])) { snap = null; art = ""; leftOut = true; }
            }
            // a reading that failed again found nothing out: what the last one knew stands
            _leftOut = leftOut || (snap is null && _readFailed && _leftOut);
            // when the position was computed: for the now-playing info that is inside ReadMacSystemMedia, before the artwork is
            // decoded (a TIFF is converted with sips, which can take seconds); otherwise it was read just now
            var sampledAt = OperatingSystem.IsMacOS() && _macSystemMedia && LastSampleTicks != 0 ? LastSampleTicks : System.Diagnostics.Stopwatch.GetTimestamp();
            // the controls follow the player whose snapshot the phone sees, so they change over together (not while the
            // new player's artwork is still loading)
            if (snap is null)
            {
                // a reading that failed keeps the player on screen, unless the choice now leaves that player out
                // (and then nothing that counts is on screen: a control asks no player)
                if (_readFailed && !ShownCounts()) _leftOut = true;
                if (!_readFailed || !ShownCounts()) { _shown = null; Art = null; _macArtKey = ""; _macArtEncoded = ""; _macPositionKey = ""; _artUrl = ""; _artRetryAt = 0; _artBackoff = 0; }
                return;
            }
            if (_macSystemMedia)
            {
                _shown = new(snap with { ArtId = Art is null ? 0 : _artId, SampledAt = sampledAt }, null, MacSystem: true);
                return;
            }
            if (_macArtKey.Length > 0) { _macArtKey = ""; _macArtEncoded = ""; _artUrl = "\0"; }
            if (OperatingSystem.IsLinux()) art = SandboxedArtUrl(art, _readPlayer, PlayerRoot);
            var artKey = ArtKey(art);
            // Spotify's AppleScript has no artwork url for a song from its Local Files: the file's own cover, looked up
            // by the song's tags (the empty url is the same for every such song)
            var localFile = OperatingSystem.IsMacOS() && string.IsNullOrEmpty(art) && snap.App == "Spotify";
            // the option is part of the key: turned on during a song, the cover is looked up; turned off, it goes
            // read once per poll: the key and the lookup must agree when Settings saves in between
            var wanted = localFile && LocalArtWanted();
            if (localFile) artKey = (wanted ? "local\n" : "local-off\n") + snap.Title + "\n" + snap.Artist + "\n" + snap.Album;
            var trusted = OperatingSystem.IsLinux() && IsTrustedArtOrigin(art, _config?.Get().MediaArtworkOrigin);
            // a local server's artwork that could not be read (the server was restarting) is tried again after a wait
            // that grows to five minutes; a picture that was read is kept, and public artwork is not asked for again
            var retry = _artRetryAt != 0 && Environment.TickCount64 >= _artRetryAt;
            if (artKey != _artUrl || trusted != _trustedArt || retry)
            {
                if (artKey != _artUrl || trusted != _trustedArt) { _artRetryAt = 0; _artBackoff = 0; }
                _artUrl = artKey;
                _trustedArt = trusted;
                // AppleScript gives a streamed song's artwork url at once: an empty one is a local file, so no grace here
                var loaded = localFile ? await LocalArtAsync(wanted, snap.Title, snap.Artist, snap.Album) : await LoadArt(art, trusted);
                if (loaded is null && trusted && !string.IsNullOrEmpty(art))
                {
                    _artBackoff = Math.Min(300_000, _artBackoff == 0 ? 10_000 : _artBackoff * 2);
                    _artRetryAt = Environment.TickCount64 + _artBackoff;
                }
                else { _artRetryAt = 0; _artBackoff = 0; }
                if (loaded is null) Art = null;
                else if (Art is null || Art.Mime != loaded.Mime || !Art.Bytes.AsSpan().SequenceEqual(loaded.Bytes)) { Art = loaded; _artId++; }
            }
            _shown = new(snap with { ArtId = Art is null ? 0 : _artId, SampledAt = sampledAt }, _readPlayer);
        }
        finally
        {
            Interlocked.Exchange(ref _lastReading, asked);
            _pollGate.Release();
            // a new track, a pause or a seek reaches the phone now, not at its next whole-second state
            if (StateSignal.MediaChanged(before, _snap)) StateSignal.Poke();
        }
    }

    // ---------------------------------------------------------------- Linux: playerctl (MPRIS)
    private (MediaSnapshot?, string) ReadLinux()
    {
        DiscoverMprisMetadataPlayers();
        if (Sh.Which("playerctl") is null)
        {
            if (!_warned) { _warned = true; log.LogInformation("media: install playerctl to show and control what is playing (sudo apt install playerctl)"); }
            return (null, "");
        }
        RefreshIgnoredPlayers();
        var previous = _readPlayer ?? _shown?.Player;
        // every player, not playerctl's default one: without playerctld that is simply the first on the bus, so a paused
        // browser tab hid the music playing in another player, and play/pause went to the tab
        var result = Sh.RunKeepingResult("playerctl", PlayerctlReadArgs("--all-players", "metadata", "--format", PlayerctlFormat));
        // a reading that failed leaves the last one's answer about ignored players as it was: play/pause must not reach
        // playerctl's default player, which may be one of them
        if (result is null) { _readFailed = true; _linuxLeftOut = _leftOut; return (null, ""); }
        // keep whatever the exit code: playerctl prints the players it could read, then exits 1 when another one fails (a
        // player dropping off the bus, a hung tab); only complete lines count (PickPlayer)
        _readFailed = IsPlayerctlCrashExit(result.ExitCode);
        if (_readFailed) RecordStoppedPlayersAfterCrash(restartFollower: true);
        // the players that don't count are left out before one is picked, so one that does can be shown instead
        var lines = KeepCounted(result.Output, _config?.Get().MediaApps, out var leftOut);
        _linuxLeftOut = leftOut;
        if (PickPlayer(lines, previous) is not { } f)
        {
            if (!_readFailed) _readPlayer = null;
            return (null, "");
        }
        _readPlayer = f[0];
        long Us(string s) => long.TryParse(s, out var v) ? v / 1000 : 0;
        var lengthMs = MprisLengthMs(f[6]);
        var (statusLines, ignoredPlayers) = IgnoredPlayerStatuses();
        return (new MediaSnapshot(PlayerApp(f[8]), f[2], f[3], f[4], f[1] == "Playing", Us(f[5]), lengthMs, 0, lengthMs > 0)
        {
            // which browser it is comes from every player's lines, the ignored ones too
            SourceId = LinuxSourceId(f, result.Output, statusLines, ignoredPlayers, ProcessComm),
        }, f[7]);
    }

    private const string PlayerctlFormat =
        "{{playerInstance}}\t{{status}}\t{{title}}\t{{artist}}\t{{album}}\t{{position}}\t{{mpris:length}}\t{{mpris:artUrl}}\t{{playerName}}\t{{kde:pid}}";
    private const string PlayerctlStatusFormat = "{{playerInstance}}\t{{status}}";

    /// <summary>
    /// <c>playerctl --follow</c> in the reading's format, through the line reader of <see cref="DesktopNotifications"/>. It
    /// prints a line when a player changes, and once a second for the playing one (its position): only a line that says
    /// something new wakes the reader (<see cref="FollowLineChanged"/>).
    /// </summary>
    private Func<Action<string>, Action, IDisposable?>? LinuxFollow() =>
        OperatingSystem.IsLinux()
            ? (line, ended) => Sh.Which("playerctl") is { } path
                ? DesktopNotifications.WatchLines(path, PlayerctlReadArgs("--all-players", "--follow", "metadata", "--format", PlayerctlFormat),
                    line, ended, "PhoneBox media follow", exited: PlayerctlFollowerExited)
                : null
            : null;

    internal static bool IsPlayerctlCrashExit(int exitCode) => exitCode is 134 or 139;

    internal static bool IsMissingMprisMetadata(string? error) =>
        error?.Contains("No such property 'Metadata'", StringComparison.Ordinal) == true;

    /// <summary>
    /// playerctl 2.4 aborts in libplayerctl when an MPRIS service advertises but cannot return Metadata. Probe each
    /// bus name through gdbus first; it reports the missing property as an ordinary error, so playerctl never sees it.
    /// </summary>
    private void DiscoverMprisMetadataPlayers()
    {
        if (!OperatingSystem.IsLinux() || Sh.Which("gdbus") is null || Sh.Run("playerctl", "-l") is not { } listed) return;
        foreach (var player in listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal))
        {
            if (player.Length > 128 || player.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))) continue;
            lock (_ignoredPlayersGate) if (_probedMprisMetadataPlayers.Contains(player)) continue;
            var result = Sh.RunKeepingResult("gdbus", "call", "--session", "--dest", "org.mpris.MediaPlayer2." + player,
                "--object-path", "/org/mpris/MediaPlayer2", "--method", "org.freedesktop.DBus.Properties.Get",
                "org.mpris.MediaPlayer2.Player", "Metadata");
            if (result is null || result.ExitCode != 0 && !IsMissingMprisMetadata(result.Error)) continue;
            var added = false;
            lock (_ignoredPlayersGate)
            {
                _probedMprisMetadataPlayers.Add(player);
                if (IsMissingMprisMetadata(result.Error)) added = _ignoredPlayers.Add(player);
            }
            if (added)
            {
                log.LogInformation("media: ignoring MPRIS player {Player}; it does not provide Metadata", player);
                RestartLinuxFollower();
            }
        }
    }

    internal static string[] StoppedPlayerInstances(string? lines) =>
        (lines ?? "").Split('\n').Select(l => l.TrimEnd('\r').Split('\t'))
            .Where(f => f.Length >= 2 && f[0].Length > 0 && f[1] == "Stopped")
            .Select(f => f[0]).Distinct().ToArray();

    internal static string[] RetainStoppedPlayers(IEnumerable<string> ignored, string? lines, bool complete = true)
    {
        var existing = ignored.Distinct(StringComparer.Ordinal).ToArray();
        if (!complete) return existing;
        var stopped = StoppedPlayerInstances(lines).ToHashSet(StringComparer.Ordinal);
        return existing.Where(stopped.Contains).ToArray();
    }

    internal static string[] PlayerctlReadArgs(IEnumerable<string> ignoredPlayers, params string[] args) =>
        ignoredPlayers.Distinct(StringComparer.Ordinal).ToArray() is { Length: > 0 } ignored
            ? [$"--ignore-player={string.Join(',', ignored)}", .. args]
            : args;

    private string[] PlayerctlReadArgs(params string[] args)
    {
        lock (_ignoredPlayersGate) return PlayerctlReadArgs(_ignoredPlayers, args);
    }

    private void PlayerctlFollowerExited(int exitCode)
    {
        if (!IsPlayerctlCrashExit(exitCode)) return;
        _readFailed = true;
        if (RecordStoppedPlayersAfterCrash(restartFollower: false))
            Interlocked.Exchange(ref _playerctlFollowerCrashed, 1);
    }

    private bool RecordStoppedPlayersAfterCrash(bool restartFollower)
    {
        var statuses = ReadPlayerctlStatuses(force: true);
        if (statuses is null) return false;
        var stopped = StoppedPlayerInstances(statuses.Lines);
        if (stopped.Length == 0) return false;
        bool added;
        lock (_ignoredPlayersGate)
        {
            var before = _ignoredPlayers.Count;
            _ignoredPlayers.UnionWith(stopped);
            added = _ignoredPlayers.Count != before;
        }
        if (added && restartFollower) RestartLinuxFollower();
        return added;
    }

    private void RefreshIgnoredPlayers()
    {
        string[] ignored;
        lock (_ignoredPlayersGate) ignored = [.. _ignoredPlayers];
        if (ignored.Length == 0) return;
        var statuses = ReadPlayerctlStatuses(force: false);
        if (statuses is null || !statuses.Complete) return;
        var retained = RetainStoppedPlayers(ignored, statuses.Lines).ToHashSet(StringComparer.Ordinal);
        var changed = false;
        lock (_ignoredPlayersGate)
        {
            foreach (var player in ignored)
                if (!retained.Contains(player)) changed |= _ignoredPlayers.Remove(player);
            if (_ignoredPlayers.Count == 0) _playerctlStatuses = null;
        }
        if (changed) RestartLinuxFollower();
    }

    private PlayerctlStatuses? ReadPlayerctlStatuses(bool force)
    {
        lock (_ignoredPlayersGate)
        {
            var now = Environment.TickCount64;
            var minInterval = force ? 1000 : 10_000;
            if (_playerctlStatuses is not null && now - _playerctlStatusReadAt < minInterval)
                return _playerctlStatuses;
            _playerctlStatusReadAt = now;
            var result = Sh.RunKeepingResult("playerctl", "--all-players", "status", "--format", PlayerctlStatusFormat);
            _playerctlStatuses = result is null
                ? new(_playerctlStatuses?.Lines ?? "", false)
                : new(result.Output, result.ExitCode == 0);
            return _playerctlStatuses;
        }
    }

    private (string? Lines, string[] Players) IgnoredPlayerStatuses()
    {
        lock (_ignoredPlayersGate)
            return _ignoredPlayers.Count > 0
                ? (_playerctlStatuses?.Lines, [.. _ignoredPlayers])
                : (null, []);
    }

    private void RestartLinuxFollower()
    {
        if (Interlocked.Exchange(ref _follow, null) is { } watch) watch.Dispose();
        Wake();
    }

    /// <summary>
    /// Whether a line of <c>playerctl --follow</c> says something <paramref name="before"/> (the line that last woke the
    /// reader, at <paramref name="beforeAt"/>) did not: another player (it prints the last one that changed), another
    /// status, track or artwork, an empty line (no player left), or a seek or stall: the position is off what playback
    /// since then makes it by more than the 3 s margin of <see cref="StateSignal.MediaChanged"/>. Compared with the line
    /// that last woke the reader, not the line before, so a player that stalls while it says it plays is still caught.
    /// Without a length the panel shows no position, so it is not compared.
    /// </summary>
    internal static bool FollowLineChanged(string? before, long beforeAt, string line, long now)
    {
        if (before is null) return true;
        var a = before.TrimEnd('\r').Split('\t');
        var b = line.TrimEnd('\r').Split('\t');
        if (a.Length != b.Length || b.Length < 9) return true;
        for (var i = 0; i < b.Length; i++)
            if (i != 5 && a[i] != b[i]) return true;
        if (MprisLengthMs(b[6]) == 0) return false;
        if (!long.TryParse(a[5], out var was) || !long.TryParse(b[5], out var isNow)) return a[5] != b[5];
        var expectedMs = was / 1000 + (b[1] == "Playing" ? now - beforeAt : 0);
        return Math.Abs(isNow / 1000 - expectedMs) > 3000;
    }

    // Browsers whose MPRIS player name is also the name their audio streams carry (application.name or the process)
    private static readonly string[] Browsers = ["firefox", "chromium", "chrome", "brave", "vivaldi", "opera", "msedge"];

    /// <summary>
    /// The name Now Playing's volume row looks the player up by in the mixer (<see cref="ControlDeck.MediaSessions"/>):
    /// the MPRIS player name ("firefox", "spotify", "vlc", "sidra"), which is what its PulseAudio / PipeWire streams are
    /// called (application.name) or run as (application.process.binary). Without it the row could only change the
    /// master volume, as on Linux before. KDE's browser integration speaks for a browser: its kde:pid is the browser's
    /// process when the browser started it, else (started through the desktop portal, as a sandboxed or newer Firefox
    /// does) the browser that also publishes its own player, when exactly one does. Null when neither tells.
    /// </summary>
    internal static string? LinuxSourceId(string[] shown, string? lines, Func<int, string?> comm) =>
        LinuxSourceId(shown, lines, null, comm);

    internal static string? LinuxSourceId(string[] shown, string? lines, string? playerStatuses, Func<int, string?> comm)
        => LinuxSourceId(shown, lines, playerStatuses, null, comm);

    internal static string? LinuxSourceId(string[] shown, string? lines, string? playerStatuses,
        IEnumerable<string>? ignoredPlayerInstances, Func<int, string?> comm)
    {
        var name = shown[8].Split('.')[0].ToLowerInvariant();
        if (name != "plasma-browser-integration") return name.Length > 0 ? name : null;
        if (shown.Length > 9 && int.TryParse(shown[9], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 0
            && comm(pid) is { Length: > 0 } process && Browsers.Any(b => process.StartsWith(b, StringComparison.OrdinalIgnoreCase)))
            return process;
        var current = (lines ?? "").Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(f => f.Length >= 9)
            .Select(f => f[8].Split('.')[0].ToLowerInvariant());
        var ignored = ignoredPlayerInstances?.ToHashSet(StringComparer.Ordinal);
        var hidden = (playerStatuses ?? "").Split('\n').Select(l => l.TrimEnd('\r').Split('\t'))
            .Where(f => f.Length >= 2 && (ignored is null || ignored.Contains(f[0])))
            .Select(f => f[0].Split('.')[0].ToLowerInvariant());
        var others = current.Concat(hidden);
        var browsers = others.Where(n => Browsers.Contains(n)).Distinct().ToList();
        return browsers.Count == 1 ? browsers[0] : null;
    }

    private static string? ProcessComm(int pid)
    {
        try { return File.ReadAllText($"/proc/{pid}/comm").Trim(); } catch { return null; }
    }

    /// <summary>The MPRIS player just read (playerctl's instance name, such as "firefox.instance_1_119290"), published in
    /// <see cref="_shown"/> with its snapshot (only used under _pollGate).</summary>
    private string? _readPlayer;
    private volatile bool _readFailed;

    /// <summary>
    /// The lines of <c>playerctl --all-players metadata</c> without the players that don't count (Settings › Now playing),
    /// by the player's name (<c>{{playerName}}</c>), its instance without the instance part, or the name shown for it.
    /// <paramref name="leftOut"/>: a complete line was taken out.
    /// </summary>
    internal static string KeepCounted(string? lines, MediaAppsConfig? apps, out bool leftOut)
    {
        leftOut = false;
        if (lines is null || !MediaApps.Filters(apps)) return lines ?? "";
        var kept = new List<string>();
        foreach (var line in lines.Split('\n'))
        {
            var f = line.TrimEnd('\r').Split('\t');
            // a player is listed by its instance, its name or the name shown (firefox.instance_1_23 also by firefox)
            if (f.Length >= 9 && !MediaApps.Counts(apps, [f[0], f[8], PlayerApp(f[8])]))
            {
                leftOut = true;
                continue;
            }
            kept.Add(line);
        }
        return string.Join('\n', kept);
    }

    /// <summary>The players this computer has now, for Settings to offer (GET /api/media/apps, local only).</summary>
    public IReadOnlyList<(string Key, string Name)> Players()
    {
        if (OperatingSystem.IsMacOS()) return _macSeen is { } seen ? [seen] : [];
        if (Sh.Which("playerctl") is null) return [];
        return (Sh.Run("playerctl", "-l") ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => MediaApps.BaseKey(l)!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(k => (k, PlayerApp(k))).ToList();
    }

    /// <summary>
    /// The player to show from <c>playerctl --all-players metadata</c> (one tab-separated line per player, instance
    /// first): the one shown before while it still plays, else the first playing that reports a length, else the first
    /// playing, else the one shown before, else the first. Null when no line is complete.
    /// </summary>
    /// <remarks>
    /// The length matters for browsers: Firefox's own MPRIS player has no length and stays at Position 0, so a video read
    /// 0:00 / 0:00, while KDE's Plasma Integration add-on publishes a second player for the same tab with both (#932).
    /// The shown player still stays while it plays, with or without a length: the add-on's player reports its length
    /// within seconds, so it is the one picked once the shown player stops or when nothing was shown.
    /// Chromium's <c>long.MaxValue</c> length for a live stream is not a length either: see <see cref="MprisLengthMs"/>.
    /// </remarks>
    internal static string[]? PickPlayer(string? lines, string? previous)
    {
        var players = (lines ?? "").Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(f => f.Length >= 9 && f[0].Length > 0).ToList();
        if (players.Count == 0) return null;
        var before = previous is null ? null : players.FirstOrDefault(f => f[0] == previous);
        var playing = players.Where(f => f[1] == "Playing").ToList();
        if (before is { } b && b[1] == "Playing") return b;
        return playing.FirstOrDefault(HasLength) ?? playing.FirstOrDefault() ?? before ?? players[0];
    }

    private static bool HasLength(string[] f) => MprisLengthMs(f[6]) > 0;

    /// <summary>
    /// <c>mpris:length</c> (microseconds) as milliseconds, or 0 when the player gave no usable length.
    /// Chromium reports <see cref="long.MaxValue"/> for a live stream. That is not a duration: the panel would draw a
    /// timeline of billions of hours and follow the position each time Chromium resets it. With no length the panel
    /// already hides the times and the bar, which is its live-stream path (#932). 2^62 µs is about 146,000 years, so
    /// the cutoff only rejects a sentinel.
    /// </summary>
    internal static long MprisLengthMs(string? microseconds)
    {
        if (!long.TryParse(microseconds, out var us) || us <= 0) return 0;
        if (us >= (1L << 62)) return 0;
        return us / 1000;
    }

    /// <summary>The app's name from its MPRIS player name ("firefox", "chromium", "vlc", "plasma-browser-integration").</summary>
    internal static string PlayerApp(string playerName)
    {
        var name = playerName.Split('.')[0];
        return name.ToLowerInvariant() switch
        {
            "vlc" => "VLC",
            "mpv" => "mpv",
            "plasma-browser-integration" => "Browser", // KDE's browser extension speaks for the browser's tabs
            "kdeconnect" => "KDE Connect",
            "spotify" => "Spotify",
            "" => "Player",
            _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name),
        };
    }

    /// <summary>playerctl's arguments for <paramref name="command"/>, aimed at the player shown when one is.</summary>
    internal static string[] PlayerctlArgs(string? player, params string[] command) =>
        player is null ? command : ["--player", player, .. command];

    // ---------------------------------------------------------------- macOS: persistent helper, then nowplaying-cli / AppleScript fallback
    internal async Task<(MediaSnapshot?, string)> ReadMac(
        CancellationToken ct,
        Func<(MediaSnapshot?, string)>? legacySystem = null,
        Func<string, bool>? isRunning = null,
        Func<(MediaSnapshot?, string)>? appleScript = null)
    {
        var streamed = await _macMedia.ReadAsync(ct);
        _macStreamAvailable = streamed.Available;
        var system = streamed.Available ? ReadMacSystemMedia(streamed.Json) : (legacySystem ?? (() => ReadMacSystemMedia()))();
        _macSystemMedia = system.Item1 is not null;
        if (_macSystemMedia) return system;
        // the fallback only answers while Spotify or Music runs; letting osascript find that out started a process on every
        // reading, and on macOS each start leaves a WindowServer Mach port behind until the user logs out (#695)
        return FallbackAppRunning(isRunning ?? IsRunning) ? (appleScript ?? ReadMacAppleScript)() : (null, "");
    }

    /// <summary>Whether an app the AppleScript fallback can read is running (checked in-process, no helper).</summary>
    internal static bool FallbackAppRunning(Func<string, bool> isRunning) => isRunning("Spotify") || isRunning("Music");

    private static bool IsRunning(string name)
    {
        var found = System.Diagnostics.Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    private static bool IsAbsolutePosix(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || path.Contains('\\')) return false;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (part is "." or "..") return false;
        return true;
    }

    private static string? PosixParent(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0) return null;
        var slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? null : trimmed[..slash];
    }

    /// <summary>
    /// Locates the mediaremote-mini helper bundled in Homebrew's Cellar via the symlink target of an absolute
    /// <c>nowplaying-cli</c> path, so PhoneBox can read its full JSON (including explicit <c>playing</c> and
    /// <c>timestamp</c> fields dropped by <c>nowplaying-cli get-raw</c>).
    /// </summary>
    internal static (string Script, string Dylib)? ResolveMacMediaHelper(
        string? nowPlayingPath,
        Func<string, bool> fileExists,
        Func<string, string?>? resolveLink = null)
    {
        if (!IsAbsolutePosix(nowPlayingPath)) return null;
        resolveLink ??= path =>
        {
            try { return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName; }
            catch { return null; }
        };

        var target = resolveLink(nowPlayingPath!);
        if (!IsAbsolutePosix(target)) return null;
        var binDir = PosixParent(target);
        if (binDir is null || !binDir.EndsWith("/bin", StringComparison.Ordinal)) return null;
        var prefix = PosixParent(binDir);
        if (string.IsNullOrEmpty(prefix)) return null;

        var script = prefix + "/share/nowplaying-cli/scripts/mediaremote-mini.pl";
        var dylib = prefix + "/lib/nowplaying-cli/MediaRemoteMini.dylib";
        return fileExists(script) && fileExists(dylib) ? (script, dylib) : null;
    }

    /// <summary>Cached helper lookup for <paramref name="nowPlayingPath"/> so readings avoid probing the filesystem.</summary>
    internal (string Script, string Dylib)? MacMediaHelper(
        string? nowPlayingPath,
        Func<string, bool>? fileExists = null,
        Func<string, string?>? resolveLink = null)
    {
        if (string.IsNullOrWhiteSpace(nowPlayingPath)) return null;
        if (string.Equals(_macHelperForPath, nowPlayingPath, StringComparison.Ordinal)) return _macHelper;
        var exists = fileExists ?? File.Exists;
        var resolved = exists("/usr/bin/perl")
            ? ResolveMacMediaHelper(nowPlayingPath, exists, resolveLink)
            : null;
        _macHelperForPath = nowPlayingPath;
        _macHelper = resolved;
        return resolved;
    }

    /// <summary>Chooses a single system-media backend for one macOS reading: the helper when found, otherwise nowplaying-cli.</summary>
    internal static (string Tool, string[] Args)? SelectMacSystemCommand(
        string? nowPlayingPath,
        (string Script, string Dylib)? helper) =>
        string.IsNullOrWhiteSpace(nowPlayingPath)
            ? null
            : helper is { } h
                ? ("/usr/bin/perl", [h.Script, h.Dylib, "adapter_get_env"])
                : ("nowplaying-cli", ["get-raw"]);

    private string? ReadMacSystemMediaRaw() =>
        ReadMacSystemMediaRaw(Sh.Which("nowplaying-cli"), Sh.Run);

    internal string? ReadMacSystemMediaRaw(
        string? nowPlayingPath,
        Func<string, string[], string?> runTool,
        Func<string, bool>? fileExists = null,
        Func<string, string?>? resolveLink = null)
    {
        var helper = MacMediaHelper(nowPlayingPath, fileExists, resolveLink);
        if (SelectMacSystemCommand(nowPlayingPath, helper) is not { } cmd) return null;
        var output = runTool(cmd.Tool, cmd.Args);
        if (helper is not null && output is null)
        {
            _macHelperForPath = null;
            _macHelper = null;
        }
        return output;
    }

    internal (MediaSnapshot?, string) ReadMacSystemMedia(string? suppliedJson = null, DateTimeOffset? sampledAt = null)
    {
        var json = suppliedJson ?? ReadMacSystemMediaRaw();
        if (string.IsNullOrWhiteSpace(json)) { _macPositionKey = ""; return (null, ""); }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement;
            if (data.ValueKind != JsonValueKind.Object) { _macPositionKey = ""; return (null, ""); }
            const string prefix = "kMRMediaRemoteNowPlayingInfo";
            string Str(string legacy, string? adapter = null)
            {
                if (!string.IsNullOrEmpty(legacy) && data.TryGetProperty(prefix + legacy, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString() ?? "";
                if (adapter is not null && data.TryGetProperty(adapter, out value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString() ?? "";
                return "";
            }
            double Num(string legacy, string? adapter = null)
            {
                if (!string.IsNullOrEmpty(legacy) && data.TryGetProperty(prefix + legacy, out var value) && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDouble(out var number) && double.IsFinite(number))
                    return number;
                if (adapter is not null && data.TryGetProperty(adapter, out value) && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDouble(out number) && double.IsFinite(number))
                    return number;
                return 0;
            }
            bool? Bool(string key) => data.TryGetProperty(key, out var value)
                ? value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
                : null;
            string IdStr(params string[] keys)
            {
                foreach (var key in keys)
                {
                    if (!data.TryGetProperty(key, out var value)) continue;
                    if (value.ValueKind == JsonValueKind.String)
                    {
                        var s = value.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) return s;
                    }
                    else if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n))
                    {
                        return n.ToString(CultureInfo.InvariantCulture);
                    }
                }
                return "";
            }
            var title = Str("Title", "title");
            if (string.IsNullOrWhiteSpace(title)) { _macPositionKey = ""; return (null, ""); }
            var bundle = Str("ClientBundleIdentifier", "bundleIdentifier");
            if (string.IsNullOrEmpty(bundle)) bundle = Str("", "parentApplicationBundleIdentifier");
            _macKey = bundle ?? "";
            var app = bundle switch
            {
                "com.apple.WebKit.GPU" or "com.apple.Safari" => "Safari",
                "com.google.Chrome" => "Chrome",
                "org.mozilla.firefox" => "Firefox",
                "com.apple.Music" => "Music",
                "com.spotify.client" => "Spotify",
                "com.github.th-ch.youtube-music" => "YouTube Music",
                // YouTube Music installed as a Chrome app (PWA): the ID is the same on every Mac
                "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod" => "YouTube Music",
                // any other Chrome app would otherwise show its 32-letter ID
                _ when bundle.StartsWith("com.google.Chrome.app.", StringComparison.Ordinal) => "Chrome",
                _ => string.IsNullOrEmpty(bundle) ? "Mac" : bundle.Split('.').Last(),
            };
            var sourceKey = bundle + "\n" + title;
            if (_macSourceKey != sourceKey || DateTimeOffset.UtcNow - _macSourceAt > TimeSpan.FromSeconds(10))
            {
                _macSourceKey = sourceKey;
                _macSourceAt = DateTimeOffset.UtcNow;
                _macSource = ReadYouTubeSource(bundle, title);
            }
            _macAppName = app; // before a YouTube tab's source takes its place below
            if (_macSource.Length > 0) app = _macSource;

            var duration = Math.Max(0, Num("Duration", "duration"));
            var durationMs = (long)(duration * 1000);
            var rawRate = Num("PlaybackRate", "playbackRate");
            // On macOS 15.4+ browsers/Electron players may keep playbackRate at 1 when paused and signal pause via "playing": false.
            var explicitPlaying = Bool("playing");
            var playing = explicitPlaying ?? (rawRate > 0);
            var playbackRate = MediaTimeline.NormalizePlaybackRate(playing ? rawRate : 0);
            var rawPosition = (long)(Math.Max(0, Num("ElapsedTime", "elapsedTime")) * 1000);
            var uniqueId = IdStr(prefix + "UniqueIdentifier", "uniqueIdentifier");
            var contentId = IdStr(prefix + "ContentItemIdentifier", "contentItemIdentifier");
            var itemId = (uniqueId, contentId) switch
            {
                ("", "") => "0",
                ("", _) => contentId,
                (_, "") => uniqueId,
                _ => uniqueId + "\n" + contentId,
            };
            // Spotify publishes a new ContentItemIdentifier on every play/pause (macOS 27: checked), so there it does not
            // name the track: keying on it reset the position and dropped the artwork each time playback was toggled.
            // Chrome does the same every second or two while a video plays (Chrome 158 on macOS 27: checked), at times
            // without the artwork in that update, so the cover was dropped and its artId moved on about once a second
            // and the phone kept reloading it. Deezer (8.0.10, Electron 38, on macOS 27: checked) publishes a new one about
            // once a second, each first without the artwork. Arc (1.173.1) and Brave (1.101.63), which are built on
            // Chromium like Chrome, publish one on every play and pause and again a moment after a track starts, each
            // first without the artwork (Chromium 159, YouTube Music, on macOS 27: checked). The artist and album (with the
            // title in sourceKey) still tell apart two tracks of the same name.
            if (uniqueId.Length == 0 && bundle is "com.spotify.client" or "com.google.Chrome" or "com.deezer.deezer-desktop"
                    or "company.thebrowser.Browser" or "com.brave.Browser")
                itemId = Str("Artist", "artist") + "\n" + Str("Album", "album");
            var positionKey = sourceKey + "\n" + itemId;
            var now = sampledAt ?? DateTimeOffset.UtcNow;
            LastSampleTicks = System.Diagnostics.Stopwatch.GetTimestamp(); // the position is as of now, whatever the artwork below takes
            var sameItem = positionKey == _macPositionKey && _macPositionAt != default;
            var previousRawPositionMs = _macLastRawPositionMs; // the block below overwrites it
            if (positionKey != _macPositionKey)
            {
                _macPositionKey = positionKey;
                _macPositionMs = rawPosition;
                _macLastRawPositionMs = rawPosition;
                _macAnchorAt = DateTimeOffset.MinValue; // a new position sequence (or the same track back after a gap): ask the player
            }
            else
            {
                var predicted = MediaTimeline.AdvancePositionMs(_macPositionMs, (now - _macPositionAt).TotalMilliseconds, playing, playbackRate, durationMs);
                _macPositionMs = rawPosition != _macLastRawPositionMs ? rawPosition : predicted;
                _macLastRawPositionMs = rawPosition;
            }
            // ElapsedTime is only valid as of the Timestamp the source published it with (browsers publish it on play,
            // pause and seek, not while playing), so the real position is that plus the time since, at the playback rate
            var publishedAt = MacPublishedAt(data, prefix + "Timestamp", now) ?? MacPublishedAt(data, "timestamp", now);
            var held = publishedAt is { } stale && !playing && sameItem
                && (stale == _macHeldPublishedAt || (_macLastPlaying && stale == _macLastPublishedAt));
            if (held)
            {
                // The first update after a pause can still carry the ElapsedTime and Timestamp of the last play update
                // (Spotify: checked), which would put the bar back to where that update left it. Playback ran until now;
                // the same update read again while paused (the stream's cached reading) keeps that position. A new
                // ElapsedTime under the old Timestamp is already where playback stopped, so it is not advanced.
                if (publishedAt != _macHeldPublishedAt && rawPosition == previousRawPositionMs)
                    _macPositionMs = MediaTimeline.AdvancePositionMs(_macPositionMs, (now - _macPositionAt).TotalMilliseconds, true, _macLastRate, durationMs);
                _macLastRawPositionMs = rawPosition;
            }
            // Spotify and Music can publish ElapsedTime 0 for the whole track with a Timestamp that is not when that 0 was
            // true (Spotify on macOS 26: checked, a Timestamp older than the track itself), so counting from it runs ahead
            // of the song. Their own player position is asked for instead, as when there is no Timestamp at all.
            else if (publishedAt is { } at2 && !(rawPosition == 0 && bundle is "com.spotify.client" or "com.apple.Music"))
            {
                _macPositionMs = MediaTimeline.AdvancePositionMs(rawPosition, (now - at2).TotalMilliseconds, playing, playbackRate, durationMs);
                _macLastRawPositionMs = rawPosition;
            }
            else if (bundle is "com.spotify.client" or "com.apple.Music")
            {
                // Since macOS 15.4 these often report ElapsedTime 0 for the whole track and no Timestamp at all (Spotify on
                // macOS 26: checked), so nothing here says where playback is. The player does: ask it when the track or
                // play/pause changes and every few seconds (a seek), and count from that in between.
                if (positionKey != _macAnchorKey || playing != _macAnchorPlaying || now - _macAnchorAt >= AnchorEvery)
                {
                    _macAnchorKey = positionKey;
                    _macAnchorPlaying = playing;
                    _macAnchorAt = now; // also after a refusal: it is not asked again every second
                    if (AppPosition(bundle) is { } fromPlayer) { _macPositionMs = fromPlayer; _macLastRawPositionMs = rawPosition; }
                    else if (publishedAt is { } at3) // the player refused: the Timestamp is the best there is
                        _macPositionMs = MediaTimeline.AdvancePositionMs(rawPosition, (now - at3).TotalMilliseconds, playing, playbackRate, durationMs);
                }
            }
            _macPositionAt = now;
            _macLastPublishedAt = publishedAt;
            _macHeldPublishedAt = held ? publishedAt : null;
            _macLastPlaying = playing;
            _macLastRate = playbackRate;
            if (durationMs > 0) _macPositionMs = Math.Min(_macPositionMs, durationMs);

            var artist = Str("Artist", "artist");
            var album = Str("Album", "album");
            // with no item identifiers the position key is just the title, so tell same-titled tracks apart by
            // artist and album: a new track without artwork must not keep the previous one's cover through the grace.
            // With an identifier that is the track; a reading that also drops artist or album keeps the cover.
            var artKey = itemId == "0" ? positionKey + "\n" + artist + "\n" + album : positionKey;
            if (artKey != _macArtKey) { _macArtKey = artKey; _macArtEncoded = ""; Art = null; _macArtMissingSince = null; }
            var encoded = Str("ArtworkData", "artworkData");
            if (encoded.Length > 0) _macArtMissingSince = null;
            else _macArtMissingSince ??= now;
            // Spotify publishes no artwork for a song from its Local Files: the file's own cover is shown instead. A streamed
            // song's cover can come a moment after its title, so the search waits out ArtMissingGrace first: a local file with
            // the same tags must not flash its cover before Spotify's
            var local = encoded.Length == 0 && bundle == "com.spotify.client" && now - _macArtMissingSince!.Value >= ArtMissingGrace
                ? LocalArt(title, artist, album) : null;
            if (local is not null)
            {
                _macArtEncoded = "";
                // the same picture found through the other reader (AppleScript) is not a new cover for the phone
                if (Art is null || Art.Mime != local.Mime || !Art.Bytes.AsSpan().SequenceEqual(local.Bytes)) { Art = local; _artId++; }
                else Art = local;
            }
            else if (encoded.Length == 0)
            {
                // the same track without its artwork: keep the cover through a short gap (see ArtMissingGrace)
                _macArtMissingSince ??= now;
                if (Art is null || now - _macArtMissingSince.Value >= ArtMissingGrace)
                {
                    _macArtEncoded = "";
                    Art = null;
                }
            }
            else if (encoded != _macArtEncoded)
            {
                var nextArt = DecodeMacArt(encoded);
                if (nextArt is null)
                {
                    _macArtEncoded = "";
                    Art = null;
                }
                else
                {
                    _macArtEncoded = encoded;
                    if (Art is null || Art.Mime != nextArt.Mime || !Art.Bytes.AsSpan().SequenceEqual(nextArt.Bytes)) { Art = nextArt; _artId++; }
                }
            }
            return (new MediaSnapshot(app, title, artist, album, playing,
                _macPositionMs, durationMs, Art is null ? 0 : _artId, duration > 0, playbackRate), "");
        }
        catch (JsonException) { _macPositionKey = ""; return (null, ""); }
    }

    /// <summary>
    /// When the source published the position, from the "Timestamp" of the now-playing info: a date string
    /// (<c>2026-11-19T10:00:00Z</c>) or seconds since 1970 (a number; a count from 2001 or in milliseconds is not
    /// guessed). Null when it is missing, unreadable or implausible, so the caller falls back to advancing the sample.
    /// </summary>
    internal static DateTimeOffset? MacPublishedAt(JsonElement data, string key, DateTimeOffset now)
    {
        if (!data.TryGetProperty(key, out var value)) return null;
        DateTimeOffset at;
        if (value.ValueKind == JsonValueKind.String)
        {
            if (!DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out at)) return null;
        }
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var seconds) && double.IsFinite(seconds)
                 && seconds is > 1e9 and < 1e11)
            at = DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000));
        else return null;
        // up to a few seconds ahead is clock noise (the date string is cut to whole seconds); further, or over half a day
        // back, means this is not a time we can rely on
        var age = now - at;
        return age < TimeSpan.FromSeconds(-5) || age > TimeSpan.FromHours(12) ? null : at;
    }

    private static string ReadYouTubeSource(string bundle, string title)
    {
        var script = bundle switch
        {
            "com.apple.WebKit.GPU" or "com.apple.Safari" => """
                if application "Safari" is not running then return ""
                set matches to ""
                tell application "Safari"
                  repeat with w in windows
                    repeat with t in tabs of w
                      try
                        set u to URL of t
                        if u contains "youtube.com/" then
                          set sourceName to "YouTube"
                          if u contains "music.youtube.com/" then set sourceName to "YouTube Music"
                          set matches to matches & sourceName & (ASCII character 9) & (name of t) & linefeed
                        end if
                      end try
                    end repeat
                  end repeat
                end tell
                return matches
                """,
            "com.google.Chrome" => """
                if application "Google Chrome" is not running then return ""
                set matches to ""
                tell application "Google Chrome"
                  repeat with w in windows
                    repeat with t in tabs of w
                      try
                        set u to URL of t
                        if u contains "youtube.com/" then
                          set sourceName to "YouTube"
                          if u contains "music.youtube.com/" then set sourceName to "YouTube Music"
                          set matches to matches & sourceName & (ASCII character 9) & (title of t) & linefeed
                        end if
                      end try
                    end repeat
                  end repeat
                end tell
                return matches
                """,
            _ => null,
        };
        if (script is null) return "";
        var lines = Sh.Run("osascript", "-e", script)?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var tabs = lines.Select(line => line.TrimEnd('\r').Split('\t', 2)).Where(parts => parts.Length == 2).ToArray();
        var match = tabs.FirstOrDefault(parts => parts[1].Contains(title, StringComparison.OrdinalIgnoreCase));
        return match?[0] ?? "";
    }

    /// <summary>
    /// The local file's cover for this track, when its lookup is done (null until then): Spotlight is asked once per track,
    /// not on every reading, and in the background, so a reading never waits for it; the next reading shows it. Keyed by
    /// the tags, not the track: at a track change Now Playing can show the new title with the old artist for a moment
    /// (Spotify: checked), and the miss for that mix must not stand for the whole track.
    /// </summary>
    private AlbumArt? LocalArt(string title, string artist, string album)
    {
        var lookup = StartLocalArt(LocalArtWanted(), title, artist, album);
        return lookup is { IsCompletedSuccessfully: true } ? lookup.Result : null;
    }

    /// <summary>The same for the AppleScript reader, which waits for the lookup (at most <see cref="LocalArtDeadline"/>).</summary>
    private async Task<AlbumArt?> LocalArtAsync(bool wanted, string title, string artist, string album) =>
        StartLocalArt(wanted, title, artist, album) is { } lookup ? await lookup : null;

    private Task<AlbumArt?>? StartLocalArt(bool wanted, string title, string artist, string album)
    {
        if (!wanted) { _macLocalArtKey = ""; return null; }
        // keyed by the tags the lookup searches for, not by the reader: the system reader and the AppleScript reader
        // share one lookup for the same song
        var key = title + "\n" + artist + "\n" + album;
        if (_macLocalArtKey == key && LocalArtLookup is { } running) return running;
        _macLocalArtKey = key;
        var lookup = LookUpLocalArt(title, artist, album);
        LocalArtLookup = lookup;
        // the reading after it finishes shows the cover, not the one a second later
        _ = lookup.ContinueWith(_ => Wake(), TaskScheduler.Default);
        return lookup;
    }

    /// <summary>One deadline for the whole lookup: the search and the reading run on the thread pool, and the cover is given up on
    /// when they take longer (a file being read keeps its thread until the read ends, never the poll).</summary>
    private async Task<AlbumArt?> LookUpLocalArt(string title, string artist, string album)
    {
        using var deadline = new CancellationTokenSource(LocalArtDeadline);
        try { return await Task.Run(() => FindLocalArt(title, artist, album, deadline.Token), deadline.Token).WaitAsync(LocalArtDeadline); }
        catch (Exception ex) { log.LogDebug("media: local artwork: {Msg}", ex.Message); return null; }
    }

    /// <summary>"Cover from your music files" (localFileArt) on a Now playing widget of an enabled page.</summary>
    internal static bool LocalArtWantedBy(AgentConfig? cfg) =>
        OperatingSystem.IsMacOS() && cfg?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "media" && w.Bool("localFileArt") == true) == true;

    private static AlbumArt? DecodeMacArt(string encoded)
    {
        if (string.IsNullOrEmpty(encoded) || encoded.Length > 8_000_000) return null;
        try
        {
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff)
                return new AlbumArt(bytes, "image/jpeg");
            if (bytes.Length >= 4 && bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47 }))
                return new AlbumArt(bytes, "image/png");
            if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
                return new AlbumArt(bytes, "image/webp");

            // Safari often publishes TIFF artwork; Android WebView cannot display TIFF.
            var input = Path.GetTempFileName();
            var output = input + ".png";
            try
            {
                File.WriteAllBytes(input, bytes);
                if (Sh.RunWithTimeout(5000, "sips", "-s", "format", "png", input, "--out", output) is null || !File.Exists(output))
                    return null;
                return new AlbumArt(File.ReadAllBytes(output), "image/png");
            }
            finally
            {
                File.Delete(input);
                if (File.Exists(output)) File.Delete(output);
            }
        }
        catch (Exception) { return null; }
    }

    /// <summary>Spotify's or Music's own "player position" (about 150 ms; never launches the app).</summary>
    private static long? ReadAppPosition(string bundle)
    {
        var app = bundle == "com.spotify.client" ? "Spotify" : "Music";
        var text = Sh.Run("osascript", "-e",
            $"if application \"{app}\" is running then tell application \"{app}\" to return (player position as string)")?.Trim();
        // the decimal separator follows the Mac's language ("16,32")
        return !string.IsNullOrEmpty(text) && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            && double.IsFinite(s) && s >= 0 ? (long)(s * 1000) : null;
    }

    private static (MediaSnapshot?, string) ReadMacAppleScript() =>
        ReadMacAppleScript(IsRunning, ReadMacAppleScriptApp);

    internal static (MediaSnapshot?, string) ReadMacAppleScript(
        Func<string, bool> isRunning,
        Func<string, (MediaSnapshot?, string)> readApp)
    {
        (MediaSnapshot? Snap, string Art) paused = (null, "");
        foreach (var app in new[] { "Spotify", "Music" })
        {
            if (!isRunning(app)) continue;
            var res = readApp(app);
            if (res.Item1 is { Playing: true }) return res;
            if (paused.Snap is null && res.Item1 is not null) paused = res;
        }
        return paused;
    }

    private static (MediaSnapshot?, string) ReadMacAppleScriptApp(string app)
    {
        var script = app switch
        {
            "Spotify" => """
                if application "Spotify" is running then
                  try
                    tell application "Spotify"
                      set playState to (player state as string)
                      if playState is "stopped" then return ""
                      set t to current track
                      return "Spotify" & tab & playState & tab & (name of t) & tab & (artist of t) & tab & (album of t) & tab & (player position as string) & tab & ((duration of t) / 1000 as string) & tab & (artwork url of t)
                    end tell
                  end try
                end if
                return ""
                """,
            "Music" => """
                if application "Music" is running then
                  try
                    tell application "Music"
                      set playState to (player state as string)
                      if playState is "stopped" then return ""
                      set t to current track
                      return "Music" & tab & playState & tab & (name of t) & tab & (artist of t) & tab & (album of t) & tab & (player position as string) & tab & ((duration of t) as string) & tab & ""
                    end tell
                  end try
                end if
                return ""
                """,
            _ => null,
        };
        return script is null ? (null, "") : ParseMacAppleScript(Sh.Run("osascript", "-e", script));
    }

    /// <summary>
    /// The script's line: eight tab-separated fields. Only the line break osascript adds is removed, never the tabs: Music's
    /// last field (its artwork) is always empty, so its line ends in a tab, and trimming that away dropped the reading (#787).
    /// </summary>
    internal static (MediaSnapshot?, string) ParseMacAppleScript(string? output)
    {
        var line = output?.TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(line)) return (null, "");
        var f = line.Split('\t');
        if (f.Length < 8) return (null, "");
        long Sec(string s) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (long)(v * 1000) : 0;
        return (new MediaSnapshot(f[0].Trim(), f[2], f[3], f[4], f[1].Trim() == "playing", Sec(f[5]), Sec(f[6]), 0, true), f[7].Trim());
    }

    private static HttpClient CreatePublicHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            UseCookies = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            ConnectCallback = async (ctx, token) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, token);
                var publicIps = addresses.Where(WidgetFeedProxy.IsPublicAddress)
                    .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                    .ToArray();
                if (publicIps.Length == 0)
                    throw new HttpRequestException("Refused non-public cover art host");
                Exception? last = null;
                foreach (var ip in publicIps)
                {
                    var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { socket.Dispose(); throw; }
                    catch (Exception ex) { socket.Dispose(); last = ex; }
                }
                throw last ?? new HttpRequestException("Could not connect to cover art host");
            },
        };
        return new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(5) };
    }

    internal static string? SniffImageMime(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff)
            return "image/jpeg";
        if (bytes.Length >= 4 && bytes[..4].SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47 }))
            return "image/png";
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        if (bytes.Length >= 6 && (bytes[..6].SequenceEqual("GIF87a"u8) || bytes[..6].SequenceEqual("GIF89a"u8)))
            return "image/gif";
        return null;
    }

    // The extension is what keeps a player from making the agent read any file it names. Chromium-based browsers
    // write the art to a base::CreateTemporaryFile file, ".org.chromium.Chromium.XXXXXX" (".com.google.Chrome.XXXXXX"
    // in Google Chrome, "..com.vivaldi.Vivaldi.XXXXXX" in Vivaldi, #1216), whose six random letters and digits only look
    // like an extension; exactly those names are let through. The bytes must still be an image (SniffImageMime).
    private static bool HasAllowedArtExtension(string path) =>
        IsChromiumTempName(Path.GetFileName(path))
        || IsAudaciousTemp(path, AudaciousCacheDir())
        || Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif";

    internal static bool IsChromiumTempName(string name)
    {
        foreach (var brand in ChromiumTempPrefixes)
            if (name.StartsWith(brand, StringComparison.Ordinal))
                return name.Length == brand.Length + 6 && name.AsSpan(brand.Length).IndexOfAnyExcept(TempNameChars) < 0;
        return false;
    }

    /// <summary>
    /// Audacious writes a track's embedded art to "temp-XXXXXX" in its own cache folder ($XDG_CACHE_HOME/audacious,
    /// normally ~/.cache/audacious), with no extension (#1230). That name is let through only in that very folder.
    /// </summary>
    internal static bool IsAudaciousTemp(string path, string? cacheDir)
    {
        if (string.IsNullOrEmpty(cacheDir)) return false;
        var name = Path.GetFileName(path);
        if (name.Length != "temp-".Length + 6 || !name.StartsWith("temp-", StringComparison.Ordinal)
            || name.AsSpan("temp-".Length).IndexOfAnyExcept(TempNameChars) >= 0) return false;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.Equals(dir, Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDir)), StringComparison.Ordinal)) return false;
        // Audacious writes a plain file there: a link of that name could point anywhere, so it is not followed
        try { return new FileInfo(path).LinkTarget is null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string? AudaciousCacheDir()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cache = !string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg) ? xdg
            : string.IsNullOrEmpty(home) ? null : Path.Combine(home, ".cache");
        return cache is null ? null : Path.Combine(cache, "audacious");
    }

    private static readonly string[] ChromiumTempPrefixes =
    [
        ".org.chromium.Chromium.",
        ".com.google.Chrome.",
        "..com.vivaldi.Vivaldi.",
        ".com.brave.Browser.",
        ".com.microsoft.Edge.",
        ".com.operasoftware.Opera.",
    ];

    private static readonly System.Buffers.SearchValues<char> TempNameChars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789");

    /// <summary>
    /// The body of a cover art URL, or null when the server refuses it or it is larger than <see cref="MaxArtBytes"/>.
    /// One deadline covers the request and every body read: HttpClient.Timeout ends at the headers, and a server that
    /// stops mid-body would otherwise hold the poll (and every media control waiting on it) for good.
    /// </summary>
    internal static async Task<byte[]?> DownloadArt(HttpClient http, string url, TimeSpan deadline)
    {
        using var cts = new CancellationTokenSource(deadline);
        using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxArtBytes) return null;
        await using var stream = await r.Content.ReadAsStreamAsync(cts.Token);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buf, cts.Token)) > 0)
        {
            if (ms.Length + read > MaxArtBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Cache key for <paramref name="url"/>: for local <c>file://</c> artwork (such as Firefox's reused
    /// <c>firefox-mpris</c> file), includes last-write time and length so overwriting the same path reloads (#1407).
    /// </summary>
    internal static string ArtKey(string url)
    {
        if (ResolveArtFilePath(url) is not { } path) return url;
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? $"{url}|{info.LastWriteTimeUtc.Ticks}|{info.Length}" : url;
        }
        catch { return url; }
    }

    private static string? ResolveArtFilePath(string url)
    {
        if (!url.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsUnc) return null;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (!File.Exists(path) && uri.IsFile) path = uri.LocalPath;
        return HasAllowedArtExtension(path) && File.Exists(path) ? path : null;
    }

    /// <summary>
    /// A sandboxed player's art file, as the agent can read it. A browser installed as a Snap has a /tmp of its own, so
    /// the file:///tmp/... it names is not there for the agent (#1216); the same file is under the player's root,
    /// /proc/PID/root, which the user can read. Only a name the allow-list already lets through
    /// (<see cref="HasAllowedArtExtension"/>) is looked for there, and only when it is missing on this side. Tested with
    /// Snap only: a Flatpak player is untested.
    /// </summary>
    internal static string SandboxedArtUrl(string url, string? player, Func<string, string?> rootOf)
    {
        if (player is null || !url.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsUnc) return url;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (!IsAbsolutePosix(path) || !HasAllowedArtExtension(path) || File.Exists(path) || rootOf(player) is not { } root) return url;
        return File.Exists(root + path) ? "file://" + root + uri.AbsolutePath : url;
    }

    /// <summary>The player whose root was last looked up, that root, and when (TickCount64), so D-Bus is asked at most once
    /// a minute per player.</summary>
    private (string Player, string? Root, long At) _playerRoot = ("", null, 0);

    /// <summary>
    /// /proc/PID/root of the process that owns the player's MPRIS bus name, as the bus itself reports it (a name such as
    /// "chromium.instance1234" is the player's own choice). Null when that can't be read; when a later lookup fails, the
    /// previous root while it is still there.
    /// </summary>
    private string? PlayerRoot(string player)
    {
        // looked up again a minute later: the lookup failed, the player restarted, or its name went to another process
        if (_playerRoot.Player != player || Environment.TickCount64 - _playerRoot.At >= 60_000)
        {
            var reply = Sh.Run("busctl", "--user", "call", "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus",
                "GetConnectionUnixProcessID", "s", "org.mpris.MediaPlayer2." + player)?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // a lookup that failed (busctl failed or timed out) keeps the player's root while that process is still there
            var kept = _playerRoot.Player == player && _playerRoot.Root is { } old && Directory.Exists(old) ? old : null;
            _playerRoot = (player, reply is ["u", var pid] && int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? $"/proc/{id}/root" : kept, Environment.TickCount64);
        }
        return _playerRoot.Root;
    }

    internal static bool IsTrustedArtOrigin(string url, string? origin) =>
        origin is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase);

    private async Task<AlbumArt?> LoadArt(string url, bool trusted)
    {
        try
        {
            if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                if (ResolveArtFilePath(url) is not { } path) return null;
                var info = new FileInfo(path);
                if (info.Length is <= 0 or > MaxArtBytes) return null;
                var bytes = await File.ReadAllBytesAsync(path);
                return bytes.Length <= MaxArtBytes && SniffImageMime(bytes) is { } mime ? new AlbumArt(bytes, mime) : null;
            }
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return DecodeDataArt(url);
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await DownloadArt(trusted ? TrustedArtHttp : Http, url, ArtDeadline);
                return bytes is not null && SniffImageMime(bytes) is { } mime ? new AlbumArt(bytes, mime) : null;
            }
        }
        catch (Exception ex) { log.LogDebug("cover art: {Msg}", ex.Message); }
        return null;
    }

    internal static AlbumArt? DecodeDataArt(string url)
    {
        if (!url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        var comma = url.IndexOf(',');
        if (comma < 5) return null;
        var header = url.AsSpan(5, comma - 5);
        if (!header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
        var payload = url.AsSpan(comma + 1).Trim();
        if (payload.IsEmpty || payload.Length > (MaxArtBytes / 3 + 2) * 4) return null;
        var buf = new byte[(payload.Length * 3) / 4 + 4];
        if (!Convert.TryFromBase64Chars(payload, buf, out var written) || written <= 0 || written > MaxArtBytes)
            return null;
        var slice = buf.AsSpan(0, written);
        return SniffImageMime(slice) is { } mime ? new AlbumArt(slice.ToArray(), mime) : null;
    }

    /// <summary>Swiping between players is Windows only for now.</summary>
    public Task<bool> Select(int step) => Task.FromResult(false);

    internal async Task<bool> ControlMacSystemMedia(string action, long? ms, Func<string, string[], string?>? runTool = null)
    {
        string[]? args = action switch
        {
            "playpause" => ["togglePlayPause"],
            "pause" => ["pause"],
            "next" => ["next"],
            "prev" => ["previous"],
            "seek" when ms is { } m => ["seek", (m / 1000.0).ToString(CultureInfo.InvariantCulture)],
            _ => null,
        };
        if (args is null) return false;
        if (_macStreamAvailable)
        {
            var streamed = await _macMedia.ControlAsync(action, ms);
            _macStreamAvailable = streamed.Available;
            if (streamed.Available || streamed.Dispatched) return streamed.Ok;
        }
        return (runTool ?? Sh.Run)("nowplaying-cli", args) is not null;
    }

    public async Task<bool> Control(string action, long? ms)
    {
        await RefreshIfIdle(); // which player to ask comes from the last reading
        // one look at the player on screen, for the check and the command alike: a reading in between must not turn the
        // command into one for playerctl's default player, which may be one that doesn't count
        var shown = _shown;
        if (shown is null && _leftOut) return false; // only apps that don't count play: none of them is asked
        bool ok;
        if (OperatingSystem.IsMacOS())
        {
            if (shown?.MacSystem ?? _macSystemMedia) ok = await ControlMacSystemMedia(action, ms);
            else
            {
                var app = shown?.Snap.App ?? "Spotify";
                var cmd = action switch
                {
                    "playpause" => "playpause",
                    "next" => "next track",
                    "prev" => "previous track",
                    "seek" when ms is { } m => $"set player position to {(m / 1000.0).ToString(CultureInfo.InvariantCulture)}",
                    _ => null,
                };
                ok = cmd is not null && Sh.Run("osascript", "-e", $"tell application \"{app}\" to {cmd}") is not null;
            }
        }
        else
        {
            string[]? args = action switch
            {
                "playpause" => ["play-pause"],
                "next" => ["next"],
                "prev" => ["previous"],
                "seek" when ms is { } m => ["position", (m / 1000.0).ToString(CultureInfo.InvariantCulture)],
                _ => null,
            };
            ok = args is not null && Sh.Run("playerctl", PlayerctlArgs(shown?.Player, args)) is not null;
        }
        // after a seek the position is no longer where the last check put it: the poll below asks the player again
        if (action == "seek") ForgetPlayerPosition();
        try { await Poll(); } catch { }
        return ok;
    }

    /// <summary>The next reading asks the player for its position instead of counting on from the last answer.</summary>
    internal void ForgetPlayerPosition() => _macAnchorAt = DateTimeOffset.MinValue;

    public async Task<bool> PauseAsync()
    {
        await RefreshIfIdle();
        // one read: the snapshot that says it plays and the player paused are the same one
        var shown = _shown;
        if (shown is not { Snap.Playing: true }) return false;
        var snap = shown.Snap;
        bool ok;
        if (OperatingSystem.IsMacOS())
        {
            if (shown.MacSystem) ok = await ControlMacSystemMedia("pause", null);
            else if (snap.App is "Spotify" or "Music")
                ok = Sh.Run("osascript", "-e", $"tell application \"{snap.App}\" to pause") is not null;
            else return false;
        }
        else ok = Sh.Run("playerctl", PlayerctlArgs(shown.Player, "pause")) is not null;
        try { await Poll(); } catch { }
        return ok;
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        try { await base.StopAsync(ct); }
        finally { _disposed = true; Volatile.Read(ref _follow)?.Dispose(); await _macMedia.DisposeAsync(); }
    }

    public override void Dispose()
    {
        _macMedia.Updated -= Wake;
        _disposed = true;
        Volatile.Read(ref _follow)?.Dispose();
        _macMedia.Dispose();
        base.Dispose();
    }
}
