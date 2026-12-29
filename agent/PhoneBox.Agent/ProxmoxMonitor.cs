using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// What a NAS widget gets for one Proxmox VE server: its name and type (which picks the drawing), the connection's state
/// (and only the kind of an error), and what the server last said, for a whole cluster at once. Never the address, the
/// token or the certificate's fingerprint. The lists are there only while the server answers: a widget never shows an
/// earlier answer's figures as if they were current. <paramref name="GuestCount"/> and <paramref name="GuestsRunning"/>
/// count every machine, also those past the list's limit, and
/// <paramref name="Totals"/> covers every node and storage.
/// </summary>
public sealed record ProxmoxServerStatus(string Name, string Type, string State, string? ErrorKind, long? Updated, string? Version = null,
    IReadOnlyList<ProxmoxNode>? Nodes = null, IReadOnlyList<ProxmoxGuest>? Guests = null, int? GuestCount = null, int? GuestsRunning = null,
    IReadOnlyList<ProxmoxStorage>? Storages = null, ProxmoxTotals? Totals = null);

/// <summary>
/// The whole cluster's figures, before the lists are cut: the CPU of its busiest node, that node's name and number of CPUs, and the sums of
/// the memory and the space (of the nodes and storages that say both their use and their size), 0 when none does; how many
/// nodes and storages there are, and how many of the nodes are up.
/// </summary>
public sealed record ProxmoxTotals(int? Cpu, string? CpuNode, long Mem, long MemTotal, long Used, long Size, int Nodes, int Storages, int NodesUp = 0, int? Cpus = null);

/// <summary>
/// A node: up, down, or neither known (null). Only a node that is up has figures: the CPU in percent and how many CPUs, the memory in bytes,
/// and its uptime as of <paramref name="UptimeAt"/> (unix ms, the agent's clock), so the phone counts on.
/// </summary>
public sealed record ProxmoxNode(string Name, bool? Up, int? Cpu, long? Mem, long? MemTotal, double? UptimeSec, long UptimeAt, int? Cpus = null);

/// <summary>
/// A virtual machine ("vm") or container ("ct"): its name, its node, and its state, RUNNING, PAUSED, STOPPED or UNKNOWN
/// (as on a node that is down). Only a running one has figures.
/// </summary>
public sealed record ProxmoxGuest(string Name, string Kind, string? Node, string State, int? Cpu, long? Mem, long? MemTotal, double? UptimeSec);

/// <summary>A storage's space in bytes, null when no node that is up reports it. <paramref name="Node"/> is null for a shared one.</summary>
public sealed record ProxmoxStorage(string Name, string? Node, bool Shared, long? Used, long? Size);

/// <summary>
/// Turns the answer of <c>/cluster/resources</c> into what the widget shows. Pure, so the tests feed it saved answers. A
/// value that is missing or of the wrong type is left out, never guessed.
/// </summary>
internal static class ProxmoxReport
{
    internal const int MaxNodes = 32, MaxGuests = 64, MaxStorages = 32;

    /// <summary>
    /// The nodes, the machines and the storages; null when it is not such an answer. A template is no machine that could
    /// run, so it is left out.
    /// </summary>
    internal static ProxmoxAnswer? Read(JsonElement root, long now)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        var rows = data.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToLookup(x => Text(x, "type", 16));
        var nodes = rows["node"].Select(x => Node(x, now)).OfType<ProxmoxNode>().OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (nodes.Count == 0) return null; // Proxmox lists its nodes to anyone who signed in
        var up = nodes.Where(n => n.Up == true).Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        var guests = rows["qemu"].Select(x => Guest(x, "vm", up)).Concat(rows["lxc"].Select(x => Guest(x, "ct", up))).OfType<ProxmoxGuest>()
            .OrderBy(g => g.State switch { "RUNNING" => 0, "PAUSED" => 1, "UNKNOWN" => 2, _ => 3 }).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // without the role to read a node, Proxmox still says that it is up, but gives none of its figures
        var refused = up.Count > 0 && rows["node"].Where(x => Text(x, "status", 16) == "online").All(x => Number(x, "maxcpu") is null);
        var storages = Storages(rows["storage"], up);
        var busiest = nodes.Where(n => n.Cpu is not null).MaxBy(n => n.Cpu);
        var withMem = nodes.Where(n => n.Mem is not null && n.MemTotal is not null).ToList();
        var withSpace = storages.Where(s => s.Used is not null && s.Size is not null).ToList();
        var totals = new ProxmoxTotals(busiest?.Cpu, busiest?.Name, withMem.Sum(n => n.Mem!.Value), withMem.Sum(n => n.MemTotal!.Value),
            withSpace.Sum(s => s.Used!.Value), withSpace.Sum(s => s.Size!.Value), nodes.Count, storages.Count, up.Count, busiest?.Cpus);
        return new ProxmoxAnswer(Cut(nodes, MaxNodes, n => n.Up switch { false => 0, null => 1, _ => 2 }), [.. guests.Take(MaxGuests)], guests.Count,
            guests.Count(g => g.State == "RUNNING"), Cut(storages, MaxStorages, s => s.Used is { } used && s.Size is { } size ? -(double)used / size : 0), totals, refused);
    }

    /// <summary>
    /// At most <paramref name="max"/> of a list, in its order: those with the lowest <paramref name="rank"/>, so what needs
    /// a look is never the part left out.
    /// </summary>
    private static List<T> Cut<T>(List<T> list, int max, Func<T, double> rank) =>
        list.Count <= max ? list : [.. list.Select((x, at) => (x, at)).OrderBy(e => rank(e.x)).Take(max).OrderBy(e => e.at).Select(e => e.x)];

    private static ProxmoxNode? Node(JsonElement x, long now)
    {
        if (Text(x, "node", 64) is not { } name) return null;
        bool? up = Text(x, "status", 16) switch { "online" => true, "offline" => false, _ => null };
        return up == true
            ? new ProxmoxNode(name, up, Percent(x), Bytes(x, "mem"), Total(x, "maxmem"), Number(x, "uptime") is > 0 and var s ? s : null, now, Number(x, "maxcpu") is >= 1 and <= 100_000 and var cpus ? (int)cpus : null)
            : new ProxmoxNode(name, up, null, null, null, null, now);
    }

    private static ProxmoxGuest? Guest(JsonElement x, string kind, HashSet<string> up)
    {
        if (Number(x, "template") == 1) return null;
        // a machine whose figures Proxmox lost has no name either: its number says which one it is
        var name = Text(x, "name", 64) ?? (Number(x, "vmid") is { } id ? ((long)id).ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
        if (name is null) return null;
        var node = Text(x, "node", 64);
        // Proxmox goes on giving the last state of a machine whose node went down: nobody knows it any more
        var state = node is null || !up.Contains(node) ? "UNKNOWN"
            : Text(x, "status", 16) switch { "running" => "RUNNING", "paused" or "suspended" => "PAUSED", "stopped" => "STOPPED", _ => "UNKNOWN" };
        return state == "RUNNING"
            ? new ProxmoxGuest(name, kind, node, state, Percent(x), Bytes(x, "mem"), Total(x, "maxmem"), Number(x, "uptime") is > 0 and var s ? s : null)
            : new ProxmoxGuest(name, kind, node, state, null, null, null, null);
    }

    /// <summary>
    /// The storages by name. Proxmox lists each one once per node: a shared one is the same space everywhere, so it is
    /// shown once, as a node that is up reports it.
    /// </summary>
    private static List<ProxmoxStorage> Storages(IEnumerable<JsonElement> rows, HashSet<string> up)
    {
        var list = new List<ProxmoxStorage>();
        foreach (var x in rows)
        {
            if (Text(x, "storage", 64) is not { } name || Text(x, "node", 64) is not { } node) continue;
            var shared = Number(x, "shared") == 1;
            var known = up.Contains(node) && Text(x, "status", 16) == "available";
            var size = known ? Total(x, "maxdisk") : null;
            var s = new ProxmoxStorage(name, shared ? null : node, shared, size is null ? null : Bytes(x, "disk"), size);
            var at = shared ? list.FindIndex(o => o.Shared && o.Name == name) : -1;
            if (at < 0) list.Add(s);
            else if (list[at].Size is null) list[at] = s;
        }
        return [.. list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Node, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The version of <c>/version</c>, such as "9.1.2" or, as its release, "9.1".</summary>
    internal static string? Version(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? Text(d, "version", 32) ?? Text(d, "release", 32) : null;

    private static string? Text(JsonElement o, string name, int max) => TrueNasReport.Text(o, name, max);

    /// <summary>The CPU, given as a share of all its cores, in percent.</summary>
    private static int? Percent(JsonElement x) => Number(x, "cpu") is { } v ? (int)Math.Round(Math.Min(1, v) * 100) : null;

    private static long? Bytes(JsonElement x, string name) => Number(x, name) is { } v ? (long)v : null;

    /// <summary>A size of 0 is one that was not read.</summary>
    private static long? Total(JsonElement x, string name) => Bytes(x, name) is > 0 and var v ? v : null;

    /// <summary>A number of 0 or more. Proxmox also writes some as text, and a yes or no as 1, "1" or true.</summary>
    private static double? Number(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        var n = v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDouble(out var d) => d,
            JsonValueKind.String when double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => d,
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => double.NaN,
        };
        return n is >= 0 and < 1e18 ? n : null;
    }
}

/// <summary>One answer's lists; <paramref name="Refused"/> when the token may not read the nodes.</summary>
internal sealed record ProxmoxAnswer(List<ProxmoxNode> Nodes, List<ProxmoxGuest> Guests, int GuestCount, int GuestsRunning, List<ProxmoxStorage> Storages, ProxmoxTotals Totals, bool Refused);

/// <summary>
/// The Proxmox VE API of one server, any node of a cluster: <c>GET https://host:port/api2/json/…</c> with the token in the
/// <c>Authorization</c> header, through <see cref="NasHttp"/>. It sends GET requests only.
/// </summary>
internal sealed class ProxmoxApi : IDisposable
{
    private readonly NasHttp _http;
    private readonly TrueNasServer _server;
    private readonly string _token;

    internal ProxmoxApi(TrueNasServer s, Func<string, CancellationToken, Task<IPAddress[]>> resolve, TrueNasRpc.Trust trust)
    {
        _server = s;
        _token = s.ApiKey ?? throw new TrueNasFailure("config");
        _http = new NasHttp(s, resolve, trust, "notProxmox");
    }

    /// <summary>One answer for the whole cluster. A token that may not read is "role".</summary>
    internal async Task<ProxmoxAnswer> ResourcesAsync(CancellationToken ct)
    {
        var answer = ProxmoxReport.Read(await GetAsync("/api2/json/cluster/resources", ct), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (answer is null) throw new TrueNasFailure("notProxmox");
        return answer.Refused ? throw new TrueNasFailure("role") : answer;
    }

    internal async Task<string?> VersionAsync(CancellationToken ct) => ProxmoxReport.Version(await GetAsync("/api2/json/version", ct));

    private async Task<JsonElement> GetAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, NasHttp.Url(_server, path));
        req.Headers.TryAddWithoutValidation("Authorization", "PVEAPIToken=" + _token);
        return await _http.SendAsync(req, res => (int)res.StatusCode switch { 200 => null, 401 => "auth", 403 => "role", >= 500 => "other", _ => "notProxmox" }, ct);
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// The connections to the Proxmox VE servers in the settings, each one only while a NAS widget on an enabled page shows it.
/// Every 30 seconds one request reads the whole cluster (<c>/cluster/resources</c>), whichever views are shown; the version
/// is asked for once per connection. A failure is retried with a longer wait each time, as for TrueNAS, and only the kind
/// of an error is kept.
/// </summary>
public sealed class ProxmoxMonitor(ConfigStore config, ILogger<ProxmoxMonitor> log) : BackgroundService
{
    /// <summary>What a server last said, in one piece, so nobody sees one list without the others; its lists are empty but while it answers.</summary>
    private sealed record Reading(string State, string? ErrorKind, long? Updated, string? Version, ProxmoxAnswer? Answer);

    private sealed class Link
    {
        /// <summary>The server's address, port, token and pin this link uses.</summary>
        public required string Signature;
        public required CancellationTokenSource Stop;
        public volatile Reading Last = new(TrueNasMonitor.Connecting, null, null, null, null);
    }

    private readonly ConcurrentDictionary<string, Link> _links = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For tests: how often a shown server is read, the first wait after a failure, and how names resolve.</summary>
    internal TimeSpan PollEvery { get; init; } = TimeSpan.FromSeconds(30);
    internal TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(10);
    internal TimeSpan MaxRetry { get; init; } = TimeSpan.FromMinutes(5);
    internal TimeSpan ConfigCheck { get; init; } = TimeSpan.FromSeconds(1);
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } = Dns.GetHostAddressesAsync;

    /// <summary>One server's status, as this reader knows it.</summary>
    internal ProxmoxServerStatus Status(TrueNasConfig cfg, TrueNasServer s)
    {
        var link = cfg.Enabled ? _links.GetValueOrDefault(s.Name!) : null;
        if (link is null) return new(s.Name!, TrueNasConfig.ProxmoxType, TrueNasMonitor.Off, null, null);
        // the server's address or token changed and the old link isn't replaced yet: what it read is another server's
        if (link.Signature != TrueNasMonitor.Signature(s)) return new(s.Name!, TrueNasConfig.ProxmoxType, TrueNasMonitor.Connecting, null, null);
        var (state, kind, updated, version, a) = link.Last;
        return new(s.Name!, TrueNasConfig.ProxmoxType, state, kind, updated, version, a?.Nodes, a?.Guests, a?.GuestCount, a?.GuestsRunning, a?.Storages, a?.Totals);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // the ended links' token sources are left to the garbage collector: they hold no timer
        var running = new List<Task>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var all = config.Get();
                var wanted = all.TrueNas.Enabled ? TrueNasMonitor.Shown(all, TrueNasConfig.ProxmoxType) : [];
                foreach (var (key, link) in _links)
                    if (!wanted.TryGetValue(key, out var w) || TrueNasMonitor.Signature(w.Server) != link.Signature)
                    {
                        link.Stop.Cancel();
                        _links.TryRemove(key, out _);
                    }
                running.RemoveAll(t => t.IsCompleted);
                foreach (var (key, (server, _)) in wanted)
                {
                    if (_links.ContainsKey(key)) continue;
                    var link = new Link { Signature = TrueNasMonitor.Signature(server), Stop = new CancellationTokenSource() };
                    _links[key] = link;
                    running.Add(Task.Run(() => RunAsync(server, link, link.Stop.Token), CancellationToken.None));
                }
                await Task.Delay(ConfigCheck, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            foreach (var link in _links.Values) link.Stop.Cancel();
            _links.Clear();
            await Task.WhenAll(running);
        }
    }

    /// <summary>One server: read until it fails; wait longer each time it fails.</summary>
    private async Task RunAsync(TrueNasServer s, Link link, CancellationToken ct)
    {
        var wait = FirstRetry;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // never without a pin and a token: the token goes only to the pinned certificate
                if (s.Fingerprint is null || s.ApiKey is null) throw new TrueNasFailure("config");
                using var api = new ProxmoxApi(s, Resolve, new TrueNasRpc.Trust());
                string? version = null;
                for (var first = true; !ct.IsCancellationRequested; first = false)
                {
                    var answer = await api.ResourcesAsync(ct);
                    if (first)
                    {
                        // only a label: the widget works without it
                        try { version = await api.VersionAsync(ct); } catch (TrueNasFailure) { }
                        if (link.Last.ErrorKind is not null) log.LogInformation("Proxmox server {Name}: connected", s.Name);
                    }
                    link.Last = new(TrueNasMonitor.Connected, null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version, answer);
                    wait = FirstRetry;
                    await Task.Delay(PollEvery, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                var kind = e is TrueNasFailure f ? f.Kind : "other";
                if (link.Last.ErrorKind != kind) log.LogInformation("Proxmox server {Name}: {Kind}", s.Name, kind); // never the address
                link.Last = new(TrueNasMonitor.Error, kind, link.Last.Updated, null, null);
                // a refused token, a missing role or a changed certificate will not fix itself soon: wait long, from the
                // first failure on; anything else waits longer each time
                var lasting = kind is "auth" or "role" or "pinChanged" or "config";
                try { await Task.Delay(lasting ? MaxRetry : wait, ct); } catch (OperationCanceledException) { return; }
                if (!lasting) wait = TimeSpan.FromMilliseconds(Math.Min(MaxRetry.TotalMilliseconds, wait.TotalMilliseconds * 2));
            }
        }
    }

    /// <summary>
    /// Settings › Test for a Proxmox VE server. With no pin yet: only the TLS handshake, to read the certificate for the
    /// page to show and pin; the token goes on the next Test, to that certificate only. With a pin: another certificate is
    /// refused before anything is sent; else the token makes the same request as the widget, so a missing role shows here.
    /// </summary>
    internal static async Task<TrueNasTestResult> TestAsync(TrueNasServer s, CancellationToken ct, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
    {
        resolve ??= Dns.GetHostAddressesAsync;
        await TrueNasMonitor.TestGate.WaitAsync(ct);
        try
        {
            if (s.Fingerprint is null) return await TrueNasMonitor.ReadPinAsync(s, resolve, ct);
            if (s.ApiKey is null) return new(false, "config", null, null, null);
            var trust = new TrueNasRpc.Trust();
            try
            {
                using var api = new ProxmoxApi(s, resolve, trust);
                var nodes = (await api.ResourcesAsync(ct)).Nodes;
                return new(true, null, trust.Seen, string.Join(", ", nodes.Take(4).Select(n => n.Name)), await api.VersionAsync(ct));
            }
            catch (TrueNasFailure f) { return new(false, f.Kind, f.Kind == "pinChanged" ? trust.Seen : null, null, null); }
        }
        finally { TrueNasMonitor.TestGate.Release(); }
    }
}
