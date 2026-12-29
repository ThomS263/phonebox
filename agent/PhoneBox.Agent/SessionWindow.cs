using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// The window an AI session runs in, brought to the front from a tap on its message on the phone (#1164). The phone names
/// the session only. From the session's own process the parents are followed up to the first one with a window: the
/// terminal, or the editor of an extension session. An editor has one process for all its windows, so the one whose title
/// names the session's project is taken. On macOS the windows are found and raised through System Events, which needs the
/// Accessibility permission for PhoneBoxAgent (the same one Press keys needs). On Linux they are found and raised through
/// xdotool, under X11 only.
/// </summary>
internal static class SessionWindow
{
    internal readonly record struct Proc(int Parent, string Name, DateTime? Started);
    internal readonly record struct Window(nint Handle, int Pid, string Title);

    private const string Terminal = "WindowsTerminal";

    /// <param name="windows">The windows on the desktop, front to back.</param>
    internal static Window? Find(int pid, string project, IReadOnlyDictionary<int, Proc> procs, IReadOnlyList<Window> windows)
    {
        for (var step = 0; step < 16 && procs.TryGetValue(pid, out var p); step++)
        {
            // the desktop's own process has folder windows; it started the terminal and is none itself
            if (p.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;
            if (Pick(windows.Where(w => w.Pid == pid).ToList(), project) is { } own) return own;
            // a parent that is gone may have left its number to a younger process, which is not the parent
            if (!procs.TryGetValue(p.Parent, out var parent) || p.Parent == pid || parent.Started > p.Started) break;
            pid = p.Parent;
        }
        // a console opened outside the terminal is handed to it, with no parent between them
        return Pick(windows.Where(w => procs.TryGetValue(w.Pid, out var p) && p.Name.Equals(Terminal, StringComparison.OrdinalIgnoreCase)).ToList(), project);
    }

    private static Window? Pick(List<Window> windows, string project) => windows.Count == 0 ? null
        : project.Length > 0 && windows.FindIndex(w => Names(w.Title, project)) is >= 0 and var named ? windows[named]
        : windows[0];

    /// <summary>The project as a word of its own: "ui" is not in "guide.md".</summary>
    private static bool Names(string title, string project)
    {
        for (var at = 0; (at = title.IndexOf(project, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
            if ((at == 0 || !char.IsLetterOrDigit(title[at - 1]))
                && (at + project.Length == title.Length || !char.IsLetterOrDigit(title[at + project.Length]))) return true;
        return false;
    }

    /// <summary>The running time ps prints, [[dd-]hh:]mm:ss; unlike its start time it reads the same in every locale.</summary>
    internal static TimeSpan? Elapsed(string etime)
    {
        var m = Regex.Match(etime, @"^(?:(?:([0-9]{1,5})-)?([0-9]{1,2}):)?([0-9]{1,2}):([0-9]{1,2})\z");
        if (!m.Success) return null;
        int Part(int group) => m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        return new TimeSpan(Part(1), Part(2), Part(3), Part(4));
    }

    /// <summary>The processes of "ps -axo pid=,ppid=,etime=,comm=".</summary>
    internal static Dictionary<int, Proc> ParsePs(string output, DateTime now)
    {
        var all = new Dictionary<int, Proc>();
        foreach (var line in output.Split('\n'))
        {
            // comm is last because it is a path that may hold spaces
            var f = line.TrimEnd('\r').Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length == 4 && int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                && int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parent) && Elapsed(f[2]) is { } age)
                all[pid] = new Proc(parent, f[3][(f[3].LastIndexOf('/') + 1)..], now - age);
        }
        return all;
    }

    /// <summary>The process and its parents, whose windows are asked for; <see cref="Find"/> still decides among them.</summary>
    internal static List<int> Parents(int pid, IReadOnlyDictionary<int, Proc> procs)
    {
        var all = new List<int>();
        // launchd (1) and the kernel (0) never own a window
        for (; all.Count < 16 && pid > 1 && !all.Contains(pid) && procs.TryGetValue(pid, out var p); pid = p.Parent)
            all.Add(pid);
        return all;
    }

    /// <summary>The records of the list script: pid, unit separator, title, record separator. Control characters, because a
    /// title may hold a tab or a line break. A handle is AppleScript's "window N of process".</summary>
    internal static List<Window> ParseWindows(string output)
    {
        var all = new List<Window>();
        foreach (var record in output.Split('\u001e'))
        {
            var f = record.Split('\u001f', 2);
            if (f.Length == 2 && int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
                all.Add(new Window(all.Count(w => w.Pid == pid) + 1, pid, f[1]));
        }
        return all;
    }

    // a process without a user interface raises an error, which only leaves it out
    private const string ListScript = """
        on run argv
          set out to ""
          tell application "System Events"
            repeat with a in argv
              try
                set n to name of every window of (first process whose unix id is (a as integer))
                repeat with t in n
                  set v to contents of t
                  if v is missing value then set v to ""
                  set out to out & a & (character id 31) & (v as text) & (character id 30)
                end repeat
              end try
            end repeat
          end tell
          return out
        end run
        """;

    // The window at the index may be another one by now, so its title is checked. System Events has no lasting window id:
    // another window with the same title may come up instead (also when the chosen one has closed), and with none the
    // raise fails.
    private const string RaiseScript = """
        on run argv
          set wanted to item 3 of argv
          tell application "System Events"
            set p to first process whose unix id is ((item 1 of argv) as integer)
            set found to false
            try
              set w to window ((item 2 of argv) as integer) of p
              set v to name of w
              if v is missing value then set v to ""
              set found to (v as text) is wanted
            end try
            if not found then set w to first window of p whose name is wanted
            try
              set value of attribute "AXMinimized" of w to false
            end try
            perform action "AXRaise" of w
            set frontmost of p to true
          end tell
        end run
        """;

    // Everything after "--" is data for "on run argv": a window title is never script text, and one that starts with "-"
    // is not read as an osascript option (as in OsaScriptNotifier).
    internal static string[] ListArgs(IEnumerable<int> pids) =>
        ["-e", ListScript, "--", .. pids.Select(p => p.ToString(CultureInfo.InvariantCulture))];

    internal static string[] RaiseArgs(Window w) =>
        ["-e", RaiseScript, "--",
            w.Pid.ToString(CultureInfo.InvariantCulture), w.Handle.ToString(CultureInfo.InvariantCulture), w.Title];

    // Linux under X11: xdotool, which Press keys already needs there, one call per question and no shell, so a title is
    // only ever the whole answer of its own call. Only a window the window manager handles has a desktop
    // (_NET_WM_DESKTOP): a toolkit's hidden helper windows are left out, while a minimized window or one on another
    // desktop is kept, as windowactivate switches to its desktop and restores it.
    /// <param name="xdotool">Runs xdotool with these arguments: how it ended, or null when it gave no answer (out of time, or
    /// the phone gave up).</param>
    /// <returns>Null when a question went unanswered: the missing answer could have been the session's own window, and
    /// another one would be raised instead.</returns>
    internal static List<Window>? X11Windows(Func<string[], ToolProcess.Result?> xdotool, IEnumerable<int> pids)
    {
        var all = new List<Window>();
        foreach (var pid in pids)
        {
            if (xdotool(["search", "--pid", pid.ToString(CultureInfo.InvariantCulture)]) is not { } found) return null;
            // search prints nothing and exits with 1 when the process has no window: no ids, as with any no
            var ids = WindowIds(found.Output);
            // xdotool lists back to front (the stacking order), and Find wants the front one first
            for (var i = ids.Count - 1; i >= 0; i--)
            {
                var id = ids[i].ToString(CultureInfo.InvariantCulture);
                if (xdotool(["get_desktop_for_window", id]) is not { } desktop) return null;
                if (desktop.ExitCode != 0) continue; // no desktop: a helper window
                if (xdotool(["getwindowname", id]) is not { } name) return null;
                // a window that closed in between can't come to the front
                if (name.ExitCode == 0) all.Add(new Window((nint)ids[i], pid, name.Output.EndsWith('\n') ? name.Output[..^1] : name.Output));
            }
        }
        return all;
    }

    /// <summary>The window ids of xdotool search, one per line. The X window id stays the window's own until it closes.</summary>
    internal static List<uint> WindowIds(string output) =>
        [.. output.Split('\n').Select(line => uint.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id != 0)];

    /// <summary>Whether the window came to the front. windowactivate only asks the window manager, which may refuse or take
    /// a moment, so the active window is read until it is this one, as long as <paramref name="wait"/> allows another look.</summary>
    internal static bool X11Raise(Func<string[], string?> xdotool, Window w, Func<bool> wait)
    {
        var id = w.Handle.ToString(CultureInfo.InvariantCulture);
        if (xdotool(["windowactivate", id]) is null) return false;
        do
            if (xdotool(["getactivewindow"])?.Trim() == id) return true;
        while (wait());
        return false;
    }

    /// <summary>Whether windows are reached through X11: a display and no sign of a Wayland session (as the monitor-off
    /// shortcut decides), so a window of Xwayland is never activated from outside, where it may not come up.</summary>
    internal static bool OnX11(Func<string, string?> env) =>
        env("DISPLAY") is { Length: > 0 } && env("WAYLAND_DISPLAY") is not { Length: > 0 }
        && !string.Equals(env("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

    /// <summary>An error for the phone, or null when the window came to the front.</summary>
    internal static string? Show(AgentConfig cfg, IReadOnlyList<AgentSession> sessions, string? id, Func<int, string, bool>? bring = null,
        CancellationToken cancel = default)
    {
        if (!cfg.Display.SessionTap) return "Bringing a session's window to the front is off in Settings › Display";
        if (sessions.FirstOrDefault(s => s.Id == id) is not { } session) return "That session is no longer in the list";
        // the phone gave up and said "not found": a window raised now would contradict it
        if (cancel.IsCancellationRequested) return "Its window was not found";
        return session.Pid is { } pid && (bring ?? ((p, project) => Bring(p, project, ProcessCheckStart(session), cancel)))(pid, session.Project)
            ? null : "Its window was not found";
    }

    /// <summary>The session's start that <see cref="CanBeSession"/> checks its process against: only Claude Code's, which it
    /// writes a moment after its process starts. A Kiro session's start is when the session was made, which can be older than
    /// the process holding it now; for the other tools it isn't known what it means. 0 for them: not held against anything.</summary>
    internal static long ProcessCheckStart(AgentSession session) => session.Tool == "claude" ? session.StartedAt : 0;

    /// <summary>Whether a process can be the session's. A session file left by a killed process may name a number that a later
    /// process took; Claude Code writes the session's start a moment after its process starts. Both times are UTC, so a
    /// daylight saving change in between doesn't count. A start that is missing or out of range is not held against it.</summary>
    internal static bool CanBeSession(DateTime? processStartedUtc, long sessionStartedMs) =>
        processStartedUtc is not { } started || sessionStartedMs <= 0 || sessionStartedMs > MaxUnixMs
        // ps rounds the running time down to the second, so the process can look a second younger than it is; the slack is
        // taken off the process's start, a time of today, as the session's may lie at the end of the calendar
        || started.AddSeconds(-5) <= DateTimeOffset.FromUnixTimeMilliseconds(sessionStartedMs).UtcDateTime;

    private static readonly long MaxUnixMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    /// <summary>The time a step on a Mac or under X11 may take: at most <paramref name="most"/> ms, from one budget of 4.5 s; none once
    /// the phone gave up.</summary>
    internal static int Budget(int most, long elapsedMs, bool cancelled) =>
        cancelled ? 0 : (int)Math.Clamp(4500 - elapsedMs, 0, most);

#if WINDOWS
    // the session list already compares the process's start with the session file's on Windows
    private static bool Bring(int pid, string project, long startedAt, CancellationToken cancel) =>
        !cancel.IsCancellationRequested && Find(pid, project, Processes(), Windows()) is { } window
        && WindowsDeckNative.FocusWindow(window.Handle);

    internal static Dictionary<int, Proc> Processes()
    {
        var all = new Dictionary<int, Proc>();
        var snap = CreateToolhelp32Snapshot(2 /* processes */, 0);
        if (snap == -1) return all;
        try
        {
            var e = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (var more = Process32FirstW(snap, ref e); more; more = Process32NextW(snap, ref e))
                all[e.Pid] = new Proc(e.Parent, Path.GetFileNameWithoutExtension(e.Exe), Started(e.Pid));
        }
        finally { CloseHandle(snap); }
        return all;
    }

    // null for a process of another user or an elevated one, which is then taken at its word
    private static DateTime? Started(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.StartTime; }
        catch { return null; }
    }

    /// <summary>The visible windows with a title that no other window owns, front to back.</summary>
    internal static List<Window> Windows()
    {
        var all = new List<Window>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /* owner */) != 0) return true;
            var title = new StringBuilder(512);
            if (GetWindowTextW(h, title, title.Capacity) == 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            all.Add(new Window(h, pid, title.ToString()));
            return true;
        }, 0);
        return all;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Pid;
        public nint Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }
    private delegate bool Each(nint window, nint arg);
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snap, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snap, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
#else
    private static bool Bring(int pid, string project, long startedAt, CancellationToken cancel)
    {
        var mac = OperatingSystem.IsMacOS();
        // Linux only under X11 so far: KWin, wlroots and GNOME each have their own way under Wayland, or none
        var xdotool = !mac && OperatingSystem.IsLinux() && OnX11(Environment.GetEnvironmentVariable) ? Sh.Which("xdotool") : null;
        if (!mac && xdotool is null) return false;
        // One budget of 4.5 s for all the calls: the phone gives up after 5 s and says "not found", so a window raised later
        // would contradict it. On a Mac a call with less than half a second left is not started. Once the phone gave up,
        // none starts and a running one is stopped.
        var clock = Stopwatch.StartNew();
        int Left(int most) => Budget(most, clock.ElapsedMilliseconds, cancel.IsCancellationRequested);
        var now = DateTime.UtcNow; // read before ps: the time ps takes then makes a process look older, never younger
        // -e is Linux's (procps) word for every process, -ax the Mac's
        var procs = ParsePs(Sh.RunWithTimeout(Left(1000), cancel, "ps", mac ? "-axo" : "-eo", "pid=,ppid=,etime=,comm=") ?? "", now);
        var parents = Parents(pid, procs);
        if (parents.Count == 0 || !CanBeSession(procs[pid].Started, startedAt)) return false;
        if (xdotool is { } tool)
        {
            // xdotool answers within milliseconds: a call starts with at least 200 ms left, and the windows are listed only
            // while a second is left to raise one and see it in front
            int Time(int keep) => Budget(1000, clock.ElapsedMilliseconds + keep, cancel.IsCancellationRequested);
            ToolProcess.Result? Ask(string[] args, int keep) =>
                Time(keep) is >= 200 and var ms ? Sh.RunKeepingResult(ms, cancel, tool, args) : null;
            return X11Windows(args => Ask(args, 1000), parents) is { } windows
                && Find(pid, project, procs, windows) is { } chosen
                && X11Raise(args => Ask(args, 0) is { ExitCode: 0 } done ? done.Output : null, chosen,
                    () => Time(0) >= 200 && !cancel.WaitHandle.WaitOne(50));
        }
        return Left(2000) is >= 500 and var listing && Sh.RunWithTimeout(listing, cancel, "osascript", ListArgs(parents)) is { } listed
            && Find(pid, project, procs, ParseWindows(listed)) is { } window
            && Left(1500) is >= 500 and var raising && Sh.RunWithTimeout(raising, cancel, "osascript", RaiseArgs(window)) is not null;
    }
#endif
}
