using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// The phone's USB connection. "adb reverse" makes 127.0.0.1:8765 on the phone reach the computer, but that address on
/// the phone is open to every app there, not only PhoneBox. So the tunnel ends on a port of its own (not the local port
/// the settings page, the tray and the hooks use), and every request on it must carry the key the PhoneBox app made.
/// The agent reads that key over adb from a content provider that only the adb shell may read (it needs the DUMP
/// permission, which no installed app can hold), and writes the fingerprint of its certificate there the same way.
/// The app talks TLS to the tunnel and pins that certificate, so an app that took the phone's port 8765 before the
/// tunnel never sees the key. Before both, the agent checks that the provider belongs to the PhoneBox app: an app
/// that claimed the same provider name first must not be able to choose the key.
/// With the key, the phone reaches the same paths as over Wi-Fi, plus the two only USB has: the Wi-Fi pairing data and
/// the feed proxy.
/// </summary>
public sealed partial class UsbLink(int port, string pin)
{
    /// <summary>The computer-side port of the adb reverse tunnel (loopback only).</summary>
    public int Port { get; } = port;

    /// <summary>SHA-256 of the tunnel's TLS certificate (lower-case hex), which the app pins.</summary>
    public string Pin { get; } = pin;

    public const string Package = "net.oxog.phonebox.deskpanel";
    /// <summary>The content provider in the PhoneBox app that hands its USB key to the adb shell.</summary>
    public const string KeyUri = "content://net.oxog.phonebox.deskpanel.usb/key";
    /// <summary>Where the agent writes its certificate's fingerprint (insert, also DUMP only).</summary>
    public const string PinUri = "content://net.oxog.phonebox.deskpanel.usb/pin";

    private readonly ConcurrentDictionary<string, string> _keys = new(); // adb serial -> the key its app made
    /// <summary>
    /// adb serial -> every X-PhoneBox-Device its key came with (oldest first). A request header can change, so a new id is
    /// added and never replaces an earlier one: Disconnect of any of them still finds the serial. Kept on disk (see
    /// <see cref="UseDevicesFile"/>), so the serial is known after an agent restart too, before the phone asks anything.
    /// </summary>
    private readonly ConcurrentDictionary<string, string[]> _devicesBySerial = new(StringComparer.Ordinal);
    internal const int MaxDevicesPerSerial = 16, MaxSerials = 64;
    private readonly Lock _devicesLock = new();
    private string? _devicesFile;
    private readonly ConcurrentDictionary<string, string> _blockedSerials = new(); // adb serial -> blocked X-PhoneBox-Device
    /// <summary>
    /// Network (Wireless debugging) serial -> its key, kept while adb still lists that serial, even after "Phone to use"
    /// moved away and <see cref="Retain"/> dropped it from <see cref="_keys"/>: its reverse rule can outlive the key, and
    /// the same phone on a cable has the same key, so a request with that key may still come over the air.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _wireless = new();
    private int _unknownKey;
    /// <summary>
    /// Registering a key and blocking its serial are one step each under this lock: an adb refresh that checked the
    /// block must not write its key back after a Disconnect removed it (both <see cref="_keys"/> and
    /// <see cref="_wireless"/>).
    /// </summary>
    private readonly Lock _registration = new();

    /// <summary>A free loopback port for the tunnel, picked at start.</summary>
    public static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    public bool HasKey(string serial) => _keys.ContainsKey(serial);
    internal bool MatchesPhone(string? serial, string? authorization) =>
        serial is not null && _keys.TryGetValue(serial, out var key) && Lan.Matches(authorization, key);
    /// <summary>
    /// The adb serials whose key a tunnel request carries: which phone the request really came from, whatever "Phone to
    /// use" says now (a rule set for the phone chosen before stays until adb's next round). Usually one; a phone reached
    /// both on a cable and by Wireless debugging has one key under both serials. Keys of Wireless-debugging serials adb
    /// still lists count too (see <see cref="_wireless"/>).
    /// </summary>
    internal string[] SerialsOf(string? authorization) =>
        _keys.Concat(_wireless).Where(k => Lan.Matches(authorization, k.Value)).Select(k => k.Key).Distinct().ToArray(); // every key compared, as in Authorize

    /// <summary>
    /// Whether a USB serial may register a key at all (see <see cref="UsbTrust"/>): the agent's round never reads the key
    /// of a phone that is not trusted, and this keeps it that way whoever calls. Null (tests): every serial may.
    /// </summary>
    public Func<string, bool>? Trusted { get; set; }

    /// <summary>The USB serials whose key has come with requests (usb-phones.json): the phones this agent has used.</summary>
    internal string[] KnownSerials => _devicesBySerial.Keys.ToArray();

    public void SetKey(string serial, string key)
    {
        lock (_registration)
        {
            if (_blockedSerials.ContainsKey(serial)) return;
            if (Trusted is { } trusted && !trusted(serial)) return;
            _keys[serial] = key;
            if (AgentConfig.IsNetworkSerial(serial)) _wireless[serial] = key;
        }
    }

    /// <summary>Every serial adb lists now, chosen or not: a Wireless-debugging key is forgotten only once its serial is gone.</summary>
    public void Attached(IReadOnlyCollection<string> serials)
    {
        foreach (var serial in _wireless.Keys)
            if (!serials.Contains(serial)) _wireless.TryRemove(serial, out _);
    }

    /// <summary>
    /// Forgets the key of <paramref name="serial"/>. Which phone the serial belonged to is kept: Disconnect of a phone
    /// unplugged before it must still block its serial, or the same key could come back with a fresh device id.
    /// </summary>
    public void Forget(string serial) => _keys.TryRemove(serial, out _);

    /// <summary>Associates the attached USB serials matching <paramref name="authorization"/> with <paramref name="deviceId"/>.</summary>
    public void RememberDevice(string? authorization, string deviceId)
    {
        if (string.IsNullOrEmpty(authorization) || !PhoneRegistry.IsValidId(deviceId)) return;
        var added = false;
        lock (_devicesLock)
            foreach (var serial in SerialsOf(authorization))
            {
                var ids = _devicesBySerial.GetValueOrDefault(serial) ?? [];
                if (ids.Contains(deviceId, StringComparer.Ordinal)) continue;
                // the first ids stay: a header that keeps changing cannot push out the one a Disconnect needs
                if (ids.Length >= MaxDevicesPerSerial || (ids.Length == 0 && _devicesBySerial.Count >= MaxSerials)) continue;
                _devicesBySerial[serial] = [.. ids, deviceId];
                added = true;
            }
        if (added) SaveDevices();
    }

    /// <summary>Every device id that a USB key matching <paramref name="authorization"/> has come with.</summary>
    internal IReadOnlyList<string> DevicesOf(string? authorization) =>
        string.IsNullOrEmpty(authorization) ? [] :
        SerialsOf(authorization).SelectMany(s => _devicesBySerial.GetValueOrDefault(s) ?? []).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The ADB serials known to belong to <paramref name="deviceId"/> (in memory or loaded from usb-phones.json).</summary>
    internal string[] SerialsForDevice(string deviceId) =>
        !PhoneRegistry.IsValidId(deviceId) ? [] :
        _devicesBySerial.Where(kv => kv.Value.Contains(deviceId, StringComparer.Ordinal))
            .Select(kv => kv.Key).ToArray();

    /// <summary>Keeps which device ids each USB serial came with in <paramref name="path"/>, across agent restarts.</summary>
    public void UseDevicesFile(string path)
    {
        _devicesFile = path;
        try
        {
            if (File.Exists(path)
                && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) is { } saved)
                lock (_devicesLock)
                    foreach (var (serial, ids) in saved.Take(MaxSerials))
                        if (!string.IsNullOrWhiteSpace(serial) && ids is not null
                            && ids.Where(PhoneRegistry.IsValidId).Distinct(StringComparer.Ordinal).Take(MaxDevicesPerSerial).ToArray() is { Length: > 0 } valid)
                            _devicesBySerial[serial] = valid;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    private void SaveDevices()
    {
        if (_devicesFile is not { } path) return;
        try
        {
            lock (_devicesLock)
            {
                var tmp = path + ".tmp";
                AppPaths.WriteAllTextPrivate(tmp, System.Text.Json.JsonSerializer.Serialize(
                    _devicesBySerial.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal)));
                File.Move(tmp, path, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private bool BlockSerial(string serial, string deviceId)
    {
        lock (_registration)
        {
            _blockedSerials[serial] = deviceId;
            _wireless.TryRemove(serial, out _);
            Forget(serial);
        }
        return SaveBlocked();
    }

    private string? _blockedFile;
    private readonly object _blockedFileLock = new();

    /// <summary>
    /// Keeps the blocked USB serials in <paramref name="path"/>, so a disconnected phone's USB key stays refused after
    /// an agent restart, not only until the cable is pulled. Loads the serials saved there whose phone
    /// <paramref name="stillBlocked"/> still names (a phone allowed again by editing the config is dropped).
    /// </summary>
    public void UseBlockedFile(string path, Func<string, bool> stillBlocked)
    {
        _blockedFile = path;
        var loaded = false;
        try
        {
            if (File.Exists(path)
                && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) is { } saved)
                foreach (var (serial, id) in saved)
                    if (!string.IsNullOrWhiteSpace(serial) && PhoneRegistry.IsValidId(id) && stillBlocked(id))
                        _blockedSerials[serial] = id;
            loaded = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        // a file that could not be read is left as it is, and not written while this agent runs: writing what was loaded
        // (nothing) would delete its blocks. A Disconnect then holds until a restart, and says so
        _blockedFileUnreadable = !loaded && File.Exists(path);
        if (!_blockedFileUnreadable) SaveBlocked();
    }

    private bool _blockedFileUnreadable;

    internal bool IsSerialBlocked(string serial) => _blockedSerials.ContainsKey(serial);

    /// <summary>Writes the blocked serials; false when the file could not be written (the block then holds until a restart).</summary>
    private bool SaveBlocked()
    {
        if (_blockedFile is not { } path) return true;
        if (_blockedFileUnreadable) return false;
        try
        {
            lock (_blockedFileLock)
            {
                var snapshot = _blockedSerials.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
                if (snapshot.Count == 0) { if (File.Exists(path)) File.Delete(path); return true; }
                var tmp = path + ".tmp";
                AppPaths.WriteAllTextPrivate(tmp, System.Text.Json.JsonSerializer.Serialize(snapshot));
                File.Move(tmp, path, overwrite: true);
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Forgets and blocks any USB serial known to belong to <paramref name="deviceId"/> until re-allowed. False when the
    /// block could not be written to disk: it holds in memory, but not across a restart.
    /// </summary>
    public bool ForgetDevice(string deviceId)
    {
        if (!PhoneRegistry.IsValidId(deviceId)) return true;
        var saved = true;
        foreach (var (serial, ids) in _devicesBySerial)
            if (ids.Contains(deviceId, StringComparer.Ordinal))
                saved &= BlockSerial(serial, deviceId);
        return saved;
    }

    /// <summary>Forgets and blocks any USB serial matching <paramref name="authorization"/> for a blocked device.</summary>
    public void ForgetAuthorization(string? authorization, string deviceId)
    {
        if (string.IsNullOrEmpty(authorization) || !PhoneRegistry.IsValidId(deviceId)) return;
        foreach (var serial in SerialsOf(authorization))
            BlockSerial(serial, deviceId);
    }

    /// <summary>Allows previously blocked USB serials for <paramref name="deviceId"/> to register keys again.</summary>
    public void AllowDevice(string deviceId)
    {
        if (!PhoneRegistry.IsValidId(deviceId)) return;
        lock (_registration)
            foreach (var (serial, id) in _blockedSerials)
                if (string.Equals(id, deviceId, StringComparison.Ordinal))
                    _blockedSerials.TryRemove(new KeyValuePair<string, string>(serial, id));
        SaveBlocked();
    }

    /// <summary>Forgets the keys of phones that are no longer attached.</summary>
    public void Retain(IReadOnlyCollection<string> serials)
    {
        foreach (var serial in _keys.Keys)
            if (!serials.Contains(serial)) Forget(serial);
    }

    /// <summary>True once after a request came with a key the agent doesn't know (a reinstalled app, a new phone).</summary>
    public bool TakeUnknownKey() => Interlocked.Exchange(ref _unknownKey, 0) == 1;

    public enum Access { Allowed, Unauthorized, Forbidden }

    public Access Authorize(string method, PathString path, string origin, string? authorization)
    {
        // the phone's app makes these requests itself, never a web page
        if (origin != "") return Access.Forbidden;
        var known = false;
        foreach (var key in _keys.Values)
            known |= Lan.Matches(authorization, key); // every key is compared, so the time taken says nothing
        if (!known)
        {
            Interlocked.Exchange(ref _unknownKey, 1);
            return Access.Unauthorized;
        }
        return Allowed(method, path) ? Access.Allowed : Access.Forbidden;
    }

    /// <summary>What the phone may reach over USB: the Wi-Fi paths, its Wi-Fi pairing data, and the feed proxy.</summary>
    internal static bool Allowed(string method, PathString path) =>
        Lan.AllowedOverLan(path) || (HttpMethods.IsGet(method) && (path == "/api/pair" || path == "/api/proxy"));

    /// <summary>The key in "adb shell content query" output ("Row: 0 key=…"), or null.</summary>
    internal static string? ParseKey(string output) =>
        KeyRow().Match(output) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// True when "dumpsys package net.oxog.phonebox.deskpanel" lists the key provider as the app's own. Another app
    /// could have taken the provider name while an older PhoneBox without it was installed; the name can belong to one
    /// app only, so the app's own listing settles it. Output in any other shape counts as not the app's.
    /// </summary>
    internal static bool OwnsKeyProvider(string dumpsys) => OwnedProvider().IsMatch(dumpsys);

    [GeneratedRegex(@"^\s*\[net\.oxog\.phonebox\.deskpanel\.usb\]:\s*\r?\n\s*Provider\{[0-9a-f]+ net\.oxog\.phonebox\.deskpanel/(?:\.|net\.oxog\.phonebox\.deskpanel\.)UsbKeyProvider\}", RegexOptions.Multiline)]
    private static partial Regex OwnedProvider();

    /// <summary>The app's versionName in "dumpsys package" output, or null.</summary>
    internal static string? ParseVersionName(string output) =>
        VersionName().Match(output) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"versionName=([0-9][0-9A-Za-z.+-]{0,30})")]
    private static partial Regex VersionName();

    [GeneratedRegex(@"\bkey=([A-Za-z0-9_-]{32,128})\s*$", RegexOptions.Multiline)]
    private static partial Regex KeyRow();
}
