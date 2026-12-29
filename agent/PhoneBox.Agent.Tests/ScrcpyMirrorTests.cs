using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class ScrcpyMirrorTests
{
    [Fact]
    public void RouteIsOnlyReachableFromThisComputer()
    {
        Assert.False(Lan.AllowedOverLan(new PathString("/api/adb/mirror")));
        Assert.False(UsbLink.Allowed("POST", new PathString("/api/adb/mirror")));
        Assert.False(UsbLink.Allowed("GET", new PathString("/api/adb/mirror")));
    }

    [Fact]
    public void BuildStartInfoUsesArgumentListNoShellAndPassesAdbEnv()
    {
        var psi = ScrcpyMirror.BuildStartInfo("/opt/homebrew/bin/scrcpy", "R5CT0XYZ", "/opt/homebrew/bin/adb");

        Assert.Equal("/opt/homebrew/bin/scrcpy", psi.FileName);
        Assert.False(psi.UseShellExecute);
        Assert.True(psi.CreateNoWindow);
        Assert.True(psi.RedirectStandardOutput);
        Assert.True(psi.RedirectStandardError);
        Assert.Equal(["-s", "R5CT0XYZ"], psi.ArgumentList);
        Assert.Equal("/opt/homebrew/bin/adb", psi.Environment["ADB"]);
    }

    [Fact]
    public void BuildStartInfoLeavesAdbEnvUnsetWhenAdbIsMissing()
    {
        var psi = ScrcpyMirror.BuildStartInfo("/usr/bin/scrcpy", "R5CT0XYZ", null);

        Assert.Equal(["-s", "R5CT0XYZ"], psi.ArgumentList);
        Assert.False(psi.Environment.ContainsKey("ADB"));
    }

    [Fact]
    public void ResolveSerialPrefersUsbOverWifiAndRejectsRawSerials()
    {
        var attached = new[] { "192.168.1.20:41000", "R5CT0XYZ" };
        var entries = new[]
        {
            new DeviceEntry("192.168.1.20:41000", ["192.168.1.20:41000"], "Pixel", "Pixel 8", "HW12345"),
            new DeviceEntry("R5CT0XYZ", ["R5CT0XYZ"], "Pixel", "Pixel 8", "HW12345"),
        };

        // Device id known to UsbLink: prefers USB over Wi-Fi
        var resolved = ScrcpyMirror.ResolveSerial(
            "phoneId1",
            attached,
            entries,
            id => id == "phoneId1" ? ["192.168.1.20:41000", "R5CT0XYZ"] : []);
        Assert.Equal("R5CT0XYZ", resolved);

        // Remembered phone hwSerial: prefers USB over Wi-Fi
        Assert.Equal("R5CT0XYZ", ScrcpyMirror.ResolveSerial("HW12345", attached, entries, _ => []));

        // Raw ADB serial is never accepted directly when it does not match a known id or hwSerial
        Assert.Null(ScrcpyMirror.ResolveSerial("R5CT0XYZ", attached, entries, _ => []));
        Assert.Null(ScrcpyMirror.ResolveSerial("192.168.1.20:41000", attached, entries, _ => []));

        // Combines candidates from all sources before picking: USB from entries beats Wi-Fi from serialsForDevice
        Assert.Equal("R5CT0XYZ", ScrcpyMirror.ResolveSerial(
            "HW12345",
            attached,
            entries,
            id => id == "HW12345" ? ["192.168.1.20:41000"] : []));

        // Uses known attached hardware serial mapping even when DeviceEntry.Hw has not been read yet
        var uncachedEntries = new[] { new DeviceEntry("R5CT0XYZ", ["R5CT0XYZ"], null, null, null) };
        Assert.Equal("R5CT0XYZ", ScrcpyMirror.ResolveSerial(
            "HW12345",
            ["R5CT0XYZ"],
            uncachedEntries,
            _ => [],
            id => id == "HW12345" ? ["R5CT0XYZ"] : []));
    }

    [Fact]
    public async Task MissingProgramReturnsMissingErrorWithoutStartingAnything()
    {
        var started = false;
        var outcome = await ScrcpyMirror.StartAsync(
            "HW12345",
            ["R5CT0XYZ"],
            [new DeviceEntry("R5CT0XYZ", ["R5CT0XYZ"], "Pixel", "Pixel 8", "HW12345")],
            _ => [],
            () => "/usr/bin/adb",
            NullLogger.Instance,
            CancellationToken.None,
            findProgram: () => null,
            startProcess: _ => { started = true; return null; });

        Assert.False(outcome.Ok);
        Assert.Equal("missing", outcome.ErrorKind);
        Assert.False(started);
    }

    [Fact]
    public async Task UnknownIdReturnsUnknownErrorWithoutStartingAnything()
    {
        var started = false;
        var outcome = await ScrcpyMirror.StartAsync(
            "doesNotExist",
            ["R5CT0XYZ"],
            [new DeviceEntry("R5CT0XYZ", ["R5CT0XYZ"], "Pixel", "Pixel 8", "HW12345")],
            _ => [],
            () => "/usr/bin/adb",
            NullLogger.Instance,
            CancellationToken.None,
            findProgram: () => "/usr/bin/scrcpy",
            startProcess: _ => { started = true; return null; });

        Assert.False(outcome.Ok);
        Assert.Equal("unknown", outcome.ErrorKind);
        Assert.False(started);
    }

    [Fact]
    public async Task StartAsyncPassesExpectedArgumentListAndAdbEnvironment()
    {
        ProcessStartInfo? captured = null;
        var outcome = await ScrcpyMirror.StartAsync(
            "phoneId1",
            ["R5CT0XYZ"],
            [],
            id => id == "phoneId1" ? ["R5CT0XYZ"] : [],
            () => "/custom/bin/adb",
            NullLogger.Instance,
            CancellationToken.None,
            findProgram: () => "/custom/bin/scrcpy",
            startProcess: psi =>
            {
                captured = psi;
                return null;
            });

        Assert.False(outcome.Ok);
        Assert.NotNull(captured);
        Assert.Equal("/custom/bin/scrcpy", captured!.FileName);
        Assert.False(captured.UseShellExecute);
        Assert.Equal(["-s", "R5CT0XYZ"], captured.ArgumentList);
        Assert.Equal("/custom/bin/adb", captured.Environment["ADB"]);
    }

    [Fact]
    public async Task ImmediateFailureReportsLastLineOfError()
    {
        if (OperatingSystem.IsWindows()) return;

        var outcome = await ScrcpyMirror.StartAsync(
            "phoneId1",
            ["R5CT0XYZ"],
            [],
            id => id == "phoneId1" ? ["R5CT0XYZ"] : [],
            () => "/usr/bin/adb",
            NullLogger.Instance,
            CancellationToken.None,
            findProgram: () => "/usr/bin/scrcpy",
            startProcess: _ =>
            {
                var sh = new ProcessStartInfo("/bin/sh");
                sh.ArgumentList.Add("-c");
                sh.ArgumentList.Add("echo 'first line' >&2; echo 'ERROR: Device unauthorized' >&2; exit 1");
                sh.UseShellExecute = false;
                sh.RedirectStandardOutput = true;
                sh.RedirectStandardError = true;
                return Process.Start(sh);
            },
            startupGrace: TimeSpan.FromSeconds(2));

        Assert.False(outcome.Ok);
        Assert.Equal("failed", outcome.ErrorKind);
        Assert.Equal("ERROR: Device unauthorized", outcome.Error);
    }

    [Theory]
    [InlineData("line 1\nlast error\n\n", "stdout line", "last error")]
    [InlineData("", "stdout only\n", "stdout only")]
    [InlineData("  \n ", "  ", null)]
    public void LastLinePicksLastNonEmptyErrorOrOutputLine(string err, string output, string? expected) =>
        Assert.Equal(expected, ScrcpyMirror.LastLine(err, output));

    [Fact]
    public async Task SessionEndingReturnsFailedWithoutStartingScrcpy()
    {
        var started = false;
        var outcome = await ScrcpyMirror.StartAsync(
            "HW12345",
            ["R5CT0XYZ"],
            [new DeviceEntry("R5CT0XYZ", ["R5CT0XYZ"], "Pixel", "Pixel 8", "HW12345")],
            _ => [],
            () => "/usr/bin/adb",
            NullLogger.Instance,
            CancellationToken.None,
            findProgram: () => "/usr/bin/scrcpy",
            startProcess: _ => { started = true; return null; },
            sessionEnding: () => true);

        Assert.False(outcome.Ok);
        Assert.Equal("failed", outcome.ErrorKind);
        Assert.False(started);
    }

    [Fact]
    public async Task RequestCancellationAfterStartDoesNotAbortRunningProcessWait()
    {
        if (OperatingSystem.IsWindows()) return;

        using var cts = new CancellationTokenSource();
        var outcome = await ScrcpyMirror.StartAsync(
            "phoneId1",
            ["R5CT0XYZ"],
            [],
            id => id == "phoneId1" ? ["R5CT0XYZ"] : [],
            () => "/usr/bin/adb",
            NullLogger.Instance,
            cts.Token,
            findProgram: () => "/usr/bin/scrcpy",
            startProcess: _ =>
            {
                var sh = new ProcessStartInfo("/bin/sh");
                sh.ArgumentList.Add("-c");
                sh.ArgumentList.Add("sleep 0.2; echo 'late failure' >&2; exit 1");
                sh.UseShellExecute = false;
                sh.RedirectStandardOutput = true;
                sh.RedirectStandardError = true;
                var proc = Process.Start(sh);
                cts.Cancel();
                return proc;
            },
            startupGrace: TimeSpan.FromSeconds(2));

        Assert.False(outcome.Ok);
        Assert.Equal("failed", outcome.ErrorKind);
        Assert.Equal("late failure", outcome.Error);
    }
}
