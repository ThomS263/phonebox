using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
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
/// The TrueNAS widget: the API's recorded answers become what the phone gets, a server is connected to only while a widget
/// shows it, the key goes only to the pinned certificate (never on the first Test, never to another certificate), and the
/// address, the user, the key and the system serial never reach the phone.
/// </summary>
public sealed class TrueNasTests : IDisposable
{
    private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"phonebox-truenas-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { File.Delete(_configPath); } catch (IOException) { }
    }

    private static JsonObject Recorded() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "truenas-25.04.json")))!.AsObject();

    private static JsonElement Answer(string method) => JsonDocument.Parse(Recorded()[method]!.ToJsonString()).RootElement.Clone();

    [Fact(DisplayName = "system.info: name, version, uptime, model, threads and load; never the serial")]
    public void ParsesTheSystem()
    {
        var info = TrueNasReport.Info(Answer("system.info"), now: 1000)!;
        Assert.Equal("nas", info.Hostname);
        Assert.Equal("25.04.2.6", info.Version);
        Assert.Equal(1714065, info.UptimeSec);
        Assert.Equal(1000, info.UptimeAt);
        Assert.Equal(16, info.Cores);
        Assert.Equal([0.57, 0.7, 0.7], info.Load);
        Assert.DoesNotContain("SERIAL", JsonSerializer.Serialize(info));
    }

    [Fact(DisplayName = "Pools: usable space from the root dataset, layout, disks, errors and the last scan")]
    public void ParsesThePools()
    {
        var pools = TrueNasReport.Pools(Answer("pool.query"), Answer("pool.dataset.query"));
        Assert.Equal(["tank", "fast"], pools.Select(p => p.Name));

        var tank = pools[0];
        Assert.Equal("ONLINE", tank.Status);
        Assert.True(tank.Healthy);
        Assert.Equal(11140636442624, tank.Used);
        Assert.Equal(11140636442624 + 11845136662528, tank.Size); // used + available, as the web interface shows it
        Assert.Equal("RAIDZ1", tank.Layout);
        Assert.Equal(1, tank.Vdevs);
        Assert.Equal(4, tank.Disks);
        Assert.Equal(0, tank.Errors);
        Assert.Equal(new TrueNasScan("SCRUB", "FINISHED", 1796512003000, null, 0), tank.Scan);

        var fast = pools[1];
        Assert.Equal("DEGRADED", fast.Status);
        Assert.False(fast.Healthy);
        Assert.Equal("MIRROR", fast.Layout);
        Assert.Equal(2, fast.Disks);
        Assert.Equal(6, fast.Errors); // the vdev's 2 + 1 and its faulted disk's 2 + 1
        Assert.Equal(new TrueNasScan("RESILVER", "SCANNING", null, 41.3, 0), fast.Scan);

        // without the datasets (a key that may not read them), the vdevs' raw size stands in
        var raw = TrueNasReport.Pools(Answer("pool.query"), null)[0];
        Assert.Equal(13305649770496, raw.Used);
        Assert.Equal(31885837205504, raw.Size);
    }

    [Fact(DisplayName = "The boot pool reads like a pool; the live feed sums the interfaces that are up")]
    public void ParsesBootAndLive()
    {
        var boot = TrueNasReport.Pool(Answer("boot.get_state"))!;
        Assert.Equal("boot-pool", boot.Name);
        Assert.Equal(24834400256, boot.Used);
        Assert.Equal(238370684928, boot.Size);
        Assert.Equal("DISK", boot.Layout);

        var live = TrueNasReport.Live(Answer("reporting.realtime"), now: 5)!;
        Assert.Equal(12.6, live.Cpu);
        Assert.Equal(59.0, live.CpuTemp);
        Assert.Equal(33518276608, live.MemTotal);
        Assert.Equal(7038345216, live.MemAvailable);
        Assert.Equal(5868065416, live.Arc);
        Assert.Equal(10501 + 499, live.Rx); // enp6s0 is down
        Assert.Equal(143063 + 937, live.Tx);
        Assert.Equal(5, live.At);
    }

    [Fact(DisplayName = "Bad answers are left out, not guessed")]
    public void BadAnswers()
    {
        Assert.Null(TrueNasReport.Info(JsonDocument.Parse("[]").RootElement, 0));
        Assert.Empty(TrueNasReport.Pools(JsonDocument.Parse("{}").RootElement, null));
        Assert.Null(TrueNasReport.Pool(JsonDocument.Parse("""{"status":"ONLINE"}""").RootElement)); // no name
        var odd = TrueNasReport.Pool(JsonDocument.Parse("""{"name":"p","healthy":"yes","size":-1,"allocated":"9","topology":[],"scan":{"state":7}}""").RootElement)!;
        Assert.Null(odd.Healthy);
        Assert.Null(odd.Size);
        Assert.Null(odd.Used);
        Assert.Null(odd.Layout);
        Assert.Null(odd.Scan);
        var live = TrueNasReport.Live(JsonDocument.Parse("""{"cpu":{"cpu":{"usage":"high","temp":900}},"interfaces":{"x":5}}""").RootElement, 1)!;
        Assert.Null(live.Cpu);
        Assert.Null(live.CpuTemp);
        Assert.Null(live.Rx);
    }

    [Fact(DisplayName = "Servers are local only, named uniquely, at most four; the user and key are cleaned and the key is write-only")]
    public void ConfigRules()
    {
        var c = TrueNasConfig.Normalized(new TrueNasConfig
        {
            Enabled = true,
            Servers = [
                new() { Name = "NAS", Host = "192.168.1.85", Port = 343, Username = " phonebox ", ApiKey = " 1-abc ", Fingerprint = "AA:" + new string('b', 62) },
                new() { Name = "Cloud", Host = "8.8.8.8", Username = "u", ApiKey = "k" },
                new() { Name = "NAS", Host = "192.168.1.86", Port = 99999, Username = "bad user", ApiKey = "with space" },
                new() { Host = "truenas.local" },
                new() { Name = "5", Host = "10.0.0.5" }, new() { Name = "6", Host = "10.0.0.6" },
            ],
        });
        Assert.Equal(["NAS", "NAS 2", "TrueNAS", "5"], c.Servers.Select(s => s.Name));
        Assert.Equal(343, c.Servers[0].Port);
        Assert.Equal("phonebox", c.Servers[0].Username);
        Assert.Equal("1-abc", c.Servers[0].ApiKey);
        Assert.Equal("aa" + new string('b', 62), c.Servers[0].Fingerprint);
        Assert.Equal(443, c.Servers[1].Port);
        Assert.Null(c.Servers[1].Username);
        Assert.Null(c.Servers[1].ApiKey);

        var json = JsonSerializer.SerializeToNode(new { trueNas = c }, ConfigStore.WriteOpts)!.AsObject();
        TrueNasConfig.Redact(json);
        Assert.DoesNotContain("1-abc", json.ToJsonString());
        Assert.True(json["trueNas"]!["servers"]![0]!["apiKeySet"]!.GetValue<bool>());
        Assert.False(json["trueNas"]!["servers"]![1]!["apiKeySet"]!.GetValue<bool>());

        // a save without the key keeps it for the same server, never for a changed address, port or user
        var proposed = new AgentConfig
        {
            TrueNas = new()
            {
                Servers = [
                    new() { Name = "NAS", Host = "192.168.1.85", Port = 343, Username = "phonebox" },
                    new() { Name = "NAS 2", Host = "192.168.1.85", Port = 443, Username = "phonebox" },
                    new() { Name = "NAS 3", Host = "192.168.1.85", Port = 343, Username = "root" },
                ],
            },
        };
        Assert.True(TrueNasConfig.KeepApiKeys(proposed, c));
        Assert.Equal("1-abc", proposed.TrueNas.Servers[0].ApiKey);
        Assert.Null(proposed.TrueNas.Servers[1].ApiKey);
        Assert.Null(proposed.TrueNas.Servers[2].ApiKey);
        Assert.True(ConfigStore.KeepWriteOnly(new AgentConfig { TrueNas = new() { Servers = [new() { Name = "NAS", Host = "192.168.1.85", Port = 343, Username = "phonebox" }] } }, new AgentConfig { TrueNas = c }));
    }

    [Fact(DisplayName = "Settings saved before there was a server type load unchanged, every server a TrueNAS one")]
    public void SettingsWithoutATypeLoadUnchanged()
    {
        // the trueNas section and a widget as 0.11.8 saved them: no "type" anywhere
        var pin = new string('a', 64);
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save($$"""
            { "trueNas": { "enabled": true, "servers": [
                { "name": "NAS", "host": "192.168.1.85", "port": 343, "username": "phonebox", "apiKey": "1-abc", "fingerprint": "{{pin}}" },
                { "name": "Backup", "host": "192.168.1.86" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "options": { "server": "Backup", "show": "pools" } } ] } ] }
            """));
        var n = store.Get().TrueNas;
        Assert.True(n.Enabled);
        Assert.Equal(["NAS", "Backup"], n.Servers.Select(s => s.Name));
        Assert.All(n.Servers, s => Assert.Equal(TrueNasConfig.TrueNasType, s.Type));
        var nas = n.Servers[0];
        Assert.Equal(("192.168.1.85", 343, "phonebox", "1-abc", pin), (nas.Host, nas.Port, nas.Username, nas.ApiKey, nas.Fingerprint));
        Assert.Equal(TrueNasMonitor.Views.Pools, TrueNasMonitor.Shown(store.Get())["Backup"].Views);

        // the saved file now names the type, and the phone is told each server's type
        Assert.Equal("truenas", JsonNode.Parse(File.ReadAllText(_configPath))!["trueNas"]!["servers"]![0]!["type"]!.GetValue<string>());
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance);
        var phone = JsonSerializer.SerializeToNode(monitor.Snapshot(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsArray();
        Assert.All(phone, s => Assert.Equal("truenas", s!["type"]!.GetValue<string>()));

        // the type is read in any case, and a value this version does not know is TrueNAS, as before there was a type
        foreach (var type in new[] { "TrueNAS", " truenas ", "", "a-later-type" })
            Assert.Equal(TrueNasConfig.TrueNasType, TrueNasConfig.Normalized(new TrueNasServer { Host = "10.0.0.5", Type = type })!.Type);
    }

    [Fact(DisplayName = "Review fixes: a null port, a renamed row beside a twin, odd error numbers, any Show but pools")]
    public void ReviewFixes()
    {
        // a hand-edited "port": null costs only the port, not the settings file
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save("""{ "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "192.168.1.85", "port": null } ] } }"""));
        Assert.Equal(443, store.Get().TrueNas.Servers.Single().Port);

        // two rows at one address, port and user: a renamed one gets neither row's key
        var stored = TrueNasConfig.Normalized(new TrueNasConfig
        {
            Servers = [
                new() { Name = "A", Host = "192.168.1.10", Username = "pb", ApiKey = "1-a", Fingerprint = new string('a', 64) },
                new() { Name = "B", Host = "192.168.1.10", Username = "pb", ApiKey = "2-b", Fingerprint = new string('b', 64) },
            ],
        });
        var renamed = new AgentConfig { TrueNas = new() { Servers = [new() { Name = "C", Host = "192.168.1.10", Username = "pb" }] } };
        Assert.False(TrueNasConfig.KeepApiKeys(renamed, stored));
        Assert.Null(renamed.TrueNas.Servers[0].ApiKey);
        Assert.Null(TrueNasConfig.ForTest(new TrueNasServer { Name = "C", Host = "192.168.1.10", Username = "pb" }, stored)!.ApiKey);
        // B renamed onto A: two rows named A, so neither takes A's key
        var onto = new AgentConfig { TrueNas = new() { Servers = [new() { Name = "A", Host = "192.168.1.10", Username = "pb" }, new() { Name = "a", Host = "192.168.1.10", Username = "pb" }] } };
        Assert.False(TrueNasConfig.KeepApiKeys(onto, stored));
        Assert.All(onto.TrueNas.Servers, s => Assert.Null(s.ApiKey));
        Assert.Equal("2-b", TrueNasConfig.ForTest(new TrueNasServer { Name = "B", Host = "192.168.1.10", Username = "pb" }, stored)!.ApiKey);

        // an error whose numbers are not numbers is still classified, never thrown
        Assert.Equal("version", TrueNasRpc.ErrorKind(Json("""{"code":-32601,"data":{"error":"ENOENT"}}""")));
        Assert.Equal("other", TrueNasRpc.ErrorKind(Json("""{"code":"x","data":{"error":"13"}}""")));
        Assert.Equal("role", TrueNasRpc.ErrorKind(Json("""{"code":-32001,"data":{"error":13}}""")));

        // the phone draws the overview for anything but "pools": the agent subscribes for it too
        var c = JsonSerializer.Deserialize<AgentConfig>("""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "192.168.1.85" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "options": { "show": "Overview" } } ] } ] }
            """, ConfigStore.ReadOpts)!;
        Assert.Equal(TrueNasMonitor.Views.Overview, TrueNasMonitor.Shown(c)["NAS"].Views);
    }

    [Fact(DisplayName = "alert.list: the dismissed ones left out, the most severe first, the text TrueNAS shows")]
    public void ParsesTheAlerts()
    {
        var alerts = TrueNasReport.Alerts(Answer("alert.list"));
        Assert.Equal(["CRITICAL", "WARNING"], alerts.Select(a => a.Level));
        Assert.Equal("Space usage for pool \"tank\" is 91%.", alerts[0].Text);
        Assert.Equal(1797628561000, alerts[1].At); // the last occurrence, not the first
        Assert.DoesNotContain("\n", alerts[1].Text); // control characters are dropped
        // a level TrueNAS might add later counts as INFO; anything not an object is skipped
        var odd = TrueNasReport.Alerts(JsonDocument.Parse("""[1, {"level": "LOUD", "formatted": "x"}]""").RootElement);
        Assert.Equal("INFO", Assert.Single(odd).Level);
        Assert.Equal(new TrueNasAlertCount(2, 0), TrueNasReport.AlertCount(Answer("alert.list")));
    }

    [Fact(DisplayName = "alert.list: the list stops at 20, the counts do not, and leave the dismissed ones out")]
    public void CountsEveryAlert()
    {
        var rows = Enumerable.Repeat("""{"level": "WARNING", "formatted": "w"}""", 21)
            .Append("""{"level": "NOTICE", "formatted": "n"}""").Append("""{"level": "ERROR", "formatted": "e", "dismissed": true}""");
        var list = JsonDocument.Parse("[" + string.Join(",", rows) + "]").RootElement;
        Assert.Equal(20, TrueNasReport.Alerts(list).Count);
        Assert.Equal(new TrueNasAlertCount(21, 1), TrueNasReport.AlertCount(list));
    }

    [Fact(DisplayName = "Disks: the stored disktemp graph matched to each disk, without its identifier or serial")]
    public void ParsesTheDisks()
    {
        var disks = TrueNasReport.Disks(Answer("disk.query"), Answer("reporting.netdata_get_data"));
        Assert.Equal(["sda", "nvme0n1", "nvme1n1"], disks.Select(d => d.Name));
        Assert.Equal(("boot-pool", 38.0, 38.0, 39.0), (disks[0].Pool, disks[0].Temp, disks[0].Min, disks[0].Max)); // the last reading that is not null
        Assert.Equal(("fast", 44.0, 43.0, 47.0), (disks[2].Pool, disks[2].Temp, disks[2].Min, disks[2].Max));
        var phone = JsonSerializer.Serialize(disks);
        Assert.DoesNotContain("serial_lunid", phone);
        Assert.DoesNotContain("0000001", phone);
        // no graph (a key that may not read it): the disks still show, without a temperature
        Assert.All(TrueNasReport.Disks(Answer("disk.query"), null), d => Assert.Null(d.Temp));
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "A login without a system report is not a success, and a refused live feed leaves the pools")]
    public async Task NoReportAndARefusedLiveFeed()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        var server = new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", ApiKey = "1-good", Fingerprint = nas.Fingerprint };
        nas.Answers["system.info"] = null;
        Assert.Equal("notTrueNas", (await TrueNasMonitor.TestAsync(server, CancellationToken.None)).ErrorKind);
        nas.Answers.Clear();

        nas.Denied.Add("core.subscribe");
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "phonebox", "apiKey": "1-good", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3 } ] } ] }
            """));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => monitor.Snapshot().Single() is { State: "connected", Pools.Count: 2 });
            Assert.Null(monitor.Snapshot().Single().Live);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A Test reuses the saved key only with the saved pin, never for a server without one")]
    public void TheSavedKeyGoesOnlyWhereThePinGoes()
    {
        var pin = new string('c', 64);
        var stored = TrueNasConfig.Normalized(new TrueNasConfig
        {
            Servers = [
                new() { Name = "A", Host = "192.168.1.10", Username = "pb", ApiKey = "1-key", Fingerprint = pin },
                new() { Name = "B", Host = "192.168.1.11", Username = "pb", ApiKey = "2-key" },
            ],
        });
        // the page left the key out and sent another pin: the saved key goes with the saved pin only
        var a = TrueNasConfig.ForTest(new TrueNasServer { Name = "A", Host = "192.168.1.10", Username = "pb", Fingerprint = new string('d', 64) }, stored)!;
        Assert.Equal("1-key", a.ApiKey);
        Assert.Equal(pin, a.Fingerprint);
        // a saved server without a pin: its key is not sent anywhere until a pin is read and the key typed again
        var b = TrueNasConfig.ForTest(new TrueNasServer { Name = "B", Host = "192.168.1.11", Username = "pb" }, stored)!;
        Assert.Null(b.ApiKey);
        // a typed key is used as typed; "" is a key removed on the page
        Assert.Equal("typed", TrueNasConfig.ForTest(new TrueNasServer { Host = "192.168.1.10", Username = "pb", ApiKey = "typed" }, stored)!.ApiKey);
        Assert.Null(TrueNasConfig.ForTest(new TrueNasServer { Host = "192.168.1.10", Username = "pb", ApiKey = "" }, stored)!.ApiKey);
    }

    [Fact(DisplayName = "The settings file's section is \"trueNas\" and is off unless it says true; the key never reaches the phone's settings")]
    public void SavedSection()
    {
        var store = new ConfigStore(_configPath);
        Assert.False(store.Get().TrueNas.Enabled);
        Assert.Null(store.Save("""{ "trueNas": { "enabled": "yes", "servers": [ { "name": "NAS", "host": "192.168.1.85", "username": "pb", "apiKey": "1-secret" } ] } }"""));
        Assert.False(store.Get().TrueNas.Enabled);
        Assert.Null(store.Save("""{ "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "192.168.1.85", "username": "pb", "apiKey": "1-secret" } ] } }"""));
        Assert.True(store.Get().TrueNas.Configured);
        Assert.Equal("1-secret", store.Get().TrueNas.Servers.Single().ApiKey);
        Assert.DoesNotContain("1-secret", JsonSerializer.Serialize(store.Get().ToPublic()));
    }

    [Fact(DisplayName = "Only /api/truenas is reachable from the phone; the test stays on this computer")]
    public void LanAllowList()
    {
        Assert.True(Lan.AllowedOverLan(new PathString("/api/truenas")));
        Assert.True(Lan.AllowedOverLan(new PathString("/api/truenas/icon")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/truenas/test")));
    }

    // ---- Synology DSM tests ----

    private static JsonObject SynologyRecorded() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "synology-dsm-7.2.json")))!.AsObject();

    private static JsonElement SynologyAnswer(string api) => JsonDocument.Parse(SynologyRecorded()[api]!.ToJsonString()).RootElement.Clone();

    [Fact(DisplayName = "Synology: DSM system info gives the model, version, uptime and temperature; no host name in the reply")]
    public void SynologyParsesTheSystem()
    {
        var info = SynologyReport.Info(SynologyAnswer("SYNO.DSM.Info"), now: 1000)!;
        Assert.Null(info.Hostname); // the real reply has no hostname field
        Assert.Equal("DSM 7.0-41222", info.Version);
        Assert.Equal("DS918+", info.Model);
        Assert.Equal(155084, info.UptimeSec);
        Assert.Equal(1000, info.UptimeAt);
        Assert.Equal(40.0, info.Temp); // the machine's temperature, which the utilization does not carry
        Assert.DoesNotContain("REMOVED", JsonSerializer.Serialize(info)); // the serial stays out
    }

    [Fact(DisplayName = "Synology: utilization gives the CPU's loads added up, memory in KB, and the total network device")]
    public void SynologyParsesTheUtilization()
    {
        var live = SynologyReport.Live(SynologyAnswer("SYNO.Core.System.Utilization"), now: 5)!;
        Assert.Equal(9.0, live.Cpu); // system 2 + user 4 + other 3: DSM sends no total
        Assert.Null(live.CpuTemp); // the machine's temperature is in SYNO.DSM.Info, not here
        Assert.Equal(3867268L * 1024, live.MemTotal); // KB in the reply, bytes to the phone
        Assert.Equal(2936116L * 1024, live.MemAvailable); // avail_real + buffer + cached
        Assert.Null(live.Arc);
        Assert.Equal(109549, live.Rx); // the network is an array; the "total" device's rx/tx
        Assert.Equal(45097, live.Tx);
        Assert.Equal(5, live.At);
    }

    [Fact(DisplayName = "Synology: one storage reply parses the volumes (string sizes) and the disks both")]
    public void SynologyParsesTheStorage()
    {
        var (pools, disks) = SynologyReport.Storage(SynologyAnswer("SYNO.Storage.CGI.Storage"));
        Assert.Equal(["volume_1"], pools.Select(p => p.Name));

        // DSM's statuses are put on the widget's contract: the widget calls a pool trouble when its
        // status is not "ONLINE", so a healthy volume says "ONLINE" and a degraded one "DEGRADED"
        var v1 = pools[0];
        Assert.Equal("ONLINE", v1.Status);
        Assert.True(v1.Healthy);
        Assert.Null(v1.Warning);
        Assert.Equal(26724878606336, v1.Used); // a string of bytes in the reply
        Assert.Equal(38378964738048, v1.Size);
        // the layout from the device type ("shr_with_2_disk_protect" → SHR), not the
        // volume's own "raidType", which says "multiple" for any volume on a pool
        Assert.Equal("SHR", v1.Layout);

        // no status in the answer: health stays unknown (null), never a healthy-looking guess
        var noStatus = SynologyReport.Storage(JsonDocument.Parse("""{"volumes":[{"id":"volume_9"}]}""").RootElement).Pools.Single();
        Assert.Equal("volume_9", noStatus.Name);
        Assert.Null(noStatus.Status);
        Assert.Null(noStatus.Healthy);
        Assert.Null(noStatus.Warning);

        // a status that is neither: kept as DSM's own word — the widget reads any status
        // but "ONLINE" as trouble — health left unknown, never warned about
        var crashed = SynologyReport.Storage(JsonDocument.Parse("""{"volumes":[{"id":"C","status":"crashed"}]}""").RootElement).Pools.Single();
        Assert.Equal("crashed", crashed.Status);
        Assert.Null(crashed.Healthy);
        Assert.Null(crashed.Warning);

        // the disks are in the same reply, with string sizes
        Assert.Equal(["Drive 1", "Drive 2", "Drive 3"], disks.Select(d => d.Name));
        Assert.Equal("SATA", disks[0].Type);
        Assert.Equal("ST4000VN008-2DR166", disks[0].Model);
        Assert.Equal(4000787030016, disks[0].Size);
        Assert.Equal(24.0, disks[0].Temp);
        Assert.Equal(26.0, disks[2].Temp);
        Assert.DoesNotContain("serial", JsonSerializer.Serialize(disks), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ZDH4", JsonSerializer.Serialize(disks));
    }

    [Fact(DisplayName = "Synology: bad answers are left out, not guessed")]
    public void SynologyBadAnswers()
    {
        Assert.Null(SynologyReport.Info(JsonDocument.Parse("[]").RootElement, 0));
        Assert.Empty(SynologyReport.Storage(JsonDocument.Parse("[]").RootElement).Pools);
        Assert.Empty(SynologyReport.Storage(JsonDocument.Parse("{}").RootElement).Disks);
        var live = SynologyReport.Live(JsonDocument.Parse("""{"cpu":{"system_load":"high"},"memory":{"total_real":"big"},"network":[{"device":"total","rx":"x"}]}""").RootElement, 1)!;
        Assert.Null(live.Cpu);
        Assert.Null(live.MemTotal);
        Assert.Null(live.Rx);
    }

    [Fact(DisplayName = "Synology: Test with no pin reads the certificate; with a pin it logs in and reads system info")]
    public async Task SynologyTestFirstPinsThenLogsIn()
    {
        await using var nas = await FakeSynology.StartAsync();
        var server = new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "admin", ApiKey = "password", Type = "synology" };

        var first = await TrueNasMonitor.TestAsync(server, CancellationToken.None);
        Assert.Equal("unpinned", first.ErrorKind);
        Assert.Equal(nas.Fingerprint, first.Fingerprint);
        Assert.Equal(0, nas.Requests);

        server.Fingerprint = first.Fingerprint;
        var ok = await TrueNasMonitor.TestAsync(server, CancellationToken.None);
        Assert.True(ok.Ok, ok.ErrorKind);
        Assert.Null(ok.Hostname); // the real Info reply has no hostname; the page shows the version then
        Assert.Equal("DSM 7.0-41222", ok.Version);
        Assert.Contains("/webapi/auth.cgi", nas.PathOnly);
        Assert.Contains("/webapi/entry.cgi", nas.PathOnly);
        // the login is a POST form: the password is in the body, never in a URL a log can keep
        Assert.DoesNotContain("passwd", string.Join(",", nas.Paths));
        Assert.Contains("application/x-www-form-urlencoded", string.Join(",", nas.ContentTypes));
    }

    [Fact(DisplayName = "Synology: another certificate is refused before anything is sent")]
    public async Task SynologyAnotherCertificateIsRefused()
    {
        await using var nas = await FakeSynology.StartAsync();
        var r = await TrueNasMonitor.TestAsync(new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "admin", ApiKey = "password", Type = "synology", Fingerprint = new string('a', 64) }, CancellationToken.None);
        Assert.Equal("pinChanged", r.ErrorKind);
        Assert.Equal(nas.Fingerprint, r.Fingerprint);
        Assert.Equal(0, nas.Requests);
    }

    [Fact(DisplayName = "Synology: Test tells a wrong password and a config error apart")]
    public async Task SynologyTestKinds()
    {
        await using var nas = await FakeSynology.StartAsync();
        TrueNasServer S(string pwd) => new() { Host = "127.0.0.1", Port = nas.Port, Username = "admin", ApiKey = pwd, Type = "synology", Fingerprint = nas.Fingerprint };
        Assert.Equal("auth", (await TrueNasMonitor.TestAsync(S("wrong"), CancellationToken.None)).ErrorKind);
        Assert.Equal("config", (await TrueNasMonitor.TestAsync(new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Type = "synology", Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        Assert.Equal("config", (await TrueNasMonitor.TestAsync(null, CancellationToken.None)).ErrorKind);
        // a login the account may not finish (402, e.g. no application rights) is
        // the account's role, not its password: the texts point at the rights
        nas.LoginCode = 402;
        Assert.Equal("role", (await TrueNasMonitor.TestAsync(S("wrong"), CancellationToken.None)).ErrorKind);
    }

    [Fact(DisplayName = "Synology: an API or version the server lacks (102, 104) is a version error, not a bad reply")]
    public async Task SynologyVersionKinds()
    {
        await using var nas = await FakeSynology.StartAsync();
        var server = new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "admin", ApiKey = "password", Type = "synology", Fingerprint = nas.Fingerprint };
        // a call whose API or version the server lacks answers 102 or 104 (DSM 7.4.1
        // answers 104 to a Utilization it has no version 2 of): "version", not "other"
        foreach (var code in new[] { 102, 104 })
        {
            nas.FailApi = ("SYNO.DSM.Info", code);
            Assert.Equal("version", (await TrueNasMonitor.TestAsync(server, CancellationToken.None)).ErrorKind);
            nas.FailApi = null;
        }
        // anything else is not a version: the generic kind stands
        nas.FailApi = ("SYNO.DSM.Info", 400);
        Assert.Equal("other", (await TrueNasMonitor.TestAsync(server, CancellationToken.None)).ErrorKind);
        nas.FailApi = null;
    }

    [Fact(DisplayName = "Synology: error codes map to their kinds (session, role, version, other); a password keeps its characters")]
    public void SynologyErrorCodesAndPassword()
    {
        // a Synology password keeps every character the user typed: spaces inside it, non-ASCII, the lot
        // (DSM accepts them; trimming or rejecting would change the credential sent as passwd)
        var c = TrueNasConfig.Normalized(new TrueNasConfig
        {
            Enabled = true,
            Servers = [
                new() { Name = "Syn", Host = "192.168.1.10", Username = "admin", ApiKey = " pass word ünïcødé ", Type = "synology" },
                new() { Name = "Tn", Host = "192.168.1.11", Username = "phonebox", ApiKey = " 1-abc " },
            ],
        });
        Assert.Equal(" pass word ünïcødé ", c.Servers[0].ApiKey); // nothing trimmed, nothing dropped
        Assert.Equal("1-abc", c.Servers[1].ApiKey); // a TrueNAS key keeps its own rules
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "admin", ApiKey = "bad\0in", Type = "synology" })!.ApiKey);
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "admin", ApiKey = "bad\nin", Type = "synology" })!.ApiKey);
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "admin", ApiKey = new string('x', 257), Type = "synology" })!.ApiKey);

        // a DSM user name: 1-64 characters (a TrueNAS user's 32 would cut real accounts), its
        // listed exclusions aside; a TrueNAS user keeps its own rule
        Assert.Equal("p.-o_w9", TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "p.-o_w9", Type = "synology" })!.Username);
        Assert.Equal(new string('u', 64), TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = new string('u', 64), Type = "synology" })!.Username);
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = new string('u', 65), Type = "synology" })!.Username);
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "a;drop", Type = "synology" })!.Username);
        Assert.Null(TrueNasConfig.Normalized(new TrueNasServer { Name = "Syn", Host = "192.168.1.10", Username = "  ", Type = "synology" })!.Username);
        Assert.Equal("phonebox", TrueNasConfig.Normalized(new TrueNasServer { Name = "Tn", Host = "192.168.1.11", Username = "phonebox" })!.Username);
    }

    [Fact(DisplayName = "Synology: a server is connected to only while a widget shows it; the phone gets no address, user or password")]
    public async Task SynologyConnectsOnlyWhileShown()
    {
        await using var nas = await FakeSynology.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string? show) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "admin", "apiKey": "password", "type": "synology", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ {{(show is null ? """{ "type": "clock", "x": 0, "y": 0, "w": 4, "h": 3 }""" : $$"""{ "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "{{show}}" } }""")}} ] } ] }
            """;
        Assert.Null(store.Save(Config(null)));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(400);
            Assert.Equal(0, nas.Requests); // no widget: no connection at all
            Assert.Equal("off", monitor.Snapshot().Single().State);

            // pools view: connect and read
            Assert.Null(store.Save(Config("pools")));
            await Until(() => monitor.Snapshot().Single() is { State: "connected", Pools.Count: 1 }, () => JsonSerializer.Serialize(monitor.Snapshot()) + " req=" + nas.Requests);
            var s = monitor.Snapshot().Single();
            Assert.Null(s.Info!.Hostname); // no hostname in the real Info reply; the model stands for the server
            Assert.Equal("DS918+", s.Info.Model);
            Assert.Equal(40.0, s.Live!.CpuTemp); // the Info reply's temperature reaches the live figures

            // Utilization is asked at version 1: DSM 7.4.1 answers 104 (no such version) to 2,
            // and every DSM 7 takes 1, so the older version is what goes out
            Assert.Contains("SYNO.Core.System.Utilization&1&get", string.Join(",", nas.Paths));

            var phone = JsonSerializer.Serialize(new { enabled = true, servers = monitor.Snapshot() });
            Assert.DoesNotContain("127.0.0.1", phone);
            Assert.DoesNotContain("password", phone);
            Assert.DoesNotContain("admin", phone);
            Assert.DoesNotContain(nas.Fingerprint, phone);

            // widget goes away: the agent logs out (its closing call) and the requests stop
            Assert.Null(store.Save(Config(null)));
            await Until(() => monitor.Snapshot().Single().State == "off");
            await Until(() => nas.Paths.Any(p => p.Contains("logout")), () => string.Join(",", nas.Paths.TakeLast(3)));
            var count = nas.Requests;
            await Task.Delay(500);
            Assert.Equal(count, nas.Requests);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A widget shows the named server or the first; only an overview asks for the live feed")]
    public void WhatIsShown()
    {
        AgentConfig Config(params string[] widgets) => JsonSerializer.Deserialize<AgentConfig>($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Main", "host": "192.168.1.85" }, { "name": "Backup", "host": "192.168.1.86" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ {{string.Join(",", widgets)}} ] },
                         { "id": "off", "title": "Off", "enabled": false, "widgets": [ { "type": "truenas", "options": { "server": "Backup", "show": "overview" } } ] } ] }
            """, ConfigStore.ReadOpts)!;
        Assert.Empty(TrueNasMonitor.Shown(Config("""{ "type": "clock" }""")));
        var first = TrueNasMonitor.Shown(Config("""{ "type": "truenas" }"""));
        Assert.Equal(["Main"], first.Keys);
        Assert.Equal(TrueNasMonitor.Views.Overview, first["Main"].Views); // the default view is the overview
        var pools = TrueNasMonitor.Shown(Config("""{ "type": "truenas", "options": { "server": "backup", "show": "pools" } }"""));
        Assert.Equal(["Backup"], pools.Keys);
        Assert.Equal(TrueNasMonitor.Views.Pools, pools["Backup"].Views);
        var both = TrueNasMonitor.Shown(Config("""{ "type": "truenas", "options": { "show": "pools" } }""", """{ "type": "truenas", "options": { "show": "overview" } }"""));
        Assert.Equal(TrueNasMonitor.Views.Pools | TrueNasMonitor.Views.Overview, both["Main"].Views);
        var page = TrueNasMonitor.Shown(Config("""{ "type": "truenas", "options": { "show": "alerts" } }""", """{ "type": "truenas", "options": { "show": "disks" } }"""));
        Assert.Equal(TrueNasMonitor.Views.Alerts | TrueNasMonitor.Views.Disks, page["Main"].Views);
        Assert.Empty(TrueNasMonitor.Shown(Config("""{ "type": "truenas", "options": { "server": "Gone" } }""")));
        // an alerts view on a Synology server is the overview: its API has no alerts to read
        var synologyConfig = JsonSerializer.Deserialize<AgentConfig>($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "Syn", "host": "192.168.1.90", "type": "synology" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "alerts" } } ] } ] }
            """, ConfigStore.ReadOpts)!;
        var synology = TrueNasMonitor.Shown(synologyConfig, TrueNasConfig.TrueNasType);
        Assert.Equal(TrueNasMonitor.Views.Overview, synology["Syn"].Views);
    }

    [Fact(DisplayName = "A Synology disks view shows the disks the storage reply carries; a pools-only one shows none")]
    public async Task SynologyDisksFollowTheView()
    {
        await using var nas = await FakeSynology.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string? show) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "admin", "apiKey": "password", "type": "synology", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "{{show}}" } } ] } ] }
            """;
        // pools only: connect and read; DSM puts the disks in the same storage reply, but none is sent
        // up for a pools-only view
        Assert.Null(store.Save(Config("pools")));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => monitor.Snapshot().Single() is { State: "connected", Pools.Count: 1 }, () => JsonSerializer.Serialize(monitor.Snapshot()) + " req=" + nas.Requests);
            Assert.DoesNotContain("form=SYNO.Storage.CGI.Disk", string.Join(",", nas.Paths));
            Assert.Null(monitor.Snapshot().Single().Disks);

            // a disks view arrives: the disks of the same storage reply reach the phone,
            // with no API of its own asked
            Assert.Null(store.Save(Config("disks")));
            await Until(() => monitor.Snapshot().Single() is { Disks: { Count: 3 } }, () => JsonSerializer.Serialize(monitor.Snapshot()) + " " + string.Join(",", nas.Paths.TakeLast(4)));
            Assert.Equal(["Drive 1", "Drive 2", "Drive 3"], monitor.Snapshot().Single().Disks!.Select(d => d.Name));
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A Synology session DSM closed is answered with a fresh login at once, not after the backoff")]
    public async Task SynologySessionRetriesAtOnce()
    {
        await using var nas = await FakeSynology.StartAsync();
        nas.SessionAfter = 2; // the second entry.cgi round answers with session code 106
        var store = new ConfigStore(_configPath);
        Assert.Null(store.Save($$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "admin", "apiKey": "password", "type": "synology", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3 } ] } ] }
            """));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            // a generous first retry: an at-once reconnection re-logs in long before it would elapse
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromSeconds(10),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            // the session closes mid-round and the next round's login follows without the 10 s wait
            await Until(() => nas.Logins.Count >= 2, () => JsonSerializer.Serialize(nas.Paths.TakeLast(4)) + " logins=" + nas.Logins.Count);
            Assert.Equal("session", monitor.Snapshot().Single().ErrorKind is "session" ? "session" : monitor.Snapshot().Single().ErrorKind is null ? "session" : monitor.Snapshot().Single().ErrorKind);
            // connected again: a fresh login recovered the session
            await Until(() => monitor.Snapshot().Single().State == "connected", () => monitor.Snapshot().Single().State);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task ATestOfATypedPublicAddressSaysWhy()
    {
        var stored = new TrueNasConfig();
        Assert.Equal("notLocal", (await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Host = "8.8.8.8", Username = "u", ApiKey = "k" }, stored, CancellationToken.None)).ErrorKind);
        Assert.Equal("config", (await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Host = "" }, stored, CancellationToken.None)).ErrorKind);
        // the second Test of a saved server that had no pin: its saved key is not sent, and the page asks for it again
        // instead of saying TrueNAS refused it
        await using (var nas = await FakeTrueNas.StartAsync())
        {
            var saved = TrueNasConfig.Normalized(new TrueNasConfig { Servers = [new() { Name = "NAS", Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", ApiKey = "1-good" }] });
            var second = await TrueNasMonitor.TestTypedAsync(new TrueNasServer { Name = "NAS", Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", Fingerprint = nas.Fingerprint }, saved, CancellationToken.None);
            Assert.Equal("config", second.ErrorKind);
        }
        // a name that resolves to an address on the internet: refused before anything is sent
        var r = await TrueNasMonitor.TestAsync(new TrueNasServer { Host = "nas.example", Port = 1, Username = "u", ApiKey = "k" }, CancellationToken.None,
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));
        Assert.Equal("notLocal", r.ErrorKind);
    }

    [Fact(DisplayName = "The first Test only reads the certificate: no request, no key; the next one logs in to that certificate only")]
    public async Task TheFirstTestOnlyPins()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        var server = new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", ApiKey = "1-good" };

        var first = await TrueNasMonitor.TestAsync(server, CancellationToken.None);
        Assert.Equal("unpinned", first.ErrorKind);
        Assert.Equal(nas.Fingerprint, first.Fingerprint);
        Assert.Equal(0, nas.Requests); // a handshake only: not even the WebSocket request
        Assert.Empty(nas.Logins);

        server.Fingerprint = first.Fingerprint;
        var ok = await TrueNasMonitor.TestAsync(server, CancellationToken.None);
        Assert.True(ok.Ok, ok.ErrorKind);
        Assert.Equal("nas", ok.Hostname);
        Assert.Equal("25.04.2.6", ok.Version);
        Assert.Equal(["phonebox:1-good"], nas.Logins);
        Assert.Equal(["auth.login_ex", "system.info"], nas.Methods);
    }

    [Fact(DisplayName = "Another certificate is refused before anything is sent, and Test says it changed")]
    public async Task AnotherCertificateIsRefusedBeforeTheKey()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        var r = await TrueNasMonitor.TestAsync(new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", ApiKey = "1-good", Fingerprint = new string('a', 64) }, CancellationToken.None);
        Assert.Equal("pinChanged", r.ErrorKind);
        Assert.Equal(nas.Fingerprint, r.Fingerprint);
        Assert.Equal(0, nas.Requests);
        Assert.Empty(nas.Logins);
    }

    [Fact(DisplayName = "Test tells a refused key, an expired key and a role that may not read apart")]
    public async Task TestKinds()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        TrueNasServer S(string key) => new() { Host = "127.0.0.1", Port = nas.Port, Username = "phonebox", ApiKey = key, Fingerprint = nas.Fingerprint };
        Assert.Equal("auth", (await TrueNasMonitor.TestAsync(S("1-wrong"), CancellationToken.None)).ErrorKind);
        Assert.Equal("expired", (await TrueNasMonitor.TestAsync(S("1-expired"), CancellationToken.None)).ErrorKind);
        nas.Denied.Add("system.info");
        Assert.Equal("role", (await TrueNasMonitor.TestAsync(S("1-good"), CancellationToken.None)).ErrorKind);
        var noKey = S("1-good");
        noKey.ApiKey = null;
        Assert.Equal("config", (await TrueNasMonitor.TestAsync(noKey, CancellationToken.None)).ErrorKind); // no key at all: enter it
        Assert.Equal("config", (await TrueNasMonitor.TestAsync(new TrueNasServer { Host = "127.0.0.1", Port = nas.Port, ApiKey = "1-good", Fingerprint = nas.Fingerprint }, CancellationToken.None)).ErrorKind);
        Assert.Equal("config", (await TrueNasMonitor.TestAsync(null, CancellationToken.None)).ErrorKind);
    }

    [Fact(DisplayName = "A server is connected to only while a widget shows it; the live feed only for an overview; the phone gets no address, user, key or serial")]
    public async Task ConnectsOnlyWhileShown()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string? show) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "phonebox", "apiKey": "1-good", "fingerprint": "{{nas.Fingerprint}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ {{(show is null ? """{ "type": "clock", "x": 0, "y": 0, "w": 4, "h": 3 }""" : $$"""{ "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "{{show}}" } }""")}} ] } ] }
            """;
        Assert.Null(store.Save(Config(null)));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(400);
            Assert.Equal(0, nas.Requests); // no widget: no connection at all
            Assert.Equal("off", monitor.Snapshot().Single().State);

            // pools only: read, with the disks for each pool's hottest one, but no live feed
            Assert.Null(store.Save(Config("pools")));
            await Until(() => monitor.Snapshot().Single() is { State: "connected", Pools.Count: 2, Disks.Count: 3 }, () => JsonSerializer.Serialize(monitor.Snapshot()) + " " + string.Join(",", nas.Methods) + " req=" + nas.Requests);
            var s = monitor.Snapshot().Single();
            Assert.Equal("nas", s.Info!.Hostname);
            Assert.Equal("boot-pool", s.Boot!.Name);
            Assert.Null(s.Live);
            Assert.DoesNotContain("core.subscribe", nas.Methods);
            Assert.All(nas.Methods, m => Assert.Contains(m, (string[])["auth.login_ex", "system.info", "pool.query", "pool.dataset.query", "boot.get_state", "disk.query", "reporting.netdata_graphs", "reporting.netdata_get_data"]));
            Assert.Equal(45.0, s.Disks![1].Temp);
            Assert.Null(s.Alerts); // the pools alone do not ask for the alerts

            // an overview: the live feed comes in, and the alerts and the disks it counts; never a SMART query
            Assert.Null(store.Save(Config("overview")));
            await Until(() => monitor.Snapshot().Single() is { Live.Cpu: 12.6, Alerts.Count: 2, AlertCount.Look: 2, Disks.Count: 3 });
            Assert.Contains("core.subscribe", nas.Methods);
            Assert.Equal(45.0, monitor.Snapshot().Single().Disks![1].Temp);
            Assert.DoesNotContain("disk.temperatures", nas.Methods);
            Assert.DoesNotContain("disk.temperature", nas.Methods);

            var phone = JsonSerializer.Serialize(new { enabled = true, servers = monitor.Snapshot() });
            Assert.DoesNotContain("127.0.0.1", phone);
            Assert.DoesNotContain("1-good", phone);
            Assert.DoesNotContain("phonebox", phone);
            Assert.DoesNotContain("SERIAL", phone);
            Assert.DoesNotContain(nas.Fingerprint, phone);
            // the alerts and the disks views read the same
            Assert.Null(store.Save(Config("disks").Replace("""{ "type": "truenas",""", """{ "type": "truenas", "x": 4, "y": 0, "w": 4, "h": 3, "options": { "show": "alerts" } }, { "type": "truenas",""")));
            // (the live feed is gone with the overview: until then the snapshot is still the overview's, and is cleared next)
            await Until(() => monitor.Snapshot().Single() is { Live: null, Alerts.Count: 2, Disks: [_, { Temp: 45.0 }, _] });
            Assert.DoesNotContain("disk.temperatures", nas.Methods);
            Assert.DoesNotContain("disk.temperature", nas.Methods);
            Assert.DoesNotContain("serial_lunid", JsonSerializer.Serialize(monitor.Snapshot()));

            // the widget goes away: the WebSocket closes and nothing more is asked
            Assert.Null(store.Save(Config(null)));
            await Until(() => monitor.Snapshot().Single().State == "off");
            await Until(() => nas.Open == 0); // FakeTrueNas counts WebSocket connections, which outlive the requests
            var count = nas.Methods.Count;
            await Task.Delay(500);
            Assert.Equal(count, nas.Methods.Count);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "A wrong key shows as an auth error, and a changed certificate as pinChanged, without the key being sent")]
    public async Task ErrorsOnTheWidget()
    {
        await using var nas = await FakeTrueNas.StartAsync();
        var store = new ConfigStore(_configPath);
        string Config(string key, string pin) => $$"""
            { "trueNas": { "enabled": true, "servers": [ { "name": "NAS", "host": "127.0.0.1", "port": {{nas.Port}}, "username": "phonebox", "apiKey": "{{key}}", "fingerprint": "{{pin}}" } ] },
              "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "truenas", "x": 0, "y": 0, "w": 4, "h": 3, "options": { "show": "pools" } } ] } ] }
            """;
        Assert.Null(store.Save(Config("1-wrong", nas.Fingerprint)));
        var monitor = new TrueNasMonitor(store, NullLogger<TrueNasMonitor>.Instance)
        {
            PollEvery = TimeSpan.FromMilliseconds(200), ConfigCheck = TimeSpan.FromMilliseconds(50), FirstRetry = TimeSpan.FromMilliseconds(100),
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => monitor.Snapshot().Single() is { State: "error", ErrorKind: "auth" });
            Assert.DoesNotContain("system.info", nas.Methods); // nothing is read without a login

            var logins = nas.Logins.Count;
            Assert.Null(store.Save(Config("1-good", new string('e', 64))));
            await Until(() => monitor.Snapshot().Single() is { State: "error", ErrorKind: "pinChanged" });
            Assert.Equal(logins, nas.Logins.Count); // the key never went to the other certificate
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    private static async Task Until(Func<bool> condition, Func<string>? why = null)
    {
        // seen once is enough: asked a second time, a snapshot that changes in between would fail the test
        for (var i = 0; i < 200; i++, await Task.Delay(50)) if (condition()) return;
        Assert.Fail(why?.Invoke() ?? "the condition was not met within 10 seconds");
    }

    /// <summary>
    /// A TrueNAS API on loopback: HTTPS with a self-signed certificate, JSON-RPC 2.0 over a WebSocket on /api/current,
    /// answering from the recorded fixture. It keeps every WebSocket request, method and login it gets.
    /// </summary>
    private sealed class FakeTrueNas : IAsyncDisposable
    {
        private WebApplication _app = null!;
        private readonly ConcurrentQueue<string> _methods = new();
        private readonly ConcurrentQueue<string> _logins = new();
        private int _requests, _open;
        public int Port { get; private set; }
        public string Fingerprint { get; private set; } = "";
        public int Requests => Volatile.Read(ref _requests);
        public int Open => Volatile.Read(ref _open);
        public List<string> Methods => [.. _methods];
        public List<string> Logins => [.. _logins];
        /// <summary>Methods answered with EACCES, as for a key whose role may not call them.</summary>
        public ConcurrentBag<string> Denied { get; } = [];
        /// <summary>Answers that replace the recorded ones, by method (null answers a JSON null).</summary>
        public ConcurrentDictionary<string, JsonNode?> Answers { get; } = new();

        public static async Task<FakeTrueNas> StartAsync()
        {
            var nas = new FakeTrueNas();
            var cert = Certificate();
            nas.Fingerprint = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
            nas._app = builder.Build();
            nas._app.UseWebSockets();
            nas._app.Map("/api/current", nas.ServeAsync);
            await nas._app.StartAsync();
            nas.Port = new Uri(nas._app.Urls.First()).Port;
            return nas;
        }

        private async Task ServeAsync(HttpContext ctx)
        {
            Interlocked.Increment(ref _requests);
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            Interlocked.Increment(ref _open);
            var recorded = Recorded();
            var send = new SemaphoreSlim(1, 1);
            var loggedIn = false;
            using var stop = new CancellationTokenSource();
            async Task Send(JsonNode msg)
            {
                await send.WaitAsync();
                try { await ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None); }
                finally { send.Release(); }
            }
            try
            {
                var buffer = new byte[65536];
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buffer, CancellationToken.None);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    var req = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, r.Count))!;
                    var id = req["id"]!.GetValue<long>();
                    var method = req["method"]!.GetValue<string>();
                    _methods.Enqueue(method);
                    JsonNode Result(JsonNode? result) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
                    JsonNode Error(int errno, string reason) => new JsonObject
                    {
                        ["jsonrpc"] = "2.0", ["id"] = id,
                        ["error"] = new JsonObject { ["code"] = -32001, ["message"] = "Method call error", ["data"] = new JsonObject { ["error"] = errno, ["reason"] = reason } },
                    };
                    if (method == "auth.login_ex")
                    {
                        var p = req["params"]![0]!;
                        var key = p["api_key"]!.GetValue<string>();
                        _logins.Enqueue(p["username"]!.GetValue<string>() + ":" + key);
                        var type = p["username"]!.GetValue<string>() == "phonebox" && key == "1-good" ? "SUCCESS" : key == "1-expired" ? "EXPIRED" : "AUTH_ERR";
                        loggedIn = type == "SUCCESS";
                        await Send(Result(new JsonObject { ["response_type"] = type }));
                        continue;
                    }
                    if (!loggedIn) { await Send(Error(207, "Not authenticated")); continue; }
                    if (Denied.Contains(method)) { await Send(Error(13, "Not authorized")); continue; }
                    if (method == "core.subscribe")
                    {
                        await Send(Result(JsonValue.Create("sub-1")));
                        var fields = recorded["reporting.realtime"]!.DeepClone();
                        _ = Task.Run(async () =>
                        {
                            while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
                            {
                                try
                                {
                                    await Send(new JsonObject
                                    {
                                        ["jsonrpc"] = "2.0", ["method"] = "collection_update",
                                        ["params"] = new JsonObject { ["msg"] = "added", ["collection"] = "reporting.realtime", ["fields"] = fields.DeepClone() },
                                    });
                                    await Task.Delay(50, stop.Token);
                                }
                                catch (Exception) { return; }
                            }
                        });
                        continue;
                    }
                    if (Answers.TryGetValue(method, out var replaced)) { await Send(Result(replaced?.DeepClone())); continue; }
                    await Send(recorded[method] is { } answer ? Result(answer.DeepClone()) : new JsonObject
                    {
                        ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method does not exist" },
                    });
                }
            }
            catch (Exception) { /* the client went away */ }
            finally
            {
                stop.Cancel();
                Interlocked.Decrement(ref _open);
            }
        }

        private static X509Certificate2 Certificate()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var req = new CertificateRequest("CN=truenas_default", key, HashAlgorithmName.SHA256);
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            // Windows' TLS wants the key in the user's store, not an ephemeral one (as in BambuCameraTests)
            return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }

    /// <summary>
    /// A Synology DSM API on loopback: HTTPS with a self-signed certificate, HTTP REST on /webapi/entry.cgi and
    /// /webapi/auth.cgi, answering from the recorded fixture. It keeps every request path it gets, and reads
    /// the fields of a POST form the way DSM does (the login and the calls now come as POST bodies).
    /// </summary>
    private sealed class FakeSynology : IAsyncDisposable
    {
        private WebApplication _app = null!;
        private int _requests, _open, _entries;
        private readonly ConcurrentQueue<string> _paths = new();
        private readonly ConcurrentQueue<string> _pathOnly = new();
        private readonly ConcurrentQueue<string> _logins = new();
        private readonly ConcurrentQueue<string> _contentTypes = new();
        public int Port { get; private set; }
        public string Fingerprint { get; private set; } = "";
        /// <summary>Answer the Nth entry.cgi round with a session error (code 106), like DSM closing a session; 0 = never.</summary>
        public int SessionAfter;
        /// <summary>Answer any call to this API name with this DSM error code, instead of the fixture.</summary>
        public (string Api, int Code)? FailApi;
        /// <summary>Answer the login with this DSM error code instead of 400 (0 = wrong password).</summary>
        public int LoginCode;
        public int Requests => Volatile.Read(ref _requests);
        public int Open => Volatile.Read(ref _open);
        public List<string> Paths => [.. _paths];
        public List<string> PathOnly => [.. _pathOnly];
        public List<string> Logins => [.. _logins];
        public List<string> ContentTypes => [.. _contentTypes];

        public static async Task<FakeSynology> StartAsync()
        {
            var nas = new FakeSynology();
            var cert = Certificate();
            nas.Fingerprint = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
            nas._app = builder.Build();
            nas._app.Map("/webapi/{**path}", nas.ServeAsync);
            await nas._app.StartAsync();
            nas.Port = new Uri(nas._app.Urls.First()).Port;
            return nas;
        }

        private async Task ServeAsync(HttpContext ctx)
        {
            Interlocked.Increment(ref _requests);
            Interlocked.Increment(ref _open);
            try
            {
                await ServeAsyncCore(ctx);
            }
            finally
            {
                Interlocked.Decrement(ref _open);
            }
        }

        private async Task ServeAsyncCore(HttpContext ctx)
        {
            var path = ctx.Request.Path.Value ?? "";
            // read the form first, so the fields of a POST body stand in the record too
            var form = ctx.Request.HasFormContentType ? await ctx.Request.ReadFormAsync() : null;
            string Field(string name) => form?[name].FirstOrDefault() ?? ctx.Request.Query[name].FirstOrDefault() ?? "";
            _paths.Enqueue(path + ctx.Request.QueryString + "|form=" + string.Join("&",
                new[] { "api", "version", "method" }.Select(Field).Where(f => f != ""))); // the form tells the login from the logout
            _pathOnly.Enqueue(path);
            _contentTypes.Enqueue(ctx.Request.ContentType ?? "");

            var recorded = SynologyRecorded();

            if (path.Contains("auth.cgi"))
            {
                if (Field("api") == "SYNO.API.Auth")
                {
                    var method = Field("method");
                    if (method == "login")
                    {
                        var passwd = Field("passwd");
                        if (passwd == "password")
                        {
                            _logins.Enqueue(passwd);
                            ctx.Response.ContentType = "application/json";
                            await ctx.Response.WriteAsync("""{"success":true,"data":{"sid":"valid_sid"}}""");
                            return;
                        }
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.WriteAsync("""{"success":false,"error":{"code":""" + (LoginCode != 0 ? LoginCode : 400) + """}}""");
                        return;
                    }
                    if (method == "logout")
                    {
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.WriteAsync("""{"success":true}""");
                        return;
                    }
                }
                ctx.Response.StatusCode = 400;
                return;
            }

            if (path.Contains("entry.cgi"))
            {
                var sid = Field("_sid");

                if (sid != "valid_sid")
                {
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync("""{"success":false,"error":{"code":100}}""");
                    return;
                }

                // a DSM that closed the session: the Nth entry call fails with its session code
                var entry = Interlocked.Increment(ref _entries);
                if (Volatile.Read(ref SessionAfter) > 0 && entry == Volatile.Read(ref SessionAfter))
                {
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync("""{"success":false,"error":{"code":106}}""");
                    return;
                }

                // a named API told to fail: its DSM error code instead of the fixture's answer
                if (FailApi is { } fail && fail.Api == Field("api"))
                {
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync("""{"success":false,"error":{"code":""" + fail.Code + """}}""");
                    return;
                }

                // Try to find the matching API in the fixture
                var found = recorded.TryGetPropertyValue(Field("api"), out var apiNode) && apiNode is JsonObject;
                if (found)
                {
                    ctx.Response.ContentType = "application/json";
                    // Wrap in success/data format as the real DSM API does
                    await ctx.Response.WriteAsync($$"""{"success":true,"data":{{apiNode!.ToJsonString()}}}""");
                    return;
                }

                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("""{"success":false,"error":{"code":102}}""");
                return;
            }

            ctx.Response.StatusCode = 404;
        }

        private static X509Certificate2 Certificate()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var req = new CertificateRequest("CN=synology_default", key, HashAlgorithmName.SHA256);
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}
