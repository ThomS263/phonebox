using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>The exit code and captured streams of a gh command.</summary>
internal sealed record GhRun(int ExitCode, string Output, string Error);

/// <summary>The status, bounded response body and first generic diagnostic of one gh api call.</summary>
internal sealed record GhApiResponse(int? StatusCode, string? Body, string? Message);

/// <summary>Runs gh without a shell and turns its output into a structured API response.</summary>
internal static class GitHubCli
{
    private const int MaxApiBodyBytes = 64 * 1024;
    private static readonly UTF8Encoding GhEncoding = new(encoderShouldEmitUTF8Identifier: false);
    // gh api ends its error message with the HTTP status, for example "gh: Not Found (HTTP 404)".
    private static readonly Regex HttpStatus = new(@"\(HTTP (?<status>[1-5][0-9]{2})\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static async Task<GhApiResponse> ApiAsync(string host, string path, CancellationToken ct,
        Func<string[], CancellationToken, Task<GhRun>>? run = null)
    {
        string[] args = ["api", "--hostname", host, path];
        return ParseApi(await (run ?? RunAsync)(args, ct));
    }

    internal static GhApiResponse ParseApi(GhRun run)
    {
        var outputFits = GhEncoding.GetByteCount(run.Output) <= MaxApiBodyBytes;
        if (run.ExitCode == 0) return new(200, outputFits ? run.Output : null, null);

        var match = HttpStatus.Match(run.Error);
        int? status = match.Success ? int.Parse(match.Groups["status"].Value) : null;
        var separator = run.Output.Length > 0 && run.Error.Length > 0 ? "\n" : "";
        var combined = run.Output + separator + run.Error;
        var body = GhEncoding.GetByteCount(combined) <= MaxApiBodyBytes ? combined : null;

        var line = HttpStatus.Replace(run.Error.Split('\n')[0], "").Trim();
        if (line.StartsWith("gh:", StringComparison.OrdinalIgnoreCase)) line = line[3..].TrimStart();
        var message = line switch
        {
            "unauthorized: not licensed to use Copilot"
                or "Resource not accessible by integration"
                or "Bad credentials"
                or "Not Found"
                or "Forbidden"
                or "Unauthorized"
                or "Too Many Requests"
                or "Internal Server Error" => line,
            _ => null
        };
        return new(status, body, message);
    }

    internal static async Task<GhRun> RunAsync(string[] args, CancellationToken ct)
    {
        var result = await ToolProcess.RunAsync(StartInfo(args), TimeSpan.FromSeconds(20), ct);
        return new GhRun(result.ExitCode, result.Output, result.Error);
    }

    /// <summary>Runs gh with a text on its standard input: for one too long for a command line, or that must not show in one.</summary>
    internal static async Task<GhRun> RunAsync(string[] args, string stdin, CancellationToken ct)
    {
        var start = StartInfo(args);
        start.StandardInputEncoding = GhEncoding;
        var result = await ToolProcess.RunAsync(start, TimeSpan.FromSeconds(20), ct, stdin);
        return new GhRun(result.ExitCode, result.Output, result.Error);
    }

    private static ProcessStartInfo StartInfo(string[] args)
    {
        var psi = new ProcessStartInfo("gh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = GhEncoding,
            StandardErrorEncoding = GhEncoding,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        return psi;
    }
}
