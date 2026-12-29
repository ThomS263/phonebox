using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// WorkBuddy's self-check card diagnostics: pure functions that answer whether the hook is
/// installed, the phone-approvals switch is on, and the agent's port matches what the hook
/// commands in the settings files point to. Each returns null when the answer cannot be
/// determined (file unreadable, missing), so the phone never sees a false "on" or "off".
/// </summary>
public static class WorkBuddyDoctor
{
    /// <summary>Whether the WorkBuddy hook is installed in any edition's settings file.</summary>
    public static bool HookInstalled() => WorkBuddyHook.Installed();

    /// <summary>Whether the phone-approvals switch is on in the current config.</summary>
    public static bool ApprovalsOn(AgentConfig cfg) => cfg.WorkBuddy.PhoneApprovals;

    private static readonly Lock CacheLock = new();
    private static (long At, int Port, bool? Matches)? _cached;

    /// <summary><see cref="PortMatches"/> for the "work" feed, which asks every few seconds for each stream: the
    /// settings files are read at most once every <see cref="WorkBuddyHook.CacheMs"/>.</summary>
    public static bool? PortMatchesCached(int currentPort)
    {
        lock (CacheLock)
        {
            var now = Environment.TickCount64;
            if (_cached is { } c && c.Port == currentPort && now - c.At < WorkBuddyHook.CacheMs) return c.Matches;
            var matches = PortMatches(currentPort, WorkBuddyHook.SettingsPaths);
            _cached = (now, currentPort, matches);
            return matches;
        }
    }

    /// <summary>
    /// Whether the agent's current port matches the port in every readable settings file's
    /// WorkBuddy permission hook command. Returns true when every readable hook matches,
    /// false when at least one readable hook points to another port, and null when no
    /// WorkBuddy permission hook could be read (all files missing, unreadable or without
    /// the hook). A file that cannot be read (IOException, JsonException) is skipped, not
    /// fatal: the other editions still answer.
    /// </summary>
    public static bool? PortMatches(int currentPort, IEnumerable<string> paths)
    {
        // a readable WorkBuddy permission hook pointing at another port decides the answer:
        // the card must not say "matches" while one edition's hook still targets the old agent
        var anyMatch = false;
        var anyMismatch = false;
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        foreach (var path in paths)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var root = JsonNode.Parse(SharedFile.ReadAllText(path), documentOptions: options);
                if (root is not JsonObject obj || obj["hooks"] is not JsonObject hooks) continue;
                // only the WorkBuddy permission hook, the same way ClaudeHook.Installed finds it
                if (hooks["PermissionRequest"] is not JsonArray groups) continue;
                foreach (var group in groups)
                {
                    if (group is not JsonObject go || go["hooks"] is not JsonArray hs) continue;
                    foreach (var h in hs)
                    {
                        if (!ClaudeHook.IsOurs(h, WorkBuddyHook.Endpoint)) continue;
                        if (PortOf(h) == currentPort) anyMatch = true;
                        else anyMismatch = true;
                    }
                }
            }
            // ArgumentException: a property written twice
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        }
        // one edition pointing elsewhere means the hook is stale: "does not match", even
        // when another edition is right
        if (anyMismatch) return false;
        return anyMatch ? true : null;
    }

    /// <summary>The port a WorkBuddy permission hook command points at: the digits right
    /// before the WorkBuddy endpoint, so "127.0.0.1:12345/api/hooks/workbuddy/permission"
    /// answers 12345 and a command that reaches another service on another port still
    /// answers its own. Null when the command has no such port (a hook IsOurs accepted
    /// always has one).</summary>
    private static int? PortOf(JsonNode hook)
    {
        if (hook is not JsonObject obj || obj["command"] is not JsonValue cv
            || !cv.TryGetValue<string>(out var cmd)) return null;
        const string hostPrefix = "127.0.0.1:";
        for (var pos = 0; (pos = cmd.IndexOf(hostPrefix, pos, StringComparison.Ordinal)) >= 0; pos += hostPrefix.Length)
        {
            var i = pos + hostPrefix.Length;
            var digitsStart = i;
            while (i < cmd.Length && char.IsAsciiDigit(cmd[i])) i++;
            if (i > digitsStart
                && cmd.AsSpan(i).StartsWith(WorkBuddyHook.Endpoint.AsSpan(), StringComparison.Ordinal)
                // the endpoint must end there, as in ClaudeHook.IsOurs
                && (i + WorkBuddyHook.Endpoint.Length == cmd.Length || !ClaudeHook.IsPathChar(cmd[i + WorkBuddyHook.Endpoint.Length]))
                && int.TryParse(cmd.AsSpan(digitsStart, i - digitsStart), out var port))
                return port;
        }
        return null;
    }
}
