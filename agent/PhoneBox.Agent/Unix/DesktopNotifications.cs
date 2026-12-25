using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Listens to <c>org.freedesktop.Notifications.Notify</c> calls on the session D-Bus for Linux.
/// Uses <c>dbus-monitor</c> with <c>eavesdrop='true'</c> to read other clients' notifications.
/// </summary>
internal sealed partial class DesktopNotifications : IDisposable
{
    /// <summary>How long after the listener ended this soon is it not started again before <see cref="RetryMs"/>.</summary>
    internal const int RetryMs = 30_000;

    /// <summary>The dbus-monitor match: only Notify method calls on the Notifications interface.</summary>
    internal const string NotifyMatch = "type='method_call',interface='org.freedesktop.Notifications',member='Notify',eavesdrop='true'";

    private readonly Action<string> _onLine;
    private readonly Lock _gate = new();
    private IDisposable? _watcher;
    private long _generation;
    private long _endedAt = long.MinValue / 2;

    /// <summary>
    /// Tries to create a D-Bus notifications listener on Linux. Returns null on non-Linux or when dbus-monitor is not available.
    /// </summary>
    /// <param name="onLine">Called for each line of output from the monitor process.</param>
    public static DesktopNotifications? TryCreate(Action<string> onLine)
    {
        if (!OperatingSystem.IsLinux()) return null;
        var monitor = Sh.Which("dbus-monitor");
        if (monitor is null) return null;

        return new DesktopNotifications((line, ended) => Watch(monitor, line, ended), onLine);
    }

    /// <param name="listen">Starts a watcher: lines to the first callback, the second when it ends by itself.</param>
    /// <param name="onLine">Called for each line of output from the monitor process.</param>
    internal DesktopNotifications(Func<Action<string>, Action, IDisposable?> listen, Action<string> onLine)
    {
        _listen = listen;
        _onLine = onLine;
    }

    private readonly Func<Action<string>, Action, IDisposable?> _listen;

    /// <summary>The clock for the retry wait; tests set it.</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>True while the listener is running.</summary>
    public bool IsRunning { get { lock (_gate) return _watcher is not null; } }

    /// <summary>
    /// Starts the listener. Does nothing if it is already running, or if it ended by itself less than
    /// <see cref="RetryMs"/> ago. Returns true if it is running.
    /// </summary>
    public bool Start()
    {
        lock (_gate)
        {
            if (_watcher is null && Clock() - _endedAt >= RetryMs)
            {
                var generation = ++_generation;
                _watcher = _listen(_onLine, () => OnWatcherEnded(generation));
            }
            return _watcher is not null;
        }
    }

    /// <summary>Stops the listener. A stop asked for here does not count as an end for the retry wait.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _generation++; // the stopped watcher's end callback is stale from here on
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    /// <summary>
    /// The watcher of <paramref name="generation"/> ended by itself. Ignored when it was stopped here or replaced since,
    /// so a late callback cannot drop a newer watcher (which Stop could then no longer reach).
    /// </summary>
    internal void OnWatcherEnded(long generation)
    {
        lock (_gate)
        {
            if (generation != _generation || _watcher is null) return;
            _endedAt = Clock();
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose() => Stop();

    /// <summary>dbus-monitor on the session bus with the Notify match; lines to <paramref name="line"/>.</summary>
    private static IDisposable? Watch(string tool, Action<string> line, Action ended) =>
        WatchLines(tool, ["--session", NotifyMatch], line, ended, "PhoneBox DesktopNotifications");

    /// <summary>
    /// Starts a tool that reports changes one line at a time (dbus-monitor here, <c>pactl subscribe</c> for the volume):
    /// lines to <paramref name="line"/> on a thread of its own, <paramref name="ended"/> once its output ends. Disposing
    /// the result stops it. Null when it could not be started. <paramref name="cLocale"/> keeps a translated tool's lines
    /// in English; <paramref name="exited"/> receives the exit code when the tool ends by itself.
    /// </summary>
    internal static IDisposable? WatchLines(string tool, IReadOnlyList<string> args, Action<string> line, Action ended, string threadName,
        bool cLocale = false, Action<int>? exited = null)
    {
        var psi = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            WorkingDirectory = AppPaths.NeutralCwd,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (cLocale) psi.Environment["LC_ALL"] = "C";
        Process? process = null;
        var stopped = 0;
        try
        {
            process = Process.Start(psi);
            if (process is null) return null;
            var p = process;
            // Process.Dispose leaves the redirected readers open until they are collected (see ToolProcess): each is
            // closed once its output ended, as a watcher is stopped and started again with every panel
            var stderr = p.StandardError;
            _ = stderr.ReadToEndAsync().ContinueWith(_ => stderr.Dispose(), TaskScheduler.Default);
            var stdout = p.StandardOutput;
            new Thread(() =>
            {
                try { while (stdout.ReadLine() is { } l) line(l); }
                catch { }
                finally
                {
                    try { stdout.Dispose(); } catch { }
                    if (Volatile.Read(ref stopped) == 0)
                    {
                        try { if (p.WaitForExit(1000)) exited?.Invoke(p.ExitCode); } catch (InvalidOperationException) { }
                    }
                    ended();
                }
            }) { IsBackground = true, Name = threadName }.Start();
            return new Stopper(p, () => Interlocked.Exchange(ref stopped, 1));
        }
        catch
        {
            try { process?.Kill(); } catch { }
            process?.Dispose();
            return null;
        }
    }

    private sealed class Stopper(Process process, Action stopped) : IDisposable
    {
        public void Dispose()
        {
            stopped();
            try { if (!process.HasExited) process.Kill(); } catch { }
            process.Dispose();
        }
    }

    /// <summary>
    /// Parses the dbus-monitor lines of one Notify call: app_name, replaces_id, app_icon, summary and body.
    /// Notify's signature is (string app_name, uint32 replaces_id, string app_icon, string summary, string body,
    /// array actions, dict hints, int32 expire_timeout). dbus-monitor prints each top-level argument on its own line,
    /// indented the same way, and prints a string's value raw between <c>string "</c> and a final <c>"</c>: quotes and
    /// backslashes are not escaped, and a newline in the value continues on the next line without indentation. So a
    /// string runs until the line where the next argument starts. Returns null until the actions array has arrived.
    /// </summary>
    /// <param name="lines">All lines of the Notify call (header + arguments).</param>
    public static NotificationData? ParseNotifyCall(IReadOnlyList<string> lines)
    {
        if (lines.Count < 2) return null;
        var header = lines[0];
        if (!header.Contains("member=Notify") || !header.Contains("interface=org.freedesktop.Notifications"))
            return null;

        // the first argument fixes the indentation every top-level argument line has
        var first = StringStart().Match(lines[1]);
        if (!first.Success) return null;
        var indent = first.Groups[1].Value;

        // app_name: from line 1 up to the uint32 line
        var idLine = -1;
        for (var i = 2; i < lines.Count; i++)
            if (lines[i].StartsWith(indent + "uint32 ", StringComparison.Ordinal) && UInt32Value().Match(lines[i]) is { Success: true }) { idLine = i; break; }
        if (idLine < 0) return null;
        if (!uint.TryParse(UInt32Value().Match(lines[idLine]).Groups[1].Value, out var replacesId)) return null;

        // app_icon, summary, body: from after the uint32 line up to the actions array. A body line of its own can look
        // like the array ("   array [" typed in the body), so each candidate is tried until the strings before it close.
        for (var i = idLine + 1; i < lines.Count; i++)
            if (lines[i].StartsWith(indent + "array", StringComparison.Ordinal) && ParseStrings(lines, idLine, i, indent, replacesId) is { } data)
                return data;
        return null;
    }

    private static NotificationData? ParseStrings(IReadOnlyList<string> lines, int idLine, int arrayLine, string indent, uint replacesId)
    {
        var starts = new List<int>();
        for (var i = idLine + 1; i < arrayLine; i++)
            if (lines[i].StartsWith(indent + "string \"", StringComparison.Ordinal)) starts.Add(i);
        // a body line of its own can look like an argument: the first two starts are app_icon and summary, the rest is body
        if (starts.Count < 3 || starts[0] != idLine + 1) return null;

        var appName = StringValue(lines, 1, idLine, indent);
        var appIcon = StringValue(lines, starts[0], starts[1], indent);
        var summary = StringValue(lines, starts[1], starts[2], indent);
        var body = StringValue(lines, starts[2], arrayLine, indent);
        if (appName is null || appIcon is null || summary is null || body is null) return null;
        return new NotificationData(appName, replacesId, appIcon, summary, body);
    }

    /// <summary>The raw value of the string argument on lines [from, to): the lines joined with newlines, without the
    /// leading <c>string "</c> and the final quote.</summary>
    private static string? StringValue(IReadOnlyList<string> lines, int from, int to, string indent)
    {
        var prefix = indent + "string \"";
        if (to <= from || !lines[from].StartsWith(prefix, StringComparison.Ordinal)) return null;
        var text = string.Join("\n", Enumerable.Range(from, to - from).Select(i => lines[i]))[prefix.Length..];
        text = text.TrimEnd(' ', '\t', '\r');
        if (!text.EndsWith('"')) return null;
        return text[..^1];
    }

    /// <summary>The string a hint's value line holds, or null: <c>variant             string "/tmp/a.png"</c>. The line is
    /// one level in from the dict entry, and the string ends at the last quote on it.</summary>
    internal static string? HintString(string line, string indent)
    {
        var prefix = indent + "      variant";
        if (!line.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var rest = line[prefix.Length..].TrimStart();
        if (!rest.StartsWith("string \"", StringComparison.Ordinal) || !rest.EndsWith('"') || rest.Length < 9) return null;
        return rest[8..^1];
    }

    [GeneratedRegex("^(\\s*)string \"")]
    private static partial Regex StringStart();

    [GeneratedRegex("""^\s*uint32\s+(\d+)\s*$""")]
    private static partial Regex UInt32Value();
}

/// <summary>Parsed data from a Notify D-Bus call.</summary>
/// <summary><c>ImagePath</c> is the image-path hint (or the older image_path): a picture the app saved as a file, which the
/// specification ranks above app_icon. The raw image-data hint is not read.</summary>
public sealed record NotificationData(string AppName, uint ReplacesId, string AppIcon, string Summary, string Body, string ImagePath = "");
