using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// The NAS widget's Proxmox VE servers. The answers are made from how Proxmox VE's source builds them, not recorded on a
/// server. A server is read only while a widget shows it, with GET requests only; the token goes only to the pinned
/// certificate, and the address, the token and the pin never reach the phone.
/// </summary>
public sealed class ProxmoxTests : IDisposable
{
    private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"phonebox-proxmox-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { File.Delete(_configPath); } catch (IOException) { }
    }

    private const long GB = 1_073_741_824;

    /// <summary>A cluster of two nodes that are up and one that is down, whose machine and storage keep their last figures.</summary>
    private const string Cluster = """
        {"data":[
          {"type":"pool","id":"/pool/lab","pool":"lab"},
          {"type":"qemu","id":"qemu/100","vmid":100,"name":"web","node":"pve1","status":"running","template":0,"cpu":0.13,"maxcpu":4,"mem":2147483648,"maxmem":4294967296,"uptime":86400,"tags":"prod"},
          {"type":"qemu","id":"qemu/101","vmid":101,"name":"desktop","node":"pve1","status":"stopped","template":0,"cpu":0,"maxcpu":4,"mem":0,"maxmem":4294967296,"uptime":0},
          {"type":"qemu","id":"qemu/900","vmid":900,"name":"base","node":"pve1","status":"stopped","template":1,"maxcpu":1,"maxmem":4294967296},
          {"type":"lxc","id":"lxc/200","vmid":200,"name":"dns","node":"pve2","status":"running","template":0,"cpu":0.01,"maxcpu":1,"mem":134217728,"maxmem":536870912,"uptime":3600},
          {"type":"lxc","id":"lxc/201","vmid":201,"name":"backup","node":"pve3","status":"running","template":0,"cpu":0.5,"maxcpu":1,"mem":134217728,"maxmem":536870912,"uptime":3600},
          {"type":"qemu","id":"qemu/102","vmid":102,"node":"pve2","status":"unknown"},
          {"type":"node","id":"node/pve2","node":"pve2","status":"online","level":"","cpu":0.034,"maxcpu":8,"mem":8589934592,"maxmem":34359738368,"uptime":864000},
          {"type":"node","id":"node/pve1","node":"pve1","status":"online","level":"","cpu":0.256,"maxcpu":16,"mem":17179869184,"maxmem":68719476736,"uptime":172800},
          {"type":"node","id":"node/pve3","node":"pve3","status":"offline","level":"","maxcpu":8,"maxmem":34359738368,"cpu":0.9,"mem":34359738368,"uptime":5},
          {"type":"storage","id":"storage/pve1/local","storage":"local","node":"pve1","status":"available","shared":0,"disk":10737418240,"maxdisk":107374182400,"plugintype":"dir"},
          {"type":"storage","id":"storage/pve3/local","storage":"local","node":"pve3","status":"available","shared":0,"disk":10737418240,"maxdisk":107374182400,"plugintype":"dir"},
          {"type":"storage","id":"storage/pve3/nas","storage":"nas","node":"pve3","status":"available","shared":1,"disk":1,"maxdisk":2,"plugintype":"nfs"},
          {"type":"storage","id":"storage/pve1/nas","storage":"nas","node":"pve1","status":"available","shared":1,"disk":536870912000,"maxdisk":1073741824000,"plugintype":"nfs"},
          {"type":"storage","id":"storage/pve2/nas","storage":"nas","node":"pve2","status":"available","shared":1,"disk":536870912000,"maxdisk":1073741824000,"plugintype":"nfs"},
          {"type":"network","id":"network/pve1/zone/localnetwork","network":"localnetwork","node":"pve1","status":"ok"}
        ]}
        """;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static ProxmoxAnswer Read(string json, long now = 1000) => ProxmoxReport.Read(Json(json), now)!;

    [Fact(DisplayName = "The nodes by name: up with their figures, and one that is down is there without its last ones")]
    public void Nodes()
    {
        Assert.Equal(
        [
            new ProxmoxNode("pve1", true, 26, 16 * GB, 64 * GB, 172_800, 1000, 16),
            new ProxmoxNode("pve2", true, 3, 8 * GB, 32 * GB, 864_000, 1000, 8),
            new ProxmoxNode("pve3", false, null, null, null, null, 1000),
        ], Read(Cluster).Nodes);
        // neither online nor offline: not known, and no figures
        Assert.Equal([new ProxmoxNode("a", null, null, null, null, null, 1000)], Read("""{"data":[{"type":"node","node":"a","status":"unknown","cpu":0.5,"maxcpu":2}]}""").Nodes);
    }

    [Fact(DisplayName = "The machines, running ones first: no template, and nothing known of one whose node is down")]
    public void Guests()
    {
        var a = Read(Cluster);
        Assert.Equal(
        [
            new ProxmoxGuest("dns", "ct", "pve2", "RUNNING", 1, GB / 8, GB / 2, 3600),
            new ProxmoxGuest("web", "vm", "pve1", "RUNNING", 13, 2 * GB, 4 * GB, 86_400),
            new ProxmoxGuest("102", "vm", "pve2", "UNKNOWN", null, null, null, null), // no name: its number
            new ProxmoxGuest("backup", "ct", "pve3", "UNKNOWN", null, null, null, null),
            new ProxmoxGuest("desktop", "vm", "pve1", "STOPPED", null, null, null, null),
        ], a.Guests);
        Assert.Equal((5, 2), (a.GuestCount, a.GuestsRunning));
    }

    [Fact(DisplayName = "A shared storage once, from a node that is up; a local one per node, without its space on a node that is down")]
    public void Storages() => Assert.Equal(
        [
            new ProxmoxStorage("local", "pve1", false, 10 * GB, 100 * GB),
            new ProxmoxStorage("local", "pve3", false, null, null),
            new ProxmoxStorage("nas", null, true, 500 * GB, 1000 * GB),
        ], Read(Cluster).Storages);

    [Fact(DisplayName = "At most 64 machines are sent, the running ones among them, and all are counted")]
    public void ManyGuests()
    {
        var rows = Enumerable.Range(1, 200).Select(i => $$"""{"type":"lxc","vmid":{{i}},"name":"c{{i:000}}","node":"n","status":"{{(i > 180 ? "running" : "stopped")}}"}""");
        var a = Read("""{"data":[{"type":"node","node":"n","status":"online","maxcpu":1},""" + string.Join(",", rows) + "]}");
        Assert.Equal((64, 200, 20), (a.Guests.Count, a.GuestCount, a.GuestsRunning));
        Assert.All(a.Guests.Take(20), g => Assert.Equal("RUNNING", g.State));
    }

    [Fact(DisplayName = "The totals cover the whole cluster, and what needs a look is never the part of a list that is left out")]
    public void ManyNodesAndStorages()
    {
        var a = Read(Cluster);
        Assert.Equal(new ProxmoxTotals(26, "pve1", 24 * GB, 96 * GB, 510 * GB, 1100 * GB, 3, 3, 2, 16), a.Totals);

        var rows = Enumerable.Range(1, 40).Select(i => $$"""{"type":"node","node":"n{{i:00}}","status":"{{(i == 40 ? "offline" : i == 39 ? "unknown" : "online")}}","cpu":{{(i == 38 ? "0.9" : "0.1")}},"maxcpu":4,"mem":1000,"maxmem":4000}""")
            .Concat(Enumerable.Range(1, 38).Select(i => $$"""{"type":"storage","storage":"local","node":"n{{i:00}}","status":"available","disk":{{(i == 38 ? 95 : 10)}},"maxdisk":100}"""));
        a = Read("""{"data":[""" + string.Join(",", rows) + "]}");
        Assert.Equal((32, 32), (a.Nodes.Count, a.Storages.Count));
        Assert.Equal(["n30", "n39", "n40"], a.Nodes.TakeLast(3).Select(n => n.Name)); // still by name
        Assert.Equal("n38", a.Storages[^1].Node); // the full one
        Assert.Equal(new ProxmoxTotals(90, "n38", 38_000, 152_000, 465, 3800, 40, 38, 38, 4), a.Totals);
    }

    [Theory(DisplayName = "What is no list of a cluster's resources is not one")]
    [InlineData("[]")]
    [InlineData("""{"data":null}""")]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"data":[]}""")]
    [InlineData("""{"data":[1,"a",{"type":"qemu","vmid":1,"node":"a","status":"running"}]}""")]
    public void NotProxmox(string json) => Assert.Null(ProxmoxReport.Read(Json(json), 0));

    [Fact(DisplayName = "Bad values are left out, not guessed; numbers and flags sent as text are read")]
    public void BadValues()
    {
        var a = Read("""
            {"data":[{"type":"node","node":"n","status":"online","cpu":"0.5","maxcpu":"4","mem":-1,"maxmem":0,"uptime":"soon"},{"type":"node","status":"online"},
             {"type":"qemu","vmid":1,"name":"t","node":"n","status":"running","template":"1"},{"type":"qemu","name":7,"node":"n","status":"running"},
             {"type":"lxc","vmid":2,"name":"odd","node":"n","status":"dancing"},{"type":"storage","storage":"s","node":"n","status":"available","shared":true,"disk":5,"maxdisk":0}]}
            """);
        Assert.Equal([new ProxmoxNode("n", true, 50, null, null, null, 1000, 4)], a.Nodes);
        Assert.Equal([new ProxmoxGuest("odd", "ct", "n", "UNKNOWN", null, null, null, null)], a.Guests);
        Assert.Equal([new ProxmoxStorage("s", null, true, null, null)], a.Storages); // a size of 0 is one that was not read
        Assert.False(a.Refused);
        // the nodes without any figure: the token may sign in, but not read
        Assert.True(Read("""{"data":[{"type":"node","node":"n","status":"online","level":""}]}""").Refused);
    }

    [Fact(DisplayName = "The settings: no user, port 8006, its own name; a token saved for it never goes to another type at the same address")]
    public void Settings()
    {
        var c = TrueNasConfig.Normalized(new TrueNasConfig { Servers = [new() { Type = "Proxmox", Host = "192.168.1.60", Username = "root", ApiKey = FakeProxmox.Token }] }).Servers.Single();
        Assert.Equal(("proxmox", "Proxmox", 8006, null, FakeProxmox.Token), (c.Type, c.Name, c.Port, c.Username, c.ApiKey));

        var stored = TrueNasConfig.Normalized(new TrueNasConfig { Servers = [new() { Name = "Lab", Type = "proxmox", Host = "192.168.1.60", ApiKey = FakeProxmox.Token, Fingerprint = new string('a', 64) }] });
        Assert.Equal(FakeProxmox.Token, TrueNasConfig.ForTest(new TrueNasServer { Name = "Lab", Type = "proxmox", Host = "192.168.1.60" }, stored)!.ApiKey);
        foreach (var other in new[] { "truenas", "unraid", "synology" })
            Assert.Null(TrueNasConfig.ForTest(new TrueNasServer { Name = "Lab", Type = other, Host = "192.168.1.60", Port = 8006 }, stored)!.ApiKey);
    }

    [Fact(DisplayName = "Each reader reads its own type; the Docker view lists a Proxmox server's machines")]
    public void WhatIsShown()
    {
        var c = JsonSerializer.Deserialize<AgentConfig>("""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Syn", "type": "synology", "host": "192.168.1.85" }, { "name": "Lab", "type": "proxmox", "host": "192.168.1.86" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas" }, { "type": "truenas", "options": { "server": "lab", "show": "docker" } } ] } ] }
            """, ConfigStore.ReadOpts)!;
        Assert.Equal(["Syn"], TrueNasMonitor.Shown(c).Keys);
        Assert.Empty(TrueNasMonitor.Shown(c, TrueNasConfig.UnraidType));
        var lab = Assert.Single(TrueNasMonitor.Shown(c, TrueNasConfig.ProxmoxType));
        Assert.Equal(("Lab", TrueNasMonitor.Views.Docker), (lab.Key, lab.Value.Views));
    }

    [Fact(DisplayName = "The first Test only reads the certificate; the next sends the token to that certificate only; a missing role shows")]
    public async Task TestPinsThenReads()
    {
        await using var pve = await FakeProxmox.StartAsync();
        var server = new TrueNasServer { Type = "proxmox", Host = "127.0.0.1", Port = pve.Port, ApiKey = FakeProxmox.Token };
        Task<TrueNasTestResult> Test() => TrueNasMonitor.TestTypedAsync(server, new TrueNasConfig(), CancellationToken.None);
        var first = await Test();
        Assert.Equal(("unpinned", pve.Fingerprint), (first.ErrorKind, first.Fingerprint));
        Assert.Empty(pve.Requests); // a handshake only

        server.Fingerprint = new string('b', 64);
        var changed = await Test();
        Assert.Equal(("pinChanged", pve.Fingerprint), (changed.ErrorKind, changed.Fingerprint));
        Assert.Empty(pve.Requests); // the token was not sent

        server.Fingerprint = pve.Fingerprint;
        var ok = await Test();
        Assert.Equal((true, "pve1, pve2, pve3", "9.1.2"), (ok.Ok, ok.Hostname, ok.Version));

        pve.Answer = """{"data":[{"type":"node","node":"pve1","status":"online"}]}""";
        Assert.Equal("role", (await Test()).ErrorKind);
        pve.Answer = "<html>";
        Assert.Equal("notProxmox", (await Test()).ErrorKind);
        pve.Status = 404;
        Assert.Equal("notProxmox", (await Test()).ErrorKind);
        pve.Status = 302;
        Assert.Equal("notProxmox", (await Test()).ErrorKind);
        server.ApiKey = "phonebox@pve!other=1";
        Assert.Equal("auth", (await Test()).ErrorKind);

        Assert.Equal("notLocal", (await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Type = "proxmox", Host = "8.8.8.8", ApiKey = "k" }, new TrueNasConfig(), CancellationToken.None)).ErrorKind);
    }

    [Fact(DisplayName = "A server is read only while a widget shows it, one request at a time for the whole cluster; a failure leaves no old figures; the phone gets no address, token or pin")]
    public async Task ReadsOnlyWhileShown()
    {
        await using var pve = await FakeProxmox.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string widget, string? token = null) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Lab", "type": "proxmox", "host": "127.0.0.1", "port": {{pve.Port}}, "apiKey": "{{token ?? FakeProxmox.Token}}", "fingerprint": "{{pve.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "{{widget}}", "x": 0, "y": 0, "w": 4, "h": 3 } ] } ] }
            """;
        Assert.Null(store.Save(Config("clock")));
        var monitor = new ProxmoxMonitor(store, NullLogger<ProxmoxMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(100), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        ProxmoxServerStatus Lab() => monitor.Status(store.Get().TrueNas, store.Get().TrueNas.Servers[0]);
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(300);
            Assert.Empty(pve.Requests);
            Assert.Equal("off", Lab().State);

            Assert.Null(store.Save(Config("truenas")));
            await Until(() => Lab() is { State: "connected", Version: "9.1.2", Nodes.Count: 3, GuestCount: 5, GuestsRunning: 2, Storages.Count: 3 }, () => JsonSerializer.Serialize(Lab()));
            await Until(() => pve.Requests.Count >= 5);
            Assert.Equal(1, pve.Requests.Count(r => r == "GET /api2/json/version")); // once per connection
            Assert.All(pve.Requests, r => Assert.True(r is "GET /api2/json/version" or "GET /api2/json/cluster/resources", r));

            var phone = JsonSerializer.Serialize(TrueNasMonitor.Snapshot(store.Get().TrueNas, new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance),
                new UnraidMonitor(store, NullLogger<UnraidMonitor>.Instance), monitor), JsonSerializerOptions.Web);
            Assert.Contains("\"type\":\"proxmox\"", phone);
            Assert.Contains("\"guestsRunning\":2", phone);
            foreach (var secret in new[] { "127.0.0.1", "phonebox@pve", FakeProxmox.Token, pve.Fingerprint }) Assert.DoesNotContain(secret, phone);

            // the server fails: no list stays as if it were current
            pve.Status = 500;
            await Until(() => Lab() is { State: "error", ErrorKind: "other" });
            Assert.Equal((null, null, null, null), (Lab().Nodes, Lab().Guests, Lab().Storages, Lab().GuestCount));
            Assert.NotNull(Lab().Updated);
            pve.Status = 200;
            await Until(() => Lab() is { State: "connected", Nodes.Count: 3 });

            // a refused token waits long before it is tried again
            Assert.Null(store.Save(Config("truenas", "phonebox@pve!other=1")));
            await Until(() => Lab() is { State: "error", ErrorKind: "auth" });
            var asked = pve.Requests.Count;
            await Task.Delay(400);
            Assert.Equal(asked, pve.Requests.Count);

            Assert.Null(store.Save(Config("clock")));
            await Until(() => Lab().State == "off");
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "The token never reaches the settings page or the phone's settings")]
    public void TokenIsWriteOnly()
    {
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save($$"""{ "trueNas": { "enabled": true, "servers": [ { "name": "Lab", "type": "proxmox", "host": "192.168.1.60", "apiKey": "{{FakeProxmox.Token}}" } ] } }"""));
        Assert.Equal(FakeProxmox.Token, store.Get().TrueNas.Servers.Single().ApiKey);
        Assert.DoesNotContain("phonebox-test", JsonSerializer.Serialize(store.Get().ToPublic()));
        var page = JsonNode.Parse(JsonSerializer.Serialize(store.Get(), ConfigStore.WriteOpts))!.AsObject();
        TrueNasConfig.Redact(page);
        Assert.DoesNotContain("phonebox-test", page.ToJsonString());
    }

    private static async Task Until(Func<bool> condition, Func<string>? why = null)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), why?.Invoke());
    }

    /// <summary>A Proxmox VE API on loopback: HTTPS with a self-signed certificate. It keeps every request it gets.</summary>
    private sealed class FakeProxmox : IAsyncDisposable
    {
        public const string Token = "phonebox@pve!panel=phonebox-test-0123";
        private WebApplication _app = null!;
        private readonly ConcurrentQueue<string> _requests = new();
        public int Port { get; private set; }
        public string Fingerprint { get; private set; } = "";
        public List<string> Requests => [.. _requests];
        public volatile string Answer = Cluster;
        public volatile int Status = 200;

        public static async Task<FakeProxmox> StartAsync()
        {
            var pve = new FakeProxmox();
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var made = new CertificateRequest("CN=pve1.local, O=Self-signed", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            // Windows' TLS wants the key in the user's store, not an ephemeral one (as in BambuCameraTests)
            var cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            pve.Fingerprint = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
            pve._app = builder.Build();
            pve._app.Run(pve.ServeAsync);
            await pve._app.StartAsync();
            pve.Port = new Uri(pve._app.Urls.First()).Port;
            return pve;
        }

        private async Task ServeAsync(HttpContext ctx)
        {
            _requests.Enqueue($"{ctx.Request.Method} {ctx.Request.Path}{ctx.Request.QueryString}");
            if (ctx.Request.Headers.Authorization != "PVEAPIToken=" + Token) { ctx.Response.StatusCode = 401; return; }
            ctx.Response.StatusCode = Status;
            if (Status == 302) ctx.Response.Headers.Location = "https://192.168.1.61/";
            if (Status != 200) return;
            await ctx.Response.WriteAsync(ctx.Request.Path == "/api2/json/version" ? """{"data":{"version":"9.1.2","release":"9.1","repoid":"abc"}}""" : Answer);
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}
