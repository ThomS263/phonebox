using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace PhoneBox.Agent;

public sealed record AppEntry(string Id, string Name, string Path);

/// <summary>
/// The applications installed on the computer, for the All apps widget: the list, their icons and opening one.
/// The phone only ever sends an app's id; the agent looks it up in its own scan, so a request cannot name a path or a
/// command. Opening apps is allowed only while an All apps widget is on one of the pages. Windows (AppsFolder), macOS
/// (app bundles) and Linux (the menu's launchers, see AppCatalog.Linux.cs).
/// </summary>
public sealed partial class AppCatalog(ConfigStore config, ILogger<AppCatalog> log)
{
    public const string WidgetType = "apps";
    /// <summary>How long to keep a successfully discovered catalog before refreshing.</summary>
    internal long RescanMs { get; set; } = 5 * 60_000;
    internal Func<long> ScanClockMs { get; init; } = () => Environment.TickCount64;

    private readonly Lock _lock = new();
    private IReadOnlyList<AppEntry> _apps = [];
    private Dictionary<string, AppEntry> _byId = [];
    private long _scannedAt = long.MinValue / 2;
    private bool _discoveryFailed;
    private Task? _scan;
    private bool _warmRequested;
    private bool _warmStarted;
    private bool _warming;
    private bool _warmPending;
    private readonly SemaphoreSlim _mediaIconSlot = new(1);
    private Dictionary<string, string?> _mediaIcons = [];
    private readonly ConcurrentDictionary<string, byte[]> _icons = new();
    private readonly ConcurrentDictionary<(string Id, bool Media), long> _iconFailures = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _iconGates = new(); // one conversion per app at a time
    private readonly SemaphoreSlim _iconSlots = new(2); // icon conversion spawns sips / qlmanage: at most two at a time

    /// <summary>
    /// How long to wait before retrying failed Windows discovery or an icon conversion. Shorter than
    /// the panel's one retry after 15 s (widgets/pc.js), so that retry gets a fresh attempt instead of the cached failure.
    /// </summary>
    internal long FailureRetryMs { get; init; } = 10_000;

    /// <summary>For tests: the conversion instead of sips / Quick Look.</summary>
    internal Func<AppEntry, byte[]?> Converter { get; init; } = MakeIcon;

    /// <summary>Linux: each launcher's icon name, by app id, from the last scan.</summary>
    private Dictionary<string, string?> _linuxIcons = [];

    /// <summary>Folders scanned for .app bundles (top level and one folder deep, e.g. /Applications/Utilities).</summary>
    internal IReadOnlyList<string> Roots { get; init; } = OperatingSystem.IsMacOS()
        ? ["/Applications", "/System/Applications", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications")]
        : [];

    public static bool Supported => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() || OperatingSystem.IsWindows();

    /// <summary>Convert all icons in the background after a scan (off in tests, which scan fake bundles).</summary>
    internal bool WarmIcons { get; init; } = true;

    /// <summary>Only while an All apps widget is on a page that is shown (like AllowKill): hiding the page turns opening off.</summary>
    public bool OpenAllowed() => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == WidgetType);

    /// <summary>The installed apps by name. The first call scans; later calls return the last scan and rescan in the background.</summary>
    public IReadOnlyList<AppEntry> List()
    {
        EnsureCatalog(warm: true);
        lock (_lock) return _apps;
    }

    private void EnsureCatalog(bool warm)
    {
        Task? first;
        lock (_lock)
        {
            RefreshIfStale(warm);
            first = _scannedAt < 0 ? _scan : null;
        }
        // Only cold catalog reads wait. Media polls can still return initials during discovery.
        first?.GetAwaiter().GetResult();
    }

    // Called under _lock. All apps can request warming even if a media poll started discovery.
    private void RefreshIfStale(bool warm)
    {
        // A busy Windows shell can time out even on the first poll. Back off without
        // treating an empty or retained catalog as a successful five-minute scan.
        var interval = _discoveryFailed ? Math.Min(RescanMs, FailureRetryMs) : RescanMs;
        if (ScanClockMs() - _scannedAt < interval)
        {
            if (warm) StartWarming();
            return;
        }
        _warmRequested |= warm;
        _scan ??= Task.Run(() =>
        {
            try { Rescan(); }
            finally
            {
                lock (_lock)
                {
                    _scan = null;
                    if (_warmRequested) StartWarming();
                    _warmRequested = false;
                }
            }
        });
    }

    public AppEntry? Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        EnsureCatalog(warm: false);
        lock (_lock) return _byId.GetValueOrDefault(id);
    }

    /// <summary>For tests: the Linux launcher folders instead of the system's.</summary>
    internal IEnumerable<string>? LinuxDirs { get; init; }

    // Never walk AppsFolder on a controls poll. The first poll can show initials while the
    // shared catalog loads. Only the visible buttons will request images from /api/apps/icon.
    internal IReadOnlyList<DeckMedia> WithMediaIcons(IReadOnlyList<DeckMedia> media)
    {
        Dictionary<string, string?> icons;
        lock (_lock)
        {
            RefreshIfStale(warm: false);
            icons = _mediaIcons;
        }
        if (icons.Count == 0) return media;
        return media.Select(player => player with { IconId = icons.GetValueOrDefault("id:" + player.Id)
            ?? (icons.TryGetValue("exe:" + player.Id, out var match)
                ? match : icons.GetValueOrDefault("name:" + player.Name)) }).ToArray();
    }

    internal static Dictionary<string, string?> MediaIconIndex(IEnumerable<AppEntry> apps)
    {
        var icons = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        void AddUnique(string key, string id)
        {
            if (!icons.TryAdd(key, id)) icons[key] = null;
        }
        foreach (var app in apps)
        {
            icons["id:" + app.Path] = app.Id; // Windows catalog paths are AppUserModelIds
            // Some players report just vlc.exe while AppsFolder uses a known-folder path.
            if (app.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                AddUnique("exe:" + app.Path[(app.Path.LastIndexOf('\\') + 1)..], app.Id);
            AddUnique("name:" + app.Name, app.Id);
        }
        return icons;
    }

    internal void Rescan()
    {
        var found = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        var icons = new Dictionary<string, string?>(StringComparer.Ordinal);
        var windowsDiscoveryFailed = false;
        if (OperatingSystem.IsLinux() || LinuxDirs is not null)
            foreach (var l in ReadLaunchers(LinuxDirs ?? LinuxRoots(), Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), Language()))
            {
                var entry = new AppEntry(IdOf(l.Path), l.Name, l.Path);
                if (found.TryAdd(entry.Id, entry)) icons[entry.Id] = l.Icon;
            }
        if (OperatingSystem.IsWindows())
        {
            try
            {
                foreach (var app in ReadWindowsApps(WindowsShell))
                {
                    if (string.IsNullOrWhiteSpace(app.AppUserModelId)) continue;
                    var entry = new AppEntry(IdOf("windows:" + app.AppUserModelId), app.Name, app.AppUserModelId);
                    found.TryAdd(entry.Id, entry);
                }
            }
            catch (TimeoutException)
            {
                windowsDiscoveryFailed = true;
                LogDiscoveryFailure("shell_timeout");
            }
            catch
            {
                windowsDiscoveryFailed = true;
                LogDiscoveryFailure("shell_discovery");
            }
        }
        foreach (var root in Roots)
            foreach (var app in Bundles(root))
            {
                var entry = new AppEntry(IdOf(app), System.IO.Path.GetFileNameWithoutExtension(app), app);
                found.TryAdd(entry.Id, entry);
            }
        var list = found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var mediaIcons = OperatingSystem.IsWindows() ? MediaIconIndex(list) : [];
        lock (_lock)
        {
            _scannedAt = ScanClockMs();
            _discoveryFailed = windowsDiscoveryFailed;
            if (!ReferenceEquals(WindowsCatalogAfterDiscovery(_apps, list, windowsDiscoveryFailed), list)) return;
            _apps = list;
            _warmStarted = false;
            _mediaIcons = mediaIcons;
            _byId = found;
            _linuxIcons = icons;
        }
    }

    private void StartWarming()
    {
        if (_warmStarted || !Supported || !WarmIcons) return;
        if (_warming)
        {
            _warmPending = true;
            return;
        }
        _warming = true;
        _warmStarted = true;
        var list = _apps;
        _ = Task.Run(async () =>
        {
            try { await WarmIconsAsync(list); }
            finally
            {
                lock (_lock)
                {
                    _warming = false;
                    if (_warmPending) StartWarming();
                    _warmPending = false;
                }
            }
        });
    }

    internal static IReadOnlyList<AppEntry> WindowsCatalogAfterDiscovery(
        IReadOnlyList<AppEntry> existing,
        IReadOnlyList<AppEntry> discovered,
        bool failed)
    {
        if (failed && discovered.Count == 0 && existing.Count > 0)
            return existing;
        return discovered;
    }

    private readonly HashSet<string> _loggedDiscoveryFailures = [];

    private void LogDiscoveryFailure(string kind)
    {
        lock (_loggedDiscoveryFailures)
        {
            if (!_loggedDiscoveryFailures.Add(kind)) return;
        }
        log.LogWarning("Application discovery failed: {FailureKind}", kind);
    }

    /// <summary>
    /// Converts the icons one after another in the background, so the phone gets them from the cache: a first
    /// conversion (sips / Quick Look) can take longer than the phone waits for an image on a busy computer.
    /// </summary>
    private async Task WarmIconsAsync(IReadOnlyList<AppEntry> apps)
    {
        foreach (var a in apps)
        {
            if (TryCached(a.Id, false, out _)) continue;
            try { await IconAsync(a.Id, CancellationToken.None); } catch { }
        }
    }

    private static IEnumerable<string> Bundles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root).ToList(); } catch { yield break; }
        foreach (var d in dirs)
        {
            if (System.IO.Path.GetFileName(d).StartsWith('.')) continue; // hidden apps and folders are helpers, not apps to open
            if (d.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) { yield return d; continue; }
            IEnumerable<string> inner;
            try { inner = Directory.EnumerateDirectories(d, "*.app").Where(a => !System.IO.Path.GetFileName(a).StartsWith('.')).ToList(); } catch { continue; }
            foreach (var a in inner) yield return a;
        }
    }

    /// <summary>A short id that stays the same for the same bundle path.</summary>
    internal static string IdOf(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];

    /// <summary>Opens (or brings forward) an app from the last scan; returns an error message, or null when it worked.</summary>
    public string? Open(string id, CancellationToken ct = default)
    {
        if (!Supported) return "Opening apps is supported on macOS, Linux, and Windows only";
        if (!OpenAllowed()) return "Add an All apps widget to a page to open apps from the phone";
        if (Find(id) is not { } app) return "Unknown app";
        if (OperatingSystem.IsWindows())
        {
            if (string.IsNullOrWhiteSpace(app.Path)) return "Unknown app";
            var started = LaunchWindowsApp(app.Path, ct);
            log.LogInformation("app {Name} opened from the phone: {Result}", app.Name, started ? "ok" : "failed");
            return started ? null : $"Could not open {app.Name}";
        }
        if (OperatingSystem.IsLinux())
        {
            if (!File.Exists(app.Path)) return $"{app.Name} is no longer installed";
            // the launcher's own file as a single argument: gio runs its Exec line, no shell and nothing from the request
#if WINDOWS
            string[]? command = null;
#else
            var command = LinuxOpenCommand(app.Path, Sh.Which);
#endif
            if (command is null) return "Opening apps needs gio (GLib) or kioclient (KDE)";
            var started = Launch(command, 10_000, ct);
            log.LogInformation("app {Name} opened from the phone: {Result}", app.Name, started ? "ok" : "failed");
            return started ? null : $"Could not open {app.Name}";
        }
        if (!Directory.Exists(app.Path)) return $"{app.Name} is no longer installed";
        // open(1) with the bundle path as a single argument: no shell, nothing from the request but the id.
        var ok = Launch(["/usr/bin/open", app.Path], 10_000, ct);
        log.LogInformation("app {Name} opened from the phone: {Result}", app.Name, ok ? "ok" : "failed");
        return ok ? null : $"Could not open {app.Name}";
    }

    /// <summary>
    /// A 96 px PNG of the app's icon. Successes are kept; a failure is kept for <see cref="FailureRetryMs"/>, then the
    /// next request converts again.
    /// </summary>
    public async Task<byte[]?> IconAsync(string id, CancellationToken ct, bool media = false)
    {
        if (!Supported || Find(id) is not { } app) return null;
        media = media && OperatingSystem.IsWindows();
        if (TryCached(id, media, out var cached)) return cached;
        // background warming and a phone request can ask for the same app at once: the second waits for the first
        var gate = _iconGates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (TryCached(id, media, out cached)) return cached;
            // Keep slow picker extractions out of the All apps queue, even after a Shell timeout.
            var slots = media ? _mediaIconSlot : _iconSlots;
            await slots.WaitAsync(ct);
            try
            {
                Dictionary<string, string?> linuxIcons;
                lock (_lock) linuxIcons = _linuxIcons;
                var defaultConverter = Converter.Method.DeclaringType == typeof(AppCatalog) && Converter.Method.Name == nameof(MakeIcon);
                var png = OperatingSystem.IsWindows()
                    ? defaultConverter ? WindowsIcon(app, media) : Converter(app)
                    : linuxIcons.TryGetValue(id, out var icon) && defaultConverter ? LinuxIcon(icon) : Converter(app);
                if (png is null) _iconFailures[(id, media)] = Environment.TickCount64;
                else
                {
                    _icons[id] = png;
                    _iconFailures.TryRemove((id, false), out _);
                    _iconFailures.TryRemove((id, true), out _);
                }
                return png;
            }
            finally { slots.Release(); }
        }
        finally { gate.Release(); }
    }

    private bool TryCached(string id, bool media, out byte[]? png)
    {
        if (_icons.TryGetValue(id, out png)) return true;
        return _iconFailures.TryGetValue((id, media), out var failedAt)
            && Environment.TickCount64 - failedAt < FailureRetryMs;
    }

    private static byte[]? MakeIcon(AppEntry app)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "phonebox-app-icons");
        var id = IdOf(app.Path);
        // converters write to names of their own; only a finished PNG is moved (renamed) to the cached name, so a reader
        // never sees a half-written file, now or after a restart
        var tmp = System.IO.Path.Combine(dir, $"{id}.{Guid.NewGuid():N}.tmp.png");
        var ql = System.IO.Path.Combine(dir, $"ql-{id}-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(dir);
            var out1 = System.IO.Path.Combine(dir, id + ".png");
            if (File.Exists(out1)) return File.ReadAllBytes(out1);

            // 1) the icon file the bundle names in Info.plist (.icns)
            var plist = System.IO.Path.Combine(app.Path, "Contents", "Info.plist");
            var iconName = File.Exists(plist) ? Run(3000, "/usr/bin/plutil", "-extract", "CFBundleIconFile", "raw", "-o", "-", plist)?.Trim() : null;
            if (!string.IsNullOrEmpty(iconName))
            {
                if (!iconName.EndsWith(".icns", StringComparison.OrdinalIgnoreCase)) iconName += ".icns";
                var icns = System.IO.Path.Combine(app.Path, "Contents", "Resources", System.IO.Path.GetFileName(iconName));
                if (File.Exists(icns) && Run(8000, "/usr/bin/sips", "-s", "format", "png", "--resampleWidth", "96", icns, "--out", tmp) is not null && File.Exists(tmp))
                    return Publish(tmp, out1);
            }

            // 2) apps whose icon lives only in an asset catalog: Quick Look renders the bundle's icon
            Directory.CreateDirectory(ql);
            Run(10_000, "/usr/bin/qlmanage", "-t", "-s", "96", "-o", ql, app.Path);
            if (Directory.EnumerateFiles(ql, "*.png").FirstOrDefault() is { } thumb) return Publish(thumb, out1);
        }
        catch { }
        finally
        {
            try { File.Delete(tmp); } catch { }
            try { if (Directory.Exists(ql)) Directory.Delete(ql, true); } catch { }
        }
        return null;
    }

    private static byte[] Publish(string finished, string target)
    {
        File.Move(finished, target, overwrite: true); // a rename within the folder: atomic
        return File.ReadAllBytes(target);
    }

    /// <summary>
    /// Starts an app through a launcher tool (gio launch) and waits only for the tool: the app it starts keeps the
    /// tool's output pipes, so they are drained in the background and never waited for (reading them to the end would
    /// wait until the app closes, and leaving them unread could fill them and stall the app).
    /// </summary>
    internal static bool Launch(string[] command, int timeoutMs, CancellationToken ct = default)
    {
        Process? p = null;
        try
        {
            var psi = new ProcessStartInfo(command[0])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = AppPaths.NeutralCwd,
            };
            foreach (var a in command[1..]) psi.ArgumentList.Add(a);
            // a request that went away while the launchers were looked up starts nothing
            if (ct.IsCancellationRequested) return false;
            p = Process.Start(psi);
            if (p is null) return false;
            var started = p;
            p = null; // released below, once both the pipes and this method are done with it
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var drains = Task.WhenAll(Drain(started.StandardOutput.BaseStream), Drain(started.StandardError.BaseStream));
            _ = Task.WhenAll(drains, done.Task).ContinueWith(_ => started.Dispose(), TaskScheduler.Default);
            try
            {
                // the phone that asked may go away (the request is cancelled): the tool is not waited for any longer
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(timeoutMs);
                try { started.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { try { started.Kill(); } catch { } return false; } // the tool only, never the app
                return started.ExitCode == 0;
            }
            finally { done.SetResult(); }
        }
        catch { p?.Dispose(); return false; }
    }

    private static async Task Drain(Stream stream)
    {
        var buffer = new byte[4096];
        try { while (await stream.ReadAsync(buffer) > 0) { } } catch { }
    }

    private static string? Run(int timeoutMs, string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return null; }
            return p.ExitCode == 0 ? output.Result : null;
        }
        catch { return null; }
    }
}
