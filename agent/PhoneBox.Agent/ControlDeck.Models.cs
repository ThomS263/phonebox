namespace PhoneBox.Agent;

public sealed class ControlDeckConfig
{
    public bool AllowListening { get; set; }
    /// <summary>Windows: the output Listen to PC audio captures, by its device id; "" is the system default. It stays
    /// on this computer.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringJsonConverter))]
    public string ListenDevice { get; set; } = "";
    public bool AllowPower { get; set; }
    public bool AllowOnlineRadioLogos { get; set; }
    /// <summary>Outputs the audio widgets leave out of their lists, by device id. Inputs are unaffected.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(LenientStringListJsonConverter))]
    public List<string> HiddenOutputs { get; set; } = [];
    /// <summary>
    /// Linux level meters (parec), off by default: reading what an output or application plays makes KDE Plasma's tray
    /// say the agent is using the microphone, so the user turns them on knowingly. Off, nothing starts parec. Windows
    /// reads its meters from Core Audio and ignores this. A hand-edited null reads as off.
    /// </summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool LinuxLevels { get; set; }
    /// <summary>
    /// "Allow PC audio listening" on Linux, its own key, off by default: <see cref="AllowListening"/> was only a Windows
    /// switch before Linux could listen, so a config that turned it on then must not start real capture now without
    /// being asked again. Windows and macOS ignore this. A hand-edited null reads as off.
    /// </summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool LinuxListening { get; set; }
    public List<DeckAction> Actions { get; set; } = [];
    public List<DeckProfile> Profiles { get; set; } = [];
    public string? SpotifyToken { get; set; }
    public string? SpotifyDevice { get; set; }
    public string? MixerExecutable { get; set; }
    public string? MixerLibrary { get; set; }
    public string? SpotifyClientId { get; set; }
    public string? SpotifyRefreshToken { get; set; }
    public string? PlexUrl { get; set; }
    public string? PlexToken { get; set; }
    public string? PlexPlayerUrl { get; set; } = PlexControl.DefaultPlayerUrl;
}

/// <summary>Computer-side bindings. Only Id/Label/Kind are sent to a phone.</summary>
public sealed class DeckAction
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "shortcut";
    public string Target { get; set; } = "";
    public string? Argument { get; set; }
    public int Value { get; set; }
    public string? Device { get; set; }
    public string? Icon { get; set; }
    public bool Enabled { get; set; } = true;
}
public sealed class DeckProfile
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public List<DeckLevel> Levels { get; set; } = [];
    public List<string> Actions { get; set; } = [];
    public string? Output { get; set; }
    public string? Input { get; set; }
    public Dictionary<string, string> Defaults { get; set; } = [];
}
public sealed record DeckLevel(string Kind, string Id, int Volume, bool Muted);
public sealed record DeckItem(string Id, string Name, string Kind, string? State = null, bool Available = true, string? Rev = null);
/// <summary>An audio device. HasVolume is false for a device whose volume the computer cannot set: a monitor's
/// speakers, or a device with only a mute (CanControl stays true for that one, so its mute works). Hidden is an output the
/// user left out of the widgets' lists (<see cref="ControlDeckConfig.HiddenOutputs"/>): it is still sent, as the default
/// output's volume and the name of an application's output come from it.</summary>
public sealed record DeckDevice(string Id, string Name, string Direction, bool Default, int Volume, bool Muted,
    double Peak, int Channels, bool CanControl = true, IReadOnlyList<int>? ChannelVolumes = null,
    bool HasVolume = true,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Hidden = false);
public sealed record DeckSession(string Id, string Name, int Pid, string DeviceId, int Volume, bool Muted, double Peak,
    string? ProcessName = null, bool Active = true,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? OutputDeviceIds = null);
public sealed record DeckAudio(bool Available, string? Error, IReadOnlyList<DeckDevice> Devices, IReadOnlyList<DeckSession> Sessions,
    IReadOnlyDictionary<string, string>? Defaults = null)
{
    /// <summary>False when the backend left out a device it could not read (Core Audio on macOS): a microphone missing
    /// from such a listing may still be there, so "Unmute microphones" keeps it. Not sent to the phone.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Complete { get; init; } = true;
}
public sealed record DeckMedia(string Id, string Name, string Title, bool Playing, long Position, long Duration,
    bool CanSeek, bool CanShuffle, bool CanRepeat, bool Shuffle, string Repeat)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IconId { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ArtworkId { get; init; }
    internal DeckCover? Cover { get; init; }

    /// <summary>
    /// The app counts for Now playing (Settings › Now playing, #1826). A Media remote with no player chosen follows only
    /// the ones that do; one chosen by name is used whatever this says.
    /// </summary>
    public bool Counts { get; init; } = true;
}
public sealed record DeckMonitor(string Id, string Name, int? Brightness, int Width, int Height, int Hz);
/// <summary>A control's answer. <see cref="Mics"/> and <see cref="Camera"/> are set only by "mics-camera-off" (and
/// <see cref="Mics"/> by "mics-on"), so the phone can say in its own language what happened to each.</summary>
public sealed record DeckResult(bool Ok, string? Error = null, string? Lease = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Mics = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Camera = null);
public sealed record DeckAudioPacket(int Rate, int Channels, int Bits, string Encoding, string? Data);

internal interface IDeckNative : IDisposable
{
    event Action<string>? SoundStopped { add { } remove { } }
    DeckAudio Audio();
    /// <summary>Whether a microphone is muted right now, for push-to-talk's restore target: a backend that keeps its
    /// listings for a moment (pactl) reads it fresh here.</summary>
    bool? MicrophoneMuted(string id) => Audio().Devices.FirstOrDefault(d => d.Id == id && d.Direction == "input")?.Muted;
    bool Device(string id, int? volume, bool? muted, int? channel = null);
    bool Session(string id, int? volume, bool? muted);
    bool DefaultDevice(string id, int? role = null);
    /// <summary>Whether a profile level saved for the device "default" is the default output's: on macOS, where profiles
    /// captured before the Core Audio devices were listed saved the system output under that id. Elsewhere the id stays
    /// as it is: a Pulse sink can itself be named "default", and a profile whose device is gone is refused.</summary>
    bool SavedDefaultIsTheDefaultOutput => false;
    /// <summary>Whether this backend moves applications between outputs itself (pactl on Linux); on Windows routing goes
    /// through SoundVolumeView instead.</summary>
    bool CanRouteApplications => false;
    /// <summary>Moves an application's streams to an output: how many streams it has (0 when it plays nothing), or null
    /// when the output is unknown, a move failed or the request was cancelled before the next move.</summary>
    int? RouteApplication(string application, string deviceId, CancellationToken ct = default) => null;
    /// <summary>Moves exactly these streams (an Application mixer row's) to an output; as <see cref="RouteApplication"/>.</summary>
    int? RouteStreams(IReadOnlyCollection<(string Id, int Pid)> streams, string deviceId, CancellationToken ct = default) => null;
    /// <summary>A phone is about to show the audio: a backend that meters on demand (parec on Linux) starts its meters
    /// for a few seconds. Windows reads the levels from Core Audio on every listing.</summary>
    void WantLevels() { }
    /// <summary>The devices and application streams with their peaks, for the phone's meters between state requests:
    /// cheap enough to read ten times a second, and never starting anything. Windows reads them from Core Audio with
    /// the listing; Linux reads only the meters already running.</summary>
    DeckAudio? Levels() => Audio();
    /// <summary>Levels are no longer allowed (the Linux opt-in was turned off): on-demand meters stop at once.</summary>
    void DropLevels() { }
    IReadOnlyList<DeckMonitor> Monitors();
    /// <summary>The monitors; with <paramref name="brightness"/> false their brightness is not asked for (it reads as
    /// null), for a backend where that read talks to the monitor itself (DDC/CI on Windows).</summary>
    IReadOnlyList<DeckMonitor> Monitors(bool brightness) => Monitors();
    bool Brightness(string id, int value);
    IReadOnlyList<DeckItem> PowerPlans();
    Task<bool> PlatformAction(string kind, string target, string? argument, int value, CancellationToken ct);
    string? ActionState(DeckAction action) => null;
    Task<IReadOnlyList<DeckMedia>> Media(CancellationToken ct);
    Task<IReadOnlyList<DeckMedia>> PanelMedia(CancellationToken ct, bool artwork) => Media(ct);
    Task<bool> MediaAction(string id, string action, long value, CancellationToken ct);
    async Task<(bool Ok, bool WasPlaying)> MediaActionWithState(string id, string action, long value, CancellationToken ct)
    {
        var wasPlaying = false;
        if (action == "playpause")
        {
            try { wasPlaying = (await Media(ct)).FirstOrDefault(p => p.Id == id)?.Playing == true; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        return (await MediaAction(id, action, value, ct), wasPlaying);
    }
    Task<bool> PauseCurrentMedia(CancellationToken ct) => Task.FromResult(false);
    void Play(string id, string file, string? device, int volume);
    void StopSound(string? id);
    IReadOnlyList<DeckItem> MidiPorts();
    void Midi(int port, string message, int value);
    IAsyncEnumerable<DeckAudioPacket> Listen(CancellationToken ct);
    /// <summary>Captures the named output, or the default one for "". A platform that cannot pick refuses a name.</summary>
    IAsyncEnumerable<DeckAudioPacket> Listen(string? device, CancellationToken ct) =>
        string.IsNullOrEmpty(device) ? Listen(ct) : throw new ListenDeviceUnavailableException();
    /// <summary>Returns null when capture can start, or a short reason (HTTP 503) when capture tools are missing.</summary>
    string? ListenUnavailableReason() => null;
    /// <summary>Cancellable preflight check for Listen to PC audio; defaults to <see cref="ListenUnavailableReason"/>.</summary>
    Task<string?> ListenUnavailableReasonAsync(CancellationToken ct) => Task.FromResult(ListenUnavailableReason());
    /// <summary>Clears any cached default-output probe after the default sink is switched (e.g. Linux silence sink).</summary>
    void InvalidateListenTarget() { }
}

/// <summary>
/// The loop of a Listen capture: hands on what the capture queued, and a packet without data every half second of silence
/// so the phone knows the stream is alive. It ends when the capture stopped by itself (its output was unplugged or
/// disabled) or the output it captures is no longer the one asked for (the default output changed): a stream that went
/// on would send only silence, for ever. The phone then shows Listen stopped, and a tap starts it on the output of now.
/// </summary>
internal static class ListenPump
{
    public static async IAsyncEnumerable<DeckAudioPacket> Run(System.Threading.Channels.ChannelReader<DeckAudioPacket> queue,
        DeckAudioPacket alive, Task stopped, Func<bool> outputMoved,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct, int checkMs = 1000)
    {
        var last = Environment.TickCount64;
        var checkedAt = last;
        while (!ct.IsCancellationRequested)
        {
            while (queue.TryRead(out var packet)) { last = Environment.TickCount64; yield return packet; }
            if (stopped.IsCompleted)
            {
                // what it captured before it stopped is sent first, the last packet too: it may have come after the read above
                while (queue.TryRead(out var packet)) yield return packet;
                yield break;
            }
            var now = Environment.TickCount64;
            if (now - checkedAt >= checkMs)
            {
                checkedAt = now;
                if (outputMoved()) yield break;
            }
            if (now - last > 500) { last = now; yield return alive; }
            await Task.Delay(30, ct);
        }
    }
}

internal static class ListenStartup
{
    /// <summary>One step of starting a capture. With an output chosen, a failure means that output is not available
    /// (it can go away right after it was found); without one, and on a cancel, the error stays what it is.</summary>
    public static T Step<T>(string? device, Func<T> step)
    {
        try { return step(); }
        catch (Exception ex) when (!string.IsNullOrEmpty(device) && ex is not OperationCanceledException)
        {
            throw new ListenDeviceUnavailableException(ex);
        }
    }
}

/// <summary>The output chosen for Listen to PC audio is not there (unplugged, disabled, or not an output).</summary>
public sealed class ListenDeviceUnavailableException(Exception? inner = null, string? clientMessage = null)
    : Exception(clientMessage ?? "The output chosen for Listen to PC audio is not available", inner)
{
    public string? ClientMessage { get; } = clientMessage;
}
