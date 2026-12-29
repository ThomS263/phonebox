namespace PhoneBox.Agent;

/// <summary>
/// Who may reach what, decided by the port a request came in on. It lives here rather than inline in Program.cs so tests
/// can put it in front of real endpoints on real (free) ports, and so a long-lived phone stream can ask it again later.
/// <list type="bullet">
/// <item>Local port (127.0.0.1 only): on Windows and Linux a connection from another account's program never gets here
/// (<see cref="LocalPeer"/> closes it before HTTP); the Host check blocks DNS rebinding; from browsers only the settings page itself (same
/// origin) is accepted (no CSRF). The phone bridge's paths are refused here: nothing on this computer needs them, and any
/// local process (another user's, a sandboxed app with network access) could otherwise read every copy.</item>
/// <item>The phone's USB tunnel ends on a port of its own (UsbLink): every app on the phone can reach the tunnel, so it is
/// TLS with the certificate the app pins (handed over adb), needs the key the PhoneBox app made (read over adb), and serves
/// only the phone API.</item>
/// <item>The optional Wi-Fi port only serves the phone API, only over TLS, and only with the paired token. With the
/// browser panel on (#41), it also serves the panel's files and, to a paired browser's cookie from the panel's own origin,
/// a narrower list of paths (see <see cref="BrowserPanel"/>).</item>
/// </list>
/// </summary>
/// <param name="lanPort">The Wi-Fi listener's port, or null when the agent did not open one.</param>
/// <param name="spotifyCallback">True for the browser's return from the Spotify sign-in, which a foreign site starts.</param>
/// <param name="browsers">The paired browsers; null: no browser panel (tests of the other ports).</param>
/// <param name="ownHosts">The names and addresses a browser may use for this computer (see <see cref="BrowserPanel.OwnHosts"/>).</param>
internal sealed class RequestGate(int localPort, string[] sameOrigins, UsbLink usb, int? lanPort, ConfigStore config,
    Func<HttpContext, bool> spotifyCallback, ILogger log, BrowserSessions? browsers = null, Func<IReadOnlySet<string>>? ownHosts = null)
{
    /// <summary>
    /// True while a browser panel request captured earlier may still go on: the switch is on, the browser still paired and
    /// the path still on its list. A live stream asks again every second, so Revoke or turning the panel off ends it.
    /// </summary>
    public bool BrowserAllowed(int port, bool isHttps, BrowserPanel.Request request) =>
        browsers is not null && ownHosts is not null && isHttps && lanPort is { } wifi && port == wifi
        && BrowserPanel.Decide(config.Get().Lan, browsers, ownHosts(), request, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).Verdict
            == BrowserPanel.Verdict.Session;

    /// <summary>
    /// True when the request came from the iOS companion app, either by the explicit <c>X-PhoneBox-Platform: ios</c>
    /// header or by an Apple device identifier in <c>X-PhoneBox-Model</c> (for builds before the platform header existed).
    /// </summary>
    internal static bool IsIosApp(IHeaderDictionary headers)
    {
        if (headers.TryGetValue("X-PhoneBox-Platform", out var platform)
            && string.Equals(platform.ToString().Trim(), "ios", StringComparison.OrdinalIgnoreCase))
            return true;
        if (headers.TryGetValue("X-PhoneBox-Model", out var model))
        {
            var m = model.ToString().Trim();
            if (m.StartsWith("iOS ", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPad", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPod", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The phone bridge's phone-only namespace: reached only through the USB tunnel or the Wi-Fi port, with the phone's key.
    /// <c>/api/bridge/notification/test</c> is the Settings page's local test button (not on the Wi-Fi allow-list in Lan.cs).
    /// </summary>
    public static bool IsBridgePath(PathString path) =>
        path.StartsWithSegments("/api/bridge") && !path.Equals("/api/bridge/notification/test", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True while a request on this port with this key may reach a phone path: the USB key check or the Wi-Fi check, the
    /// same ones <see cref="InvokeAsync"/> makes. A stream that stays open asks again with what its request carried, so a
    /// key that is revoked (a new Wi-Fi key, Wi-Fi turned off, a phone unplugged) ends it. Never true for the local port.
    /// </summary>
    public bool PhoneAllowed(int port, bool isHttps, string method, PathString path, string origin, string? authorization, string? deviceId)
    {
        if (!isHttps) return false;
        var id = deviceId?.Trim();
        if (!PhoneRegistry.IsValidId(id))
            return port == usb.Port && isHttps && usb.Authorize(method, path, origin, authorization) == UsbLink.Access.Allowed
                && LegacyPairRefresh(port, method, path, id, authorization);
        if (config.Get().IsPhoneBlocked(id))
        {
            if (port == usb.Port) usb.ForgetAuthorization(authorization, id!);
            return false;
        }
        if (port == usb.Port)
        {
            if (usb.Authorize(method, path, origin, authorization) != UsbLink.Access.Allowed) return false;
            usb.RememberDevice(authorization, id!);
            return true;
        }
        if (lanPort is { } wifi && port == wifi)
            return Lan.AuthorizeRequest(config.Get().Lan, method, path, origin, authorization, null) == Lan.LanAccess.Phone;
        return false;
    }

    /// <summary>
    /// An app from before #1376 refreshes its Wi-Fi pairing over USB (GET /api/pair, about once a minute) without
    /// X-PhoneBox-Device. That one request is let through without an id, for a USB key that has come with device ids before
    /// and none of them blocked: a key no phone has spoken for yet waits until the app's other requests have named it.
    /// </summary>
    internal bool LegacyPairRefresh(int port, string method, PathString path, string? deviceId, string? authorization)
    {
        if (port != usb.Port || !string.IsNullOrEmpty(deviceId) || !HttpMethods.IsGet(method) || path != "/api/pair") return false;
        var ids = usb.DevicesOf(authorization);
        if (ids.Count == 0) return false;
        var cfg = config.Get();
        if (ids.FirstOrDefault(cfg.IsPhoneBlocked) is { } blocked)
        {
            usb.ForgetAuthorization(authorization, blocked);
            return false;
        }
        return true;
    }

    /// <summary>
    /// True for a request on the USB or the Wi-Fi port over TLS, which this gate let through only with the phone's key or
    /// a paired browser panel's: never the local port, which any program on this computer can reach.
    /// </summary>
    public bool OnPhonePort(HttpContext ctx) => ctx.Request.IsHttps
        && (ctx.Connection.LocalPort == usb.Port || (lanPort is { } wifi && ctx.Connection.LocalPort == wifi));

    /// <summary>The <see cref="HttpContext.Items"/> key set on a request the phone made with its key (see <see cref="FromPhone"/>).</summary>
    private const string PhoneItem = "PhoneBox.FromPhone";

    /// <summary>
    /// True for a request that came in on a phone port with the phone's key: the USB tunnel with an allowed key, or the
    /// Wi-Fi port with the phone's (not a browser's, a webhook's or another machine's hook). Only such a request may say
    /// the phone is there or which app version it runs: any process on this computer can reach the local port and send
    /// the app's headers, and a phone that looks connected gets the AI permission prompts.
    /// </summary>
    public static bool FromPhone(HttpContext ctx) => ctx.Items.TryGetValue(PhoneItem, out var v) && v is true;

    public async Task InvokeAsync(HttpContext ctx, Func<Task> next)
    {
        var origin = ctx.Request.Headers.Origin.ToString();
        var fromPhone = false;
        if (ctx.Connection.LocalPort == usb.Port && ctx.Request.IsHttps)
        {
            // the phone over USB: only with its app's key, and only the paths the phone uses
            var access = usb.Authorize(ctx.Request.Method, ctx.Request.Path, origin, ctx.Request.Headers.Authorization);
            if (access != UsbLink.Access.Allowed)
            {
                ctx.Response.StatusCode = access == UsbLink.Access.Unauthorized ? StatusCodes.Status401Unauthorized : StatusCodes.Status403Forbidden;
                return;
            }
            fromPhone = true;
        }
        else if (lanPort is { } wifi && ctx.Connection.LocalPort == wifi && ctx.Request.IsHttps)
        {
            // The phone's key opens the panel API; the separate webhook key opens only the webhook endpoints, in a header
            // or, for senders that cannot set headers, in ?token= (URLs end up in logs, so it must not be the phone's key).
            var lan = config.Get().Lan;
            if (browsers is not null && ownHosts is not null)
            {
                // the browser panel: its files, its pairing claim and its cookie (never with an Authorization header)
                var (verdict, status, _, viewOnly) = BrowserPanel.Decide(lan, browsers, ownHosts(), BrowserPanel.Request.From(ctx.Request),
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                if (verdict != BrowserPanel.Verdict.NotBrowser)
                {
                    BrowserPanel.SecureHeaders(ctx.Response);
                    if (verdict == BrowserPanel.Verdict.Denied)
                    {
                        ctx.Response.StatusCode = status;
                        return;
                    }
                    if (verdict == BrowserPanel.Verdict.Claim)
                        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 1024;
                    if (viewOnly) ctx.Items[BrowserPanel.ViewOnlyItem] = true;
                    // a browser is not the phone: whatever it sends, it registers no device, sets no app version and does
                    // not mark the phone as there (approval prompts still need the phone app)
                    await next();
                    return;
                }
            }
            var claude = config.Get().Claude;
            var access = Lan.AuthorizeRequest(lan, ctx.Request.Method, ctx.Request.Path, origin,
                ctx.Request.Headers.Authorization, ctx.Request.Query["token"], claude);
            if (access == Lan.LanAccess.Denied)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (access is Lan.LanAccess.PairingClaim or Lan.LanAccess.Webhook or Lan.LanAccess.RemoteHook)
            {
                // pairing claims, webhooks and remote hooks must not touch phone registry, app version or "phone connected" updates
                if (access == Lan.LanAccess.PairingClaim)
                    ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 1024;
                // a Claude Code hook from another machine: its cards name the machine whose key matched (never a name the
                // request gives) and say they are remote
                if (access == Lan.LanAccess.RemoteHook)
                {
                    // a Write's whole file content comes with the request; a bigger one fails and is asked on that machine
                    ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 8 * 1024 * 1024;
                    ctx.Items[ClaudeHook.RemoteMachineItem] = Lan.RemoteHookMachine(lan, claude, ctx.Request.Method, ctx.Request.Path,
                        origin, ctx.Request.Headers.Authorization);
                }
                ctx.Response.Headers.CacheControl = "no-store";
                await next();
                return;
            }
            fromPhone = access == Lan.LanAccess.Phone;
        }
        else
        {
            var host = ctx.Request.Host.Host;
            // a browser extension the user listed in the camera settings (#1570): the browser-tab camera's two paths only
            var extension = origin != "" && CameraFeeds.ExtensionAllowed(config.Get().Cameras, origin, ctx.Request.Path);
            if ((host != "127.0.0.1" && host != "localhost") || (origin != "" && !sameOrigins.Contains(origin) && !extension)
                || IsBridgePath(ctx.Request.Path)
                || (!spotifyCallback(ctx) && !extension && BrowserGuard.IsForeign(ctx.Request.Headers["Sec-Fetch-Site"], ctx.Request.Headers["Sec-Fetch-Mode"], ctx.Request.Method, ctx.Request.Path)))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (extension)
            {
                // a listed extension is not the phone: its headers must not mark a phone as connected, register a device
                // or set the app version, whatever it sends
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers["X-Frame-Options"] = "DENY";
                await next();
                return;
            }
        }
        var deviceId = ctx.Request.Headers.TryGetValue("X-PhoneBox-Device", out var device) ? device.ToString().Trim() : null;
        var fromPhonePort = ctx.Connection.LocalPort == usb.Port || (lanPort is { } phoneLan && ctx.Connection.LocalPort == phoneLan);
        if (fromPhonePort)
        {
            if (!PhoneRegistry.IsValidId(deviceId))
            {
                if (!LegacyPairRefresh(ctx.Connection.LocalPort, ctx.Request.Method, ctx.Request.Path, deviceId, ctx.Request.Headers.Authorization))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                deviceId = null; // an app that names no device registers none
            }
            else if (config.Get().IsPhoneBlocked(deviceId))
            {
                if (ctx.Connection.LocalPort == usb.Port)
                    usb.ForgetAuthorization(ctx.Request.Headers.Authorization, deviceId!);
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            else if (ctx.Connection.LocalPort == usb.Port)
                usb.RememberDevice(ctx.Request.Headers.Authorization, deviceId!);
        }
        if (fromPhone) ctx.Items[PhoneItem] = true;
        // any request from the app shows the phone is there, not only a state poll: an app on the live stream polls
        // nothing, and a stream that is not yet (or no longer) open must not hide the phone from a permission prompt (#497).
        // Only from a phone port with the phone's key: the local port takes the app's headers from anyone on this computer.
        // Not the waiting-card count either: a phone switched to another computer asks for it while it shows that
        // computer's cards, so it is not here to answer this one's (#2169).
        // A scheduled battery report can also arrive while the panel is closed.
        if (fromPhone && ctx.Request.Headers.ContainsKey("X-PhoneBox-App") && !ApprovalApi.IsWaiting(ctx.Request.Path)
            && !ctx.Request.Path.StartsWithSegments("/api/bridge/battery"))
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (deviceId is not null)
        {
            // a browser panel on this computer (/panel/?device=monitor) still shows up under its device, but without an
            // app version: only the phone itself reports one
            var problem = PhoneRegistry.Touch(deviceId, ctx.Request.Headers["X-PhoneBox-Model"].ToString(),
                ctx.Connection.LocalPort == usb.Port ? "USB" : ctx.Connection.LocalPort == localPort ? "local" : "Wi-Fi", ctx.Request.Headers["X-PhoneBox-WebView"].ToString(),
                ctx.Request.Headers["X-PhoneBox-WebView-Engine"].ToString(), fromPhone ? ctx.Request.Headers["X-PhoneBox-App"].ToString() : null);
            if (problem is not null) log.LogWarning("WebView: {Problem}", problem);
        }
        // Only Android app versions are compared against the APK release in UpdateService.Status(): the iOS app has its
        // own version (e.g. 0.1.0), and storing it here would show false update prompts and reinstall the Android APK (#604).
        if (fromPhone && !IsIosApp(ctx.Request.Headers) && ctx.Request.Headers.TryGetValue("X-PhoneBox-App", out var appVersion) && appVersion.ToString().Length is > 0 and < 32)
            UpdateService.AppReported(appVersion.ToString(), deviceId, fromPlay: ctx.Request.Headers["X-PhoneBox-Store"].ToString() == "play");
        ctx.Response.Headers.CacheControl = "no-store";
        // only the panel may be framed, and only by the settings page itself (the live preview)
        ctx.Response.Headers["X-Frame-Options"] = ctx.Request.Path.StartsWithSegments("/panel") ? "SAMEORIGIN" : "DENY";
        await next();
    }
}
