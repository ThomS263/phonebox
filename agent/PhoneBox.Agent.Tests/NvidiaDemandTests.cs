using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>nvidia-smi runs only while a panel shows GPU data and, where the kernel puts the GPU to sleep, only while
/// the GPU is awake anyway (#1474): any nvidia-smi call wakes a laptop's discrete GPU.</summary>
public sealed class NvidiaDemandTests
{
    private static AgentConfig Config(string widgets, bool pageEnabled = true) =>
        JsonSerializer.Deserialize<AgentConfig>($$"""
            {"pages":[{"id":"p","enabled":{{(pageEnabled ? "true" : "false")}},"widgets":{{widgets}}}]}
            """, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Theory]
    [InlineData("""[{"type":"stat","options":{"metric":"gpu"}}]""", true)]
    [InlineData("""[{"type":"stat","options":{"metric":"gputemp"}}]""", true)]
    [InlineData("""[{"type":"stat","options":{"metric":"vram"}}]""", true)]
    [InlineData("""[{"type":"stat","options":{"metric":"cpu"}}]""", false)]
    [InlineData("""[{"type":"chart","options":{"metrics":["cpu","gpupower"]}}]""", true)]
    [InlineData("""[{"type":"chart","options":{"metrics":["cpu","ram","net"]}}]""", false)]
    [InlineData("""[{"type":"gpu"}]""", true)]
    [InlineData("""[{"type":"meters"}]""", true)]                                           // shows the GPU memory
    [InlineData("""[{"type":"pet"}]""", true)]                                              // reacts to a hot GPU by default
    [InlineData("""[{"type":"pet","options":{"reactPc":false}}]""", false)]
    [InlineData("""[{"type":"games"}]""", true)]                                              // shows the GPU hardware by default
    [InlineData("""[{"type":"games","options":{"hardware":false}}]""", false)]
    [InlineData("""[{"type":"stack","options":{"widgets":[{"type":"stat","options":{"metric":"hotspot"}}]}}]""", true)]
    [InlineData("""[{"type":"stack","options":{"widgets":[{"type":"gpu","enabled":false}]}}]""", false)]
    [InlineData("""[{"type":"note","options":{"text":"gpu"}}]""", false)]                  // only a metric option counts
    [InlineData("""[{"type":"clock"},{"type":"media"}]""", false)]
    [InlineData("[]", false)]
    public void GpuWidgetsAskForTheGpu(string widgets, bool wanted) =>
        Assert.Equal(wanted, NvidiaDemand.WidgetShown(Config(widgets)));

    [Theory]
    [InlineData(true, """[{"type":"gpu"}]""", true)]
    [InlineData(true, """[{"type":"html"}]""", true)]   // gets the whole state
    [InlineData(true, """[{"type":"clock"}]""", false)]
    [InlineData(false, """[{"type":"gpu"}]""", false)]  // no panel reads the state
    public void TheOsGpuReadingIsWantedOnlyWhileAPanelShowsGpuData(bool panelReading, string widgets, bool wanted) =>
        Assert.Equal(wanted, SystemMonitor.OsGpuWanted(panelReading, Config(widgets)));

    [Fact]
    public async Task TheOsGpuIsNotSampledWhileNothingShowsIt_AndIsAsSoonAsAPanelDoes()
    {
        var dir = Directory.CreateTempSubdirectory("pb-osgpu-").FullName;
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            Assert.Null(store.Save("""{"pages":[{"id":"p","enabled":true,"widgets":[{"type":"clock"}]}]}"""));
            var samples = 0;
            var monitor = new SystemMonitor(NullLogger<SystemMonitor>.Instance, store)
            {
                OsGpuSample = () => { Interlocked.Increment(ref samples); return [new GpuInfo("GPU", 10, null, null, null, null, null, null, null)]; },
            };
            using var cts = new CancellationTokenSource();
            var loop = monitor.OsGpuLoop(cts.Token);
            monitor.Read();                                   // a panel, but no GPU widget
            await Task.Delay(1500);
            Assert.Equal(0, Volatile.Read(ref samples));
            Assert.Null(store.Save("""{"pages":[{"id":"p","enabled":true,"widgets":[{"type":"gpu"}]}]}"""));
            for (var i = 0; i < 60 && Volatile.Read(ref samples) == 0; i++) await Task.Delay(50);
            Assert.True(Volatile.Read(ref samples) > 0);
            cts.Cancel();
            await loop.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void AGpuWidgetOnADisabledPageAsksForNothing() =>
        Assert.False(NvidiaDemand.WidgetShown(Config("""[{"type":"gpu"}]""", pageEnabled: false)));

    [Theory]
    [InlineData("auto", "suspended", GpuSleep.Asleep)]
    [InlineData("auto", "suspending", GpuSleep.Asleep)]
    [InlineData("auto", "active", GpuSleep.Awake)]
    [InlineData("auto", "resuming", GpuSleep.Awake)]
    [InlineData("on", "active", GpuSleep.Unmanaged)]       // runtime power management off: the GPU never sleeps
    [InlineData("auto", "unsupported", GpuSleep.Unmanaged)]
    [InlineData("auto", null, GpuSleep.Unmanaged)]
    [InlineData(null, "suspended", GpuSleep.Unmanaged)]
    public void OneGpusSleepComesFromTheKernel(string? control, string? status, GpuSleep expected) =>
        Assert.Equal(expected, NvidiaDemand.SleepOf([new("0000:01:00.0", 0x28a1, control, status)]));

    [Fact]
    public void TwoGpusSleepOnlyTogether()
    {
        Assert.Equal(GpuSleep.Awake, NvidiaDemand.SleepOf([new("a", 1, "auto", "suspended"), new("b", 2, "auto", "active")]));
        Assert.Equal(GpuSleep.Asleep, NvidiaDemand.SleepOf([new("a", 1, "auto", "suspended"), new("b", 2, "auto", "suspended")]));
        Assert.Equal(GpuSleep.Unmanaged, NvidiaDemand.SleepOf([]));
    }

    [Fact]
    public void ThePowerStateIsReadForNvidiaDisplayControllersOnly()
    {
        var root = Directory.CreateTempSubdirectory("phonebox-pci-").FullName;
        try
        {
            Device(root, "0000-00-02.0", "0x8086", "0x030000", "0xa7a0", "auto", "active");        // Intel integrated
            Device(root, "0000-01-00.0", "0x10de", "0x030000", "0x28a1", "auto", "suspended");     // the GeForce
            Device(root, "0000-01-00.1", "0x10de", "0x040300", "0x22be", "auto", "suspended");     // its HDMI audio
            var card = Assert.Single(NvidiaDemand.ReadPm(root));
            Assert.Equal(new NvidiaPm("0000-01-00.0", 0x28a1, "auto", "suspended"), card);
            Assert.Empty(NvidiaDemand.ReadPm(Path.Combine(root, "missing")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void Device(string root, string address, string vendor, string cls, string device, string control, string status)
    {
        var dev = Directory.CreateDirectory(Path.Combine(root, address, "power")).Parent!.FullName;
        File.WriteAllText(Path.Combine(dev, "vendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(dev, "class"), cls + "\n");
        File.WriteAllText(Path.Combine(dev, "device"), device + "\n");
        File.WriteAllText(Path.Combine(dev, "power", "control"), control + "\n");
        File.WriteAllText(Path.Combine(dev, "power", "runtime_status"), status + "\n");
    }

    [Fact]
    public void ASleepingCardKeepsItsNameAndFixedFactsWithoutLiveValuesOrMemory()
    {
        var awake = new GpuInfo("NVIDIA GeForce RTX 4050 Laptop GPU", Util: 3, Temp: 52, Power: 9, PowerLimit: 60,
            VramUsed: 0.4, VramTotal: 6, Fan: null, Clock: 1200, Vendor: "nvidia", Source: "nvidia-smi", MemClock: 6000, Driver: "580.1");
        var g = Assert.Single(NvidiaDemand.Asleep([awake], []));
        Assert.Equal("NVIDIA GeForce RTX 4050 Laptop GPU", g.Name);
        Assert.Null(g.VramTotal);                            // "0 / 6 GB" would read as memory in use
        Assert.Equal<double?>(60, g.PowerLimit);
        Assert.Equal("580.1", g.Driver);
        Assert.Equal("nvidia", g.Vendor);
        Assert.Equal<double?>(0, g.Util);
        Assert.Null(g.Temp);
        Assert.Null(g.Power);
        Assert.Null(g.VramUsed);
        Assert.Null(g.Clock);
        Assert.Null(g.MemClock);
        Assert.Equal("sysfs", g.Source);
    }

    [Fact]
    public void BeforeAnyReadingASleepingCardIsNamedFromPciIds()
    {
        var ids = Path.GetTempFileName();
        try
        {
            File.WriteAllText(ids, "10de  NVIDIA Corporation\n\t28a1  AD107M [GeForce RTX 4050 Max-Q / Mobile]\n10df  Other\n");
            var named = Assert.Single(NvidiaDemand.Asleep(null, [new("0000:01:00.0", 0x28a1, "auto", "suspended")], ids));
            Assert.Equal("NVIDIA GeForce RTX 4050 Max-Q / Mobile", named.Name);
            Assert.Equal<double?>(0, named.Util);
            Assert.False(named.Integrated);
            var unknown = Assert.Single(NvidiaDemand.Asleep([], [new("0000:01:00.0", 0x9999, "auto", "suspended")], ids));
            Assert.Equal("NVIDIA GPU", unknown.Name);
        }
        finally { File.Delete(ids); }
    }

    [Fact]
    public void ALockedPciDatabaseStillReportsTheSleepingCard()
    {
        var ids = Path.GetTempFileName();
        try
        {
            using var locked = File.Open(ids, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var card = Assert.Single(NvidiaDemand.Asleep(null, [new("0000:01:00.0", 0x28a1, "auto", "suspended")], ids));
            Assert.Equal("NVIDIA GPU", card.Name);
            Assert.Equal("sysfs", card.Source);
        }
        finally { File.Delete(ids); }
    }

    private static GpuInfo Card(double? util) => new("NVIDIA GeForce RTX 4050 Laptop GPU", util, 50, 5, 60, 0.3, 6, null, 300);

    [Fact]
    public void TheStreamStopsAfterTenIdleReadingsInARow()
    {
        var idle = new NvidiaIdle();
        for (var i = 1; i < 10; i++) Assert.False(idle.Reading([Card(0)], i * 1000));
        Assert.False(idle.Reading([Card(7)], 10_000));     // in use: counting starts over
        for (var i = 1; i < 10; i++) Assert.False(idle.Reading([Card(0)], 10_000 + i * 1000));
        Assert.True(idle.Reading([Card(0)], 20_000));
    }

    [Fact]
    public void ACardWithoutALoadReadingCountsAsIdle()
    {
        var idle = new NvidiaIdle(idleReadings: 2);
        Assert.False(idle.Reading([Card(null)], 0));
        Assert.True(idle.Reading([Card(null)], 1000));
        Assert.False(new NvidiaIdle(idleReadings: 1).Reading([], 0));   // no reading at all is not idle
    }

    [Fact]
    public void AGpuThatStayedAwakeIsReadWithoutPausesForAWhile()
    {
        var idle = new NvidiaIdle(idleReadings: 2, retryAfter: TimeSpan.FromMinutes(5));
        idle.StayedAwake(nowMs: 0);
        Assert.False(idle.Reading([Card(0)], 1000));
        Assert.False(idle.Reading([Card(0)], 2000));        // idle, but held by another client: keep reading
        Assert.False(idle.Reading([Card(0)], 299_000));
        Assert.True(idle.Reading([Card(0)], 300_000));       // five minutes on: try again
    }

    [Fact]
    public void OnlyAPanelsReadCountsAsTheGpuBeingRead()
    {
        using var monitor = new SystemMonitor(NullLogger<SystemMonitor>.Instance);
        monitor.Snapshot(); // what the rules read: not a panel
        Assert.False(monitor.PanelReading);
        monitor.Read();
        Assert.True(monitor.PanelReading);
    }

    // #1620: a computer without nvidia-smi tried it every 10 s while a GPU widget was on screen
    [Fact]
    public void AMissingNvidiaSmiIsTriedAgainOnlyAfterTenMinutes()
    {
        long now = 0;
        var retry = new NvidiaRetry(() => now);
        Assert.True(retry.Due(false));
        retry.Failed(new System.ComponentModel.Win32Exception(2)); // the file is not there
        Assert.True(retry.Missing);
        now += NvidiaRetry.FailedMs;
        Assert.False(retry.Due(false));
        now = NvidiaRetry.MissingMs - 1;
        Assert.False(retry.Due(false));
        now = NvidiaRetry.MissingMs;
        Assert.True(retry.Due(false));
    }

    [Fact]
    public void AnyOtherFailureKeepsTheShortWait()
    {
        long now = 0;
        var retry = new NvidiaRetry(() => now);
        retry.Failed(new System.ComponentModel.Win32Exception(5)); // access denied: it is there
        Assert.False(retry.Missing);
        now = NvidiaRetry.FailedMs - 1;
        Assert.False(retry.Due(false));
        now = NvidiaRetry.FailedMs;
        Assert.True(retry.Due(false));
        retry.Failed(null); // it started and then ended
        Assert.False(retry.Due(false));
        now += NvidiaRetry.FailedMs;
        Assert.True(retry.Due(false));
    }

    [Fact]
    public void AnNvidiaAdapterAppearingEndsTheLongWait()
    {
        long now = 0;
        var retry = new NvidiaRetry(() => now);
        Assert.True(retry.Due(false));
        retry.Failed(new System.ComponentModel.Win32Exception(2));
        now = 1000;
        Assert.False(retry.Due(false));
        Assert.True(retry.Due(true)); // the OS lists an NVIDIA adapter now (an eGPU, a driver installed)
    }

    [Fact]
    public void AnNvidiaAdapterListedAllAlongDoesNotShortenTheWait()
    {
        long now = 0;
        var retry = new NvidiaRetry(() => now);
        Assert.True(retry.Due(true));
        retry.Failed(new System.ComponentModel.Win32Exception(2));
        now = 1000;
        Assert.False(retry.Due(true));
        Assert.False(retry.Due(true));
    }

    [Fact]
    public void AReadingResetsTheWait()
    {
        long now = 0;
        var retry = new NvidiaRetry(() => now);
        retry.Failed(new System.ComponentModel.Win32Exception(2));
        retry.Succeeded();
        Assert.False(retry.Missing);
        Assert.True(retry.Due(false));
    }

    [Fact]
    public void StartingAProgramThatIsNotThereReadsAsMissing()
    {
        var error = Assert.ThrowsAny<System.ComponentModel.Win32Exception>(() =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("phonebox-no-such-tool-" + Guid.NewGuid().ToString("N"))
            { UseShellExecute = false, WorkingDirectory = AppPaths.NeutralCwd }));
        Assert.True(NvidiaRetry.IsMissing(error));
    }
}
