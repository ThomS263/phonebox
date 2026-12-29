using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PhoneBox.Agent;

/// <param name="Status">busy | waiting | shell | idle</param>
/// <param name="Title">The chat's title: carried only while the user shares session titles — Claude Code's own setting, "Show OpenCode session titles" for OpenCode, or "Show Antigravity chat titles on the phone" for Antigravity.</param>
/// <param name="Heartbeat">The timestamp the tool's own freshness is judged on (WorkBuddy's lastHeartbeat).
/// Distinct from <see cref="AgentSession.Since"/>: a status-change time is not a heartbeat. Null for
/// tools that report no heartbeat, so a stale badge keyed on this never fires for them.</param>
/// <param name="Recent">Whether the tool's own feed (WorkBuddy's heartbeat) is fresh, judged on this
/// computer's clock — not the phone's. Null for tools that report no feed freshness.</param>
/// <param name="CodexCompletedAt">When Codex last completed a turn successfully, even if another turn
/// is already running. Zero before the first completion and null for other tools.</param>
/// <param name="UntitledName">The name this row should use when no chat title is shared: a WorkBuddy
/// workspace's display name or its folder. Kept even while titles are on, so the read-time projection can
/// fall back to it the moment sharing is switched off, without waiting for the next two-second refresh.</param>
/// <param name="Activity">What a Claude Code session is doing now, from its hooks (<see cref="AiActivity"/>): reading,
/// searching, working, testing, thinking, or for a few seconds tests_ok, tests_fail or error. Null for other tools.</param>
/// <param name="ActivityId">With a result in <paramref name="Activity"/>, a mark that tells one result from the next (only
/// compared for equality, never read as a time). Null otherwise.</param>
/// <param name="Credits">The credits a session has used, for tools that bill in credits instead of tokens (Kiro). Null
/// for other tools.</param>
/// <param name="ContextPercent">How full the session's context window is, 0-100, when the tool reports a share
/// instead of token counts (Kiro). Null for other tools.</param>
public sealed record AgentSession(string Id, string Tool, string Name, string Project, string Status,
    string? WaitingFor, long Since, long StartedAt, int? Pid = null,
    string? Model = null, string? Effort = null, long? TotalTokens = null, long? InputTokens = null,
    long? OutputTokens = null, long? CachedInputTokens = null, long? ReasoningTokens = null,
    long? LastInputTokens = null, long? ContextWindow = null, long? TurnStartedAt = null,
    string? Outcome = null, string? LastTool = null, string? Title = null,
    long? Heartbeat = null, bool? Recent = null, long? CodexCompletedAt = null, string? UntitledName = null,
    string? Activity = null,
    long? ActivityId = null,
    double? Credits = null,
    double? ContextPercent = null);

/// <summary>
/// Watches running AI coding sessions (local and read-only):
///  - Claude Code: ~/.claude/sessions/{pid}.json (status files written by Claude Code itself)
///  - Codex: the latest events in recent rollout files under ~/.codex/sessions
///  - Grok: recent session metadata under ~/.grok/sessions (or GROK_HOME)
///  - Cursor (opt-in): recent agent transcripts under ~/.cursor/projects/*/agent-transcripts
///  - Antigravity (opt-in): recent user transcripts under ~/.gemini/antigravity/brain and ~/.gemini/antigravity-cli/brain
///  - OpenCode (opt-in): recent sessions from the local HTTP API of its background service (native and in WSL), and
///    from its own database (~/.local/share/opencode/opencode.db, read-only) when it runs in a terminal
///  - Pi (opt-in): recent sessions from the JSONL files under ~/.pi/agent/sessions
///  - Gentle Shell (opt-in): recent sessions from the JSONL files under ~/.gentle-shell/agent/sessions (Gentle Shell
///    is Pi with its own agent folder, so it is read by the same reader and shown as its own tool)
///  - Vibe (opt-in): recent sessions from Mistral Vibe's unified session store ($VIBE_HOME/logs/session/unified/ or ~/.vibe/logs/session/unified/)
///  - zcode (opt-in): recent sessions from the agent folders under ~/.zcode/cli/agents
///  - MiniMax Code (opt-in): recent sessions from the dated session folders under ~/.minimax/v2/sessions
///  - Command Code (opt-in): recent sessions from the transcript files under ~/.commandcode/projects
///  - Hermes (opt-in): recent sessions from Hermes Agent's read-only SQLite store ($HERMES_HOME/state.db, %LOCALAPPDATA%\hermes on Windows)
///  - Cline (opt-in): recent sessions from Cline's own session store (CLINE_SESSION_DATA_DIR or ~/.cline/data/sessions)
///  - Kiro (opt-in): recent sessions of the Kiro IDE and CLI from ~/.kiro/sessions (session.json and the end of
///    messages.jsonl), with ~/.kiro/session-leases telling which ones a running Kiro holds
///  - GitHub Copilot (opt-in): app and CLI sessions from ~/.copilot/data.db and session-store.db; host and
///    running WSL distributions on Windows are independent switches, and titles are shared only when enabled
/// </summary>
public sealed partial class SessionMonitor(ILogger<SessionMonitor> log, ConfigStore? config = null) : BackgroundService
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly ConcurrentDictionary<string, (DateTime LastWrite, long Length, string Cwd, bool AutoReview)> _codexMetadata = new();
    private readonly CopilotSessions.StoreCache _copilotStoreCache = new();
    private readonly ConcurrentDictionary<string, (DateTime LastWrite, long Length, CodexDetails Details)> _codexDetails = new();
    // the rows and the extra Claude Code folder each was read from (session id -> folder), published together so a
    // conversation is read from the folder that produced its row
    private sealed record Published(IReadOnlyList<AgentSession> Sessions, IReadOnlyDictionary<string, string> ExtraDirs,
        IReadOnlyDictionary<string, OpenCodeApprovals.ServiceInfo>? OpenCodeSources = null, bool WatchWsl = false);

    // Resolve against one poll. A database-only row has no service; never try its id against other services.
    internal OpenCodeApprovals.ServiceInfo? OpenCodeSource(string id, bool watchWsl)
    {
        var p = _pub;
        return p.WatchWsl == watchWsl && p.Sessions.Any(s => s.Tool == "opencode" && s.Id == id)
            ? p.OpenCodeSources?.GetValueOrDefault(id) : null;
    }
    private volatile Published _pub = new([], new Dictionary<string, string>());
    // per sessions root: ~/.codex's and each extra Codex home's
    private readonly ConcurrentDictionary<string, CodexDiscovery> _codexDiscovery = new();
    /// <summary>The rollout files of a Codex root found recently, and each file's size and last activity as of this scan.</summary>
    private sealed record CodexDiscovery(long Next, string[] Files, Dictionary<string, (long Length, DateTime Active)> Seen);
    // per projects root: the Windows one and, with WSL watching on, each running distro's
    private readonly ConcurrentDictionary<string, (long Next, string[] Files)> _cursorDiscovery = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DateTime LastWrite, long Length, string? Role)> _cursorRoles = new();
    private Dictionary<string, string>? _cursorProjectNames;
    private long _nextCursorProjectMap;

    /// <summary>
    /// The sessions, for everything that sends them anywhere (the live stream, /api/work, the rules). This is the one
    /// place they leave this class, so the title settings are applied here: Claude Code's chats carry a title only
    /// while Settings › Claude Code › "Show session titles on the phone" is on, OpenCode's only while
    /// Settings › General › "Show OpenCode session titles" is on, Antigravity's only while
    /// Settings › General › "Show Antigravity chat titles on the phone" is on, and Pi's only while
    /// Settings › General › "Show Pi session titles" is on. An OpenCode row whose sharing was just turned off
    /// also loses the title from its Name — the reader puts the short session id there when titles are off, and the
    /// next monitor refresh (about two seconds) does the same; until then this keeps the title off the phone.
    /// A WorkBuddy row carries its chat title in Name/Project instead of Title, so it is projected back onto
    /// UntitledName here as soon as "Show WorkBuddy session titles" is off, without the two-second wait.
    /// </summary>
    public IReadOnlyList<AgentSession> Snapshot() => Shown(_pub.Sessions);

    /// <summary>The sessions (as <see cref="Snapshot"/>) and the extra Claude Code config folder <paramref name="sessionId"/>
    /// runs from (null for ~/.claude and WSL), both from one published read.</summary>
    public (IReadOnlyList<AgentSession> Sessions, string? ClaudeDir) ConversationSource(string sessionId)
    {
        var p = _pub;
        return (Shown(p.Sessions), p.ExtraDirs.GetValueOrDefault(sessionId));
    }

    private IReadOnlyList<AgentSession> Shown(IReadOnlyList<AgentSession> all)
    {
        if (all.Any(s => s.Tool == "workbuddy") && config?.Get().WorkBuddy.Sessions != true)
            all = all.Where(s => s.Tool != "workbuddy").ToList();
        // Copilot is opt-in: one switch for this computer and one for running WSL distributions (Windows only).
        // Turning both off removes rows already published before the next scan replaces the list.
        if (all.Any(s => s.Tool == "copilot") && config?.Get().Copilot.Sessions != true
            && !(OperatingSystem.IsWindows() && config?.Get().Copilot.WatchWsl == true))
            all = all.Where(s => s.Tool != "copilot").ToList();
        // DSH sessions are opt-in the same way: turning the switch off also hides rows already published before the
        // next scan replaces the list.
        if (all.Any(s => s.Tool == "dsh") && config?.Get().Dsh.Sessions != true)
            all = all.Where(s => s.Tool != "dsh").ToList();
        // A WorkBuddy row keeps its chat title in Name/Project and leaves Title null, so neither
        // shortcut below can see it. Both have to know the WorkBuddy switch: otherwise a title
        // would stay on the phone until the next two-second refresh replaced the row.
        var workbuddy = config?.Get().WorkBuddy.ShareSessionTitles ?? false;
        if (workbuddy && !all.Any(s => s.Title is not null)) return all;
        var claude = ShareTitles;
        var opencode = config?.Get().OpenCode.ShareSessionTitles ?? false;
        var antigravity = config?.Get().Antigravity.ShareSessionTitles ?? false;
        var pi = config?.Get().Pi.ShareSessionTitles ?? false;
        var gentleShell = config?.Get().GentleShell.ShareSessionTitles ?? false;
        var vibe = config?.Get().Vibe.ShareSessionTitles ?? false;
        var zcode = config?.Get().Zcode.ShareSessionTitles ?? false;
        var minimaxCode = config?.Get().MiniMaxCode.ShareSessionTitles ?? false;
        var commandCode = config?.Get().CommandCode.ShareSessionTitles ?? false;
        var hermes = config?.Get().Hermes.ShareSessionTitles ?? false;
        var cline = config?.Get().Cline.ShareSessionTitles ?? false;
        var kiro = config?.Get().Kiro.ShareSessionTitles ?? false;
        var copilot = config?.Get().Copilot.ShareSessionTitles ?? false;
        var dsh = config?.Get().Dsh.ShareSessionTitles ?? false;
        if (claude && opencode && antigravity && pi && gentleShell && vibe && zcode && minimaxCode && commandCode && cline && kiro && workbuddy && hermes && copilot && dsh) return all;
        return all.Select(s => s.Tool switch
        {
            "claude" when !claude => s with { Title = null },
            "opencode" when !opencode => s with { Title = null, Name = OpenCodeSessions.ShortId(s.Id["opencode:".Length..]) },
            "antigravity" when !antigravity => s with { Title = null },
            "pi" when !pi => s with { Title = null },
            "gentle-shell" when !gentleShell => s with { Title = null },
            "vibe" when !vibe => s with { Title = null },
            "zcode" when !zcode => s with { Title = null, Name = s.UntitledName ?? s.Name },
            "minimax-code" when !minimaxCode => s with { Title = null, Name = s.UntitledName ?? s.Name },
            "commandcode" when !commandCode => s with { Title = null, Name = s.UntitledName ?? s.Name, Project = s.UntitledName ?? s.Project },
            "cline" when !cline => s with { Title = null, Name = s.UntitledName ?? s.Name, Project = s.UntitledName ?? s.Project },
            "kiro" when !kiro => s with { Title = null, Name = s.UntitledName ?? s.Name },
            "copilot" when !copilot => s with { Title = null, Name = string.IsNullOrWhiteSpace(s.Project) ? "Copilot" : s.Project },
            "workbuddy" when !workbuddy => s with { Title = null, Name = s.UntitledName ?? s.Name, Project = s.UntitledName ?? s.Project },
            "hermes" when !hermes => s with { Title = null },
            "dsh" when !dsh => s with { Title = null, Name = s.UntitledName ?? s.Name },
            _ => s,
        }).ToList();
    }

    private bool ShareTitles => config?.Get().Claude.ShareSessionTitles ?? false;

    /// <summary>For tests: what the monitor has read, without running its loop.</summary>
    internal IReadOnlyList<AgentSession> Sessions { set => _pub = _pub with { Sessions = value }; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var list = new List<AgentSession>();
            try { list.AddRange(ReadClaude(titles: ShareTitles)); } catch (Exception ex) { log.LogDebug("claude sessions: {Msg}", ex.Message); }
            var (extraRows, extraDirs) = ReadExtraClaude(config?.Get().Claude.ExtraCredentialDirs ?? [], taken: list.Select(s => s.Id).ToList());
            list.AddRange(extraRows);
            try { list.AddRange(ReadCodex()); } catch (Exception ex) { log.LogDebug("codex sessions: {Msg}", ex.Message); }
            list.AddRange(ReadExtraCodex(config?.Get().CodexBar.ExtraCodexHomes ?? []));
            try { list.AddRange(ReadGrok()); } catch (Exception ex) { log.LogDebug("grok sessions: {Msg}", ex.Message); }
            if (config?.Get().WorkBuddy.Sessions == true)
            {
                // the switch rides down to the reader: a title is the chat's own words, so it is
                // read only while you share them (see ReadWorkBuddy). Both editions are read
                // under the one switch; a chat belongs to the edition whose own files answer.
                var wb = config!.Get().WorkBuddy;
                var wbTitles = wb.ShareSessionTitles;
                // The context token count is another number read from the same transcript tail as
                // the usage card, so it rides ShowUsage rather than a switch of its own: no rows,
                // no tail, no number. It is drawn through each row's own details, like Pi's.
                var wbUsage = wb.ShowUsage;
                try { list.AddRange(ReadWorkBuddy(titles: wbTitles, showUsage: wbUsage)); }
                catch (Exception ex) { log.LogDebug("workbuddy sessions: {Kind}", ex.GetType().Name); }
                try { list.AddRange(ReadWorkBuddy(titles: wbTitles, showUsage: wbUsage, edition: WorkBuddyEdition.Global)); }
                catch (Exception ex) { log.LogDebug("workbuddy-ai sessions: {Kind}", ex.GetType().Name); }
            }
            // OpenCode sessions are off until Settings › General › "Show OpenCode sessions" is enabled; while off,
            // the service is not read at all — not even the every-2-seconds GET.
            var sources = new Dictionary<string, OpenCodeApprovals.ServiceInfo>();
            var watchWsl = false;
            if (config?.Get().OpenCode.Sessions == true)
            {
                var opencode = config!.Get().OpenCode;
                var fromService = new List<AgentSession>();
                watchWsl = opencode.WatchWsl;
                try { fromService = await OpenCodeSessions.ReadAsync(log, ct, wslEnabled: watchWsl, titles: opencode.ShareSessionTitles, sources: sources); }
                catch (Exception ex) { log.LogDebug("opencode sessions: {Msg}", ex.Message); }
                list.AddRange(fromService);
                // OpenCode run in a terminal has no service to ask: its sessions come from its own database instead.
                // A session the service already reported keeps the service's row.
                try
                {
                    var seen = fromService.Select(s => s.Id).ToHashSet();
                    list.AddRange(OpenCodeDb.Read(titles: opencode.ShareSessionTitles).Where(s => !seen.Contains(s.Id)));
                }
                catch (Exception ex)
                {
                    // Any failure, not only I/O: nothing around this loop catches, so one odd exception type from a future
                    // OpenCode schema would stop the monitor for every tool. Only the type is logged (the message can carry a path).
                    log.LogDebug("opencode database: {Kind}", ex.GetType().Name);
                }
            }
            else
            {
                OpenCodeDb.ClearCache();
            }
            // Cursor sessions are off until Settings › General › Cursor sessions is enabled.
            if (config?.Get().Cursor.Sessions == true)
            {
                try { list.AddRange(ReadCursor()); } catch (Exception ex) { log.LogDebug("cursor sessions: {Msg}", ex.Message); }
            }
            // Pi and Gentle Shell sessions are each off until their switch in Settings › General is enabled. They share
            // one session format and one reader; only the agent folder and the tool id differ, so a machine with both
            // shows two entries.
            var piSources = PiSources(config?.Get().Pi, config?.Get().GentleShell);
            var piTitles = config?.Get().Pi.ShareSessionTitles == true;
            var shellTitles = config?.Get().GentleShell.ShareSessionTitles == true;
            foreach (var source in piSources)
            {
                try { list.AddRange(ReadPi(source.SessionsRoot, titles: source.Tool == PiTool ? piTitles : shellTitles, tool: source.Tool)); }
                catch (Exception ex) { log.LogDebug("{Tool} sessions: {Msg}", source.Tool, ex.Message); }
            }
            // A switch that is now off forgets its own folder, so the privacy page's "turning the setting off forgets
            // what was read" holds for each agent while the other keeps running.
            TrimPiCache(piSources.Select(source => source.SessionsRoot));
            // Antigravity sessions are off until Settings › General › Antigravity sessions is enabled.
            if (config?.Get().Antigravity.Sessions == true)
            {
                try { list.AddRange(ReadAntigravity(titles: config!.Get().Antigravity.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("antigravity sessions: {Msg}", ex.Message); }
            }
            else
            {
                ClearAntigravityCache();
            }
            // Vibe sessions are off until Settings › General › Vibe sessions is enabled.
            if (config?.Get().Vibe.Sessions == true)
            {
                try { list.AddRange(ReadVibe(titles: config!.Get().Vibe.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("vibe sessions: {Msg}", ex.Message); }
                TrimVibeCache([VibeSessionRoot()]);
            }
            else
            {
                ClearVibeCache();
            }
            // zcode sessions are off until Settings > General > zcode sessions is enabled.
            if (config?.Get().Zcode.Sessions == true)
            {
                try { list.AddRange(ReadZcode(titles: config!.Get().Zcode.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("zcode sessions: {Msg}", ex.Message); }
            }
            else
            {
                // the switch is off: what was found is forgotten, as the privacy page promises
                ClearZcodeCache();
            }
            // MiniMax Code sessions are off until Settings > General > MiniMax Code sessions is enabled.
            if (config?.Get().MiniMaxCode.Sessions == true)
            {
                try { list.AddRange(ReadMiniMaxCode(titles: config!.Get().MiniMaxCode.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("minimax code sessions: {Msg}", ex.Message); }
            }
            // Command Code sessions are off until Settings › General › Command Code sessions is enabled.
            if (config?.Get().CommandCode.Sessions == true)
            {
                try { list.AddRange(ReadCommandCode(titles: config!.Get().CommandCode.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("command code sessions: {Msg}", ex.Message); }
            }
            else
            {
                // the switch is off: the store is not walked at all, so what was read is forgotten
                ClearCommandCodeCache();
            }
            // Hermes sessions are off until Settings › General › Hermes sessions is enabled. Its SQLite store is read
            // read-only, only while the switch is on, so turning it off stops the read entirely.
            if (config?.Get().Hermes.Sessions == true)
            {
                try { list.AddRange(ReadHermes(titles: config!.Get().Hermes.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("hermes sessions: {Msg}", ex.Message); }
            }
            // Cline sessions are off until Settings › General › Cline sessions is enabled.
            if (config?.Get().Cline.Sessions == true)
            {
                try { list.AddRange(ReadCline(titles: config!.Get().Cline.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("cline sessions: {Msg}", ex.Message); }
            }
            else
            {
                // The setting is off: what was read is forgotten, as the privacy page promises.
                ClearClineCache();
            }
            // Kiro sessions are off until Settings › General › Kiro sessions is enabled.
            if (config?.Get().Kiro.Sessions == true)
            {
                try { list.AddRange(ReadKiro(titles: config!.Get().Kiro.ShareSessionTitles)); }
                catch (Exception ex) { log.LogDebug("kiro sessions: {Msg}", ex.Message); }
            }
            else
            {
                ClearKiroCache();
            }
            // DSH sessions are off until Settings › DeepSeek Harness › "Show DSH sessions" is enabled: the session log
            // holds the prompts and the replies, so reading it is opt-in like the other agents' transcripts.
            if (config?.Get().Dsh.Sessions == true)
            {
                try { var dsh = config!.Get().Dsh; list.AddRange(ReadDsh(titles: dsh.ShareSessionTitles, home: dsh.Home)); }
                catch (Exception ex) { log.LogDebug("dsh sessions: {Msg}", ex.Message); }
            }
            else
            {
                ClearDshCache();
            }
            // Only the sessions switch gates the scan; the conversation switch gates the on-demand transcript reads.
            // Turning it off drops those cached transcripts too, without clearing the session rows.
            if (config?.Get().Dsh.ShareConversation != true) DshTranscript.Clear();
            // Claude Code and Cursor inside WSL (Windows only; each off until its "Also watch … in WSL" is on)
            var cfg = config?.Get();
            // One `wsl.exe --list --running` query per round at most, asked only when a WSL read is due, and shared by
            // the Copilot and the Claude Code/Cursor WSL reads that follow it.
            // The quick Claude Code/Cursor reads go first, so they follow the query directly; the Copilot copies come after.
            var wslRunning = new Lazy<IReadOnlyList<WslHomes.Entry>>(() => WslHomes.Running());
            IReadOnlyList<AgentSession> wslRows = [], copilotRows = [];
            try { wslRows = ReadWsl(cfg?.Claude.WatchWsl == true, cfg?.Cursor.Sessions == true && cfg.Cursor.WatchWsl, () => wslRunning.Value); }
            catch (Exception ex) { log.LogDebug("wsl sessions: {Msg}", ex.Message); }
            try { copilotRows = CopilotSessions.ReadAll(cfg?.Copilot ?? new(), Home, () => wslRunning.Value, OperatingSystem.IsWindows(), cache: _copilotStoreCache); }
            catch (Exception ex) { log.LogDebug("copilot sessions: {Kind}", ex.GetType().Name); }
            list.AddRange(copilotRows);
            list.AddRange(wslRows);
            _pub = new(list, extraDirs, sources, watchWsl);
            ClaudeTranscript.Trim(list.Where(s => s.Tool == "claude").Select(s => s.Id["claude:".Length..]), config?.Get().Claude.ShareConversation ?? false);
            KiroTranscript.Trim(list.Where(s => s.Tool == "kiro").Select(s => s.Id["kiro:".Length..]), config?.Get().Kiro.ShareConversation ?? false);
            await Task.Delay(2000, ct);
        }
    }

    // WSL is read less often than the native folders: a share read is a round trip into the VM, and each round
    // starts with a `wsl.exe --list --running` query.
    private const int WslRefreshMs = 5000;
    private IReadOnlyList<AgentSession> _wslSessions = [];
    private long _nextWsl;
    private (bool Claude, bool Cursor) _wslSources;
    // the distro and home each WSL Claude Code session was read from, for its conversation (session id -> where)
    private volatile IReadOnlyDictionary<string, (string Distro, string Home)> _wslHomes = new Dictionary<string, (string, string)>();

    /// <summary>The distro and home a Claude Code session's files are under when it runs inside WSL (null for a native
    /// one), so its conversation is read from the distro.</summary>
    public (string Distro, string Home)? WslOf(string sessionId) => _wslHomes.TryGetValue(sessionId, out var where) ? where : null;

    /// <summary>The home to read a session's conversation from: null for a native session, and for a WSL session only
    /// while its distro still runs (asked right before the read, so a distro that stopped since is not started by it).</summary>
    /// <param name="usable">False for a WSL session whose distro has stopped: nothing may be read for it.</param>
    /// <summary>Claude Code sessions of the extra config folders (Settings › Claude Code › other accounts). An id in
    /// <paramref name="taken"/> (already read from ~/.claude) is left out, so its row and its conversation come from one folder. Also returns the folder each row was read from (session id -> folder).</summary>
    internal (List<AgentSession> Rows, Dictionary<string, string> Dirs) ReadExtraClaude(IReadOnlyList<ClaudeCredentialDir> extra, Func<int, bool>? isAlive = null, IEnumerable<string>? taken = null)
    {
        var list = new List<AgentSession>();
        var dirs = new Dictionary<string, string>();
        var seen = new HashSet<string>(taken ?? []);
        foreach (var d in extra)
        {
            var dir = d.FullPath();
            try
            {
                foreach (var s in ReadClaude(isAlive: isAlive, titles: ShareTitles, configDir: dir))
                {
                    // one source per id: a folder listed twice, or a session copied from another account, shows once
                    if (!seen.Add(s.Id)) continue;
                    list.Add(s);
                    dirs[s.Id] = dir;
                }
            }
            catch (Exception ex) { log.LogDebug("claude sessions ({Label}): {Msg}", d.Label, ex.Message); }
        }
        return (list, dirs);
    }

    public string? ConversationHome(string sessionId, out bool usable, Func<string, bool>? isRunning = null)
    {
        usable = true;
        if (WslOf(sessionId) is not { } where) return null;
        usable = (isRunning ?? WslHomes.IsRunning)(where.Distro);
        return usable ? where.Home : null;
    }

    /// <summary>
    /// Claude Code sessions and Cursor chats of the running WSL distros' default users, refreshed every
    /// <see cref="WslRefreshMs"/>. The running-distro query comes right before the reads under its shares, so a
    /// distro that has stopped is not on the list and is not started by a read.
    /// </summary>
    /// <param name="running">The running distros; tests give their own, production asks wsl.exe.</param>
    internal IReadOnlyList<AgentSession> ReadWsl(bool claude, bool cursor, Func<IReadOnlyList<WslHomes.Entry>>? running = null)
    {
        if (!claude && !cursor) { _wslSessions = []; _wslHomes = new Dictionary<string, (string, string)>(); _nextWsl = 0; _wslSources = default; return []; }
        // a source turned on or off: the rows read with the other setting must not be shown until the next refresh
        if ((claude, cursor) != _wslSources) { _nextWsl = 0; _wslSources = (claude, cursor); }
        if (Environment.TickCount64 < _nextWsl) return _wslSessions;
        _nextWsl = Environment.TickCount64 + WslRefreshMs;
        var list = new List<AgentSession>();
        var homes = new Dictionary<string, (string Distro, string Home)>();
        foreach (var wsl in (running ?? (() => WslHomes.Running()))())
        {
            if (claude)
            {
                try
                {
                    foreach (var s in ReadClaude(wsl.Home, titles: ShareTitles, linuxAlive: (pid, start) => WslHomes.Alive(wsl.Root, pid, start)))
                    {
                        list.Add(s);
                        homes[s.Id] = (wsl.Distro, wsl.Home);
                    }
                }
                catch (Exception ex) { log.LogDebug("claude sessions in {Distro}: {Msg}", wsl.Distro, ex.Message); }
            }
            if (cursor)
            {
                try { list.AddRange(ReadCursor(Path.Combine(wsl.Home, ".cursor", "projects"))); }
                catch (Exception ex) { log.LogDebug("cursor sessions in {Distro}: {Msg}", wsl.Distro, ex.Message); }
            }
        }
        _wslHomes = homes;
        return _wslSessions = list;
    }

    /// <summary>
    /// Reads WorkBuddy's live chats, from its status files and, when none of those answer for a chat, from the
    /// transcript the chat keeps writing. The chat's own text is never read; the one
    /// store read is the *other* edition's id registry (see
    /// <see cref="RegisteredWorkBuddyIds"/>), only while both editions are installed,
    /// so a shared projects folder cannot make one edition claim the other's chats.
    /// The status files (as of WorkBuddy 2.176) carry: pid, lastHeartbeat, sessionId, cwd,
    /// startedAt, kind, processIdentity, updatedAt — and nothing about what the chat
    /// is doing: no waitingFor, no outcome, no approval flag (checked against real
    /// files). So a file whose heartbeat is under 90 s old reads busy; one over 90 s
    /// whose process still runs reads "unknown" — fail-loud, a lost feed never shows
    /// as a healthy one. A dead process's file is dropped, as before. When a future
    /// WorkBuddy writes a "status" (or "outcome") string there, a known state
    /// (working/completed/stopped/failed) is used as it is and any other word is
    /// judged by the heartbeat — nothing is taken at its word. And because no file
    /// written today names a state at all, the chat's own transcript settles the
    /// turn when the file cannot: quiet past 90 s and ending in a turn's own last
    /// word, it reads completed or failed — the same words the no-status-file
    /// fallback rows carry — while a transcript that says nothing leaves the
    /// heartbeat's word (busy, or unknown on a quiet one) standing.
    /// </summary>
    internal static IEnumerable<AgentSession> ReadWorkBuddy(string? homeDir = null, Func<int, bool>? isAlive = null, long? nowMs = null, bool titles = false,
        WorkBuddyEdition? edition = null, bool showUsage = false)
    {
        edition ??= WorkBuddyEdition.Cn;
        var home = homeDir ?? Home;
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var alive = isAlive ?? Alive;
        // Both sources answer for the same chat — the status file's sessionId is the transcript's own name — so
        // a machine that has both (a CLI run on 5.11, the app on 5.12) gets one row and not two. The status file
        // is read first and wins: it carries a pid this computer can check, which the transcript cannot.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var session in ReadWorkBuddyStatusFiles(home, alive, now, titles, edition, showUsage))
        {
            seen.Add(session.Id[edition.IdPrefix.Length..]);
            yield return session;
        }
        foreach (var session in ReadWorkBuddyTranscripts(home, now, seen, titles, edition, showUsage))
            yield return session;
    }

    /// <summary>
    /// WorkBuddy 5.12 starts its daemon inside the Electron main process
    /// (<c>app.asar/main/daemon-app-server-entry.js --stdio</c>) rather than spawning the CLI sidecar, and the
    /// registry in <c>~/.workbuddy/sessions</c> is written by the CLI alone: on this machine that folder's newest
    /// file was a day older than the chats being answered, and the phone saw no WorkBuddy row at all while
    /// <c>~/.workbuddy/tasks</c> had been written a minute before. The transcript is the source that does keep
    /// moving, and its file name is the session id the task list and the change record are already filed under,
    /// so a row found there gets its steps and its change summary with nothing else changed.
    /// A folder that exists but cannot be listed (a locked or inaccessible directory) is an
    /// empty answer, not a failure: the transcript fallback below must keep running, and an
    /// exception out of here would be swallowed by the caller's catch and cost the chats their rows.
    /// </summary>
    private static IEnumerable<AgentSession> ReadWorkBuddyStatusFiles(string home, Func<int, bool> alive, long now, bool titles, WorkBuddyEdition edition, bool showUsage = false)
    {
        var folder = Path.Combine(home, edition.Folder, "sessions");
        if (!Directory.Exists(folder)) yield break;
        string[] files;
        try { files = Directory.EnumerateFiles(folder, "*.json").ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the status directory cannot be listed: the status source answers nothing and
            // lets the transcript fallback answer for the chats instead
            yield break;
        }
        foreach (var file in files)
        {
            AgentSession? session = null;
            try
            {
                using var doc = JsonDocument.Parse(SharedFile.ReadAllText(file));
                var root = doc.RootElement;
                if (!root.TryGetProperty("pid", out var id) || !id.TryGetInt32(out var pid) || pid <= 0)
                    continue;
                if (Str(root, "kind") == "prewarm") continue;
                var sessionId = Str(root, "sessionId");
                var cwd = Str(root, "cwd") ?? "";
                // the host daemon's session is not a chat (see IsWorkBuddyHostDaemon): dropped
                // before the name is looked up, so the daemon's temp folder name never
                // leaves as the row's name
                if (IsWorkBuddyHostDaemon(cwd)) continue;
                // the workspace's display name wins, then the chat's own title — the
                // transcript's ai-title first (the word WorkBuddy wrote when it titled the
                // chat), the sidebar snapshot second (it catches up on its own save cadence)
                // — and the workspace folder is what is left. A status file and the
                // transcript beside it are the same chat: reading the snapshot first would
                // hand the row an older title than the transcript already holds.
                // Both titles are the chat's own words, kept on this computer only while you
                // share them: with the switch off the row is named the way it was before this
                // reader knew about titles at all — your display name for the workspace, or its
                // folder — so an untitled name never rides a stream you did not turn on.
                var untitled = WorkBuddyNames.For(cwd, home, edition) ?? Path.GetFileName(cwd.TrimEnd('\\', '/'));
                var project = titles
                    ? WorkBuddyNames.For(cwd, home, edition)
                        ?? WorkBuddyTranscriptTitle(sessionId, home, now, edition)
                        ?? WorkBuddyTitles.For(sessionId, home, edition)
                        ?? untitled
                    : untitled;
                var started = Long(root, "startedAt") ?? 0;
                var heartbeat = Long(root, "lastHeartbeat") ?? Long(root, "updatedAt") ?? started;
                var recent = heartbeat > 0 && now >= heartbeat && now - heartbeat < 90_000;
                // No live file today carries a status/outcome field (checked against real
                // files, WorkBuddy 2.176): when a future version writes one there, a known
                // state (working/completed/stopped/failed) becomes the row's state as it
                // is — "working" means a turn still runs, and any word outside the known
                // set is judged by the heartbeat's freshness, never taken at its word.
                // Nothing is invented while no field is there: a heartbeat over 90 s with
                // no outcome reads "unknown".
                var outcome = Str(root, "status") ?? Str(root, "outcome");
                var fielded = outcome is not null;
                // a future version may name states we have never seen ("waiting"…): a word
                // outside the known set says nothing on its own, so it is judged by the
                // heartbeat's freshness instead of being taken at its word
                outcome = outcome switch
                {
                    "completed" or "stopped" or "failed" => outcome,
                    _ => null,
                };
                var status = outcome ?? (recent ? "busy" : "unknown");
                // The transcript fallback, for the row the status file answers for: no real file
                // names a state (WorkBuddy 5.11.3 and 5.12 alike), so without this a chat whose
                // turn ended hours ago would read busy while the app runs and unknown — a lost
                // feed, fail-loud — for as long as the process lives, and never finished. The
                // transcript's own gates stand: a file written inside the last 90 s is a chat
                // mid-answer (the next turn may not be flushed yet), and an end the tail cannot
                // judge (a half-written record, a stamp this file cannot vouch for, an open tool
                // call) says nothing — the row keeps the status-file word above, silence included.
                // Only a settled end (acp-terminal-state, or the incomplete assistant message a
                // turn that died on a provider error leaves) changes it, to the same words the
                // no-status-file rows carry: never an invented finished.
                // A file that writes a status/outcome word at all — a known one taken above,
                // an unrecognised one judged by the heartbeat — keeps that word: the field's
                // own say beats the transcript's, the way the file beat the transcript for the
                // pid and the freshness it does carry.
                if (!fielded && outcome is null && sessionId is { Length: > 0 } chat && WorkBuddyIds.Usable(chat))
                    if (WorkBuddyTranscriptTurn(chat, home, edition, now) is { } settled)
                    {
                        status = settled;
                        outcome = settled;
                    }
                if (!alive(pid)) continue; // a dead process's file is dropped, as before
                session = new AgentSession(
                    Id: edition.IdPrefix + (string.IsNullOrWhiteSpace(sessionId) ? pid.ToString() : sessionId),
                    Tool: "workbuddy", Name: project, Project: project, UntitledName: untitled, Status: status,
                    WaitingFor: null, Since: Long(root, "updatedAt") ?? heartbeat, StartedAt: started, Pid: pid,
                    Model: Str(root, "model"), Outcome: outcome,
                    // the heartbeat the row's own freshness is judged on, not the status-change time
                    Heartbeat: heartbeat,
                    // the feed's freshness as this computer judges it, so the phone never compares
                    // its own clock against the computer's timestamps
                    Recent: recent,
                    // FR-10, narrowed: a status-file row replaces the transcript row for the same
                    // chat, so it carries the same Context count the transcript row would — read
                    // through the same tail and cache, gated by the switch. The pid was checked alive
                    // above, before the tail is read only for the count.
                    LastInputTokens: showUsage ? WorkBuddyTranscriptContextTokens(sessionId, home, edition, now) : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            { /* The status file can be replaced between poll ticks. */ }
            if (session is not null) yield return session;
        }
    }

    // A chat that keeps writing a transcript is a chat someone is in: three hours is far longer than a turn and far
    // shorter than the history ~/.workbuddy/projects holds (this machine had 340 workspace folders). The same window
    // Cursor's and Pi's readers use.
    private static readonly TimeSpan WorkBuddyTranscriptWindow = TimeSpan.FromHours(3);
    // A transcript's `timestamp` is written in Unix milliseconds, but that unit is not pinned by anything in the
    // record itself, and reading a seconds value as milliseconds would silently put a row's age in 1970 — so the
    // unit is decided by size rather than assumed (see TranscriptStampMs). This is the boundary: 1e11 is
    // 1973-03-03 read as milliseconds and 5138 read as seconds, so no timestamp of a chat inside the three-hour
    // window falls on the wrong side of it, and a file written before 1973 is never opened at all.
    private const long TranscriptSecondsCeiling = 100_000_000_000L;
    // A turn's last record is what says whether the chat is still working, and that is the end of the file: read a
    // tail, not the file. WorkBuddy writes one record per line and a long turn's line can be a whole tool result, so
    // the tail is generous — and the scan stops as soon as it finds a record it understands. The largest single
    // record measured in real transcripts was 1.32 MB, so the growth sequence stops at the tail cap below.
    private const int WorkBuddyTranscriptTailBytes = 64 * 1024;
    // How much of a transcript's end is ever decoded to find its last whole record: the read starts
    // at 64 KiB and grows by fours (64 KiB → 256 KiB → 1 MiB → 8 MiB) while its window holds no
    // complete record. This cap is the tail read's own: a record that outruns it is not chased
    // further — it is some blob, and the chat is named by its workspace folder instead of its cwd.
    // 8 MB covers the largest record measured with room, and a read this size on the two-second
    // frame stays a bounded cost even when it repeats. The file's own size is never a gate:
    // a transcript is one chat's whole history and grows without bound, and a resumed chat
    // whose history passed any fixed cap would be dropped though only this window is decoded.
    internal const long MaxWorkBuddyTailBytes = 8L * 1024 * 1024;
    // Walking every workspace folder costs about 40 ms on a machine with 340 of them (measured), and WorkFeed.Build
    // runs every two seconds: the walk is done once and its answer reused, the way Cursor's and Pi's discovery already
    // are. A chat started in the meantime shows up within the half minute, which is what those two readers accept too.
    private const int WorkBuddyDiscoveryMs = 30_000;
    // keyed by the projects root: two homes in one process (a test, or a WSL home) never share a listing
    private static readonly ConcurrentDictionary<string, (long Next, string[] Files)> WorkBuddyDiscovery = new(StringComparer.Ordinal);
    // A quiet transcript answers the same tail every frame it is asked about, so the tail's product — the cwd and
    // whether the last record outran the budget — is cached by the file's own stamp (its length and write time, both
    // in hand from the stat the row build already does): a quiet chat costs a stat a frame instead of a read, decode
    // and parse. Only the answer is cached, never the record itself, and a row's busy/idle are still judged on the
    // file's write time every frame. 512 is far more chats than one machine keeps inside the three-hour window; past
    // that the cache is cleared whole, which re-parses at most the fresh chats once — cheaper than evicting entries.
    private static readonly ConcurrentDictionary<string, ((long Length, long Ticks) Stamp, string? Cwd, bool Oversized, (long At, bool Ok)? EndedAt, string? AiTitle, long? ContextTokens)> WorkBuddyTailCache = new(StringComparer.Ordinal);
    private const int MaxWorkBuddyTailCacheEntries = 512;

    /// <summary>
    /// The chats WorkBuddy is in, read from the transcripts under <c>~/.workbuddy/projects/&lt;workspace&gt;/&lt;sessionId&gt;.jsonl</c>.
    /// A row is built only for a chat whose transcript moved inside <see cref="WorkBuddyTranscriptWindow"/>, and only
    /// when no status file already answered for it (<paramref name="skip"/> holds those session ids).
    /// <para>
    /// The id the row is given is the transcript's own file name, which is the session id WorkBuddy files the chat's
    /// task list and change record under — so <see cref="Progress"/> and <see cref="Changes"/> pick both up with no
    /// second lookup. The cwd comes from a record in the window decoded at the transcript's end (every record
    /// carries it) and is used only to name the chat: the folders themselves already say which workspace it belongs
    /// to, and a chat whose last record outruns the tail cap is still named by its workspace folder.
    /// </para>
    /// A transcript says nothing about the process, so the row carries no <see cref="AgentSession.Pid"/>.
    /// The turn's own state comes from its end: an <c>acp-terminal-state</c> reads completed with
    /// that record's time as the finish, an assistant <c>message</c> marked incomplete (a turn that
    /// died on a provider error) reads failed, the same word a status file would carry; anything
    /// else — a tool call still open, a user message awaiting its reply, a transcript written within
    /// the last 90 s — reads busy. Nothing in the file is sent except what a row already carries.
    /// </summary>
    private static IEnumerable<AgentSession> ReadWorkBuddyTranscripts(string home, long now, HashSet<string> skip, bool titles, WorkBuddyEdition edition, bool showUsage = false)
    {
        var root = Path.Combine(home, edition.Folder, "projects");
        if (!Directory.Exists(root)) yield break;
        // nowMs is injected by the tests and is the clock the rows are judged on, so the cutoff on the file times is
        // derived from it too: two clocks in one predicate would judge the same file twice and differently
        var windowMs = (long)WorkBuddyTranscriptWindow.TotalMilliseconds;
        var cutoff = DateTimeOffset.FromUnixTimeMilliseconds(now - windowMs).UtcDateTime;
        // A transcript alone cannot say which edition owns it: both editions can point their
        // projects roots at one physical folder (a symlink), and both readers would then claim
        // the same chat. The registry is the *other* edition's own workbuddy.db: a transcript
        // registered there belongs to that edition and is skipped here. A null set means "do
        // not filter" — the other edition is not installed, or its store cannot be read — and
        // the read stands as on a single-edition machine. The registry is cached per edition
        // root against the store's stamp.
        var otherIds = RegisteredWorkBuddyIds(home, edition.Other, now);

        foreach (var path in DiscoverWorkBuddyTranscripts(root, cutoff))
        {
            AgentSession? session = null;
            try
            {
                var file = new FileInfo(path);
                var id = Path.GetFileNameWithoutExtension(file.Name);
                // the id becomes the key the phone already holds this chat under and a path segment under tasks/:
                // an id this agent would refuse there is refused here too, rather than shown as a chat with no steps
                if (!WorkBuddyIds.Usable(id) || skip.Contains(id)) continue;
                // Both editions may read this same physical projects folder. A transcript the
                // *other* edition's DB registers belongs to that edition and is skipped here;
                // a null registry (the other edition absent or its store unreadable) means the
                // single-edition behaviour stands and every transcript is still considered.
                if (otherIds is not null && otherIds.Contains(id)) continue;
                // a path from the cached listing can be gone between the listing and the read
                if (!file.Exists) continue;
                var written = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                if (now - written >= windowMs || written > now) continue;

                // A quiet transcript answers the same tail until it is written to again, so the stamp
                // decides whether the file is read at all this frame; only the answer is cached (see
                // WorkBuddyTailCache), and busy/idle below are still judged on this frame's write time.
                var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                string? cwd;
                var oversized = false;
                (long At, bool Ok)? endedAt;
                string? aiTitle;
                long? contextTokens;
                if (WorkBuddyTailCache.TryGetValue(file.FullName, out var cached) && cached.Stamp == stamp)
                {
                    cwd = cached.Cwd;
                    oversized = cached.Oversized;
                    endedAt = cached.EndedAt;
                    aiTitle = cached.AiTitle;
                    contextTokens = cached.ContextTokens;
                }
                else
                {
                    // the tail is read only for the name and the newest context token count, and a
                    // false answer with the tail cap not exceeded is a file with no record in it at
                    // all — that chat is skipped as before; a record that outran the cap still makes
                    // a row, named by the workspace folder, so only the first kind of false is dropped.
                    // The reader owns its document and disposes it before returning: the caller
                    // never sees it, so no return path can leak one. The count comes from the tail
                    // already in memory — no second read, and no widening of the 64 KiB window.
                    if (!ReadWorkBuddyTranscriptTail(file.FullName, file.Length, out cwd, out oversized, out endedAt, out aiTitle, out contextTokens)) continue;
                    WorkBuddyTailCache[file.FullName] = (stamp, cwd, oversized, endedAt, aiTitle, contextTokens);
                    if (WorkBuddyTailCache.Count > MaxWorkBuddyTailCacheEntries) WorkBuddyTailCache.Clear();
                }
                // A record that outran the tail cap is never decoded, so there is no cwd for it: the
                // row is named by the workspace folder instead — the chat is not lost over its name.
                // The name order: a workspace you named wins, then the chat's own title — the
                // transcript's ai-title first (freshest), the sidebar snapshot second (covers
                // chats whose tail window holds no ai-title record) — and the workspace folder
                // is what is left. The title answers for an oversized tail too, where the cwd
                // never was read.
                // The title is the chat's own words and rides only while you share them: with the
                // switch off the row is named exactly as it was before titles existed — your display
                // name for the workspace, or its folder — so a title never reaches /api/stream or
                // /api/work on a switch that is off. The oversized branch keeps its own order,
                // because there the cwd was never read and the folder is all that is left.
                var untitled = oversized
                    ? WorkBuddyTranscriptProject(file, null)
                    : WorkBuddyNames.For(cwd, home, edition) ?? WorkBuddyTranscriptProject(file, cwd);
                var project = titles
                    ? oversized
                        ? (WorkBuddyTitles.For(id, home, edition) ?? aiTitle ?? untitled)
                        : WorkBuddyNames.For(cwd, home, edition)
                            ?? aiTitle ?? WorkBuddyTitles.For(id, home, edition)
                            ?? untitled
                    : untitled;
                if (string.IsNullOrWhiteSpace(project)) continue;
                // A transcript whose end says the turn ended is a finish, and how it ended is the
                // row's status: a turn WorkBuddy saw through reads completed, one that died on a
                // provider error reads failed — the same word the status-file path uses, so the
                // phone's label and its finish chime follow the news instead of dressing a provider
                // error as success. The turn's own end is the row's Since, and the outcome rides
                // along so a finished chat reads as finished, never idle.
                // A file still inside the 90 s a live append needs between its records is a chat
                // mid-answer regardless — the terminal record may have landed while the next turn
                // (a fresh user message, a tool call) has not been flushed yet, so recent writes
                // stay busy and the cache's answer is trusted only for a transcript that has gone
                // quiet long enough to be sure it stands.
                var recentWrite = now - written < 90_000;
                // A record saying the turn ended is the finish whatever its stamp says, so a finished chat never
                // goes back to reading busy — that was the lie this reader set out to stop. Only the time the row
                // shows is guarded: a stamp outside the window this file stands on (not later than the write that
                // carries it, and no older than the transcript window at all) is not a time this file can vouch for
                // — a clock that ran ahead, or a stale record left by an earlier session — so the age falls back
                // to the file's own write, the one time it really speaks of. The unit is normalised before this
                // test (see TranscriptStampMs), so a seconds-sized stamp lands at its real instant and keeps it.
                var turnEnded = !recentWrite && endedAt is not null;
                var endOk = endedAt?.Ok ?? false;
                var status = turnEnded ? (endOk ? "completed" : "failed") : "busy";
                var since = turnEnded && endedAt is { } e && e.At <= written && e.At >= now - windowMs
                    ? e.At
                    : written;
                session = new AgentSession(
                    Id: edition.IdPrefix + id,
                    Tool: "workbuddy", Name: project, Project: project, UntitledName: untitled,
                    Status: status,
                    // StartedAt is 0: the transcript holds no turn or session start, and the last
                    // write is not one — the phone hides an unknown start instead of showing the
                    // last write as one. Heartbeat stays the last write, the only time the file
                    // speaks of, and so does Since whenever the row is still busy: a terminal
                    // record older than the bookkeeping write that kept the row busy would show
                    // the age of an earlier finish instead of the age of the activity in progress.
                    // Only a finished turn takes its Since from its own end.
                    WaitingFor: null, Since: since, StartedAt: 0,
                    Outcome: turnEnded ? (endOk ? "completed" : "failed") : null,
                    // FR-10, narrowed: the context count is the newest context-usage record in the
                    // tail, shown as Context the way Pi's last-input count is. It rides ShowUsage
                    // (the number's own switch) and stays null for an oversized tail, whose records
                    // were never decoded. No window size, percent, category or warning is invented.
                    LastInputTokens: showUsage && !oversized ? contextTokens : null,
                    // no pid: this reader never saw the process, and a made-up one would be checked against a
                    // stranger's process (see ProcessMonitor, which names a process by the rows' pids).
                    // The row also carries no Recent flag: the status files' flag means "the feed
                    // stopped", and a transcript row's own write time is what the phone judges —
                    // a quiet transcript must not paint the STALE badge of a dead feed.
                    Heartbeat: written, Recent: null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            { /* the file can be appended to between the listing and the read */ }
            if (session is not null) yield return session;
        }
    }

    /// <summary>
    /// The transcript files that could belong to a live chat: every workspace folder one level deep, each
    /// folder's own *.jsonl files, kept only when the file was written inside <paramref name="cutoff"/>. No
    /// folder is sorted or capped away: a folder's own write time says nothing about the chats inside it
    /// (writing a record updates the file, not the folder — this machine had a folder 73 h old holding a
    /// transcript written an hour ago), so an old folder can hold the live chat and a cap ordered by folder
    /// time would hide it for good. The walk is cached for <see cref="WorkBuddyDiscoveryMs"/> — see the
    /// constant — because walking all of a machine's 340 workspace folders and 489 transcripts costs about
    /// 40-50 ms (measured), and this runs on a two-second frame. Each file's own freshness is judged
    /// again on the read, so a listed path answers for itself rather than for the listing.
    /// </summary>
    private static string[] DiscoverWorkBuddyTranscripts(string root, DateTime cutoff)
    {
        if (WorkBuddyDiscovery.TryGetValue(root, out var known) && Environment.TickCount64 < known.Next)
            return known.Files;
        var files = new List<string>();
        DirectoryInfo[] folders;
        try { folders = new DirectoryInfo(root).GetDirectories(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // an unlistable projects folder is not "no chats": nothing is cached, so the next frame asks again
            return [];
        }
        foreach (var folder in folders)
        {
            try
            {
                // every folder is listed and the files themselves decide which are fresh enough to open
                foreach (var file in folder.GetFiles("*.jsonl"))
                    if (file.LastWriteTimeUtc > cutoff) files.Add(file.FullName);
            }
            // one unreadable folder must not cost the other folders' chats their row
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var listed = files.ToArray();
        WorkBuddyDiscovery[root] = (Environment.TickCount64 + WorkBuddyDiscoveryMs, listed);
        return listed;
    }

    /// <summary>Forgets the cached transcript listing and the cached transcript tails, so a test that writes a
    /// transcript after a read sees it at once. The half minute it otherwise waits is what a real run accepts.</summary>
    internal static void ForgetWorkBuddyDiscovery()
    {
        WorkBuddyDiscovery.Clear();
        WorkBuddyTailCache.Clear();
    }

    /// <summary>
    /// The word the transcript says about the chat's newest turn —
    /// "completed" or "failed" — or null when it says nothing a row can
    /// stand on. The status-file row borrows this answer when its file names
    /// no state: the two sources answer for the same chat (the file's sessionId is
    /// the transcript's own name), so the same gates the no-status-file
    /// fallback rows are judged on stand here too. A file written inside the
    /// last 90 s is a chat mid-answer; a transcript gone or unreadable says
    /// nothing; a stamp the file cannot vouch for keeps the turn busy —
    /// null in every one of those, never a guess. The tail read is shared
    /// with <see cref="WorkBuddyTailCache"/>, so a chat a frame reads both
    /// ways costs one read.
    /// </summary>
    private static string? WorkBuddyTranscriptTurn(string sessionId, string home, WorkBuddyEdition edition, long now)
    {
        var root = Path.Combine(home, edition.Folder, "projects");
        try
        {
            foreach (var folder in new DirectoryInfo(root).GetDirectories())
            {
                var file = new FileInfo(Path.Combine(folder.FullName, sessionId + ".jsonl"));
                if (!file.Exists) continue;
                var written = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                // the same window the transcript rows stand in, and the same
                // 90 s a live append needs: a transcript written inside it is
                // a turn still running, whatever its end already says
                if (now - written >= (long)WorkBuddyTranscriptWindow.TotalMilliseconds || written > now || now - written < 90_000)
                    return null;
                var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                if (WorkBuddyTailCache.TryGetValue(file.FullName, out var cached) && cached.Stamp == stamp)
                    return TurnWord(cached.EndedAt);
                // the read is shared with the transcript rows and the titles:
                // the whole answer (cwd, oversized, title) is kept, so a
                // half-cached entry never misnames a chat this frame or a later one
                if (!ReadWorkBuddyTranscriptTail(file.FullName, file.Length, out var cwd, out var oversized, out var endedAt, out var title, out var contextTokens))
                    return null;
                WorkBuddyTailCache[file.FullName] = (stamp, cwd, oversized, endedAt, title, contextTokens);
                if (WorkBuddyTailCache.Count > MaxWorkBuddyTailCacheEntries) WorkBuddyTailCache.Clear();
                return TurnWord(endedAt);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;

        // a settled end is the word the row takes; "ended" with no time the
        // row can stand behind (an unusable stamp) says nothing — busy stands
        static string? TurnWord((long At, bool Ok)? endedAt) =>
            endedAt is { } e ? (e.Ok ? "completed" : "failed") : null;
    }

    // A transcript alone cannot say which edition owns it: the two editions can point their
    // projects roots at the same physical folder (a symlink), and both readers would then claim
    // the same chat. The registry that settles it is the *other* edition's own workbuddy.db:
    // a transcript whose id is registered there belongs to that edition, and this reader
    // skips it. Filtered only when the other edition exists — on a machine with one edition
    // installed the read is exactly what it was before this change. Cached per edition
    // root against the store's stamp so a two-second frame does not reopen the DB. A read
    // that failed is cached too, with RetryAtMs set: until then the last good set answers
    // and the store is not opened again, so a locked store costs its one-second timeout
    // once per back-off rather than on every frame.
    private sealed record WorkBuddyOwnedIds(string Stamp, HashSet<string>? Ids, long RetryAtMs = 0);
    private static readonly ConcurrentDictionary<string, WorkBuddyOwnedIds> WorkBuddyOwnedIdsCache = new(StringComparer.Ordinal);

    /// <summary>How long a registry read that failed waits before the store is opened again.</summary>
    internal static readonly TimeSpan WorkBuddyOwnedIdsRetry = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The session ids registered in <paramref name="other"/>'s own workbuddy.db, or null when
    /// that registry has never been read (or the other edition is not installed): null means
    /// "do not filter", never "skip everything". Only the id column is used — no cwd,
    /// title, prompt or bookkeeping time leaves the store. The read is cached against
    /// <see cref="WorkBuddyDb.Stamp"/> (keyed by the edition's root, so the editions never
    /// share an answer) and retried whenever WorkBuddy writes. A locked, unreadable or
    /// half-read store answers the last good set and is tried again after
    /// <see cref="WorkBuddyOwnedIdsRetry"/>, whether or not the store wrote meanwhile:
    /// a lock that clears without a write must not leave the answer stuck.
    /// </summary>
    private static HashSet<string>? RegisteredWorkBuddyIds(string home, WorkBuddyEdition other, long nowMs)
    {
        var root = Path.Combine(home, other.Folder);
        // the other edition's folder not being there is not a broken store: there is
        // simply nothing to filter on, and the read stands as on a single-edition machine
        if (!Directory.Exists(root)) return null;
        var stamp = WorkBuddyDb.Stamp(home, other);
        WorkBuddyOwnedIdsCache.TryGetValue(root, out var cached);
        if (cached is not null)
        {
            // a failed read waits out its back-off with the last good set, even if the store wrote:
            // a store that is busy-locked is usually one that is being written to
            if (cached.RetryAtMs != 0 && nowMs < cached.RetryAtMs) return cached.Ids;
            if (cached.RetryAtMs == 0 && cached.Stamp == stamp) return cached.Ids;
        }

        HashSet<string>? ids = null;
        var failed = false;
        try
        {
            // a short timeout: this read runs on the two-second feed frame, and a store
            // that busy-locks the full timeout would stall that frame for the whole budget
            using var con = WorkBuddyDb.Open(home, 1, out var reason, other);
            if (con is not null)
            {
                var read = new HashSet<string>(StringComparer.Ordinal);
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT id FROM sessions WHERE id IS NOT NULL";
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) read.Add(reader.GetString(0));
                // published only once the whole table was read: a read that throws part-way
                // never leaves a partial set behind to be cached as the registry
                ids = read;
            }
            // no store file in the other edition's folder is a settled answer (nothing to
            // filter on), cached against its "-" stamp; any other reason is a failed read
            else failed = reason != WorkBuddyDb.Unavailable.Missing;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            failed = true;
        }
        if (failed)
        {
            // a failed read keeps the last good set rather than caching null: null is "do not
            // filter", and it would let both editions claim every shared transcript — the
            // duplicate rows this registry exists to stop. No set ever read: null stands, and
            // the read is unfiltered, as before. Either way the store is tried again later.
            var lastGood = cached?.Ids;
            WorkBuddyOwnedIdsCache[root] = new WorkBuddyOwnedIds(cached?.Stamp ?? "", lastGood,
                nowMs + (long)WorkBuddyOwnedIdsRetry.TotalMilliseconds);
            return lastGood;
        }
        WorkBuddyOwnedIdsCache[root] = new WorkBuddyOwnedIds(stamp, ids);
        return ids;
    }

    /// <summary>
    /// Whether the transcript's end carries a whole record, plus the cwd that window holds. Read
    /// from the end of the file in <see cref="WorkBuddyTranscriptTailBytes"/> blocks until a
    /// record parses, so a transcript of a long chat costs one read of its tail rather than a walk through
    /// everything ever said in it — and the window may hold several records, of which only the fields a row
    /// needs are kept. A half-written last line is skipped rather than guessed at — it is the append that is
    /// happening right now, and the record before it is the one that describes the turn as it stands.
    /// Every document parsed here is disposed here, on every return path: nothing survives the call.
    /// </summary>
    /// <param name="cwd">The first usable cwd in the window — the most recent record that carries
    /// one — or null when the window carries none.</param>
    /// <param name="exceeded">True when the last complete record is larger than <see cref="MaxWorkBuddyTailBytes"/>,
    /// so its content is never decoded: the caller names the chat by its workspace folder instead, and the chat is
    /// not lost.</param>
    /// <param name="endedAt">When the window's newest whole record says the turn ended, and how — an
    /// <c>acp-terminal-state</c> (end_turn, cancelled, …) as a finish that succeeded, or an
    /// assistant <c>message</c> marked <c>incomplete</c> (a turn that died on a provider error) as
    /// one that failed — the millisecond time of that newest such record, in Unix milliseconds
    /// whatever unit the record itself wrote (see <see cref="TranscriptStampMs"/>); null while the
    /// end says nothing about a turn (a tool call still open, a user message awaiting its reply, or
    /// a file too young to judge).</param>
    /// <param name="contextTokens">The newest <c>contextTokens</c> in the 64 KiB tail read here, or null.
    /// Taken from the text already in memory, never from a second read or a wider window; the caller
    /// decides whether to put it on a row.</param>
    /// <param name="firstWindowOnly">For a caller that wants only the count: the read never grows past the first
    /// 64 KiB, and a window without a whole record answers false.</param>
    /// <returns>True when a whole record was found (whether or not it was decoded); false when the
    /// file held none, or the file could not be read.</returns>
    private static bool ReadWorkBuddyTranscriptTail(string path, long length, out string? cwd, out bool exceeded, out (long At, bool Ok)? endedAt, out string? aiTitle,
        out long? contextTokens, bool firstWindowOnly = false)
    {
        cwd = null;
        exceeded = false;
        endedAt = null;
        aiTitle = null;
        contextTokens = null;
        var found = false;
        string? turnSeen = null;
        var take = (int)Math.Min(length, WorkBuddyTranscriptTailBytes);
        while (true)
        {
            byte[] bytes;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                stream.Seek(length - take, SeekOrigin.Begin);
                bytes = new byte[take];
                var read = 0;
                while (read < take)
                {
                    var n = stream.Read(bytes, read, take - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < take) Array.Resize(ref bytes, read);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

            var text = Encoding.UTF8.GetString(bytes);
            // FR-10: the context count comes from this same tail, already in memory — no second
            // read and no widening of the window for it. An older record beyond the 64 KiB tail
            // is not this row's context, even if the name search below widens its own window.
            if (take <= WorkBuddyTranscriptTailBytes)
                contextTokens ??= WorkBuddyContextMonitor.NewestContextTokens(text);
            var lines = text.Split('\n');
            // the first line of a tail taken from the middle of the file is a fragment: never parse it
            var start = take < length ? 1 : 0;
            for (var i = lines.Length - 1; i >= start; i--)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                JsonDocument? doc = null;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }
                try
                {
                    var recordCwd = Str(doc.RootElement, "cwd");
                    if (!string.IsNullOrWhiteSpace(recordCwd)) cwd ??= recordCwd;
                    // the chat's own title rides the same window: the newest ai-title
                    // record in it is the name WorkBuddy gave the chat, and it lands in
                    // the cache beside the cwd — no extra read, no second parse
                    if (aiTitle is null && Str(doc.RootElement, "type") == "ai-title"
                        && NonEmpty(Str(doc.RootElement, "aiTitle")) is { } t)
                        aiTitle = t;
                    // a record with a type is a whole record of the transcript; anything else is a shape this
                    // does not know and is walked past like a fragment. It is recognised, not returned on:
                    // a record without a cwd (WorkBuddy writes some without) must not cost the window the
                    // earlier records that do carry one — the walk keeps going, bounded by the window,
                    // until a cwd is in hand or the window is spent.
                    if (Str(doc.RootElement, "type") is { Length: > 0 })
                    {
                        found = true;
                        // The newest turn decides: the walk reads newest first, and the first
                        // turn-shaping record it meets is the turn as it stands — its end if it
                        // has one, nothing if it is still going. The records between turns
                        // (context-usage, a session-meta, a file snapshot) say nothing and are
                        // walked past. Once a turn's own record has been met, an older ending
                        // is history: the walk stops taking endings then.
                        // The walk does not stop at the first record with a cwd: the turn's
                        // end sits one or two records deeper (the terminal state, then the
                        // message it closes), and stopping early would read every finished
                        // chat as busy. The window is scanned whole.
                        if (turnSeen is null && TurnShape(doc.RootElement) is { } shape)
                        {
                            turnSeen = shape;
                            if (turnSeen == "ended" && endedAt is null && TurnOutcome(doc.RootElement) is { } outcome)
                                endedAt = outcome;
                        }
                    }
                }
                finally { doc.Dispose(); }
            }
            // the window held a whole record: whether or not it also held a cwd (records
            // without one happen), the read stops here — the window is all this row looks at
            if (found) return true;
            if (firstWindowOnly) return false;
            // the whole file held no record: nothing more to read, and the rows above are dropped as before
            if (take >= length) return false;
            // a record bigger than the tail cap is some blob, not a turn's line: stop before it is
            // decoded whole and let the caller fall back to the workspace folder's name
            if (take >= MaxWorkBuddyTailBytes) { exceeded = true; return true; }
            // clamped to the tail cap and what the file can carry: a transcript near the cap must not
            // overflow the next read into a negative length
            take = (int)Math.Min(Math.Min(length, MaxWorkBuddyTailBytes), (long)take * 4);
        }
    }

    /// <summary>
    /// When a record says a turn ended, and how, or null. WorkBuddy writes an <c>acp-terminal-state</c>
    /// (its stopReason: end_turn, cancelled, …) as the last word of every turn it sees through, and
    /// a turn that died on a provider error instead ends in an assistant <c>message</c> marked
    /// <c>incomplete</c> with no terminal record after it. Either is a finish the row can stand on;
    /// anything else — an open tool call, a tool result, a user message, the reasoning and
    /// context-usage records around them — says nothing and is judged as before.
    /// <para>The two are not the same news. A turn WorkBuddy saw through ended on purpose — a terminal
    /// state with stopReason end_turn, cancelled or a refusal — which the live status files call
    /// <c>completed</c>. A turn that could not go on is <c>failed</c>: real transcripts write either
    /// an <c>incomplete</c> message or a terminal state whose stopReason is <c>error</c>. Calling
    /// either completed would dress a provider error as success, and the phone's label and finish
    /// chime would follow the wrong one.</para>
    /// </summary>
    private static (long At, bool Ok)? TurnOutcome(JsonElement e)
    {
        var type = Str(e, "type");
        if (type == "acp-terminal-state")
        {
            // Real transcripts end a failed turn with stopReason "error" where a successful one
            // writes end_turn. Reading that as completed would put a success label and a finish
            // chime on a turn that never answered — the same dress-up the incomplete-message
            // case is guarded against. Every other stopReason (end_turn, cancelled, a refusal)
            // is a turn WorkBuddy saw through, which the status files call completed.
            var ok = Str(e, "stopReason") != "error";
            return TranscriptStampMs(e) is { } at ? (at, ok) : null;
        }
        if (type == "message" && Str(e, "role") == "assistant" && Str(e, "status") == "incomplete")
            return TranscriptStampMs(e) is { } at ? (at, false) : null;
        return null;
    }

    /// <summary>
    /// What a record says about the turn it belongs to: "ended" when it is a turn's own last word
    /// (a terminal state, whatever its stamp says, or a finish <see cref="TurnOutcome"/> can time),
    /// "open" when it is a record a turn in flight writes (a tool call or its result, a user
    /// message, an assistant message still being answered), null for the bookkeeping records
    /// between turns. The newest turn-shaped record in the tail is the turn as it stands;
    /// everything older is a previous turn, however it ended.
    /// </summary>
    private static string? TurnShape(JsonElement e)
    {
        // A terminal is the newest thing a turn can say, whatever its stamp says. Classify it as an
        // ending even when its timestamp is unusable, so the reverse scan stops here and an older
        // terminal cannot lend its end to this turn (which would read a busy chat as finished).
        if (Str(e, "type") == "acp-terminal-state") return "ended";
        if (TurnOutcome(e) is not null) return "ended";
        return Str(e, "type") switch
        {
            "function_call" or "function_call_result" => "open",
            "message" => "open", // a user message (its reply not yet written) or a completed assistant message
            _ => null,
        };
    }

    /// <summary>
    /// The workspace name for a chat whose transcript carries no usable cwd: the folder WorkBuddy filed it under is
    /// the workspace's path with its separators turned into dashes (<c>d-WorkBuddy Space-2026-12-04-22-14-07</c>),
    /// which is the best name available and still says which workspace the chat belongs to. The display name is
    /// preferred by the caller; this is what is left when the workspace has none, when its cwd names nothing
    /// (a workspace at the drive root trims down to an empty name) or when the last record outran the tail cap —
    /// a chat is never lost over its name.
    /// </summary>
    private static string? WorkBuddyTranscriptProject(FileInfo file, string? cwd)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            var name = Path.GetFileName(cwd.TrimEnd('\\', '/'));
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        var slug = file.Directory?.Name;
        return string.IsNullOrWhiteSpace(slug) ? null : slug;
    }

    /// <summary>Reads the ai-title from a chat's transcript to name a status-file row before the
    /// sidebar snapshot: both files describe the same chat, and the snapshot catches up on its own
    /// save cadence, so the transcript is the fresher source. The title is cached by the same
    /// <see cref="WorkBuddyTailCache"/> the transcript reader uses, so a status row and a transcript
    /// row for the same file share one read.</summary>
    private static string? WorkBuddyTranscriptTitle(string? sessionId, string home, long now, WorkBuddyEdition? edition = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !WorkBuddyIds.Usable(sessionId)) return null;
        var root = Path.Combine(home, (edition ?? WorkBuddyEdition.Cn).Folder, "projects");
        try
        {
            foreach (var folder in new DirectoryInfo(root).GetDirectories())
            {
                var file = new FileInfo(Path.Combine(folder.FullName, sessionId + ".jsonl"));
                if (!file.Exists) continue;
                var written = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                if (now - written >= (long)WorkBuddyTranscriptWindow.TotalMilliseconds || written > now) return null;
                var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                if (WorkBuddyTailCache.TryGetValue(file.FullName, out var cached) && cached.Stamp == stamp)
                    return cached.AiTitle;
                if (!ReadWorkBuddyTranscriptTail(file.FullName, file.Length, out var cwd, out var oversized, out var ended, out var title, out var contextTokens))
                    return null;
                WorkBuddyTailCache[file.FullName] = (stamp, cwd, oversized, ended, title, contextTokens);
                if (WorkBuddyTailCache.Count > MaxWorkBuddyTailCacheEntries) WorkBuddyTailCache.Clear();
                return title;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The newest context token count in a chat's transcript tail, read through the same
    /// <see cref="WorkBuddyTailCache"/> the transcript rows use, or null when the switch is off,
    /// the chat has no usable session id, the transcript is missing or outside the window, or the
    /// tail holds no <c>context-usage</c> record. A status-file row borrows this number the way it
    /// borrows the title: the file's sessionId is the transcript's own name. Unlike the turn word,
    /// it needs no 90 s of silence: the newest record written is the chat's context while a turn
    /// runs too, and the transcript rows show it then as well. The read is shared with the transcript rows and the titles, so a status row and a
    /// transcript row for the same file cost one read.</summary>
    private static long? WorkBuddyTranscriptContextTokens(string? sessionId, string home, WorkBuddyEdition edition, long now)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !WorkBuddyIds.Usable(sessionId)) return null;
        var root = Path.Combine(home, edition.Folder, "projects");
        try
        {
            foreach (var folder in new DirectoryInfo(root).GetDirectories())
            {
                var file = new FileInfo(Path.Combine(folder.FullName, sessionId + ".jsonl"));
                if (!file.Exists) continue;
                var written = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                // the same window the transcript rows stand in
                if (now - written >= (long)WorkBuddyTranscriptWindow.TotalMilliseconds || written > now)
                    return null;
                var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                if (WorkBuddyTailCache.TryGetValue(file.FullName, out var cached) && cached.Stamp == stamp)
                    return cached.Oversized ? null : cached.ContextTokens;
                if (!ReadWorkBuddyTranscriptTail(file.FullName, file.Length, out var cwd, out var oversized, out var endedAt, out var title, out var contextTokens, firstWindowOnly: true))
                    return null;
                WorkBuddyTailCache[file.FullName] = (stamp, cwd, oversized, endedAt, title, contextTokens);
                if (WorkBuddyTailCache.Count > MaxWorkBuddyTailCacheEntries) WorkBuddyTailCache.Clear();
                return oversized ? null : contextTokens;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // CodexBar runs `claude` in <Application Support or temp>/CodexBar/ClaudeProbe to read usage.
    // Match only that exact directory so real projects that merely contain "CodexBar" stay visible.
    internal static bool IsCodexBarProbe(string cwd) =>
        cwd.Replace('\\', '/').TrimEnd('/').EndsWith("/CodexBar/ClaudeProbe", StringComparison.OrdinalIgnoreCase);

    // claude-mem starts short background Claude Code sessions in ~/.claude-mem/observer-sessions/<n> to write its memory notes.
    // They are not the user's work, and each one that finished showed a "finished" toast on the phone (#275).
    internal static bool IsClaudeMemObserver(string cwd) =>
        (cwd.Replace('\\', '/').TrimEnd('/') + "/").Contains("/.claude-mem/observer-sessions/", StringComparison.OrdinalIgnoreCase);

    // WorkBuddy 5.13's host registers a daemon session in ~/.workbuddy/sessions whose pid is the
    // main WorkBuddy-app.exe process, whose session id is interactive-<pid>, and whose cwd is a
    // temp folder under <temp>/workbuddy-host-cli/__workbuddy_cli_host__-<n>-<hash>. The process
    // lives as long as the app does and its heartbeat stays fresh, and the session has no
    // transcript, so its row read busy forever while the user ran nothing — it is not the
    // user's work. Matching the daemon's own folder pair, not a suffix, keeps a real project
    // that merely carries those words visible.
    internal static bool IsWorkBuddyHostDaemon(string cwd) =>
        cwd.Replace('\\', '/').TrimEnd('/').Contains("/workbuddy-host-cli/__workbuddy_cli_host__", StringComparison.OrdinalIgnoreCase);

    /// <param name="linuxAlive">For sessions running inside WSL (<paramref name="homeDir"/> is then the distro user's
    /// home on the \\wsl.localhost share): whether the Linux process with this PID and start time (the status file's
    /// procStart, in clock ticks) still runs. Its PIDs mean nothing to Windows, so they are neither checked against
    /// Windows processes nor handed on (<see cref="AgentSession.Pid"/> stays null).</param>
    /// <param name="configDir">A Claude Code config folder (CLAUDE_CONFIG_DIR) to read instead of &lt;home&gt;/.claude.</param>
    internal static IEnumerable<AgentSession> ReadClaude(string? homeDir = null, Func<int, bool>? isAlive = null, bool titles = false,
        Func<int, long?, bool>? linuxAlive = null, string? configDir = null)
    {
        var claudeDir = configDir ?? Path.Combine(homeDir ?? Home, ".claude");
        var aliveCheck = isAlive ?? Alive;
        var dir = Path.Combine(claudeDir, "sessions");
        if (!Directory.Exists(dir)) yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            AgentSession? s = null;
            try
            {
                using var doc = JsonDocument.Parse(SharedFile.ReadAllText(file));
                var r = doc.RootElement;
                var pid = r.TryGetProperty("pid", out var p) && p.TryGetInt32(out var pi) ? pi : 0;
                if (pid == 0) continue;
                var hasStart = long.TryParse(Str(r, "procStart"), out var procStart);
                if (linuxAlive is not null)
                {
                    if (!linuxAlive(pid, hasStart ? procStart : null)) continue;
                }
                else
                {
                    if (!aliveCheck(pid)) continue;
                    // a session that was killed leaves its file behind; Windows may give its PID to another program later
                    if (OperatingSystem.IsWindows() && hasStart && !SameStart(pid, procStart)) continue;
                }
                var cwd = Str(r, "cwd") ?? "";
                var name = Str(r, "name") ?? Path.GetFileName(cwd.TrimEnd('\\', '/'));
                var project = Path.GetFileName(cwd.TrimEnd('\\', '/'));

                if (IsCodexBarProbe(cwd) || IsClaudeMemObserver(cwd)) continue;

                s = new AgentSession(
                    Id: "claude:" + (Str(r, "sessionId") ?? pid.ToString()),
                    Tool: "claude",
                    Name: name,
                    Project: project,
                    Status: Str(r, "status") ?? "idle",
                    WaitingFor: Str(r, "waitingFor"),
                    Since: Long(r, "statusUpdatedAt") ?? Long(r, "updatedAt") ?? 0,
                    StartedAt: Long(r, "startedAt") ?? 0,
                    Pid: linuxAlive is null ? pid : null,
                    Title: titles ? ClaudeTitle(claudeDir, r, cwd, name, project) : null);
            }
            catch { /* file was being written: retry on the next pass */ }
            if (s is not null) yield return s;
        }
    }

    private sealed record TitleCacheEntry(long Length, DateTime Written, string? Custom, string? Ai);
    private static readonly ConcurrentDictionary<string, TitleCacheEntry> TitleCache = new();
    // the title is written again and again as the chat goes on, so the end of the file is enough
    private const int TitleTailBytes = 512 * 1024;

    /// <summary>
    /// The title Claude Code shows for a chat (a name you gave it, else the one it wrote itself), from the
    /// transcript at ~/.claude/projects/&lt;folder&gt;/&lt;sessionId&gt;.jsonl. Only the two title records are read: no
    /// prompts, replies or tool arguments. Null while the chat has no title yet.
    /// </summary>
    internal static string? ReadClaudeTitle(string claudeDir, string cwd, string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) || sessionId.Contains('/') || sessionId.Contains('\\')
            || sessionId.Contains(':') || sessionId.Contains("..", StringComparison.Ordinal)
            || sessionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        try
        {
            // Claude Code names the folder after the working directory with every other character turned into "-"
            var folder = System.Text.RegularExpressions.Regex.Replace(cwd, "[^A-Za-z0-9]", "-");
            var path = Path.Combine(claudeDir, "projects", folder, sessionId + ".jsonl");
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            TitleCache.TryGetValue(path, out var cached);
            if (cached is not null && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
                return cached.Custom ?? cached.Ai;

            // A title that has scrolled out of the tail we read is carried over, but only while the file only grew; a
            // shorter or replaced file starts again, and a file read whole has nothing to carry over.
            var carry = cached is not null && info.Length >= cached.Length && info.Length > TitleTailBytes;
            string? custom = carry ? cached!.Custom : null, ai = carry ? cached!.Ai : null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = fs.Length;
            var start = Math.Max(0, length - TitleTailBytes);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[length - start];
            var read = 0;
            while (read < buf.Length) { var n = fs.Read(buf, read, buf.Length - read); if (n <= 0) break; read += n; }
            var lines = Encoding.UTF8.GetString(buf, 0, read).Split('\n');
            for (var i = start > 0 ? 1 : 0; i < lines.Length; i++) // after a seek the first line is cut off
            {
                var line = lines[i];
                var isCustom = line.Contains("\"custom-title\"", StringComparison.Ordinal);
                if (!isCustom && !line.Contains("\"ai-title\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var rec = doc.RootElement;
                    var type = Str(rec, "type");
                    if (type == "custom-title") custom = CleanTitle(Str(rec, "customTitle")) ?? custom;
                    else if (type == "ai-title") ai = CleanTitle(Str(rec, "aiTitle")) ?? ai;
                }
                catch (JsonException) { /* a line still being written */ }
            }
            TitleCache[path] = new TitleCacheEntry(length, info.LastWriteTimeUtc, custom, ai);
            return custom ?? ai;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal const int MaxTitleChars = 200;

    /// <summary>A title as the phone gets it, whichever file it came from: trimmed and no longer than <see cref="MaxTitleChars"/>.</summary>
    internal static string? CleanTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) ? null : title.Trim() is { Length: > MaxTitleChars } t ? t[..MaxTitleChars] : title.Trim();

    /// <summary>
    /// The chat's title: what the user named it, else the title Claude Code wrote (a derived name in the status file is
    /// only a placeholder such as "develop-int-61"). Null when there is none yet, or it is just the folder name.
    /// </summary>
    private static string? ClaudeTitle(string claudeDir, JsonElement status, string cwd, string name, string project)
    {
        var fromName = Str(status, "nameSource") != "derived" && Str(status, "name") is not null;
        var title = CleanTitle(fromName ? name : Str(status, "sessionId") is { Length: > 0 } id ? ReadClaudeTitle(claudeDir, cwd, id) : null);
        return title is null || title == project ? null : title;
    }

    /// <summary>Codex sessions of the extra Codex homes (codexBar.extraCodexHomes), each marked with its label (after the
    /// name and the project) and an id ending in @label, so none clashes with a ~/.codex session. A home taken off the list
    /// forgets what was read from it.</summary>
    internal List<AgentSession> ReadExtraCodex(IReadOnlyList<ClaudeCredentialDir> homes)
    {
        var list = new List<AgentSession>();
        var roots = new HashSet<string> { Path.Combine(Home, ".codex", "sessions") };
        foreach (var h in homes)
        {
            var root = Path.Combine(h.FullPath(), "sessions");
            roots.Add(root);
            try
            {
                list.AddRange(ReadCodex(root).Select(s => s with
                {
                    Id = s.Id + "@" + h.Label,
                    Name = s.Name + " · " + h.Label,
                    Project = s.Project.Length > 0 ? s.Project + " · " + h.Label : h.Label,
                }));
            }
            catch (Exception ex) { log.LogDebug("codex sessions ({Label}): {Kind}", h.Label, ex.GetType().Name); } // a message can name the folder
        }
        foreach (var gone in _codexDiscovery.Keys.Where(r => !roots.Contains(r)).ToList())
        {
            if (!_codexDiscovery.TryRemove(gone, out var d)) continue;
            foreach (var path in d.Files) { _codexDetails.TryRemove(path, out _); _codexMetadata.TryRemove(path, out _); }
        }
        return list;
    }

    internal IEnumerable<AgentSession> ReadCodex(string? sessionsRoot = null, bool rescan = false)
    {
        var root = sessionsRoot ?? Path.Combine(Home, ".codex", "sessions");
        if (!Directory.Exists(root)) yield break;
        var now = DateTime.UtcNow;
        var cutoff = now.AddHours(-3);
        // A resumed session appends to its original directory, even months later.
        if (!_codexDiscovery.TryGetValue(root, out var discovered) || rescan || Environment.TickCount64 >= discovered.Next)
        {
            // Windows can delay the write time while a rollout stays open. Remember sizes even for old files
            // so an append brings the session back without opening every historical rollout.
            var before = discovered?.Seen;
            var seen = new Dictionary<string, (long Length, DateTime Active)>();
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories))
            {
                // On Windows the directory entry can lag behind an open writer in both size and
                // write time. Query the file itself before recording or comparing its size.
                if (OperatingSystem.IsWindows()) f.Refresh();
                if (!f.Exists) continue;
                var last = f.LastWriteTimeUtc;
                if (before is not null && before.TryGetValue(f.FullName, out var was))
                {
                    if (f.Length > was.Length) last = now;
                    else if (f.Length == was.Length && was.Active > last) last = was.Active;
                }
                seen[f.FullName] = (f.Length, last);
            }
            _codexDiscovery[root] = discovered = new CodexDiscovery(Environment.TickCount64 + 30_000,
                seen.Where(e => e.Value.Active > cutoff).Select(e => e.Key).ToArray(), seen);
        }
        var files = discovered.Files.Select(path => new FileInfo(path))
            .Where(f => f.Exists && (f.LastWriteTimeUtc > cutoff || discovered.Seen[f.FullName].Active > cutoff))
            .ToArray();
        var active = files.Select(f => f.FullName).ToHashSet();
        // only this root's files: another root's are dropped when that root is read
        var mine = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        foreach (var old in _codexDetails.Keys.Where(p => p.StartsWith(mine, StringComparison.Ordinal) && !active.Contains(p))) _codexDetails.TryRemove(old, out _);
        foreach (var old in _codexMetadata.Keys.Where(p => p.StartsWith(mine, StringComparison.Ordinal) && !active.Contains(p))) _codexMetadata.TryRemove(old, out _);

        foreach (var f in files)
        {
            AgentSession? s = null;
            try
            {
                var hasCached = _codexDetails.TryGetValue(f.FullName, out var cached);
                var unchanged = hasCached && cached.LastWrite == f.LastWriteTimeUtc && cached.Length == f.Length;
                var appended = hasCached && f.Length > cached.Length;
                var hasMetadata = _codexMetadata.TryGetValue(f.FullName, out var metadata);
                var metadataStampChanged = f.Length != metadata.Length || f.LastWriteTimeUtc != metadata.LastWrite;
                // A replaced review can grow too. Recheck its first record before continuing to hide it.
                if (!hasMetadata || (metadataStampChanged && (metadata.AutoReview || f.Length <= metadata.Length)))
                {
                    var (cwd, autoReview) = ReadCodexMetadata(f.FullName);
                    metadata = (f.LastWriteTimeUtc, f.Length, cwd, autoReview);
                    if (!autoReview && cwd.Length == 0) _codexMetadata.TryRemove(f.FullName, out _);
                }
                if (metadata.AutoReview || metadata.Cwd.Length > 0)
                    _codexMetadata[f.FullName] = (f.LastWriteTimeUtc, f.Length, metadata.Cwd, metadata.AutoReview);
                // Internal approval reviews have their own lifecycle events.
                if (metadata.AutoReview) continue;
                var details = unchanged
                    ? cached.Details : ReadCodexDetails(f.FullName,
                        appended ? cached.Details : null,
                        appended ? cached.Details.ReadOffset : 0);
                _codexDetails[f.FullName] = (f.LastWriteTimeUtc, f.Length, details);
                // Windows can delay updating the file's write time while Codex appends to an open rollout.
                var writtenAt = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var activityAt = Math.Max(writtenAt, details.LastRecordAt);
                var status = details.Lifecycle == "task_started" && activityAt > DateTimeOffset.UtcNow.AddMinutes(-3).ToUnixTimeMilliseconds()
                    ? "busy" : "idle";
                var project = Path.GetFileName(metadata.Cwd.TrimEnd('\\', '/'));
                var id = f.Name.Length > 8 ? f.Name[^14..^6] : f.Name;
                s = new AgentSession("codex:" + f.Name, "codex", $"{project.ToLowerInvariant()}-{id[..4]}", project,
                    status, null, details.LastActivityAt ?? writtenAt,
                    new DateTimeOffset(f.CreationTimeUtc).ToUnixTimeMilliseconds(),
                    Model: details.Model, Effort: details.Effort, TotalTokens: details.TotalTokens,
                    InputTokens: details.InputTokens, OutputTokens: details.OutputTokens,
                    CachedInputTokens: details.CachedInputTokens, ReasoningTokens: details.ReasoningTokens,
                    LastInputTokens: details.LastInputTokens, ContextWindow: details.ContextWindow,
                    TurnStartedAt: details.TurnStartedAt, Outcome: details.Lifecycle switch
                    { "task_complete" => "completed", "task_failed" => "failed", "turn_aborted" => "aborted", _ => null },
                    LastTool: details.LastTool, CodexCompletedAt: details.CompletedAt);
            }
            catch { }
            if (s is not null) yield return s;
        }
    }

    // the first record carries the base instructions and tool definitions, so it can be far longer than one read
    private const int MaxCodexMetaBytes = 4 * 1024 * 1024;

    /// <summary>The project folder and review marker from a rollout's first record; "" while that record is still being written.</summary>
    private static (string Cwd, bool AutoReview) ReadCodexMetadata(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buf = new byte[64 * 1024];
        int len = 0, nl = -1;
        while (nl < 0)
        {
            if (len == buf.Length)
            {
                if (buf.Length >= MaxCodexMetaBytes) return ("", false);
                Array.Resize(ref buf, Math.Min(buf.Length * 2, MaxCodexMetaBytes));
            }
            var n = fs.Read(buf, len, buf.Length - len);
            if (n <= 0) return ("", false); // no complete record yet: the next poll reads it again
            nl = Array.IndexOf(buf, (byte)'\n', len, n);
            len += n;
        }
        var record = buf.AsMemory(0, nl);
        // JsonDocument.Parse on bytes refuses a UTF-8 BOM (a StreamReader used to drop it)
        if (record.Span.StartsWith("﻿"u8)) record = record[3..];
        if (record.IsEmpty) return ("", false);
        try
        {
            using var doc = JsonDocument.Parse(record);
            if (!doc.RootElement.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object)
                return ("", false);
            var autoReview = Str(p, "thread_source") == "guardian_review"
                || (p.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object
                    && source.TryGetProperty("subagent", out var subagent)
                    && Str(subagent, "other") == "guardian");
            return (Str(p, "cwd") ?? "", autoReview);
        }
        catch (JsonException) { return ("", false); }
    }

    private sealed record CodexDetails(string? Model, string? Effort, long? TotalTokens, long? InputTokens,
        long? OutputTokens, long? CachedInputTokens, long? ReasoningTokens, long? LastInputTokens,
        long? ContextWindow, long? LastActivityAt, long LastRecordAt, long? TurnStartedAt, string? Lifecycle, string? LastTool,
        string? ActiveTurn, long CompletedAt, IReadOnlyList<string>? CompletedTurns, long ReadOffset);

    private const int MaxRecentCodexCompletions = 16;

    /// <summary>
    /// A line longer than this is skipped unread when following a rollout. The lines read (token counts, turn context,
    /// tool calls) are small; the long ones are base instructions and tool output (#1048).
    /// </summary>
    internal const int MaxCodexLineBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Scans metadata and counters once, then follows appended lines; no prompts or tool arguments leave the Mac.
    /// The file is read a block at a time and only the lines that can carry a counter are parsed, so a rollout of
    /// hundreds of megabytes costs a bounded buffer, not several times its size (#1048).
    /// </summary>
    private static CodexDetails ReadCodexDetails(string path, CodexDetails? previous, long previousLength)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = previous is null ? 0 : previousLength;
        fs.Seek(start, SeekOrigin.Begin);
        var model = previous?.Model;
        var effort = previous?.Effort;
        var lifecycle = previous?.Lifecycle;
        var lastTool = previous?.LastTool;
        var lastActivityAt = previous?.LastActivityAt;
        var lastRecordAt = previous?.LastRecordAt ?? 0;
        var turnStartedAt = previous?.TurnStartedAt;
        var totalTokens = previous?.TotalTokens;
        var inputTokens = previous?.InputTokens;
        var outputTokens = previous?.OutputTokens;
        var cachedInputTokens = previous?.CachedInputTokens;
        var reasoningTokens = previous?.ReasoningTokens;
        var lastInputTokens = previous?.LastInputTokens;
        var contextWindow = previous?.ContextWindow;
        var activeTurn = previous?.ActiveTurn;
        var completedAt = previous?.CompletedAt ?? 0;
        List<string>? completedTurns = null;
        var complete = ForEachLine(fs, MaxCodexLineBytes, line =>
        {
            var span = line.Span;
            if (span.IndexOf("\"event_msg\""u8) < 0 && span.IndexOf("\"turn_context\""u8) < 0
                && span.IndexOf("\"custom_tool_call\""u8) < 0 && span.IndexOf("\"function_call\""u8) < 0) return;
            if (span.StartsWith("\uFEFF"u8)) line = line[3..];
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("payload", out var payload)) return;
                var type = Str(root, "type");
                var eventType = Str(payload, "type");
                var ts = DateTimeOffset.TryParse(Str(root, "timestamp"), out var dt) ? dt.ToUnixTimeMilliseconds() : (long?)null;
                lastRecordAt = Math.Max(lastRecordAt, ts ?? 0);
                if (type == "event_msg")
                {
                    if (eventType != "token_count") lastActivityAt = ts;
                    if (eventType == "token_count"
                        && payload.TryGetProperty("info", out var tokenInfo) && tokenInfo.ValueKind == JsonValueKind.Object)
                    {
                        var total = tokenInfo.TryGetProperty("total_token_usage", out var t) ? t : default;
                        var last = tokenInfo.TryGetProperty("last_token_usage", out var u) ? u : default;
                        totalTokens = Long(total, "total_tokens") ?? totalTokens;
                        inputTokens = Long(total, "input_tokens") ?? inputTokens;
                        outputTokens = Long(total, "output_tokens") ?? outputTokens;
                        cachedInputTokens = Long(total, "cached_input_tokens") ?? cachedInputTokens;
                        reasoningTokens = Long(total, "reasoning_output_tokens") ?? reasoningTokens;
                        lastInputTokens = Long(last, "input_tokens") ?? lastInputTokens;
                        contextWindow = Long(tokenInfo, "model_context_window") ?? contextWindow;
                    }
                    if (eventType is "task_started" or "task_complete" or "turn_aborted")
                    {
                        var turn = Str(payload, "turn_id");
                        if (eventType == "task_started")
                        {
                            lifecycle = eventType;
                            activeTurn = turn;
                            turnStartedAt = ts;
                            return;
                        }
                        var failed = eventType == "task_complete" && payload.TryGetProperty("error", out var error)
                            && error.ValueKind != JsonValueKind.Null;
                        // Stop hooks can complete an earlier turn after the next one has started.
                        // Record its completion without changing which turn the session row describes.
                        var currentTurn = turn is null || activeTurn is null || turn == activeTurn;
                        if (eventType == "task_complete" && !failed && ts is long at && at > completedAt)
                        {
                            if (turn is null ? lifecycle != "task_complete"
                                : (completedTurns ?? previous?.CompletedTurns)?.Contains(turn) != true)
                            {
                                completedAt = at;
                                if (turn is not null)
                                {
                                    completedTurns ??= previous?.CompletedTurns?.ToList() ?? [];
                                    if (completedTurns.Count == MaxRecentCodexCompletions) completedTurns.RemoveAt(0);
                                    completedTurns.Add(turn);
                                }
                            }
                        }
                        if (currentTurn) lifecycle = failed ? "task_failed" : eventType;
                    }
                }
                else if (type == "turn_context")
                {
                    model = Str(payload, "model") ?? model;
                    effort = Str(payload, "effort") ?? effort;
                }
                else if (type == "response_item" && eventType is "function_call" or "custom_tool_call")
                    lastTool = Str(payload, "name") ?? lastTool;
            }
            catch (JsonException) { }
        });
        return new CodexDetails(model, effort, totalTokens, inputTokens, outputTokens, cachedInputTokens,
            reasoningTokens, lastInputTokens, contextWindow, lastActivityAt, lastRecordAt, turnStartedAt, lifecycle, lastTool,
            activeTurn, completedAt, completedTurns ?? previous?.CompletedTurns, start + complete);
    }

    /// <summary>
    /// Calls <paramref name="onLine"/> for each complete line from the stream's position (without its newline), reading
    /// a block at a time into one buffer. A line longer than <paramref name="maxLine"/> bytes is skipped without being
    /// held. Returns how many bytes the complete lines took, so a line still being written is read again next time.
    /// </summary>
    internal static long ForEachLine(Stream stream, int maxLine, Action<ReadOnlyMemory<byte>> onLine)
    {
        var most = maxLine + 1;   // a line of maxLine bytes and its newline
        var buf = new byte[Math.Min(64 * 1024, most)];
        int len = 0;              // bytes held in buf
        long bufAt = 0;           // where buf[0] is, counted from the stream's position
        long complete = 0;        // the end of the last complete line, counted the same way
        var skipping = false;     // the current line passed maxLine: its bytes are dropped until its newline
        while (true)
        {
            if (len == buf.Length)
            {
                if (buf.Length >= most) { skipping = true; bufAt += len; len = 0; }
                else Array.Resize(ref buf, (int)Math.Min((long)buf.Length * 2, most));
            }
            var n = stream.Read(buf, len, buf.Length - len);
            if (n <= 0) return complete;
            var from = len;
            len += n;
            var lineStart = 0;
            int nl;
            while ((nl = Array.IndexOf(buf, (byte)'\n', from, len - from)) >= 0)
            {
                if (!skipping) onLine(buf.AsMemory(lineStart, nl - lineStart));
                skipping = false;
                lineStart = from = nl + 1;
                complete = bufAt + lineStart;
            }
            if (skipping) { bufAt += len; len = 0; continue; }
            if (lineStart > 0)
            {
                Buffer.BlockCopy(buf, lineStart, buf, 0, len - lineStart);
                len -= lineStart;
                bufAt += lineStart;
            }
        }
    }

    /// <summary>
    /// Recent Cursor agent chats from ~/.cursor/projects/*/agent-transcripts.
    /// File times and the last JSONL record's role are used for status; message text is not returned.
    /// Project names come from Cursor workspaceStorage folder URIs (basename only) when available.
    /// </summary>
    internal IEnumerable<AgentSession> ReadCursor(string? projectsRoot = null, string? workspaceStorageRoot = null)
    {
        var root = projectsRoot ?? Path.Combine(Home, ".cursor", "projects");
        if (!Directory.Exists(root)) yield break;
        var cutoff = DateTime.UtcNow.AddHours(-3);
        if (!_cursorDiscovery.TryGetValue(root, out var discovered) || Environment.TickCount64 >= discovered.Next)
        {
            var files = new DirectoryInfo(root).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                .Where(f => f.LastWriteTimeUtc > cutoff
                    && f.Directory?.Parent?.Name.Equals("agent-transcripts", StringComparison.OrdinalIgnoreCase) == true
                    && !f.FullName.Replace('\\', '/').Contains("/.agent-data-cleanup-", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.FullName).ToArray();
            discovered = (Environment.TickCount64 + 30_000, files);
            _cursorDiscovery[root] = discovered;
        }

        var names = CursorProjectNames(workspaceStorageRoot);
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in discovered.Files)
        {
            AgentSession? s = null;
            try
            {
                var f = new FileInfo(path);
                if (!f.Exists || f.LastWriteTimeUtc <= cutoff) continue;
                active.Add(f.FullName);
                var id = f.Directory?.Name ?? Path.GetFileNameWithoutExtension(f.Name);
                if (string.IsNullOrWhiteSpace(id)) continue;
                var projectSlug = f.Directory?.Parent?.Parent?.Name ?? "";
                var project = names.TryGetValue(projectSlug, out var mapped) && !string.IsNullOrEmpty(mapped)
                    ? mapped
                    : CursorProjectFallback(projectSlug);
                var age = DateTime.UtcNow - f.LastWriteTimeUtc;
                var lastRole = CursorLastRoleCached(f);
                // A recent assistant message means the turn finished (idle). A recent user message means the
                // agent is still working on a reply (busy). "waiting" is reserved for user attention (Claude).
                var status = age < TimeSpan.FromMinutes(3)
                    ? lastRole is "assistant" ? "idle" : "busy"
                    : "idle";
                var shortId = id.Length >= 4 ? id[..4] : id;
                s = new AgentSession(
                    Id: "cursor:" + id,
                    Tool: "cursor",
                    Name: $"{project.ToLowerInvariant()}-{shortId}",
                    Project: project,
                    Status: status,
                    WaitingFor: null,
                    Since: new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                    StartedAt: new DateTimeOffset(f.CreationTimeUtc).ToUnixTimeMilliseconds());
            }
            catch { }
            if (s is not null) yield return s;
        }
        // only this root's entries: the other roots' transcripts are read (and kept) by their own calls
        var prefix = root.TrimEnd('/', '\\');
        foreach (var old in _cursorRoles.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !active.Contains(p)))
            _cursorRoles.TryRemove(old, out _);
    }

    /// <summary>Reuse the last-role parse while the transcript file is unchanged (same write time and length).</summary>
    private string? CursorLastRoleCached(FileInfo f)
    {
        if (_cursorRoles.TryGetValue(f.FullName, out var cached)
            && cached.LastWrite == f.LastWriteTimeUtc && cached.Length == f.Length)
            return cached.Role;
        var role = ReadCursorLastRole(f.FullName);
        _cursorRoles[f.FullName] = (f.LastWriteTimeUtc, f.Length, role);
        return role;
    }

    /// <summary>True when the role cache holds this path at the given write time and length (for tests).</summary>
    internal bool HasCachedCursorRole(string path, DateTime lastWriteUtc, long length) =>
        _cursorRoles.TryGetValue(path, out var cached) && cached.LastWrite == lastWriteUtc && cached.Length == length;

    /// <summary>Maps Cursor project-directory slugs to workspace folder names via workspaceStorage.</summary>
    private Dictionary<string, string> CursorProjectNames(string? workspaceStorageRoot)
    {
        if (_cursorProjectNames is not null && Environment.TickCount64 < _nextCursorProjectMap)
            return _cursorProjectNames;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var root = workspaceStorageRoot ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Cursor", "User", "workspaceStorage");
            // On macOS Application Support is SpecialFolder.UserProfile/Library/Application Support, not ApplicationData.
            if (!Directory.Exists(root) && OperatingSystem.IsMacOS())
                root = Path.Combine(Home, "Library", "Application Support", "Cursor", "User", "workspaceStorage");
            if (Directory.Exists(root))
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var file = Path.Combine(dir, "workspace.json");
                    if (!File.Exists(file)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(SharedFile.ReadAllText(file));
                        if (!doc.RootElement.TryGetProperty("folder", out var folderEl)
                            || folderEl.ValueKind != JsonValueKind.String
                            || folderEl.GetString() is not { Length: > 0 } folder)
                            continue;
                        // a folder opened over Remote - WSL (vscode-remote://wsl%2B<distro>/home/...) keeps its
                        // transcripts inside the distro, under the slug of its Linux path. .NET refuses that
                        // authority as a host, so the path is cut out by hand.
                        string local;
                        if (RemotePath(folder) is { } remote) local = remote;
                        else if (!Uri.TryCreate(folder, UriKind.Absolute, out var uri)) continue;
                        else local = uri.IsFile ? uri.LocalPath : folder;
                        if (string.IsNullOrEmpty(local)) continue;
                        var trimmed = local.Replace('\\', '/').TrimEnd('/');
                        var slug = CursorProjectSlug(trimmed);
                        if (slug.Length == 0) continue;
                        map[slug] = Path.GetFileName(trimmed.TrimEnd('/'));
                    }
                    catch { }
                }
            }
        }
        catch { }
        _cursorProjectNames = map;
        _nextCursorProjectMap = Environment.TickCount64 + 60_000;
        return map;
    }

    /// <summary>The path of a vscode-remote:// folder URI (unescaped), or null for any other kind of folder.</summary>
    internal static string? RemotePath(string folder)
    {
        const string scheme = "vscode-remote://";
        if (!folder.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var slash = folder.IndexOf('/', scheme.Length);
        return slash < 0 ? null : Uri.UnescapeDataString(folder[slash..]);
    }

    /// <summary>Slug for a workspace folder path; matches Cursor's projects directory name (no drive colon).</summary>
    internal static string CursorProjectSlug(string localPath)
    {
        var trimmed = localPath.Replace('\\', '/').TrimEnd('/');
        // Windows: "C:/Users/…" → "C-Users-…" so the key matches the projects folder name (':' is illegal in dir names).
        return trimmed.TrimStart('/').Replace('/', '-').Replace(":", "", StringComparison.Ordinal);
    }

    internal static string CursorProjectFallback(string projectSlug)
    {
        if (string.IsNullOrWhiteSpace(projectSlug)) return "Cursor";
        if (projectSlug.All(char.IsDigit)) return "Cursor";
        var parts = projectSlug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "Cursor" : parts[^1];
    }

    // Grow the tail until the final JSONL record fits; stay well below loading whole transcripts.
    private const int CursorRoleInitialBytes = 8192;
    private const int CursorRoleMaxBytes = 1024 * 1024;

    /// <summary>
    /// Parses the last JSONL record in a bounded tail window and returns its <c>role</c> only.
    /// The record may contain message text in memory for parsing; that text is not returned, stored, or sent.
    /// </summary>
    internal static string? ReadCursorLastRole(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = fs.Length;
        if (len == 0) return null;

        var take = (int)Math.Min(len, CursorRoleInitialBytes);
        while (true)
        {
            fs.Seek(len - take, SeekOrigin.Begin);
            var buf = new byte[take];
            var read = fs.Read(buf, 0, buf.Length);
            if (read <= 0) return null;

            var start = 0;
            var coversFileStart = take >= len;
            if (!coversFileStart)
            {
                // Window begins mid-record: drop the incomplete first line (or grow if there is no newline).
                var firstNl = Array.IndexOf(buf, (byte)'\n', 0, read);
                if (firstNl < 0)
                {
                    if (take >= len || take >= CursorRoleMaxBytes) return null;
                    take = (int)Math.Min(len, Math.Min(CursorRoleMaxBytes, (long)take * 2));
                    continue;
                }
                start = firstNl + 1;
            }

            string? lastRole = null;
            for (var i = start; i < read;)
            {
                var nl = Array.IndexOf(buf, (byte)'\n', i, read - i);
                var end = nl < 0 ? read : nl;
                if (end > i)
                {
                    try
                    {
                        var line = Encoding.UTF8.GetString(buf, i, end - i).Trim();
                        if (line.Length > 0)
                        {
                            using var doc = JsonDocument.Parse(line);
                            lastRole = Str(doc.RootElement, "role") ?? lastRole;
                        }
                    }
                    catch (JsonException) { }
                }
                if (nl < 0) break;
                i = nl + 1;
            }

            if (lastRole is not null) return lastRole;
            if (take >= len || take >= CursorRoleMaxBytes) return null;
            take = (int)Math.Min(len, Math.Min(CursorRoleMaxBytes, (long)take * 2));
        }
    }

    /// <summary>Claude Code writes its process' start time (a FILETIME) into the session file; another process with the same PID started later.</summary>
    private static bool SameStart(int pid, long fileTimeUtc)
    {
        try { using var p = Process.GetProcessById(pid); return Math.Abs(p.StartTime.ToFileTimeUtc() - fileTimeUtc) < 10_000_000; } // 1 s
        catch { return true; }
    }

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    private static string? Str(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    // a string that is only whitespace answers like no string at all: a title of spaces would
    // otherwise win its place in a fallback chain and cost the row its name (and the chat itself)
    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static long? Long(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;

    /// <summary>
    /// The millisecond value of a record's <c>timestamp</c>, or null when it carries none.
    /// <para>WorkBuddy writes these in Unix milliseconds, but nothing in the record pins the unit: a seconds-sized
    /// stamp read as milliseconds is a date in 1970 that passes any "not in the future" test and would show a chat
    /// as decades stale the moment it answered. So the unit is decided by size — anything below
    /// <see cref="TranscriptSecondsCeiling"/> is too small to be a millisecond time of a transcript this reader
    /// opens, and is read as Unix <em>seconds</em> and scaled. A string timestamp is not a number at all and reads
    /// as null, which the caller takes as "the end says nothing": the row stays busy rather than showing an age it
    /// cannot stand behind.</para>
    /// </summary>
    private static long? TranscriptStampMs(JsonElement e) =>
        Long(e, "timestamp") is { } raw
            ? (raw > 0 && raw < TranscriptSecondsCeiling ? raw * 1000 : raw)
            : null;
}

/// <summary>The "work" data the phone gets, on the live stream and on the polling path alike: sessions and GitHub.</summary>
public static class WorkFeed
{
    // The WorkBuddy facts the phone's self-check card shows: whether the hook is installed in
    // ~/.workbuddy/settings.json (a plain flag — the path itself stays on this computer, it names
    // the user's home folder), and the approval and session switches from the config (booleans
    // again; the config file itself never leaves this computer). WorkBuddy rows are only sent
    // while sessions are shared, so the switches ride along every "work" frame for the card to read.
    public static object Build(SessionMonitor sessions, GitHubMonitor gh, WorkBuddyConfig? workbuddy = null,
        bool hookInstalled = false, string? homeDir = null, HermesConfig? hermes = null, WorkBuddyReceipts? receipts = null, int? currentPort = null)
    {
        // one published read for both the rows and the progress keyed by them: two Snapshot() calls could answer
        // across a refresh, and a progress entry would then name a row this frame does not carry
        var rows = AiActivity.Annotate(sessions.Snapshot(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); // the Pet: what Claude Code does
        return new
        {
            sessions = rows,
            github = gh.Snapshot(),
            // null while the office is off: the widget draws nothing instead of an empty "no agents" claim.
            hermes = hermes is null ? null : HermesOffice.Build(hermes),
            workbuddy = workbuddy is null ? null : new { installed = hookInstalled, approvals = workbuddy.PhoneApprovals, sessions = workbuddy.Sessions,
                // how far the session row itself draws a chat's steps; the panel reads it from this frame
                // Task usage is fetched on demand from /api/work/usage?id=, never read or sent per frame.
                progressDetail = workbuddy.ProgressDetail.ToString().ToLowerInvariant(),
                // which editions this machine runs, so the phone's badge and edition
                // filter exist only on a machine with both installed (a single-edition
                // user sees no new UI at all). Folder existence is the whole question:
                // the same check the readers themselves gate on.
                editions = Editions(homeDir),
                // whether the hook commands in the settings files point at this agent's
                // port: true when a match is found, false when a file was read but none
                // matched, null when no file could be read (the self-check card shows
                // unknown, never a false "on").
                hookPortMatches = currentPort is null ? null : WorkBuddyDoctor.PortMatchesCached(currentPort.Value),
                // the latest silent-path receipt: why a prompt was left to WorkBuddy's own window
                // instead of the phone, as a stable code and the moment it happened. Null when
                // nothing was skipped since the agent started. The count is how many skips have
                // been recorded (capped at Capacity). The receipts belong to the agent's
                // ApprovalStore, which is where a skip is judged; the store hands them here
                // through the receipts argument. The field is only sent while a WorkBuddy
                // phone feature is on: with both switches off nothing about a skip reaches the phone.
                skipped = workbuddy is { PhoneApprovals: true } or { AnswerElicitations: true }
                    ? (receipts?.Latest() is { } latest
                        ? new { code = latest.Code, at = latest.At, count = receipts.Count } : null)
                    : null },
            progress = Progress(rows, workbuddy?.ShowProgress == true, workbuddy?.ShareSessionTitles == true, homeDir,
                steps: workbuddy is { ProgressDetail: not WorkBuddyProgressDetail.Off }),
            changes = Changes(rows, workbuddy?.ShowProgress == true, workbuddy?.ShareSessionTitles == true, homeDir),
            today = Today(rows, workbuddy?.Sessions == true && workbuddy?.ShowToday == true, homeDir),
        };
    }

    /// <summary>The edition folders this machine runs, in a stable order (CN first, then the
    /// Global one beside it). Checked by folder existence only — the same gate every reader
    /// uses — so the answer costs two stat calls per work frame and a machine with one
    /// edition answers a one-item list, which the phone reads as "no edition UI".</summary>
    internal static IReadOnlyList<string> Editions(string? homeDir)
    {
        var home = homeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<string>(2);
        foreach (var edition in new[] { WorkBuddyEdition.Cn, WorkBuddyEdition.Global })
            if (Directory.Exists(Path.Combine(home, edition.Folder)))
                list.Add(edition.Id);
        return list;
    }

    /// <summary>
    /// The day's totals for the "today" card: what WorkBuddy finished, touched and wrote since local midnight, plus
    /// how many chats are working right now. The live count comes from the rows this frame already carries — the
    /// snapshot is read once per frame, and a second read could count a chat this frame does not show. Read under the
    /// same switch as the rest: a day's file counts say as much about someone's work as their task list does.
    /// </summary>
    internal static WorkBuddyTodayCard? Today(IReadOnlyList<AgentSession> rows, bool show, string? homeDir)
    {
        // null rather than zeroes: a card of four zeros reads as "you did nothing today", which is not what a
        // switched-off feature means. The card is simply absent.
        if (!show) return null;
        // Both editions, each summed on its own: the sessions widget's edition filter (All / China / Global)
        // answers about this card too, so a Global selection must not carry the CN edition's numbers. A
        // single-edition machine reads only the folder it has; the other side is plain zero. One clock value
        // is taken here and handed to both reads, so a frame landing across midnight cannot pair the CN
        // edition's last day with the Global edition's new one.
        var at = DateTime.Now;
        var cnDay = WorkBuddyDaily.ReadFor(WorkBuddyEdition.Cn, homeDir, at);
        var globalDay = WorkBuddyDaily.ReadFor(WorkBuddyEdition.Global, homeDir, at);
        // the frame's rows carry Claude, Codex and the rest too — only WorkBuddy's own chats
        // are what a WorkBuddy card counts. A chat running a command is working as much as one
        // writing a reply, and the phone already paints the two the same colour; "waiting" is
        // the opposite — it is a chat stopped on a question, not one making progress.
        // A row's id prefix names its edition (workbuddy-ai: is Global, workbuddy: is CN), the
        // same rule the edition filter itself uses.
        var liveCn = 0;
        var liveGlobal = 0;
        foreach (var row in rows)
        {
            if (row.Tool != "workbuddy" || row.Status is not ("busy" or "shell")) continue;
            if (row.Id.StartsWith(WorkBuddyEdition.Global.IdPrefix, StringComparison.Ordinal)) liveGlobal++;
            else liveCn++;
        }
        var cn = new WorkBuddyTodayNumbers(cnDay.TasksDone, cnDay.Files, cnDay.Additions, cnDay.Deletions, liveCn, cnDay.Capped);
        var global = new WorkBuddyTodayNumbers(globalDay.TasksDone, globalDay.Files, globalDay.Additions, globalDay.Deletions, liveGlobal, globalDay.Capped);
        return new WorkBuddyTodayCard(cnDay.TasksDone + globalDay.TasksDone, cnDay.Files + globalDay.Files,
            cnDay.Additions + globalDay.Additions, cnDay.Deletions + globalDay.Deletions, liveCn + liveGlobal,
            cnDay.Capped || globalDay.Capped, cn, global);
    }

    /// <summary>
    /// What each chat's last turn changed, keyed like <see cref="Progress"/>. A finished turn can then say "changed 3
    /// files · +127 −40" instead of only that it finished. Read under the same switch: a chat whose steps are not
    /// shared has no reason to share what it touched either. <paramref name="titles"/> is the second switch and only
    /// drops the file names: the counts above are numbers and stay.
    /// </summary>
    internal static Dictionary<string, WorkChangeSummary> Changes(IReadOnlyList<AgentSession> rows, bool show, bool titles, string? homeDir)
    {
        var changes = new Dictionary<string, WorkChangeSummary>(StringComparer.Ordinal);
        if (!show) return changes;
        foreach (var row in rows)
        {
            if (row.Tool != "workbuddy") continue;
            // the row's id prefix says which edition's changes-index folder to read under
            if (!TryStripWorkBuddyPrefix(row.Id, out var bare, out var edition)) continue;
            // one bad row must not fail the frame: a status file can carry an id that becomes an unusable path,
            // and a reader that throws here would take down /api/work and every live stream for this phone.
            try
            {
                if (WorkBuddyChanges.Latest(bare, homeDir, titles, edition) is { } change)
                    changes[row.Id] = change;
            }
            catch (Exception) { /* skip this row; every other chat still gets its summary */ }
        }
        return changes;
    }

    /// <summary>
    /// Each chat's step count, keyed by the id the phone already holds that chat under, so drawing a row needs no
    /// second lookup. Kept beside the rows rather than inside AgentSession: that record is shared by every tool, and
    /// a field only WorkBuddy ever fills would show up as a gap in seven others. <paramref name="titles"/> is the
    /// second switch: with it off the files are still read — "3/7" needs them — and only the step's subject is
    /// dropped, because that is the part that was written in the chat.
    /// </summary>
    internal static Dictionary<string, WorkBuddyProgress> Progress(IReadOnlyList<AgentSession> rows, bool show, bool titles, string? homeDir, bool steps = false)
    {
        var progress = new Dictionary<string, WorkBuddyProgress>(StringComparer.Ordinal);
        if (!show) return progress;
        foreach (var row in rows)
        {
            if (row.Tool != "workbuddy") continue;
            // the row's id prefix says which edition's tasks folder to read under
            if (!TryStripWorkBuddyPrefix(row.Id, out var bare, out var edition)) continue;
            // one bad row must not fail the frame: see Changes above
            try
            {
                if (WorkBuddyTasks.For(bare, homeDir, titles, steps, edition) is { } p)
                    progress[row.Id] = p;
            }
            catch (Exception) { /* skip this row; every other chat still gets its progress */ }
        }
        return progress;
    }

    /// <summary>The prefix every WorkBuddy row's id carries (see ReadWorkBuddy).</summary>
    internal const string WorkBuddySessionPrefix = "workbuddy:";

    /// <summary>
    /// Strips the edition prefix a WorkBuddy row's id carries and answers the bare session id
    /// with the edition that prefix names: a <c>workbuddy-ai:</c> row reads its tasks and changes
    /// under ~/.workbuddy-ai, a <c>workbuddy:</c> row under ~/.workbuddy. A row carrying
    /// neither prefix (or a bare id too short to carry one) is not this feed's to read.
    /// </summary>
    internal static bool TryStripWorkBuddyPrefix(string id, out string bare, out WorkBuddyEdition edition)
    {
        foreach (var candidate in new[] { WorkBuddyEdition.Global, WorkBuddyEdition.Cn })
            if (id.StartsWith(candidate.IdPrefix, StringComparison.Ordinal) && id.Length > candidate.IdPrefix.Length)
            {
                bare = id[candidate.IdPrefix.Length..];
                edition = candidate;
                return true;
            }
        bare = "";
        edition = WorkBuddyEdition.Cn;
        return false;
    }
}

/// <summary>One edition's share of the today card: its own finished tasks, changed files and line totals,
/// plus how many of its chats are working right now. <see cref="Capped"/> is per edition because each
/// edition is read on its own: a CN count can be short while the Global one was fully read.</summary>
public readonly record struct WorkBuddyTodayNumbers(int TasksDone, int Files, long Additions, long Deletions, int Live, bool Capped = false);

/// <summary>
/// The "today" card's numbers. <paramref name="Live"/> is counted from the rows in the same frame rather than from
/// a second snapshot, so it always agrees with the list drawn beneath it; the other four come from files and are
/// therefore cached (see <see cref="WorkBuddyDaily"/>). <paramref name="Cn"/> and <paramref name="Global"/> carry
/// each edition's own share so the widget's edition filter can show the edition the user picked instead of the
/// machine-wide total; both are null only for an older agent that did not send them.
/// </summary>
/// <param name="Live">WorkBuddy chats working right now (busy or running a command).</param>
/// <param name="Capped">True when one read pass hit its file limit, so the counts carry a "+" until the next pass.</param>
public readonly record struct WorkBuddyTodayCard(int TasksDone, int Files, long Additions, long Deletions, int Live,
    bool Capped = false, WorkBuddyTodayNumbers? Cn = null, WorkBuddyTodayNumbers? Global = null);
