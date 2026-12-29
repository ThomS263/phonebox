using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <param name="Kind">headphones, mouse, keyboard, controller, laptop or other (for the icon).</param>
public sealed record DeviceBattery(string Name, int Level, string Kind, bool? Charging)
{
    // Only for matching local readings. The panel receives a keyed ID from BatteryDeviceIds.
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? SourceKey { get; init; }

    internal DeviceBattery IdentifiedBy(string source, string key) => this with { SourceKey = source + ":" + key };
}

/// <summary>
/// Battery levels of wireless devices: headphones, mice, keyboards, controllers (and a laptop's own battery on Linux).
///  - Windows: Bluetooth battery property via SetupAPI (what Settings › Bluetooth shows), Razer USB HID devices and,
///    when turned on in Settings, Corsair and Logitech ones.
///  - Windows: SONiX wireless keyboards on their 2.4 GHz dongle (AULA, AJAZZ), when turned on in Settings.
///  - Windows: VGN wireless mice on their 2.4 GHz dongle, when turned on in Settings.
///  - Windows: SteelSeries devices from SteelSeries GG's local API, when turned on in Settings.
///  - Linux: UPower (BlueZ devices, Logitech receivers, the laptop battery).
///  - macOS: ioreg (Magic Mouse / Keyboard / Trackpad) and system_profiler (AirPods and other headphones).
/// Read every 20 seconds (a minute on macOS, where system_profiler is slow), only while a phone shows the widget.
/// </summary>
public sealed partial class BatteryMonitor(ILogger<BatteryMonitor> log, ConfigStore? config = null) : BackgroundService
{
    private const long NoRequest = long.MinValue;
    internal const long ActiveRefreshIntervalMs = 20_000;
    /// <summary>macOS reads headphones with system_profiler, which takes seconds of CPU: keep it at once a minute.</summary>
    internal const long MacRefreshIntervalMs = 60_000;
    internal static long RefreshIntervalMs(bool macOS) => macOS ? MacRefreshIntervalMs : ActiveRefreshIntervalMs;
    private volatile IReadOnlyList<DeviceBattery> _devices = [];
#if WINDOWS
    private readonly object _publishLock = new();
    private volatile IReadOnlyList<DeviceBattery> _individualDevices = [];
    private IReadOnlyList<DeviceBattery> _btDevices = [];
    private IReadOnlyList<DeviceBattery> _razerDevices = [];
    private IReadOnlyList<DeviceBattery> _corsairDevices = [];
    private IReadOnlyList<DeviceBattery> _sonixDevices = [];
    private IReadOnlyList<DeviceBattery> _vgnDevices = [];
    private IReadOnlyList<DeviceBattery> _logitechDevices = [];
    private IReadOnlyList<DeviceBattery> _logitechKept = []; // the last readings of those silent now
    private readonly Dictionary<string, (DeviceBattery Reading, long At)> _logitechSeen = [];
    private Task? _razerTask;
    private Task? _corsairTask;
    private Task? _sonixTask;
    private Task? _vgnTask;
    private Task? _logitechTask;
    private IReadOnlyList<DeviceBattery> _steelSeriesDevices = [];
    private Task? _steelSeriesTask;
    private HttpClient? _steelSeriesHttp;
#endif
    private long _lastRequest = NoRequest;
    private long? _readAt;
    private volatile Task? _firstScan;

    // An empty snapshot is conclusive only after all enabled readers have published.
    // Keep serving partial results while the slower USB queries finish in the background.
    private volatile bool _discoveryPending;
    private int _discoveryAttempts;
    internal bool Scanned => _firstScan?.IsCompletedSuccessfully == true && !_discoveryPending;

    // One receiver sweep can span several normal 20-second polls. Only delay the
    // picker's initial availability labels, and only for the first three passes.
    internal void ObserveLogitechDiscovery(bool complete)
    {
        if (_discoveryAttempts > 0 && !_discoveryPending) return;
        _discoveryAttempts++;
        _discoveryPending = !complete && _discoveryAttempts < 3;
    }

    internal void TrackFirstScan(params Task?[] readers)
    {
        if (_firstScan is null or { IsFaulted: true } or { IsCanceled: true })
            _firstScan = Task.WhenAll(readers.OfType<Task>());
    }

    /// <summary>Corsair devices are asked only when Settings says so: reading them sends requests over USB.</summary>
    internal bool CorsairEnabled => config?.Get().Batteries.Corsair == true;

    /// <summary>SONiX keyboards are asked only when Settings says so: reading them sends requests over USB.</summary>
    internal bool SonixEnabled => config?.Get().Batteries.Sonix == true;

    /// <summary>VGN mice are asked only when Settings says so: reading them sends requests over USB.</summary>
    internal bool VgnEnabled => config?.Get().Batteries.Vgn == true;

    /// <summary>Logitech devices are asked only when Settings says so: reading them sends requests over USB.</summary>
    internal bool LogitechEnabled => config?.Get().Batteries.Logitech == true;

    public IReadOnlyList<DeviceBattery> Snapshot(bool individual = false)
    {
        Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
#if WINDOWS
        if (individual) return _individualDevices;
#else
        if (OperatingSystem.IsLinux() && LinuxReceiversEnabled() && _linuxDevices is { Count: > 0 } receivers)
            return SortDevices(_devices.Concat(receivers));
#endif
        return _devices;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
#if !WINDOWS
        // turning the Linux receiver switch off drops their readings at once (OnSettingsReplaced)
        if (config is not null) config.Replaced += OnSettingsReplaced;
        try { await Poll(ct); }
        finally { if (config is not null) config.Replaced -= OnSettingsReplaced; }
#else
        await Poll(ct);
#endif
    }

    private async Task Poll(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var lastRequest = Interlocked.Read(ref _lastRequest);
            var now = Environment.TickCount64;
            var wanted = lastRequest != NoRequest && now - lastRequest < 120_000;
            if (wanted && (_readAt is null || now - _readAt.Value > RefreshIntervalMs(OperatingSystem.IsMacOS())))
            {
                _readAt = now;
#if WINDOWS
                var bluetooth = Task.Run(Windows, ct);
                try
                {
                    var bt = await bluetooth;
                    lock (_publishLock)
                    {
                        _btDevices = bt;
                        PublishWindowsDevices();
                    }
                }
                catch (Exception ex) { log.LogDebug("batteries: {Msg}", ex.Message); }

                if (_razerTask is null || _razerTask.IsCompleted)
                {
                    _razerTask = Task.Run(() =>
                    {
                        var (razer, error) = WindowsRazer();
                        if (error is not null) log.LogDebug("batteries (razer): {Msg}", error);
                        lock (_publishLock)
                        {
                            _razerDevices = razer;
                            PublishWindowsDevices();
                        }
                    }, ct);
                }

                if (!SonixEnabled)
                {
                    lock (_publishLock)
                    {
                        _sonixDevices = [];
                        PublishWindowsDevices();
                    }
                }
                else if (_sonixTask is null || _sonixTask.IsCompleted)
                {
                    _sonixTask = Task.Run(() =>
                    {
                        var (sonix, error) = WindowsSonix(() => SonixEnabled);
                        if (error is not null) log.LogDebug("batteries (sonix): {Msg}", error);
                        lock (_publishLock)
                        {
                            // turned off while the keyboards were read: nothing of it is shown
                            _sonixDevices = SonixEnabled ? sonix : [];
                            PublishWindowsDevices();
                        }
                    }, ct);
                }

                if (!VgnEnabled)
                {
                    lock (_publishLock)
                    {
                        _vgnDevices = [];
                        PublishWindowsDevices();
                    }
                }
                else if (_vgnTask is null || _vgnTask.IsCompleted)
                {
                    _vgnTask = Task.Run(() =>
                    {
                        var (vgn, error) = WindowsVgn(() => VgnEnabled);
                        if (error is not null) log.LogDebug("batteries (vgn): {Msg}", error);
                        lock (_publishLock)
                        {
                            // turned off while the mice were read: nothing of it is shown
                            _vgnDevices = VgnEnabled ? vgn : [];
                            PublishWindowsDevices();
                        }
                    }, ct);
                }

                if (!LogitechEnabled)
                {
                    lock (_publishLock)
                    {
                        _logitechSeen.Clear();
                        _logitechDevices = _logitechKept = [];
                        PublishWindowsDevices();
                        ObserveLogitechDiscovery(true);
                    }
                }
                else if (_logitechTask is null || _logitechTask.IsCompleted)
                {
                    _logitechTask = Task.Run(() =>
                    {
                        var (logitech, error) = WindowsLogitech(() => LogitechEnabled);
                        if (error is not null) log.LogDebug("batteries (logitech): {Msg}", error);
                        lock (_publishLock)
                        {
                            // turned off while the devices were read: nothing of it is shown
                            var enabled = LogitechEnabled;
                            if (enabled)
                            {
                                _logitechDevices = logitech;
                                _logitechKept = LogitechKeepRecent(logitech, _logitechSeen, Environment.TickCount64,
                                    d => LogitechPlugged(d, LogitechInterfaces.Keys));
                            }
                            else { _logitechSeen.Clear(); _logitechDevices = _logitechKept = []; }
                            PublishWindowsDevices();
                            if (_discoveryAttempts == 0 || _discoveryPending)
                                ObserveLogitechDiscovery(!enabled || LogitechInterfaces.Values.All(s => s.SweepComplete));
                        }
                    }, ct);
                }

                if (!CorsairEnabled)
                {
                    lock (_publishLock)
                    {
                        _corsairDevices = [];
                        PublishWindowsDevices();
                    }
                }
                else if (_corsairTask is null || _corsairTask.IsCompleted)
                {
                    _corsairTask = Task.Run(() =>
                    {
                        var (corsair, error) = WindowsCorsair();
                        if (error is not null) log.LogDebug("batteries (corsair): {Msg}", error);
                        lock (_publishLock)
                        {
                            // turned off while the devices were read: nothing of it is shown
                            _corsairDevices = CorsairEnabled ? corsair : [];
                            PublishWindowsDevices();
                        }
                    }, ct);
                }

                if (!SteelSeriesEnabled)
                {
                    lock (_publishLock)
                    {
                        _steelSeriesDevices = [];
                        PublishWindowsDevices();
                    }
                }
                else if (_steelSeriesTask is null || _steelSeriesTask.IsCompleted)
                {
                    _steelSeriesTask = Task.Run(async () =>
                    {
                        List<DeviceBattery> found = [];
                        try
                        {
                            _steelSeriesHttp ??= NewSteelSeriesClient(QuotaMonitor.NewLoopbackTlsHandler());
                            found = await ReadSteelSeries(SteelSeriesCoreProps, _steelSeriesHttp, () => SteelSeriesEnabled, ct);
                        }
                        catch (Exception ex) { log.LogDebug("batteries (steelseries): {Msg}", ex.Message); } // GG isn't running
                        lock (_publishLock)
                        {
                            // turned off while GG was asked: nothing of it is shown
                            _steelSeriesDevices = SteelSeriesEnabled ? found : [];
                            PublishWindowsDevices();
                        }
                    }, ct);
                }
                if (bluetooth.IsCompletedSuccessfully)
                    TrackFirstScan(_razerTask, _sonixTask, _vgnTask, _logitechTask, _corsairTask, _steelSeriesTask);
#else
                if (OperatingSystem.IsLinux() && (_linuxTask == null || _linuxTask.IsCompleted))
                {
                    if (!LinuxReceiversEnabled())
                    {
                        _linuxDevices = [];
                        _linuxReader.Reset();
                    }
                    else
                    {
                        var session = LinuxSession();
                        _linuxTask = Task.Run(() =>
                        {
                            try
                            {
                                // turned off and on since the last scan: the back-off starts over,
                                // as when the poll sees it off
                                if (session != _linuxScannedSession)
                                {
                                    _linuxReader.Reset();
                                    _linuxScannedSession = session;
                                }
                                var devices = _linuxReader.Scan(() => !ct.IsCancellationRequested
                                    && LinuxReceiversEnabled() && LinuxSession() == session);
                                PublishLinuxScan(devices, session);
                            }
                            catch (Exception ex) { log.LogDebug("Linux receivers: {Msg}", ex.Message); }
                        }, ct);
                    }
                }
                try
                {
                    _devices = await Task.Run(Read, ct);
                    TrackFirstScan(_linuxTask);
                }
                catch (Exception ex) { log.LogDebug("batteries: {Msg}", ex.Message); }
#endif
            }
            await Task.Delay(1000, ct);
        }
    }

    private static List<DeviceBattery> SortDevices(IEnumerable<DeviceBattery> list)
        => list.OrderBy(d => d.Kind == "laptop" ? 1 : 0).ThenBy(d => d.Name).ToList();

    // The list and rules prefer one reading per model when a cable and receiver both answer.
    // A gauge needs the selected source even when a different reading wins that merge. A device that sleeps stays in
    // both, so that a gauge can be set to it (#2712).
    internal static (List<DeviceBattery> List, List<DeviceBattery> Individual) WindowsBatteryViews(
        IReadOnlyList<DeviceBattery> bluetooth, IEnumerable<DeviceBattery> usb, IReadOnlyList<DeviceBattery> kept)
    {
        var current = usb.ToList();
        var list = AddKept(MergeRazerIntoBluetooth(bluetooth, current), kept);
        return (SortDevices(list), SortDevices(AddKept([.. bluetooth, .. current], kept)));
    }

#if WINDOWS
    // Called under _publishLock. Both views use the same scan, with no further device queries.
    private void PublishWindowsDevices()
        => (_devices, _individualDevices) = WindowsBatteryViews(_btDevices,
            _razerDevices.Concat(_corsairDevices).Concat(_sonixDevices).Concat(_vgnDevices).Concat(_logitechDevices).Concat(_steelSeriesDevices), _logitechKept);
#endif

#if !WINDOWS
    private static IReadOnlyList<DeviceBattery> Read()
        => SortDevices(OperatingSystem.IsMacOS() ? MacOs() : Linux());
#endif

    /// <summary>Guesses the kind of device from its name.</summary>
    public static string KindOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"buds|airpods|headphone|headset|earbud|earphone|\bwh-|\bwf-|jabra|bose|beats|sennheiser|soundcore|\bqc\d|xm\d|arctis|hyperx cloud|blackshark|barracuda|kraken|nari|kaira|opus")) return "headphones";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"mouse|mx master|mx anywhere|pebble|trackball|trackpad|\bm\d{3}\b|g\d{3} |basilisk|viper|deathadder|naga|orochi|cobra|lancehead|mamba")) return "mouse";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"keyboard|keys|\bk\d{3}\b|slim|craft|magic keyboard|blackwidow|huntsman|deathstalker|ornata|tartarus")) return "keyboard";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"controller|gamepad|xbox|dualsense|dualshock|joy-con|8bitdo")) return "controller";
        if (System.Text.RegularExpressions.Regex.IsMatch(n, @"pencil|stylus|pen\b")) return "pen";
        return "other";
    }

    internal static bool IncludeWindowsBatteryDevice(bool hasConnectedProperty, ReadOnlySpan<byte> value)
        => !hasConnectedProperty || value.Length == 0 || value[0] != 0;

    internal static string WindowsInstanceId(ReadOnlySpan<char> buffer)
    {
        var end = buffer.IndexOf('\0');
        return new string(end < 0 ? buffer : buffer[..end]);
    }

    internal sealed record BluetoothBatteryNode(string Id, bool? Connected, string? Name = null, int? Level = null);

    [GeneratedRegex(@"^(?:BTH(?:ENUM|LE)\\DEV_|BTHENUM\\[^\\]+\\[^\\]*&)([0-9A-F]{12})(?:_C[0-9A-F]{8}(?=$)|(?=\\|$))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BluetoothAddressPattern();

    internal static List<DeviceBattery> WindowsBluetoothBatteries(IEnumerable<BluetoothBatteryNode> nodes)
    {
        var devices = nodes.Select(node =>
            (Node: node, Address: BluetoothAddressPattern().Match(node.Id).Groups[1].Value)).ToList();
        // The connected node of a classic Bluetooth device may have no battery reading of its own.
        var connected = devices.Where(d => d.Node.Connected == true && d.Address.Length > 0)
            .Select(d => d.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var readings = devices.Where(d => d.Node.Level is >= 0 and <= 100
                && (d.Node.Connected != false || connected.Contains(d.Address)))
            .GroupBy(d => d.Address.Length == 0 ? d.Node.Id : d.Address, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(d => d.Node.Connected == true)
                .ThenByDescending(d => KindOf(d.Node.Name ?? "") != "other")
                .ThenByDescending(d => !string.IsNullOrWhiteSpace(d.Node.Name)).First())
            .Select(d => (Name: d.Node.Name ?? "Bluetooth device", Level: d.Node.Level!.Value, d.Address, d.Node.Id)).ToList();

        return readings.Select(d =>
        {
            // The same model can be paired more than once. Show the address suffix in that case only.
            var duplicate = readings.Count(x => string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase)) > 1;
            var name = duplicate && d.Address.Length > 0 ? $"{d.Name} ({d.Address[^4..]})" : d.Name;
            return new DeviceBattery(name, d.Level, KindOf(d.Name), null)
                .IdentifiedBy("bluetooth", (d.Address.Length > 0 ? d.Address : d.Id).ToUpperInvariant());
        }).ToList();
    }

#if WINDOWS
    // ---------------------------------------------------------------- Windows
    private static List<DeviceBattery> Windows()
    {
        var found = new List<BluetoothBatteryNode>();
        var battery = new DEVPROPKEY { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };
        var friendly = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        var connected = new DEVPROPKEY { fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), pid = 15 };
        var set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, 0x2 | 0x4); // DIGCF_PRESENT | DIGCF_ALLCLASSES
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return [];
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var buf = new byte[1024];
            var idBuf = new char[512];
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref data, idBuf, idBuf.Length, out _)) continue;
                var id = WindowsInstanceId(idBuf);
                if (!id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                var hasConnected = SetupDiGetDevicePropertyW(set, ref data, ref connected, out _, buf, (uint)buf.Length, out var connectedSize, 0);
                bool? isConnected = hasConnected && connectedSize > 0 ? IncludeWindowsBatteryDevice(true, buf.AsSpan(0, 1)) : null;
                if (!SetupDiGetDevicePropertyW(set, ref data, ref battery, out _, buf, (uint)buf.Length, out var size, 0) || size < 1)
                {
                    if (isConnected == true) found.Add(new BluetoothBatteryNode(id, true));
                    continue;
                }
                int level = buf[0];
                var name = SetupDiGetDevicePropertyW(set, ref data, ref friendly, out _, buf, (uint)buf.Length, out size, 0)
                    ? System.Text.Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0') : null;
                found.Add(new BluetoothBatteryNode(id, isConnected, name, level));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        return WindowsBluetoothBatteries(found);
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevsW(IntPtr guid, string? enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, char[] id, int size, out int required);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buffer, uint size, out uint required, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [StructLayout(LayoutKind.Sequential)] private struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct DEVPROPKEY { public Guid fmtid; public uint pid; }

#else
    // ---------------------------------------------------------------- Linux
    private static List<DeviceBattery> Linux()
    {
        var list = new List<DeviceBattery>();
        var coarse = new List<(string Address, DeviceBattery Reading)>();
        var exact = new HashSet<string>();
        foreach (var path in (Sh.Run("upower", "-e") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (path.EndsWith("DisplayDevice") || path.Contains("line_power")) continue;
            var info = Sh.Run("upower", "-i", path) ?? "";
            if (LinuxDevice(path, info) is { } device)
            {
                list.Add(IdentifyUpower(device, path, info));
                if (UpowerBluetoothAddress(info) is { } own) exact.Add(own);
            }
            else if (CoarseBluetoothAddress(info) is { } address
                && BluezBatteryLevel(Sh.Run("bluetoothctl", "info", address)) is { } level
                && LinuxDevice(path, info, level) is { } bluetooth)
                coarse.Add((address, IdentifyUpower(bluetooth, path, info)));
        }
        // UPower can list the same device a second time with a real percentage: that one is kept
        list.AddRange(WithoutExact(coarse, exact));
        return list;
    }

    /// <summary>
    /// The readings taken from BlueZ, each device once and only while UPower has no percentage for the same device. Told
    /// apart by address: two mice of one model have the same name.
    /// </summary>
    internal static IEnumerable<DeviceBattery> WithoutExact(IEnumerable<(string Address, DeviceBattery Reading)> coarse, IReadOnlySet<string> exact)
        => coarse.Where(c => !exact.Contains(c.Address)).DistinctBy(c => c.Address).Select(c => c.Reading);

    // BlueZ and UPower can take turns reporting the same mouse. Prefer its address over
    // a changing UPower object path, then a serial number or the source's own device path.
    internal static DeviceBattery IdentifyUpower(DeviceBattery reading, string path, string info)
    {
        if (UpowerBluetoothAddress(info) is { } address) return reading.IdentifiedBy("bluez", address);
        var serial = UpowerField(info, "serial");
        return reading.IdentifiedBy("upower", string.IsNullOrWhiteSpace(serial) ? path : serial);
    }

    /// <summary>The Bluetooth address in `upower -i`, from the path or the serial number; null for a device without one.</summary>
    internal static string? UpowerBluetoothAddress(string info)
        => BluetoothAddress().Match(UpowerField(info, "native-path") + " " + UpowerField(info, "serial")) is { Success: true } address
            ? address.Value.Replace('_', ':').ToUpperInvariant() : null;

    /// <summary>
    /// The address of a Bluetooth device for which UPower only knows a coarse level ("normal", "low") and says itself
    /// that its percentage should be ignored; null for any other device. BlueZ may have the real number (#1803).
    /// </summary>
    internal static string? CoarseBluetoothAddress(string info)
        => UpowerField(info, "percentage")?.Contains("should be ignored") == true ? UpowerBluetoothAddress(info) : null;

    /// <summary>The percentage in `bluetoothctl info`: "Battery Percentage: 0x32 (50)".</summary>
    internal static int? BluezBatteryLevel(string? info)
        => info is not null && BluezPercentage().Match(info) is { Success: true } match
            && int.TryParse(match.Groups[1].Value, out var level) && level <= 100 ? level : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{2}(?:[:_][0-9A-Fa-f]{2}){5}(?![0-9A-Fa-f])")]
    private static partial System.Text.RegularExpressions.Regex BluetoothAddress();

    [System.Text.RegularExpressions.GeneratedRegex(@"Battery Percentage:\s*0x[0-9A-Fa-f]+\s*\((\d{1,3})\)")]
    private static partial System.Text.RegularExpressions.Regex BluezPercentage();

    private static string? UpowerField(string info, string key)
        => info.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(key + ":"))?[(key.Length + 1)..].Trim();

    /// <summary>
    /// One device from `upower -i`. UPower names the device in its own type line (battery, mouse, keyboard, …), and
    /// that is the kind: the path prefix is not, because a Logitech mouse on a receiver is listed as
    /// battery_hidpp_battery_0. <paramref name="known"/> is the level when another source has it.
    /// </summary>
    internal static DeviceBattery? LinuxDevice(string path, string info, int? known = null)
    {
        string? Field(string key) => UpowerField(info, key);
        if (known is not { } level && !int.TryParse(Field("percentage")?.TrimEnd('%').Split(',', '.')[0], out level)) return null;
        if (Field("present") == "no") return null;
        var file = Path.GetFileName(path);
        var model = Field("model") is { Length: > 0 } m ? m : null;
        // Only a UPower too old to print a type line leaves the path to guess: a type line saying "unknown", or one
        // with no icon of its own, must not end up on the path, where battery_ means the laptop.
        var kind = UpowerType(info) is { } type ? UpowerKind(type) : PathKind(file);
        // UPower calls a peripheral's battery "battery" as well: only a device it also supplies power to is this laptop's
        // own battery, so a mouse behind a receiver never borrows the laptop's name and icon.
        if (kind == "laptop" && Field("power supply") == "no") kind = "other";
        // A type with no icon of its own still leaves the name to tell: a "bluetooth-generic" MX Keys is a keyboard.
        if (kind is null or "other") kind = KindOf(model ?? file);
        var name = kind == "laptop" ? "This laptop" : model ?? file;
        var state = Field("state");
        return new DeviceBattery(name, Math.Clamp(level, 0, 100), kind, state is null ? null : state is "charging" or "fully-charged");
    }

    /// <summary>The type line of `upower -i`: two spaces of indentation and no colon ("mouse", "battery", …).</summary>
    internal static string? UpowerType(string info) => info.Split('\n')
        .Select(l => l.TrimEnd())
        .FirstOrDefault(l => l.StartsWith("  ") && !l.StartsWith("   ") && l.Trim() is { Length: > 0 } t && !t.Contains(':'))?.Trim();

    /// <summary>UPower's own kinds as the widget's kinds; "unknown" stays null so the device's name can tell.</summary>
    internal static string? UpowerKind(string type) => type switch
    {
        // "computer" is a paired computer, not this machine's own battery: that is what "battery" means.
        "battery" => "laptop",
        "touchpad" => "mouse", // the widget has no trackpad icon, and a trackpad answers to the same tap
        "headset" or "headphones" => "headphones",
        "gaming-input" => "controller",
        "tablet" => "pen",
        "mouse" or "keyboard" or "pen" or "phone" => type, // the widget has an icon for each of these
        "unknown" => null, // UPower does not know it: the model name ("G502 … Gaming Mouse") still can
        _ => "other", // no icon of its own, but still not the laptop: LinuxDevice still asks the name
    };

    /// <summary>The kind a device path implies, for a UPower too old to print a type line.</summary>
    private static string? PathKind(string file)
        => file.StartsWith("battery_") ? "laptop" : file.StartsWith("mouse_") ? "mouse" : file.StartsWith("keyboard_") ? "keyboard"
            : file.StartsWith("headset_") || file.StartsWith("headphones_") ? "headphones" : file.StartsWith("gaming_input_") ? "controller" : null;

    // ---------------------------------------------------------------- macOS
    private static List<DeviceBattery> MacOs()
    {
        var list = new List<DeviceBattery>();
        // Magic Mouse / Keyboard / Trackpad and other HID devices that report BatteryPercent
        var io = Sh.Run("ioreg", "-r", "-l", "-k", "BatteryPercent") ?? "";
        list.AddRange(MacHidBatteries(io));
        // AirPods and other headphones: system_profiler lists their battery levels
        try
        {
            var json = Sh.RunWithTimeout(8000, "system_profiler", "SPBluetoothDataType", "-json");
            if (json is not null)
            {
                using var doc = JsonDocument.Parse(json);
                AddMacBluetoothBatteries(doc.RootElement, list);
            }
        }
        catch { }
        return list;
    }

    // ioreg may put a Bluetooth address in DeviceAddress or in the serial field. Match only
    // complete addresses: partial strings and arbitrary serials are not Bluetooth identities.
    private static string? MacAddress(string? value)
    {
        if (value is null || !Regex.IsMatch(value, @"\A[0-9A-Fa-f]{2}([:-]?)(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}\z")) return null;
        var hex = value.Replace(":", "").Replace("-", "").ToUpperInvariant();
        return hex is "000000000000" or "FFFFFFFFFFFF" ? null : hex;
    }

    // An entry without an address or serial is only identifiable while it remains registered.
    // Don't let a reused registry number after a restart inherit a saved gauge.
    private static readonly string MacRegistrySession = Guid.NewGuid().ToString("N");

    // Properties within an ioreg entry can arrive in any order, including the serial after the level.
    internal static IEnumerable<DeviceBattery> MacHidBatteries(string io)
    {
        foreach (var entry in io.Split("+-o", StringSplitOptions.RemoveEmptyEntries))
        {
            var product = Regex.Match(entry, "\"Product\" = \"([^\"]+)\"").Groups[1].Value;
            if (product.Length == 0 || !int.TryParse(Regex.Match(entry, "\"BatteryPercent\" = (\\d+)").Groups[1].Value, out var level)) continue;
            var device = new DeviceBattery(product, level, KindOf(product), null);
            var serial = Regex.Match(entry, "\"SerialNumber\" = \"([^\"]+)\"").Groups[1].Value.Trim();
            var address = Regex.Match(entry, "\"DeviceAddress\" = \"([^\"]+)\"").Groups[1].Value;
            if ((MacAddress(address) ?? MacAddress(serial)) is { } key)
                device = device.IdentifiedBy("mac-bt", key);
            else if (serial.Length > 0)
                device = device.IdentifiedBy("mac-hid", serial);
            else if (Regex.Match(entry, @"^[^\r\n]*, id (0x[0-9a-fA-F]+),") is { Success: true } registry)
                device = device.IdentifiedBy("mac-registry", MacRegistrySession + ":" + registry.Groups[1].Value);
            yield return device;
        }
    }

    internal static void AddMacBluetoothBatteries(JsonElement root, List<DeviceBattery> list)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("SPBluetoothDataType", out var sections) || sections.ValueKind != JsonValueKind.Array) return;

        foreach (var section in sections.EnumerateArray())
        {
            if (section.ValueKind != JsonValueKind.Object ||
                !section.TryGetProperty("device_connected", out var connected) || connected.ValueKind != JsonValueKind.Array) continue;

            foreach (var device in connected.EnumerateArray())
            {
                if (device.ValueKind != JsonValueKind.Object) continue;
                foreach (var prop in device.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    int? Level(string key) => prop.Value.TryGetProperty(key, out var value) &&
                        value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString()?.TrimEnd('%'), out var level) ? level : null;

                    var levels = new[] { Level("device_batteryLevelLeft"), Level("device_batteryLevelRight"), Level("device_batteryLevelMain") }.Where(x => x is not null).ToList();
                    if (levels.Count == 0) continue;
                    var kind = KindOf(prop.Name);
                    var reading = new DeviceBattery(prop.Name, levels.Min()!.Value, kind is "other" ? "headphones" : kind, null);
                    if (prop.Value.TryGetProperty("device_address", out var address) && address.ValueKind == JsonValueKind.String
                        && MacAddress(address.GetString()) is { } key) reading = reading.IdentifiedBy("mac-bt", key);
                    // Prefer the HID reading for the same address. A name alone cannot disprove
                    // a distinct address. Keep the old fallback for two anonymous reports.
                    if (!list.Any(d => reading.SourceKey != null ? d.SourceKey == reading.SourceKey : d.SourceKey == null && d.Name == reading.Name))
                        list.Add(reading);
                }
            }
        }
    }
#endif
}
