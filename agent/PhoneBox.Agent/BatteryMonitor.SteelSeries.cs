using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// SteelSeries wireless devices, read from SteelSeries GG's own local API while GG runs (#1521). GG writes the ports it
/// listens on to coreProps.json. The API is not documented: the calls and fields are those a user recorded with an
/// Aerox 3 Wireless. Only GET requests, only to a loopback address, and nothing of an answer but the devices' name,
/// type and battery is kept.
/// </summary>
public sealed partial class BatteryMonitor
{
    private const int SteelSeriesMaxDevices = 16;
    private const int SteelSeriesMaxCoreProps = 64 * 1024;

    internal static string SteelSeriesCoreProps => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "SteelSeries Engine 3", "coreProps.json");

    /// <summary>SteelSeries GG is asked only when Settings says so.</summary>
    internal bool SteelSeriesEnabled => config?.Get().Batteries.SteelSeries == true;

    /// <param name="Engine">Lists the devices and answers for each (encryptedAddress).</param>
    /// <param name="Gg">Knows the active loadout (ggEncryptedAddress).</param>
    internal sealed record SteelSeriesPorts(IPEndPoint Engine, IPEndPoint Gg);

    internal sealed record SteelSeriesDevice(string Name, string FullName, string Kind);

    // the name goes into an address: GG's own are like "aerox_3_wireless"
    [GeneratedRegex(@"\A[A-Za-z0-9_.-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SteelSeriesName();

    internal static HttpClient NewSteelSeriesClient(HttpMessageHandler handler) =>
        new(handler) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    /// <summary>The devices with a battery that GG knows right now. Empty when GG is not installed; throws when it doesn't answer.</summary>
    internal static async Task<List<DeviceBattery>> ReadSteelSeries(string coreProps, HttpClient http, Func<bool> enabled, CancellationToken ct)
    {
        var list = new List<DeviceBattery>();
        if (!enabled() || new FileInfo(coreProps) is not { Exists: true, Length: <= SteelSeriesMaxCoreProps }) return list;
        if (ParseSteelSeriesPorts(await File.ReadAllTextAsync(coreProps, ct)) is not { } ports) return list;

        var devices = ParseSteelSeriesDevices(await Get($"https://{ports.Engine}/devices"));
        if (devices.Count == 0 || !enabled()) return list;
        if (ParseSteelSeriesLoadout(await Get($"https://{ports.Gg}/v1/loadouts/active")) is not { } loadout) return list;

        foreach (var device in devices)
        {
            if (!enabled()) return [];
            try
            {
                var answer = await Get($"https://{ports.Engine}/v2/device/config/loadout?device={device.Name}&loadoutId={Uri.EscapeDataString(loadout)}");
                if (ParseSteelSeriesBattery(answer) is { } battery)
                    list.Add(new DeviceBattery(device.FullName, battery.Level, device.Kind, battery.Charging).IdentifiedBy("steelseries", device.Name));
            }
            // one device without an answer doesn't take the others with it
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException) { }
        }
        return list;

        async Task<JsonElement> Get(string url)
        {
            using var response = await http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return doc.RootElement.Clone();
        }
    }

    /// <summary>Null unless both addresses are a numeric loopback address with a port: nothing else is ever asked.</summary>
    internal static SteelSeriesPorts? ParseSteelSeriesPorts(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Port("encryptedAddress") is { } engine && Port("ggEncryptedAddress") is { } gg ? new(engine, gg) : null;

            IPEndPoint? Port(string key) => Text(doc.RootElement, key) is { } text && IPEndPoint.TryParse(text, out var end)
                && IPAddress.IsLoopback(end.Address) && end.Port > 0 ? end : null;
        }
        catch (JsonException) { return null; } // GG is writing it just now
    }

    /// <summary>The connected devices that say they have a battery.</summary>
    internal static List<SteelSeriesDevice> ParseSteelSeriesDevices(JsonElement root)
    {
        var found = new List<SteelSeriesDevice>();
        // recorded as a list under "devices"; the bare list is taken as well
        if ((Member(root, "devices") ?? root) is not { ValueKind: JsonValueKind.Array } devices) return found;
        foreach (var d in devices.EnumerateArray())
        {
            if (found.Count == SteelSeriesMaxDevices) break;
            var connected = Member(d, "connected") is { } c && (c.ValueKind == JsonValueKind.True || c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) && n == 1);
            if (!connected || Text(d, "name") is not { } name || !SteelSeriesName().IsMatch(name) || found.Any(f => f.Name == name)) continue;
            if (Member(d, "genericDevicePropertiesStatus") is not { ValueKind: JsonValueKind.Array } has
                || !has.EnumerateArray().Any(p => p.ValueKind == JsonValueKind.String && p.GetString() == "batteryLevels")) continue;
            var full = Text(d, "full_name")?.Trim() is { Length: > 0 and <= 100 } text ? text : name.Replace('_', ' ');
            var kind = Text(d, "deviceTypeName")?.ToLowerInvariant() switch
            {
                "mouse" => "mouse",
                "keyboard" => "keyboard",
                "headset" or "headphones" => "headphones",
                _ => KindOf(full),
            };
            found.Add(new(name, full, kind));
        }
        return found;
    }

    internal static string? ParseSteelSeriesLoadout(JsonElement root) => Member(root, "activeLoadout") is { } active && Member(active, "id") is { } id
        ? id.ValueKind switch
        {
            JsonValueKind.String when id.GetString() is { Length: > 0 and <= 200 } text => text,
            JsonValueKind.Number => id.GetRawText(),
            _ => null,
        }
        : null;

    /// <summary>Null while GG doesn't know the level, as for a mouse that sleeps or is switched off.</summary>
    internal static (int Level, bool? Charging)? ParseSteelSeriesBattery(JsonElement root)
    {
        if (Member(root, "loadoutConfiguration") is not { } loadout || Member(loadout, "statuses") is not { } statuses
            || Member(statuses, "batteryLevels") is not { } battery || Member(battery, "statusKnown") is not { ValueKind: JsonValueKind.True }
            || Member(battery, "percent") is not { ValueKind: JsonValueKind.Number } percent
            || !percent.TryGetDouble(out var level) || level is < 0 or > 100) return null;
        bool? charging = Member(battery, "charging")?.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
        return ((int)Math.Round(level), charging);
    }

    private static JsonElement? Member(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var value) ? value : null;

    private static string? Text(JsonElement e, string key) => Member(e, key) is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
}
