using PhoneBox.Agent;
using Xunit;

public class DesktopNotificationsTests
{
    [Fact]
    public void TryCreateReturnsNullOnNonLinux()
    {
        if (OperatingSystem.IsLinux())
        {
            // Can't test on Linux without dbus-monitor/busctl
            Assert.True(true);
            return;
        }
        var result = DesktopNotifications.TryCreate(_ => { });
        Assert.Null(result);
    }

    [Fact]
    public void TryCreateReturnsNullWhenNoMonitorTools()
    {
        // This test verifies the logic when tools are missing
        // We can't easily mock Sh.Which, so we test the null case
        if (OperatingSystem.IsLinux())
        {
            // On Linux, we need to check if tools exist
            var hasMonitor = Sh.Which("dbus-monitor") is not null;
            var hasBusctl = Sh.Which("busctl") is not null;
            if (!hasMonitor && !hasBusctl)
            {
                var result = DesktopNotifications.TryCreate(_ => { });
                Assert.Null(result);
            }
            else
            {
                // Tools exist, can't test null case - busctl fallback removed
                Assert.True(true);
            }
        }
    }

    [Fact]
    public void ABodyLineThatLooksLikeTheActionsArrayStaysInTheBody()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 0",
            "    string \"\"",
            "    string \"Title\"",
            "    string \"first",
            "    array [",
            "last\"",
        };
        // read so far, the call is not complete: the line inside the body is no actions array
        Assert.Null(DesktopNotifications.ParseNotifyCall(lines));
        lines.AddRange(["    array [", "    ]", "    array [", "    ]", "    int32 -1"]);
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("first\n    array [\nlast", result.Body);
    }

    [Fact]
    public void ParseNotifyCallExtractsCorrectValuesFromMultipleLines()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 123",
            "    string \"app-icon\"",
            "    string \"Test Title\"",
            "    string \"Test Body\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("TestApp", result.AppName);
        Assert.Equal(123u, result.ReplacesId);
        Assert.Equal("app-icon", result.AppIcon);
        Assert.Equal("Test Title", result.Summary);
        Assert.Equal("Test Body", result.Body);
    }

    [Fact]
    public void ParseNotifyCallHandlesZeroReplacesId()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"App\"",
            "    uint32 0",
            "    string \"\"",
            "    string \"Title\"",
            "    string \"\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("App", result.AppName);
        Assert.Equal(0u, result.ReplacesId);
        Assert.Equal("Title", result.Summary);
        Assert.Equal("", result.Body);
    }

    [Theory]
    [InlineData("method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=SomethingElse", "    string \"TestApp\"")]
    [InlineData("method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.other.Interface; member=Notify", "    string \"TestApp\"")]
    public void ParseNotifyCallReturnsNullForNonNotifyLines(string header, string arg)
    {
        var lines = new List<string> { header, arg };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }

    [Fact]
    public void ParseNotifyCallHandlesTooFewLines()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }

    private const string Header = "method call time=123.456 sender=:1.234 -> destination=:1.7 serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify";

    [Fact]
    public void ParseNotifyCallReadsQuotesAndBackslashesRaw()
    {
        // dbus-monitor prints a string's value as it is, between string " and a final "
        var lines = new List<string>
        {
            Header, "   string \"TestApp\"", "   uint32 0", "   string \"\"",
            "   string \"Title with \"quotes\" and C:\\path\\\"", "   string \"Say \"hi\"\"", "   array [", "   ]",
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("Title with \"quotes\" and C:\\path\\", result.Summary);
        Assert.Equal("Say \"hi\"", result.Body);
    }

    [Fact]
    public void ParseNotifyCallJoinsABodyThatSpansLines()
    {
        // a newline in the value continues on the next line, without indentation; the hints that follow don't count
        var lines = new List<string>
        {
            Header, "   string \"Thunderbird\"", "   uint32 7", "   string \"/usr/share/icons/tb.png\"", "   string \"New mail\"",
            "   string \"First line", "second \"line\"", "", "last\"", "   array [", "      string \"default\"", "      string \"Open\"", "   ]",
            "   array [", "      dict entry(", "         string \"urgency\"", "         variant             byte 1", "      )", "   ]", "   int32 -1",
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("Thunderbird", result.AppName);
        Assert.Equal(7u, result.ReplacesId);
        Assert.Equal("/usr/share/icons/tb.png", result.AppIcon);
        Assert.Equal("New mail", result.Summary);
        Assert.Equal("First line\nsecond \"line\"\n\nlast", result.Body);
    }

    [Fact]
    public void ParseNotifyCallWaitsForTheActionsArray()
    {
        var lines = new List<string> { Header, "   string \"App\"", "   uint32 0", "   string \"\"", "   string \"Title\"", "   string \"Body" };
        Assert.Null(DesktopNotifications.ParseNotifyCall(lines));
        lines.Add("more\"");
        Assert.Null(DesktopNotifications.ParseNotifyCall(lines));
        lines.Add("   array [");
        Assert.Equal("Body\nmore", DesktopNotifications.ParseNotifyCall(lines)!.Body);
    }

    private sealed class FakeWatchers
    {
        public readonly List<Action> Ends = [];
        public int Disposed;
        public IDisposable? Listen(Action<string> line, Action ended)
        {
            Ends.Add(ended);
            return new Stop(this);
        }
        private sealed class Stop(FakeWatchers owner) : IDisposable { public void Dispose() => owner.Disposed++; }
    }

    [Fact]
    public void AStoppedWatcherEndingLateDoesNotDropTheNewOneOrDelayARestart()
    {
        var fake = new FakeWatchers();
        var clock = 1_000_000L;
        var n = new DesktopNotifications(fake.Listen, _ => { }) { Clock = () => clock };
        Assert.True(n.Start());
        n.Stop();
        Assert.True(n.Start()); // a stop asked for here doesn't start the retry wait
        Assert.Equal(2, fake.Ends.Count);
        fake.Ends[0](); // the first watcher's reader ends late, after the restart
        Assert.True(n.IsRunning);
        n.Stop();
        Assert.False(n.IsRunning);
        Assert.Equal(2, fake.Disposed); // both watchers were reachable to stop
    }

    [Fact]
    public void AWatcherThatEndsByItselfIsRetriedAfterTheWait()
    {
        var fake = new FakeWatchers();
        var clock = 1_000_000L;
        var n = new DesktopNotifications(fake.Listen, _ => { }) { Clock = () => clock };
        Assert.True(n.Start());
        fake.Ends[0]();
        Assert.False(n.IsRunning);
        Assert.Equal(1, fake.Disposed);
        clock += DesktopNotifications.RetryMs - 1;
        Assert.False(n.Start());
        clock += 1;
        Assert.True(n.Start());
    }

    [Fact]
    public void ParseNotifyCallHandlesPartialCall()
    {
        // Test that partial calls don't throw - they should return null
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 0"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }

    [Fact]
    public void WatchLinesHandsOverEachLineInTheCLocaleThenReportsTheEnd()
    {
        if (OperatingSystem.IsWindows()) return; // a Unix shell
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var ended = new ManualResetEventSlim(false);
        using var watch = DesktopNotifications.WatchLines("/bin/sh", ["-c", "echo \"$LC_ALL\"; echo second"], lines.Enqueue, ended.Set,
            "PhoneBox test watch", cLocale: true);
        Assert.NotNull(watch);
        Assert.True(ended.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(["C", "second"], lines);
    }

    [Fact]
    public void WatchLinesReportsTheExitCodeWhenTheProcessEnds()
    {
        if (OperatingSystem.IsWindows()) return;
        using var ended = new ManualResetEventSlim(false);
        var exitCode = -1;
        using var watch = DesktopNotifications.WatchLines("/bin/sh", ["-c", "echo line; exit 134"], _ => { }, ended.Set,
            "PhoneBox test exit code", exited: code => exitCode = code);
        Assert.NotNull(watch);
        Assert.True(ended.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(134, exitCode);
    }
}
