using Xunit;
using static PhoneBox.Agent.SessionWindow;

namespace PhoneBox.Agent.Tests;

/// <summary>Finding the window an AI session runs in, from its process (#1164).</summary>
public class SessionWindowTests
{
    private static readonly DateTime T = new(2026, 12, 25, 12, 0, 0);
    private static Dictionary<int, Proc> Procs(params (int Pid, int Parent, string Name, int Min)[] all) =>
        all.ToDictionary(p => p.Pid, p => new Proc(p.Parent, p.Name, p.Min < 0 ? null : T.AddMinutes(p.Min)));

    [Fact]
    public void TheTerminalAboveTheShellIsFound()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "WindowsTerminal", 1), (11, 10, "pwsh", 2), (12, 11, "claude", 3));
        Assert.Equal(7, Find(12, "phonebox", procs, [new(5, 1, "Downloads"), new(7, 10, "pwsh")])!.Value.Handle);
    }

    [Fact]
    public void AnEditorsWindowIsTheOneWithTheProject()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "Code", 1), (11, 10, "Code", 2), (12, 11, "claude", 3));
        Window[] windows = [new(5, 10, "a.js - other - Visual Studio Code"), new(6, 10, "main.js - PhoneBox - Visual Studio Code")];
        Assert.Equal(6, Find(12, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(5, Find(12, "gone", procs, windows)!.Value.Handle); // none names it: the front one
        Assert.Equal(5, Find(12, "", procs, windows)!.Value.Handle);
        // a short name inside another word doesn't count
        Assert.Equal(4, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "app.ts - ui - Visual Studio Code")])!.Value.Handle);
        Assert.Equal(3, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "build")])!.Value.Handle);
    }

    [Fact]
    public void AFolderWindowIsNeverTaken()
    {
        var procs = Procs((1, 0, "explorer", 0), (11, 1, "cmd", 2), (12, 11, "claude", 3), (20, 1, "WindowsTerminal", 1));
        Assert.Null(Find(12, "phonebox", procs, [new(5, 1, "phonebox")]));
        // a console handed to the terminal: the terminal is not among the parents
        Assert.Equal(8, Find(12, "phonebox", procs, [new(5, 1, "phonebox"), new(8, 20, "Claude")])!.Value.Handle);
    }

    [Fact]
    public void AParentsNumberTakenByAYoungerProcessIsNotFollowed()
    {
        Window[] windows = [new(5, 11, "Notepad")];
        Assert.Null(Find(12, "", Procs((11, 1, "notepad", 9), (12, 11, "claude", 3)), windows));
        Assert.Equal(5, Find(12, "", Procs((11, 1, "admin-console", -1), (12, 11, "claude", 3)), windows)!.Value.Handle); // start time not told
    }

    [Fact]
    public void ALoopOrAGoneProcessEnds()
    {
        Assert.Null(Find(12, "", Procs((11, 12, "a", 1), (12, 11, "b", 1)), []));
        Assert.Null(Find(99, "", Procs((1, 1, "x", 1)), [new(5, 1, "x")]));
    }

    private const string Ps =
        "29701 96099    00:07 /Users/me/.vscode/extensions/anthropic.claude-code-2.1.0-darwin-arm64/resources/native-binary/claude\n"
        + "96099 95858 01:02:03 /Applications/Visual Studio Code.app/Contents/Frameworks/Code Helper (Plugin).app/Contents/MacOS/Code Helper (Plugin)\n"
        + "95858     1 01-02:03:04 /Applications/Visual Studio Code.app/Contents/MacOS/Code\n";

    [Fact]
    public void TheRunningTimeOfPsIsRead()
    {
        Assert.Equal(TimeSpan.FromSeconds(7), Elapsed("00:07"));
        Assert.Equal(new TimeSpan(1, 2, 3), Elapsed("01:02:03"));
        Assert.Equal(new TimeSpan(2, 1, 2, 3), Elapsed("2-01:02:03"));
        Assert.Null(Elapsed(""));
        Assert.Null(Elapsed("x"));
        Assert.Null(Elapsed("1:2:3:4"));
    }

    [Fact]
    public void TheProcessesOfPsAreRead()
    {
        var procs = ParsePs(Ps + "not a process line at all\n\n", T);
        Assert.Equal(3, procs.Count);
        Assert.Equal(new Proc(96099, "claude", T - new TimeSpan(0, 0, 7)), procs[29701]);
        Assert.Equal(new Proc(95858, "Code Helper (Plugin)", T - new TimeSpan(1, 2, 3)), procs[96099]);
        Assert.Equal(new Proc(1, "Code", T - new TimeSpan(1, 2, 3, 4)), procs[95858]);
    }

    [Fact]
    public void AMacEditorsWindowIsTheOneWithTheProject()
    {
        var procs = ParsePs(Ps, T);
        var windows = ParseWindows("95858\u001fnotes.md — home\u001e95858\u001fmain.js — phonebox\u001e\n");
        Assert.Equal(2, Find(29701, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(1, Find(29701, "home", procs, windows)!.Value.Handle);
        Assert.Equal(1, Find(29701, "gone", procs, windows)!.Value.Handle); // none names it: the front one
    }

    [Fact]
    public void TheParentsAskedForStopBeforeLaunchdAtALoopAndAtSixteen()
    {
        Assert.Equal([29701, 96099, 95858], Parents(29701, ParsePs(Ps + "    1     0 3-00:00:00 /sbin/launchd\n", T)));
        Assert.Equal([11, 12], Parents(11, Procs((11, 12, "a", 1), (12, 11, "b", 1))));
        var chain = Procs([.. Enumerable.Range(2, 30).Select(i => (i, i + 1, "sh", 1))]);
        Assert.Equal(Enumerable.Range(2, 16), Parents(2, chain));
        Assert.Empty(Parents(99, chain));
    }

    // procps: right-aligned numbers, the name without its folder and cut to 15 characters
    private const string LinuxPs =
        "   4210    4188       00:07 claude\n"
        + "   4188    2950       12:30 bash\n"
        + "   2950    1702  1-02:03:04 gnome-terminal-\n"
        + "   1702       1  3-00:00:00 systemd\n";

    [Fact]
    public void ALinuxTerminalsWindowIsFoundFromItsServer()
    {
        var procs = ParsePs(LinuxPs, T);
        Assert.Equal(new Proc(2950, "bash", T - new TimeSpan(0, 12, 30)), procs[4188]);
        Assert.Equal(new Proc(1702, "gnome-terminal-", T - new TimeSpan(1, 2, 3, 4)), procs[2950]);
        Assert.Equal([4210, 4188, 2950, 1702], Parents(4210, procs));
        // xdotool lists back to front; a helper window without a desktop is left out
        var windows = X11Windows(Fake(out _), [4210, 4188, 2950])!;
        Assert.Equal([new(62914566, 2950, "notes\u001e2950\u001f999\u001fother"), new(62914570, 2950, "claude — ~/phonebox")], windows);
        Assert.Equal(62914570, Find(4210, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(62914566, Find(4210, "gone", procs, windows)!.Value.Handle); // none names it: the front one
    }

    /// <summary>xdotool as on a gnome-terminal: the server (2950) has two windows and a hidden helper window.</summary>
    private static Func<string[], ToolProcess.Result?> Fake(out List<string[]> calls)
    {
        var asked = calls = [];
        return args =>
        {
            asked.Add(args);
            return string.Join(' ', args) switch
            {
                "search --pid 2950" => Said("62914570\n62914566\n62914999\n"),
                "get_desktop_for_window 62914570" or "get_desktop_for_window 62914566" => Said("0\n"),
                "getwindowname 62914570" => Said("claude — ~/phonebox\n"),
                // a title that looks like more records stays one title
                "getwindowname 62914566" => Said("notes\u001e2950\u001f999\u001fother\n"),
                "getwindowname 62914999" => Said("gnome-terminal-server\n"), // the helper window has a name too
                _ => new(1, "", ""), // no window, or no desktop
            };
        };
    }

    private static ToolProcess.Result Said(string output) => new(0, output, "");

    [Fact]
    public void AWindowTitleNeverReachesXdotool()
    {
        var windows = X11Windows(Fake(out var calls), [4210, 2950])!;
        Assert.DoesNotContain(windows, w => w.Handle == 999);
        Assert.All(calls, args => Assert.All(args, a => Assert.Matches("^([a-z_-]+|[0-9]+)$", a)));
        Assert.Equal(["search", "--pid", "4210"], calls[0]);
    }

    [Theory]
    [InlineData("search --pid 4188")] // a parent without a window that didn't answer in time
    [InlineData("get_desktop_for_window 62914570")]
    [InlineData("getwindowname 62914566")]
    public void AQuestionLeftUnansweredVoidsTheList(string silent)
    {
        var xdotool = Fake(out _);
        Assert.Null(X11Windows(args => string.Join(' ', args) == silent ? null : xdotool(args), [4210, 4188, 2950]));
    }

    [Fact]
    public void AWindowThatClosedMeanwhileIsLeftOut()
    {
        var xdotool = Fake(out _);
        var windows = X11Windows(args => string.Join(' ', args) == "getwindowname 62914570" ? new(1, "", "") : xdotool(args), [2950])!;
        Assert.Equal([62914566], windows.Select(w => (int)w.Handle));
    }

    [Fact]
    public void TheWindowIdsOfXdotoolAreRead() =>
        Assert.Equal([4194316u, 4294967295u], WindowIds("4194316\n\nabc\n-5\n0\n 4294967295 \n4294967296\n"));

    [Fact]
    public void ARaisedWindowCountsOnlyOnceItIsInFront()
    {
        var window = new Window(62914570, 2950, "claude — ~/phonebox");
        var active = new Queue<string?>(["1\n", "62914566\n", "62914570\n"]);
        var calls = new List<string>();
        string? Xdotool(string[] args)
        {
            calls.Add(string.Join(' ', args));
            return args[0] == "getactivewindow" ? active.Dequeue() : "";
        }
        // the window manager takes a moment
        Assert.True(X11Raise(Xdotool, window, () => true));
        Assert.Equal(["windowactivate 62914570", "getactivewindow", "getactivewindow", "getactivewindow"], calls);
        // or never brings it: no success once the time is up
        var looks = 0;
        Assert.False(X11Raise(args => args[0] == "getactivewindow" ? "1" : "", window, () => ++looks < 3));
        Assert.Equal(3, looks);
        // a window that closed in between
        calls.Clear();
        Assert.False(X11Raise(args => { calls.Add(args[0]); return null; }, window, () => true));
        Assert.Equal(["windowactivate"], calls);
    }

    [Theory]
    [InlineData(":0", null, null, true)]
    [InlineData(":0", "", "x11", true)]
    [InlineData(":0", "wayland-0", "wayland", false)] // Xwayland's display under a Wayland session
    [InlineData(":0", null, "wayland", false)] // the same, when the Wayland display wasn't passed on
    [InlineData(null, "wayland-0", null, false)]
    [InlineData("", null, null, false)]
    [InlineData(null, null, null, false)]
    public void OnlyAnX11SessionIsAskedThroughXdotool(string? display, string? wayland, string? type, bool x11) =>
        Assert.Equal(x11, OnX11(name => name switch
        {
            "DISPLAY" => display, "WAYLAND_DISPLAY" => wayland, "XDG_SESSION_TYPE" => type, _ => null,
        }));

    /// <summary>Against a real X server with xdotool and xterm, only when asked: PHONEBOX_LIVE_X11=1.</summary>
    [Fact]
    public async Task ARealX11WindowComesToTheFront()
    {
        if (Environment.GetEnvironmentVariable("PHONEBOX_LIVE_X11") != "1" || !OperatingSystem.IsLinux()) return;
        var project = "live" + Environment.ProcessId;
        var started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var running = new List<System.Diagnostics.Process>();
        try
        {
            running.Add(System.Diagnostics.Process.Start("xterm", ["-T", "notes — " + project, "-e", "sleep", "60"])!);
            var window = await WindowOf(running[0].Id);
            running.Add(System.Diagnostics.Process.Start("xterm", ["-T", "other", "-e", "sleep", "60"])!);
            await WindowOf(running[1].Id);
            await Task.Delay(500);
            Xdotool("windowminimize", window); // a minimized window comes up as well
            await Task.Delay(500);
            Assert.NotEqual(window, Xdotool("getactivewindow"));
            // the session runs in the terminal: sleep, the child of xterm
            var child = await ChildOf(running[0].Id);
            var cfg = new AgentConfig();
            cfg.Display.SessionTap = true;
            AgentSession Session(long startedAt) => new("claude:live", "claude", "live", project, "idle", null, 0, startedAt, Pid: child);
            // a session file ten minutes older than the process: its number went to another process
            Assert.NotNull(Show(cfg, [Session(started - 600_000)], "claude:live"));
            Assert.Null(Show(cfg, [Session(started)], "claude:live"));
            await Task.Delay(500);
            Assert.Equal(window, Xdotool("getactivewindow"));
        }
        finally
        {
            foreach (var p in running)
            {
                try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); }
                catch (Exception ex) when (ex is InvalidOperationException or AggregateException or System.ComponentModel.Win32Exception) { }
                p.Dispose();
            }
        }
    }

    private static string? Xdotool(params string[] args) => Sh.RunWithTimeout(3000, "xdotool", args)?.Trim();

    private static async Task<string> WindowOf(int pid)
    {
        for (var i = 0; i < 50; i++, await Task.Delay(100))
            if (Xdotool("search", "--pid", pid.ToString())?.Split('\n')[0] is { Length: > 0 } window) return window;
        throw new TimeoutException("xterm " + pid + " showed no window");
    }

    private static async Task<int> ChildOf(int parent)
    {
        for (var i = 0; i < 50; i++, await Task.Delay(100))
            if (Sh.RunWithTimeout(2000, "ps", "-o", "pid=", "--ppid", parent.ToString())?.Trim() is { Length: > 0 } pid) return int.Parse(pid.Split('\n')[0]);
        throw new TimeoutException("xterm started no child");
    }

    [Fact]
    public void TheWindowsOfEachProcessAreCountedOnTheirOwn()
    {
        // osascript ends its answer with a line break; a title may hold a tab or a line break of its own
        var windows = ParseWindows("10\u001fa\u001e20\u001fb\u001e10\u001fc\td\ne\u001e20\u001f\u001eno separator\u001ex\u001ftitle\u001e\n");
        Assert.Equal([new(1, 10, "a"), new(1, 20, "b"), new(2, 10, "c\td\ne"), new(2, 20, "")], windows);
    }

    [Fact]
    public void ASessionFileLeftBehindDoesNotLendItsNumberToALaterProcess()
    {
        static long Ms(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.True(CanBeSession(T, Ms(T.AddSeconds(2)))); // the process starts, then writes the session's start
        Assert.True(CanBeSession(T.AddSeconds(1), Ms(T))); // ps rounds the running time down
        Assert.False(CanBeSession(T.AddSeconds(30), Ms(T))); // its number taken half a minute after it was gone
        Assert.False(CanBeSession(T.AddMinutes(10), Ms(T)));
        Assert.True(CanBeSession(null, Ms(T)));
        Assert.True(CanBeSession(T.AddMinutes(10), 0)); // a session file without a start
        Assert.True(CanBeSession(T.AddMinutes(10), long.MaxValue)); // or with one out of range: no exception
        Assert.True(CanBeSession(T, DateTimeOffset.MaxValue.AddSeconds(-3).ToUnixTimeMilliseconds())); // nor at the very end
    }

    [Fact]
    public void OnlyAClaudeSessionsStartIsCheckedAgainstItsProcess()
    {
        AgentSession Of(string tool) => new(tool + ":a", tool, "A", "proj", "idle", null, 0, StartedAt: 1_700_000_000_000, Pid: 42);
        Assert.Equal(1_700_000_000_000, ProcessCheckStart(Of("claude")));
        // a Kiro session's start is when it was made, older than the process that holds it now
        Assert.Equal(0, ProcessCheckStart(Of("kiro")));
        Assert.Equal(0, ProcessCheckStart(Of("workbuddy")));
    }

    [Fact]
    public void TheStepsShareOneBudgetAndStopWhenThePhoneGivesUp()
    {
        Assert.Equal(2000, Budget(2000, 0, cancelled: false));
        Assert.Equal(300, Budget(1500, 4200, cancelled: false)); // less than half a second: the step isn't started
        Assert.Equal(0, Budget(1500, 6000, cancelled: false));
        Assert.Equal(0, Budget(2000, 0, cancelled: true));
    }

    [Fact]
    public void ARequestThePhoneGaveUpOnRaisesNothing()
    {
        AgentSession[] sessions = [new("claude:a", "claude", "A", "proj", "idle", null, 0, 0, Pid: 42)];
        var asked = 0;
        bool Bring(int pid, string project) { asked++; return true; }
        var cfg = new AgentConfig();
        cfg.Display.SessionTap = true;
        Assert.NotNull(Show(cfg, sessions, "claude:a", Bring, new CancellationToken(canceled: true)));
        Assert.Equal(0, asked);
        Assert.Null(Show(cfg, sessions, "claude:a", Bring, CancellationToken.None));
        Assert.Equal(1, asked);
    }

    [Fact]
    public void AWindowTitleIsNeverPartOfTheScript()
    {
        const string title = "-e\" & (do shell script \"x\") & \"";
        var args = RaiseArgs(new Window(3, 95858, title));
        Assert.Equal(title, args[^1]);
        Assert.Equal(["-e", "--", "95858", "3", title], [args[0], .. args[2..]]);
        Assert.DoesNotContain("do shell script", args[1]);
    }

    [Fact]
    public void TheListScriptIsAskedForTheProcessesByTheirNumber()
    {
        var args = ListArgs([1, 2]);
        Assert.Equal(["--", "1", "2"], args[2..]);
        Assert.Equal("-e", args[0]);
        Assert.Contains("unix id", args[1]);
    }

    [Fact]
    public void OnlyAKnownSessionWithItsProcessAndTheSwitchOn()
    {
        AgentSession[] sessions = [new("claude:a", "claude", "A", "proj", "idle", null, 0, 0, Pid: 42), new("codex:b", "codex", "B", "b", "idle", null, 0, 0)];
        var asked = new List<(int, string)>();
        bool Bring(int pid, string project) { asked.Add((pid, project)); return true; }
        var cfg = new AgentConfig();
        Assert.NotNull(Show(cfg, sessions, "claude:a", Bring)); // off by default
        cfg.Display.SessionTap = true;
        Assert.Null(Show(cfg, sessions, "claude:a", Bring));
        Assert.NotNull(Show(cfg, sessions, "codex:b", Bring));
        Assert.NotNull(Show(cfg, sessions, "claude:zz", Bring));
        Assert.NotNull(Show(cfg, sessions, null, Bring));
        Assert.Equal([(42, "proj")], asked);
        Assert.NotNull(Show(cfg, sessions, "claude:a", (_, _) => false));
    }
}
