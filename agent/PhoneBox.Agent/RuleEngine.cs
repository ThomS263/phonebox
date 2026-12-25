using System.Diagnostics;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Automation rules (Settings › Rules): checks every rule once a second and, when its condition starts to hold, switches
/// the phone to a page, shows a notification, pushes a value or shows the night screen (the "night" action has no event of
/// its own: the phone shows the night screen while the rule is in its active list and goes back when it leaves it). Rules
/// marked "while active" undo their effect when the condition ends: the phone goes back to the page it was on and a pushed
/// value is removed again.
/// </summary>
public sealed class RuleEngine(ConfigStore config, PushStore push, SessionMonitor sessions, MediaMonitor media, SystemMonitor system,
    PrivacyMonitor privacy, CalendarMonitor calendar, ObsMonitor obs, QuotaMonitor quotas, GitHubMonitor github, BatteryMonitor batteries,
    PingMonitor ping, AudioControl audio, ILogger<RuleEngine> log, WebsiteMonitor? websites = null, TrelloMonitor? trello = null, MailMonitor? mail = null,
    DiscordMonitor? discord = null) : BackgroundService
{
    /// <summary>CPU spikes are normal; the CPU rule waits this long unless the rule sets its own "for" time.</summary>
    private const int CpuSustainSec = 15;
    /// <summary>A condition has to stay off this long before a rule ends, so a flickering condition does not flap.</summary>
    public const int ReleaseSec = 4;

    private sealed class RuleState(RuleConfig rule)
    {
        public RuleConfig Rule { get; } = rule;
        public bool StateActive;
        public bool Active => StateActive || DiscordUntil != 0;
        public readonly bool TracksDiscord = rule.HasDiscordEvent();
        public long Cursor;
        public long DiscordUntil;
        public PushItem? HeldPush;
        public Shortcut? HeldShortcut;
        public DiscordMonitor.RuleEvent[] Events = [];
        public long TrueSince;
        public long FalseSince;
        // the turn-end sequence this state starts from: a rule added or edited does not
        // consume an end that was observed before it existed (its first sight is a
        // first sight, like a Discord rule seeded with the latest event id)
        public long TurnSeq;
        // the events a "calendar-soon" rule has acted for since it became active: when windows overlap the condition
        // never lets go, so the rule acts again for each event that comes up next
        public readonly HashSet<string> Subjects = [];
        // the push comparisons with a release value that have crossed their threshold and not yet come back over the
        // release value, by their place in the rule ("" for the rule itself, "/0/1" for the second condition of its
        // first group)
        public readonly HashSet<string> Latched = [];
    }

    // keyed by the rule's serialized form, so editing a rule ends the old version and starts the new one
    private readonly Dictionary<string, RuleState> _states = [];
    // last time each rule (by id) fired, for the cooldown; survives edits of the rule
    private readonly Dictionary<string, long> _fired = [];
    // the problems of rules turned off when the settings file was read, each logged once
    private readonly HashSet<string> _reported = [];
    private volatile string[] _active = [];
    private long _pausedUntil; // unix ms
    private HashSet<string>? _procs;
    private long _procsAt;
    private double _idle;
    private long _idleAt;

    /// <summary>The clock rules time their "for", release and hold with (ms); the tests move it by hand.</summary>
    internal Func<long> Ticks = () => Environment.TickCount64;

    /// <summary>The phone's latest battery report; the tests give their own instead of the shared one.</summary>
    internal Func<PhoneBatteryReport?> PhoneReport = () => ChargeGuard.LastReport;

    /// <summary>Ids of the rules whose condition holds right now (the phone keeps a rule's page only while it is listed).</summary>
    public IReadOnlyList<string> Active() => _active;

    /// <summary>Unix ms until which rules are paused (from the phone or the settings), or null.</summary>
    public long? PausedUntil() => Interlocked.Read(ref _pausedUntil) is var t && t > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ? t : null;

    /// <summary>Pauses all rules for a while (0 resumes). Rules that hold end now and fire again after the pause.</summary>
    public void Pause(int minutes)
    {
        Interlocked.Exchange(ref _pausedUntil, minutes <= 0 ? 0 : DateTimeOffset.UtcNow.AddMinutes(Math.Min(minutes, 24 * 60)).ToUnixTimeMilliseconds());
        if (minutes <= 0) log.LogInformation("rules resumed");
        else log.LogInformation("rules paused for {Min} min", minutes);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(3000, ct); // let the monitors take their first readings
        while (!ct.IsCancellationRequested)
        {
            try { Evaluate(); }
            catch (Exception ex) { log.LogWarning("rules: {Msg}", ex.Message); }
            await Task.Delay(1000, ct);
        }
    }

    internal void Evaluate() // internal: the tests drive it directly
    {
        var all = config.Get().Rules;
        foreach (var r in all)
            if (r.LoadProblem is { } problem && _reported.Add(problem)) log.LogWarning("rules: {Problem}; the rule is turned off", problem);
        var rules = all.Where(r => r.Enabled).ToList();
        var keys = rules.ToDictionary(r => JsonSerializer.Serialize(r), r => r);
        var paused = PausedUntil() is not null;
        NewFrontPass(!paused && rules.Any(r => r.Uses("title-in-front") || r.Uses("url-in-front")));

        foreach (var (key, st) in _states.Where(kv => paused || !keys.ContainsKey(kv.Key)).ToList())
        {
            if (st.Active && st.Rule.WhileActive)
            {
                Undo(st);
                // the edit or the pause took the effect back, not the condition: the new version (or the rule after the
                // pause) may bring it back at once instead of waiting out the rest time
                _fired.Remove(st.Rule.Id);
            }
            _states.Remove(key);
        }
        if (paused)
        {
            _active = [];
            // the engine watches nothing while it is paused: a turn that ends during the pause must
            // not look like an edge when the rules come back — the row then stands finished, a first
            // sight, and first sights never fire
            _turns.Clear();
            return;
        }

        var now = Ticks();
        ObserveTurns();
        var clock = DateTime.Now;
        var active = new List<string>();
        foreach (var (key, rule) in keys)
        {
            if (!_states.TryGetValue(key, out var st)) _states[key] = st = new RuleState(rule) { Cursor = discord?.LatestRuleEventId ?? 0, TurnSeq = _turnSeq };
            if (st.TracksDiscord && discord is not null)
            {
                st.Events = discord.RuleEventsAfter(st.Cursor);
                if (st.Events.Length > 0) st.Cursor = st.Events[^1].Id;
            }
            IReadOnlyList<(string Key, string Detail)>? subjects = null;
            var allowed = Allowed(rule, clock);
            if (!allowed) st.Latched.Clear();
            var sustainSec = SustainSec(rule);
            // holds is the state-only result: an event rides in on pulse and fires
            // without waiting out a sustain, while the state beside it keeps its
            // own — so an event and a simultaneous rise fire just once.
            var (_, detail, holds, pulse) = allowed ? Eval(rule, st, "", out subjects) : (false, "", false, PulseKind.None);
            if (holds) { st.FalseSince = 0; if (st.TrueSince == 0) st.TrueSince = now; }
            else { st.TrueSince = 0; if (st.FalseSince == 0) st.FalseSince = now; }

            // An event (Discord or a turn's end) acts the pass it happens; a state waits out its
            // sustain. A discarded event must never fall through to the state path with member names in detail.
            var sustained = pulse == PulseKind.None && holds && now - st.TrueSince >= sustainSec * 1000L;
            var cooled = !_fired.TryGetValue(rule.Id, out var last) || now - last >= rule.CooldownMin * 60_000L;

            // A state can end and rise again while an overlapping Discord window is still open.
            var wasActive = st.Active;
            if (now >= st.DiscordUntil) st.DiscordUntil = 0;
            if (!holds && st.StateActive && now - st.FalseSince >= ReleaseMs(rule))
            {
                st.StateActive = false;
                st.Subjects.Clear();
            }

            // a Discord pulse is an event only if the monitor still owns it; a turn's
            // end was observed this pass and needs nothing more
            var fromDiscord = pulse == PulseKind.Discord && cooled && discord?.IsCurrentRuleEvent(st.Cursor) == true;
            var fromEdge = pulse == PulseKind.TurnEnd && cooled;  // a turn's end: its own kind of event
            if (fromDiscord || fromEdge || (sustained && !st.StateActive && cooled))
            {
                var refresh = fromDiscord && st.DiscordUntil != 0 && (!holds || st.StateActive)
                    && subjects?.Any(s => !st.Subjects.Contains(s.Key)) != true;
                if (fromDiscord) st.DiscordUntil = now + (rule.HoldSec > 0 ? rule.HoldSec : 30) * 1000L;
                // a turn's end is its own event and has no state of its own to
                // keep the rule alive with: the edge itself starts the active
                // lifetime, so a "while active" effect is released when it ends
                if (holds || fromEdge) st.StateActive = true;
                foreach (var s in subjects ?? []) st.Subjects.Add(s.Key);
                _fired[rule.Id] = now;
                if (fromDiscord) log.LogInformation("rule {Id} fired", rule.Id);
                else log.LogInformation("rule {Id} fired ({Detail})", rule.Id, detail);
                // A panel may have missed or dismissed the last request. It coalesces holds by rule ID.
                Do(rule, detail, st, refresh);
            }
            else if (sustained && st.StateActive && cooled && subjects?.Where(s => !st.Subjects.Contains(s.Key)).ToList() is { Count: > 0 } fresh)
            {
                // Overlapping calendar windows can introduce new subjects while the rule stays active.
                _fired[rule.Id] = now;
                foreach (var s in fresh) st.Subjects.Add(s.Key);
                var again = string.Join(" · ", fresh.Select(s => s.Detail));
                log.LogInformation("rule {Id} fired again ({Detail})", rule.Id, again);
                Do(rule, again, st);
            }
            if (wasActive && !st.Active)
            {
                log.LogInformation("rule {Id} ended", rule.Id);
                if (rule.WhileActive) Undo(st);
            }
            if (st.Active) active.Add(rule.Id);
        }
        _active = [.. active];
    }

    /// <summary>
    /// How long the condition has to stay off before the rule ends: the rule's hold, but at least the usual
    /// <see cref="ReleaseSec"/> (a time window ends on the minute unless the rule holds it longer).
    /// </summary>
    internal static long ReleaseMs(RuleConfig rule) => Math.Max(rule.When == "time" ? 0 : ReleaseSec * 1000L, rule.HoldSec * 1000L);

    /// <summary>
    /// Whether a condition holds, and what to say about it: a trigger as <see cref="Check"/> reads it, a group of all or
    /// any of its conditions, then turned around by "not". Every condition of a group is read on every pass, so a release
    /// value keeps track of its value even while another condition decides the group.
    /// </summary>
    /// <summary>The kinds of events a condition can carry, so the caller knows which path the
    /// pulse rode in on: a Discord member event needs the monitor's validity check; a turn's
    /// end was observed this pass and needs nothing more.</summary>
    private enum PulseKind { None, Discord, TurnEnd }

    private (bool Holds, string Detail, bool WithoutEvents, PulseKind Pulse) Eval(RuleCondition c, RuleState st, string path, out IReadOnlyList<(string Key, string Detail)>? subjects)
    {
        var pulse = PulseKind.None;
        bool withoutEvents;
        bool holds;
        string detail;
        if (c.IsGroup)
        {
            var parts = new List<(bool Holds, string Detail, IReadOnlyList<(string Key, string Detail)>? Subjects)>();
            withoutEvents = c.When == "all";
            var i = 0;
            foreach (var child in c.Conditions ?? [])
            {
                var (h, d, state, childPulse) = Eval(child, st, $"{path}/{i++}", out var s);
                withoutEvents = c.When == "all" ? withoutEvents && state : withoutEvents || state;
                // a turn's end is real on its own; a Discord pulse still has to pass the monitor's
                // validity check, so when both ride one pass the end wins — an invalidated member
                // event must neither fire nor swallow the end beside it
                if (childPulse == PulseKind.TurnEnd || (childPulse == PulseKind.Discord && pulse == PulseKind.None))
                    pulse = childPulse;
                parts.Add((h, d, s));
            }
            holds = c.When == "all" ? parts.Count > 0 && parts.All(p => p.Holds) : parts.Any(p => p.Holds);
            withoutEvents &= parts.Count > 0;
            if (pulse != PulseKind.None && !holds) pulse = PulseKind.None;
            var on = parts.Where(p => p.Holds).ToList();
            detail = string.Join(" · ", on.Select(p => p.Detail).Where(d => d.Length > 0));
            var all = on.SelectMany(p => p.Subjects ?? []).ToList();
            subjects = all.Count > 0 ? all : null;
        }
        else if (c.When is "discord-joined" or "discord-left")
        {
            withoutEvents = false;
            var names = (c.Match ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var matches = st.Events.Where(e => e.Kind == c.When && (string.IsNullOrWhiteSpace(c.Match) ||
                names.Any(n => n.All(char.IsAsciiDigit) ? e.MemberId == n : e.Name.Contains(n, StringComparison.OrdinalIgnoreCase)))).ToList();
            holds = matches.Count > 0;
            pulse = holds ? PulseKind.Discord : PulseKind.None;
            detail = string.Join(", ", matches.Select(e => e.Name));
            subjects = null;
        }
        else if (c.When == "session-ended")
        {
            // a turn's end is an event like a Discord one: it acts the pass it happens,
            // waiting out no sustain (the edge holds this pass only). The pulse rides on
            // holds, the way the group's own gating keeps a rise from firing an event.
            (holds, detail) = Check(c, st, false, out subjects);
            withoutEvents = false;
            if (holds) pulse = PulseKind.TurnEnd;
        }
        else
        {
            (holds, detail) = Check(c, st, st.Latched.Contains(path), out subjects);
            withoutEvents = holds;
            if (c.ReleaseArg is not null && holds) st.Latched.Add(path); else st.Latched.Remove(path);
        }
        // "not": there is nothing to tell about a thing that is not happening
        if (c.Not) { withoutEvents = !withoutEvents; holds = !holds; detail = ""; subjects = null; pulse = PulseKind.None; }
        if (!holds) { detail = ""; subjects = null; }
        return (holds, detail, withoutEvents, pulse);
    }

    /// <summary>The rule's extra conditions: only on some days, only at some hours.</summary>
    public static bool Allowed(RuleConfig r, DateTime now) =>
        OnDay(r.Days, now.DayOfWeek) && (string.IsNullOrWhiteSpace(r.During) || InWindow(r.During, now.TimeOfDay));

    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];
    private static readonly string[] WeekOrder = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    /// <summary>"mon,tue,wed" (empty = every day).</summary>
    public static bool OnDay(string? days, DayOfWeek day) =>
        string.IsNullOrWhiteSpace(days) || days.Split(',', StringSplitOptions.TrimEntries).Contains(DayNames[(int)day], StringComparer.OrdinalIgnoreCase);

    /// <summary>Cleans a day list: known day names in week order; null means every day.</summary>
    public static string? NormalizeDays(string? days)
    {
        if (string.IsNullOrWhiteSpace(days)) return null;
        var set = days.ToLowerInvariant().Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (set.Remove("weekdays")) set.UnionWith(["mon", "tue", "wed", "thu", "fri"]);
        if (set.Remove("weekends")) set.UnionWith(["sat", "sun"]);
        var list = WeekOrder.Where(set.Contains).ToList();
        return list.Count is 0 or 7 ? null : string.Join(',', list);
    }

    /// <summary>Runs a rule's action once, regardless of its condition (the Test button in the settings).</summary>
    public void Test(RuleConfig rule)
    {
        // A preview has no owner or release timer for a temporary push.
        if (rule.Then == "push" && rule.WhileActive && rule.HasDiscordEvent()) return;
        Do(rule, "test");
    }

    private void Do(RuleConfig r, string detail, RuleState? state = null, bool refreshing = false)
    {
        switch (r.Then)
        {
            case "goto" when !string.IsNullOrWhiteSpace(r.Page):
                push.Emit("goto", JsonSerializer.SerializeToElement(new
                {
                    // Test has no RuleState, so there is no matching release for a held page.
                    page = r.Page, rule = r.Id, hold = state is not null && r.WhileActive, name = r.Name.Length > 0 ? r.Name : null,
                    detail = r.HasDiscordEvent() ? "" : detail, priority = r.Priority, countdown = r.CountdownSec,
                }));
                break;
            case "notify":
                var title = r.Name.Length > 0 ? r.Name : "PhoneBox";
                var text = string.IsNullOrWhiteSpace(r.Text)
                    ? (r.HasDiscordEvent() ? "Discord" : detail)
                    : r.Text.Replace("{detail}", detail);
                push.Emit("notify", JsonSerializer.SerializeToElement(new { title, text, level = r.Level ?? "info", wake = r.Level is "warn" or "error", sound = r.Sound ? true : (bool?)null }));
                break;
            case "push" when !string.IsNullOrWhiteSpace(r.Key) && PushStore.ValidKey(r.Key):
                var value = (r.PushValue ?? "true").Replace("{detail}", detail);
                if (state is { TracksDiscord: true } && r.WhileActive)
                    state.HeldPush = push.SetTransient(r.Key, PushStore.ParseValue(value)) ?? state.HeldPush;
                else push.Set(r.Key, PushStore.ParseValue(value), null);
                break;
            case "shortcut" when !string.IsNullOrWhiteSpace(r.Shortcut):
                var cfgNow = config.Get();
                if (r.WhileActive && cfgNow.Shortcuts.FirstOrDefault(s => s.Id == r.Shortcut) is { } target
                    && (target.Toggle || target.Cmd == "builtin:mute"))
                {
                    if (refreshing) break;
                    if (state is { TracksDiscord: true }) state.HeldShortcut = target;
                    if (Shortcuts.State(target, push, audio) == true) break;
                }
                if (Shortcuts.Run(cfgNow, r.Shortcut, log, push, audio) is { } error)
                {
                    if (state is not null) state.HeldShortcut = null;
                    log.LogWarning("rule {Id}: {Error}", r.Id, error);
                }
                break;
            case "night":
                // no event: the phone shows the night screen while the rule is in its active list and goes back when
                // it leaves it (the list empties on a pause too, so the screen returns then as well)
                break;
        }
    }

    private void Undo(RuleState st)
    {
        var r = st.Rule;
        if (r.Then == "goto") push.Emit("back", JsonSerializer.SerializeToElement(new { rule = r.Id }));
        else if (r.Then == "push" && !string.IsNullOrWhiteSpace(r.Key))
        {
            if (!st.TracksDiscord) push.Remove(r.Key);
            else if (st.HeldPush is { } written) push.Remove(r.Key, written);
            st.HeldPush = null;
        }
        else if (r.Then == "shortcut")
        {
            // one settings snapshot for the lookup and the run: a save in between must not run another shortcut
            var cfgNow = config.Get();
            if (cfgNow.Shortcuts.FirstOrDefault(s => s.Id == r.Shortcut) is not { } sc
                || (st.TracksDiscord && !ReferenceEquals(st.HeldShortcut, sc))
                || !(sc.Toggle || sc.Cmd == "builtin:mute") || Shortcuts.State(sc, push, audio) == false) return;
            // another "while active" rule still holds the same toggle on (Do skipped it because it was on already):
            // only the last one to end switches it off
            if (_states.Values.Any(o => !ReferenceEquals(o.Rule, r) && o.Active && o.Rule.WhileActive
                    && o.Rule.Then == "shortcut" && o.Rule.Shortcut == r.Shortcut)) return;
            if (Shortcuts.Run(cfgNow, sc.Id, log, push, audio) is { } error) // a toggle switches back off
                log.LogWarning("rule {Id}: could not switch {Shortcut} back off: {Error}", r.Id, sc.Id, error);
        }
    }

    /// <summary>
    /// How long the condition must hold before the rule acts: the rule's own seconds, or for the CPU's load and
    /// temperature 15 s, so a CPU hovering around the limit or a one-second boost spike does not fire, end and fire again.
    /// A turn's edge waits for nothing — but its own: the edge holds on this pass only (the row stands
    /// finished on the next one), so a wait would swallow every end for good. The edge bypasses the
    /// wait the way a Discord event does, while the conditions beside it keep theirs.
    /// </summary>
    internal static int SustainSec(RuleConfig rule) =>
        rule.ForSec > 0 ? rule.ForSec : rule.Uses("cpu-above") || rule.Uses("cpu-temp-above") ? CpuSustainSec : 0;

    // "a session's turn ended" holds on the turn's edge, not while a row stands in the state:
    // per session id, the state seen on the last pass — so only a session that *was* busy and then
    // reached a terminal state is an end, and once per state, so a flicker (a missed read answered by
    // the next pass, the same failed row again) does not fire the rule twice for one turn.
    private sealed record TurnSeen(string Status);
    private readonly Dictionary<string, TurnSeen> _turns = new(StringComparer.Ordinal);

    /// <summary>For tests: forget every session, as a fresh start does.</summary>
    internal void ForgetSessionTurns() => _turns.Clear();

    /// <summary>
    /// One turn's end, as every session-ended condition of the pass sees it: a row that was busy on the
    /// last pass and stands in a terminal state now. The observation is engine-wide and happens once a
    /// pass — a rule that only wants "completed" still leaves the edge for the rule next to it that wants
    /// "failed", and two conditions of one rule do not consume each other's edges either.
    /// </summary>
    private sealed record TurnEnd(string SessionId, long Seq, string Status, string Detail);

    /// <summary>The ends observed on this pass, for the session-ended conditions to read; set by <see cref="ObserveTurns"/>.</summary>
    private IReadOnlyList<TurnEnd> _turnEnds = [];
    private long _turnSeq;

    /// <summary>Watches the session rows once a pass, before any condition reads them.</summary>
    private void ObserveTurns()
    {
        var rows = sessions.Snapshot();
        var ends = new List<TurnEnd>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in rows)
        {
            seen.Add(s.Id);
            var status = s.Status?.Trim().ToLowerInvariant();
            _turns.TryGetValue(s.Id, out var was);
            _turns[s.Id] = new TurnSeen(status ?? "");
            // the edge only: a session that was busy and now reached a terminal state. A first
            // sighting (the pass after a start or after the rule was added or edited — the state
            // entry is new) has no watched beginning, and an already-finished chat must not run
            // the shortcut just because the rule arrived.
            if (was is null || was.Status != "busy" || status is not ("completed" or "stopped" or "failed")) continue;
            // The detail is the session's display name only — the name the row shows with
            // chat-title sharing off — never a chat title, whatever the title switches say.
            // A WorkBuddy row's Name/Project can be the chat's own title (sharing on), so its
            // display name is UntitledName alone; a blank one says nothing. Another tool's
            // display name is what session-waiting already says for its rows: the Project.
            if (DisplayName(s) is not { Length: > 0 } name || name.All(char.IsWhiteSpace)) continue;
            ends.Add(new TurnEnd(s.Id, ++_turnSeq, status, $"{name} {status}"));
        }
        // a session whose row is gone has ended for good: forget it, so a later chat reusing the
        // id tells its own first transition again
        foreach (var gone in _turns.Keys.Where(id => !seen.Contains(id)).ToList()) _turns.Remove(gone);
        _turnEnds = ends;
        static string? DisplayName(AgentSession s) => s.Tool == "workbuddy" ? s.UntitledName : s.Project;
    }

    /// <summary>
    /// The rule's share of the pass's turn ends: the ends whose state the Match lists — an empty
    /// Match means failed, the state worth reacting to. "busy" and "unknown" are not ends: a busy
    /// row is a turn running, and an unknown one says nothing, so a Match naming them never holds.
    /// The observation itself happened once for the whole engine this pass (<see cref="ObserveTurns"/>),
    /// so a rule that wants fewer states leaves the other ends for the conditions beside it.
    /// A rule added or edited mid-flight starts from the sequence it was seeded with
    /// (<see cref="RuleState.TurnSeq"/>): ends observed before the rule existed are
    /// not its events — its first sight is a first sight.
    /// </summary>
    private (bool Holds, string Detail) SessionEnded(RuleState st, string[] names, out IReadOnlyList<(string Key, string Detail)>? subjects)
    {
        subjects = null;
        var wanted = names.Length == 0 ? ["failed"]
            : names.Select(n => n.ToLowerInvariant()).Where(n => n is "completed" or "stopped" or "failed").ToArray();
        if (wanted.Length == 0) return (false, "");
        var ends = _turnEnds.Where(e => e.Seq > st.TurnSeq && wanted.Contains(e.Status)).ToList();
        if (ends.Count == 0) return (false, "");
        // the subject carries the turn, not just the session: while the rule is still active
        // (within its release window), a second turn of the same session is a new event and
        // acts again — the old key (the session id alone) let one turn swallow the next
        subjects = ends.Select(e => ($"{e.SessionId}#{e.Seq}", e.Detail)).ToList();
        return (true, string.Join(" · ", ends.Select(e => e.Detail)));
    }

    /// <summary>"A calendar event starts in N minutes": 10 by default, 1 to 120.</summary>
    internal static int CalendarSoonMinutes(double? value) => (int)Math.Clamp(Math.Round(value ?? 10), 1, 120);

    /// <summary>The CPU temperature (from the hardware sensors) at or above the limit, 85 °C by default.</summary>
    internal static (bool Holds, string Detail) CpuTempAbove(double? temp, double? limit) =>
        temp >= (limit ?? 85) ? (true, $"CPU {temp:0} °C") : (false, "");

    /// <summary>How long a phone battery report counts: the panel sends one every 30 s while it runs.</summary>
    internal const long PhoneReportFreshMs = 180_000;

    /// <summary>
    /// The phone's battery temperature (the panel's battery report) at or above the limit, 40 °C by default. Only a recent
    /// report counts: a phone that went away must not stay "hot" on its last reading.
    /// </summary>
    internal static (bool Holds, string Detail) PhoneBatteryTempAbove(PhoneBatteryReport? report, double? limit, long nowMs) =>
        report?.Temp is { } temp && nowMs - report.At < PhoneReportFreshMs && temp >= (limit ?? 40)
            ? (true, $"Phone battery {temp:0} °C") : (false, "");

    /// <summary>
    /// The phone's battery level (the panel's battery report) at or below the limit (20 % by default) while the phone is not
    /// charging, like the device battery condition. Only a recent report counts, so a phone that went away does not stay "low".
    /// </summary>
    internal static (bool Holds, string Detail) PhoneBatteryBelow(PhoneBatteryReport? report, double? limit, long nowMs) =>
        report is not null && nowMs - report.At < PhoneReportFreshMs && !report.Plugged && report.Level <= (limit ?? 20)
            ? (true, $"Phone battery {report.Level}%") : (false, "");

    /// <summary>The phone's battery level at or above the limit (80 % by default), charging or not; a recent report only.</summary>
    internal static (bool Holds, string Detail) PhoneBatteryAbove(PhoneBatteryReport? report, double? limit, long nowMs) =>
        report is not null && nowMs - report.At < PhoneReportFreshMs && report.Level >= (limit ?? 80)
            ? (true, $"Phone battery {report.Level}%") : (false, "");

    /// <summary>The name the computer's own battery carries in a <c>battery-low</c> detail.</summary>
    internal const string PcBatteryName = "This computer";

    /// <summary>
    /// A device battery, or the computer's own battery, at or below the limit (20 % by default) while not charging
    /// (#1885): devices keep their old behaviour and come first, so a reading they already supply (the laptop's own
    /// battery on Linux) is the one named. The computer's battery counts when the rule names no device ("any") or
    /// names the computer itself ("computer", "pc" or "laptop"); a rule written for a mouse or headset does not start
    /// firing for the computer. Only an explicit "charging" reading holds the computer's battery back, like a device
    /// whose charging state is unknown; no reading at all never holds.
    /// </summary>
    internal static (bool Holds, string Detail) BatteryLow(IReadOnlyList<DeviceBattery> devices, string[] names, double? limit, PcBatteryReading? pc)
    {
        var lim = limit ?? 20;
        var b = devices.FirstOrDefault(d => d.Level <= lim && d.Charging != true
            && (names.Length == 0 || names.Any(n => d.Name.Contains(n, StringComparison.OrdinalIgnoreCase))));
        if (b is not null) return (true, $"{b.Name} {b.Level}%");
        var pcNamed = names.Length == 0
            || names.Any(n => n.Equals(PcBatteryName, StringComparison.OrdinalIgnoreCase)
                || n.Equals("computer", StringComparison.OrdinalIgnoreCase)
                || n.Equals("pc", StringComparison.OrdinalIgnoreCase)
                || n.Equals("laptop", StringComparison.OrdinalIgnoreCase));
        return pc is not null && pcNamed && pc.Percent <= lim && pc.Status != "charging"
            ? (true, $"{PcBatteryName} {pc.Percent}%") : (false, "");
    }

    /// <summary>A condition's names ("claude|codex"): what it watches, empty for everything.</summary>
    internal static string[] RuleNames(string? match) =>
        (match ?? "").Trim().Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Whether a quota condition with these names watches the quota card with this id and name: no names watch every
    /// card, a name watches each card whose id or name holds it. The one rule for the quota conditions here and for
    /// what may ask for a quota at all (AgentConfig.ReadsClaudeQuota), so the two cannot drift apart.
    /// </summary>
    internal static bool QuotaNamesMatch(string[] names, string id, string name) =>
        names.Length == 0 || names.Any(n => id.Contains(n, StringComparison.OrdinalIgnoreCase) || name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <param name="latched">A push comparison with a release value crossed its threshold on the last pass and still holds
    /// until the value comes back over the release value.</param>
    /// <param name="subjects">For conditions that can move from one thing to another while they hold (the calendar's next
    /// events), the things that hold it now, each with its own detail; null for the rest.</param>
    private (bool Holds, string Detail) Check(RuleCondition r, RuleState st, bool latched, out IReadOnlyList<(string Key, string Detail)>? subjects)
    {
        subjects = null;
        var match = r.Match?.Trim() ?? "";
        var names = RuleNames(match);
        switch (r.When)
        {
            case "session-waiting":
            case "session-busy":
            {
                var status = r.When == "session-waiting" ? "waiting" : "busy";
                var s = sessions.Snapshot().FirstOrDefault(s => s.Status == status && (names.Length == 0
                    || names.Any(n => s.Project.Contains(n, StringComparison.OrdinalIgnoreCase) || s.Tool.Equals(n, StringComparison.OrdinalIgnoreCase))));
                return s is null ? (false, "") : (true, status == "waiting" ? $"{s.Project}: {s.WaitingFor ?? "needs you"}" : $"{s.Project} is working");
            }
            case "session-ended":
                return SessionEnded(st, names, out subjects);
            case "media-playing":
            {
                var m = media.Snapshot();
                var ok = m is { Playing: true } && (names.Length == 0 || names.Any(n => m.App.Contains(n, StringComparison.OrdinalIgnoreCase)));
                return ok ? (true, string.IsNullOrEmpty(m!.Artist) ? m.Title : $"{m.Title} · {m.Artist}") : (false, "");
            }
            // like a window's title below: what matched stays out of the detail, which goes to the phone and into the log
            case "media-title":
            {
                var m = MediaProbe is not null ? MediaProbe() : media.Snapshot();
                return (m is { Playing: true } && names.Any(n => (m.Title ?? "").Contains(n, StringComparison.OrdinalIgnoreCase)
                    || (m.Artist ?? "").Contains(n, StringComparison.OrdinalIgnoreCase)), "");
            }
            case "process-running":
            {
                var procs = Processes();
                var hit = names.Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n)
                    .FirstOrDefault(n => procs.Contains(n) || procs.Any(p => p.Length >= 15 && n.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
                return hit is null ? (false, "") : (true, hit);
            }
            case "app-in-front":
            {
                var front = FrontApp();
                var hit = front is not null && names.Any(n => front.Contains(n, StringComparison.OrdinalIgnoreCase));
                return hit ? (true, front!) : (false, "");
            }
            // the title and the address stay out of the detail: it goes to the phone and into the log
            case "title-in-front":
                return (FrontTitle() is { } title && names.Any(n => title.Contains(n, StringComparison.OrdinalIgnoreCase)), "");
            case "url-in-front":
                return (FrontUrl() is { } url && names.Any(n => SiteAddress.Matches(url, n)), "");
            case "mic-in-use":
            case "camera-in-use":
            {
                var p = privacy.Snapshot();
                var apps = (r.When == "mic-in-use" ? p?.MicApps : p?.CameraApps) ?? [];
                var hit = apps.FirstOrDefault(a => names.Length == 0 || names.Any(n => a.Contains(n, StringComparison.OrdinalIgnoreCase)));
                return hit is null ? (false, "") : (true, hit);
            }
            case "obs-live":
            {
                var o = obs.Snapshot();
                return obs.Live ? (true, o.Streaming ? "OBS is streaming" : "OBS is recording") : (false, "");
            }
            case "calendar-event":
            {
                var ev = calendar.Current(names);
                return ev is null ? (false, "") : (true, ev.Title);
            }
            case "calendar-soon":
            {
                var next = calendar.StartingSoon(names, CalendarSoonMinutes(r.Value));
                if (next.Count == 0) return (false, "");
                // the feed tells apart same-titled events at the same time from two calendars, even with the same name;
                // the start, a recurring event's occurrences
                subjects = next.Select(e => ($"{e.Source}|{e.Start}|{e.Title}", e.Title)).ToList();
                return (true, string.Join(" · ", next.Select(e => e.Title)));
            }
            case "cpu-temp-above":
                return CpuTempAbove(system.Snapshot()?.CpuTemp, r.Value);
            case "phone-battery-temp-above":
                return PhoneBatteryTempAbove(PhoneReport(), r.Value, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            case "phone-battery-below":
                return PhoneBatteryBelow(PhoneReport(), r.Value, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            case "phone-battery-above":
                return PhoneBatteryAbove(PhoneReport(), r.Value, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            case "cpu-above":
            {
                var cpu = system.Snapshot()?.Cpu;
                return cpu >= (r.Value ?? 85) ? (true, $"CPU {cpu:0}%") : (false, "");
            }
            case "idle":
            {
                var minutes = r.Value ?? 5;
                return IdleSeconds() >= minutes * 60 ? (true, $"away for {minutes:0} min") : (false, "");
            }
            case "time":
                return InWindow(match, DateTime.Now.TimeOfDay) ? (true, match) : (false, "");
            case "quota-above":
            {
                var limit = r.Value ?? 80;
                foreach (var q in quotas.Snapshot())
                {
                    if (!QuotaNamesMatch(names, q.Id, q.Name)) continue;
                    var hit = q.Limits.Where(l => l.Percent >= limit).OrderByDescending(l => l.Percent).FirstOrDefault();
                    if (hit is not null) return (true, $"{q.Name} {hit.Label} {hit.Percent:0}%");
                }
                return (false, "");
            }
            case "quota-below":
            {
                // what is left of the window, not what is used: "20% or less left" is above 80% used
                var limit = r.Value ?? 20;
                foreach (var q in quotas.Snapshot())
                {
                    if (!QuotaNamesMatch(names, q.Id, q.Name)) continue;
                    var hit = q.Limits.Where(l => 100 - l.Percent <= limit).OrderByDescending(l => l.Percent).FirstOrDefault();
                    if (hit is not null) return (true, $"{q.Name} {hit.Label} {Math.Max(0, 100 - hit.Percent):0}% left");
                }
                return (false, "");
            }
            case "quota-error":
            {
                // a key that was refused, a provider that answered with an error, an account without a key: the card says so
                foreach (var q in quotas.Snapshot())
                {
                    if (string.IsNullOrWhiteSpace(q.Error)) continue;
                    if (!QuotaNamesMatch(names, q.Id, q.Name)) continue;
                    return (true, $"{q.Name}: {q.Error}");
                }
                return (false, "");
            }
            case "quota-stale":
            {
                // a reading older than N minutes, for a provider an enabled page still shows: a provider that was switched
                // off on purpose is not polled, so its old reading is not stale. An error keeps the old UpdatedAt (a failed
                // refresh), which is exactly the reading that stopped refreshing: it counts here as well as in quota-error.
                var minutes = r.Value ?? 60;
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var cfg = config.Get();
                foreach (var q in quotas.Snapshot())
                {
                    if (!QuotaNamesMatch(names, q.Id, q.Name)) continue;
                    if (q.UpdatedAt is not { } updated) continue; // never read: no age yet
                    if (!cfg.ShowsQuota(q.Id)) continue;
                    if (now - updated < minutes * 60_000L) continue;
                    return (true, $"{q.Name}: no update for {Age(now - updated)}");
                }
                return (false, "");
            }
            case "review-requested":
            {
                var matching = (github.Snapshot()?.ReviewRequests ?? [])
                    .Where(p => !p.Draft && (names.Length == 0 || names.Any(n => p.Repo.Contains(n, StringComparison.OrdinalIgnoreCase))))
                    .ToList();
                return matching.Count == 0 ? (false, "") : (true, matching.Count > 1 ? $"{matching.Count} reviews waiting" : $"{matching[0].Repo}#{matching[0].Number}");
            }
            case "ci-failed":
            {
                var pr = (github.Snapshot()?.MyPrs ?? []).FirstOrDefault(p => p.Ci?.ToUpperInvariant() is "FAILURE" or "ERROR"
                    && (names.Length == 0 || names.Any(n => p.Repo.Contains(n, StringComparison.OrdinalIgnoreCase))));
                return pr is null ? (false, "") : (true, $"CI failed: {pr.Repo}#{pr.Number}");
            }
            case "battery-low":
                // the computer's own battery (the pcbattery reading) alongside the devices; see BatteryLow
                return BatteryLow(batteries.Snapshot(), names, r.Value, system.Snapshot()?.Battery);
            case "ping-high":
            {
                var p = ping.Snapshot();
                var limit = r.Value ?? 150;
                if (p is null) return (false, "");
                if (p.Ms is null || p.LossPct >= 50) return (true, $"{p.Host} unreachable");
                return p.Ms >= limit ? (true, $"{p.Host} {p.Ms:0} ms") : (false, "");
            }
            case "trello-due":
            {
                // not done and due before the end of today, overdue ones included; names are part of a board's name. The
                // number only: the detail is logged and can be pushed, and a card's title stays out of both
                var due = trello?.Due(names) ?? [];
                return due.Count == 0 ? (false, "") : (true, due.Count > 1 ? $"{due.Count} Trello cards due" : "1 Trello card due");
            }
            case "mail-unread":
            {
                // the number only: never a sender or a subject
                var (unread, accounts) = mail?.Unread(names) ?? (0, []);
                return unread == 0 ? (false, "") : (true, accounts.Count == 1 ? $"{accounts[0]}: {unread} unread" : $"{unread} unread");
            }
            case "website-down":
            {
                // the name only: the address stays on this computer
                var down = websites?.FirstDown(names);
                return down is null ? (false, "") : (true, $"{down.Name} is down");
            }
            case "always":
                return (true, "");
            case "push":
            {
                if (r.Op == "stale")
                    return match.Length == 0 ? (false, "")
                        : Stale(match, push.Get(match), r.Arg, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), StartedAtMs);
                if (match.Length == 0 || !push.Snapshot().TryGetValue(match, out var item)) return (false, "");
                var d = item.Data;
                if (!string.IsNullOrEmpty(r.Op) && r.Op != "on")
                    return Hysteresis(d, r.Op, r.Arg, r.ReleaseArg, latched) ? (true, Text(d)) : (false, "");
                // {"value": "off", "sub": …} is judged by its value, as Compare and a toggle shortcut's state read it
                var v = d.ValueKind == JsonValueKind.Object && d.TryGetProperty("value", out var inner) ? inner : d;
                var truthy = v.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.Number => v.GetDouble() != 0,
                    // any case, like a toggle shortcut's state: "OFF" (MQTT), "False" (PowerShell's $false)
                    JsonValueKind.String => v.GetString() is { Length: > 0 } t && t.ToLowerInvariant() is not ("0" or "false" or "off" or "no"),
                    JsonValueKind.Object or JsonValueKind.Array => true,
                    _ => false,
                };
                return truthy ? (true, d.ValueKind == JsonValueKind.String ? d.GetString()! : d.ToString()) : (false, "");
            }
        }
        return (false, "");
    }

    private static string Text(JsonElement d) => d.ValueKind == JsonValueKind.String ? d.GetString()! : d.ToString();

    /// <summary>When the agent started (unix ms); the tests move it back to skip the start-up grace.</summary>
    internal long StartedAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// "Has not been updated for N seconds": holds when the value is older than that, or when it is not there at all
    /// (never pushed, deleted, or expired by its ttl). The time counts from the agent's start at the earliest, so a
    /// value kept from before a restart, or one whose sender has not had the chance to post yet, is not stale at once.
    /// </summary>
    internal static (bool Holds, string Detail) Stale(string key, PushItem? item, string? arg, long nowMs, long startedAtMs)
    {
        // a Match that cannot be a push key (a typo, a pasted URL with a token) never holds, so it never reaches the
        // log or the notification text through {detail}
        if (!PushStore.ValidKey(key)) return (false, "");
        if (!double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec)
            || !double.IsFinite(sec) || sec <= 0)
            return (false, "");
        var since = Math.Max(item?.At ?? 0, startedAtMs);
        if (nowMs - since < sec * 1000) return (false, "");
        return (true, item is null ? $"{key}: no value" : $"{key}: no update for {Age(nowMs - item.At)}");
    }

    private static string Age(long ms) => ms switch
    {
        < 120_000 => $"{Math.Max(0, ms / 1000)} s",
        < 2 * 3_600_000 => $"{ms / 60_000} min",
        < 2 * 86_400_000L => $"{ms / 3_600_000} h",
        _ => $"{ms / 86_400_000L} days",
    };

    /// <summary>Compares a pushed value: above / at least / below / at most a number, or equals / differs from a text (case-insensitive).</summary>
    public static bool Compare(JsonElement d, string op, string? arg)
    {
        var text = d.ValueKind == JsonValueKind.Object && d.TryGetProperty("value", out var inner) ? inner : d;
        double? num = text.ValueKind == JsonValueKind.Number ? text.GetDouble()
            : text.ValueKind == JsonValueKind.String && double.TryParse(text.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        var argNum = double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a) ? a : (double?)null;
        var str = text.ValueKind == JsonValueKind.String ? text.GetString() ?? "" : text.ToString();
        return op switch
        {
            ">" => num is not null && argNum is not null && num > argNum,
            ">=" => num is not null && argNum is not null && num >= argNum,
            "<" => num is not null && argNum is not null && num < argNum,
            "<=" => num is not null && argNum is not null && num <= argNum,
            "=" => num is not null && argNum is not null ? num == argNum : string.Equals(str, arg ?? "", StringComparison.OrdinalIgnoreCase),
            "!=" => num is not null && argNum is not null ? num != argNum : !string.Equals(str, arg ?? "", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>
    /// A comparison with a release value: holds when the value crosses <paramref name="arg"/>, and once it did
    /// (<paramref name="wasOn"/>), until it crosses back over <paramref name="releaseArg"/> (above 35, released below 32:
    /// it still holds at 32). Without a release value, or for = and !=, it is <see cref="Compare"/>.
    /// </summary>
    public static bool Hysteresis(JsonElement d, string op, string? arg, string? releaseArg, bool wasOn)
    {
        if (Compare(d, op, arg)) return true;
        if (!wasOn || string.IsNullOrWhiteSpace(releaseArg)) return false;
        var held = op switch { ">" or ">=" => ">=", "<" or "<=" => "<=", _ => null };
        return held is not null && Compare(d, held, releaseArg);
    }

    /// <summary>"22:00-07:00" (may wrap past midnight) or a single "08:30" (that minute).</summary>
    public static bool InWindow(string window, TimeSpan now)
    {
        var parts = window.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length > 2 || !Clock(parts[0], out var from)) return false;
        var to = from + TimeSpan.FromMinutes(1);
        if (parts.Length == 2 && !Clock(parts[1], out to)) return false;
        return from <= to ? now >= from && now < to : now >= from || now < to;
    }

    /// <summary>A time of day; "24:00" is the end of the day (TimeSpan.TryParse rejects it).</summary>
    private static bool Clock(string text, out TimeSpan time)
    {
        if (text is "24:00" or "24:00:00") { time = TimeSpan.FromDays(1); return true; }
        return TimeSpan.TryParse(text, out time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    private HashSet<string> Processes()
    {
        if (_procs is not null && Environment.TickCount64 - _procsAt < 3000) return _procs;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p) { try { set.Add(p.ProcessName); } catch { } }
        _procsAt = Environment.TickCount64;
        return _procs = set;
    }

    private double IdleSeconds()
    {
        if (Environment.TickCount64 - _idleAt < 5000) return _idle;
        _idleAt = Environment.TickCount64;
        return _idle = Idle.Seconds();
    }

    /// <summary>For tests: a fake front-app reader instead of the OS probes.</summary>
    internal Func<string?>? FrontProbe;

    private string? _front;
    private long _frontAt;

    /// <summary>The name of the app that owns the foreground window, or null when it cannot be told.</summary>
    private string? FrontApp()
    {
        if (FrontProbe is not null) return FrontProbe();
        if (_frontAt != 0 && Environment.TickCount64 - _frontAt < 1500) return _front;
        // timed from the end of the probe: osascript or xdotool can take up to 2 s, and every app-in-front rule in
        // the same pass must reuse that answer instead of starting its own probe
        _front = FrontAppOs();
        _frontAt = Environment.TickCount64;
        return _front;
    }

    /// <summary>For tests: a fake window title and browser address instead of the OS probes.</summary>
    internal Func<string?>? TitleProbe, UrlProbe;

    /// <summary>For tests: what plays, instead of the computer's media session.</summary>
    internal Func<MediaSnapshot?>? MediaProbe;

    /// <summary>
    /// A new pass looks at the window in front afresh; while no rule asks for its title or address, neither is kept.
    /// </summary>
    private void NewFrontPass(bool asked)
    {
#if WINDOWS
        _sample = null;
        if (!asked) _browser.Forget();
#else
        if (!asked) (_title, _titleAt) = (null, 0);
#endif
    }

#if WINDOWS
    private readonly FrontBrowser _browser = new();
    // one look at the window per pass, so a title and an address in the same rule are of the same window
    private (FrontWindow.Owner? Front, string Title)? _sample;
    private string? _url;
    private bool _urlRead;

    private (FrontWindow.Owner? Front, string Title) Sample()
    {
        if (_sample is { } known) return known;
        var front = FrontWindow.Current();
        (_url, _urlRead) = (null, false);
        _sample = (front, front is null ? "" : FrontWindow.Title(front.Window));
        return _sample.Value;
    }

    /// <summary>The title of the window in front, or null when it cannot be told.</summary>
    private string? FrontTitle() => TitleProbe is not null ? TitleProbe() : Sample() is { Front: not null } s ? s.Title : null;

    /// <summary>The address in the browser in front, or null.</summary>
    private string? FrontUrl()
    {
        if (UrlProbe is not null) return UrlProbe();
        var (front, title) = Sample();
        if (!_urlRead) (_url, _urlRead) = (_browser.Address(front, title), true);
        return _url;
    }

    private static string? FrontAppOs() => FrontWindow.Current()?.Process;
#else
    /// <summary>KDE Plasma under Wayland: KWin reports the window in front. Made on an ask; while this isn't (yet) such a
    /// session it is looked for again every 30 s, since an agent started at login can see the session only later.</summary>
    private KWinFrontWindow? _kwin;
    private long _kwinLookedAt = long.MinValue / 2;

    private KWinFrontWindow? KWin()
    {
        if (_kwin is null && Environment.TickCount64 - _kwinLookedAt >= 30_000)
        {
            _kwinLookedAt = Environment.TickCount64;
            _kwin = KWinFrontWindow.TryCreate();
        }
        return _kwin;
    }

    private string? _title;
    private long _titleAt;

    /// <summary>The title of the window in front, or null when it cannot be told.</summary>
    private string? FrontTitle()
    {
        if (TitleProbe is not null) return TitleProbe();
        if (_titleAt != 0 && Environment.TickCount64 - _titleAt < 1500) return _title;
        _title = FrontTitleOs();
        _titleAt = Environment.TickCount64;
        return _title;
    }

    /// <summary>The address in the browser in front: Windows only.</summary>
    private string? FrontUrl() => UrlProbe?.Invoke();

    private static string? FrontTitleOs()
    {
        // the same ways as the app in front, but not under Wayland: KWin's script leaves titles alone
        if (OperatingSystem.IsMacOS())
            return Sh.Run("osascript", "-e", "tell application \"System Events\" to get name of front window of (first process whose frontmost is true)")?.Trim();
        return Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is null ? Sh.Run("xdotool", "getactivewindow", "getwindowname")?.Trim() : null;
    }

    private string? FrontAppOs()
    {
        // macOS: System Events, same Accessibility permission as sending keys. Linux: xdotool on X11; under Wayland
        // KDE Plasma's KWin tells (a script loaded only while a rule asks); other Wayland desktops have no
        // desktop-wide frontmost-app query, so the rule simply stays off.
        if (OperatingSystem.IsMacOS())
            return Sh.Run("osascript", "-e", "tell application \"System Events\" to get name of first process whose frontmost is true")?.Trim() is { Length: > 0 } app ? app : null;
        if (Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is null)
            return Sh.Run("xdotool", "getactivewindow", "getwindowclassname")?.Trim() is { Length: > 0 } cls ? cls : null;
        return KWin()?.Current() is { Length: > 0 } front ? front : null;
    }

    public override void Dispose()
    {
        _kwin?.Dispose(); // unloads the KWin script when the agent stops
        base.Dispose();
    }
#endif
}
