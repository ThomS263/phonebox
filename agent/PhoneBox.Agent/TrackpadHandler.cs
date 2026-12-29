using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public static class TrackpadHandler
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private const int MaxMovementDelta = 500;
    private const int MaxScrollDelta = 1000;

    /// <summary>The multi-finger gestures the phone sends: <c>swipe3up</c>, <c>swipe4left</c>, <c>spread</c>, <c>pinch</c>.</summary>
    internal static readonly Regex GestureName = new("^(?:swipe(?<n>[34])(?<dir>up|down|left|right)|(?<pinch>spread|pinch))$", RegexOptions.Compiled);

    /// <summary>A Trackpad widget with "control" on, or a Camera widget on this phone's pages that controls this computer's screen on this route.</summary>
    public static bool IsAllowed(AgentConfig config, CameraRoute route, string? deviceId = null) =>
        config.Widgets(enabledPagesOnly: true).Any(w => w.Type == "trackpad" && w.Bool("control") == true) || CameraFeeds.AnyControls(config, route, deviceId);

    private static volatile bool _executionErrorLogged;

    /// <summary>The first failure to act on the phone's input (macOS refusing without the Accessibility permission, say) is logged; the phone gets no answer.</summary>
    private static void ReportFailure(ILogger? log, Exception ex)
    {
        // Linux gestures without /dev/uinput: one line of its own (the gesture code reports it once), not taken for a failure
        if (ex is LinuxGesturesUnavailable) { log?.LogWarning("{Reason}", ex.Message); return; }
        if (_executionErrorLogged) return;
        _executionErrorLogged = true;
        log?.LogWarning(ex, "Trackpad execution failed");
    }

    /// <summary>False when this phone may not move the pointer.</summary>
    public static bool ProcessPayload(ReadOnlySpan<byte> utf8, ConfigStore config, ILogger? log = null, CameraRoute route = CameraRoute.Local,
        string? deviceId = null, bool overSocket = false) =>
        ProcessPayload(utf8, config, log, route, deviceId, overSocket, socket: null);

    private static bool ProcessPayload(ReadOnlySpan<byte> utf8, ConfigStore config, ILogger? log, CameraRoute route,
        string? deviceId, bool overSocket, WebSocket? socket)
    {
        try
        {
            var msg = JsonSerializer.Deserialize<TrackpadPayload>(utf8, JsonOpts);
            // a drag under way when the switch went off may still let go of the button
            var letsGo = Holds(deviceId) && (msg?.Type ?? msg?.Action)?.ToLowerInvariant() is "mouseup" or "up";
            if (!letsGo && !IsAllowed(config.Get(), route, deviceId))
            {
                log?.LogDebug("Trackpad payload ignored: widget not enabled with control=true");
                return false;
            }
            if (msg is not null)
            {
                try
                {
                    KeySender.TrackpadUsed(byRequest: !overSocket);
                    Execute(msg, ex => ReportFailure(log, ex), deviceId, socket);
                }
                catch (Exception ex)
                {
                    ReportFailure(log, ex);
                }
            }
        }
        catch (JsonException ex)
        {
            log?.LogDebug(ex, "Failed to parse trackpad payload");
        }
        return true;
    }

    public static void Execute(TrackpadPayload msg, Action<Exception>? onFailure = null, string? deviceId = null) =>
        Execute(msg, onFailure, deviceId, socket: null);

    private static void Execute(TrackpadPayload msg, Action<Exception>? onFailure, string? deviceId, WebSocket? socket)
    {
        var action = (msg.Type ?? msg.Action)?.ToLowerInvariant();
        var phone = deviceId ?? "";
        // a spot that could not be read leaves the pointer elsewhere, and the click meant for it must not land there
        if (action is "move" or "moveto") _misplaced.TryRemove(phone, out _);
        else if (action is not ("mouseup" or "up") && _misplaced.ContainsKey(phone)) return;
        switch (action)
        {
            case "move":
            {
                var dxVal = msg.Dx;
                var dyVal = msg.Dy;
                var dx = dxVal is not null && double.IsFinite(dxVal.Value)
                    ? Math.Clamp((int)Math.Round(dxVal.Value), -MaxMovementDelta, MaxMovementDelta) : 0;
                var dy = dyVal is not null && double.IsFinite(dyVal.Value)
                    ? Math.Clamp((int)Math.Round(dyVal.Value), -MaxMovementDelta, MaxMovementDelta) : 0;
                if (dx != 0 || dy != 0) KeySender.MouseMove(dx, dy);
                break;
            }
            case "moveto":
            {
                // the spot touched on the Camera widget's picture of the screen: dx and dy from 0 to 1 across display delta
                if (msg.Dx is not { } x || msg.Dy is not { } y || !double.IsFinite(x) || !double.IsFinite(y)) break;
                var display = msg.Delta is { } d && double.IsFinite(d) ? (int)Math.Clamp(Math.Round(d), 0, 64) : 0;
                if (DisplayLayout.Touched(deviceId, display) is not { } area)
                {
                    if (_misplaced.Count >= 64 && !_misplaced.ContainsKey(phone))
                        foreach (var stale in _misplaced.Keys) { if (_misplaced.TryRemove(stale, out _)) break; }
                    _misplaced[phone] = 0;
                    break;
                }
                var (px, py) = DisplayLayout.Point(area, x, y);
                KeySender.MouseMoveTo(px, py);
                break;
            }
            case "click":
                lock (ButtonGate)
                {
                    _leftButtonDown = false;
                    _heldBy = "";
                    _heldBySocket = null;
                    KeySender.MouseClick();
                }
                break;
            case "mousedown" or "down":
                lock (ButtonGate)
                {
                    KeySender.MouseDown();
                    _leftButtonDown = true;
                    _heldBy = phone;
                    _heldBySocket = socket;
                }
                break;
            case "mouseup" or "up":
                lock (ButtonGate)
                {
                    _leftButtonDown = false;
                    _heldBy = "";
                    _heldBySocket = null;
                    KeySender.MouseUp();
                }
                break;
            case "rightclick":
                KeySender.MouseRightClick();
                break;
            case "scroll":
            {
                var deltaVal = msg.Delta ?? msg.Dy;
                var delta = deltaVal is not null && double.IsFinite(deltaVal.Value)
                    ? Math.Clamp((int)Math.Round(deltaVal.Value), -MaxScrollDelta, MaxScrollDelta) : 0;
                var scrollDx = msg.Dx;
                var hDelta = scrollDx is not null && double.IsFinite(scrollDx.Value)
                    ? Math.Clamp((int)Math.Round(scrollDx.Value), -MaxScrollDelta, MaxScrollDelta) : 0;
                if (hDelta != 0) KeySender.MouseHorizontalScroll(hDelta);
                if (delta != 0) KeySender.MouseScroll(delta);
                break;
            }
            case "fingerscroll":
            {
                // a two-finger scroll in the fingers' own direction, for Linux's virtual touchpad (#2313); none of it moves
                // more than a scroll may. Where the touchpad can't be had (no /dev/uinput access, which the panel learns from
                // touchpadScroll), it becomes wheel steps, in the fingers' direction: the widget's Natural scrolling is not
                // applied to these, as the GUIDE says
                var dy = msg.Dy is { } y && double.IsFinite(y) ? Math.Clamp((int)Math.Round(y), -MaxScrollDelta, MaxScrollDelta) : 0;
                var dx = msg.Dx is { } x && double.IsFinite(x) ? Math.Clamp((int)Math.Round(x), -MaxScrollDelta, MaxScrollDelta) : 0;
                if (KeySender.TouchpadScroll(dx, dy)) break;
                if (dx != 0) KeySender.MouseHorizontalScroll(dx);
                if (dy != 0) KeySender.MouseScroll(dy);
                break;
            }
            case "hscroll":
            {
                var hVal = msg.Delta ?? msg.Dx;
                var hDelta = hVal is not null && double.IsFinite(hVal.Value)
                    ? Math.Clamp((int)Math.Round(hVal.Value), -MaxScrollDelta, MaxScrollDelta) : 0;
                if (hDelta != 0) KeySender.MouseHorizontalScroll(hDelta);
                break;
            }
            default:
                // swipe3up, swipe4left, spread, pinch...: on macOS and Linux (see KeySender.GesturesWork); anything else is ignored
                if (action is not null && GestureName.IsMatch(action)) KeySender.MouseGesture(action, onFailure);
                break;
        }
    }

    private static readonly object SocketsGate = new();
    private static readonly object ButtonGate = new();
    private static int _openSockets;
    private static bool _leftButtonDown;
    private static string _heldBy = "";
    private static WebSocket? _heldBySocket;
    private static readonly ConcurrentDictionary<string, byte> _misplaced = new(); // phones whose last moveto was on a picture of displays since changed

    private static bool Holds(string? deviceId) { lock (ButtonGate) return _leftButtonDown && _heldBy == (deviceId ?? ""); }

    public static async Task HandleWebSocketAsync(WebSocket ws, ConfigStore config, ILogger? log, CancellationToken ct,
        Func<bool>? stillAuthorized = null, CameraRoute route = CameraRoute.Local, string? deviceId = null)
    {
        if (stillAuthorized is not null && !stillAuthorized())
        {
            if (ws.State == WebSocketState.Open)
                try { await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Disconnected", ct); } catch { }
            return;
        }

        var buffer = new byte[1024];
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var authLost = 0;

        async Task CloseUnauthorizedAsync()
        {
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    using var timeout = new CancellationTokenSource(200);
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
                    await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Disconnected", linked.Token);
                }
            }
            catch { }
            finally
            {
                try { cts.Cancel(); } catch { }
            }
        }

        void CheckAuth()
        {
            try
            {
                if (stillAuthorized is not null && !stillAuthorized() && Interlocked.Exchange(ref authLost, 1) == 0)
                    _ = CloseUnauthorizedAsync();
            }
            catch { }
        }

        lock (SocketsGate) _openSockets++;
        Action? onPoke = stillAuthorized is null ? null : CheckAuth;
        if (onPoke is not null) StateSignal.Changed += onPoke;
        using var watch = stillAuthorized is null ? null : new System.Threading.Timer(_ => CheckAuth(), null, 500, 500);

        try
        {
            while (ws.State == WebSocketState.Open && !cts.IsCancellationRequested)
            {
                if (stillAuthorized is not null && !stillAuthorized())
                {
                    await CloseUnauthorizedAsync();
                    break;
                }
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (ws.State == WebSocketState.CloseReceived)
                        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", cts.Token);
                    break;
                }
                if (stillAuthorized is not null && !stillAuthorized())
                {
                    await CloseUnauthorizedAsync();
                    break;
                }
                if (result.MessageType == WebSocketMessageType.Text && result.Count > 0)
                {
                    try
                    {
                        ProcessPayload(buffer.AsSpan(0, result.Count), config, log, route, deviceId, overSocket: true, socket: ws);
                    }
                    catch (Exception ex)
                    {
                        log?.LogDebug(ex, "Trackpad payload processing error");
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            log?.LogDebug(ex, "Trackpad WebSocket connection closed");
        }
        catch (Exception ex)
        {
            log?.LogDebug(ex, "Trackpad WebSocket error");
        }
        finally
        {
            if (onPoke is not null) StateSignal.Changed -= onPoke;
            lock (ButtonGate)
            {
                var owner = ReferenceEquals(_heldBySocket, ws) || (_heldBySocket is null && _heldBy == (deviceId ?? ""));
                if (_leftButtonDown && owner)
                {
                    _leftButtonDown = false;
                    _heldBy = "";
                    _heldBySocket = null;
                    try { KeySender.MouseUp(); } catch { }
                }
            }
            // the last Trackpad closed: Linux's virtual touchpad goes with it (over USB there is no socket; it goes when idle).
            // Counting and closing share one lock, so a socket opening meanwhile waits and its gestures are not cut short
            lock (SocketsGate)
                if (--_openSockets == 0)
                    try { KeySender.TrackpadClosed(); } catch { }
        }
    }

    public static Task HandleEndpoint(HttpContext ctx) => HandleEndpoint(ctx, stillAuthorized: null, stopping: CancellationToken.None);

    public static async Task HandleEndpoint(HttpContext ctx, Func<bool>? stillAuthorized, CancellationToken stopping = default,
        CameraRoute route = CameraRoute.Local)
    {
        var config = ctx.RequestServices?.GetService<ConfigStore>();
        var log = ctx.RequestServices?.GetService<ILoggerFactory>()?.CreateLogger("PhoneBox.Agent.Trackpad");

        var deviceId = ctx.Request.Headers["X-PhoneBox-Device"].ToString();

        // Fail closed: ConfigStore is required, the widget must be enabled with control=true, and the caller must still be
        // authorized. A phone holding the button gets as far as ProcessPayload, which lets it do nothing but release it
        var releases = HttpMethods.IsPost(ctx.Request.Method) && Holds(deviceId);
        if (config is null || !(releases || IsAllowed(config.Get(), route, deviceId)) || (stillAuthorized is not null && !stillAuthorized()))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (ctx.WebSockets.IsWebSocketRequest)
        {
            try
            {
                using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, stopping);
                await HandleWebSocketAsync(ws, config, log, linked.Token, stillAuthorized, route, deviceId);
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException ex)
            {
                log?.LogDebug(ex, "Trackpad WebSocket accept failed");
            }
            catch (Exception ex)
            {
                log?.LogDebug(ex, "Trackpad endpoint error");
            }
            return;
        }

        // Side effects require POST with a JSON body; GET or other methods do nothing
        if (HttpMethods.IsPost(ctx.Request.Method))
        {
            if (ctx.Request.ContentLength is > 0)
            {
                using var mem = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(mem, ctx.RequestAborted);
                // checked again once the body has arrived: a phone disconnected while it was sending gets no click
                if (stillAuthorized is not null && !stillAuthorized())
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (!ProcessPayload(mem.ToArray(), config, log, route, deviceId))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return;
        }

        ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
    }
}

/// <summary>Linux gestures can't work here (no write access to /dev/uinput, say): logged once, as it is, not as a failure.</summary>
internal sealed class LinuxGesturesUnavailable(string message) : Exception(message);

public record TrackpadPayload(string? Type, string? Action, double? Dx, double? Dy, double? Delta);
