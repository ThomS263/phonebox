using System.Collections.Concurrent;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <param name="Tool">The tool Claude Code wants to use (Bash, Edit, Write, WebFetch, an MCP tool…).</param>
/// <param name="Detail">What it wants to do: the command, the file path, the URL…</param>
/// <param name="Tool">The tool the coding agent wants to use (Bash, Edit, Write, WebFetch, an MCP tool…).</param>
/// <param name="Detail">What it wants to do: the command, the file path, the URL…</param>
/// <param name="Kind">"permission" (Allow / Deny) or "question" (an agent question; OpenCode's can be answered on the phone).</param>
/// <param name="Options">For a question: the answers to pick from, in order.</param>
/// <param name="Custom">For a question: a typed answer is accepted too (OpenCode's "custom" field flag).</param>
/// <param name="Always">Offer an Allow always button: true for OpenCode's permission prompts (OpenCode saves the pattern).</param>
/// <param name="AlwaysNotBefore">Earliest moment Allow always may be taken: the countdown, checked here too — the
/// phone's own countdown is a guard rail, not the security check.</param>
/// <param name="AlwaysPattern">What Allow always would save for the project (OpenCode's proposed pattern), shown on
/// the card so the user can see what they would allow from then on.</param>
/// <param name="HighRisk">The agent judged this request a high-risk write (see ClaudeHook.IsHighRisk);
/// the phone asks for a second tap before allowing such a card.</param>
/// <param name="Reply">A question that is a reply to a finished Claude Code turn (Reply from the phone): besides the
/// typed answer it takes "skip" (Done), which ends the turn at once, and the phone does not point to the terminal.</param>
/// <param name="UntitledProject">The name a card must show when WorkBuddy chat-title sharing is off, captured when
/// the card is created: once <see cref="Project"/> holds a chat title the title cannot be taken back out of it.
/// Only WorkBuddy cards carry one; other sources keep their project as before.</param>
/// <param name="Machine">For Claude Code on another machine: the name of the machine whose key the hook carried, set on
/// this computer (never taken from the request). The phone shows the card as remote, with that name. Null for a request
/// from this computer.</param>
/// <param name="MachineId">The id of that machine: what the card belongs to. Withdrawals and the cap on waiting cards
/// go by it, so renaming a machine keeps its cards its own and a name given to another machine later never matches
/// them. Kept on this computer: the phone gets the name only.</param>
public sealed record Approval(string Id, string Source, string Session, string Project, string Cwd, string Tool, string Detail,
    string? Description, long CreatedAt, long ExpiresAt, string Kind = "permission",
    ApprovalOption[]? Options = null, bool Custom = false, bool Always = false,
    long AlwaysNotBefore = 0, string? AlwaysPattern = null, bool HighRisk = false, bool Reply = false,
    string? UntitledProject = null, string? Machine = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? MachineId = null);

/// <summary>One answer an agent question can be answered with.</summary>
public sealed record ApprovalOption(string Value, string Label, string? Description);

/// <summary>
/// Permission prompts waiting for an answer from the phone. An AI coding-agent hook posts the request and waits; the
/// phone shows Allow / Deny and posts the decision back. If no phone is around, or nobody answers in time, the request
/// ends without a decision and the coding agent asks in its normal UI as usual.
/// </summary>
public sealed class ApprovalStore(PushStore events, ILogger<ApprovalStore> log, ConfigStore? config = null)
{
    private readonly TimeProvider _clock = TimeProvider.System;

    /// <summary>This agent's own receipts: one store per agent, so a test's records
    /// never meet another test's (the maintainer's review of #2667). The clocked
    /// constructor replaces it with one stamped by the store's clock.</summary>
    public WorkBuddyReceipts Receipts { get; init; } = new();

    // the clocked constructor swaps in receipts stamped by the same clock the store was given
    internal ApprovalStore(PushStore events, ILogger<ApprovalStore> log, TimeProvider clock, ConfigStore? config = null) : this(events, log, config)
    {
        _clock = clock;
        Receipts = new WorkBuddyReceipts(clock);
    }

    private sealed record Pending(Approval Approval, TaskCompletionSource<string?> Decision);
    private readonly ConcurrentDictionary<string, Pending> _pending = new();
    /// <summary>The longest text a permission card shows. It is never cut: a longer request gets no card.</summary>
    internal const int MaxPermissionDetail = 12_000;
    /// <summary>Cards one remote Claude Code machine may have waiting at once (see <see cref="Approval.MachineId"/>).</summary>
    internal const int MaxPerMachine = 20;
    private readonly object _machineGate = new();

    /// <summary>When the phone last polled the agent; approvals are only offered to a phone that is actually there.</summary>
    public static long PhoneLastSeen;

    public static bool PhoneConnected => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Interlocked.Read(ref PhoneLastSeen) < 5000;

    /// <summary>How the phone reaches the agent right now: "USB" (adb), "Wi-Fi" (a live stream from the phone in the last
    /// few seconds, over Wi-Fi or Tailscale), or null when it does not. The settings badge, the tray and the macOS menu bar
    /// all go by this, so none of them says "waiting for phone" while the panel runs over Wi-Fi (#1161).</summary>
    public static string? LinkVia(bool usb) => usb ? "USB" : PhoneConnected ? "Wi-Fi" : null;

    /// <summary>The requests the phone can still answer; one past its expiry is left out even before it is cleaned up.
    /// A WorkBuddy card's project is read through today's title switch: the chat title is only sent while sharing is
    /// on, and the workspace name captured when the card was created takes its place the moment it is off (even
    /// for a card that was opened before the switch changed). Other sources' projects are unchanged.</summary>
    public IReadOnlyList<Approval> Snapshot()
    {
        var now = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        // Read the switch on every poll, not when the card was made: turning sharing off takes effect at once.
        var shareTitles = config?.Get().WorkBuddy.ShareSessionTitles ?? false;
        return _pending.Values.Select(p => p.Approval).Where(a => a.ExpiresAt > now).OrderBy(a => a.CreatedAt)
            .Select(a => a.Source == "WorkBuddy" && !shareTitles && a.UntitledProject is { } plain
                ? a with { Project = plain } : a).ToList();
    }

    /// <summary>This agent's clock in epoch milliseconds; the phone's countdown is corrected by
    /// the offset between this and its own clock, so a drifting phone clock never locks a card
    /// early (or rings one back after the agent has already moved on).</summary>
    public long AgentNow() => _clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Shows the request on the phone and waits for "allow" / "deny"; null = no answer (fall back to the terminal).</summary>
    /// <summary>Notes in the log why a coding agent's prompt was left to its own window instead of the phone.
    /// A WorkBuddy skip also leaves a receipt — its stable code and the moment it happened — for the phone's
    /// self-check card, so a prompt that never reached the phone is not invisible there either. The receipt
    /// never carries the reason text, which can hold the question or the chat's words. A receipt is only
    /// recorded while a WorkBuddy phone feature is on: with both switches off nothing about a skip reaches
    /// the phone.</summary>
    public void Skipped(string source, string reason)
    {
        log.LogInformation("{Source} permission prompt left to the computer: {Reason}", source, reason);
        if (source == "WorkBuddy" && config?.Get().WorkBuddy is { } wb && (wb.PhoneApprovals || wb.AnswerElicitations))
            Receipts.Record(WorkBuddyReceipts.CodeFor(reason));
    }

    /// <summary>The audit line for a request allowed without a card because the phone allowed it always before
    /// (WorkBuddy's Allow always): the tool and the workspace's folder name, never what the request would do.</summary>
    public void AllowedAlways(string source, string tool, string folder) =>
        log.LogInformation("{Source} permission prompt allowed without a card: {Tool} in {Folder} was allowed always from the phone", source, tool, folder);

    /// <summary>The audit line for a new Allow always: the tool and the workspace's folder name only.</summary>
    public void NotRemembered(string source, string tool, string folder) =>
        log.LogInformation("{Source} permission prompt allowed once: Allow always for {Tool} in {Folder} could not be saved", source, tool, folder);

    public void RememberedAlways(string source, string tool, string folder) =>
        log.LogInformation("{Source} Allow always remembered: {Tool} in {Folder}", source, tool, folder);

    /// <param name="waitForPhone">Keep the card until its expiry even when no phone is connected, so a phone that
    /// connects later still gets it (Claude Code's "Keep prompts waiting while the phone is away"). Only for a caller
    /// whose agent keeps asking in its own window meanwhile: one that waits for the hook would stall.</param>
    public async Task<string?> AskAsync(Approval a, CancellationToken aborted, bool waitForPhone = false)
    {
        // Allow stands for the whole request, so one the card cannot show whole is asked on the computer, as without a phone
        if (a.Kind == "permission" && a.Detail.Length > MaxPermissionDetail)
        {
            log.LogInformation("approval: a {Source} request of {Length} characters is too long for the phone's card; it is asked on the computer",
                a.Source, a.Detail.Length);
            return null;
        }
        var away = !PhoneConnected;
        if (away && !waitForPhone)
        {
            // said in the log: a prompt that never reaches the phone is otherwise invisible (#497)
            Skipped(a.Source, LastSeen());
            return null;
        }
        if (a.ExpiresAt <= _clock.GetUtcNow().ToUnixTimeMilliseconds()) return null;
        var pending = new Pending(a, new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously));
        // DSH's card id comes from outside the agent, so it must not take over an id that is already waiting: replacing
        // that card would leave it unanswerable. Every other agent keeps its own re-offer behaviour (OpenCode re-offers
        // the same id and replaces its own card; AskAsync's cleanup is guarded so the newer entry survives).
        if (a.MachineId is null)
        {
            var added = _pending.TryAdd(a.Id, pending);
            if (!added && a.Source == "DSH")
            {
                log.LogWarning("approval {Id}: already waiting for {Other}, so this DSH card was refused",
                    a.Id, _pending.TryGetValue(a.Id, out var waiting) ? waiting.Approval.Source : "another agent");
                return null;
            }
            if (!added) _pending[a.Id] = pending;
        }
        else
        {
            // another machine has at most MaxPerMachine cards waiting, so a stuck or compromised one cannot flood the
            // phone: past it there is no decision and Claude Code asks on that machine
            lock (_machineGate)
            {
                if (_pending.Values.Count(p => p.Approval.MachineId == a.MachineId) >= MaxPerMachine)
                {
                    Skipped(a.Source, $"remote machine {a.Machine} already has {MaxPerMachine} cards waiting");
                    return null;
                }
                _pending[a.Id] = pending;
            }
        }
        events.Emit("approval", JsonSerializer.SerializeToElement(new { id = a.Id }));
        // the log follows the card's read path: with title sharing off, the workspace name is logged
        // instead of the chat title, so logs people attach to bug reports keep prompt-derived text out
        var loggedProject = a.Source == "WorkBuddy" && a.UntitledProject is { } plain
            && !(config?.Get().WorkBuddy.ShareSessionTitles ?? false) ? plain : a.Project;
        if (away)
        {
            // the card is in Snapshot() from now on, so the phone shows it at its next poll if it comes back in time
            if (a.Machine is null) log.LogInformation("approval {Id}: {Tool} in {Project} waits for the phone ({Reason})", a.Id, a.Tool, loggedProject, LastSeen());
            else log.LogInformation("approval {Id}: {Tool} in {Project} from remote machine {Machine} waits for the phone ({Reason})", a.Id, a.Tool, loggedProject, a.Machine, LastSeen());
        }
        else if (a.Machine is null) log.LogInformation("approval {Id}: {Tool} in {Project} sent to the phone", a.Id, a.Tool, loggedProject);
        else log.LogInformation("approval {Id}: {Tool} in {Project} from remote machine {Machine} sent to the phone", a.Id, a.Tool, loggedProject, a.Machine);
        try
        {
            // exactly the time left: Decide refuses an answer from the expiry on, so waiting longer only delays the terminal
            var timeout = TimeSpan.FromMilliseconds(Math.Max(0, a.ExpiresAt - _clock.GetUtcNow().ToUnixTimeMilliseconds()));
            // The hook process goes away when the user answers in the terminal; that cancels the request here.
            await Task.WhenAny(pending.Decision.Task, Task.Delay(timeout, aborted));
            // The decision task is the one outcome: a timeout or cancel closes it with null, so a Decide that loses
            // the race reports false; a Decide that won before this line is returned even though the wait ended.
            pending.Decision.TrySetResult(null);
            return await pending.Decision.Task;
        }
        catch (OperationCanceledException) { pending.Decision.TrySetResult(null); return null; }
        finally
        {
            // Only this ask's own pending entry goes: a withdrawn offer whose id was re-offered in the meantime
            // must not drop the newer card's pending (same id, newer approval) or emit a stale approval-done
            var replaced = _pending.TryGetValue(a.Id, out var current) && !ReferenceEquals(current, pending);
            if (!replaced)
            {
                _pending.TryRemove(new KeyValuePair<string, Pending>(a.Id, pending));
                events.Emit("approval-done", JsonSerializer.SerializeToElement(new { id = a.Id }));
            }
        }
    }

    private static string LastSeen()
    {
        var seen = Interlocked.Read(ref PhoneLastSeen);
        return seen == 0 ? "the phone has not been seen since the agent started"
            : $"the phone was last seen {Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - seen) / 1000} s ago";
    }

    public bool Decide(string id, string decision, string? value = null)
    {
        if (!_pending.TryGetValue(id, out var p)) return false;
        var a = p.Approval;
        var now = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (a.ExpiresAt <= now) return false;
        // An answer is tied to the card it answers — the phone's countdown is a guard rail, not the security check.
        // A permission card takes allow / deny, and "always" only when the card offers it (OpenCode saves the
        // pattern) and not before the countdown. A question card takes an answer: one of the card's choices, or a
        // typed answer when the card allows one. "skip" ("Got it") ends a question the phone cannot answer, without
        // a decision; on a reply card it is Done, handled first. Anything else is not this card's answer and is refused.
        string? result;
        if (a.Kind == "question" && a.Reply && decision == "skip")
        {
            // Done on a reply card ends the wait with no answer at all, so it can never be mistaken for a reply that
            // reads "skip"
            if (!p.Decision.TrySetResult(null)) return false;
            log.LogInformation("approval {Id}: {Decision} from the phone", id, decision);
            return true;
        }
        if (a.Kind == "question")
        {
            var raw = value ?? "";
            // the card's choices are matched exactly as they were offered (no trimming or capping first); a typed
            // answer is trimmed and capped for the reply
            string Typed(string s) { var t = s.Trim(); return t.Length > 500 ? t[..500] : t; }
            if (decision == "skip" && a.Options is not { Length: > 0 } && !a.Custom) result = "skip";
            else if (decision == "answer" && raw.Length > 0
                && a.Options is { Length: > 0 } opts && Array.Find(opts, o => o.Value == raw) is { } hit)
                result = hit.Value;
            else if (decision == "answer" && a.Custom && Typed(raw) is { Length: > 0 } typed)
                result = typed; // a typed answer — also one that is not among the card's choices; blank is no answer
            else result = null;
        }
        else
        {
            result = decision switch
            {
                "allow" or "deny" => decision,
                "always" when a.Always && now >= a.AlwaysNotBefore => "always",
                _ => null,
            };
        }
        if (result is null)
        {
            log.LogDebug("approval {Id}: refused {Decision} (not an answer this card takes)", id, decision);
            return false;
        }
        // accepted only if it wins against the timeout and the cancel (see AskAsync), and only then logged as such
        if (!p.Decision.TrySetResult(result)) return false;
        log.LogInformation("approval {Id}: {Decision} from the phone", id, decision);
        return true;
    }

    /// <summary>
    /// The coding agent went on without the phone (the user answered in its own window), so its cards leave the phone
    /// now instead of at their expiry. With a tool and detail, only the card for that request; without, every card of
    /// the session, except the cards titled <paramref name="exceptTool"/>. Only the cards of the machine whose id is
    /// <paramref name="machineId"/> (null: this computer), so one machine never withdraws another's or this computer's.
    /// Returns how many cards were withdrawn.
    /// </summary>
    public int Withdraw(string source, string session, string? tool = null, string? detail = null, string? exceptTool = null,
        string? machineId = null)
    {
        var n = 0;
        foreach (var p in _pending.Values)
        {
            var a = p.Approval;
            if (a.Source != source || a.Session != session || a.MachineId != machineId) continue;
            if (tool is not null && (a.Tool != tool || a.Detail != detail)) continue;
            if (exceptTool is not null && a.Tool == exceptTool) continue;
            // AskAsync wakes with no decision, drops the pending entry and tells the phone (approval-done)
            if (!p.Decision.TrySetResult(null)) continue;
            n++;
            log.LogInformation("approval {Id}: answered on the computer, removed from the phone", a.Id);
        }
        return n;
    }

    /// <summary>
    /// Withdraw one exact pending card by id, without a decision. Used when another answerer (e.g. the computer's
    /// own approval UI) won the same request: the phone card leaves at once instead of lingering until expiry.
    /// Returns true only when this call was the one that woke the pending request.
    /// </summary>
    public bool WithdrawById(string id, string? source = null)
    {
        if (!_pending.TryGetValue(id, out var p)) return false;
        // Only the integration that asked may take a card back: the endpoint is on loopback, so without this another
        // local process that learned a card id could withdraw someone else's approval.
        if (source is not null && p.Approval.Source != source) return false;
        // Remove synchronously so Snapshot() (what the phone polls) never shows a withdrawn card, even for the brief
        // window before AskAsync's finally runs. TryRemove with the pair itself keeps a re-offered card with the same id.
        if (!_pending.TryRemove(new KeyValuePair<string, Pending>(id, p))) return false;
        if (!p.Decision.TrySetResult(null)) return false;
        // AskAsync's finally still emits approval-done when it wakes; no duplicate needed here.
        log.LogInformation("approval {Id}: withdrawn, answered elsewhere", id);
        return true;
    }

    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
}

/// <summary>The decision endpoint of the approval cards, mapped by Program.cs and, behind the real gate, by the tests.</summary>
internal static class ApprovalApi
{
    /// <summary>
    /// <c>POST /api/approvals/{id}</c>: Allow, Deny or an answer, from the phone (or a paired browser panel) only. The local
    /// port is refused: any program on this computer can reach it, and the prompt it would answer is the one that asks
    /// whether such a program may run a command.
    /// </summary>
    public static void Map(IEndpointRouteBuilder app, RequestGate gate)
    {
        app.MapPost("/api/approvals/{id}", (string id, string decision, string? value, HttpContext ctx, ApprovalStore a) =>
            !gate.OnPhonePort(ctx) ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : a.Decide(id, decision, value) ? Results.Ok() : Results.NotFound());
        app.MapGet(WaitingPath, (ApprovalStore a) => Results.Json(Waiting(a.Snapshot())));
    }

    /// <summary>
    /// <c>GET /api/approvals/waiting</c>: what a phone switched to another computer may learn about the cards waiting
    /// here, so it can offer to switch (#2169). Read-only, and it does not count as the phone being here (see
    /// <see cref="RequestGate"/>): a phone that only watches is never sent prompts it is not showing.
    /// </summary>
    public const string WaitingPath = "/api/approvals/waiting";

    /// <summary>The waiting path as routing matches it: any case, with or without a trailing slash.</summary>
    public static bool IsWaiting(PathString path) =>
        new PathString((path.Value ?? "").TrimEnd('/')).Equals(WaitingPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>The count and, per card, only what the banner names: never the tool input, the command, the question,
    /// its choices or Claude's reply. The project is the card's folder name, never a session's or chat's title (a named
    /// Claude Code session, a WorkBuddy chat); a WorkBuddy card names its workspace. An OpenCode question whose title is
    /// the question itself is named by its source instead.</summary>
    internal static object Waiting(IReadOnlyList<Approval> cards) => new
    {
        count = cards.Count,
        items = cards.Select(a => new
        {
            id = a.Id,
            source = a.Source,
            // a Claude Code card's Project can be a named session's title: with no folder to name it sends none
            project = a.UntitledProject ?? FolderName(a.Cwd) ?? (a.Source == "Claude Code" ? "" : a.Project),
            tool = a.Source == "OpenCode" && a.Kind == "question" ? "OpenCode has a question" : a.Tool,
            kind = a.Kind,
            machine = a.Machine,
            expiresAt = a.ExpiresAt,
        }).ToList(),
    };

    /// <summary>The last folder of a card's working directory, with either separator (a remote machine may run another
    /// system), or null when the card has none (Vibe, the MCP question).</summary>
    internal static string? FolderName(string cwd) =>
        cwd.TrimEnd('\\', '/') is { Length: > 0 } trimmed && trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..] is { Length: > 0 } name
            // a Windows drive root (C:\) names no folder, as / does not; a folder named C: under another one (/work/C:) does
            && !(trimmed.Length == 2 && trimmed[1] == ':' && char.IsAsciiLetter(trimmed[0]))
            ? name : null;
}
