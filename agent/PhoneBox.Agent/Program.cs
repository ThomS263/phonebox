using Microsoft.AspNetCore.DataProtection;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PhoneBox.Agent;

// absolute from here on: a bare file name ("--config profile.json") has no folder, and the files kept next to the
// config (the Spotify login, backups) need one
var configPath = Path.GetFullPath(args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault() ?? AppPaths.ConfigPath);
var configDir = Path.GetDirectoryName(configPath) ?? AppPaths.ConfigDir;
// the saved port (#682); --port wins over it
var endpoint = AgentEndpoint.FromArgs(args, () => AgentEndpoint.SavedPort(configPath));
var Port = endpoint.Port;
string[] SameOrigins = [$"http://127.0.0.1:{Port}", $"http://localhost:{Port}"];

// Older installers expect one line. The paired flag lets new installers ask even an old agent without starting it.
if (args.Contains("--print-install-dir"))
{
    var ignoreAt = Array.IndexOf(args, "--write-ignored-usb");
    if (ignoreAt >= 0 && (ignoreAt + 1 >= args.Length || !AppPaths.TryWriteIgnoredUsb(args[ignoreAt + 1])))
    {
        Environment.ExitCode = 1;
        return;
    }
    // the local port for setup (#682): --write-port and --save-port (see InstallerPort.cs)
    if (InstallerPort.Run(args, configPath, defaultConfig: !args.Contains("--config")) is { } portError)
    {
        Console.Error.WriteLine(portError);
        Environment.ExitCode = 1;
        return;
    }
    Console.WriteLine(AppPaths.InstallDir);
    return;
}

// Single instance: a second launch opens the running instance's settings page and exits.
// After a restart the previous instance may still be shutting down, so wait for it briefly.
var single = new Mutex(false, endpoint.MutexName);
var waitMs = args.Contains("--restart") ? 15_000 : 0;
bool firstInstance;
try { firstInstance = single.WaitOne(waitMs); }
catch (AbandonedMutexException) { firstInstance = true; }
if (!firstInstance)
{
    // the installed agent listens on the port it started on: a port saved since then waits for its restart (#682)
    var running = endpoint.FromArgument ? endpoint
        : endpoint with { Port = HookPorts.ReadPort(Path.Combine(configDir, HookPorts.RunningPortFile)) ?? endpoint.Port };
    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(running.SettingsUrl) { UseShellExecute = true }); } catch { }
    return;
}

// #1030: started without a terminal (launchd, systemd, PhoneBox.app), the agent leads a process group no terminal
// owns. A tree kill can leave a stopped child in it, and the kernel then sends SIGHUP to the whole group.
using var hangupGuard = OperatingSystem.IsWindows() ? null : HangupGuard.Install(HangupGuard.HasTerminal());

// before the defaults are written: only a file an earlier start left behind can say the install predates the trusted
// USB phones (UsbTrust.Migrate)
var configExisted = File.Exists(configPath);
// and only one an earlier agent ran with (it writes the Wi-Fi key at every start) opens the short window after the update
var configRanBefore = UsbTrust.RanBefore(configPath);
if (!args.Contains("--config")) AppPaths.EnsureConfig();
AppPaths.RestrictConfig(configPath);
var configStore = new ConfigStore(configPath, ConfigStore.DefaultStatInterval);
WorkBuddyHistory.ObserveSettings(configStore);
configStore.PersistGenerated(); // keep the Wi-Fi token stable across restarts
// People who do not use DSH should not get a DSH discovery file or an extracted bundle at every start. Existing
// installs (a bundle folder) still refresh so a new PhoneBox build can update the files their profiles link to.
if (DshPlugin.ShouldEnsureFiles(configStore.Get().Dsh.PhoneApprovals, DshPlugin.BundleDir))
{
    DshBridgeDiscovery.Write(configDir, Port);
    DshPlugin.RefreshExtractedBundle();
}
var lanCfg = configStore.Get().Lan;
// a port Windows reserves or another program holds would stop the whole agent when it starts listening: Wi-Fi stays off
// instead, and Settings says why (/api/lan "portProblem")
var lanPortProblem = lanCfg.Enabled && lanCfg.Port != Port ? Lan.PortProblem(lanCfg.Port) : null;
var lanCert = lanCfg.Enabled && lanCfg.Port != Port && lanPortProblem is null ? Lan.Certificate(configDir) : null;
var activeLanPort = lanCert is not null ? lanCfg.Port : (int?)null;
// USB uses the same certificate as Wi-Fi; the agent hands its fingerprint to the app over adb (see UsbLink.cs)
var usbCert = lanCert ?? Lan.Certificate(configDir);
var usbPort = UsbLink.FreeLoopbackPort();
// a saved port in the system's ephemeral range could come back here once in a long while (it is not bound yet)
while (usbPort == Port) usbPort = UsbLink.FreeLoopbackPort();
var usb = new UsbLink(usbPort, Lan.Fingerprint(usbCert));
// which phone each USB serial belongs to, so Disconnect finds a phone's serial after a restart too
usb.UseDevicesFile(Path.Combine(configDir, "usb-phones.json"));
// USB serials of disconnected phones stay refused across restarts (Allow in Settings clears them)
usb.UseBlockedFile(Path.Combine(configDir, "blocked-usb.json"), id => configStore.Get().IsPhoneBlocked(id));
// a phone on the cable registers a key only once trusted on this computer (Settings › Phone connection › Trust, UsbTrust)
usb.Trusted = serial => UsbTrust.IsTrusted(configStore.Get(), serial);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.ConfigureKestrel(k =>
{
    // a dictation travels in the query (the phone's transport sends no request bodies): 1000 characters of any script,
    // percent-encoded, fit in 16 KB
    k.Limits.MaxRequestLineSize = 16 * 1024;
    // every account on this computer shares 127.0.0.1: a connection from another account's program is closed before
    // any HTTP is read (LocalPeer)
    k.Listen(IPAddress.Loopback, Port, l => l.Use(LocalPeer.Gate(
        () => l.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("PhoneBox.Agent.LocalPeer"))));
    // USB: the end of the phone's adb reverse tunnel, on a port of its own, over TLS the app pins, with the app's key
    k.Listen(IPAddress.Loopback, usb.Port, l => l.UseHttps(usbCert));
    // Wi-Fi / Tailscale: HTTPS with a pinned self-signed certificate, token required (see Lan.cs).
    if (lanCert is not null) k.Listen(IPAddress.Any, lanCfg.Port, l => l.UseHttps(lanCert));
});
builder.Logging.ClearProviders();
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddProvider(new FileLoggerProvider());
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

builder.Services.AddSingleton(configStore);
builder.Services.AddSingleton(endpoint);
builder.Services.AddSingleton(usb);
builder.Services.AddSingleton<AudioControl>();
builder.Services.AddSingleton<AppCatalog>();
builder.Services.AddSingleton(_ => new ShortcutIconUploads(Path.Combine(configDir, "icons")));
builder.Services.AddSingleton(_ => new OutputIcons(Path.Combine(configDir, "icons", "outputs")));
builder.Services.AddSingleton(_ => new SoundUploads(Path.Combine(configDir, "sounds")));
builder.Services.AddSingleton(_ => new VoiceClips());
builder.Services.AddSingleton(_ => new WallpaperStore(configDir));
builder.Services.AddSingleton(_ => new FontStore(configDir));
// installed plugins (#40, stage 1): <config dir>/plugins, approvals in config.json; a bad folder never stops the agent
builder.Services.AddSingleton(sp => new PluginStore(configDir, sp.GetRequiredService<ConfigStore>(), sp.GetRequiredService<ILogger<PluginStore>>()));
builder.Services.AddSingleton(_ => new PagePictures(Path.Combine(configDir, "page-pictures")));
builder.Services.AddSingleton<PairingCodes>();
// The iOS app's cable link: usbmuxd reaches the app's loopback relay, and each authenticated pipe carries the
// panel's TLS to the Wi-Fi listener above (see IosUsbBridge). It starts on its own and is quiet without an iPhone.
builder.Services.AddSingleton(sp => new IosUsbBridge(
    sp.GetRequiredService<ConfigStore>(),
    activeLanPort,
    sp.GetRequiredService<ILogger<IosUsbBridge>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<IosUsbBridge>());
builder.Services.AddSingleton<SpotifyControl>();
MicrosoftTodo.ConfigureProtection(builder.Services);
builder.Services.AddSingleton(sp => new MicrosoftTodo(configPath + ".todo-read",
    sp.GetRequiredService<IDataProtectionProvider>().CreateProtector("PhoneBox.MicrosoftTodo.Read"),
    new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4 * 1024 * 1024 }, TimeProvider.System));
builder.Services.AddSingleton<PlexControl>();
builder.Services.AddSingleton<JellyfinMonitor>();
builder.Services.AddSingleton<KodiMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<KodiMonitor>());
AddMonitor<SonosMonitor>(builder.Services);
builder.Services.AddSingleton<FreeboxMonitor>();
builder.Services.AddSingleton<ControlDeck>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ControlDeck>());
builder.Services.AddSingleton<PushStore>();
builder.Services.AddSingleton<StockService>();
// Phone bridge (macOS only): clipboard sharing with the paired phone. Every switch is off until Settings turns it on.
builder.Services.AddSingleton<BridgeStream>();
#if !WINDOWS
if (OperatingSystem.IsMacOS())
{
    // created on first use: a Mac whose pasteboard cannot be reached (no window server) must still start the agent, and a
    // switch that is off never touches the pasteboard at all
    builder.Services.AddSingleton<ITextPasteboard>(sp => new LazyPasteboard(() => new MacPasteboard(), sp.GetRequiredService<ILogger<LazyPasteboard>>()));
    // internal constructor, so the container cannot pick it: build it here
    builder.Services.AddSingleton(sp => new ClipboardBridge(sp.GetRequiredService<ITextPasteboard>(), sp.GetRequiredService<ConfigStore>(),
        sp.GetRequiredService<BridgeStream>(), sp.GetRequiredService<ILogger<ClipboardBridge>>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ClipboardBridge>());
    // the PhoneBox icon and the phone app's icon when the small notifier program can be built here, osascript's plain one otherwise
    builder.Services.AddSingleton<IMacNotifier>(sp => new FallbackNotifier(
        MacAppNotifier.Create(Path.Combine(configDir, "notifier"), sp.GetRequiredService<ILoggerFactory>().CreateLogger("PhoneBox.Agent.MacAppNotifier")),
        new OsaScriptNotifier()));
    builder.Services.AddSingleton(sp => new NotificationBridge(sp.GetRequiredService<IMacNotifier>(), sp.GetRequiredService<ConfigStore>(),
        sp.GetService<ClipboardBridge>(), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sp.GetRequiredService<ILogger<NotificationBridge>>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationBridge>());
    // this Mac's own calendars (Calendar app), read by a small helper app the agent builds on first use
    builder.Services.AddSingleton<IMacCalendars>(_ => MacCalendars.Create(Path.Combine(configDir, "calendar-reader")));
}
#endif
#if !WINDOWS
// Linux: the session's display variables, for an agent the user manager started before the desktop session was up
if (OperatingSystem.IsLinux()) builder.Services.AddHostedService<SessionEnvironment>();
// Linux: D-Bus notifications listener (forward system notifications to the panel)
if (OperatingSystem.IsLinux())
{
    // DesktopNotifications is created by ComputerNotifications to avoid circular dependency
    builder.Services.AddSingleton<ComputerNotifications>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ComputerNotifications>());
}
#endif
builder.Services.AddSingleton<CommandRunner>();
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddSingleton<CopilotApprovals>();
builder.Services.AddSingleton<HomeAssistant>();
builder.Services.AddSingleton<AppConsole>();
builder.Services.AddSingleton<Numpad>();
builder.Services.AddSingleton<Dictation>();
builder.Services.AddSingleton<SpectrumAnalyzer>();
AddMonitor<SystemMonitor>(builder.Services);
AddMonitor<RtssMonitor>(builder.Services);
AddMonitor<MediaMonitor>(builder.Services);
AddMonitor<QuotaMonitor>(builder.Services);
AddMonitor<LlamaSwapMonitor>(builder.Services);
AddMonitor<BasaltMonitor>(builder.Services);
AddMonitor<ProcessMonitor>(builder.Services);
AddMonitor<SessionMonitor>(builder.Services);
AddMonitor<OpenCodeApprovals>(builder.Services);
AddMonitor<VibeApprovals>(builder.Services);
AddMonitor<FeedMonitor>(builder.Services);
builder.Services.AddSingleton<PhotoFrame>();
builder.Services.AddSingleton<CameraFeeds>();
builder.Services.AddSingleton<ScreenVideo>();
builder.Services.AddSingleton<GitHubHosts>();
AddMonitor<GitHubMonitor>(builder.Services);
AddMonitor<PingMonitor>(builder.Services);
AddMonitor<ClipboardHistory>(builder.Services);
builder.Services.AddSingleton<AdbAutoConnect>();
builder.Services.AddSingleton<WifiAdbQr>();
// which phones on the USB cable the agent may set up (Settings › Phone connection › Trust)
builder.Services.AddSingleton<UsbTrust>();
AddMonitor<AdbReverse>(builder.Services);
AddMonitor<SessionLockMonitor>(builder.Services);
AddMonitor<UpdateService>(builder.Services);
AddMonitor<PrivacyMonitor>(builder.Services);
AddMonitor<CalendarMonitor>(builder.Services);
AddMonitor<DockerMonitor>(builder.Services);
AddMonitor<ObsMonitor>(builder.Services);
builder.Services.AddSingleton<ComputerState>();
AddMonitor<DiscordMonitor>(builder.Services);
AddMonitor<SteamMonitor>(builder.Services);
AddMonitor<SlackMonitor>(builder.Services);
AddMonitor<MqttConnection>(builder.Services);
AddMonitor<KlipperMonitor>(builder.Services);
AddMonitor<LightsMonitor>(builder.Services);
AddMonitor<HueMonitor>(builder.Services);
AddMonitor<OpenRgbMonitor>(builder.Services);
AddMonitor<GitHubStars>(builder.Services);
AddMonitor<BambuMonitor>(builder.Services);
builder.Services.AddSingleton<BambuCamera>();
AddMonitor<OctoPrintMonitor>(builder.Services);
AddMonitor<TrueNasMonitor>(builder.Services);
AddMonitor<UnraidMonitor>(builder.Services);
AddMonitor<ProxmoxMonitor>(builder.Services);
AddMonitor<WebsiteMonitor>(builder.Services);
AddMonitor<TrelloMonitor>(builder.Services);
AddMonitor<GitHubTaskLists>(builder.Services);
AddMonitor<GiteaMonitor>(builder.Services);
AddMonitor<JiraMonitor>(builder.Services);
AddMonitor<LinearMonitor>(builder.Services);
AddMonitor<MailMonitor>(builder.Services);
AddMonitor<ComputerTime>(builder.Services);
builder.Services.AddSingleton<SteamLibrary>();
// covers from the Steam store for the games found outside Steam: asked only while a widget's option is on (checked per request)
builder.Services.AddSingleton(sp => new GameCovers(sp.GetRequiredService<ILogger<GameCovers>>(),
    wanted: () => GameCovers.WantedBy(sp.GetRequiredService<ConfigStore>().Get())));
builder.Services.AddSingleton<OtherGames>();
builder.Services.AddSingleton(sp => new LyricsService(sp.GetRequiredService<ConfigStore>(), sp.GetRequiredService<ILogger<LyricsService>>()));
AddMonitor<BatteryMonitor>(builder.Services);
AddMonitor<RuleEngine>(builder.Services);
AddMonitor<RuleScreenOff>(builder.Services);
AddMonitor<ChargeGuard>(builder.Services);
// the phone's microphone into a virtual cable (off by default)
AddMonitor<PhoneMic>(builder.Services);
builder.Services.AddHostedService<Tray>();
// #1008: names a background service that failed and stopped the host, for the exit code below
builder.Services.AddSingleton(sp => new HostFailure(() => sp.GetServices<IHostedService>(), sp.GetRequiredService<ILogger<HostFailure>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<HostFailure>());

var app = builder.Build();
StateParts.Log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PhoneBox.Agent.StateParts");
DdcGuard.Log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PhoneBox.Agent.DdcGuard");

// The first start of a version with trusted USB phones keeps the phones the agent already used, and, for a moment, those
// on the cable now (see UsbTrust.Migrate); before any adb round can run
if (UsbTrust.Migrate(configStore, configExisted, configRanBefore, usb.KnownSerials.Concat(UsbTrust.RememberedSerials(configDir)), usb.IsSerialBlocked,
        app.Services.GetRequiredService<ILogger<UsbTrust>>()))
    app.Services.GetRequiredService<UsbTrust>().StartGrace();

// Now playing shows a Kodi (#1278) and a Sonos speaker (#2555) on the local network too
var (kodiPlayer, sonosPlayer) = (app.Services.GetRequiredService<KodiMonitor>(), app.Services.GetRequiredService<SonosMonitor>());
app.Services.GetRequiredService<ControlDeck>().OtherPlayer = () => ControlDeck.FirstPlaying(kodiPlayer.Peek(), sonosPlayer.Peek());
// Spectrum bars in Now playing mode follow the shown player's own sound (ControlDeck maps it to its processes or, on Linux, its streams)
{
    var spectrumDeck = app.Services.GetRequiredService<ControlDeck>();
    var spectrumMedia = app.Services.GetRequiredService<MediaMonitor>();
    var spectrum = app.Services.GetRequiredService<SpectrumAnalyzer>();
    spectrum.PlayerPids = () => spectrumDeck.ShownPlayerPids(spectrumMedia.Peek());
    // Linux reads the player's own stream (its sink input) instead of a process. Snapshot, not Peek: on a page with only
    // the bars nothing else asks for /api/media, and the Linux reader would stay at its idle interval and miss a start
    spectrum.PlayerStreams = () => spectrumDeck.ShownPlayerStreams(spectrumMedia.Snapshot());
}
// #710: a local port another program holds, or one Windows reserves, stopped the agent as it started, silently, and the
// background services' cancellations buried the reason in the log. Checked before anything starts, so the reason is the only line.
var portProblem = Lan.PortProblem(Port, IPAddress.Loopback);
if (portProblem is "in-use" or "reserved")
{
    var program = ListeningPorts.ProgramOn(IPAddress.Loopback, Port);
    // access denied with no listener: a range Windows keeps for itself (with one: a program holding the port exclusively)
    var reserved = portProblem == "reserved" && program is null;
    if (reserved)
        app.Logger.LogCritical("PhoneBox can't start: port {Port} is reserved by the system{Hint}", Port, OperatingSystem.IsWindows()
            ? "; `netsh interface ipv4 show excludedportrange protocol=tcp` lists the ports Windows reserves, and restarting the computer usually frees it" : "");
    else
        app.Logger.LogCritical("PhoneBox can't start: port {Port} is used by {Program}. Close that program and start PhoneBox again",
            Port, program ?? "another program");
    Tray.ShowPortProblem(configStore, Port, program, reserved);
    // Started by hand: the message says it, and the agent stops. Under systemd or launchd it is meant to come up by itself
    // once the port is free (a program that holds it for a while at boot): it waits here, checking every five seconds,
    // instead of exiting into a restart loop that would show the message again each time (or, with a clean exit, of
    // staying down for good).
    if (!Lan.RunsUnderSupervisor()) return;
    while (Lan.PortProblem(Port, IPAddress.Loopback) is "in-use" or "reserved") Thread.Sleep(5000);
    app.Logger.LogInformation("port {Port} is free again: starting", Port);
}
{
    // the phone acts on it through a shortcut command and reads it in /api/state (see PhoneDevices)
    PhoneDevices.Mic = app.Services.GetRequiredService<PhoneMic>();
}

var adbReverse = app.Services.GetRequiredService<AdbReverse>();
Shortcuts.Computer = app.Services.GetRequiredService<ComputerState>();
Shortcuts.OnLocked = cfgNow =>
{
    if (cfgNow.Display.LockPhoneWithShortcut)
    {
        _ = Task.Run(() => adbReverse.SleepPhonesAsync());
    }
};

{
    var settings = app.Services.GetRequiredService<ConfigStore>();
    Shortcuts.NotifySoundOn = () => settings.Get().Display.NotifySound;
    Shortcuts.SaveNotifySound = settings.SetNotifySound;
}

ControlDeck.MapState(app);
ControlDeck.MapLevels(app);
app.Services.GetRequiredService<ControlDeck>().RestoreEqualizer();
app.Services.GetRequiredService<ControlDeck>().RecoverSilenceSink();
app.MapPost("/api/controls/command/{kind}", async (string kind, string? id, string? op, int? value, bool? muted,
    string? lease, string? output, string? widget, HttpRequest req, ControlDeck deck, CancellationToken ct) =>
    Results.Json(await deck.Act(kind, id, op, value, muted, lease, ct, output, widget,
        req.Headers["X-PhoneBox-Device"].ToString())));
app.MapPost("/api/controls/capture", (ControlDeck deck) => Results.Json(deck.CaptureProfile()));
app.MapGet("/api/controls/task-output/{id}", (string id, ControlDeck deck) => Results.Text(deck.TaskOutput(id), "text/plain"));
app.MapGet("/api/controls/radio-logo", async (string? id, ControlDeck deck, HttpContext ctx, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(id)) return Results.NotFound();
    var logo = await deck.RadioLogoAsync(id, ct);
    if (logo is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = logo.Value.IsFallback ? "no-store" : "public, max-age=3600";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";
    return Results.Bytes(logo.Value.Bytes, logo.Value.Mime);
});
app.MapGet("/api/controls/spotify/state", async (SpotifyControl spotify, CancellationToken ct) => Results.Json(await spotify.Snapshot(ct)));
app.MapGet("/api/controls/spotify/library", async (string? view, string? id, int? page, SpotifyControl spotify, CancellationToken ct) =>
    Results.Json(await spotify.Library(view, id, page ?? 0, ct)));
// Free-account path: send Spotify search or a validated library URI to this computer's URL handler. This does not
// use the Premium-only Web API playback endpoints; the user may get Spotify or the browser, depending on their handler.
app.MapPost("/api/controls/spotify/open/{kind}", async (string kind, string? uri, string? query, SpotifyControl spotify, ConfigStore cfg, ControlDeck deck, CancellationToken ct) =>
{
    if (!SpotifyControl.LibraryShown(cfg.Get())) return Results.Ok(new { ok = false, error = SpotifyControl.NoLibraryWidget });
    Uri target;
    if (kind == "search")
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 160) return Results.Ok(new { ok = false, error = "Enter a search up to 160 characters" });
        target = new Uri("https://open.spotify.com/search/" + Uri.EscapeDataString(query.Trim()));
    }
    else
    {
        var prefix = kind switch { "playlist" => "spotify:playlist:", "track" => "spotify:track:", "episode" => "spotify:episode:", _ => "" };
        if (prefix.Length == 0 || uri is null || !uri.StartsWith(prefix, StringComparison.Ordinal)
            || !System.Text.RegularExpressions.Regex.IsMatch(uri[prefix.Length..], @"\A[A-Za-z0-9]{22}\z"))
            return Results.Ok(new { ok = false, error = "Invalid Spotify item" });
        if (!spotify.LibraryItemShown(kind, uri)) return Results.Ok(new { ok = false, error = SpotifyControl.LibraryGone });
        // Use Spotify's https deep link so it works through the platform's ordinary app/browser handler.
        target = new Uri($"https://open.spotify.com/{kind}/{uri[prefix.Length..]}");
    }
    try
    {
        await deck.RunWithMediaFocusAsync(token =>
        {
            token.ThrowIfCancellationRequested();
            FeedMonitor.OpenInBrowser(target);
            deck.StopAllRadios();
            return Task.FromResult(true);
        }, ct);
        // This confirms that the system URL handler accepted the launch request, not that Spotify itself began playback.
        return Results.Ok(new { ok = true, requested = true });
    }
    catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
    { return Results.Ok(new { ok = false, error = "Could not send the Spotify link to this computer" }); }
});
app.MapPost("/api/controls/spotify/action/{action}", async (string action, string? id, string? playlist, SpotifyControl spotify, ControlDeck deck, CancellationToken ct) =>
{
    var focus = action is "play-queued" or "playlist" or "play-playlist" or "play-track" or "play" or "next" or "prev";
    // pause waits behind a play that's still running, so the last tap wins; it doesn't stop the radios
    var res = focus || action == "pause"
        ? await deck.RunWithMediaFocusAsync(async token =>
        {
            var result = await spotify.Act(action, id, token, playlist);
            if (result.Ok && focus) deck.StopAllRadios();
            return result;
        }, ct)
        : await spotify.Act(action, id, ct);
    return Results.Json(res);
});
app.MapGet("/api/controls/plex/state", async (PlexControl plex, CancellationToken ct) => Results.Json(await plex.Snapshot(ct)));
app.MapPost("/api/controls/plex/action/{action}", async (string action, string? id, PlexControl plex, ControlDeck deck, CancellationToken ct) =>
{
    var focus = action is "play-queued" or "playlist" or "play" or "next" or "prev";
    // as for Spotify: pause waits behind a play that's still running, and doesn't stop the radios
    var res = focus || action == "pause"
        ? await deck.RunWithMediaFocusAsync(async token =>
        {
            var result = await plex.Act(action, id, token);
            if (result.Ok && focus) deck.StopAllRadios();
            return result;
        }, ct)
        : await plex.Act(action, id, ct);
    return Results.Json(res);
});
// settings page only (not in Lan.AllowedOverLan, not gated): Check connection and the playlist picker
app.MapGet("/api/controls/plex/check", async (PlexControl plex, CancellationToken ct) => Results.Json(await plex.Check(ct)));
app.MapGet("/api/controls/plex/playlists", async (PlexControl plex, CancellationToken ct) => Results.Json(await plex.Playlists(ct)));
app.MapGet("/api/controls/streamerbot/actions", async (string? port, ControlDeck deck, CancellationToken ct) => Results.Json(await deck.StreamerBot.List(port, ct)));
app.MapGet("/api/controls/spotify/connect", (SpotifyControl spotify) =>
{ try { return Results.Json(new { url = spotify.Begin(), redirectUri = spotify.RedirectUri }); } catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); } });
app.MapPost("/api/controls/spotify/disconnect", async (SpotifyControl spotify, CancellationToken ct) => { await spotify.Disconnect(ct); return Results.Ok(); });
app.MapGet("/api/controls/spotify/callback", async (string? state, string? code, SpotifyControl spotify, CancellationToken ct) =>
{
    try { return state is not null && code is not null && await spotify.Complete(state, code, ct)
        ? Results.Text("Spotify connected. Return to PhoneBox settings; this tab can be closed.", "text/plain")
        : Results.BadRequest("Spotify sign-in expired or was refused. Start again from desktop settings."); }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
        // say why (#1887): Spotify's own error, or the network failure; never the code or a token
        var reason = ex is IOException or HttpRequestException or TaskCanceledException or JsonException ? ex.Message : ex.GetType().Name;
        app.Logger.LogWarning("Spotify sign-in failed: {Reason}", reason);
        return Results.BadRequest($"Spotify sign-in failed: {reason}. Start again from desktop settings.");
    }
});
app.MapGet("/api/controls/obs", async (ObsMonitor obs, CancellationToken ct) => Results.Json(await obs.DeckSnapshot(ct)));
app.MapPost("/api/controls/obs/{action}", async (string action, string? id, int? value, bool? enabled, ObsMonitor obs, CancellationToken ct) =>
    Results.Json(await obs.DeckAct(action, id, value, enabled, ct)));
app.MapGet("/api/controls/radio-directory/countries", async (CancellationToken ct) =>
{
    try { return Results.Json(new { countries = await RadioBrowserDirectory.GetCountriesAsync(ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapGet("/api/controls/radio-directory/stations", async (string? country, int? limit, CancellationToken ct) =>
{
    try { return Results.Json(new { stations = await RadioBrowserDirectory.GetStationsByCountryAsync(country ?? "", limit ?? 40, ct) }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch (Exception ex) { return Results.Json(new { ok = false, error = ex is RadioDirectoryUnavailableException ? ex.Message : "Radio directory is temporarily unavailable." }, statusCode: StatusCodes.Status502BadGateway); }
});
app.MapPost("/api/controls/radio-directory/check", async (HttpRequest req, CancellationToken ct) =>
{
    var body = await req.ReadFromJsonAsync<RadioCheckRequest>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
    var results = await RadioBrowserDirectory.CheckStreamsAsync(body?.Stations ?? [], ct);
    return Results.Json(new { results });
});

// The panel in a desktop browser (the layout editor's live preview, /panel/) calls the API as /agent/api/..., the same
// path the phone uses; on the local port that is simply /api/... Routing runs after this, so it sees the new path.
// The browser panel (#41) runs the same panel on the Wi-Fi port, so there too while it is on; the gate then checks the
// rewritten path against the browser's own list (BrowserPanel.AllowedForBrowser).
app.Use((ctx, next) =>
{
    var browserPort = activeLanPort is { } wifi && ctx.Connection.LocalPort == wifi && configStore.Get().Lan.BrowserPanel;
    if ((ctx.Connection.LocalPort == Port || browserPort) && ctx.Request.Path.StartsWithSegments("/agent/api", out var rest))
        ctx.Request.Path = "/api" + rest;
    return next(ctx);
});

// How long each kind of request takes (GET /api/latency, local only), and a log line for the slow ones: tells a slow
// control action (osascript on a busy computer...) from a slow phone or network. The live stream is long by design.
var timings = new RequestTimings();
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/api/stream") || ctx.Request.Path == "/api/bridge/stream") { await next(ctx); return; }
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    try { await next(ctx); }
    finally
    {
        var ms = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // only a request that matched an endpoint (routing has run by now), so unknown paths cannot add rows
        if (RequestTimings.RouteOf(ctx.GetEndpoint(), ctx.Request.Method) is { } route)
        {
            timings.Add(route, ms);
            if (ms >= RequestTimings.SlowMs && ctx.Request.Method != "GET") app.Logger.LogInformation("slow request: {Route} took {Ms} ms", route, ms);
        }
    }
});
app.MapGet("/api/latency", () => Results.Json(timings.Summary()));

// OpenCode chat send for the panel, gated by the OpenCode switches (off by default): sending needs OpenCode.Chat and
// OpenCode.Sessions (the session must be one the monitor lists). The prompt rides a JSON body (about 16 KB), never the
// URL; the reply is not streamed here — it shows in the conversation view (OpenCodeConversation) on its next refresh.
// The POST answers one JSON: {ok:true} or {error:"code"} the panel translates. The body lives in OpenCodeChat so the
// tests can drive it with a fake source and transport.
app.MapPost("/api/opencode/chat", async (HttpContext ctx, ConfigStore cfg, SessionMonitor sessions, CancellationToken ct) =>
    await OpenCodeChat.ChatRoute(ctx, cfg, sessions.OpenCodeSource, ct));

// Security: who may reach what, by the port a request came in on (local, the phone's USB tunnel, the optional Wi-Fi
// port). See RequestGate.
// The browser panel's paired browsers (browsers.json, see BrowserPanel.cs) and the names a browser may use for this
// computer, read again every 30 seconds (listing the network adapters on every request would be slow).
var browserSessions = new BrowserSessions(Path.Combine(configDir, "browsers.json"), app.Logger);
var browserCodes = PairingCodes.ForBrowsers();
Tuple<long, IReadOnlySet<string>, LanConfig>? browserHosts = null;
IReadOnlySet<string> BrowserOwnHosts()
{
    var lan = configStore.Get().Lan;
    var cached = Volatile.Read(ref browserHosts);
    var now = Environment.TickCount64;
    if (cached is not null && cached.Item3 == lan && now - cached.Item1 < 30_000) return cached.Item2;
    var hosts = BrowserPanel.OwnHosts(lan, Lan.Addresses(lan.ExtraHosts));
    Volatile.Write(ref browserHosts, Tuple.Create(now, (IReadOnlySet<string>)hosts, lan));
    return hosts;
}
var gate = new RequestGate(Port, SameOrigins, usb, activeLanPort, configStore,
    ctx => ctx.Request.Method == "GET" && ctx.Request.Path == "/api/controls/spotify/callback"
        && app.Services.GetRequiredService<SpotifyControl>().HasPendingState(ctx.Request.Query["state"]),
    app.Logger, browserSessions, BrowserOwnHosts);
app.UseWebSockets();
app.UseRouting();
app.Use(gate.InvokeAsync);

// How a phone's request came: the screen's Wi-Fi switch applies to everything a Camera widget does with the screen
CameraRoute RouteOf(HttpRequest req)
{
    var port = req.HttpContext.Connection.LocalPort;
    return CameraFeeds.RouteOf(port, usb.Port, Port, port == usb.Port ? usb.SerialsOf(req.Headers.Authorization) : []);
}

app.Map("/api/trackpad", (HttpContext ctx, IHostApplicationLifetime life) =>
{
    var (port, https, method, path, origin, auth, deviceId) = (
        ctx.Connection.LocalPort, ctx.Request.IsHttps, ctx.Request.Method, ctx.Request.Path,
        ctx.Request.Headers.Origin.ToString(), ctx.Request.Headers.Authorization.ToString(),
        ctx.Request.Headers["X-PhoneBox-Device"].ToString());
    bool StillAuthorized() => port == Port || gate.PhoneAllowed(port, https, method, path, origin, auth, deviceId);
    return TrackpadHandler.HandleEndpoint(ctx, StillAuthorized, life.ApplicationStopping, RouteOf(ctx.Request));
});

app.MapGet("/api/controls/listen", async (HttpRequest req, HttpResponse response, string? widget, ControlDeck deck, CancellationToken ct) =>
{
    // a long stream: the gate only saw the request start, so a key revoked or Wi-Fi access turned off meanwhile ends it
    var (port, https, method, path, origin, auth, deviceId) = (
        req.HttpContext.Connection.LocalPort, req.IsHttps, req.Method, req.Path,
        req.Headers.Origin.ToString(), req.Headers.Authorization.ToString(), req.Headers["X-PhoneBox-Device"].ToString());
    bool StillAuthorized() => port == Port || gate.PhoneAllowed(port, https, method, path, origin, auth, deviceId);
    await deck.Listen(deviceId, widget, response, ct, StillAuthorized);
});

// ---------------------------------------------------------------- Wi-Fi pairing (local / USB only)
// The phone calls this through the USB tunnel and stores everything it needs to connect over Wi-Fi.
app.MapGet("/api/pair", (HttpRequest req, ConfigStore cfg) => PairData(req, cfg, gate, usb.Port, lanCert, lanCfg.Port));

// The MAC addresses of this computer's LAN adapters: the phone keeps them to wake this PC while the agent is not running.
app.MapGet("/api/wake/macs", () => Results.Json(new { macs = WakeOnLan.LocalMacs() }));

// Pairing without USB (see PairingCodes). Start and cancel are local only (settings page); the phone claims over Wi-Fi.
app.MapPost("/api/pair/start", (ConfigStore cfg, PairingCodes codes) =>
{
    var lan = cfg.Get().Lan;
    if (!lan.Enabled || lanCert is null)
        return Results.Json(new { enabled = false, configured = lan.Enabled });
    var (code, expiresAt, attempt) = codes.Start(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    var hosts = Lan.Addresses(lan.ExtraHosts);
    var fingerprint = Lan.Fingerprint(lanCert);
    var link = PairingCodes.Link(Environment.MachineName, fingerprint, lanCfg.Port, hosts, code);
    var apk = $"https://github.com/ersinkoc/phonebox/releases/download/v{AppPaths.Version}/PhoneBox-{AppPaths.Version}.apk";
    return Results.Json(new
    {
        enabled = true,
        pc = Environment.MachineName,
        hosts,
        port = lanCfg.Port,
        expiresAt,
        claims = codes.Claims,
        attempt,
        check = PairingCodes.Check(fingerprint),
        link,
        qr = PairingCodes.Svg(link),
        app = apk,
        appQr = PairingCodes.Svg(apk),
    });
});
app.MapPost("/api/pair/cancel", (long attempt, PairingCodes codes) => { codes.Cancel(attempt); return Results.Ok(); });
app.MapGet("/api/pair/status", (PairingCodes codes) => Results.Json(new { claims = codes.Claims }));
app.MapPost("/api/pair/claim", (HttpRequest req, ConfigStore cfg, PairingCodes codes) =>
    ClaimPairingAsync(req, cfg, codes, lanCert, lanCfg.Port, app.Logger));

// ---------------------------------------------------------------- browser panel (#41, see BrowserPanel.cs)
// Settings › Wi-Fi & Tailscale › Add a browser: a short one-time code and the addresses to open (local only: not on any
// phone list). The browser trades the code for its own key in a cookie at POST /api/pair/browser on the Wi-Fi port.
app.MapPost("/api/browsers/start", (ConfigStore cfg, bool? viewOnly) =>
{
    var lan = cfg.Get().Lan;
    if (!lan.Enabled || lanCert is null || !lan.BrowserPanel)
        return Results.Json(new { enabled = false, wifi = lan.Enabled && lanCert is not null, panel = lan.BrowserPanel });
    var (code, expiresAt, attempt) = browserCodes.Start(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), viewOnly == true);
    var urls = BrowserPanel.Urls(BrowserPanel.NormalizeHosts(lan.BrowserHosts).Concat(Lan.Addresses(lan.ExtraHosts)).Distinct(), lanCfg.Port);
    return Results.Json(new
    {
        enabled = true,
        code = BrowserPanel.DisplayCode(code),
        expiresAt,
        attempt,
        claims = browserCodes.Claims,
        urls,
        qr = urls.Count > 0 ? PairingCodes.Svg(urls[0]) : null,
        check = PairingCodes.Check(Lan.Fingerprint(lanCert)),
    });
});
app.MapPost("/api/browsers/cancel", (long attempt) => { browserCodes.Cancel(attempt); return Results.Ok(); });
app.MapGet("/api/browsers", () => Results.Json(new { claims = browserCodes.Claims, browsers = browserSessions.List() }));
app.MapPost("/api/browsers/{id}/access", (string id, bool viewOnly) =>
{
    var change = browserSessions.SetViewOnly(id, viewOnly);
    if (change == BrowserSessions.AccessChange.NoSuchBrowser) return Results.NotFound();
    var saved = change == BrowserSessions.AccessChange.Saved;
    app.Logger.LogInformation("browser panel: browser {Id} is now {Access}{Note}", id, viewOnly ? "view only" : "full control",
        saved ? "" : " (not saved: only until the agent restarts)");
    return Results.Json(new { saved });
});
app.MapPost("/api/browsers/{id}/revoke", (string id) =>
{
    if (!browserSessions.Revoke(id)) return Results.NotFound();
    app.Logger.LogInformation("browser panel: browser {Id} unpaired", id);
    return Results.Ok();
});
// The browser's claim (Wi-Fi port, no key: the gate let it through for this path only, same origin, 1 KB body).
app.MapPost(BrowserPanel.ClaimPath, (HttpRequest req, HttpResponse res, ConfigStore cfg) =>
    BrowserPanel.ClaimAsync(req, res, cfg, browserCodes, browserSessions, activeLanPort, app.Logger));
// The panel asks this first: 401 (from the gate) shows its pairing screen. On the local port (the live preview) it is
// simply there.
app.MapGet(BrowserPanel.SessionPath, (HttpRequest req) =>
    Results.Json(BrowserPanel.SessionAnswer(browserSessions, req.Cookies[BrowserPanel.CookieName], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())));

app.MapGet("/api/lan", (ConfigStore cfg) => Results.Json(new
{
    configured = cfg.Get().Lan.Enabled,
    active = lanCert is not null,
    port = lanCfg.Port,
    // with a port that could not be opened, only a new port (or turning Wi-Fi on again later) needs a restart
    restartNeeded = lanPortProblem is not null
        ? cfg.Get().Lan.Enabled && cfg.Get().Lan.Port != lanCfg.Port
        : cfg.Get().Lan.Enabled != (lanCert is not null) || (lanCert is not null && cfg.Get().Lan.Port != lanCfg.Port),
    portProblem = lanPortProblem,
    hosts = Lan.Addresses(cfg.Get().Lan.ExtraHosts),
    fingerprint = lanCert is null ? null : Lan.Fingerprint(lanCert),
    // a new saved local port applies at the next start too (the page then waits for it there); a development agent
    // keeps its --port
    localPortRestart = endpoint.FromArgument || cfg.Get().Port == Port ? (int?)null : cfg.Get().Port,
}));

app.MapGet("/api/update", (UpdateService upd, ConfigStore cfg, HttpRequest req) =>
    Results.Json(new { status = upd.Status(!RequestGate.IsIosApp(req.Headers)), auto = cfg.Get().Updates.Auto,
        installed = UpdateService.CanUpdateAgent, managedBy = PackageMarker.ManagedBy }));
// Settings › General: install the phone app on a phone that does not have it yet (local only).
app.MapPost("/api/phone/install", async (UpdateService upd) =>
    await upd.InstallAppAsync() is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › Phone connection › Wi-Fi ADB: pair with Wireless debugging and connect adb to it (local only, like the routes
// around it: not on the phone's allow-lists)
WifiAdb.Map(app);
app.MapPost("/api/update/check", async (UpdateService upd) => { await upd.CheckAsync(); return Results.Json(upd.Status()); });
// Settings › Updates › See changelog (local only, like the other update routes: not on the phone's allow-lists)
app.MapGet("/api/update/changelog", async (UpdateService upd, HttpRequest req, CancellationToken ct) =>
    await upd.ChangelogAsync(!RequestGate.IsIosApp(req.Headers), ct) is { } changelog
        ? Results.Json(changelog)
        : Results.Json(new { error = "Could not read the release notes from GitHub." }, statusCode: StatusCodes.Status502BadGateway));
app.MapPost("/api/update/apply", (UpdateService upd) => { _ = Task.Run(() => upd.ApplyAsync()); return Results.Accepted(); });
// The phone app updating itself over the paired link (#1274); see UpdateService.PhoneApkResult.
app.MapGet("/api/app/apk", (HttpRequest req, UpdateService upd) => UpdateService.PhoneApkResult(req, upd));

app.MapPost("/api/restart", (IHostApplicationLifetime life) =>
{
    AppRestart.Requested = true;
    life.StopApplication();
    return Results.Ok();
});

// ---------------------------------------------------------------- settings UI (browser)
app.MapGet("/", () =>
{
    using var s = AppPaths.Resource("settings.html")!;
    using var r = new StreamReader(s);
    return Results.Content(r.ReadToEnd(), "text/html; charset=utf-8");
});
// The phone's panel (embedded at build time) for the live preview in the layout editor, and for the browser panel on the
// Wi-Fi port while it is on (#41; the gate serves these files there without a session, see BrowserPanel).
app.MapGet("/panel/{*file}", (string? file, HttpRequest req) =>
{
    if (string.IsNullOrEmpty(file) && !req.Path.Value!.EndsWith('/')) return Results.Redirect("/panel/" + req.QueryString);
    file = string.IsNullOrEmpty(file) ? "index.html" : file;
    // index.html, main.js, style.css…, the widget modules in widgets/ and the font files in fonts/ (PanelFiles)
    if (PanelFiles.ContentType(file) is not { } type) return Results.NotFound();
    return AppPaths.Resource("www/" + file) is { } s ? Results.Stream(s, type) : Results.NotFound();
});
// The page that shares a browser tab with a Camera widget (Settings › General › Cameras › Share a tab); local port only
app.MapGet("/cast", (HttpRequest req) =>
{
    if (req.HttpContext.Connection.LocalPort != Port) return Results.NotFound();
    using var s = AppPaths.Resource("cast.html")!;
    using var r = new StreamReader(s);
    return Results.Content(r.ReadToEnd(), "text/html; charset=utf-8");
});
app.MapGet("/favicon.ico", () => AppPaths.Resource("phonebox.ico") is { } s ? Results.Stream(s, "image/x-icon") : Results.NotFound());
// Safari shows no icon from an ICO whose entries are PNG, as phonebox.ico's are: the settings page names this one first (#2201)
app.MapGet("/favicon-32.png", () => AppPaths.Resource("favicon-32.png") is { } s ? Results.Stream(s, "image/png") : Results.NotFound());

app.MapGet("/api/github/hosts", async (GitHubHosts hosts, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(GitHubHostsResponse.From(await hosts.RefreshAsync(ct), cfg.Get())));

// The version lets the settings page save only over what it loaded (X-Config-Version, see ConfigStore.Save).
app.MapGet("/api/settings", (HttpRequest req, ConfigStore cfg, HttpResponse res) =>
{
    var (config, version) = cfg.GetLive();
    var settings = JsonSerializer.SerializeToNode(config, ConfigStore.WriteOpts)!.AsObject();
    SettingsSecrets.RedactFor(settings, SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers));
    res.Headers["X-Config-Version"] = version.ToString(CultureInfo.InvariantCulture);
    res.Headers["X-GitHub-Wanted"] = GitHubMonitor.WantedBy(config) ? "1" : "0";
    return Results.Text(settings.ToJsonString(ConfigStore.WriteOpts), "application/json; charset=utf-8");
});

// What the settings file holds that the agent could not use: values of the wrong type it left out (ConfigLoad), and
// whether an earlier file that could not be read, or only in part, is kept next to it (ConfigStore.UnreadableCopy).
// Paths and line numbers only, never a value, and only to the settings page on this computer: not over Wi-Fi, not to
// the phone or a browser panel.
app.MapGet("/api/settings/file", (HttpRequest req, ConfigStore cfg) =>
{
    if (!SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers)) return Results.NotFound();
    var why = cfg.WhyUnreadable;
    return Results.Json(new
    {
        unreadable = why is { } w ? new { setting = w.Setting, line = w.Line } : null,
        ignored = cfg.Ignored.Select(i => new { path = i.Path, line = i.Line, expected = i.Expected, entry = i.Entry }),
        kept = File.Exists(cfg.UnreadableCopy) ? Path.GetFileName(cfg.UnreadableCopy) : null,
    });
});

app.MapPut("/api/settings", async (HttpRequest req, ConfigStore cfg, ControlDeck deck, PhotoFrame photos, CameraFeeds cameras, BambuCamera bambuCameras, ShortcutIconUploads icons, OutputIcons outputIcons, PagePictures pagePictures, ILogger<Program> log, CancellationToken ct) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    using var r = new StreamReader(req.Body);
    long? expected = long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null; // scripts may leave it out
    var body = await r.ReadToEndAsync();
    var current = cfg.GetLive().Config;
    var dshWasOn = current.Dsh.PhoneApprovals;
    // a bad port would otherwise turn into 8765 without a word, a taken one would stop the agent at its restart, and one
    // equal to the Wi-Fi port would leave Wi-Fi off. The agent's own listeners are not checked: the Wi-Fi port, which the
    // same save may move, is checked against the new local port below
    List<int> ours = [Port, current.Port, usb.Port];
    if (activeLanPort is { } lanPort) ours.Add(lanPort);
    if (AgentEndpoint.SaveError(body, ours, p => Lan.PortProblem(p, IPAddress.Loopback),
            p => ListeningPorts.ProgramOn(IPAddress.Loopback, p)) is { } portError)
        return Results.BadRequest(new { error = portError });
    // both apply at the next start: a save that moves the local port may give its old one to Wi-Fi
    var nextLocalPort = endpoint.PortAfterRestart(body);
    if (LanPortCollidesWithLocal(body, nextLocalPort))
        return Results.BadRequest(new { error = $"Wi-Fi port cannot be the same as the local port ({nextLocalPort})" });
    // the keys, tokens and trusted phones a save without them keeps, and the checks that read them: checked here against
    // the settings read now, so a bad save is refused before anything waits on the commit lock, and done again under it
    var first = SettingsSave.Prepare(body, current);
    if (first.Error is { } prepareError) return Results.BadRequest(new { error = prepareError });
    string? steamId = null;
    if (first.Steam is { } lookup)
    {
        try { steamId = await SteamMonitor.ResolveAccountId(lookup.Profile, lookup.ApiKey, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return Results.BadRequest(new { error = SteamMonitor.Redact(SteamMonitor.UserError(ex), lookup.ApiKey) }); }
    }
    string? err;
    long savedVersion;
    AgentConfig? proposed;
    lock (IconCommit)
    {
        var pagesBefore = cfg.Get().Pages.Select(p => p.Id).ToList();
        // the stored keys are read again here: a save that ended while this one waited (another tab, a script, a phone
        // blocked) keeps what it wrote, instead of getting the settings read above back
        (err, savedVersion, proposed) = SettingsSave.Commit(cfg, body, expected, steamId,
            // a script's save never replaces a file that could not be read
            settingsPage: SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers));
        if (err is null)
        {
            outputIcons.Cleanup(cfg.Get());
            // a removed page's picture goes with it, even when a new page in the same save is given its freed id
            pagePictures.SettingsSaved(pagesBefore,
                (proposed?.Pages ?? []).Where(p => p is not null).Select(p => ConfigStore.ExplicitPageId(p.Id)).Where(id => id != ""),
                () => cfg.Get().Pages.Select(p => p.Id));
        }
    }
    if (err == ConfigStore.Conflict) return Results.Json(new { error = err }, statusCode: StatusCodes.Status409Conflict);
    if (err is not null) return Results.BadRequest(new { error = err });
    if (!dshWasOn && cfg.Get().Dsh.PhoneApprovals)
    {
        DshBridgeDiscovery.Write(configDir, Port);
        DshPlugin.RefreshExtractedBundle();
    }
    deck.StopDisabledControls();
    photos.SettingsSaved();
    cameras.SettingsSaved();
    bambuCameras.SettingsSaved();
    deck.ReconcileRadios(waitForGate: true);
    icons.Cleanup(() => cfg.Get().Shortcuts.Select(s => s.Id)); // drop uploads for shortcuts that got deleted
    ShortcutIcons.ClearHasIconCache();
    log.LogInformation("settings saved");
    return Results.Ok(new { version = savedVersion.ToString(CultureInfo.InvariantCulture) });
});

// Narrow write paths for the phone. This one changes only the text of a Note widget (NoteEdit); the three below change
// only a Discord widget's favourites, an All apps widget's favourites and a Checklist widget's items.
// The text travels in the query string: the Android proxy forwards no request body.
app.MapPost("/api/widget/{pageId}/{widgetId}/note", (string pageId, string widgetId, string? text, string? version, ConfigStore cfg) =>
{
    long? expected = long.TryParse(version, out var v) ? v : null;
    // the same lock as the settings save and the icon commits, so an icon upload can't report a version that
    // already holds a Note edit it never checked
    NoteEdit.Result r;
    lock (IconCommit) r = NoteEdit.Apply(cfg, pageId, widgetId, text, expected);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version }),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});

// Another narrow write: a Discord widget's favourite servers and voice channels. Only an id the agent itself
// reported, only into that widget's two lists (DiscordFavorites). Query string only, like the note above.
app.MapPost("/api/widget/{pageId}/{widgetId}/discord-favorite", (string pageId, string widgetId, string? kind, string? id, bool? on, string? version, ConfigStore cfg, DiscordMonitor dc) =>
{
    // always over the settings the phone has loaded, never over whatever is current
    if (!long.TryParse(version, out var expected)) return Results.BadRequest(new { error = "version is missing" });
    DiscordFavorites.Result r;
    lock (IconCommit) r = DiscordFavorites.Apply(cfg, pageId, widgetId, kind, id, on ?? true, dc.Knows, expected);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version }),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});

// The same for an All apps widget's favourites: only an app of the agent's own scan, only into that widget's
// "Apps shown first" list (AppFavorites). Query string only.
app.MapPost("/api/widget/{pageId}/{widgetId}/app-favorite", (string pageId, string widgetId, string? id, bool? on, string? version, ConfigStore cfg, AppCatalog apps) =>
{
    if (!long.TryParse(version, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected)) return Results.BadRequest(new { error = "version is missing" });
    apps.List(); // a first scan happens before the lock, not under it
    AppFavorites.Result r;
    lock (IconCommit) r = AppFavorites.Apply(cfg, pageId, widgetId, id, on ?? true, apps.Find, expected);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version, pinned = r.Pinned }),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});

// The last narrow write: one item of a Checklist widget added, renamed or removed (ChecklistEdit), only into that
// widget's items. Query string only, like the note above; a rename or remove names the item by its index and its text.
app.MapPost("/api/widget/{pageId}/{widgetId}/checklist", (string pageId, string widgetId, string? op, string? index, string? text, string? expect, string? version, ConfigStore cfg) =>
{
    // always over the settings the phone has loaded, never over whatever is current: no version is refused (ChecklistEdit)
    long? expected = long.TryParse(version, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    ChecklistEdit.Result r;
    lock (IconCommit) r = ChecklistEdit.Apply(cfg, pageId, widgetId, op, index, text, expect, expected);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version, items = r.Items }),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});

// A card resized on the phone (PlaceEdit, #1831): only that widget's w and h (its x and y must stay), checked against the
// grid, the widget's minimum size and the other cards; refused while Settings › Display has the switch off. Query string
// only, like the writes above. Over Wi-Fi it needs the paired key like every path under /api/widget, and a browser panel
// never gets it (BrowserPanel.AllowedForBrowser).
app.MapPost("/api/widget/{pageId}/{widgetId}/place", (string pageId, string widgetId, string? x, string? y, string? w, string? h, string? bx, string? by, string? bw, string? bh, string? version, ConfigStore cfg, PluginStore plugins) =>
{
    long? expected = long.TryParse(version, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    PlaceEdit.Result r;
    lock (IconCommit) r = PlaceEdit.Apply(cfg, pageId, widgetId, x, y, w, h, expected, PlaceEdit.ParseBase(bx, by, bw, bh), plugins.MinSize);
    return r.Status switch
    {
        200 => Results.Ok(new { version = r.Version, place = r.Place }),
        403 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status403Forbidden),
        404 => Results.NotFound(new { error = r.Error }),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };
});

app.MapPost("/api/shortcuts/test", async (HttpRequest req, ConfigStore cfg, PushStore push, AudioControl audio, ILogger<Program> log) =>
{
    if (req.ContentType?.StartsWith("application/json") != true) return Results.StatusCode(415);
    var sc = await req.ReadFromJsonAsync<PhoneBox.Agent.Shortcut>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    if (sc is null || string.IsNullOrWhiteSpace(sc.Cmd)) return Results.BadRequest(new { error = "command is empty" });
    // the same pushed values and audio state as a phone run, so a macro's nested toggles pick the same command
    var err = Shortcuts.Execute(sc, log, cfg.Get(), push: push, audio: audio);
    return err is null ? Results.Ok() : Results.BadRequest(new { error = err });
});

app.MapGet("/api/info", (AdbReverse adb, ConfigStore cfg, SystemMonitor monitor, RtssMonitor rtss, AdbAutoConnect wifiAdb) => Results.Json(new
{
    version = AppPaths.Version,
    os = AppPaths.Os,
    sensors = new { lhm = monitor.LhmStatus, source = monitor.SensorSource, rapl = monitor.RaplStatus, raplRule = monitor.RaplRuleExists },
    fps = new { source = RtssMonitor.ActiveSource(cfg.Get()), rtss = rtss.Info() },
    configPath = cfg.Path,
    logPath = AppPaths.LogPath,
    adb = AdbReverse.FindAdb(cfg.Get().AdbPath),
    // USB (adb) or a live stream from the phone in the last few seconds, which covers Wi-Fi / Tailscale too
    connected = ApprovalStore.LinkVia(adb.Connected) is not null,
    via = ApprovalStore.LinkVia(adb.Connected),
    devices = adb.AllDevices,
    // one entry per phone with its name (the name set on the phone, else its model), read in the background (#951)
    deviceEntries = adb.DeviceEntries().Select(e => new { serial = e.Serial, serials = e.Serials, name = e.Name, model = e.Model, hw = e.Hw }),
    unauthorized = adb.Unauthorized,
    // USB phones that wait for Trust on this computer, with the name and model they report (shown as plain text)
    untrusted = adb.UntrustedEntries().Select(e => new { serial = e.Serial, name = e.Name, model = e.Model }),
    // the phones remembered for Wi-Fi ADB, each with how its automatic reconnect is doing
    wifiAdb = wifiAdb.Snapshot(),
    appMissing = adb.MissingApp,
    usbProblem = adb.UsbProblem,
    webviewProblem = WebViewDoctor.DiagnoseRecent(PhoneRegistry.All(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
    // the clipboard bridge is on but macOS gives the agent no text (its paste privacy setting): the card says so
    bridgeRefused = app.Services.GetService<ClipboardBridge>()?.Refused ?? false,
}));

// Quotes for the Stocks widget: the watchlist comes from Config.Stocks.
app.MapGet("/api/stocks", (StockService stocks, ConfigStore cfg) =>
{
    if (!cfg.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "stocks")) return Results.NotFound();
    var (quotes, updated, error) = stocks.Snapshot();
    return Results.Json(new { quotes, updated, error });
});
// Intraday minute prices for one symbol (the Stocks widget's chart mode).
app.MapGet("/api/stocks/minutes", async (StockService stocks, ConfigStore cfg, string? code) =>
{
    if (!cfg.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "stocks" && w.Str("mode") == "chart")) return Results.NotFound();
    var (points, prev, date, updated, error) = await stocks.MinutesAsync(code ?? "");
    return points is null
        ? Results.Json(new { error = error ?? "no data" }, statusCode: 404)
        : Results.Json(new { points, prevClose = prev, date, updated, error });
});

// Guba (East Money stock forum) latest posts for one stock code, e.g. "002317".
app.MapGet("/api/guba", async (ConfigStore cfg, string? code, int? count) =>
{
    if (code is null || !cfg.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "guba"
        && (w.Str("code") ?? "002317").Trim() == code)) return Results.NotFound();
    var (posts, updated, error) = await GubaFeed.LatestAsync(code, count ?? 10);
    return posts is null
        ? Results.Json(new { error = error ?? "no data" }, statusCode: 404)
        : Results.Json(new { posts, updated, error });
});

// Phone mic status for the settings page and scripts (local port only: not a phone path, see Lan.AllowedOverLan).
app.MapGet("/api/phone-mic", (PhoneMic mic) => Results.Json(new { mic = mic.Snapshot() }));
app.MapPost("/api/phone-mic/mute", (bool? muted, PhoneMic mic) =>
{
    if (muted is null) mic.Toggle(); else mic.SetMuted(muted.Value);
    return Results.Json(new { muted = mic.Muted });
});
// Set up: the only way the mic starts (the user presses it in the settings page; local port only).
app.MapPost("/api/phone-mic/setup", async (ConfigStore cfg, CancellationToken ct) =>
{
    if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return Results.Json(new PhoneDeviceSetup.Result(false, "The phone mic needs Windows or Linux."));
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
    Task<byte[]> Download(string url, CancellationToken t) => PhoneDeviceSetup.DownloadAsync(http, url, t);
#if WINDOWS
    var r = await PhoneDeviceSetup.SetupMicAsync(cfg, PhoneDeviceSetup.PlaybackDevices, Download, ct);
#else
    var r = await PhoneDeviceSetup.SetupLinuxMicAsync(cfg, PipeWireMic.Problem, Download, ct);
#endif
    return Results.Json(r);
});
app.MapPost("/api/phone/open", async (AdbReverse adb) => { await adb.OpenPanelAsync(); return Results.Ok(); });

// Widget types and page templates for the settings page's layout editor.
// Plugins (#40, stage 1; docs/PLUGINS-DESIGN.md): /api/plugins/* is managed from the settings page only. None of it is in
// Lan.AllowedOverLan or the USB link's list, and the filter answers 404 on any other port as well. GET /api/plugin (the
// bundle of a plugin that is on and used) is the one route the phone's ports serve.
PluginApi.Map(app, Port);
// Trust and Ignore for a USB phone that waits (Settings › Phone connection): the local port only
UsbTrustApi.Map(app, Port);
// read the plugin folders at start, so a plugin changed while the agent was stopped is switched off now
_ = app.Services.GetRequiredService<PluginStore>();

// the built-in widgets, then those of the plugins that are switched on (#40)
app.MapGet("/api/catalog", (PluginStore plugins, ConfigStore config) => Results.Text(PluginCatalog.Json(plugins, config.Get()),
    "application/json; charset=utf-8"));

// ---------------------------------------------------------------- webhook API: push data and events into the panel
// POST /api/push/{key}       body: JSON or plain text (or ?value=); optional ?ttl=seconds. Shown by "push" widgets.
// DELETE /api/push/{key}     removes a value; GET /api/push lists them.
// POST /api/notify           {"title","text","level":"info|ok|warn|error","vibrate":true,"sound":true|false|"<tone>","page":"<page id>","seconds":5} or plain text
//                            spoken: {"speak":true|"<other words>","lang":"en-US","audio":"<voice clip id>"} (only with display.notifySpeak on), or {"stopSpeaking":true}
// POST /api/goto/{page}      switches the phone to a page (id, or 1-based number)
// POST /api/goto/next|prev   switches the phone to the next or previous page; the phone resolves it (#616)
// POST /api/refresh          refreshes quotas/GitHub now and makes the phone reload its settings and data; ?reload=1 reloads the whole panel
app.MapGet("/api/push", (PushStore push) => Results.Json(new { version = push.Version, items = push.Snapshot() }));
app.MapGet("/api/push/{key}", (string key, PushStore push) => push.Get(key) is { } item ? Results.Json(item) : Results.NotFound());
app.MapMethods("/api/push/{key}", ["POST", "PUT"], async (string key, int? ttl, HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    error = push.Set(key, data!.Value, ttl);
    return error is null ? Results.Json(new { ok = true, key, version = push.Version }) : Results.BadRequest(new { error });
});
app.MapDelete("/api/push/{key}", (string key, PushStore push) => push.Remove(key) ? Results.Ok() : Results.NotFound());
app.MapDelete("/api/push", (PushStore push) => { push.Clear(); return Results.Ok(); });

app.MapPost("/api/notify", async (HttpRequest req, PushStore push) =>
{
    var (data, error) = await PushStore.ReadBody(req);
    if (error is not null) return Results.BadRequest(new { error });
    var d = data!.Value;
    var payload = d.ValueKind == JsonValueKind.Object ? d : JsonSerializer.SerializeToElement(new { text = d.ToString() });
    if (!IsNotification(payload)) return Results.BadRequest(new { error = "give a text or a title" });
    // Remove source property to prevent spoofing - source is set by the agent for computer notifications
    payload = PushStore.ScrubSource(payload);
    return Results.Json(push.Emit("notify", payload));
});

// ?countdown=0 switches at once; otherwise the phone counts down like for a rule. ?device=<id>, once per phone, switches
// only those phones (Open on phone in the settings, #1320); without it every phone switches.
app.MapPost("/api/goto/{page}", (string page, int? countdown, HttpRequest req, PushStore push) =>
{
    var count = countdown is { } c ? Math.Clamp(c, 0, 30) : (int?)null;
    var devices = PanelEvent.DeviceIds(req.Query["device"]);
    return Results.Json(push.Emit("goto", devices is null
        ? JsonSerializer.SerializeToElement(new { page, countdown = count })
        : JsonSerializer.SerializeToElement(new { page, countdown = count, devices })));
});

// "next" and "prev" are relative: only the phone knows which page it shows, and it clamps at the edges (#616).
// The payload carries a "step" field, not a "page": a page id called "next" must keep meaning that page.
app.MapPost("/api/goto/next", (PushStore push) => Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { step = "next" }))));
app.MapPost("/api/goto/prev", (PushStore push) => Results.Json(push.Emit("goto", JsonSerializer.SerializeToElement(new { step = "prev" }))));

// text, not a bool: a bool takes only "true" and answers ?reload=1, the form the guide and the settings page use, with 400
app.MapPost("/api/refresh", (string? reload, PushStore push, QuotaMonitor quotas) =>
{
    quotas.RefreshRequested(); // whether something reads the quotas now, before the loop wakes
    Wake.Now();
    return Results.Json(push.Emit(reload is "1" or "true" ? "reload" : "refresh"));
});

// ---------------------------------------------------------------- phone panel API
// phoneMicCaptured: the asking phone is the one the phone mic records (PhoneMicCaptured), the only one told to hold its
// Bluetooth headset's call link
object State(IServiceProvider sp, long? ev, bool includeAndroid = true, string? device = null, bool phoneMicCaptured = false)
{
    var upd = sp.GetRequiredService<UpdateService>();
    var push = sp.GetRequiredService<PushStore>();
    // Take one snapshot per frame and keep each potentially blocking read guarded (#2139).
    var cfgStore = sp.GetRequiredService<ConfigStore>();
    var cfgNow = StateParts.Read("config", () => cfgStore.Get());
    var deck = sp.GetRequiredService<ControlDeck>();
    var mediaNow = StateParts.Read("media", () => deck.EffectiveMedia(sp.GetRequiredService<MediaMonitor>().Peek()));
    var audioControl = sp.GetRequiredService<AudioControl>();
    var audioNow = StateParts.Read("audio", () => audioControl.Snapshot());
    var zoneNow = LocalZone.Now();
    return new
    {
        // the parts that call into Windows, a sound server or another lock go through StateParts: one that never returns is
        // left out of later frames instead of stopping every stream (#2139)
        update = StateParts.Read("update", () => upd.Status(includeAndroid) is { } u && (u.AppUpdate || u.AgentUpdate) ? new { latest = u.Latest, app = u.AppUpdate, agent = u.AgentUpdate, wifiApk = includeAndroid && upd.WifiApk } : null),
        ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        utcOffset = zoneNow.Minutes, // for the panel's times of day, when they follow this computer's time zone (#2272)
        utcOffsetNext = zoneNow.Next, // and when the clocks change next, for an event after that
        host = Environment.MachineName,
        os = AppPaths.Os,
        gestures = KeySender.GesturesWork, // the Trackpad vibrates for a gesture only where one does something (#2286)
        touchpadScroll = KeySender.TouchpadScrollWorks, // two-finger scroll goes through a touchpad: the phone doesn't coast (#2313)
        cfgVersion = cfgStore.CachedVersion.ToString(), // from the stat cache: no stat per frame (#1620)
        pushVersion = push.Version,
        agentVersion = AppPaths.Version, // read-only: the overview shows it beside the app's own when the two differ (#2199)
        evSeq = push.Seq,
        events = ev is { } since ? push.Since(since).Where(e => e.Reaches(device)).ToList() : [],
        pc = sp.GetRequiredService<SystemMonitor>().Read(), // a panel reads it: GPU data is wanted (#1474)
        rtss = StateParts.Read("rtss", () => cfgNow is not null && RtssMonitor.WidgetShown(cfgNow) ? sp.GetRequiredService<RtssMonitor>().Snapshot() : null),
        // the last reading only: a widget that shows the media asks for fresh ones through GET /api/media (#523)
        media = mediaNow,
        audio = audioNow,
        // the playing app's own volume for Now Playing (null: no mixer session of its own, the row shows 'audio')
        mediaAudio = StateParts.Read("mediaAudio", () => deck.MediaAppAudio(mediaNow)),
        ping = sp.GetRequiredService<PingMonitor>().Snapshot(),
        rules = sp.GetRequiredService<RuleEngine>().Active(),
        rulesPaused = sp.GetRequiredService<RuleEngine>().PausedUntil(),
        privacy = sp.GetRequiredService<PrivacyMonitor>().Snapshot(),
        obs = sp.GetRequiredService<ObsMonitor>().Snapshot() is { Connected: true } o ? new { o.Streaming, o.Recording, o.RecordPaused } : null,
        toggles = StateParts.Read("toggles", () => cfgNow is null ? null : Shortcuts.States(cfgNow, push, audioControl, () => audioNow)),
        cycles = StateParts.Read("cycles", () => cfgNow is null ? null : Shortcuts.CycleStates(cfgNow)),
        phoneMic = StateParts.Read("phoneMic", () => sp.GetRequiredService<PhoneMic>().PhoneState(phoneMicCaptured)),
        // Windows "follow the computer lock": while the session is locked, a panel with Standby on lets go of its screen hold
        sessionLocked = WindowsSessionState.Locked,
    };
}

// Upcoming calendar events (Agenda widget); the feed URLs stay here.
app.MapGet("/api/calendar", (CalendarMonitor cal) => Results.Json(cal.Snapshot()));
// The calendars of this Mac, for Settings › Calendars: the click that lists them may let macOS ask for access. Local only (not on
// the Wi-Fi allow-list): the phone never sees calendar names it was not given.
app.MapPost("/api/calendars/mac", async (IServiceProvider services, CancellationToken ct) =>
    Results.Json(services.GetService<IMacCalendars>() is { } mac ? await mac.ListAsync(ask: true, ct) : MacCalendarSource.NotHere));

// Headlines for the Feeds widget; the feed and article addresses stay here, the phone opens an article by its id.
app.MapGet("/api/feeds", (FeedMonitor feeds) =>
{
    var s = feeds.Snapshot();
    return Results.Json(new { s.Items, s.Updated, s.Errors, canOpen = feeds.OpenAllowed() });
});
// Photo frame: ids of the photos in the chosen folder, then one (scaled-down) photo at a time by id.
app.MapGet("/api/photos", (PhotoFrame photos) =>
{
    var (ids, error, scanning) = photos.List();
    return Results.Json(new { ids, error, scanning });
});
app.MapGet("/api/photos/{id}", async (string id, PhotoFrame photos, HttpResponse res, CancellationToken ct) =>
{
    var (bytes, type, error) = await photos.Get(id, ct);
    if (bytes is null) return Results.Json(new { error }, statusCode: 404);
    res.Headers.CacheControl = "private, max-age=86400";
    return Results.File(bytes, type!);
});
// The caption of one photo for the asking widget ("widget=pageId/widgetId"): its file name without folder or extension,
// only while that widget is on an enabled page this phone shows with "Show the file name" on (off by default); null otherwise.
app.MapGet("/api/photos/{id}/name", (string id, string? widget, HttpRequest req, HttpResponse res, PhotoFrame photos) =>
{
    res.Headers.CacheControl = "no-store";
    return Results.Json(new { name = photos.NameOf(id, req.Headers["X-PhoneBox-Device"].ToString(), widget) });
});
// Camera widget: the latest picture of the camera a widget shows, as a JPEG. Pulling a camera starts with these requests
// and stops a few seconds after the last one; without a fresh picture the answer is a state, never an older picture.
// "fresh" is read as text, not bound as a bool: a value the bool binder can't parse ("1") would answer 400 instead
app.MapGet("/api/camera", (string? widget, string? fresh, string? screen, int? display, HttpRequest req, HttpResponse res, CameraFeeds cameras) =>
{
    // the screen goes over Wi-Fi only when allowed (#1131): the port says the route, and on the adb tunnel the phone's own
    // key says whether it is on a cable or on Wireless debugging. An iPhone's USB link arrives on the Wi-Fi port
    // (IosUsbBridge), so it counts as Wi-Fi here, the stricter side
    var port = req.HttpContext.Connection.LocalPort;
    var route = CameraFeeds.RouteOf(port, usb.Port, Port, port == usb.Port ? usb.SerialsOf(req.Headers.Authorization) : []);
    // "screen=1": the panel shows the Screen sign over this camera's pictures, so it may be sent the screen (and only then)
    var (status, jpeg, state) = cameras.Frame(req.Headers["X-PhoneBox-Device"].ToString(), widget, fresh is "true" or "1", route, screenSign: screen is "1",
        display: Math.Max(display ?? 0, 0));
    res.Headers.CacheControl = "no-store";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    if (status == 204) return Results.NoContent(); // no newer picture than the one this widget has
    return jpeg is null ? Results.Json(new { state }, statusCode: status) : Results.Bytes(jpeg, "image/jpeg");
});
// The screen as live H.264 for the enlarged picture of a Camera widget that controls it, under the rules of /api/camera
app.MapGet("/api/camera/video", async (string? widget, string? screen, int? display, int? quality, string? format, HttpRequest req, HttpResponse res,
    ScreenVideo video, CancellationToken ct) =>
{
    var route = RouteOf(req);
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    // like the pictures: only a panel that shows the Screen sign is sent the screen
    var (status, state) = screen is "1" ? video.Allowed(device, widget, route) : (409, "screen-changed");
    if (status != 200) { res.StatusCode = status; await res.WriteAsJsonAsync(new { state }, ct); return; }
    // asked again while it plays, like the live stream: a disconnected phone gets no further frame
    var (port, https, method, path, origin, auth) = (req.HttpContext.Connection.LocalPort, req.IsHttps, req.Method, req.Path,
        req.Headers.Origin.ToString(), req.Headers.Authorization.ToString());
    bool StillAuthorized() => port == Port || gate.PhoneAllowed(port, https, method, path, origin, auth, device);
    await video.Stream(res, device, widget, route, Math.Max(display ?? 0, 0), Math.Clamp(quality ?? 0, 0, ScreenVideo.Levels.Length - 1),
        StillAuthorized, ct, flv: format is "flv");
});
// How many displays a Camera widget on this computer's screen can switch between, and their sizes
app.MapGet("/api/camera/displays", (string? widget, HttpRequest req, ConfigStore cfg) =>
{
    var c = cfg.Get();
    if (!CameraFeeds.Controls(c, PanelWidgets.Find(c, req.Headers["X-PhoneBox-Device"].ToString(), widget, CameraFeeds.WidgetType), RouteOf(req)))
        return Results.NotFound();
    return Results.Json(new { displays = DisplayLayout.All().Select(d => new { w = d.Width, h = d.Height }) });
});
// A browser tab shared as a camera: the /cast page on this computer sends its pictures here (a JPEG body), or an empty
// body to ask whether a Camera widget wants that tab now. Local port only (not in Lan.AllowedOverLan): the pictures
// come from this computer's own browser, where the user picked the tab in the browser's own sharing prompt
app.MapPost("/api/camera/tab", async (string? id, HttpRequest req, CameraFeeds cameras, CancellationToken ct) =>
{
    if (req.HttpContext.Connection.LocalPort != Port) return Results.NotFound();
    if (req.ContentLength > CameraFeeds.MaxTabFrame) return Results.StatusCode(413);
    byte[]? jpeg = null;
    if (req.ContentLength is null or > 0)
    {
        using var buf = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int n;
        while ((n = await req.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buf.Length + n > CameraFeeds.MaxTabFrame) return Results.StatusCode(413);
            buf.Write(chunk, 0, n);
        }
        if (buf.Length > 0) jpeg = buf.ToArray();
    }
    var (status, wanted) = cameras.PushTab(id, jpeg);
    return Results.Json(new { wanted }, statusCode: status);
});
// The browser-tab cameras, for a browser extension the user listed in the camera settings (local port only, like the pictures)
app.MapGet("/api/camera/tabs", (HttpRequest req, CameraFeeds cameras) =>
    req.HttpContext.Connection.LocalPort != Port ? Results.NotFound() : Results.Json(cameras.TabSources()));
// Settings › General › Cameras › a camera's row: the ONVIF cameras on the network, and one camera's streams. Only for the
// settings page on this computer (not in Lan.AllowedOverLan either). The login in the body is used for that request and
// kept nowhere.
app.MapPost("/api/onvif/search", async (HttpRequest req, CancellationToken ct) =>
    SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers)
        ? Results.Json(new { cameras = await Onvif.DiscoverAsync(ct) }) : Results.NotFound());
app.MapPost("/api/onvif/streams", async (OnvifRequest body, HttpRequest req, CancellationToken ct) =>
{
    if (!SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers)) return Results.NotFound();
    var (streams, error) = await Onvif.StreamsAsync(body, ct);
    return Results.Json(new { streams, error });
});
app.MapPost("/api/feeds/open", (string? id, FeedMonitor feeds) =>
    feeds.Open(id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// Docker / Podman containers (Docker widget); start / stop / restart only if a widget allows it.
app.MapGet("/api/docker", async (DockerMonitor docker, CancellationToken ct) =>
    Results.Json(new { snapshot = await docker.SnapshotAsync(ct), control = docker.ControlAllowed() }));
app.MapPost("/api/docker/{id}/{action}", async (string id, string action, DockerMonitor docker) =>
    await docker.ActAsync(id, action) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// Home Assistant (widget): states of the entities the widgets list, and switching those a widget allows.
app.MapGet("/api/ha/states", async (string? ids, HomeAssistant ha) =>
    Results.Json(await ha.StatesAsync((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))));
app.MapPost("/api/ha/toggle/{id}", async (string id, HomeAssistant ha) =>
    await ha.ToggleAsync(id) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › General › Ping & network: the connected adapters to pick from (local only, not on the Wi-Fi list)
app.MapGet("/api/network/adapters", (ConfigStore cfg) => Results.Json(SystemMonitor.Adapters(cfg.Get().Ping.Adapters)));

// Settings › widget › Sensor: every LibreHardwareMonitor sensor to pick from (local only, not on the Wi-Fi list)
app.MapGet("/api/sensors", async (SystemMonitor pc, CancellationToken ct) => Results.Json(new { sensors = await pc.ListSensorsAsync(ct) }));

// Settings › widget › Home Assistant entities: the picker's list (local only, not on the Wi-Fi allow-list)
app.MapGet("/api/ha/entities", async (HomeAssistant ha) => Results.Json(await ha.ListEntitiesAsync()));
// Settings › widget › Home Assistant dashboard: the dashboards and views to pick from (local only, like the entities)
app.MapGet("/api/ha/dashboards", async (HomeAssistant ha) => Results.Json(await ha.ListDashboardsAsync()));
// Settings › General › Home Assistant › Test (local only)
app.MapPost("/api/ha/test", async (HomeAssistantConfig body) =>
    Results.Json(new { result = await HomeAssistant.TestAsync(body.Url ?? "", body.Token ?? "") }));

// MQTT (Settings › General › MQTT): the connection's state, and a one-off test with the settings on the page. Both are
// local only (not on the Wi-Fi allow-list in Lan.cs): no phone widget reads the state yet. Neither answers with the broker's
// address, the user name, the password or an error's text, only a fixed kind of error.
app.MapGet("/api/mqtt/status", (MqttConnection mqtt) => Results.Json(mqtt.Status));
// An MQTT widget's action: the id, and for a slider a number; the message itself is set in the settings (MqttActions)
app.MapPost("/api/mqtt/action/{id}", async (string id, string? widget, string? value, HttpRequest req, ConfigStore cfg, PushStore push, MqttConnection mqtt, CancellationToken ct) =>
    await MqttActions.RunAsync(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString(), widget, id, value, push, mqtt.PublishAsync, ValueRateGate.Shared, ct) is { } refused
        ? Results.Json(new { error = refused.Error, code = refused.Code }, statusCode: refused.Status)
        : Results.Json(new { ok = true }));
// Klipper printers: each printer's name, the connection's state and its last state, for the Klipper printer widget (never
// the address or the API key). The test, which asks the address typed in Settings, stays local.
app.MapGet("/api/klipper", (KlipperMonitor klipper, ConfigStore cfg) =>
{
    var k = cfg.Get().Klipper; // one read: the switch and the printers come from the same save
    return Results.Json(new { enabled = k.Enabled, printers = klipper.Snapshot(k) });
});
// Lights widget: each light's id, name and how it is set (never its address), and one change to one light, which the agent
// checks against the asking widget. The test, which asks the address typed in Settings, and connecting a Hue bridge stay local.
app.MapGet("/api/lights", (HttpRequest req, LightsMonitor lights, HueMonitor hue, OpenRgbMonitor rgb, ConfigStore cfg) =>
{
    var c = cfg.Get(); // one read: the switch and the lights come from the same save
    var phone = req.Headers["X-PhoneBox-Device"].ToString();
    return Results.Json(new { enabled = c.Lights.Enabled, configured = c.Lights.Elgato.Count > 0 || hue.Paired || c.Lights.OpenRgb.Enabled,
        lights = lights.ForPhone(c, phone).Concat(hue.ForPhone(c, phone)).Concat(rgb.ForPhone(c, phone)), profiles = rgb.ProfilesForPhone(c, phone) });
});
// a change can wait for the bridge or OpenRGB: a phone blocked, or a browser unpaired or made view only meanwhile, sends no more
Func<bool> LightsStillAllowed(HttpRequest req)
{
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    var (port, browser) = (req.HttpContext.Connection.LocalPort, BrowserPanel.Request.From(req));
    return () => port == Port || gate.PhoneAllowed(port, req.IsHttps, req.Method, req.Path, req.Headers.Origin.ToString(), req.Headers.Authorization.ToString(), device)
        || gate.BrowserAllowed(port, req.IsHttps, browser);
}
IResult LightsAnswer(LightsMonitor.Refusal? refused) =>
    refused is null ? Results.Json(new { ok = true }) : Results.Json(new { error = refused.Error, code = refused.Code }, statusCode: refused.Status);
app.MapPost("/api/lights/set/{id}", async (string id, string? widget, bool? on, int? brightness, int? temperature, string? color, string? target, HttpRequest req, LightsMonitor lights, HueMonitor hue, OpenRgbMonitor rgb, CancellationToken ct) =>
{
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    return LightsAnswer(id.StartsWith(HueMonitor.IdPrefix, StringComparison.Ordinal)
        ? await hue.Set(device, widget, id, on, brightness, temperature, target, ValueRateGate.Shared, ct, LightsStillAllowed(req), color)
        : id.StartsWith(OpenRgbMonitor.IdPrefix, StringComparison.Ordinal)
        ? await rgb.Set(device, widget, id, on, brightness, temperature, ValueRateGate.Shared, ct, LightsStillAllowed(req), color)
        : color is not null ? LightsMonitor.BadValue // an Elgato light has none
        : await lights.Set(device, widget, id, on, brightness, temperature, target, ValueRateGate.Shared, ct));
});
// one of the profiles saved in OpenRGB, by the id the agent gave it
app.MapPost("/api/lights/profile/{id}", async (string id, string? widget, HttpRequest req, OpenRgbMonitor rgb, CancellationToken ct) =>
    LightsAnswer(await rgb.LoadProfile(req.Headers["X-PhoneBox-Device"].ToString(), widget, id, ValueRateGate.Shared, ct, LightsStillAllowed(req))));
app.MapPost("/api/lights/test", async (ElgatoLight body, LightsMonitor lights, CancellationToken ct) => Results.Json(await lights.Test(body, ct)));
app.MapGet("/api/lights/hue", (HueMonitor hue) => Results.Json(hue.Pairing()));
app.MapPost("/api/lights/hue", async (string? host, HueMonitor hue, CancellationToken ct) => Results.Json(await hue.Pair(host, ct)));
app.MapDelete("/api/lights/hue", async (HueMonitor hue, CancellationToken ct) => { await hue.Disconnect(ct); return Results.Json(hue.Pairing()); });
// GitHub stars widget: each listed repository's star count and its changes, read from api.github.com only while a widget
// on an enabled page lists it
app.MapGet("/api/github-stars", (GitHubStars stars, ConfigStore cfg) =>
    Results.Json(new { repos = stars.Snapshot(cfg.Get()), at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }));
app.MapPost("/api/klipper/test", async (KlipperPrinter body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await KlipperMonitor.TestTypedAsync(body, cfg.Get().Klipper, ct)));
// Bambu Lab printers: each printer's name, the connection's state and its last report, for the Bambu printer widget (never
// the address, the serial number or the access code). The test, which reads the printer's certificate to pin it, stays local.
app.MapGet("/api/bambu", (BambuMonitor bambu, ConfigStore cfg) =>
    Results.Json(new { enabled = cfg.Get().Bambu.Enabled, printers = bambu.Snapshot() }));
app.MapPost("/api/bambu/test", async (BambuPrinter body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await BambuMonitor.TestAsync(BambuConfig.ForTest(body, cfg.Get().Bambu), ct)));
// A printer's camera: the latest picture ffmpeg pulls from the printer's own stream on the local network, for the Bambu
// printer widget with its camera option on. Pulling a camera starts with these requests and stops a few seconds after the
// last one; without a fresh picture the answer is a state, never an older picture. The address and the access code stay on
// this computer.
app.MapGet("/api/bambu/camera", (string? widget, string? printer, string? fresh, HttpRequest req, HttpResponse res, BambuCamera cameras) =>
{
    var (status, jpeg, state) = cameras.Frame(req.Headers["X-PhoneBox-Device"].ToString(), widget, printer, fresh is "true" or "1");
    res.Headers.CacheControl = "no-store";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    if (status == 204) return Results.NoContent();
    return jpeg is null ? Results.Json(new { state }, statusCode: status) : Results.Bytes(jpeg, "image/jpeg");
});
// OctoPrint printers: each printer's name, the connection's state and its last state, for the OctoPrint printer widget
// (never the address or the API key). The test, which asks the address typed in Settings, stays local.
app.MapGet("/api/octoprint", (OctoPrintMonitor octo, ConfigStore cfg) =>
{
    var o = cfg.Get().OctoPrint; // one read: the switch and the printers come from the same save
    return Results.Json(new { enabled = o.Enabled, printers = octo.Snapshot(o) });
});
app.MapPost("/api/octoprint/test", async (OctoPrintPrinter body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await OctoPrintMonitor.TestTypedAsync(body, cfg.Get().OctoPrint, ct)));
// NAS servers: each server's name and type, the connection's state and what it last read (a TrueNAS server's system,
// pools and live figures; an Unraid server's array, pools, disks, notifications and containers;
// a Proxmox VE cluster's nodes, machines and storages), for the NAS widget (never
// the address, the user, the key or a serial number). The test, which reads the server's certificate to pin it and then
// sends the key, stays local.
app.MapGet("/api/truenas", (TrueNasMonitor truenas, UnraidMonitor unraid, ProxmoxMonitor proxmox, ConfigStore cfg) =>
{
    var n = cfg.Get().TrueNas; // one read: the switch and the servers come from the same save
    return Results.Json(new { enabled = n.Enabled, servers = TrueNasMonitor.Snapshot(n, truenas, unraid, proxmox), at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
});
// The picture of an Unraid container in the answer above, by its id; any other id is not found, so the phone can't fetch anything else
app.MapGet("/api/truenas/icon", async (string? id, UnraidMonitor unraid, HttpResponse res, CancellationToken ct) =>
    UnraidIcons.Answer(await unraid.Icon(id, ct), res));
app.MapPost("/api/truenas/test", async (TrueNasServer body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await TrueNasMonitor.TestTypedAsync(body, cfg.Get().TrueNas, ct)));
// Website status: each site's id, name and last result, for the Website status widget (never the address, which can carry
// a token). The test, which checks the address typed in Settings, stays local.
app.MapGet("/api/websites", (WebsiteMonitor sites, ConfigStore cfg) =>
{
    var w = cfg.Get().Websites; // one read: the switch and the sites come from the same save
    return Results.Json(new { enabled = w.Enabled, sites = sites.Snapshot(w) });
});
// The user code goes only to desktop Settings. Never forward the OAuth responses.
app.MapPost("/api/todo-account/{action}", (string action, Guid? client, Guid? attempt, bool? write, HttpRequest req, MicrosoftTodo todo, CancellationToken ct) =>
{
    req.HttpContext.Response.Headers.CacheControl = "no-store";
    return SettingsSecrets.IsSettingsPage(req.HttpContext.Connection.LocalPort == Port, req.Headers)
        ? todo.Account(action, client, attempt, ct, write == true) : Task.FromResult<IResult>(Results.NotFound());
});
app.MapPost("/api/todo/complete", (string widget, Guid task, MicrosoftTodo todo, ConfigStore cfg, CancellationToken ct) =>
    todo.Complete(() => MicrosoftTodo.View(cfg.Get(), widget), task, ct));
app.MapGet("/api/todo", (string? widget, bool? refresh, HttpRequest req, MicrosoftTodo todo, ConfigStore cfg, CancellationToken ct) =>
{
    req.HttpContext.Response.Headers.CacheControl = "no-store";
    return todo.Panel(() => MicrosoftTodo.View(cfg.Get(), widget), ct, BrowserPanel.ForceAllowed(req.HttpContext, refresh)); // a view-only browser gets the last answer
});

// Task board: the cached Trello cards only (a phone request never calls Trello). The key and token stay on the computer.
app.MapGet("/api/trello", (TrelloMonitor trello, ConfigStore cfg, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    var current = cfg.Get();
    return Results.Json(new { enabled = current.Trello.Enabled, canOpen = TrelloMonitor.OpenAllowed(current), snapshot = trello.Snapshot() });
});
// Task board with GitHub as its source: the last task lists read for the widget that asks (a phone request never asks GitHub)
app.MapGet("/api/task-lists", (string? widget, HttpRequest req, GitHubTaskLists tasks, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    return Results.Json(tasks.Board(req.Headers["X-PhoneBox-Device"].ToString(), widget));
});
// Ticks or unticks one of those tasks on GitHub (only with the asking widget's own option on), by the ids in the answer above
app.MapPost("/api/task-lists/tick", async (string? widget, string? list, string? task, bool done, HttpRequest req, GitHubTaskLists tasks) =>
    Results.Json(await tasks.SetDone(req.Headers["X-PhoneBox-Device"].ToString(), widget, list, task, done)));
// Task board with Jira as its source: the last issues read, for the widget that asks (a phone request never asks Jira)
app.MapGet("/api/jira", (string? widget, HttpRequest req, JiraMonitor jira, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    return jira.Board(req.Headers["X-PhoneBox-Device"].ToString(), widget) is { } board ? Results.Json(board) : Results.NotFound();
});
// Opens one of those issues in this computer's browser by its key (only with the asking widget's own option on)
app.MapPost("/api/jira/open", (string? widget, string? key, string? list, HttpRequest req, JiraMonitor jira) =>
    jira.Open(req.Headers["X-PhoneBox-Device"].ToString(), widget, key, list) ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false }));
// The same two for a Task board with Linear as its source
app.MapGet("/api/linear", (string? widget, HttpRequest req, LinearMonitor linear, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    return linear.Board(req.Headers["X-PhoneBox-Device"].ToString(), widget) is { } board ? Results.Json(board) : Results.NotFound();
});
app.MapPost("/api/linear/open", (string? widget, string? key, string? list, HttpRequest req, LinearMonitor linear) =>
    linear.Open(req.Headers["X-PhoneBox-Device"].ToString(), widget, key, list) ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false }));
// Gitea: the cached pull requests only (a phone request never calls Gitea). The address and the token stay on the computer.
app.MapGet("/api/gitea", (GiteaMonitor gitea, ConfigStore cfg, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    var current = cfg.Get();
    return Results.Json(new { enabled = current.Gitea.Enabled, snapshot = gitea.Snapshot() });
});
// Opens a card on this computer by its id, with the link the agent read for it (only with the asking widget's own option on).
app.MapPost("/api/trello/open", (string? id, string? page, string? widget, TrelloMonitor trello) =>
    trello.Open(id, page, widget) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Mail: each account's name and unread counts, for the Mail widget (never the server, the user name or the password); the
// latest unread senders and subjects only for the widget the request names (its page and id) when its option is on. The
// test, which signs in with the account typed in Settings (or its stored password), stays local.
app.MapGet("/api/mail", (string? page, string? widget, MailMonitor mail, ConfigStore cfg, HttpRequest req, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    var all = cfg.Get(); // one read: the switch, the accounts and the widget come from the same save
    return Results.Json(new { enabled = all.Mail.Enabled, accounts = mail.Snapshot(all.Mail, MailLatest.ForWidget(all, req.Headers["X-PhoneBox-Device"].ToString(), page, widget)) });
});
app.MapPost("/api/mail/test", async (MailAccount body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await MailMonitor.TestAsync(MailConfig.ForTest(body, cfg.Get().Mail), ct)));
app.MapPost("/api/websites/test", async (WebsiteSite body, CancellationToken ct) =>
    Results.Json(await WebsiteMonitor.TestAsync(body, ct)));
// Jellyfin widget: titles, progress, who is playing on what, and poster ids; never the address, the key or a user's id.
// The server is asked only while an enabled page shows the widget (JellyfinMonitor). The test, which asks the server typed
// in Settings for its users, stays local.
app.MapGet("/api/jellyfin", async (JellyfinMonitor jellyfin, HttpResponse res, CancellationToken ct) =>
{
    res.Headers.CacheControl = "no-store";
    return Results.Json(await jellyfin.Snapshot(ct));
});
// A poster of an item in the answer above, by its id; any other id is not found, so the phone can't fetch anything else
app.MapGet("/api/jellyfin/poster", async (string? id, JellyfinMonitor jellyfin, HttpResponse res, CancellationToken ct) =>
{
    res.Headers.CacheControl = "no-store";
    return await jellyfin.Poster(id, ct) is { } img ? Results.File(img.Data, img.Type) : Results.NotFound();
});
app.MapPost("/api/jellyfin/test", async (JellyfinConfig body, JellyfinMonitor jellyfin, CancellationToken ct) =>
    Results.Json(await jellyfin.Test(body, ct)));
// Internet box widget: one view of the box (its FreeboxMonitor.Views) from the provider's reader, read only while an
// enabled page shows it; never the token, a Wi-Fi key, a MAC address or a serial number, and the public addresses and
// the names of nearby networks only with the widget's options. Connecting the box, its state and forgetting it are for Settings and stay local.
app.MapGet("/api/isp", async (string? provider, string? show, string? history, string? period, FreeboxMonitor freebox, HttpResponse res, CancellationToken ct) =>
{
    res.Headers.CacheControl = "no-store";
    return provider is null or FreeboxMonitor.Provider ? Results.Json(await freebox.Snapshot(show, history, period, ct)) : Results.NotFound();
});
app.MapGet("/api/isp/freebox/pair", async (FreeboxMonitor freebox, CancellationToken ct) => Results.Json(await freebox.Pairing(ct)));
app.MapPost("/api/isp/freebox/pair", async (FreeboxMonitor freebox, CancellationToken ct) => Results.Json(await freebox.Pair(ct)));
app.MapDelete("/api/isp/freebox/pair", async (FreeboxMonitor freebox) => { await freebox.Disconnect(); return Results.Ok(); });
// Computer time: the totals and top apps one widget shows. The whole list of recorded apps and Clear are for Settings and stay local.
app.MapGet("/api/computer-time", (string? widget, HttpRequest req, ComputerTime time) =>
{
    var (status, body) = time.State(req.Headers["X-PhoneBox-Device"].ToString(), widget);
    return Results.Json(body, statusCode: status);
});
app.MapGet("/api/computer-time/apps", (ComputerTime time) => time.Recorded() is { } apps
    ? Results.Json(new { apps })
    : Results.Json(new { error = "The recorded times can't be read yet" }, statusCode: 503));
app.MapPost("/api/computer-time/clear", (ComputerTime time) => time.Clear()
    ? Results.Json(new { ok = true })
    : Results.Json(new { error = "The recorded times could not be deleted from the disk yet; it tries again" }, statusCode: 503));
app.MapPost("/api/mqtt/test", async (MqttConfig body, ConfigStore cfg, CancellationToken ct) =>
    Results.Json(await MqttConnection.TestAsync(MqttConfig.ForTest(body, cfg.Get().Mqtt), ct)));

// Settings › General › Photo frame › Immich › Load albums (local only: not on the Wi-Fi allow-list). The key in the body
// is used for this request only; the saved one stands in when the address is unchanged and the field was left empty.
app.MapPost("/api/immich/albums", async (ImmichAlbumsRequest body, PhotoFrame photos, CancellationToken ct) =>
{
    var (albums, error) = await photos.ImmichAlbums(body.Url, body.Key, ct);
    return albums is null ? Results.Json(new { error }) : Results.Json(new { albums });
});

// Dictation (widget): text the phone recognized, typed into the app in front (only if that widget allows it).
// The text is in the query: the phone's WebView sees no request bodies, so its transport (USB and Wi-Fi) sends POSTs
// without one, like every other panel request. Kestrel's request line (16 KB) bounds it; request URLs aren't logged.
// With key= (and mods=) instead of text=, it presses one key of the widget's key row (Dictation.Keys, Dictation.Mods).
app.MapPost("/api/dictate", async (string? widget, string? text, string? key, string? mods, HttpRequest req, Dictation dictation, CancellationToken ct) =>
{
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    var (status, error) = key is null
        ? await dictation.TypeAsync(device, widget, text, ct, RouteOf(req))
        : await dictation.PressAsync(device, widget, key, mods, ct, RouteOf(req));
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});
// A Camera widget that controls this computer's screen: the computer's clipboard text, or the phone's pasted here
app.MapGet("/api/dictate/clipboard", (string? widget, HttpRequest req, Dictation dictation) =>
{
    var (status, text, error) = dictation.CopyFromComputer(req.Headers["X-PhoneBox-Device"].ToString(), widget, RouteOf(req));
    return error is null ? Results.Json(new { text }) : Results.Json(new { error }, statusCode: status);
});
app.MapPost("/api/dictate/clipboard", async (string? widget, ClipboardPaste body, HttpRequest req, Dictation dictation, CancellationToken ct) =>
{
    var (status, error) = await dictation.PasteAsync(req.Headers["X-PhoneBox-Device"].ToString(), widget, body.Text, ct, RouteOf(req));
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});

// Home Assistant voice conversation (widget): the phone sends recognized text, and the Agent forwards it to this user's
// Home Assistant conversation API while keeping the HA URL and token here. Only bounded spoken reply text is returned.
app.MapPost("/api/conversation/process", async (string? widget, HttpRequest req, HomeAssistant ha, CancellationToken ct) =>
{
    var read = await Program.ReadHomeAssistantVoiceRequestAsync(req, ct);
    if (read.Status == 415) return Results.StatusCode(415);
    if (read.Status == 400) return Results.Json(new { error = "invalid request", errorCode = "invalidRequest" }, statusCode: 400);
    var body = read.Body;
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    var result = await ha.ProcessVoiceAsync(device, widget, body?.Text, ct);
    return result.Error is null
        ? Results.Ok(new { ok = true, reply = result.Reply })
        : Results.Json(new { error = result.Error, errorCode = result.ErrorCode, status = result.Status }, statusCode: result.Status);
});

// App console (widget): the focused app's profile (labels only) and its keys, by profile id and slot.
app.MapGet("/api/console", (string? widget, HttpRequest req, AppConsole console) =>
{
    var (status, body) = console.State(req.Headers["X-PhoneBox-Device"].ToString(), widget);
    return Results.Json(body, statusCode: status);
});
app.MapPost("/api/console/{profile}/{slot}", async (string profile, string slot, string? widget, int? times, HttpRequest req, AppConsole console, CancellationToken ct) =>
{
    var (status, error) = await console.Act(req.Headers["X-PhoneBox-Device"].ToString(), widget, profile, slot, times ?? 1, ct);
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});

// Numpad (widget, #909): one of the 17 fixed keypad key ids, pressed once, for a widget that allows it.
app.MapPost("/api/numpad/{key}", async (string key, string? widget, HttpRequest req, Numpad numpad, CancellationToken ct) =>
{
    var (status, error) = await numpad.Press(req.Headers["X-PhoneBox-Device"].ToString(), widget, key, ct);
    return error is null ? Results.Ok(new { ok = true }) : Results.Json(new { error }, statusCode: status);
});

// OBS Studio (widget): state, scenes and the widget's buttons (only if a widget allows control).
app.MapGet("/api/obs", (ObsMonitor obs, ConfigStore cfg) => Results.Json(new
{
    enabled = cfg.Get().Obs.Enabled,
    snapshot = obs.Snapshot(),
    control = cfg.Get().Widgets(enabledPagesOnly: true).Any(w => (w.Type == "obs" || w.Type.StartsWith("obs-")) && w.Bool("control") == true),
}));
app.MapPost("/api/obs/{action}", async (string action, string? scene, ObsMonitor obs) =>
    await obs.ActAsync(action, scene) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Settings › General › OBS › Test (local only: deliberately not under /api/obs, which the phone may reach over Wi-Fi)
app.MapPost("/api/obs-test", async (ObsConfig body) => Results.Json(new { result = await ObsMonitor.TestAsync(body.Url, body.Password) }));

// Discord (widget): voice channel, mute / deafen, joinable voice channels, notifications; buttons only if a widget allows control.
app.MapGet("/api/discord", (DiscordMonitor dc, ConfigStore cfg) => Results.Json(new
{
    enabled = cfg.Get().Discord.Enabled,
    snapshot = dc.Snapshot(),
    control = DiscordMonitor.ControlAllowed(cfg.Get()),
    share = DiscordMonitor.ShareWanted(cfg.Get()),
    // the current-channel bar: whether you share (its Live badge and Stop), and whether join and the input mode are
    // allowed beyond its own Control option (mute, deafen and leave only)
    shareState = DiscordMonitor.ShareStateWanted(cfg.Get()),
    joinControl = DiscordMonitor.ControlAllowed(cfg.Get(), "join"),
    widgetControl = DiscordMonitor.WidgetControl(cfg.Get()),
    chatControl = DiscordMonitor.ChatOpenControl(cfg.Get()),
    chat = DiscordMonitor.ChatWanted(cfg.Get()),
    chatTab = DiscordMonitor.ChatTabWanted(cfg.Get()),
    chatUnread = dc.ChatUnread(),
}));
// Screen share (its own switch, off by default): the state, and the running apps (names only) while
// the phone's share view is open. It needs a widget's control (the global switch is not enough). code: what went wrong, for the panel to say in its language.
app.MapGet("/api/discord/share", (bool? apps, DiscordMonitor dc) => Results.Json(dc.Share(apps == true)));
app.MapPost("/api/discord/share/{action}", async (string action, int? pid, DiscordMonitor dc) =>
    await dc.ShareActAsync(action, pid) is { } e ? Results.BadRequest(new { error = e.Error, code = e.Code }) : Results.Ok(new { ok = true }));
// Chat (read-only, Settings › General › Discord › chat, off by default): the chosen channel's last messages, the servers
// or, for the phone's channel picker (?picker=true), no messages but the text channels of ?guild=. Only while the setting
// is on and a Discord widget is on an enabled page; message text comes from memory only.
app.MapGet("/api/discord/chat", async (string? guild, bool? picker, bool? peek, DiscordMonitor dc, CancellationToken ct) =>
    Results.Json(await dc.ChatAsync(guild, picker == true, ct, peek == true)));
app.MapPost("/api/discord/chat/choose", (string? channel, DiscordMonitor dc) =>
    dc.ChatChoose(channel) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
app.MapPost("/api/discord/chat/open", async (DiscordMonitor dc) =>
    await dc.ChatOpenAsync() is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));
// Soundboard (the Side by side layout's tab): the sounds you can play, read only while you are in a voice channel; a
// sound plays only from that list and with the same Control as mute and deafen. code: why not, for the panel's language.
app.MapGet("/api/discord/sounds", async (DiscordMonitor dc, CancellationToken ct) => Results.Json(await dc.SoundsAsync(ct)));
app.MapPost("/api/discord/sound", async (string? id, string? guild, DiscordMonitor dc) =>
    await dc.PlaySoundAsync(id, guild) is { } e ? Results.BadRequest(new { error = e.Error, code = e.Code }) : Results.Ok(new { ok = true }));
// Ids go in the query string: the Android app lets image requests through by exact path (READ_ONLY_IMAGES).
app.MapGet("/api/discord/img", async (string kind, string id, string hash, DiscordMonitor dc, CancellationToken ct) =>
    await dc.ImageAsync(kind, id, hash, ct) is { } img
        ? Results.File(img.Data, img.Type, lastModified: null, entityTag: null, enableRangeProcessing: false) : Results.NotFound());
// The servers a phone has open in a Discord widget (comma-separated ids the agent listed), renewed while they stay open:
// how many are in their voice channels is read too. Ids only, checked and capped before anything else; read-only and
// bounded, so no Control option; ignored unless a widget on an enabled page shows channels.
app.MapPost("/api/discord/watch", (string? guilds, DiscordMonitor dc) =>
    Results.Json(new { watched = dc.Watch(DiscordFavorites.WatchIds(guilds, DiscordMonitor.MaxWatched)) }));
app.MapPost("/api/discord/{action}", async (string action, string? channel, DiscordMonitor dc) =>
    await dc.ActAsync(action, channel) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// Steam friends presence; the API key stays on the computer and only the public presence snapshot reaches the phone.
app.MapGet("/api/steam", (SteamMonitor steam, ConfigStore cfg) =>
{
    var current = cfg.Get();
    var widgets = current.Widgets(enabledPagesOnly: true).ToArray();
    var includeFriends = widgets.Any(w => w.Type == "steam");
    var includeOffline = widgets.Any(w => w.Type == "steam" && w.Bool("offline") == true);
    var includeActivity = widgets.Any(w => w.Type == "steam-activity");
    return Results.Json(new
    {
        enabled = current.Steam.Enabled,
        snapshot = steam.Snapshot(includeFriends, includeOffline, includeActivity),
    });
});
app.MapGet("/api/steam/avatar", async (string id, SteamMonitor steam, CancellationToken ct) =>
    await steam.AvatarAsync(id, ct) is { } img
        ? Results.File(img.Data, img.Type, lastModified: null, entityTag: null, enableRangeProcessing: false) : Results.NotFound());

// Slack unread mentions and direct messages: the cached snapshot only (a phone request never calls Slack). The token
// stays on the computer; the message text goes out only while an enabled Slack widget has "Show message text" on.
app.MapGet("/api/slack", (SlackMonitor slack, ConfigStore cfg, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    var current = cfg.Get();
    return Results.Json(new { enabled = current.Slack.Enabled, snapshot = slack.Snapshot(SlackMonitor.TextWanted(current)) });
});
// The token's scopes outside the manifest, for the settings page's warning: not allowed over the LAN, so never on the phone.
app.MapGet("/api/slack/scopes", (SlackMonitor slack, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    return Results.Json(new { extraScopes = slack.ExtraScopes() });
});
// The widget's refresh button: see SlackMonitor.Refresh.
app.MapPost("/api/slack/refresh", (SlackMonitor slack, HttpResponse res) =>
{
    res.Headers.CacheControl = "no-store";
    var (accepted, retryIn, @checked) = slack.Refresh();
    return Results.Json(new { accepted, retryIn, @checked });
});

// Steam library from Steam's own files on this computer (no API key, no account): installed games, covers, the game
// being played. Nothing is read while no Steam library widget is on an enabled page.
// "others": the games found on this computer outside Steam (OtherGames).
app.MapGet("/api/steam/library", (SteamLibrary library, OtherGames others) =>
{
    var v = library.View();
    return Results.Json(new { v.Enabled, v.Found, v.Error, v.Running, v.Games, Others = others.List() });
});
// The installed games (id and name) for the widget's favorites picker in settings. Not in Lan.cs: the computer only.
app.MapGet("/api/steam/games", (SteamLibrary library, OtherGames others) =>
    Results.Json(library.Installed().Concat(others.List().Select(g => new SteamPick(g.Id, g.Name)))));
// A cover from Steam's appcache/librarycache, for an installed app id only (SteamLibrary.FindCover checks the path).
// The id goes in the query string: the Android app lets image requests through by exact path (READ_ONLY_IMAGES).
app.MapGet("/api/steam/cover", (string? id, SteamLibrary library, OtherGames others, HttpResponse res) =>
{
    // a game found outside Steam ("x:…"): its store art, or its program's own icon
    if (id?.StartsWith("x:", StringComparison.Ordinal) == true)
    {
        if (others.Cover(id) is not { } pic) return Results.NotFound();
        // short: the store art replaces the icon once it is fetched
        res.Headers.CacheControl = pic.Type == "image/png" ? "private, max-age=300" : "private, max-age=86400";
        return Results.File(pic.Bytes, pic.Type);
    }
    if (library.CoverPath(id) is not { } path) return Results.NotFound();
    byte[] bytes;
    try { bytes = File.ReadAllBytes(path); } catch { return Results.NotFound(); }
    if (bytes.Length > SteamLibrary.MaxCoverBytes) return Results.NotFound();
    res.Headers.CacheControl = "private, max-age=86400";
    return Results.File(bytes, path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
});
// Starts an installed game through Steam (steam://rungameid/<id>) for the asking widget ("widget=pageId/widgetId"),
// only with that widget's "Let the phone start games" on (off by default), like the App console and Dictation.
// A game found outside Steam ("x:…") starts by its launcher or its program, only with that widget's own "Let the phone
// start the games found outside Steam" on as well (off by default, on top of the Steam option); OtherGames.Launch checks both.
app.MapPost("/api/steam/launch", (string? id, string? widget, HttpRequest req, SteamLibrary library, OtherGames others) =>
    (id?.StartsWith("x:", StringComparison.Ordinal) == true
        ? others.Launch(req.Headers["X-PhoneBox-Device"].ToString(), widget, id)
        : library.Launch(req.Headers["X-PhoneBox-Device"].ToString(), widget, id)) is { } refused
        ? Results.BadRequest(new { error = refused.Error, code = refused.Code })
        : Results.Ok(new { ok = true }));
// Synced lyrics of the track playing now, from LRCLIB, for the asking widget ("widget=pageId/widgetId"): only when that
// widget is on an enabled page with "Look up lyrics on LRCLIB" turned on (off by default). The track is the one Now playing
// shows (the agent's own media snapshot, with PhoneBox's Internet Radio in its place while that plays or is paused, which
// is never looked up): the phone sends no text that could reach LRCLIB.
app.MapGet("/api/lyrics", async (string? widget, HttpRequest req, MediaMonitor media, ControlDeck deck, LyricsService lyrics, CancellationToken ct) =>
{
    var shown = MediaSnapshot.AsSong(deck.EffectiveMedia(media.Snapshot()));
    return Results.Json(await lyrics.ForAsync(shown, req.Headers["X-PhoneBox-Device"].ToString(), widget, ct));
});
// settings page only (not in Lan.AllowedOverLan): how many .lrc files the typed folder has; null when it can't be used
app.MapPost("/api/lyrics/files", async (LyricsConfig folder, LyricsService lyrics, CancellationToken ct) =>
    Results.Json(new { files = await lyrics.CountFiles(folder.Folder, ct) }));

// Battery levels of wireless devices (headphones, mice, keyboards…), for the Device batteries widget.
var batteryIds = new BatteryDeviceIds(configDir);
// Read completion first so a scan finishing during Snapshot cannot label an earlier empty result as final.
app.MapGet("/api/batteries", (BatteryMonitor b, bool? individual) =>
    Results.Json(new { scanned = b.Scanned, devices = b.Snapshot(individual == true).Select(batteryIds.ForPanel) }));

// Clipboard history widget: the texts copied while a widget allows recording (memory only); the phone picks one by id
// (only to a phone whose own pages show a recording Clipboard history widget)
app.MapGet("/api/clipboard", (HttpRequest req, ConfigStore cfg, ClipboardHistory c) =>
{
    var shows = c.Recording && ClipboardHistory.Shows(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString());
    return Results.Json(new { recording = shows, windows = OperatingSystem.IsWindows(), items = shows ? c.Snapshot() : [] });
});
// only a phone that shows a recording Clipboard history widget may clear it, as only such a phone sees the list
app.MapPost("/api/clipboard/clear", (HttpRequest req, ConfigStore cfg, ClipboardHistory c) =>
{
    if (!ClipboardHistory.Shows(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString()))
        return Results.Json(new { error = "This phone shows no Clipboard history widget" }, statusCode: 403);
    c.Clear();
    return Results.Json(new { ok = true });
});
// the tapped widget ("pageId/widgetId") decides: only its own options allow putting a copy back and pasting it
app.MapPost("/api/clipboard/{id:int}", (int id, string? widget, HttpRequest req, ConfigStore cfg, ClipboardHistory c) =>
    ClipboardHistory.Tapped(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString(), widget) is null
        ? Results.Json(new { error = "This widget doesn't remember copies" }, statusCode: 403)
        : c.Use(id, () => ClipboardHistory.Tapped(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString(), widget)) switch
        {
            ClipboardHistory.UseResult.Done => Results.Json(new { ok = true }),
            ClipboardHistory.UseResult.Refused => Results.Json(new { error = "This widget doesn't remember copies" }, statusCode: 403),
            ClipboardHistory.UseResult.Busy => Results.Json(new { error = "The clipboard is busy, try again" }, statusCode: 503),
            _ => Results.Json(new { error = "That copy is gone" }, statusCode: 404),
        });

// Settings › Rules › Test: runs a rule's action once (the rule may be unsaved).
app.MapPost("/api/rules/test", (RuleConfig rule, RuleEngine rules) =>
{
    if (!RuleConfig.Actions.Contains(rule.Then)) return Results.BadRequest(new { error = "unknown action" });
    if (rule.Then == "night") return Results.BadRequest(new { error = "the night screen requires an active rule" });
    if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "test";
    rules.Test(rule);
    return Results.Ok(new { ok = true });
});

// Phone bridge: clipboard text, phone notifications, and the stream of text copied on this computer. Phone endpoints
// are reachable only through the USB tunnel or the Wi-Fi port with the phone's key (RequestGate refuses them on the
// local port); /api/bridge/notification/test is local only (Settings page). 403 while the switch is off, 501 off macOS.
BridgeApi.Map(app, gate);

// The phone reports its battery (charge guard); the settings show the guard's state and can switch the power to test it.
app.MapPost("/api/phone/battery", (HttpRequest request, int level, bool plugged, double? temp, string? source, string? usb, int? viewWidth, int? viewHeight) =>
{
    ChargeGuard.Report(level, plugged, temp, source, usb);
    PhoneRegistry.SetViewport(request.Headers["X-PhoneBox-Device"].ToString(), viewWidth, viewHeight);
    return Results.Ok();
});
app.MapGet("/api/charge", async (ChargeGuard guard, AdbReverse adb, CancellationToken ct) => Results.Json(guard.Status(await adb.AndroidLimitsChargeAsync(ct))));
app.MapPost("/api/charge/test", async (string action, ChargeGuard guard, ConfigStore cfg) =>
{
    if (action is not ("on" or "off")) return Results.BadRequest(new { error = "unknown action" });
    return await guard.Switch(cfg.Get().Charge, action) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true });
});

// Pause all rules for a while (the phone's overview, the settings); minutes=0 resumes.
app.MapPost("/api/rules/pause", (int? minutes, RuleEngine rules) =>
{
    rules.Pause(minutes ?? 60);
    return Results.Ok(new { pausedUntil = rules.PausedUntil() });
});

// Whether a request came from the phone the phone mic records: by the USB key it carries, which names its adb serials.
// Anything else (another port, no key, an unknown key) is not that phone. Without the Bluetooth option the answer
// changes nothing in the state, so it is not worked out: the stream keeps one shared frame per platform group (#1620).
bool PhoneMicCaptured(IServiceProvider sp, int localPort, string? authorization) =>
    localPort == usb.Port && sp.GetRequiredService<ConfigStore>().Get().PhoneMic.Bluetooth
    && sp.GetRequiredService<PhoneMic>().IsCaptured(usb.SerialsOf(authorization));

app.MapPost("/api/games/rtss/measure", (ConfigStore cfg, RtssMonitor rtss) =>
    RtssMonitor.WidgetShown(cfg.Get()) ? Results.Json(rtss.Measure()) : Results.NotFound());
app.MapPost("/api/games/rtss/pause", (ConfigStore cfg, RtssMonitor rtss) =>
    RtssMonitor.WidgetShown(cfg.Get()) ? Results.Json(rtss.Pause()) : Results.NotFound());
app.MapPost("/api/games/rtss/new", (ConfigStore cfg, RtssMonitor rtss) =>
    RtssMonitor.WidgetShown(cfg.Get()) ? Results.Json(rtss.New()) : Results.NotFound());

app.MapGet("/api/state", (long? ev, HttpContext ctx) =>
    Results.Json(State(ctx.RequestServices, ev, !RequestGate.IsIosApp(ctx.Request.Headers), ctx.Request.Headers["X-PhoneBox-Device"].ToString(),
        PhoneMicCaptured(ctx.RequestServices, ctx.Connection.LocalPort, ctx.Request.Headers.Authorization.ToString()))));

// Live stream (server-sent events) for the phone: "state" every second, "event" as soon as one happens, "work" when it
// changes. The Android shell keeps one connection open instead of polling; the panel falls back to polling without it.
// Open streams wake on the same second, so build one state frame per platform group on each tick.
// Everything State() reads is a singleton, so the root provider will do.
// one serializer options for every stream: a fresh one rebuilds its per-type metadata cache on the first send of every connection
var streamJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var stateFrames = new StateFrameCache(() => State(app.Services, null), streamJson);
var iosStateFrames = new StateFrameCache(() => State(app.Services, null, includeAndroid: false), streamJson);
// the same for the one phone whose mic is recorded: its frames tell it to hold its Bluetooth headset's call link
var phoneMicStateFrames = new StateFrameCache(() => State(app.Services, null, phoneMicCaptured: true), streamJson);
app.MapGet("/api/stream", async (HttpContext ctx, PushStore push, SessionMonitor sessions, GitHubMonitor gh, SpectrumAnalyzer spectrum,
    IHostApplicationLifetime life, ILogger<Program> log) =>
{
    // Ends when the agent begins to stop, too: the server otherwise waits up to 30 s for this never-ending response
    // before it lets a restart, an update or Quit finish.
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, life.ApplicationStopping);
    var ct = linked.Token;
    var (streamPort, streamHttps, streamMethod, streamPath, streamOrigin, streamAuth, streamDeviceId) = (
        ctx.Connection.LocalPort, ctx.Request.IsHttps, ctx.Request.Method, ctx.Request.Path,
        ctx.Request.Headers.Origin.ToString(), ctx.Request.Headers.Authorization.ToString(),
        ctx.Request.Headers["X-PhoneBox-Device"].ToString());
    var streamBrowser = BrowserPanel.Request.From(ctx.Request);
    bool StillAuthorized() => streamPort == Port || gate.PhoneAllowed(streamPort, streamHttps, streamMethod, streamPath, streamOrigin, streamAuth, streamDeviceId)
        || gate.BrowserAllowed(streamPort, streamHttps, streamBrowser);
    // the phone app on a phone port with its key: the app's header alone could come from anything on this computer
    var isPhone = RequestGate.FromPhone(ctx) && ctx.Request.Headers.ContainsKey("X-PhoneBox-App");
    var device = ctx.Request.Headers["X-PhoneBox-Device"].ToString();
    var isIos = RequestGate.IsIosApp(ctx.Request.Headers);
    var via = ctx.Connection.LocalPort == usb.Port ? "USB" : ctx.Connection.LocalPort == Port ? "local" : "Wi-Fi";
    log.LogInformation("live stream opened ({Who}, {Via})", isPhone ? "phone" : "other client", via);
    ctx.Response.ContentType = "text/event-stream";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";
    var opts = streamJson; // shared: per-type metadata is built once for the process, not per connection
    async Task Send(string name, object data)
    {
        await ctx.Response.WriteAsync($"event: {name}\ndata: {JsonSerializer.Serialize(data, opts)}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
    }
    using var wake = new SemaphoreSlim(0);
    var poked = 0;
    void OnEmit() { try { wake.Release(); } catch (ObjectDisposedException) { } }
    // something the phone shows just changed (see StateSignal): send a state now, not at the next whole second
    void OnPoke()
    {
        Volatile.Write(ref poked, 1);
        // a Disconnect (or a new Wi-Fi key) pokes: end a phone's stream at once, even one waiting in a write to a phone
        // that stopped reading; the check between rounds alone would miss that. The local port is never cut off.
        if (!StillAuthorized()) try { linked.Cancel(); } catch (ObjectDisposedException) { }
        OnEmit();
    }
    push.Emitted += OnEmit;
    StateSignal.Changed += OnPoke;
    try
    {
        var seq = push.Seq;
        var lastWork = "";
        var next = 0L;
        var lastSpec = 0L;
        var lastState = 0L;
        var sent = new StateFrameGate();
        var tick = 0;
        while (!ct.IsCancellationRequested && StillAuthorized())
        {
            foreach (var e in push.Since(seq)) { if (e.Reaches(device)) await Send("event", e); seq = e.Seq; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var tickDue = now >= next;
            var pokeDue = Volatile.Read(ref poked) == 1 && now - lastState >= 100;
            if (tickDue || pokeDue)
            {
                Volatile.Write(ref poked, 0); // before the frame is built: a change during the build is answered by the next pass
                if (isPhone) Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, now);
                // chosen on every frame: the recorded phone changes when another one is chosen or plugged in
                var frames = isIos ? iosStateFrames
                    : PhoneMicCaptured(app.Services, streamPort, streamAuth) ? phoneMicStateFrames : stateFrames;
                var (frame, content) = frames.GetFrame(push.Seq, StateSignal.Version);
                // a frame that only repeats the last one is left out, with a keepalive at least every other second (#1620)
                if (sent.ShouldSend(content, now))
                {
                    await ctx.Response.WriteAsync(frame, ct);
                    await ctx.Response.Body.FlushAsync(ct);
                }
                lastState = now;
            }
            if (tickDue)
            {
                if (tick++ % 2 == 0)
                {
                    var cfg = configStore.Get();
                    var work = WorkFeed.Build(sessions, gh, cfg.WorkBuddy, WorkBuddyHook.InstalledCached(), hermes: cfg.Hermes);
                    var json = JsonSerializer.Serialize(work, opts);
                    if (json != lastWork) { lastWork = json; await Send("work", work); }
                }
                next = (now / 1000 + 1) * 1000; // the next whole second, the same for every stream (see stateFrames)
            }
            // spectrum frames for a visualizer on screen (SpectrumAnalyzer runs only while a panel asks for it). While
            // capture runs, every open stream gets them, also a second phone without a visualizer: the stream is opened
            // by the app shell and /api/spectrum by the panel, and nothing ties the two together (over USB both phones
            // are 127.0.0.1). The frames are small (48 numbers) and capture stops ~5 s after the last visible widget.
            var specActive = spectrum.Active;
            if (specActive && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastSpec >= 1000 / SpectrumAnalyzer.Fps - 3)
            {
                lastSpec = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (spectrum.Frame() is { } bands) await Send("spectrum", new { b = bands });
            }
            var waitMs = next - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // a change that arrived within 100 ms of the last state waits out the rest of that gap
            if (Volatile.Read(ref poked) == 1) waitMs = Math.Min(waitMs, lastState + 100 - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (specActive) waitMs = Math.Min(waitMs, lastSpec + 1000 / SpectrumAnalyzer.Fps - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(5, waitMs)), ct);
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
    finally
    {
        push.Emitted -= OnEmit;
        StateSignal.Changed -= OnPoke;
        log.LogInformation("live stream closed ({Via})", via);
        // the phone lost its USB link: its adb reverse rule may be gone, so the next adb round asks for it again (#1620)
        if (via == "USB" && !life.ApplicationStopping.IsCancellationRequested) adbReverse.Recheck();
    }
});

// Claude Code's hooks come from this computer (the local port) or, with Settings › Claude Code on other machines on, from
// another machine over the Wi-Fi port with that machine's own key (Lan.RemoteHookMachine). RequestGate left the machine
// whose key matched; its name is what the card shows.
static ClaudeRemoteMachine? RemoteMachine(HttpContext ctx) => ctx.Items[ClaudeHook.RemoteMachineItem] as ClaudeRemoteMachine;
// a remote machine's answer goes back only while it may still have one (see ClaudeHook.StillAllowed)
static IResult HookOutput(object? output, HttpContext ctx, ConfigStore cfg) =>
    output is null || (RemoteMachine(ctx) is { } m && !ClaudeHook.StillAllowed(m, cfg.Get().Claude)) ? Results.Text("") : Results.Json(output);

// Claude Code PermissionRequest hook: waits for Allow / Deny from the phone, prints nothing otherwise.
app.MapPost(ClaudeHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted, RemoteMachine(req.HttpContext));
    return HookOutput(output, req.HttpContext, cfg);
});
// Claude Code Stop hook: with Reply from the phone on, waits for a typed reply, prints nothing otherwise.
app.MapPost(ClaudeHook.StopEndpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleStopAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted, RemoteMachine(req.HttpContext));
    return HookOutput(output, req.HttpContext, cfg);
});
// Claude Code went on without the phone (answered in its own window): withdraw that card. A remote machine withdraws
// only its own cards.
app.MapPost(ClaudeHook.ContinuedEndpoint, async (HttpRequest req, ApprovalStore approvals) =>
{
    try
    {
        using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted);
        ClaudeHook.Continued(doc.RootElement, approvals, RemoteMachine(req.HttpContext));
    }
    catch (JsonException) { }
    return Results.Text("");
});
// Settings › Claude Code on other machines (local only): what to put on another machine. The hooks hold no key; the
// page shows each machine's key from the settings it already has.
app.MapGet("/api/claude/remote", (ConfigStore cfg) =>
{
    var c = cfg.Get();
    if (lanCert is null) return Results.Json(new { enabled = c.Claude.RemoteHooks, lan = false });
    var pin = ClaudeHook.PublicKeyPin(lanCert);
    // the configured extra addresses too (a NAT address the other machine reaches), as /api/lan offers them; they are
    // private IPv4 only (Lan.NormalizeExtraHosts), so nothing else reaches the shell command in the hooks
    var hosts = Lan.Addresses(c.Lan.ExtraHosts).Distinct().ToList();
    return Results.Json(new
    {
        enabled = c.Claude.RemoteHooks,
        lan = true,
        port = lanCfg.Port,
        hosts,
        pin,
        keyFile = ClaudeHook.RemoteKeyFile,
        // one per address of this computer: the page offers the one the other machine can reach
        snippets = hosts.ToDictionary(h => h, h => ClaudeHook.RemoteHooksSnippet(h, lanCfg.Port, pin, c.Claude.TimeoutSec)
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })),
    });
});
app.MapAiActivity(Port); // Claude Code's tool calls, for the Pet widget (its own hook, off until installed)
app.MapPetSprites(configDir); // the Pet widget's characters from PNG frames
app.MapGet("/api/claude/hook", (ConfigStore cfg) =>
{
    // full paths are fine here: this endpoint answers the settings page on this computer only
    var targets = ClaudeHook.AllTargets(cfg.Get().Claude);
    // installed while any file has it, so Remove stays reachable when another file couldn't be written
    return Results.Json(new { installed = targets.Any(t => t.Installed), path = ClaudeHook.SettingsPath, paths = targets });
});
app.MapPost("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.ConfigureAll(true, Port, cfg.Get().Claude) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/claude/hook", (ConfigStore cfg) => ClaudeHook.ConfigureAll(false, Port, cfg.Get().Claude) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// One WorkBuddy task's own usage, for the task-details panel: which models answered it and what it
// cost today / this month / all time. Off until Settings › General › WorkBuddy › "Show WorkBuddy
// sessions" is on; while off the transcript tree is never touched. A missing transcript answers
// found:false; an unreadable one available:false; a bad id 400 — never a 500.
app.MapGet("/api/work/usage", (string? id, ConfigStore cfg) =>
{
    var (sid, edition) = Program.SplitUsageId(id);
    if (sid is null || !WorkBuddyIds.Usable(sid))
        return Results.BadRequest(new { error = "invalid session id" });
    var settings = cfg.Get().WorkBuddy;
    // same two switches that gate the frame's whole-home usage: turning "show usage" off must
    // hide this task's usage too, not just the aggregate card.
    var result = WorkBuddyTaskUsage.Read(sid, settings.Sessions && settings.ShowUsage, edition: edition);
    if (!result.Enabled) return Results.Json(new { enabled = false, available = false, found = false, usage = (object?)null });
    if (!result.Found || result.Usage is null)
        return Results.Json(new { enabled = true, available = result.Available, found = false, usage = (object?)null });
    var u = result.Usage;
    return Results.Json(new
    {
        enabled = true,
        available = true,
        found = true,
        usage = new
        {
            today = new { calls = u.Today.Calls, tokens = u.Today.Tokens, credit = u.Today.Credit },
            month = new { calls = u.Month.Calls, tokens = u.Month.Tokens, credit = u.Month.Credit },
            allTime = new { calls = u.AllTime.Calls, tokens = u.AllTime.Tokens, credit = u.AllTime.Credit },
            models = u.Models.Select(m => new { name = m.Name, calls = m.Calls, tokens = m.Tokens, credit = m.Credit }),
        },
    });
});

// Recent WorkBuddy chats for the phone's history fold-out, read read-only from each edition's
// own workbuddy.db. Off until Settings › General › WorkBuddy › "Show WorkBuddy sessions" is
// on; while off the stores are never opened. A missing/old store degrades to available:false
// and a bad parameter to 400 — never a 500.
app.MapGet("/api/work/history", (string? window, long? beforeMs, string? beforeId, ConfigStore cfg) =>
{
    // Capture the cache generation before reading the Sessions setting, so a concurrent Forget()
    // between the setting read and WorkBuddyHistory.Read invalidates the in-flight result.
    var generation = WorkBuddyHistory.Generation;
    var settings = cfg.Get().WorkBuddy;
    // Each edition's own store answers its chats: the CN store is read first (the edition a
    // single-edition user has, whose shape this endpoint kept), the Global store beside it
    // when it answers too. An unavailable store contributes no items rather than an error —
    // a machine with only one edition installed sees exactly the old response.
    var cn = WorkBuddyHistory.Read(
        window ?? "d30", beforeMs, beforeId,
        settings.Sessions, settings.ShareSessionTitles,
        capturedGeneration: generation);
    var gl = WorkBuddyHistory.Read(
        window ?? "d30", beforeMs, beforeId,
        settings.Sessions, settings.ShareSessionTitles,
        capturedGeneration: generation, edition: WorkBuddyEdition.Global);
    if (cn.BadParameter || gl.BadParameter)
        return Results.BadRequest(new { error = "invalid history parameters" });
    var items = cn.Items.Concat(gl.Items)
        .OrderByDescending(r => r.Since).ThenByDescending(r => r.Id)
        .ToList();
    var total = cn.Total + gl.Total;
    var (items2, next) = Program.MergeHistoryPages(items, cn, gl);
    return Results.Json(new
    {
        enabled = cn.Enabled,
        available = cn.Available || gl.Available,
        now = cn.Now,
        total,
        items = items2.Select(r => new { id = r.Id, status = r.Status, since = r.Since, title = r.Title }),
        next,
    });
});

// The two helpers below live on Program so the history-merge tests can call
// them exactly the way the endpoint does.

// A tap on a session's message brings its window to the front (Settings › Display, off by default); the phone names the
// session, and the computer finds the window (#1164)
app.MapPost("/api/work/show", (string? id, ConfigStore cfg, SessionMonitor sessions, CancellationToken cancel) =>
    SessionWindow.Show(cfg.Get(), sessions.Snapshot(), id, cancel: cancel) is { } error
        ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// The recent messages and steps of one running session, for the phone's session details. Off until the matching
// "Show the conversation on the phone" setting is on; only a session the monitor currently sees.
app.MapGet("/api/work/conversation", async (HttpContext ctx, string id, ConfigStore cfg, SessionMonitor sessions, CancellationToken ct) =>
{
    // DSH keeps the chat in the session log the monitor already found, so it needs no home lookup.
    if (id.StartsWith("dsh:", StringComparison.Ordinal))
        return Results.Json(DshTranscript.ForEndpoint(cfg, sessions, id));
    // a Kiro session: its own log and its own switch (Settings › Kiro › "Show the conversation on the phone")
    if (id.StartsWith("kiro:", StringComparison.Ordinal))
        return Results.Json(KiroTranscript.ForPhone(cfg.Get().Kiro.ShareConversation, sessions.Snapshot(), id, sessions.KiroSessionDir));
    // an OpenCode session: read from OpenCode's local service on this computer (same loopback API as sessions/approvals)
    if (id.StartsWith("opencode:", StringComparison.Ordinal))
    {
        var request = BrowserPanel.Request.From(ctx.Request);
        var browserRequest = ctx.Connection.LocalPort == activeLanPort && !request.HasAuthorization && !string.IsNullOrEmpty(request.Cookie);
        var result = await OpenCodeConversation.ForPhoneAsync(() => cfg.Get().OpenCode, sessions.OpenCodeSource, id, ct,
            recipientStillAuthorized: browserRequest
                ? () => gate.BrowserAllowed(ctx.Connection.LocalPort, ctx.Request.IsHttps, request)
                : null);
        return result is null ? Results.NotFound() : Results.Json(result);
    }
    // a session inside WSL keeps its chat file in the distro's home; a distro that stopped is not read (that would start it)
    var home = sessions.ConversationHome(id, out var usable);
    var (rows, claudeDir) = sessions.ConversationSource(id);
    // a native extra-folder session is read from its own folder (ForPhone prefers claudeDir), so the WSL check doesn't apply
    usable |= claudeDir is not null;
    return Results.Json(ClaudeTranscript.ForPhone(cfg.Get().Claude.ShareConversation, usable ? rows : [], id, home, claudeDir));
});

// Codex uses the same PermissionRequest decision contract, through ~/.codex/hooks.json.
app.MapPost(CodexHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await CodexHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
app.MapGet("/api/codex/hook", () => Results.Json(new { installed = CodexHook.Installed(), path = CodexHook.HooksPath }));
#if WINDOWS
// Only the desktop client creates a question. The phone answers via the existing card API.
var phoneQuestions = new PhoneQuestions(TimeProvider.System);
app.MapPost(PhoneQuestions.Endpoint, (HttpRequest req, ConfigStore cfg, ApprovalStore approvals) =>
    phoneQuestions.HandleAsync(req, Port, cfg, approvals));
app.MapPost(PhoneQuestions.Endpoint + "/copy", (HttpRequest req, ConfigStore cfg) =>
    PhoneQuestions.CopyAddress(req, Port, cfg, PhoneBox.Agent.Clipboard.SetText));
// Even checking registration starts the CLI. Require a same-origin Settings POST for that, too.
var codexRegistration = new CodexMcpRegistration(CodexQuota.Find);
app.MapPost(CodexMcpRegistration.Route + "/status", (HttpRequest req, ConfigStore cfg) =>
    codexRegistration.HandleAsync(req, Port, cfg, checkOnly: true));
app.MapMethods(CodexMcpRegistration.Route, ["POST", "DELETE"], (HttpRequest req, ConfigStore cfg) =>
    codexRegistration.HandleAsync(req, Port, cfg, checkOnly: false));
#endif
app.MapPost("/api/codex/hook", (ConfigStore cfg) => CodexHook.Configure(true, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/codex/hook", (ConfigStore cfg) => CodexHook.Configure(false, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// DSH (DeepSeek Harness) approval bridge: a DSH plugin posts PermissionRequest JSON here and waits for the phone's
// Allow / Deny. No hook file is installed — the plugin owns the address. An empty response leaves DSH's own
// approval answerers in place; DSH's ctx.approval seam fails closed when nobody answers.
app.MapPost(DshHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    if (!cfg.Get().Dsh.PhoneApprovals) { approvals.Skipped("DSH", "Ask on the phone is off"); return Results.Text(""); }
    // the same 64 KB ceiling the other hook endpoints use: a request is a tool call, not a file
    if (await CopilotApprovals.ReadBody(req) is not { } input) return Results.Text("");
    var output = await DshHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// The Settings page installs or removes the DSH phone-bridge bundle in a profile through the DSH CLI (pnpm add/remove
// plus bundle selection). Only the settings page may change a profile; the GET lists the profiles it can choose from.
app.MapGet("/api/dsh/plugin", async (ConfigStore cfg, CancellationToken ct) =>
{
    var plugins = await DshPlugin.SnapshotAsync(cfg.Get().Dsh.Home, ct, probeVersions: true);
    return Results.Json(new
    {
        home = plugins.Home,
        bundlePath = DshPlugin.BundleDir,
        bundleReady = Directory.Exists(DshPlugin.BundleDir),
        targets = plugins.Targets.Select(t => new { profile = t.Profile, kind = t.Kind, cli = t.Cli,
            installed = t.Installed, home = t.Home, version = t.Version }),
    });
});
app.MapPost("/api/dsh/plugin", async (HttpRequest req, string? profile, string? home, ConfigStore cfg, CancellationToken ct) =>
{
    if (!PhoneQuestions.FromSettings(req, Port)) return Results.NotFound();
    DshBridgeDiscovery.Write(configDir, Port);
    var state = await DshPlugin.ChangeAsync(cfg.Get().Dsh.Home, profile ?? "", install: true, ct, app.Logger, home);
    return state switch
    {
        "installed" => Results.Json(new { state }),
        "not-found" => Results.NotFound(new { state }),
        _ => Results.Json(new { state }, statusCode: StatusCodes.Status500InternalServerError),
    };
});
app.MapDelete("/api/dsh/plugin", async (HttpRequest req, string? profile, string? home, ConfigStore cfg, CancellationToken ct) =>
{
    if (!PhoneQuestions.FromSettings(req, Port)) return Results.NotFound();
    var state = await DshPlugin.ChangeAsync(cfg.Get().Dsh.Home, profile ?? "", install: false, ct, app.Logger, home);
    return state switch
    {
        "absent" => Results.Json(new { state }),
        "not-found" => Results.NotFound(new { state }),
        _ => Results.Json(new { state }, statusCode: StatusCodes.Status500InternalServerError),
    };
});

// Cursor beforeShellExecution / beforeMCPExecution hooks (local only): the same phone decision in Cursor's own shape.
app.MapPost(CursorHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await CursorHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// installing in the distros (projects opened over Remote - WSL run their hooks there) follows "Also watch Cursor in
// WSL"; the distros installed to are recorded, so status and removal still find a hook there after turning it off
app.MapGet("/api/cursor/hook", (ConfigStore cfg) => Results.Json(CursorHook.Status(cfg.Get().Cursor.WatchWsl)));
app.MapPost("/api/cursor/hook", (ConfigStore cfg) => CursorHook.ConfigureAll(true, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Cursor.WatchWsl) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/cursor/hook", (ConfigStore cfg) => CursorHook.ConfigureAll(false, Port, cfg.Get().Claude.TimeoutSec, cfg.Get().Cursor.WatchWsl) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// Antigravity PreToolUse hook (local only): the same phone decision in Antigravity's own shape.
app.MapPost(AntigravityHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await AntigravityHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
app.MapGet("/api/antigravity/hook", () => Results.Json(AntigravityHook.Status()));
app.MapPost("/api/antigravity/hook", (ConfigStore cfg) => AntigravityHook.Configure(true, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/antigravity/hook", (ConfigStore cfg) => AntigravityHook.Configure(false, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// WorkBuddy answers the same Claude-protocol PermissionRequest hook; its settings file is ~/.workbuddy/settings.json
// and the endpoint is its own one, so WorkBuddy's prompts follow WorkBuddy's switches, not Claude's.
app.MapPost(WorkBuddyHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await ClaudeHook.HandleWorkBuddyAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// WorkBuddy's Elicitation hook (local only): a form or question while the user is away, which
// otherwise just hangs the chat. Only the question text and the option labels are shown on the
// phone; no answer in time leaves the form to WorkBuddy's own UI. The hook entry in the
// settings file is set up by hand (see docs/WORKBUDDY.md).
app.MapPost(WorkBuddyHook.ElicitationEndpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await WorkBuddyElicitation.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// The phone-safe facts (installed flag, approval switch) reach the phone inside the "work"
// feed instead: this read would need the settings path in it (the local page names the file),
// and that path carries the user's home folder — it never goes out, so the endpoint stays local.
app.MapGet("/api/workbuddy/hook", () => Results.Json(new
{
    installed = WorkBuddyHook.Installed(),
    path = WorkBuddyHook.SettingsPath,
    // both editions' files, like Claude's paths: the page names where Install would write
    paths = WorkBuddyHook.SettingsPaths.Select(p => new { label = p == WorkBuddyHook.SettingsPath ? null : "Global", path = p, exists = File.Exists(p), installed = ClaudeHook.Installed(p, WorkBuddyHook.Endpoint) }),
}));
app.MapPost("/api/workbuddy/hook", (ConfigStore cfg) => WorkBuddyHook.Configure(true, Port, cfg.Get().WorkBuddy.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/workbuddy/hook", (ConfigStore cfg) => WorkBuddyHook.Configure(false, Port, cfg.Get().WorkBuddy.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
// What WorkBuddy's Allow always remembered, for the settings page's list, and Forget / Forget all. Settings page only:
// not in Lan.AllowedOverLan or UsbLink's list, so the phone can neither read the workspace paths nor clear them.
app.MapGet("/api/workbuddy/always", () => WorkBuddyAlways.ForSettings() is { } list
    ? Results.Json(list) : Results.StatusCode(StatusCodes.Status500InternalServerError));
app.MapDelete("/api/workbuddy/always", (string? key) => WorkBuddyAlways.ForgetFromSettings(key)
    ? Results.Ok() : Results.StatusCode(StatusCodes.Status500InternalServerError));

// GitHub Copilot CLI remote approval: the bridge registers a permissionRequest, polls it and may cancel it. These are webhook
// paths (the webhook key reaches them over the Wi-Fi port); the decision itself only comes from the phone, below.
app.MapPost(CopilotApprovals.Endpoint, async (HttpRequest req, CopilotApprovals copilot) =>
{
    if (await CopilotApprovals.ReadBody(req) is not { } body) return Results.BadRequest(new { error = "the body must be JSON of at most 64 KB" });
    var (status, result) = copilot.Create(body);
    return Results.Json(result, statusCode: status);
});
app.MapGet(CopilotApprovals.Endpoint + "/history", (CopilotApprovals copilot) => Results.Json(new { items = copilot.History() }));
app.MapGet(CopilotApprovals.Endpoint + "/{id}", (string id, string? session, CopilotApprovals copilot) =>
    copilot.Get(id, session) is { } state ? Results.Json(state) : Results.NotFound());
app.MapDelete(CopilotApprovals.Endpoint + "/{id}", (string id, string? session, CopilotApprovals copilot) =>
    copilot.Cancel(id, session) ? Results.Ok() : Results.NotFound());
// Pi and Gentle Shell approve through a Pi extension PhoneBox writes into the agent's extensions folder: a tool call
// that changes something waits for the phone, and only a Deny blocks it (no phone, no answer or PhoneBox closed leaves
// the call alone, so the extension can stop a tool but never run one).
app.MapPost(PiHook.Endpoint, async (HttpRequest req, ConfigStore cfg, ApprovalStore approvals, SessionMonitor sessions) =>
{
    JsonElement input;
    try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted); input = doc.RootElement.Clone(); }
    catch (JsonException) { return Results.Text(""); }
    var output = await PiHook.HandleAsync(input, cfg, approvals, sessions, req.HttpContext.RequestAborted);
    return output is null ? Results.Text("") : Results.Json(output);
});
// installed while any agent folder has the file, so Remove stays reachable when one of them couldn't be written
app.MapGet("/api/pi/hook", () =>
{
    var targets = PiHook.Targets();
    return Results.Json(new
    {
        installed = targets.Any(t => t.Installed),
        path = (targets.FirstOrDefault(t => t.Installed) ?? targets[0]).Path,
        paths = targets,
    });
});
app.MapPost("/api/pi/hook", (ConfigStore cfg) => PiHook.ConfigureAll(true, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());
app.MapDelete("/api/pi/hook", (ConfigStore cfg) => PiHook.ConfigureAll(false, Port, cfg.Get().Claude.TimeoutSec) is { } err ? Results.BadRequest(new { error = err }) : Results.Ok());

// Permission prompts waiting for the phone (posted by an AI coding agent hook).
// now is this agent's clock in epoch ms: the phone's countdown and lock check compare the
// cards' expiresAt against the agent's now (via its own clock plus the offset), so a phone
// whose clock drifts neither locks a card early nor rings one back after it is gone.
app.MapGet("/api/approvals", (ApprovalStore a) =>
    Results.Json(new { items = a.Snapshot(), now = a.AgentNow() }));
ApprovalApi.Map(app, gate); // decided from the phone's ports only
// A DSH approval is offered on both the computer and the phone. When one side answers first, the bridge withdraws
// the other side's card by id so it does not linger. Only DSH cards can be withdrawn this way.
// Withdrawal stays available after the phone switch is turned off so a pending card can still be cleaned up.
app.MapDelete("/api/hooks/dsh/approval/{id}", (string id, ApprovalStore a) =>
    a.WithdrawById(id, "DSH") ? Results.Ok() : Results.NotFound());

// Spectrum bars widget: each call keeps audio capture running for a few seconds and returns the latest bands
// (the live stream also sends them as "spectrum" events; panels without the stream poll this instead).
// Only band levels leave the agent, never audio; nothing is captured unless an enabled page has the widget.
app.MapGet("/api/spectrum", (SpectrumAnalyzer spectrum) =>
{
    var shown = spectrum.Want();
    return Results.Json(new { shown, active = spectrum.Active, fps = SpectrumAnalyzer.Fps, b = shown ? spectrum.Frame() : null });
});

// Output of a command widget (the command itself stays here).
app.MapGet("/api/widget/{page}/{widget}", CommandRunner.Answer);

app.MapGet("/api/config", (ConfigStore cfg, HttpRequest req, ShortcutIconUploads icons, SoundUploads sounds, WallpaperStore wallpaper, PagePictures pagePictures, FontStore font, PluginStore pluginStore) =>
{
    var (settings, version) = cfg.GetLive();
    // the phone the request came from (its tunnel key) is the one "Phone to use" names, also by a remembered phone's
    // serial number while it is on Wi-Fi ADB
    var standby = req.HttpContext.Connection.LocalPort == usb.Port && !string.IsNullOrEmpty(settings.DeviceSerial)
        && adbReverse.PinnedAny(settings, usb.SerialsOf(req.Headers.Authorization));
    var device = req.Headers["X-PhoneBox-Device"].ToString();
    return Results.Json(new
    {
        version = version.ToString(CultureInfo.InvariantCulture),
        config = settings.ToPublic(device,
            s => icons.Revision(s.Id) is { } up ? (up, true) : (ShortcutIcons.Revision(s), false), wallpaper.Revision(), standby,
            pagePicture: pagePictures.Revision, soundRev: sounds.Revision, customFont: font.Info(),
            plugins: pluginStore.Announce(settings, device), minSize: t => pluginStore.MinSize(settings, t))
    });
});

// The custom font (Appearance › Font › Custom font), for widgets whose appearance font is "custom". The panel asks with
// ?v=<revision>, so the file may be kept for good, like the wallpaper.
app.MapGet("/api/font", (FontStore font, HttpResponse res, string? v) =>
{
    if (font.Read(v) is not { } found) return Results.NotFound();
    res.Headers.CacheControl = v is null ? "no-store" : "private, max-age=31536000, immutable";
    res.Headers.XContentTypeOptions = "nosniff";
    return Results.File(found.Bytes, found.ContentType);
});
// What the settings page shows and hands to its live preview; uploading and removing are local only like the
// wallpaper's, and bump the settings version so connected phones load the new font.
app.MapGet("/api/settings/font", (FontStore font) => Results.Json(new { font = PublicFont(font.Info()) }));
app.MapPost("/api/settings/font", (HttpRequest req, ConfigStore cfg, FontStore font) => UploadFontAsync(req, cfg, font));
app.MapDelete("/api/settings/font", (HttpRequest req, ConfigStore cfg, FontStore font) =>
{
    lock (IconCommit)
    {
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var error = font.Remove();
        cfg.Touch(); // also when a file stayed: the panel must load whatever is there now
        return error is null ? Results.Ok(new { version = cfg.VersionText })
            : Results.Json(new { error, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
    }
});

// The panel's wallpaper (Settings › Display), or with ?page=<id> that page's own picture (its photo background's "A
// picture for this page", Settings › Pages). The panel asks with ?v=<revision>, so the picture may be kept for good.
app.MapGet("/api/wallpaper", (WallpaperStore wallpaper, PagePictures pagePictures, ConfigStore cfg, HttpResponse res, string? v, string? page) =>
    WallpaperFile(wallpaper, pagePictures, cfg, res, v, page));
// Uploading and removing it: under /api/settings, so local only like the rest of the settings API. The version bump
// tells connected phones to load the config, and with it the new revision. A page picture needs a saved page.
app.MapPost("/api/settings/wallpaper", (HttpRequest req, ConfigStore cfg, WallpaperStore wallpaper, PagePictures pagePictures, string? page) =>
    UploadWallpaperAsync(req, cfg, wallpaper, pagePictures, page));
app.MapDelete("/api/settings/wallpaper", (HttpRequest req, ConfigStore cfg, WallpaperStore wallpaper, PagePictures pagePictures, string? page) =>
{
    lock (IconCommit)
    {
        if (page is not null && !cfg.GetLive().Config.Pages.Any(p => p.Id == page)) return Results.NotFound(new { error = UnknownPage });
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var error = page is null ? wallpaper.Remove() : pagePictures.Remove(page);
        cfg.Touch(); // also when a file stayed: the panel must load whatever is there now
        return error is null ? Results.Ok(new { version = cfg.VersionText })
            : Results.Json(new { error, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
    }
});

// Phones that have talked to this agent, with their settings (Settings › Phones).
app.MapGet("/api/phones", (ConfigStore cfg) =>
{
    var c = cfg.Get();
    var seen = PhoneRegistry.All().ToDictionary(p => p.Id);
    var ids = seen.Keys.Union(c.Phones.Select(p => p.Id)).Where(id => !c.IsPhoneBlocked(id));
    return Results.Json(ids.Select(id => new
    {
        id,
        model = seen.TryGetValue(id, out var s) ? s.Model : null,
        lastSeen = s?.LastSeen,
        via = s?.Via,
        webView = s?.WebView,
        appVersion = s?.AppVersion,
        viewport = s?.Viewport,
        chromium = s?.Engine,
        webviewProblem = s is null ? null : WebViewDoctor.Diagnose(s.WebView, s.Model, s.Engine),
        name = c.Phones.FirstOrDefault(p => p.Id == id)?.Name,
        pages = c.Phones.FirstOrDefault(p => p.Id == id)?.Pages,
    }).OrderByDescending(p => p.lastSeen ?? 0));
});

static IResult PhoneAccessResponse(PhoneAccess.Result r, ConfigStore cfg) => r.Status switch
{
    200 => Results.Json(new { ok = true, warning = r.Error, version = r.Version, blockedPhoneIds = r.BlockedPhoneIds, phones = r.Phones }),
    409 => Results.Json(new { error = r.Error, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict),
    _ => Results.BadRequest(new { error = r.Error }),
};

app.MapPost("/api/phones/{id}/disconnect", (string id, HttpRequest req, ConfigStore cfg, UsbLink usbLink) =>
{
    long? expected = long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null;
    return PhoneAccessResponse(PhoneAccess.SetBlocked(cfg, id, blocked: true, expected, usbLink), cfg);
});

app.MapPost("/api/phones/{id}/allow", (string id, HttpRequest req, ConfigStore cfg, UsbLink usbLink) =>
{
    long? expected = long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null;
    return PhoneAccessResponse(PhoneAccess.SetBlocked(cfg, id, blocked: false, expected, usbLink), cfg);
});

app.MapGet("/api/art", (int? id, MediaMonitor media, KodiMonitor kodi, SonosMonitor sonos) =>
    id >= SonosMonitor.FirstArtId ? (sonos.Art(id.Value) is { } cover ? Results.File(cover.Bytes, cover.Mime) : Results.NotFound())
    : id >= KodiMonitor.FirstArtId ? (kodi.Art(id.Value) is { } picture ? Results.File(picture.Bytes, picture.Mime) : Results.NotFound())
    : media.Art is { } art ? Results.File(art.Bytes, art.Mime) : Results.NotFound());

// A Now playing or Synced lyrics widget on screen asks every few seconds: the agent reads the players every second
// only while one does (on macOS each reading starts nowplaying-cli, #523)
// The media apps this computer has now, for Settings › Now playing to offer as apps to follow or ignore (#1826). Only the
// local port answers: Settings asks, no phone does, and the list is not in the state frame or the phone's config.
app.MapGet("/api/media/apps", (HttpRequest req, MediaMonitor media) =>
    req.HttpContext.Connection.LocalPort != Port ? Results.NotFound()
        : Results.Json(new { apps = media.Players().Select(p => new { key = p.Key, name = p.Name }) }));
app.MapGet("/api/media", (HttpRequest req, MediaMonitor media, ControlDeck deck, KodiMonitor kodi, SonosMonitor sonos, ConfigStore cfg) =>
{
    kodi.Want();
    if (SonosMonitor.ShownOn(cfg.Get(), req.Headers["X-PhoneBox-Device"].ToString())) sonos.Want();
    return Results.Json(new { media = deck.EffectiveMedia(media.Snapshot()) });
});
// settings page only (not in Lan.AllowedOverLan): whether a Kodi answers at what is typed
app.MapPost("/api/kodi/test", async (KodiConfig body, KodiMonitor kodi, CancellationToken ct) => Results.Json(await kodi.Test(body, ct)));
app.MapPost("/api/sonos/test", async (SonosConfig body, SonosMonitor sonos, CancellationToken ct) => Results.Json(await sonos.Test(body, ct)));
app.MapPost("/api/media/{action}", async (string action, long? ms, MediaMonitor media, ControlDeck deck, CancellationToken ct) =>
{
    var outcome = await deck.RunWithMediaFocusAsync(async token =>
    {
        var sysSnapshot = media.Snapshot();
        // the buttons act on the player that is shown, and this one takes none: not on another one behind it
        if (deck.EffectiveMedia(sysSnapshot) is { ReadOnly: true } shown) return (Ok: false, Media: shown);
        if (await deck.TryControlRadioMediaCoreAsync(action, sysSnapshot, token) is { } radioHandled)
            return (Ok: radioHandled, Media: deck.EffectiveMedia(media.Snapshot()));
        var starting = action is "next" or "prev" || (action == "playpause" && sysSnapshot?.Playing != true);
        var ok = await media.Control(action, ms);
        if (ok && starting) deck.StopAllRadios();
        return (Ok: ok, Media: deck.EffectiveMedia(media.Snapshot()));
    }, ct);
    StateSignal.Poke();
    return outcome.Ok ? Results.Json(new { ok = true, media = outcome.Media }) : Results.BadRequest();
});

// Now Playing swipes between the players that have a media session (Windows)
app.MapPost("/api/media/select", async (int? step, MediaMonitor media, ControlDeck deck, ConfigStore cfg) =>
{
    // the same opt-in as the volume row: only while an enabled Now Playing widget allows controlling the player
    if (!ControlDeck.MediaVolumeAllowed(cfg.Get())) return Results.NotFound();
    var ok = await media.Select(step ?? 1);
    if (ok) StateSignal.Poke();
    return ok ? Results.Json(new { ok = true, media = deck.EffectiveMedia(media.Snapshot()) }) : Results.BadRequest();
});

// Now Playing's volume row: the playing app's own volume in the mixer (Chrome for a YouTube video, Spotify for
// Spotify), not the whole computer's. A player without its own mixer session falls back to the master volume.
app.MapPost("/api/media/volume", (int? level, string? op, MediaMonitor media, ControlDeck deck, AudioControl audio, ConfigStore cfg) =>
{
    // only while an enabled Now Playing widget allows the volume row to control the playing app
    if (!ControlDeck.MediaVolumeAllowed(cfg.Get())) return Results.NotFound();
    var shown = deck.EffectiveMedia(media.Peek());
    if (shown is { ReadOnly: true }) return Results.BadRequest(); // a player elsewhere: this computer's volume is not its own
    var result = deck.SetMediaAppVolume(shown, level, op);
    if (result.Outcome == MediaVolumeOutcome.Applied && result.Audio is { } app)
    {
        StateSignal.Poke();
        return Results.Json(new { volume = app.Volume, muted = app.Muted, canControl = true, perApp = true });
    }
    // it has a mixer session but the write failed: do not change the master volume instead
    if (result.Outcome == MediaVolumeOutcome.Failed)
        return Results.Json(new { error = "The playing app's volume could not be changed." }, statusCode: 500);
    // no session of its own: the master volume, as before
    var ok = op switch
    {
        "mute" => audio.ToggleMute(),
        "up" => audio.Step(+5),
        "down" => audio.Step(-5),
        _ when level is { } l => audio.SetVolume(l),
        _ => false,
    };
    if (ok) StateSignal.Poke();
    return VolumeReply.For(ok, audio.Current, a => new { volume = a.Volume, muted = a.Muted, canControl = a.CanControl, perApp = false });
});

app.MapPost("/api/volume", (int? level, string? op, AudioControl audio) =>
{
    var ok = op switch
    {
        "mute" => audio.ToggleMute(),
        "up" => audio.Step(+5),
        "down" => audio.Step(-5),
        _ when level is { } l => audio.SetVolume(l),
        _ => false,
    };
    if (ok) StateSignal.Poke(); // the phone's other screens and widgets see it now, not at the next second
    return VolumeReply.For(ok, audio.Current, a => a);
});

app.MapGet("/api/quotas", (QuotaMonitor q, string? panel) =>
{
    // the settings page and scripts read them too: the CodexBar CLI runs for a while after each request, and so does
    // the Claude check after one that is not the panel's own (?panel=1: the panel asks for what it shows, which the
    // Claude check already follows). A string, not a bool: a bool binds only true/false and answers "1" with a 400,
    // and any other value is simply not the panel's.
    q.Asked(panel == "1");
    return Results.Json(new { providers = q.Snapshot(), overview = q.Overview() });
});
// The refresh button on a Claude card: see QuotaMonitor.ReadClaudeAgain. It takes no parameters and answers like the GET,
// once the read is done, or after 20 s with what there is.
app.MapPost("/api/quotas/refresh", async (QuotaMonitor q, HttpContext ctx) =>
{
    try { await q.ReadClaudeAgain().WaitAsync(TimeSpan.FromSeconds(20), ctx.RequestAborted); }
    catch (TimeoutException) { }
    return Results.Json(new { providers = q.Snapshot(), overview = q.Overview() });
});
app.MapGet("/api/llamaswap", (LlamaSwapMonitor m) =>
{
    // every ask keeps the router being asked for a while (LlamaSwapMonitor.IdleGap); with none, it is not asked at all
    m.NotePhoneAsk();
    // the snapshot is taken on the refresh timer, but the in-flight list and its elapsed times come straight from
    // the event stream, so the phone reads them fresh on every poll. Both come from one router (ReadForPhone), and
    // an offline snapshot carries no live rows. Only what the widget shows leaves the machine: per request the id,
    // the model and how long it has been running - never the path or the byte count.
    var (s, inflight) = m.ReadForPhone();
    // A null snapshot means either no address, or an address whose first refresh has not finished yet: report
    // which, so the widget can say "set the address" (not "offline") or "loading" (not "set the address").
    if (s is null) return Results.Json(new { connected = false, configured = m.HasAddress, error = (string?)null });
    // the projection is one static method with a test of its own: the same list serialized any other way would
    // also send the request path and the response byte count, which is what must never leave the machine
    var view = LlamaSwapMonitor.InflightView(inflight);
    return Results.Json(new
    {
        connected = s.Connected,
        error = s.Error,
        version = s.Version,
        loadedModels = s.LoadedModels,
        genTps = s.GenTps,
        todayRequests = s.TodayRequests,
        todayInputTokens = s.TodayInputTokens,
        todayOutputTokens = s.TodayOutputTokens,
        lastRequestAt = s.LastRequestAt,
        inflight = inflight.Count,
        inflightRequests = view
    });
});

// The Basalt widget: the local engine's status and its own numbers, from the monitor's last refresh. Only
// these fields leave the machine; the address and the API key stay on this computer.
app.MapGet("/api/basalt", (BasaltMonitor m) =>
{
    // Every ask keeps the monitor's idle gate open: the engine is polled only while a widget shows this card.
    m.NotePhoneAsk();
    var s = m.ReadForPhone();
    // A null snapshot means either no address, or an address whose first refresh has not finished yet: report
    // which, so the widget can say "set the address" (not "offline") or "loading" (not "set the address").
    if (s is null) return Results.Json(new { connected = false, configured = m.HasAddress, error = (string?)null });
    var mt = s.Metrics;
    return Results.Json(new
    {
        connected = s.Connected,
        error = s.Error,
        status = s.Status,
        model = s.Model,
        loaded = s.Loaded,
        loading = s.Loading,
        maxContext = s.MaxContext,
        images = s.Images,
        models = s.Models,
        version = mt?.Version,
        state = mt?.State,
        tokS = mt?.TokS,
        slots = mt is null ? null : new { total = mt.SlotsTotal, active = mt.SlotsActive, queueDepth = mt.QueueDepth },
        kv = mt is null ? null : new { used = mt.KvUsed, capacity = mt.KvCapacity },
        totals = mt is null ? null : new { requests = mt.Requests, prompt = mt.PromptTokens, reused = mt.ReusedTokens },
        history = mt?.History,
        experts = mt is null || mt.ExpertTier is null ? null : new { total = mt.ExpertTotal, slots = mt.ExpertSlots, tier = mt.ExpertTier, routed = mt.ExpertRouted },
    });
});

app.MapGet("/api/work", (SessionMonitor s, GitHubMonitor gh, ConfigStore cfg) =>
{
    var c = cfg.Get();
    return Results.Json(WorkFeed.Build(s, gh, c.WorkBuddy, WorkBuddyHook.InstalledCached(), hermes: c.Hermes));
});

app.MapGet("/api/proxy", (string? url, CancellationToken ct) => WidgetFeedProxy.FetchAsync(url, ct));

app.MapGet("/api/procs", (ProcessMonitor procs, int? top, string? group) =>
{
    var all = procs.Snapshot(group == "app"); // ?group=app: one row per app (Group by app)
    var limit = Math.Clamp(top ?? 40, 1, 200);
    var groups = all.Count <= limit
        ? all
        : all.Take(limit).Concat(all.OrderByDescending(g => g.MemMb).Take(Math.Min(limit, 50))).DistinctBy(g => g.Name).ToList();
    return Results.Json(new { total = all.Sum(g => g.Count), groupCount = all.Count, groups });
});

app.MapGet("/api/procs/icon", (string name, ProcessMonitor procs) =>
    procs.Icon(name) is { } png ? Results.File(png, "image/png") : Results.NotFound());

app.MapGet("/api/procs/detail", (string name, string? group, ProcessMonitor procs) => Results.Json(procs.Detail(name, group == "app")));

// All apps widget: the installed applications, their icons, and opening one by id (never by path).
app.MapGet("/api/apps", (AppCatalog apps) => Results.Json(new
{
    supported = AppCatalog.Supported,
    canOpen = AppCatalog.Supported && apps.OpenAllowed(),
    apps = apps.List().Select(a => new { id = a.Id, name = a.Name }),
}));
app.MapGet("/api/apps/icon", async (string id, AppCatalog apps, HttpResponse res, CancellationToken ct) =>
{
    if (await apps.IconAsync(id, ct) is not { } png) return Results.NotFound();
    res.Headers.CacheControl = "private, max-age=86400"; // icons do not change; the phone may keep them
    return Results.File(png, "image/png");
});
app.MapPost("/api/apps/open", (string id, AppCatalog apps, CancellationToken ct) =>
    apps.Open(id, ct) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { ok = true }));

// ?name=X ends every instance of X; ?pid=N ends one process together with its children.
app.MapPost("/api/procs/kill", (string? name, int? pid, ProcessMonitor procs, ConfigStore cfg) =>
{
    if (!cfg.Get().AllowKill())
        return Results.Json(new KillResult(0, 0, "Terminating processes is disabled in the settings"), statusCode: 403);
    var r = pid is { } id ? procs.KillPid(id) : procs.Kill(name ?? "");
    return r.Killed > 0 ? Results.Json(r) : Results.Json(r, statusCode: 409);
});

// ?value=37: a number for a key that takes one (its settings give a range); see ShortcutValues
app.MapPost("/api/run/{id}", (string id, bool? hold, string? value, ConfigStore cfg, PushStore push, AudioControl audio, ILogger<Program> log) =>
    RunShortcutForPhone(cfg.Get(), id, log, push, audio, hold == true, value));

// Real icon for a shortcut: an image the user uploaded (settings page) takes priority; otherwise its program's own
// icon, when its command is an actual file on disk. 404 when neither exists (shell addresses, protocol handlers,
// URLs, builtin: commands, and App Execution Alias stubs with no icon of their own), so the phone shows the emoji.
// upload=true: the upload only (see ShortcutIcons.Picture).
// output=true: a saved Output selection or Device batteries picture, never a program icon.
app.MapGet("/api/shortcuts/icon", (string id, bool? upload, bool? output, ConfigStore cfg, ShortcutIconUploads icons, OutputIcons outputIcons, HttpResponse res) =>
{
    var config = cfg.Get();
    var picture = output == true ? outputIcons.Read(id, config)
        : config.Shortcuts.FirstOrDefault(s => s.Id == id) is { } sc ? ShortcutIcons.Picture(sc, icons, upload == true) : null;
    if (picture is not { } found) return Results.NotFound();
    // Only device pictures are addressed by content hash. A shortcut id can keep its name across uploads.
    if (output == true) res.Headers.CacheControl = "private, max-age=31536000, immutable";
    res.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    return Results.File(found.Bytes, found.ContentType);
});

// Uploads a custom icon for a shortcut (PNG, WEBP or SVG, 512 KB max); replaces any previous upload for it.
// Under /api/settings, not /api/shortcuts: local-only like the rest of the settings API, since over Wi-Fi the
// phone only ever needs to read an icon (GET /api/shortcuts/icon, above), never write one.
app.MapPost("/api/settings/shortcut-icon", (string id, HttpRequest req, ConfigStore cfg, ShortcutIconUploads icons) =>
    UploadShortcutIconAsync(id, req.Headers["X-Config-Version"], req.Body, req.ContentType, cfg, icons));

// Immutable uploads need no version bump. A successful settings save publishes the chosen pictures and
// discards unused ones under the same lock, so a stale tab cannot upload against an already replaced config.
app.MapPost("/api/settings/output-icon", async (bool? battery, HttpRequest req, ConfigStore cfg, OutputIcons outputIcons) =>
{
    var bytes = await ShortcutIconUploads.ReadBounded(req.Body);
    lock (IconCommit)
    {
        if (cfg.VersionConflict(req.Headers["X-Config-Version"]))
            return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var err = outputIcons.Save(req.ContentType, bytes, out var id, battery == true);
        return err is null ? Results.Ok(new { id }) : Results.BadRequest(new { error = err });
    }
});

// Removes a shortcut's uploaded icon; it falls back to its auto-detected program icon, or the emoji.
app.MapDelete("/api/settings/shortcut-icon", (string id, HttpRequest req, ConfigStore cfg, ShortcutIconUploads icons) =>
{
    lock (IconCommit)
    {
        if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound();
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        if (!icons.Remove(id))
            return Results.Json(new { error = "Could not remove the custom icon. Check that the file is writable and try again." }, statusCode: StatusCodes.Status409Conflict);
        cfg.Touch();
        return Results.Ok(new { version = cfg.VersionText });
    }
});

// Custom notification sound for a fixed kind (finish | approval | notify), served to the phone with ?v=<revision>.
app.MapGet("/api/sound/{kind}", (string kind, string? v, SoundUploads sounds, HttpResponse res) =>
    SoundFile(sounds, res, kind, v));

// The voice clip a spoken notification names ("audio"), read-only and only by its id (see VoiceClips). 404 while
// Settings > General > Display > Let notifications speak is off.
app.MapGet("/api/voice/{id}", (string id, VoiceClips clips, ConfigStore cfg, HttpResponse res) =>
    VoiceFile(clips, cfg.Get().Display, res, id));

// Uploads a custom notification sound (MP3, WAV or OGG, 512 KB max); local-only under /api/settings.
app.MapPost("/api/settings/sound", (string kind, HttpRequest req, ConfigStore cfg, SoundUploads sounds) =>
    UploadSoundAsync(kind, req.Headers["X-Config-Version"], req.Body, req.ContentType, cfg, sounds));

// Removes a custom notification sound so the panel reverts to the selected built-in tone.
app.MapDelete("/api/settings/sound", (string kind, HttpRequest req, ConfigStore cfg, SoundUploads sounds) =>
{
    if (!SoundUploads.IsValidKind(kind)) return Results.NotFound();
    lock (IconCommit)
    {
        if (cfg.VersionConflict(req.Headers["X-Config-Version"])) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        if (!sounds.Remove(kind))
            return Results.Json(new { error = "Could not remove the custom sound. Check that the file is writable and try again." }, statusCode: StatusCodes.Status409Conflict);
        cfg.Touch();
        return Results.Ok(new { version = cfg.VersionText });
    }
});

// the Trackpad's virtual touchpad on Linux goes when the agent stops
app.Lifetime.ApplicationStopping.Register(() => { try { KeySender.TrackpadStopping(); } catch { } });
app.Lifetime.ApplicationStarted.Register(() =>
    app.Logger.LogInformation("PhoneBox agent {Version} ready on http://127.0.0.1:{Port}, phone USB port {UsbPort} (config: {Path})",
        AppPaths.Version, Port, usb.Port, configPath));
// --open-settings: the Linux package's launcher starts the agent with it, so a start from the applications menu opens the
// settings page as a second launch does, once the agent listens (#1955). The systemd service does not pass it.
if (args.Contains("--open-settings"))
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { FeedMonitor.OpenInBrowser(new Uri(endpoint.SettingsUrl)); }
        catch (Exception e) { app.Logger.LogWarning("could not open the settings page: {Message}", e.Message); }
    });
// a second launch opens the installed agent's port; after a port change the AI agents' hooks still post to the old one:
// move them (#682). A development agent does neither.
if (!endpoint.FromArgument)
{
    app.Lifetime.ApplicationStarted.Register(() => HookPorts.NoteRunningPort(configDir, Port, app.Logger));
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() =>
        HookPorts.Move(configDir, Port, HookPorts.Kinds(configStore.Get()), app.Logger)));
}
if (lanPortProblem is not null)
    app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogWarning(
        "Wi-Fi is off: port {LanPort} could not be opened ({Problem}). Choose another port in Settings › Wi-Fi{Hint}",
        lanCfg.Port, lanPortProblem,
        OperatingSystem.IsWindows() && lanPortProblem == "reserved"
            ? "; `netsh interface ipv4 show excludedportrange protocol=tcp` lists the ports Windows reserves" : ""));

// #1008: a background service that failed stopped the host and the agent exited with 0, so launchd and systemd left it
// down. HostFailure notes the failed services (and names them in the log) as the host begins stopping; the exit code
// below says it. Resolved now: Run disposes the services.
var hostFailure = app.Services.GetRequiredService<HostFailure>();

// macOS, running as PhoneBox.app: the main thread belongs to the menu bar icon and the host runs beside it (MenuBarHost)
try
{
    if (!MenuBarHost.TryRun(app, args, endpoint, configDir)) app.Run();
}
// should the host ever pass the failure it stopped for on (it is logged above), the exit code below still says it
catch (Exception) when (hostFailure.Failures.Count > 0) { }

// Restart requested from the settings page (e.g. Wi-Fi turned on): hand over to a fresh instance.
single.ReleaseMutex();
single.Dispose();
var restartUnderServiceManager = false;
if (AppRestart.Requested && (AppRestart.Executable ?? Environment.ProcessPath) is { } exe)
{
    if (AppRestart.ServiceManaged(Environment.GetEnvironmentVariable, Environment.ProcessId, AppRestart.ParentName)) restartUnderServiceManager = true;
    else System.Diagnostics.Process.Start(AppRestart.StartInfo(exe, args));
}
Environment.ExitCode = HostFailure.ExitCodeFor(restartUnderServiceManager, hostFailure.Failures.Count > 0);

static void AddMonitor<T>(IServiceCollection s) where T : class, IHostedService
{
    s.AddSingleton<T>();
    s.AddHostedService(sp => sp.GetRequiredService<T>());
}

/// <summary>Body of POST /api/pair/claim.</summary>
internal sealed record PairClaim(string? Code);

/// <summary>Body of POST /api/conversation/process.</summary>
internal sealed record HomeAssistantVoiceRequest(string? Text);

public partial class Program
{
    /// <summary>Merges the two editions' pages into one list plus one cursor. The
    /// cursor is the page boundary the merge actually cut at, not one store's own
    /// boundary: a store's Next points at its page end, and rows of the other store
    /// can sit between the two stores' ends. The newer of the two boundaries is the
    /// position the merged page can vouch for; rows newer than it are shown now,
    /// older ones come with the next page — the next request pages BOTH stores under
    /// this one common cursor, so every row cut here returns from its own store and
    /// nothing is skipped and nothing is shown twice. Cutting at the boundary can
    /// leave this page shorter than PageSize while a store still has rows: those rows
    /// ride the next page. A store with no further page contributes no boundary at
    /// all — an unavailable store answers no Next, so its rows stay on this page.
    /// The boundary row itself stays: its own store showed it and the next request's
    /// keyset (strictly below the bound) never returns it again.</summary>
    internal static (List<WorkBuddyHistoryRow> Items, string? Next) MergeHistoryPages(
        List<WorkBuddyHistoryRow> merged, WorkBuddyHistoryResult cn, WorkBuddyHistoryResult gl)
    {
        (long Since, string Id)? bound = null;
        if (cn.Next is { } cnNext && gl.Next is { } glNext)
        {
            // The newer boundary wins: one store's page can end far above the
            // other's, and the merged page must only vouch for rows past the
            // shallower of the two ends — the other store's remaining rows sit
            // deeper than that. When the two ends share a since, the larger
            // bare id wins: the store it came from resumes exactly at it, and
            // the other store's keyset (id < bound) reaches past its own page
            // end, so no row between the two ends is stranded — the smaller
            // id would hide that store's rows in between forever.
            var cb = BoundaryOf(cnNext);
            var gb = BoundaryOf(glNext);
            bound = cb.Since != gb.Since
                ? (cb.Since > gb.Since ? cb : gb)
                : (string.CompareOrdinal(cb.Id, gb.Id) > 0 ? cb : gb);
        }
        else if (cn.Next is { } onlyCn) bound = BoundaryOf(onlyCn);
        else if (gl.Next is { } onlyGl) bound = BoundaryOf(onlyGl);
        if (bound is not { } b) return (merged, null);

        // drop the rows the next page would otherwise show twice — everything
        // strictly below the bound in (since, bare id) order — then emit the
        // cursor. The bound row itself stays: its own store showed it and that
        // store's next keyset (id < bound) never returns it again. Ids here
        // carry the edition prefix and the cursor's id segment is bare, so the
        // prefix is stripped from each side exactly once.
        var items = merged.Where(r => r.Since > b.Since
            || (r.Since == b.Since && string.CompareOrdinal(r.Id[WorkBuddyHistory.PrefixOf(r.Id).Length..], b.Id) >= 0)).ToList();
        string? next = null;
        if (items.Count > 0)
            next = "m:" + b.Since + ":" + b.Id;
        return (items, next);
    }

    /// <summary>Splits the id /api/work/usage is asked for into the bare session id and the edition to read
    /// under. The row's prefix names the edition: <c>workbuddy-ai:</c> reads ~/.workbuddy-ai, <c>workbuddy:</c>
    /// reads ~/.workbuddy, and a bare id (the shape an older phone sends) answers a null edition, which the
    /// usage reader takes as the CN default it always read. The id is not judged here: the caller still
    /// refuses one <see cref="WorkBuddyIds.Usable"/> does not accept.</summary>
    internal static (string? Id, WorkBuddyEdition? Edition) SplitUsageId(string? id)
    {
        if (id is null) return (null, null);
        if (id.StartsWith("workbuddy-ai:", StringComparison.Ordinal)) return (id["workbuddy-ai:".Length..], WorkBuddyEdition.Global);
        if (id.StartsWith("workbuddy:", StringComparison.Ordinal)) return (id["workbuddy:".Length..], WorkBuddyEdition.Cn);
        return (id, null);
    }

    /// <summary>Parses a page cursor ("m:&lt;since&gt;:&lt;bareId&gt;") into its bound, so the merged
    /// history can compare the two stores' page ends and cut the merged list at the newer one.</summary>
    internal static (long Since, string Id) BoundaryOf(string cursor)
    {
        var parts = cursor.Split(':', 3);
        return (long.Parse(parts[1]), parts[2]);
    }

    internal static bool IsHomeAssistantVoiceJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var mediaType = contentType.Split(';', 2)[0].Trim();
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || (mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
                && mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));
    }

    internal static async Task<(int Status, HomeAssistantVoiceRequest? Body)> ReadHomeAssistantVoiceRequestAsync(
        HttpRequest req, CancellationToken ct)
    {
        if (!IsHomeAssistantVoiceJsonContentType(req.ContentType))
            return (415, null);
        try
        {
            var body = await req.ReadFromJsonAsync<HomeAssistantVoiceRequest>(cancellationToken: ct);
            return (200, body);
        }
        catch (JsonException)
        {
            return (400, null);
        }
        catch (BadHttpRequestException)
        {
            return (400, null);
        }
    }

    internal static bool LanPortCollidesWithLocal(string json, int localPort)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            // ConfigStore.Save deserializes a repeated member (in any letter case) last-wins, so the last "lan" is the
            // one that gets saved; a last one that is not an object leaves Wi-Fi off
            var collides = false;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals("lan", StringComparison.OrdinalIgnoreCase)) continue;
                collides = false;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var enabled = false;
                var port = 8766;
                foreach (var lp in prop.Value.EnumerateObject())
                {
                    if (lp.Name.Equals("enabled", StringComparison.OrdinalIgnoreCase) && lp.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        enabled = lp.Value.GetBoolean();
                    else if (lp.Name.Equals("port", StringComparison.OrdinalIgnoreCase) && lp.Value.ValueKind == JsonValueKind.Number && lp.Value.TryGetInt32(out var p))
                        port = Math.Clamp(p, 1024, 65535);
                }
                collides = enabled && port == localPort;
            }
            return collides;
        }
        catch (JsonException) { }
        return false;
    }

    /// <summary>
    /// True when settings JSON gives the phone key and the webhook key the same value: every webhook sender would then
    /// hold the phone's key (Lan.AuthorizeRequest no longer trusts it as one). Checked on the settings page's save
    /// only, so other writes (a Note from the phone) still go through on a config that was edited by hand.
    /// </summary>
    internal static bool LanKeysShared(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            string? token = null, webhook = null;
            // last-wins for repeated members, like ConfigStore.Save; blank keys are replaced by new ones there
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals("lan", StringComparison.OrdinalIgnoreCase)) continue;
                token = webhook = null;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var lp in prop.Value.EnumerateObject())
                {
                    var text = lp.Value.ValueKind == JsonValueKind.String ? lp.Value.GetString() : null;
                    if (lp.Name.Equals("token", StringComparison.OrdinalIgnoreCase)) token = text;
                    else if (lp.Name.Equals("webhookToken", StringComparison.OrdinalIgnoreCase)) webhook = text;
                }
            }
            return !string.IsNullOrWhiteSpace(token) && string.Equals(token, webhook, StringComparison.Ordinal);
        }
        catch (JsonException) { }
        return false;
    }

    internal static async Task<IResult> UploadShortcutIconAsync(
        string id, string? configVersion, Stream body, string? contentType, ConfigStore cfg, ShortcutIconUploads icons)
    {
        if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var bytes = await ShortcutIconUploads.ReadBounded(body);
        // The body is read outside the lock; the checks, the write and the version bump are one step, so of two
        // uploads that started from the same version the second gets 409 instead of replacing the first one's icon.
        lock (IconCommit)
        {
            if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
            if (!cfg.Get().Shortcuts.Any(s => s.Id == id)) return Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
            var err = icons.Save(id, contentType, bytes);
            if (err is not null) return Results.BadRequest(new { error = err });
            if (!cfg.Get().Shortcuts.Any(s => s.Id == id))
            {
                icons.Cleanup(() => cfg.Get().Shortcuts.Select(s => s.Id));
                return cfg.VersionConflict(configVersion)
                    ? Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict)
                    : Results.NotFound(new { error = "Unknown shortcut (save it once first)" });
            }
            cfg.Touch();
            return Results.Ok(new { version = cfg.VersionText });
        }
    }

    internal static IResult SoundFile(SoundUploads sounds, HttpResponse res, string kind, string? v)
    {
        if (!SoundUploads.IsValidKind(kind)) return Results.NotFound();
        if (sounds.Read(kind) is not { } found) return Results.NotFound();
        res.Headers.CacheControl = v == SoundUploads.ContentRevision(found.Bytes).ToString(System.Globalization.CultureInfo.InvariantCulture)
            ? "private, max-age=31536000, immutable" : "no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.File(found.Bytes, found.ContentType);
    }

    /// <summary>A notification needs something to show; only {"stopSpeaking": true} may come without.</summary>
    internal static bool IsNotification(JsonElement payload) =>
        payload.TryGetProperty("text", out _) || payload.TryGetProperty("title", out _)
        || payload.TryGetProperty("stopSpeaking", out var stop) && stop.ValueKind == JsonValueKind.True;

    internal static IResult VoiceFile(VoiceClips clips, DisplayConfig display, HttpResponse res, string id)
    {
        if (!display.NotifySpeak || clips.Read(id) is not { } found) return Results.NotFound();
        res.Headers.CacheControl = "no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.File(found.Bytes, found.ContentType);
    }

    internal static async Task<IResult> UploadSoundAsync(
        string kind, string? configVersion, Stream body, string? contentType, ConfigStore cfg, SoundUploads sounds)
    {
        if (!SoundUploads.IsValidKind(kind)) return Results.NotFound(new { error = "Unknown notification sound" });
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var bytes = await SoundUploads.ReadBounded(body);
        lock (IconCommit)
        {
            if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
            var err = sounds.Save(kind, contentType, bytes);
            if (err is not null) return Results.BadRequest(new { error = err });
            cfg.Touch();
            return Results.Ok(new { version = cfg.VersionText, rev = sounds.Revision(kind)?.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
    }

    internal const string UnknownPage = "Unknown page (save it once first)";

    /// <summary>GET /api/wallpaper: the wallpaper, or a saved page's own picture; 404 when there is none, 503 when there is
    /// one that can't be read now (the settings page must not take it for none: Revert would delete it).</summary>
    internal static IResult WallpaperFile(WallpaperStore wallpaper, PagePictures pagePictures, ConfigStore cfg,
        HttpResponse res, string? v, string? page)
    {
        if (page is not null && !cfg.Get().Pages.Any(p => p.Id == page)) return Results.NotFound();
        var found = page is null ? wallpaper.Read() : pagePictures.Read(page);
        if (found is null)
            return (page is null ? wallpaper.Exists() : pagePictures.Exists(page))
                ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable) : Results.NotFound();
        // kept for good only when these very bytes are the revision asked for (the revision is their hash): an upload
        // between the config and this request must not leave the new picture cached under the old revision's address
        res.Headers.CacheControl = v == WallpaperStore.ContentRevision(found.Value.Bytes).ToString(System.Globalization.CultureInfo.InvariantCulture)
            ? "private, max-age=31536000, immutable" : "no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.File(found.Value.Bytes, found.Value.ContentType);
    }

    /// <summary>
    /// The wallpaper upload (Settings › Display), or with <paramref name="page"/> that page's own picture. The body is
    /// read outside the lock; the checks, the write and the version bump are one step, like a shortcut icon's.
    /// </summary>
    internal static async Task<IResult> UploadWallpaperAsync(HttpRequest req, ConfigStore cfg, WallpaperStore wallpaper,
        PagePictures pagePictures, string? page)
    {
        bool PageGone() => page is not null && !cfg.Get().Pages.Any(p => p.Id == page);
        if (PageGone()) return Results.NotFound(new { error = UnknownPage });
        var configVersion = req.Headers["X-Config-Version"].ToString();
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var bytes = await WallpaperStore.ReadBounded(req.Body);
        lock (IconCommit)
        {
            if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
            if (PageGone()) return Results.NotFound(new { error = UnknownPage });
            long? Revision() => page is null ? wallpaper.Revision() : pagePictures.Revision(page);
            var before = Revision();
            if ((page is null ? wallpaper.Save(bytes) : pagePictures.Save(page, bytes)) is { } err)
            {
                // a save that failed halfway can still have changed the picture served: the panels must hear of it
                if (Revision() == before) return Results.BadRequest(new { error = err });
                cfg.Touch();
                return Results.Json(new { error = err, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
            }
            cfg.Touch();
            return Results.Ok(new { version = cfg.VersionText });
        }
    }

    /// <summary>The custom font as the panel gets it; the revision is text, like the wallpaper's.</summary>
    /// <remarks>"weight" is the font's weight axis (null without one): the weights the settings page can map the
    /// panel's normal and bold text to.</remarks>
    internal static object? PublicFont(FontInfo? font) => font is { } f
        ? new
        {
            rev = f.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            variable = f.Variable,
            weight = f.Weight is { } w ? new { min = w.Min, @default = w.Default, max = w.Max } : null,
        }
        : null;

    /// <summary>The custom font upload (Appearance › Font): the body is the font file, checked by its own bytes.</summary>
    internal static async Task<IResult> UploadFontAsync(HttpRequest req, ConfigStore cfg, FontStore font)
    {
        var configVersion = req.Headers["X-Config-Version"].ToString();
        if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
        var bytes = await WallpaperStore.ReadBounded(req.Body);
        lock (IconCommit)
        {
            if (cfg.VersionConflict(configVersion)) return Results.Json(new { error = ConfigStore.Conflict }, statusCode: StatusCodes.Status409Conflict);
            var before = font.Info();
            if (font.Save(bytes) is { } err)
            {
                // a save that failed halfway can still have changed the font served: the panels must hear of it
                if (font.Info() == before) return Results.BadRequest(new { error = err });
                cfg.Touch();
                return Results.Json(new { error = err, version = cfg.VersionText }, statusCode: StatusCodes.Status409Conflict);
            }
            cfg.Touch();
            return Results.Ok(new { version = cfg.VersionText });
        }
    }

    /// <summary>
    /// Serializes the writes that move <see cref="ConfigStore.Version"/> for shortcut icons (upload, removal) with the
    /// settings save. Taken before the icon store's own lock, never inside it (its cleanup reads the settings).
    /// </summary>
    internal static readonly Lock IconCommit = new();

    internal static IResult PairData(HttpRequest req, ConfigStore cfg, RequestGate gate, int usbPort,
        System.Security.Cryptography.X509Certificates.X509Certificate2? lanCert, int lanPort)
    {
        var connection = req.HttpContext.Connection;
        // the Wi-Fi settings are read before the request is checked: a Disconnect that commits after the check must not
        // hand this request the replacement key (a phone that is still allowed gets it on its next try)
        var lan = cfg.Get().Lan;
        if (connection.LocalPort != usbPort ||
            !gate.PhoneAllowed(connection.LocalPort, req.IsHttps, req.Method, req.Path,
                req.Headers.Origin.ToString(), req.Headers.Authorization, req.Headers["X-PhoneBox-Device"].ToString()))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!lan.Enabled || lanCert is null) return Results.Json(new { enabled = false, pc = Environment.MachineName });
        return Results.Json(new
        {
            enabled = true,
            pc = Environment.MachineName,
            port = lanPort,
            token = lan.Token,
            fingerprint = Lan.Fingerprint(lanCert),
            hosts = Lan.Addresses(lan.ExtraHosts),
            macs = WakeOnLan.LocalMacs(),
        });
    }

    /// <summary>
    /// POST /api/pair/claim. Wi-Fi is checked again once the body has arrived, with the settings that answer the claim:
    /// a claim still waiting for its body when Wi-Fi is turned off is refused and does not use up the code.
    /// </summary>
    internal static async Task<IResult> ClaimPairingAsync(HttpRequest req, ConfigStore cfg, PairingCodes codes,
        System.Security.Cryptography.X509Certificates.X509Certificate2? lanCert, int lanPort, ILogger log)
    {
        if (!cfg.Get().Lan.Enabled || lanCert is null || req.ContentLength is > 1024) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var code = await PairingCodes.ReadClaimCodeAsync(req);
        var lan = cfg.Get().Lan;
        if (!lan.Enabled || code is null || !codes.Claim(code, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        log.LogInformation("phone paired over Wi-Fi ({Model})", req.Headers["X-PhoneBox-Model"].ToString());
        return Results.Json(new
        {
            enabled = true,
            pc = Environment.MachineName,
            port = lanPort,
            token = lan.Token,
            fingerprint = Lan.Fingerprint(lanCert),
            hosts = Lan.Addresses(lan.ExtraHosts),
            macs = WakeOnLan.LocalMacs(),
        });
    }

    /// <summary>
    /// POST /api/run/{id}. Why a shortcut failed stays in the agent log: an exception text can carry the configured
    /// command, its arguments, a key sequence or a working folder (Process.Start names the program and the folder).
    /// A refused value answers 400 with the agent's own reason (it names no configured text), and too many values for
    /// one key in a second answer 429.
    /// </summary>
    internal static IResult RunShortcutForPhone(AgentConfig cfg, string id, ILogger log, PushStore push, AudioControl audio, bool hold = false,
        string? value = null, ValueRateGate? gate = null)
    {
        CheckedValue? number = null;
        if (value is not null && cfg.Shortcuts.FirstOrDefault(s => s.Id == id) is { } sc)
        {
            if (hold) return Results.BadRequest(new { error = "A long press takes no value." });
            if (ShortcutValues.Check(sc, value, out number) is { } refusal) return Results.BadRequest(new { error = refusal });
            if (!(gate ?? ValueRateGate.Shared).TryTake(id))
                return Results.Json(new { error = $"At most {ValueRateGate.PerSecond} values a second for one shortcut." }, statusCode: StatusCodes.Status429TooManyRequests);
        }
        return Shortcuts.Run(cfg, id, log, push, audio, hold, number, press: true) is { } error ? Results.Problem(HintOrGeneric(error)) : Results.Ok();
    }

    /// <summary>
    /// What the phone may see of a failed shortcut: an error can carry configured command text, so only the agent's own
    /// fixed hints (they tell the user what to do) go through as they are; anything else becomes a generic message.
    /// </summary>
    internal static string HintOrGeneric(string error) =>
        error.Contains(KeySender.AccessibilityHint, StringComparison.Ordinal)
            ? KeySender.AccessibilityHint
            : error == PhoneMic.SetupHint ? PhoneMic.SetupHint
            : "The shortcut failed. The agent log on the computer has the details.";
}
