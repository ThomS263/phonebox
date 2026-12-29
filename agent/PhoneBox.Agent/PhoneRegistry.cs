using System.Collections.Concurrent;

namespace PhoneBox.Agent;

public sealed record PhoneViewport(int Width, int Height);
/// <param name="Engine">The WebView's Chromium milestone from its user agent, when the phone app sends it (#1255).</param>
/// <param name="AppVersion">The phone app's own version (its X-PhoneBox-App), kept for each phone (#951).</param>
public sealed record PhoneSeen(string Id, string Model, long LastSeen, string Via, string? WebView = null, PhoneViewport? Viewport = null, int? Engine = null, string? AppVersion = null);

/// <summary>
/// The phones that talk to this agent (they send X-PhoneBox-Device / X-PhoneBox-Model), so the settings can give each
/// one its own pages. Remembered while the agent runs.
/// </summary>
public static class PhoneRegistry
{
    internal static BridgeBatteries Batteries { get; } = new();
    internal static string ModelFor(string id) => Seen.TryGetValue(id, out var phone) ? phone.Model : "Android phone";
    private static readonly ConcurrentDictionary<string, PhoneSeen> Seen = new();
    private static readonly ConcurrentDictionary<string, string?> Warned = new();
    private static readonly Lock WarningGate = new();

    public static bool IsValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 32 && id.All(char.IsAsciiLetterOrDigit);

    public static bool Remove(string id)
    {
        Batteries.Remove(id);
        var removed = Seen.TryRemove(id, out _);
        Warned.TryRemove(id, out _);
        return removed;
    }

    public static string? Touch(string? id, string? model, string via, string? webView = null, string? engine = null, string? appVersion = null)
    {
        if (!IsValidId(id)) return null;
        var deviceId = id!;
        model = string.IsNullOrWhiteSpace(model) ? "Android phone" : new string(model.Where(c => c >= ' ' && c <= '~').Take(40).ToArray());
        var normalized = WebViewDoctor.Normalize(webView);
        var major = WebViewDoctor.EngineMajor(engine);
        var version = CleanAppVersion(appVersion);
        var current = new PhoneSeen(deviceId, model, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), via, normalized, Engine: major, AppVersion: version);
        // a request without the version (a browser, an older app) leaves the one this phone last reported
        Seen.AddOrUpdate(deviceId, current, (_, previous) => current with { Viewport = previous.Viewport, AppVersion = version ?? previous.AppVersion });
        var problem = WebViewDoctor.Diagnose(normalized, model, major);
        lock (WarningGate)
        {
            var prev = Warned.TryGetValue(deviceId, out var old) ? old : null;
            Warned[deviceId] = problem;
            return problem != prev ? problem : null;
        }
    }

    /// <summary>An app version as the settings page may show it: digits, letters and <c>. + -</c>, starting with a digit, at most 31 characters; else null.</summary>
    internal static string? CleanAppVersion(string? version) =>
        version is { Length: > 0 and < 32 } && char.IsAsciiDigit(version[0]) && version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '+' or '-' or '_')
            ? version : null;

    internal static void SetViewport(string id, int? width, int? height)
    {
        if (width is not (>= 100 and <= 8192) || height is not (>= 100 and <= 8192)
            || !Seen.TryGetValue(id, out var current)) return;
        var viewport = new PhoneViewport(width.Value, height.Value);
        Seen.AddOrUpdate(id, current, (_, previous) => previous with { Viewport = viewport });
    }

    public static IReadOnlyCollection<PhoneSeen> All() => Seen.Values.ToList();
}
