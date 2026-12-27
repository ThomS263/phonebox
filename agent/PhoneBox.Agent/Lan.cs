using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PhoneBox.Agent;

/// <summary>
/// Wi-Fi / Tailscale access. The phone pairs over USB: it receives the PC's addresses, a shared token and
/// the SHA-256 fingerprint of a self-signed TLS certificate. Afterwards it talks HTTPS to the LAN port and
/// trusts only that exact certificate (pinning), so nobody on the network can read or impersonate the agent.
/// </summary>
public static class Lan
{
    /// <summary>Loads the agent's TLS certificate, creating it on first use.</summary>
    public static X509Certificate2 Certificate(string? configDir = null)
    {
        var dir = string.IsNullOrEmpty(configDir) ? AppPaths.ConfigDir : configDir;
        var certPath = Path.Combine(dir, "lan-cert.pfx");
        if (File.Exists(certPath))
        {
            AppPaths.RestrictToOwner(certPath);
            try { return X509CertificateLoader.LoadPkcs12FromFile(certPath, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable); }
            catch { /* corrupt: recreate below */ }
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN=PhoneBox agent ({Environment.MachineName})", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // server auth
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        Directory.CreateDirectory(dir);
        using (var dst = AppPaths.CreatePrivate(certPath)) dst.Write(cert.Export(X509ContentType.Pfx));
        // Re-import so Windows TLS (SChannel) gets a persisted key.
        return X509CertificateLoader.LoadPkcs12FromFile(certPath, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
    }

    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

    /// <summary>
    /// The agent runs as a systemd or launchd service, which restarts it on its own: started by systemd (its parent is the
    /// service manager, and INVOCATION_ID names the unit's run) or by launchd (its parent is launchd, PID 1, and
    /// XPC_SERVICE_NAME holds the job's label; a Terminal shell has "0" there). A marker inherited by a shell does not count,
    /// as the shell is the parent then. Never on Windows, where the agent starts at sign-in and nothing restarts it.
    /// </summary>
    internal static bool RunsUnderSupervisor(Func<string, string?>? env = null, Func<string?>? parentName = null)
    {
        if (OperatingSystem.IsWindows()) return false;
        env ??= Environment.GetEnvironmentVariable;
        parentName ??= ParentName;
        if (OperatingSystem.IsMacOS())
            return env("XPC_SERVICE_NAME") is { Length: > 0 } name && name != "0" && parentName() == "launchd";
        return !string.IsNullOrEmpty(env("INVOCATION_ID")) && parentName() == "systemd";
    }

    /// <summary>The name of the process that started the agent (Linux: /proc; macOS: PID 1 is launchd), or null.</summary>
    private static string? ParentName()
    {
        try
        {
            var ppid = getppid();
            if (OperatingSystem.IsMacOS()) return ppid == 1 ? "launchd" : null;
            return File.ReadAllText($"/proc/{ppid}/comm").Trim();
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern int getppid();

    /// <summary>
    /// Why a port cannot be opened on <paramref name="address"/> (every interface by default), or null when it can:
    /// "reserved" (access denied: a port range Windows keeps for itself, or a program that holds the port exclusively),
    /// "in-use" (another program listens on it) or "failed". Checked before the agent starts listening, so a bad Wi-Fi
    /// port turns Wi-Fi off instead of stopping the whole agent, and a taken local port is explained (#710).
    /// </summary>
    public static string? PortProblem(int port, IPAddress? address = null)
    {
        try
        {
            // disposed also when Start fails in Bind (a supervised start probes again every five seconds)
            var probe = new TcpListener(address ?? IPAddress.Any, port);
            try { probe.Start(); }
            finally { probe.Dispose(); }
            return null;
        }
        catch (SocketException ex)
        {
            return ex.SocketErrorCode switch
            {
                SocketError.AccessDenied => "reserved",
                SocketError.AddressAlreadyInUse => "in-use",
                _ => "failed",
            };
        }
    }

    internal static bool AcceptedExtraAddress(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 100 && b[1] is >= 64 and <= 127);
    }

    /// <summary>The phone reads at most this many addresses from the pairing details.</summary>
    internal const int MaxHosts = 8;

    /// <summary>Configured extras kept, so at least two detected addresses still fit within <see cref="MaxHosts"/>.</summary>
    internal const int MaxExtraHosts = 6;

    /// <summary>The configured extra addresses: private LAN and Tailscale IPv4 only, without duplicates, at most <see cref="MaxExtraHosts"/>.</summary>
    internal static List<string> NormalizeExtraHosts(IEnumerable<string>? hosts)
    {
        var result = new List<string>();
        foreach (var host in hosts ?? [])
        {
            if (host is null) continue;
            var typed = host.Trim();
            // TryParse also takes "192.168.1" (192.168.0.1) and "010" (octal 8), keep only what reads back the same
            if (!IPAddress.TryParse(typed, out var address) || address.ToString() != typed || !AcceptedExtraAddress(address)) continue;
            var normalized = address.ToString();
            if (!result.Contains(normalized)) result.Add(normalized);
            if (result.Count == MaxExtraHosts) break;
        }
        return result;
    }

    /// <summary>
    /// The addresses offered to the phone: the configured extras first (at most <see cref="MaxExtraHosts"/>), then the
    /// detected private LAN addresses, then Tailscale, at most <see cref="MaxHosts"/> in all. The extras never fill the
    /// whole list, so a detected address is always offered when there is one, and a detected Tailscale address keeps the
    /// last place when the LAN addresses would push it out: a phone away from home may reach only that one.
    /// </summary>
    internal static IReadOnlyList<string> MergeAddresses(IReadOnlyList<string> lan,
        IReadOnlyList<string> tailscale, IEnumerable<string>? extraHosts)
    {
        var extras = NormalizeExtraHosts(extraHosts);
        var detected = lan.Concat(tailscale).Where(a => !extras.Contains(a)).Distinct().Take(MaxHosts - extras.Count).ToList();
        var vpn = tailscale.FirstOrDefault(a => !extras.Contains(a));
        if (vpn is not null && detected.Count > 1 && !detected.Contains(vpn)) detected[^1] = vpn;
        return extras.Concat(detected).ToList();
    }

    /// <summary>Addresses the phone can try: configured extras, then private LAN IPv4 addresses, then Tailscale (100.64.0.0/10).</summary>
    public static IReadOnlyList<string> Addresses(IEnumerable<string>? extraHosts = null)
    {
        var lan = new List<string>();
        var tailscale = new List<string>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var desc = ni.Description + " " + ni.Name;
            var isTailscale = desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase);
            var props = ni.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
            if (!isTailscale && ShouldSkipAdapter(desc, hasGateway)) continue;
            foreach (var ua in props.UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var b = ua.Address.GetAddressBytes();
                if (b[0] == 100 && b[1] is >= 64 and <= 127) tailscale.Add(ua.Address.ToString());
                else if (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)) lan.Add(ua.Address.ToString());
            }
        }
        return MergeAddresses(lan, tailscale, extraHosts);
    }

    /// <summary>
    /// Virtual adapters (Hyper-V, WSL, VMware, Bluetooth PAN) are skipped unless one owns an IPv4 default
    /// gateway: a Hyper-V external switch takes over the physical NIC's address and route, so dropping it
    /// would leave the pairing link with no usable host. Host-only and NAT virtual adapters have no
    /// gateway, so they are skipped as before.
    /// </summary>
    internal static bool ShouldSkipAdapter(string desc, bool hasIpv4Gateway) =>
        !hasIpv4Gateway && (desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || desc.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) || desc.Contains("WSL", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) || desc.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase));

    public static bool Matches(string? header, string token)
    {
        if (header is null || !header.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var given = System.Text.Encoding.UTF8.GetBytes(header[7..]);
        var expected = System.Text.Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    public static bool MatchesQuery(string? given, string token) =>
        !string.IsNullOrEmpty(given) && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(token));

    /// <summary>Endpoints the phone may use over Wi-Fi. Settings, tests and pairing stay local-only.</summary>
    public static bool AllowedOverLan(PathString path) =>
        path == "/api/controls/spotify/state" || path.StartsWithSegments("/api/controls/spotify/action")
        // Spotify library widget (#1283): user taps only; Program.cs also checks that the widget is enabled
        // and that item links were returned by its currently authorized library view.
        || path == "/api/controls/spotify/library"
        || path == "/api/controls/spotify/open/search" || path == "/api/controls/spotify/open/playlist"
        || path == "/api/controls/spotify/open/track" || path == "/api/controls/spotify/open/episode"
        || path == "/api/controls/plex/state" || path.StartsWithSegments("/api/controls/plex/action")
        || path == "/api/controls/state" || path == "/api/controls/levels" || path == "/api/controls/listen" || path.StartsWithSegments("/api/controls/radio-logo") || path.StartsWithSegments("/api/controls/command") || path.StartsWithSegments("/api/controls/obs")
        || path.StartsWithSegments("/api/state") || path.StartsWithSegments("/api/config") || path.StartsWithSegments("/api/art")
        || path.StartsWithSegments("/api/media") || path.StartsWithSegments("/api/volume") || path.StartsWithSegments("/api/quotas")
        || path == "/api/stocks" || path == "/api/stocks/minutes"
        || path == "/api/guba"
        // Home Assistant voice is a paired-phone action. The URL and token stay on this computer; recognized speech
        // is sent as free text to the local Agent and then to this user's Home Assistant conversation API. /api/ha/test
        // stays local; this is the paired phone operation that needs the allow-list entry.
        || path == "/api/conversation/process"
        // OpenCode chat send: the paired phone hands a prompt to the local OpenCode service. Only the phone's key opens
        // it (browser panels are cut by the Origin check, the webhook key is not an IsWebhook path), never the URL body.
        || path == "/api/opencode/chat"
        // the Synced lyrics widget: the playing track's lyrics (LRCLIB is asked only for a widget with its lookup on)
        || path == "/api/lyrics" || path == "/api/wallpaper" || path == "/api/font" || path == "/api/llamaswap"
        // the Basalt widget: the engine's status and its own numbers (speed, slot and cache pressure, totals,
        // the expert map) - aggregates only, nothing from a chat. The address and API key stay on this computer;
        // the engine is asked for its metrics by the agent alone.
        || path == "/api/basalt"
        // a plugin's bundle (#40): its widget documents, declared reads and strings, served only for a plugin that is on, whose
        // files match what the user approved and that a widget on an enabled page uses, with one uniform 404 otherwise. An
        // exact path: /api/plugins/* (installing, approving, switching) stays local
        || path == "/api/plugin"
        // the Pet widget's characters: a character's frame list and its PNG frames (read-only, <config dir>/pets); the
        // list of characters (/api/pets itself) stays local
        || (path.StartsWithSegments("/api/pets") && path != "/api/pets" && path != "/api/pets/")
        // the MQTT widget: the connection's state, the time of its last message and a kind of error, nothing else (never the
        // broker, the user name or a topic), and its actions, sent by id (the topics and payloads are set on this computer;
        // the agent runs an action only for a widget that lists it with its control option on). The values come through the
        // push store; /api/mqtt/test stays local
        || path == "/api/mqtt/status" || path.StartsWithSegments("/api/mqtt/action")
        // the Klipper printer widget: the printers' names, connection states and print states (read-only; /api/klipper/test stays local)
        || path == "/api/klipper"
        // the GitHub stars widget: repository names, star counts and their changes (read-only)
        || path == "/api/github-stars"
        // the Bambu printer widget: the printers' names, connection states and reports (read-only; /api/bambu/test stays local)
        || path == "/api/bambu"
        // a printer's camera: the picture of the printer a Bambu widget names (the address and the code stay on the computer)
        || path == "/api/bambu/camera"
        // the OctoPrint printer widget: the printers' names, connection states and print states (read-only; /api/octoprint/test stays local)
        || path == "/api/octoprint"
        // the TrueNAS widget: the servers' names, connection states, system, pools and live figures (read-only; never the
        // address, the user or the key; /api/truenas/test stays local), and an Unraid container's picture by an id from that answer
        || path == "/api/truenas" || path == "/api/truenas/icon"
        // the Website status widget: each site's id, name and last result (read-only; never the address; /api/websites/test stays local)
        || path == "/api/websites"
        // the Task board widget: card titles, due dates, board, list and label names (read-only; never the key, the token or a
        // link), and opening a card on the PC by id, which the agent checks against the widget's own option and its own list
        // Task summaries and opt-in completion of a displayed task. Sign-in stays local.
        || path == "/api/todo" || path == "/api/todo/complete"
        || path == "/api/trello" || path == "/api/trello/open"
        // the Task board widget with GitHub as its source: the issues' numbers, titles and tasks for a widget of this phone
        // (never the repositories asked for, the rest of the issue or the address behind a link), and ticking one of those
        // tasks by its id, which the agent checks against the widget's own option (off by default) and its own list
        || path == "/api/task-lists" || path == "/api/task-lists/tick"
        // the Task board widget with Jira as its source: the issues' keys, summaries, status and priority names and due dates for
        // a widget of this phone (never the site, the email or the token), and opening one of them on the PC by its key, which
        // the agent checks against the widget's own option (off by default) and its own list
        || path == "/api/jira" || path == "/api/jira/open"
        // the same two for a Task board with Linear as its source (never the key or an issue's address)
        || path == "/api/linear" || path == "/api/linear/open"
        // the Gitea widget: the pull requests' repository, number, title, author and CI state (read-only; never the address
        // or the token)
        || path == "/api/gitea"
        // the Mail widget: each account's name and unread counts (read-only; never the server, user name or password;
        // /api/mail/test stays local)
        || path == "/api/mail"
        // the Jellyfin widget: titles, progress and who plays on what (read-only; never the address or the key), and a poster
        // by an id from that answer, so the phone never talks to the server itself; /api/jellyfin/test stays local
        || path == "/api/jellyfin" || path == "/api/jellyfin/poster"
        // the Internet box widget: the connection, the devices' names and rates, the ports, the Wi-Fi, the box's temperatures and
        // its history (read-only; never the token, a Wi-Fi key, a MAC address or a serial number; the public addresses and the
        // names of nearby networks only with the widget's options). Connecting the box,
        // /api/isp/freebox/pair, stays local
        || path == "/api/isp"
        // the Lights widget: the lights' ids, names and how they are set (never an address), and a change to one of them: its
        // id and one checked value, sent only for a widget of this phone with its control option on (off by default) that
        // shows that light, or the id of a profile saved in OpenRGB. /api/lights/test, which asks a typed address, and /api/lights/hue, which connects a bridge, stay local
        || path == "/api/lights" || path.StartsWithSegments("/api/lights/set") || path.StartsWithSegments("/api/lights/profile")
        // the Computer time widget: the totals and the top apps' names that one widget shows (read-only; off unless switched
        // on in Settings). The list of all recorded apps and Clear, /api/computer-time/apps and /clear, stay local
        || path == "/api/computer-time"
        // the Numpad widget: one of its 17 fixed keypad key ids, pressed only for a Numpad widget on an enabled page of
        // this phone with its own control option on (the agent checks both and maps the id to the key)
        || path.StartsWithSegments("/api/numpad")
        // the phone app's own update for a phone without a USB data connection (#1274): the APK of the latest release, as
        // checked against its SHA256SUMS, only for an Android app older than it. No parameters, so nothing else is served
        || path == "/api/app/apk"
        // spoken notifications: the voice clip a notification names, by its 32-character id (read-only; a clip is only ever
        // put there by a program on this computer, and there is no list of them)
        || path.StartsWithSegments("/api/voice")
        || path.StartsWithSegments("/api/work") || path.StartsWithSegments("/api/procs") || path.StartsWithSegments("/api/run")
        || path.StartsWithSegments("/api/apps") || path.StartsWithSegments("/api/shortcuts/icon") || path.StartsWithSegments("/api/sound") || path.StartsWithSegments("/api/console") || path == "/api/dictate"
        // the Camera widget that controls the screen: GET copies this computer's text to the phone, POST pastes the phone's
        // here, both only on a tap and only with that widget's control option on
        || path == "/api/dictate/clipboard"
        // the Steam library widget: the list of installed games, an installed game's cover (the tiles' <img>), and starting a
        // game (off unless the asking widget, on an enabled page, allows it). /api/steam/games, the settings page's picker, stays local.
        || path == "/api/steam/library" || path == "/api/steam/cover" || path == "/api/steam/launch"
        // the approval cards: the list and its answers (POST /api/approvals/{id}, from a phone port only), and
        // /api/approvals/waiting, the count and tool, project and machine of the cards waiting here that a phone switched to
        // another paired computer polls to offer a switch (#2169). That one is read-only, never shows a card's text and does
        // not count as the phone being here (RequestGate)
        || path.StartsWithSegments("/api/approvals")
        || path.StartsWithSegments("/api/widget") || path.StartsWithSegments("/api/games/rtss") || path.StartsWithSegments("/api/calendar") || path.StartsWithSegments("/api/feeds") || path.StartsWithSegments("/api/photos") || path == "/api/camera"
        // the same widget enlarged: the screen as video, and how many displays its button goes through
        || path == "/api/camera/video" || path == "/api/camera/displays" || path == "/api/spectrum" || path.StartsWithSegments("/api/docker") || path.StartsWithSegments("/api/obs") || path.StartsWithSegments("/api/discord") || path == "/api/steam" || path == "/api/steam/avatar" || path == "/api/slack" || path == "/api/slack/refresh" || path.StartsWithSegments("/api/batteries") || path.StartsWithSegments("/api/clipboard") || path.StartsWithSegments("/api/ha/states") || path.StartsWithSegments("/api/ha/toggle") || path.StartsWithSegments("/api/rules/pause") || path.StartsWithSegments("/api/phone/battery") || path.StartsWithSegments("/api/stream") || path.StartsWithSegments("/api/trackpad") || path == "/api/pair/claim" || path == "/api/wake/macs" || path == "/api/bridge/clipboard" || path == "/api/bridge/stream" || path == "/api/bridge/notification" || IsWebhook(path);

    /// <summary>
    /// The one Wi-Fi path that needs no key: a phone pairing without USB trades a one-time code for it (see
    /// <see cref="PairingCodes"/>). The endpoint checks the code; everything else still needs the paired key.
    /// </summary>
    public static bool IsPairingClaim(string method, PathString path) => method == "POST" && path == "/api/pair/claim";

    /// <summary>The webhook API: other machines on the network (or Tailscale) may push data with the same token.</summary>
    public static bool IsWebhook(PathString path) =>
        path.StartsWithSegments("/api/push") || path.StartsWithSegments("/api/notify")
        || path.StartsWithSegments("/api/goto") || path.StartsWithSegments("/api/refresh")
        // Copilot CLI remote approval: the bridge registers, polls and cancels its request; only the phone decides
        || IsCopilotBridge(path);

    /// <summary>The Copilot bridge's own paths: register (the endpoint), read and cancel by id. The audit <c>/history</c> stays local.</summary>
    private static bool IsCopilotBridge(PathString path)
    {
        if (path == CopilotApprovals.Endpoint) return true;
        if (!path.StartsWithSegments(CopilotApprovals.Endpoint, out var rest)) return false;
        var id = rest.Value![1..];
        return id.Length > 0 && !id.Contains('/') && !id.Equals("history", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Claude Code's own hooks, for Claude Code on another machine (<see cref="ClaudeConfig.RemoteHooks"/>): the permission
    /// prompt, the reply card and the withdrawal. They are not on <see cref="AllowedOverLan"/>: the phone's key and the
    /// webhook key never open them, only a remote machine's key does (<see cref="RemoteHookMachine"/>).
    /// </summary>
    public static bool IsRemoteHook(PathString path) =>
        path == ClaudeHook.Endpoint || path == ClaudeHook.StopEndpoint || path == ClaudeHook.ContinuedEndpoint;

    /// <summary>
    /// The remote machine a Claude Code hook comes from: the one whose key the request carries as "Authorization: Bearer
    /// …" (never in the URL, which ends up in logs), or null. Only with Wi-Fi and Claude Code on other machines on, for a
    /// POST with no Origin. A key that is the phone's or the webhook key, or that two machines share, opens nothing
    /// (Normalize replaces such a key, this holds for a config read any other way too). Every key is compared, in
    /// constant time, so the time taken does not tell which one came close.
    /// </summary>
    internal static ClaudeRemoteMachine? RemoteHookMachine(LanConfig lan, ClaudeConfig claude, string method, PathString path,
        string origin, string? authorization)
    {
        if (!lan.Enabled || !claude.RemoteHooks || origin != "" || method != "POST" || !IsRemoteHook(path)) return null;
        ClaudeRemoteMachine? found = null;
        var matches = 0;
        foreach (var m in claude.RemoteMachines ?? [])
        {
            if (m is null || !ClaudeRemoteMachine.StrongKey(m.Key) || string.IsNullOrEmpty(m.Name)) continue;
            if (!Matches(authorization, m.Key)) continue;
            matches++;
            found = m;
        }
        if (matches != 1 || found!.Key == lan.Token || found.Key == lan.WebhookToken) return null;
        return found;
    }

    internal enum LanAccess { Denied, Phone, Webhook, PairingClaim, RemoteHook }

    internal static LanAccess AuthorizeRequest(LanConfig lan, string method, PathString path, string origin, string? authorization,
        string? queryToken, ClaudeConfig? claude = null)
    {
        if (!lan.Enabled || origin != "") return LanAccess.Denied;
        // the Claude Code hook paths answer only to a remote machine's key: no other key, and no key at all, opens them
        if (IsRemoteHook(path))
            return claude is not null && RemoteHookMachine(lan, claude, method, path, origin, authorization) is not null
                ? LanAccess.RemoteHook : LanAccess.Denied;
        if (!AllowedOverLan(path)) return LanAccess.Denied;
        // A hand-edited config can give both keys the same value. Every webhook sender then holds the phone key too,
        // and the agent cannot tell them apart, so that value is not trusted as a phone key until one of them changes.
        var sharedKey = string.Equals(lan.Token, lan.WebhookToken, StringComparison.Ordinal);
        if (!sharedKey && !string.IsNullOrEmpty(lan.Token) && Matches(authorization, lan.Token)) return LanAccess.Phone;
        if (IsWebhook(path) && !string.IsNullOrEmpty(lan.WebhookToken)
            && (Matches(authorization, lan.WebhookToken) || MatchesQuery(queryToken, lan.WebhookToken)))
            return LanAccess.Webhook;
        if (IsPairingClaim(method, path)) return LanAccess.PairingClaim;
        return LanAccess.Denied;
    }

    public static IPAddress Any => IPAddress.Any;
}
