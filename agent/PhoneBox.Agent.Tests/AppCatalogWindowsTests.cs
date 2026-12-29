using Xunit;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
#endif

namespace PhoneBox.Agent.Tests;

public sealed class AppCatalogWindowsTests
{
    [Fact]
    public void MediaIconIndexKeepsIdentitiesDistinctAndSkipsAmbiguousNames()
    {
        var icons = AppCatalog.MediaIconIndex([new("a", "Browser", "Edge"), new("b", "browser", "Chrome"),
            new("c", "Player", "Player!App"), new("d", "VLC media player", @"C:\VideoLAN\vlc.exe"),
            new("e", "Player A", @"C:\A\play.exe"), new("f", "Player B", @"C:\B\play.exe")]);
        Assert.Equal("a", icons["id:EDGE"]);
        Assert.Equal("b", icons["id:Chrome"]);
        Assert.Null(icons["name:Browser"]);
        Assert.Equal("c", icons["name:player"]);
        Assert.Equal("d", icons["exe:VLC.exe"]);
        Assert.Null(icons["exe:play.exe"]);
    }

    [Fact]
    public async Task BusyMediaWorkerDoesNotBlockTheCatalog()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var busy = Task.Run(() => StaWorker.Media.Invoke(() =>
        {
            started.SetResult();
            return release.Wait(15_000);
        }, 20_000));
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, StaWorker.Catalog.Invoke(() => 1, 2000));
            Assert.Throws<TimeoutException>(() => StaWorker.Media.Invoke(() => 2, 50));
        }
        finally
        {
            release.Set();
            await busy;
        }
    }

#if WINDOWS
    [Fact]
    public async Task MediaPollsShareOneDiscoveryAndDoNotWarmTheWholeCatalog()
    {
        var shell = new FakeWindowsAppsShell([new("Player", "Player!App"), new("play", @"C:\A\play.exe"),
            new("Other", @"C:\B\play.exe")]);
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        { WindowsShell = shell, Roots = [] };
        DeckMedia[] players = [new("Player!App", "Music", "Track", true, 0, 1000, true, false, false, false, "None"),
            new("play.exe", "play", "", false, 0, 0, false, false, false, false, "None")];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (catalog.WithMediaIcons(players)[0].IconId is null) await Task.Delay(10, timeout.Token);
        var icons = catalog.WithMediaIcons(players);
        Assert.Equal(AppCatalog.IdOf("windows:Player!App"), icons[0].IconId);
        Assert.Null(icons[1].IconId);
        Assert.Equal(1, shell.Scans);
        Assert.Equal(0, shell.IconCalls);
        await catalog.IconAsync(icons[0].IconId!, timeout.Token);
        Assert.Equal(1, shell.IconCalls);
        Assert.Equal(3, catalog.List().Count);
        while (shell.IconCalls < 3) await Task.Delay(10, timeout.Token);
        Assert.Equal(1, shell.Scans);
    }

    [Fact]
    public async Task ColdAppListJoinsPendingMediaDiscovery()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var limit = TimeSpan.FromSeconds(10);
        var shell = new FakeWindowsAppsShell([new("Player", "Player!App")])
        {
            OnScan = () => { started.TrySetResult(); release.Wait(limit); }
        };
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        { WindowsShell = shell, Roots = [] };
        catalog.WithMediaIcons([]);
        await started.Task.WaitAsync(limit);
        var unblock = Task.Run(async () => { await Task.Delay(100); release.Set(); });
        Assert.Single(catalog.List());
        await unblock;
        Assert.Equal(1, shell.Scans);
    }

    [Fact]
    public async Task NewCatalogWarmsAfterPreviousConversionFinishesWithoutAnotherListCall()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var warmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromSeconds(10);
        using var release = new ManualResetEventSlim();
        var apps = new List<WindowsShellApp> { new("First", "First!App") };
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        {
            WindowsShell = new FakeWindowsAppsShell(apps), Roots = [],
            Converter = app =>
            {
                if (app.Name == "First")
                {
                    started.TrySetResult();
                    release.Wait(limit);
                }
                else if (app.Name == "Second") warmed.TrySetResult();
                return [1];
            }
        };
        Assert.Single(catalog.List());
        try
        {
            await started.Task.WaitAsync(limit);
            apps.Add(new("Second", "Second!App"));
            catalog.Rescan();
            Assert.Equal(2, catalog.List().Count);
            Assert.False(warmed.Task.IsCompleted);
        }
        finally { release.Set(); }
        await warmed.Task.WaitAsync(limit);
    }

    [Fact]
    public void ProductionNativeBitmapToPngPreservesTransparentCorner()
    {
        var dc = NativeGdi.CreateCompatibleDC(nint.Zero);
        Assert.NotEqual(nint.Zero, dc);
        nint pixels = 0;
        var bmi = new NativeGdi.BITMAPINFOHEADER
        {
            biSize = 40,
            biWidth = 2,
            biHeight = 2,
            biPlanes = 1,
            biBitCount = 32
        };
        var bitmap = NativeGdi.CreateDIBSection(dc, ref bmi, 0, out pixels, nint.Zero, 0);
        Assert.NotEqual(nint.Zero, bitmap);
        var old = NativeGdi.SelectObject(dc, bitmap);
        try
        {
            var bgra = new byte[] { 0, 0, 0, 0, 255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 255 };
            Marshal.Copy(bgra, 0, pixels, bgra.Length);
            var getObject = new NativeGdi.BITMAP();
            Assert.NotEqual(0, NativeGdi.GetObject(bitmap, Marshal.SizeOf(getObject), ref getObject));
            Assert.Equal(2, getObject.width);
            Assert.Equal(2, getObject.height);
            Assert.Equal(Marshal.SizeOf(getObject), Marshal.SizeOf<WindowsBitmap.BITMAP>());
            Assert.Equal(40, Marshal.SizeOf<WindowsBitmap.BITMAPINFOHEADER>());
            var testBmi = new NativeGdi.BITMAPINFOHEADER
            {
                biSize = 40,
                biWidth = 2,
                biHeight = -2,
                biPlanes = 1,
                biBitCount = 32
            };
            var testPixels = new byte[16];
            var testResult = NativeGdi.GetDIBits(dc, bitmap, 0, 2, testPixels, ref testBmi, 0);
            Assert.NotEqual(0, testResult);
            NativeGdi.SelectObject(dc, old);
            var png = WindowsBitmap.BitmapToPng(bitmap);
            Assert.NotNull(png);
            Assert.Equal((byte)0x89, png[0]);
            Assert.Equal((byte)0x50, png[1]);
            using var decoded = new Bitmap(new MemoryStream(png));
            Assert.Equal(2, decoded.Width);
            Assert.Equal(2, decoded.Height);
            Assert.Equal(128, decoded.GetPixel(0, 0).A);
            Assert.Equal(255, decoded.GetPixel(1, 0).A);
            Assert.Equal(0, decoded.GetPixel(0, 1).A);
            Assert.Equal(255, decoded.GetPixel(1, 1).A);
        }
        finally
        {
            NativeGdi.DeleteDC(dc);
            NativeGdi.DeleteObject(bitmap);
        }
    }
#endif

    [Fact]
    public void StaWorkerSharesOneTimeoutBetweenGateWaitAndExecution()
    {
        using var blocker = new ManualResetEventSlim();
        using var release = new Releases(blocker); // a failed test must not hold the worker for the others
        using var started = new ManualResetEventSlim();
        var first = Task.Run(() => StaWorker.Catalog.Invoke(() =>
        {
            started.Set();
            blocker.Wait();
            return null;
        }, 60_000)); // as long as the test itself holds it: a busy computer must not end it
        Assert.True(started.Wait(20_000));
        Thread.Sleep(80);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() =>
        {
            Thread.Sleep(100);
            return 2;
        }, 150));
        Assert.True(sw.ElapsedMilliseconds < 10_000); // its own limit, not that of the one before it
        blocker.Set();
        Assert.Empty((System.Collections.IEnumerable)first.GetAwaiter().GetResult());
    }

    [Fact]
    public void StaWorkerTimesOutWhileWaitingAndDuringExecution()
    {
        using var blocker = new ManualResetEventSlim();
        using var release = new Releases(blocker); // a failed test must not hold the worker for the others
        using var started = new ManualResetEventSlim();
        var first = Task.Run(() => StaWorker.Catalog.Invoke(() =>
        {
            started.Set();
            blocker.Wait();
            return null;
        }, 60_000));
        Assert.True(started.Wait(20_000));
        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() => 1, 100));
        blocker.Set();
        first.GetAwaiter().GetResult();

        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() =>
        {
            Thread.Sleep(3000);
            return 1;
        }, 100));
        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() => 1, 100));
        for (var i = 0; i < 100; i++)
        {
            try { Assert.Equal(2, StaWorker.Catalog.Invoke(() => 2, 500)); return; }
            catch (TimeoutException) { Thread.Sleep(10); }
        }
        Assert.Fail("STA gate did not recover");
    }

    [Fact]
    public void StaWorkerStartupFailureReleasesGateAndRecovers()
    {
        Assert.Throws<InvalidOperationException>(() => StaWorker.Catalog.Invoke(() => 1, 100, _ => throw new InvalidOperationException()));
        Assert.Equal(2, StaWorker.Catalog.Invoke(() => 2, 20_000));
    }

    [Fact]
    public void StaWorkerConcurrentCallersCompleteSuccessfully()
    {
        var callers = Enumerable.Range(1, 8).Select(i => Task.Run(() => StaWorker.Catalog.Invoke(() => i, 20_000))).ToArray();
        Assert.All(Task.WhenAll(callers).GetAwaiter().GetResult(), value => Assert.InRange((int)value, 1, 8));
    }

    [Fact]
    public void StaWorkerDoesNotReleaseTimedOutOperationGatePrematurely()
    {
        using var blocker = new ManualResetEventSlim();
        using var release = new Releases(blocker); // a failed test must not hold the worker for the others
        using var started = new ManualResetEventSlim();
        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() =>
        {
            started.Set();
            blocker.Wait();
            return null;
        }, 50));
        Assert.True(started.Wait(20_000));
        Assert.Throws<TimeoutException>(() => StaWorker.Catalog.Invoke(() => 1, 50));
        blocker.Set();
        for (var i = 0; i < 100; i++)
        {
            try { Assert.Equal(2, StaWorker.Catalog.Invoke(() => 2, 500)); return; }
            catch (TimeoutException) { Thread.Sleep(10); }
        }
        Assert.Fail("STA gate did not recover");
    }

#if WINDOWS
    [Fact]
    public void NativeBitmapPngHasTransparentCorner()
    {
        var bgra = new byte[] { 0, 0, 0, 0, 255, 0, 0, 255 };
        var png = WindowsBitmap.PngFromBgra(bgra, 2, 1, 8, false);
        using var stream = new MemoryStream(png);
        using var image = new Bitmap(stream);
        Assert.Equal(0, image.GetPixel(0, 0).A);
    }

    [Fact]
    public void PremultipliedSemiTransparentPixelsArePreserved()
    {
        var bgra = new byte[] { 64, 32, 16, 128 };
        using var image = WindowsBitmap.BitmapFromBgra(bgra, 1, 1, 4, false);
        var bits = image.LockBits(new Rectangle(0, 0, 1, 1), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixel = new byte[4];
        try { Marshal.Copy(bits.Scan0, pixel, 0, 4); } finally { image.UnlockBits(bits); }
        Assert.Equal([64, 32, 16, 128], pixel);
    }

    [Fact]
    public void BottomUpRowsAreOrientedTopDown()
    {
        var bgra = new byte[] { 1, 2, 3, 255, 4, 5, 6, 255 };
        using var image = WindowsBitmap.BitmapFromBgra(bgra, 1, 2, 4, true);
        var bits = image.LockBits(new Rectangle(0, 0, 1, 2), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[8];
        try { Marshal.Copy(bits.Scan0, pixels, 0, 8); } finally { image.UnlockBits(bits); }
        Assert.Equal([4, 5, 6, 255, 1, 2, 3, 255], pixels);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedDiscoveryBacksOffThenRecoversBeforeNormalRefresh(bool cold)
    {
        long now = 0;
        var apps = new List<WindowsShellApp> { new("Calculator", "Calculator!App") };
        var shell = new FakeWindowsAppsShell(apps);
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        {
            WindowsShell = shell, Roots = [], WarmIcons = false, ScanClockMs = () => Interlocked.Read(ref now)
        };
        if (!cold) Assert.Single(catalog.List());
        shell.Fails = true;
        if (cold)
        {
            catalog.WithMediaIcons([]);
            Assert.Empty(catalog.List());
        }
        else catalog.Rescan();
        var scans = shell.Scans;
        Interlocked.Exchange(ref now, 9_999);
        for (var i = 0; i < 5; i++) Assert.Equal(cold ? 0 : 1, catalog.List().Count);
        Assert.Equal(scans, shell.Scans);
        apps.Add(new("Player", "Player!App"));
        shell.Fails = false;
        Interlocked.Exchange(ref now, 10_000);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (catalog.List().Count != 2) await Task.Delay(10, timeout.Token);
        Assert.Equal(scans + 1, shell.Scans);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IconFailuresAreWorkerSpecificButSuccessesAreShared(bool mediaFirst)
    {
        var calls = 0;
        byte[] png = [1, 2, 3];
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        {
            WindowsShell = new FakeWindowsAppsShell([new("Player", "Player!App")]),
            Roots = [], WarmIcons = false, Converter = _ => ++calls == 1 ? null : png
        };
        var id = Assert.Single(catalog.List()).Id;
        Assert.Null(await catalog.IconAsync(id, CancellationToken.None, mediaFirst));
        Assert.Null(await catalog.IconAsync(id, CancellationToken.None, mediaFirst));
        Assert.Equal(1, calls);
        Assert.Same(png, await catalog.IconAsync(id, CancellationToken.None, !mediaFirst));
        Assert.Same(png, await catalog.IconAsync(id, CancellationToken.None, mediaFirst));
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WindowsIconFailuresAreNegativelyCached(bool timeout)
    {
        var shell = new FakeWindowsAppsShell([new WindowsShellApp("Calculator", "Calculator!App")])
        {
            IconFailure = timeout ? new TimeoutException() : new COMException()
        };
        var catalog = new AppCatalog(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppCatalog>.Instance)
        {
            WindowsShell = shell, Roots = [], WarmIcons = false
        };
        var id = Assert.Single(catalog.List()).Id;
        Assert.Null(await catalog.IconAsync(id, CancellationToken.None));
        Assert.Null(await catalog.IconAsync(id, CancellationToken.None));
        Assert.Equal(1, shell.IconCalls);
    }
#endif

    [Fact]
    public void FailedDiscoveryPreservesCatalogButSuccessfulEmptyCatalogDoesNot()
    {
        var existing = new[] { new AppEntry("existing", "Existing", "identity") };
        Assert.Same(existing, AppCatalog.WindowsCatalogAfterDiscovery(existing, [], true));

        var initialFailure = AppCatalog.WindowsCatalogAfterDiscovery([], [], true);
        Assert.Empty(initialFailure);
        Assert.Empty(AppCatalog.WindowsCatalogAfterDiscovery(existing, [], false));
    }

    [Fact]
    public void DiscoveryRecoversAfterFailure()
    {
        var recovered = new[] { new AppEntry("recovered", "Recovered", "identity") };
        Assert.Same(recovered, AppCatalog.WindowsCatalogAfterDiscovery([], recovered, false));
    }

    [Fact]
    public void ShellNamesAndParsingIdentitiesAreExtracted()
    {
        Assert.Equal("Microsoft.WindowsCalculator_!App",
            WindowsAppCatalog.IdentityFromParsingName(@"shell:AppsFolder\Microsoft.WindowsCalculator_!App"));
        Assert.Equal("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
            WindowsAppCatalog.IdentityFromParsingName(@"::{4234D49B-0245-4DF3-B780-3893943456E1}\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"));
        Assert.Equal("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
            WindowsAppCatalog.IdentityFromParsingName(@"shell:::{4234D49B-0245-4DF3-B780-3893943456E1}\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"));
        Assert.Equal("308046B0AF4A39CB", WindowsAppCatalog.IdentityFromParsingName("308046B0AF4A39CB"));
        Assert.Equal(@"C:\Windows\System32\calc.exe",
            WindowsAppCatalog.IdentityFromParsingName(@"C:\Windows\System32\calc.exe"));
        Assert.Null(WindowsAppCatalog.IdentityFromParsingName(@"shell:AppsFolder\folder\child"));
        Assert.Null(WindowsAppCatalog.IdentityFromParsingName(@"shell:AppsFolder\"));
    }

    [Fact]
    public void InvalidIdentitiesAreRejected()
    {
        Assert.False(WindowsAppCatalog.ValidIdentity("name/child"));
        Assert.False(WindowsAppCatalog.ValidIdentity("name\\child"));
        Assert.False(WindowsAppCatalog.ValidIdentity("name\r\nchild"));
        Assert.True(WindowsAppCatalog.ValidIdentity("Contoso.App_Company!App"));
        Assert.True(WindowsAppCatalog.ValidIdentity(@"C:\app.exe"));
        Assert.False(WindowsAppCatalog.ValidIdentity("C:app"));
    }

    [Theory]
    [InlineData(@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Epic Games\Launcher\Portal\Binaries\Win32\EpicGamesLauncher.exe")]
    [InlineData(@"{01234567-89AB-CDEF-0123-456789ABCDEF}\Vendor\Product.exe")]
    public void GuidShellIdentitiesAreAccepted(string identity) =>
        Assert.True(WindowsAppCatalog.ValidIdentity(identity));

    [Theory]
    [InlineData(@"{not-a-guid}\Epic Games\EpicGamesLauncher.exe")]
    [InlineData(@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}Epic Games\EpicGamesLauncher.exe")]
    [InlineData(@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\")]
    public void MalformedGuidShellIdentitiesAreRejected(string identity) =>
        Assert.False(WindowsAppCatalog.ValidIdentity(identity));

    [Theory]
    [InlineData("Chrome")]
    [InlineData("Brave.FEPKZEXN34V6L3ZTEJQQPCCMDI")]
    [InlineData("Microsoft.AutoGenerated.{01234567-89AB-CDEF-0123-456789ABCDEF}")]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData("308046B0AF4A39CB")]
    [InlineData("308046B0AF4A39CB;PrivateBrowsingAUMID")]
    public void RuntimeDiscoveredBareIdentitiesAreAccepted(string identity) =>
        Assert.Equal(identity, WindowsAppCatalog.IdentityFromParsingName(identity));

    [Theory]
    [InlineData(@"C:\Riot Games\Riot Client\RiotClientServices.exe")]
    [InlineData(@"C:\Users\name\App.exe")]
    [InlineData(@"C:\Users\name\index.html")]
    public void AbsolutePathParsingValuesRemainCatalogShellIdentities(string parsingName) =>
        Assert.Equal(parsingName, WindowsAppCatalog.IdentityFromParsingName(parsingName));

    [Fact]
    public void EntriesAreDeduplicatedAndMissingValuesAreIgnored()
    {
        var apps = WindowsAppCatalog.Normalize([
            new WindowsShellApp("Calculator", "Microsoft.WindowsCalculator_!App"),
            new WindowsShellApp("Duplicate", "Microsoft.WindowsCalculator_!App"),
            new WindowsShellApp("Duplicate case", "microsoft.windowscalculator_!app"),
            new WindowsShellApp("", "missing-name"),
            new WindowsShellApp("Missing identity", ""),
        ]);

        var app = Assert.Single(apps);
        Assert.Equal("Calculator", app.Name);
        Assert.Equal("Microsoft.WindowsCalculator_!App", app.AppUserModelId);
    }

    [Fact]
    public void AgentIdsAreStable()
    {
        var one = AppCatalog.IdOf("windows:Microsoft.WindowsCalculator_!App");
        var two = AppCatalog.IdOf("windows:Microsoft.WindowsCalculator_!App");
        Assert.Equal(one, two);
        Assert.Equal(16, one.Length);
    }

    [Fact]
    public void ValidAgentIdResolvesAndUnknownIdLaunchesNothing()
    {
        var shell = new FakeWindowsAppsShell([
            new WindowsShellApp("Calculator", "Microsoft.WindowsCalculator_!App"),
        ]);
        var id = AppCatalog.IdOf("windows:Microsoft.WindowsCalculator_!App");

        Assert.True(WindowsAppCatalog.TryLaunch(shell, shell.Apps, id));
        Assert.Equal("Microsoft.WindowsCalculator_!App", Assert.Single(shell.Launched));
        Assert.False(WindowsAppCatalog.TryLaunch(shell, shell.Apps, "unknown"));
        Assert.Single(shell.Launched);
    }

    [Fact]
    public void UnknownAgentIdNeverCallsShellLaunch()
    {
        var shell = new FakeWindowsAppsShell([
            new WindowsShellApp("Calculator", "Microsoft.WindowsCalculator_!App"),
        ]);
        Assert.False(WindowsAppCatalog.TryLaunch(shell, shell.Apps, @"C:\Windows\System32\calc.exe"));
        Assert.Empty(shell.Launched);
    }

    [Fact]
    public void ShellIconFailureIsNull()
    {
        var shell = new FakeWindowsAppsShell([
            new WindowsShellApp("Calculator", "Microsoft.WindowsCalculator_!App"),
        ]);
        Assert.Null(shell.Icon("Microsoft.WindowsCalculator_!App"));
    }

    private sealed class Releases(ManualResetEventSlim blocker) : IDisposable { public void Dispose() => blocker.Set(); }

    private sealed class FakeWindowsAppsShell(IReadOnlyList<WindowsShellApp> apps) : IWindowsAppsShell
    {
        internal IReadOnlyList<WindowsShellApp> Apps { get; } = apps;
        internal List<string> Launched { get; } = [];

        internal bool Fails { get; set; }
        internal Action? OnScan { get; init; }
        private int _scans;
        internal int Scans => Volatile.Read(ref _scans);
        public IReadOnlyList<WindowsShellApp> Discover()
        {
            Interlocked.Increment(ref _scans);
            OnScan?.Invoke();
            return Fails ? throw new TimeoutException() : Apps;
        }
        internal Exception? IconFailure { get; init; }
        private int _iconCalls;
        internal int IconCalls => Volatile.Read(ref _iconCalls);
        public byte[]? Icon(string appUserModelId)
        {
            Interlocked.Increment(ref _iconCalls);
            if (IconFailure is not null) throw IconFailure;
            return null;
        }
        public bool Launch(string appUserModelId)
        {
            Launched.Add(appUserModelId);
            return true;
        }
    }

#if WINDOWS
    private static class NativeGdi
    {
        [DllImport("gdi32.dll")] internal static extern nint CreateCompatibleDC(nint hdc);
        [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DeleteDC(nint hdc);
        [DllImport("gdi32.dll")] internal static extern nint SelectObject(nint hdc, nint hgdiobj);
        [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DeleteObject(nint ho);
        [DllImport("gdi32.dll")]         internal static extern nint CreateDIBSection(nint hdc, ref BITMAPINFOHEADER bmi, uint usage, out nint bits, nint section, uint offset);
        [DllImport("gdi32.dll")] internal static extern int GetObject(nint h, int c, ref BITMAP pv);
        [DllImport("gdi32.dll")] internal static extern int GetDIBits(nint hdc, nint hbmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAP
        {
            public int type;
            public int width;
            public int height;
            public int widthBytes;
            public short planes;
            public short bits;
            public nint bitsPointer;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }
    }
#endif
}
