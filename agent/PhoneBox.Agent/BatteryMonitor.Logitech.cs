using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace PhoneBox.Agent;

/// <summary>
/// Logitech wireless devices on their HID++ 2.0 collection (Windows).
/// <para>
/// A Logitech mouse, keyboard or headset that speaks HID++ 2.0 answers questions about its battery on a
/// vendor HID collection (usage page 0xFF00): a short one (7-byte reports) and a long one (20-byte reports).
/// A device behind a receiver keeps its own index (1 to 6), while a device plugged in directly answers for
/// itself (index 0xFF).
/// </para>
/// <para>
/// Nothing is changed on the device: only its battery is asked for. G HUB and Options+ talk to the same
/// collection, so every request carries our own software id and only the answers to it are read.
/// </para>
/// </summary>
public sealed partial class BatteryMonitor
{
    internal const int LogitechVendorId = 0x046D;
    internal const ushort LogitechHidppUsagePage = 0xFF00;
    internal const ushort LogitechHidppShortUsage = 0x0001;
    internal const ushort LogitechHidppLongUsage = 0x0002;
    // Headsets answer elsewhere: most on a page of their own, the G535 on a consumer-control collection.
    internal const ushort LogitechHeadsetUsagePage = 0xFF43;
    internal const ushort LogitechHeadsetLongUsage = 0x0202;
    internal const ushort ConsumerUsagePage = 0x000C;
    internal const ushort ConsumerControlUsage = 0x0001;
    internal const int LogitechShortReportLength = 7;
    internal const int LogitechLongReportLength = 20;
    internal const byte LogitechShortReportId = 0x10;
    internal const byte LogitechLongReportId = 0x11;
    /// <summary>Our own software id. Every answer carries it back, so the traffic of G HUB or Options+ is not taken for ours.</summary>
    internal const byte LogitechSoftwareId = 0x07;

    // HID++ 2.0 features, named by their ids. A device is asked for the index of a feature first: 0 means it has none.
    internal const ushort LogitechFeatureDeviceName = 0x0005;
    internal const ushort LogitechFeatureBatteryStatus = 0x1000;
    internal const ushort LogitechFeatureBatteryVoltage = 0x1001;
    internal const ushort LogitechFeatureUnifiedBattery = 0x1004;
    internal const ushort LogitechFeatureAdcMeasurement = 0x1F20;

    // The root feature (index 0) is asked for the index of a feature and for the protocol version.
    internal const byte LogitechRootFeature = 0x00;
    // A function number is the high nibble of the function byte, the software id the low one.
    internal const byte LogitechFnRootGetFeature = 0x00;
    internal const byte LogitechFnRootProtocol = 0x01;
    internal const byte LogitechFnBatteryLevel = 0x00;
    internal const byte LogitechFnUnifiedBattery = 0x01;
    internal const byte LogitechFnUnifiedBatteryCapabilities = 0x00;
    internal const byte LogitechFnNameLength = 0x00;
    internal const byte LogitechFnNameChunk = 0x01;
    internal const byte LogitechFnDeviceType = 0x02;

    // The device that answers for itself, on a cable or over Bluetooth; a device behind a receiver has 1 to 6.
    internal const byte LogitechDirectIndex = 0xFF;
    internal static readonly byte[] LogitechReceiverIndices = [1, 2, 3, 4, 5, 6];

    // A device answers in a few milliseconds: this is how long one answer may take.
    internal const int LogitechReplyTimeoutMs = 300;
    // Overall budget for one scan of every Logitech device.
    internal const long LogitechTotalBudgetMs = 3000;
    // How often the devices behind a receiver are looked for again, in case another one was paired.
    internal const long LogitechReprobeMs = 60_000;
    // The name of a device comes in chunks of this many bytes.
    private const int LogitechNameChunkLength = 16;

    private static readonly ConcurrentDictionary<string, LogitechInterfaceState> LogitechInterfaces =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What one Logitech device told us, kept between two reads.</summary>
    internal sealed class LogitechInterfaceState
    {
        /// <summary>The device indices that answered.</summary>
        public List<byte> Indices { get; } = [];
        /// <summary>When the device indices were looked for the last time (null: never).</summary>
        public long? ProbedAt { get; set; }
        /// <summary>How far the last sweep got, so that one the budget cut short is finished later.</summary>
        public int SweptTo { get; set; }
        /// <summary>Whether the last sweep visited every slot.</summary>
        public bool SweepComplete { get; set; }
        /// <summary>The devices the sweep in progress found, in the passes it took so far.</summary>
        public List<byte> SweepFound { get; } = [];
        /// <summary>What each device index told about its features and its name, kept between the 20-second reads.</summary>
        public Dictionary<byte, LogitechDeviceCache> Devices { get; } = [];

        /// <summary>A new sweep starts: the answers of the last one are forgotten.</summary>
        public void BeginSweep()
        {
            SweepFound.Clear();
            SweptTo = 0;
        }

        /// <summary>A device answered in this pass of the sweep.</summary>
        public void Found(byte index)
        {
            if (!SweepFound.Contains(index)) SweepFound.Add(index);
        }

        /// <summary>
        /// The sweep is done: the devices that answered, in this pass and the earlier ones, are the ones from now on.
        /// </summary>
        public void EndSweep(long now)
        {
            Indices.Clear();
            Indices.AddRange(SweepFound);
            SweepFound.Clear();
            ProbedAt = now;
            SweptTo = 0;
            SweepComplete = true;
            foreach (var gone in Devices.Keys.Where(k => !Indices.Contains(k)).ToList()) Devices.Remove(gone);
        }
    }

    /// <summary>
    /// What one device on a collection told about itself: the feature indexes and its name and kind, kept so that the
    /// 20-second read does not ask for them again. The battery status itself is asked every time.
    /// </summary>
    internal sealed class LogitechDeviceCache
    {
        /// <summary>Feature id to its index; 0 means the device says it has no such feature.</summary>
        public Dictionary<ushort, byte> Features { get; } = [];
        public bool LooksKnown { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }

        /// <summary>The feature's index from the cache, or asked for once. A device that does not answer is not cached.</summary>
        public byte? Feature(ushort featureId, LogitechCall call, byte deviceIndex)
        {
            if (Features.TryGetValue(featureId, out var known)) return known;
            var payload = call(LogitechRootFeature, LogitechFnRootGetFeature, [(byte)(featureId >> 8), (byte)(featureId & 0xFF)]);
            if (payload is null || payload.Length == 0) return null; // no answer: ask again later
            Features[featureId] = payload[0];
            return payload[0];
        }
    }

    /// <summary>One HID++ question and its answer: the feature, the function, the parameters and the payload.</summary>
    internal delegate byte[]? LogitechCall(byte feature, byte function, byte[]? parameters);

    /// <summary>Builds a HID++ 2.0 request. It is the only kind of frame ever sent.</summary>
    internal static byte[] BuildLogitechRequest(int length, byte deviceIndex, byte feature, byte function, byte[]? parameters)
    {
        var buf = new byte[length];
        buf[0] = length >= LogitechLongReportLength ? LogitechLongReportId : LogitechShortReportId;
        buf[1] = deviceIndex;
        buf[2] = feature;
        buf[3] = (byte)((function << 4) | LogitechSoftwareId);
        if (parameters is not null) Array.Copy(parameters, 0, buf, 4, Math.Min(parameters.Length, length - 4));
        return buf;
    }

    /// <summary>
    /// The answer to a request, or null for anything else. Windows hands every open handle all input reports, so
    /// the notifications of G HUB and of the device itself arrive here too; only the answer to our own request
    /// (its software id) is taken.
    /// </summary>
    internal static byte[]? ParseLogitechReply(ReadOnlySpan<byte> report, byte deviceIndex, byte feature, byte function)
    {
        if (report.Length < 6) return null;
        if (report[0] != LogitechLongReportId && report[0] != LogitechShortReportId) return null;
        if (report[1] != deviceIndex) return null;
        if (report[2] != feature) return null;
        if (report[3] != (byte)((function << 4) | LogitechSoftwareId)) return null;
        return report[4..].ToArray();
    }

    /// <summary>
    /// The index of a feature on a device: 0 when the device has none, null when it did not answer at all. The root
    /// feature is asked for it: the answer's first byte is the index, and 0 means the feature is not there.
    /// </summary>
    internal static byte? LogitechFeatureIndex(LogitechCall call, byte deviceIndex, ushort featureId)
    {
        var payload = call(LogitechRootFeature, LogitechFnRootGetFeature, [(byte)(featureId >> 8), (byte)(featureId & 0xFF)]);
        if (payload is null || payload.Length == 0) return null;
        return payload[0];
    }

    /// <summary>
    /// The level of a battery that is reported as a percentage, with its charging state. When the device reports a
    /// state of charge (<paramref name="stateOfCharge"/> from getCapabilities), a 0 is an empty battery and keeps its
    /// 0 %; the level code is only a fallback for a device that does not report a percentage.
    /// </summary>
    internal static (int Level, bool Charging)? ParseLogitechUnifiedBattery(ReadOnlySpan<byte> payload, bool stateOfCharge = false)
    {
        if (payload.Length < 3) return null;
        int percent = payload[0];
        if (percent is < 0 or > 100) return null;
        // 1 recharging, 2 almost full, 3 full, 4 slow recharge: the device is on power. 0 is discharging.
        var charging = payload[2] is >= 1 and <= 4;
        if (percent == 0 && !stateOfCharge)
        {
            // No percentage reported: the level code says how much is left, as Solaar reads it: 8 full, 4 good, 2 low
            // and 1 critical. Any other code is an empty battery, which keeps its 0 %.
            percent = payload[1] switch
            {
                8 => 90,
                4 => 50,
                2 => 20,
                1 => 5,
                _ => 0,
            };
        }
        return (percent, charging);
    }

    /// <summary>The level of a battery that is reported as a voltage, with its charging state.</summary>
    internal static (int Level, bool Charging)? ParseLogitechVoltage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3) return null;
        var millivolts = (payload[0] << 8) | payload[1];
        if (millivolts is < 2500 or > 5000) return null;
        // The high bit of the flags says that the device is charging.
        return (LogitechBatteryPercent(millivolts), (payload[2] & 0x80) != 0);
    }

    /// <summary>
    /// The level of a headset's battery, reported as a measured voltage and a state: 1 in use, 3 charging, 7 full.
    /// Any other state (the headset is off or out of reach) has no reading.
    /// </summary>
    internal static (int Level, bool Charging)? ParseLogitechAdcMeasurement(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3) return null;
        var millivolts = (payload[0] << 8) | payload[1];
        if (millivolts is < 2500 or > 5000) return null;
        return payload[2] switch
        {
            0x01 => (LogitechBatteryPercent(millivolts), false),
            0x03 => (LogitechBatteryPercent(millivolts), true),
            0x07 => (100, true),
            _ => null,
        };
    }

    /// <summary>
    /// Whether HID++ requests go to this collection. The consumer-control one only counts with reports of exactly the
    /// long length both ways: on other devices it holds the media keys and takes no requests.
    /// </summary>
    internal static bool IsLogitechHidppCollection(ushort usagePage, ushort usage, int outputLength, int inputLength)
        => outputLength > 0 && inputLength > 0 && (usagePage, usage) switch
        {
            (LogitechHidppUsagePage, LogitechHidppShortUsage or LogitechHidppLongUsage) => true,
            (LogitechHeadsetUsagePage, LogitechHeadsetLongUsage) => true,
            (ConsumerUsagePage, ConsumerControlUsage) => outputLength == LogitechLongReportLength && inputLength == LogitechLongReportLength,
            _ => false,
        };

    /// <summary>
    /// The indices to ask on a collection. A receiver holds other devices, which answer on their own index; a device
    /// on a cable answers for itself, and so does a headset, also through its own receiver.
    /// </summary>
    internal static byte[] LogitechIndices(ushort usagePage, string product)
        => usagePage == LogitechHidppUsagePage && product.Contains("Receiver", StringComparison.OrdinalIgnoreCase)
            ? LogitechReceiverIndices
            : [LogitechDirectIndex];

    /// <summary>The level of a battery that is reported as a level and a status.</summary>
    internal static (int Level, bool Charging)? ParseLogitechBatteryStatus(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3) return null;
        var level = payload[0];
        if (level > 100) return null;
        var status = payload[2];
        // A full battery is reported as 0 with the status "full".
        if (level == 0 && status == 3) return (100, true);
        // A level of 0 with another status means the device does not say how much is left: nothing is shown.
        if (level == 0) return null;
        return (level, status is >= 1 and <= 4);
    }

    /// <summary>
    /// The level of a battery that is only reported as a voltage, as a percentage of a Li-ion cell. The curve is
    /// the one Solaar and the other open-source readers use for mice and keyboards.
    /// </summary>
    internal static int LogitechBatteryPercent(int millivolts)
    {
        int[] volts = [4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500];
        int[] percents = [100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 5, 2, 0];
        if (millivolts >= volts[0]) return percents[0];
        if (millivolts <= volts[^1]) return percents[^1];
        for (var i = 0; i + 1 < volts.Length; i++)
        {
            if (millivolts > volts[i] || millivolts < volts[i + 1]) continue;
            var percent = percents[i + 1]
                + (percents[i] - percents[i + 1]) * (millivolts - volts[i + 1]) / (double)(volts[i] - volts[i + 1]);
            return (int)Math.Round(percent);
        }
        return 0;
    }

    /// <summary>The kind of a device, from the type it reports. A keyboard and a numpad are one, a touchpad and a trackball are a mouse.</summary>
    internal static string? LogitechKind(byte deviceType) => deviceType switch
    {
        0x00 => "keyboard",
        0x02 => "keyboard",
        0x03 => "mouse",
        0x04 => "mouse",
        0x05 => "mouse",
        0x08 => "headphones",
        0x0B or 0x0C => "controller",
        _ => null,
    };

    /// <summary>
    /// The name of a device, as it is shown on the phone: the marketing name without the words that only say what
    /// it is ("G502 LIGHTSPEED Wireless Gaming Mouse" becomes "G502 LIGHTSPEED"), and with the brand in front of it.
    /// </summary>
    internal static string? LogitechDeviceName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var name = raw.Trim();
        foreach (var suffix in new[]
                 {
                     " Wireless Gaming Mouse", " Gaming Mouse", " Wireless Mouse", " Mouse",
                     " Gaming Keyboard", " Wireless Keyboard", " Keyboard",
                     " Wireless Gaming Headset", " Gaming Headset", " Wireless Headset", " Headset",
                 })
        {
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            name = name[..^suffix.Length].Trim();
            break;
        }
        if (name.Length == 0) return null;
        return name.Contains("Logitech", StringComparison.OrdinalIgnoreCase) ? name : "Logitech " + name;
    }

    /// <summary>The name and the kind of a device, from the features it has.</summary>
    internal static (string? Name, string? Kind) LogitechNameAndKind(LogitechCall call, byte deviceIndex)
        => LogitechFeatureIndex(call, deviceIndex, LogitechFeatureDeviceName) is { } feature && feature > 0
            ? LogitechNameAndKind(call, deviceIndex, feature)
            : (null, null);

    /// <summary>The name and the kind of a device, with the index of its name feature already known.</summary>
    internal static (string? Name, string? Kind) LogitechNameAndKind(LogitechCall call, byte deviceIndex, byte feature)
    {
        string? name = null;
        if (call(feature, LogitechFnNameLength, null) is { Length: > 0 } length)
        {
            var text = new StringBuilder();
            for (var offset = 0; offset < length[0]; offset += LogitechNameChunkLength)
            {
                if (call(feature, LogitechFnNameChunk, [(byte)offset]) is not { } chunk) break;
                foreach (var character in chunk)
                {
                    if (character == 0) continue;
                    if (text.Length >= length[0]) break;
                    text.Append((char)character);
                }
            }
            name = LogitechDeviceName(text.ToString());
        }
        var kind = call(feature, LogitechFnDeviceType, null) is { Length: > 0 } type ? LogitechKind(type[0]) : null;
        return (name, kind);
    }

    /// <summary>
    /// The battery of one device, or null when it has none. The device is asked for the battery feature it has:
    /// the unified one (a percentage), the voltage (a voltage), the plain status or a headset's measured voltage.
    /// </summary>
    internal static DeviceBattery? QueryLogitechDevice(byte deviceIndex, LogitechCall call, LogitechDeviceCache? cache = null)
    {
        byte? Feature(ushort featureId) => cache is null
            ? LogitechFeatureIndex(call, deviceIndex, featureId)
            : cache.Feature(featureId, call, deviceIndex);

        int? level = null;
        bool? charging = null;
        // A device that does not answer is asleep or out of reach: it is asked nothing else, so that a late answer
        // cannot be taken for the answer to the next question.
        var unified = Feature(LogitechFeatureUnifiedBattery);
        if (unified is null) return null;
        if (unified > 0
            // 0x1004 getCapabilities: [supported level mask, flags]; flags bit 0x02 = state of charge (%)
            && call(unified.Value, LogitechFnUnifiedBatteryCapabilities, null) is { Length: >= 2 } capabilities
            && call(unified.Value, LogitechFnUnifiedBattery, null) is { } unifiedAnswer
            && ParseLogitechUnifiedBattery(unifiedAnswer, (capabilities[1] & 0x02) != 0) is { } unifiedReading)
        {
            level = unifiedReading.Level;
            charging = unifiedReading.Charging;
        }
        if (level is null)
        {
            var voltage = Feature(LogitechFeatureBatteryVoltage);
            if (voltage is null) return null;
            if (voltage > 0
                && call(voltage.Value, LogitechFnBatteryLevel, null) is { } voltageAnswer
                && ParseLogitechVoltage(voltageAnswer) is { } voltageReading)
            {
                level = voltageReading.Level;
                charging = voltageReading.Charging;
            }
        }
        if (level is null)
        {
            var status = Feature(LogitechFeatureBatteryStatus);
            if (status is null) return null;
            if (status > 0
                && call(status.Value, LogitechFnBatteryLevel, null) is { } statusAnswer
                && ParseLogitechBatteryStatus(statusAnswer) is { } statusReading)
            {
                level = statusReading.Level;
                charging = statusReading.Charging;
            }
        }
        if (level is null)
        {
            var adc = Feature(LogitechFeatureAdcMeasurement);
            if (adc is null) return null;
            if (adc > 0
                && call(adc.Value, LogitechFnBatteryLevel, null) is { } adcAnswer
                && ParseLogitechAdcMeasurement(adcAnswer) is { } adcReading)
            {
                level = adcReading.Level;
                charging = adcReading.Charging;
            }
        }
        if (level is null) return null;

        string? name, kind;
        if (cache is { LooksKnown: true })
        {
            name = cache.Name;
            kind = cache.Kind;
        }
        else
        {
            var nameFeature = Feature(LogitechFeatureDeviceName);
            if (nameFeature is null) return null;
            (name, kind) = nameFeature > 0 ? LogitechNameAndKind(call, deviceIndex, nameFeature.Value) : (null, null);
            // a device that has no name feature, or that answered its name, is remembered; a silent one is asked again
            if (cache is not null && (nameFeature == 0 || name is not null))
            {
                cache.LooksKnown = true;
                cache.Name = name;
                cache.Kind = kind;
            }
        }
        return new DeviceBattery(name ?? LogitechUnnamed, level.Value, kind ?? KindOf(name ?? ""), charging);
    }

    // A receiver slot alone cannot identify a device. Keep unnamed receivers in the
    // list and bind named ones to the model and kind before any display-only numbering.
    internal static DeviceBattery IdentifyLogitech(DeviceBattery device, string path, byte index) =>
        index != LogitechDirectIndex && device.Name == LogitechUnnamed
            ? device
            : device.IdentifiedBy("logitech", $"{path}:{index}:{device.Kind}:{device.Name}");

    /// <summary>
    /// Tells two devices of the same model apart: the same Logitech device on two receivers has the same name, and
    /// the merge that follows would keep only one of them.
    /// </summary>
    internal static void DisambiguateLogitechNames(List<DeviceBattery> readings)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < readings.Count; i++)
        {
            var name = readings[i].Name;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!seen.TryGetValue(name, out var count))
            {
                seen[name] = 1;
                continue;
            }
            count++;
            seen[name] = count;
            readings[i] = readings[i] with { Name = $"{name} ({count})" };
        }
    }

    /// <summary>
    /// Whether a scan must stop, because the setting was turned off while it ran: reading the devices sends requests
    /// over USB, and a setting that is off asks for none.
    /// </summary>
    internal static bool LogitechStopped(Func<bool>? stillEnabled) => stillEnabled?.Invoke() == false;

    /// <summary>What a device is called until it has answered its name.</summary>
    internal const string LogitechUnnamed = "Logitech wireless device";

    [GeneratedRegex(@"\s\(\d+\)$")]
    private static partial Regex LogitechTwinName();

    /// <summary>How long the last reading of a Logitech device stays on the widget after the device stops answering.</summary>
    internal const long LogitechKeepMs = 10 * 60_000;

    /// <summary>The same while its receiver is still plugged in: a mouse on the desk sleeps for hours, and it is still there (#2712).</summary>
    internal const long LogitechKeepPluggedMs = 12 * 60 * 60_000;

    /// <summary>Whether the receiver a reading came through is still plugged in.</summary>
    internal static bool LogitechPlugged(DeviceBattery device, IEnumerable<string> paths) =>
        device.SourceKey is { } key && paths.Any(path => key.StartsWith($"logitech:{path}:", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A keyboard or mouse that is asleep or busy does not answer one scan, but its battery does not change in a few
    /// minutes: the last reading stays until <see cref="LogitechKeepMs"/> has passed (<see cref="LogitechKeepPluggedMs"/>
    /// while <paramref name="plugged"/> says its receiver is there), so that the widget does not lose the device on every
    /// missed answer. Readings are kept by name, and two devices of one model are told apart by
    /// a "(2)" suffix that follows the scan order, not the device: those readings are not kept, so that a twin never
    /// shows a reading that belongs to the other. Nor is one that has not said its name yet: it would stay next to itself
    /// once it does. shortcut: the second of two identical devices is not kept while silent; upgrade by keying readings
    /// on receiver path and index.
    /// </summary>
    /// <returns>The kept readings of the devices that did not answer this scan (<paramref name="fresh"/>).</returns>
    internal static List<DeviceBattery> LogitechKeepRecent(IReadOnlyList<DeviceBattery> fresh,
        Dictionary<string, (DeviceBattery Reading, long At)> seen, long now, Func<DeviceBattery, bool>? plugged = null)
    {
        foreach (var device in fresh)
            if (device.Name != LogitechUnnamed && !LogitechTwinName().IsMatch(device.Name)) seen[device.Name] = (device, now);
        foreach (var name in seen.Where(s => now - s.Value.At > (plugged?.Invoke(s.Value.Reading) == true ? LogitechKeepPluggedMs : LogitechKeepMs)).Select(s => s.Key).ToList()) seen.Remove(name);
        var answered = fresh.Select(d => d.Name).ToHashSet();
        return seen.Values.Select(s => s.Reading).Where(d => !answered.Contains(d.Name)).ToList();
    }

    /// <summary>Adds the kept readings last, and only for a device no source has now: one that Bluetooth reports is newer.</summary>
    internal static List<DeviceBattery> AddKept(List<DeviceBattery> current, IEnumerable<DeviceBattery> kept) =>
        [.. current, .. kept.Where(k => !current.Any(d => string.Equals(d.Name, k.Name, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>What a ping of a device index came to: an answer, silence, or the scan budget cutting the wait short.</summary>
    internal enum LogitechPingOutcome { Answer, Silent, Cut }

    /// <summary>
    /// Walks the receiver's indices from <paramref name="from"/> and returns where it stopped. A slot whose ping the
    /// shared deadline cut short stays for the next scan: its position is returned, not the next one.
    /// </summary>
    internal static int LogitechSweep(LogitechInterfaceState state, byte[] indices, int from, Func<byte, LogitechPingOutcome> ping, Func<bool> exhausted)
    {
        var swept = from;
        for (; swept < indices.Length; swept++)
        {
            if (exhausted()) break;
            var outcome = ping(indices[swept]);
            if (outcome == LogitechPingOutcome.Cut) break;
            if (outcome == LogitechPingOutcome.Answer) state.Found(indices[swept]);
        }
        return swept;
    }

#if WINDOWS
    private static (List<DeviceBattery> Devices, string? Error) WindowsLogitech(Func<bool>? stillEnabled = null)
    {
        var readings = new List<DeviceBattery>();
        var deadline = Environment.TickCount64 + LogitechTotalBudgetMs;
        string? lastError = null;

        try
        {
            var guid = HidInterfaceGuid;
            var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x02 | 0x10); // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return ([], null);

            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var complete = true; // the whole list was walked: a path it does not hold is really gone
            try
            {
                var collections = new List<(string Path, uint DevInst, HIDP_CAPS Caps)>();
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; ; i++)
                {
                    if (Environment.TickCount64 >= deadline) { complete = false; break; }
                    // the setting can be turned off while the scan runs: no more requests then
                    if (LogitechStopped(stillEnabled)) { complete = false; break; }
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifData))
                    {
                        if (Marshal.GetLastWin32Error() != 259) { lastError ??= "the HID devices could not be listed"; complete = false; }
                        break;
                    }
                    SetupDiGetDeviceInterfaceDetailW(set, ref ifData, IntPtr.Zero, 0, out var req, IntPtr.Zero);
                    if (req == 0) continue;

                    var mem = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifData, mem, req, out _, ref devData)) continue;
                        var path = Marshal.PtrToStringUni(IntPtr.Add(mem, 4));
                        if (string.IsNullOrEmpty(path) || !path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase)) continue;
                        // a path that was listed keeps its state even when it cannot be opened now: a handle that
                        // failed is not an unplug
                        present.Add(path);

                        using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (handle.IsInvalid) continue;
                        var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                        if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != LogitechVendorId) continue;
                        if (!TryGetHidCaps(handle, out var caps)) continue;
                        if (!IsLogitechHidppCollection(caps.UsagePage, caps.Usage, caps.OutputReportByteLength, caps.InputReportByteLength)) continue;
                        collections.Add((path, devData.DevInst, caps));
                        present.Add(path);
                    }
                    catch (Exception ex) { lastError ??= ex.Message; }
                    finally { Marshal.FreeHGlobal(mem); }
                }

                // One device exposes several collections (a short and a long one): it is asked once, on the
                // collection its answers come in.
                foreach (var group in collections.GroupBy(c => GetPhysicalDeviceId(c.Path, c.DevInst)))
                {
                    if (Environment.TickCount64 >= deadline) break;
                    if (LogitechStopped(stillEnabled)) break;
                    var collection = group.OrderBy(c => c.Caps.UsagePage == ConsumerUsagePage)
                        .ThenByDescending(c => c.Caps.OutputReportByteLength)
                        .ThenBy(c => c.Caps.UsagePage != LogitechHidppUsagePage).First();
                    if (ReadLogitechDevice(collection.Path, collection.Caps, deadline, stillEnabled) is { } found) readings.AddRange(found);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            // A receiver that was unplugged starts over: its devices are looked for again. Only a scan that walked
            // the whole list can say that a path is gone; one the budget (or the setting) cut short, or a path that
            // was listed but could not be opened, keeps its state.
            if (complete)
                foreach (var gone in LogitechInterfaces.Keys.Where(k => !present.Contains(k)).ToArray())
                    LogitechInterfaces.TryRemove(gone, out _);
        }
        catch (Exception ex) { lastError ??= ex.Message; }

        // Two devices of the same model have the same name: they are told apart, so that the merge below keeps
        // both of them.
        DisambiguateLogitechNames(readings);
        return (MergeRazerIntoBluetooth([], readings), lastError);
    }

    /// <summary>The batteries of the devices on one Logitech collection, or null when it is not one to ask.</summary>
    private static List<DeviceBattery>? ReadLogitechDevice(string path, HIDP_CAPS caps, long deadline, Func<bool>? stillEnabled)
    {
        using var infoHandle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (infoHandle.IsInvalid) return null;
        var product = ReadHidProductString(infoHandle);
        var indices = LogitechIndices(caps.UsagePage, product);

        // GENERIC_READ | GENERIC_WRITE, shared so that G HUB keeps its own handle, overlapped so every call can time out.
        using var handle = CreateFileW(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var state = LogitechInterfaces.GetOrAdd(path, _ => new LogitechInterfaceState());
        var found = new List<DeviceBattery>();
        var now = Environment.TickCount64;

        // The devices behind a receiver are looked for again now and then: another one may have been paired. A
        // sweep the budget cut short is not a finished one: it keeps the devices it found and goes on at the next
        // read, so that a device in a late slot is found as well.
        if (state.ProbedAt is not { } probed || now - probed >= LogitechReprobeMs || !state.SweepComplete)
        {
            // A sweep that is done starts over: the devices it found the last time are looked for again.
            if (state.SweepComplete) state.BeginSweep();
            var swept = LogitechSweep(state, indices, state.SweptTo, index =>
            {
                var answer = LogitechPing(handle, caps, index, deadline, out var cut);
                return cut ? LogitechPingOutcome.Cut : answer is not null ? LogitechPingOutcome.Answer : LogitechPingOutcome.Silent;
            }, () => Environment.TickCount64 >= deadline || LogitechStopped(stillEnabled));
            state.SweptTo = swept;
            if (swept >= indices.Length)
            {
                // The sweep is done: the devices that answered, in this pass and the earlier ones of this sweep,
                // are the ones from now on.
                state.EndSweep(now);
            }
            else
            {
                // The budget ran out in the middle of it: the devices found so far stay, and the sweep goes on at
                // the next read.
                foreach (var index in state.SweepFound) if (!state.Indices.Contains(index)) state.Indices.Add(index);
                state.SweepComplete = false;
            }
        }

        foreach (var index in state.Indices)
        {
            if (Environment.TickCount64 >= deadline) break;
            if (LogitechStopped(stillEnabled)) break;
            // The setting is checked before every question, not only before the device: a setting that is turned off
            // while the device is being asked stops it there, and no later question is asked.
            var cache = state.Devices.TryGetValue(index, out var known) ? known : state.Devices[index] = new LogitechDeviceCache();
            if (QueryLogitechDevice(index, (feature, function, parameters) =>
                    LogitechStopped(stillEnabled) || Environment.TickCount64 >= deadline ? null : LogitechAsk(handle, caps, index, feature, function, parameters, deadline, out _), cache) is { } device)
                found.Add(IdentifyLogitech(device, path, index));
        }
        return found;
    }

    /// <summary>The name of a device, as Windows knows it.</summary>
    private static string ReadHidProductString(SafeFileHandle handle)
    {
        var sb = new StringBuilder(256);
        return HidD_GetProductString(handle, sb, (uint)(sb.Capacity * 2)) ? sb.ToString().Trim() : "";
    }

    /// <summary>
    /// Whether a device answers at all on an index. The root feature is asked for the protocol version: a device
    /// that speaks HID++ 2.0 answers with a number. <paramref name="cut"/> is true when the scan deadline ended the
    /// wait: then the slot is not known to be empty and must be asked again by the next scan.
    /// </summary>
    private static byte[]? LogitechPing(SafeFileHandle handle, HIDP_CAPS caps, byte deviceIndex, long deadline, out bool cut)
    {
        var answer = LogitechAsk(handle, caps, deviceIndex, LogitechRootFeature, LogitechFnRootProtocol, null, deadline, out cut);
        return answer is { Length: > 0 } && answer[0] >= 2 ? answer : null;
    }

    /// <summary>
    /// One HID++ question, and the answer to it (null when the device says nothing). <paramref name="cut"/> is true
    /// when the shared scan deadline, not the device's silence, ended the wait.
    /// </summary>
    private static byte[]? LogitechAsk(SafeFileHandle handle, HIDP_CAPS caps, byte deviceIndex, byte feature, byte function, byte[]? parameters, long deadline, out bool cut)
    {
        cut = false;
        // Drop what is already queued, so that an earlier answer is not taken for this one.
        HidD_FlushQueue(handle);

        var request = BuildLogitechRequest(caps.OutputReportByteLength, deviceIndex, feature, function, parameters);
        // the shared scan budget bounds the write and the wait, not only the loop that makes the questions
        var writeMs = (int)Math.Clamp(deadline - Environment.TickCount64, 1, 200);
        if (!WritePaOverlapped(handle, request, writeMs))
        {
            cut = Environment.TickCount64 >= deadline;
            return null;
        }

        var started = Environment.TickCount64;
        var bounded = deadline <= started + LogitechReplyTimeoutMs; // the scan budget, not this question's timeout, is the limit
        var replyDeadline = bounded ? deadline : started + LogitechReplyTimeoutMs;
        while (Environment.TickCount64 < replyDeadline)
        {
            var wait = (int)Math.Max(1, Math.Min(150, replyDeadline - Environment.TickCount64));
            var (report, fatal) = ReadPaOverlapped(handle, caps.InputReportByteLength, wait);
            if (fatal) return null;
            if (report is null) continue;
            if (ParseLogitechReply(report, deviceIndex, feature, function) is { } payload) return payload;
        }
        cut = bounded && Environment.TickCount64 >= deadline;
        // The device may answer late: the answer is dropped, so that it cannot answer the next question.
        HidD_FlushQueue(handle);
        if (Environment.TickCount64 < deadline) Thread.Sleep(40);
        HidD_FlushQueue(handle);
        return null;
    }
#endif
}
