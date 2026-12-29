using System.ComponentModel;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace PhoneBox.Agent;

/// <summary>
/// Settings › Phone connection: launches a user-installed <c>scrcpy</c> window for a phone that is already connected over ADB.
/// Local only: <c>/api/adb/mirror</c> is on neither the Wi-Fi allow-list (<see cref="Lan.AllowedOverLan"/>) nor the USB
/// tunnel's (<see cref="UsbLink.Allowed"/>), so only the settings page on this computer can reach it. The page sends the
/// phone's id (never an ADB serial), and the agent looks up the attached serial itself.
/// </summary>
internal static class ScrcpyMirror
{
    internal sealed record Request(string? Id);

    /// <summary>
    /// Result of trying to launch scrcpy. <see cref="ErrorKind"/> is one of <c>"missing"</c>, <c>"unknown"</c> or
    /// <c>"failed"</c>; for <c>"failed"</c>, <see cref="Error"/> carries the last line scrcpy wrote before exiting.
    /// </summary>
    internal sealed record Outcome(bool Ok, string? ErrorKind = null, string? Error = null);

    internal static readonly Dictionary<string, string> Messages = new()
    {
        ["missing"] = "scrcpy is not installed on this computer.",
        ["unknown"] = "This phone is not connected over ADB.",
        ["failed"] = "scrcpy could not start.",
    };

    /// <summary>How long we wait after starting scrcpy to catch an immediate exit and report its last line.</summary>
    internal static TimeSpan StartupGrace = TimeSpan.FromSeconds(2); // it asks adb for the phone first, which takes about a second

    private const int MaxErrorLength = 240;

    /// <summary>Finds the user-installed scrcpy executable using the agent's standard tool lookup (tests replace it).</summary>
    internal static Func<string?> FindProgram = () => ToolProcess.Find("scrcpy");

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/adb/mirror", async (Request request, AdbReverse adb, UsbLink usbLink, ConfigStore cfg,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            var outcome = await StartAsync(
                request.Id,
                adb.AllDevices,
                adb.DeviceEntries(),
                usbLink.SerialsForDevice,
                () => AdbReverse.FindAdb(cfg.Get().AdbPath),
                logs.CreateLogger("PhoneBox.Agent.ScrcpyMirror"),
                ct,
                serialsForHw: adb.SerialsForHw);
            if (outcome.Ok) return Results.Ok(new { ok = true });
            var body = new { ok = false, errorKind = outcome.ErrorKind, error = outcome.Error };
            return outcome.ErrorKind == "unknown" ? Results.NotFound(body) : Results.BadRequest(body);
        });
    }

    /// <summary>
    /// Builds the <see cref="ProcessStartInfo"/> for scrcpy: no shell, <c>-s &lt;serial&gt;</c> via <c>ArgumentList</c>,
    /// and PhoneBox's own <c>adb</c> passed via the <c>ADB</c> environment variable so scrcpy does not restart the ADB server.
    /// </summary>
    internal static ProcessStartInfo BuildStartInfo(string scrcpyExe, string serial, string? adbExe)
    {
        var start = new ProcessStartInfo(scrcpyExe);
        start.ArgumentList.Add("-s");
        start.ArgumentList.Add(serial);
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.WorkingDirectory = AppPaths.NeutralCwd;
        if (!string.IsNullOrEmpty(adbExe))
            start.Environment["ADB"] = adbExe;
        return start;
    }

    /// <summary>
    /// Resolves a phone id (a <see cref="PhoneRegistry"/> device id known to <see cref="UsbLink"/>, or a remembered phone's
    /// hardware serial known to <see cref="AdbReverse"/> or <see cref="DeviceEntry.Hw"/>) to an attached ADB serial.
    /// Collects candidates from all sources before picking so USB is always preferred over Wi-Fi.
    /// Never treats an arbitrary request string as an ADB serial.
    /// </summary>
    internal static string? ResolveSerial(string? id, IReadOnlyCollection<string> attachedDevices,
        IReadOnlyList<DeviceEntry> entries, Func<string, string[]>? serialsForDevice = null,
        Func<string, string[]>? serialsForHw = null)
    {
        if (string.IsNullOrWhiteSpace(id) || attachedDevices.Count == 0) return null;
        var attached = new HashSet<string>(attachedDevices, StringComparer.Ordinal);
        var candidates = new List<string>();
        if (serialsForDevice is not null)
            candidates.AddRange(serialsForDevice(id));
        if (serialsForHw is not null)
            candidates.AddRange(serialsForHw(id));
        candidates.AddRange(entries
            .Where(e => string.Equals(e.Hw, id, StringComparison.Ordinal))
            .SelectMany(e => e.Serials));

        var matched = candidates.Where(attached.Contains).Distinct(StringComparer.Ordinal).ToArray();
        return matched.FirstOrDefault(s => !AgentConfig.IsNetworkSerial(s)) ?? matched.FirstOrDefault();
    }

    /// <summary>Last non-empty line from stderr (preferred) or stdout, without control characters, clipped to <see cref="MaxErrorLength"/>.</summary>
    internal static string? LastLine(string? error, string? output)
    {
        static string? From(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var line = text.Split('\n')
                .Select(l => new string(l.Where(c => !char.IsControl(c)).ToArray()).Trim())
                .LastOrDefault(l => l.Length > 0);
            if (line is null) return null;
            return line.Length > MaxErrorLength ? line[..MaxErrorLength] : line;
        }
        return From(error) ?? From(output);
    }

    internal static async Task<Outcome> StartAsync(
        string? id,
        IReadOnlyCollection<string> attachedDevices,
        IReadOnlyList<DeviceEntry> entries,
        Func<string, string[]>? serialsForDevice,
        Func<string?> findAdb,
        ILogger log,
        CancellationToken ct,
        Func<string?>? findProgram = null,
        Func<ProcessStartInfo, Process?>? startProcess = null,
        TimeSpan? startupGrace = null,
        Func<bool>? sessionEnding = null,
        Func<string, string[]>? serialsForHw = null)
    {
        ct.ThrowIfCancellationRequested();
        var scrcpyExe = (findProgram ?? FindProgram)();
        if (string.IsNullOrEmpty(scrcpyExe))
            return new Outcome(false, "missing", Messages["missing"]);

        var serial = ResolveSerial(id, attachedDevices, entries, serialsForDevice, serialsForHw);
        if (serial is null)
            return new Outcome(false, "unknown", Messages["unknown"]);

        if ((sessionEnding ?? (() => AdbReverse.SessionEnding))())
            return new Outcome(false, "failed", Messages["failed"]);

        var adbExe = findAdb();
        var start = BuildStartInfo(scrcpyExe, serial, adbExe);

        Process? process;
        try
        {
            process = (startProcess ?? Process.Start)(start);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            log.LogWarning("scrcpy: could not start ({Message})", ex.Message);
            return new Outcome(false, "failed", LastLine(ex.Message, null) ?? Messages["failed"]);
        }

        if (process is null)
            return new Outcome(false, "failed", Messages["failed"]);

        // Drain both pipes asynchronously so a running scrcpy window cannot block on a full pipe.
        var stdoutTask = DrainAsync(process.StandardOutput);
        var stderrTask = DrainAsync(process.StandardError);
        var grace = startupGrace ?? StartupGrace;

        // Once scrcpy has started, do not tie the grace wait or its output pipes to the HTTP request token:
        // closing the page during the first two seconds must not disrupt a running scrcpy window.
        var exitTask = process.WaitForExitAsync(CancellationToken.None);
        var finished = await Task.WhenAny(exitTask, Task.Delay(grace));
        if (finished != exitTask)
        {
            // Still running after the grace window: let it run detached and dispose once it exits.
            log.LogInformation("scrcpy: started for {Serial}", serial);
            _ = exitTask.ContinueWith(_ =>
            {
                CloseQuietly(process.StandardOutput);
                CloseQuietly(process.StandardError);
                process.Dispose();
            }, TaskScheduler.Default);
            return new Outcome(true);
        }

        await exitTask;
        string outText = "", errText = "";
        try { outText = await stdoutTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        try { errText = await stderrTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        var code = process.ExitCode;
        CloseQuietly(process.StandardOutput);
        CloseQuietly(process.StandardError);
        process.Dispose();

        if (code == 0) return new Outcome(true);
        var line = LastLine(errText, outText) ?? Messages["failed"];
        log.LogWarning("scrcpy: exited with code {Code} ({Line})", code, line);
        return new Outcome(false, "failed", line);
    }

    private static async Task<string> DrainAsync(StreamReader reader)
    {
        try { return await reader.ReadToEndAsync(); }
        catch { return ""; }
    }

    private static void CloseQuietly(IDisposable stream)
    {
        try { stream.Dispose(); } catch { }
    }
}
