using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// An issue's task list as the phone gets it: its number, its title and its tasks. <paramref name="Id"/> only tells the
/// lists apart (issue 7 of two repositories); it names no repository. <paramref name="Done"/> and <paramref name="Total"/>
/// count every task, also the ones past <see cref="GitHubTaskLists.MaxTasks"/>.
/// </summary>
public sealed record GitHubTaskList(string Id, int Number, string Title, int Done, int Total, IReadOnlyList<TaskLine> Tasks)
{
    /// <summary>GitHub's own id of the issue, to read and change this one again. It stays on this computer.</summary>
    [JsonIgnore] public string Node { get; init; } = "";
}

/// <summary>
/// What one Task board gets. <paramref name="State"/>: ok, setup (no repository chosen), loading, noGh (gh is not on this
/// computer), signedOut, refused or failed (no usable answer; the last lists stay). <paramref name="Unreadable"/>: how
/// many of its repositories GitHub did not show. <paramref name="Updating"/>: the panel was refreshed and the answer to
/// that is still to come, so the phone asks again soon.
/// </summary>
public sealed record GitHubTaskBoard(string State, IReadOnlyList<GitHubTaskList> Lists, int Unreadable = 0, long? Updated = null, bool Updating = false);

/// <summary>
/// What came of a tick. <paramref name="Result"/>: ok, off (this widget may not tick), changed (the task is no longer in
/// the issue, or the issue is closed or lost its label), twice (its line is there more than once), noGh, signedOut,
/// refused or failed. Only ok changes the issue. <paramref name="Board"/>: what the widget shows now.
/// </summary>
public sealed record GitHubTick(string Result, GitHubTaskBoard Board);

/// <summary>
/// The task lists of the open issues with a label, for the Task board widgets whose source is GitHub: read with
/// <c>gh</c>, as the GitHub widget does, so no token is read or kept. It asks only while such a widget with a repository
/// is on an enabled page, every <see cref="PollEvery"/> (the GitHub widget's own pace), with one query for all the
/// repositories (a second one past <see cref="MaxSources"/>). It writes only when a task is
/// ticked on the phone in a widget whose own switch, off by default, allows it. Everything stays in memory and nothing of it is logged; a phone request only reads the
/// last answer.
/// </summary>
public sealed class GitHubTaskLists(ConfigStore config, ILogger<GitHubTaskLists> log) : BackgroundService
{
    internal const string Source = "github";
    internal const string DefaultLabel = "phonebox";
    internal const int MaxRepos = 8;    // in one widget
    internal const int MaxSources = 40; // in one query; more go in the next one
    internal const int MaxIssues = 20;  // of one repository
    internal const int MaxTasks = 100;  // of one issue
    internal static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(3);

    /// <summary>The open issues of a repository that carry a label. Lower case: GitHub tells neither apart by case.</summary>
    internal sealed record IssueSource(string Repo, string Label);

    /// <summary><paramref name="Lists"/>: what each source answered, null for a repository GitHub did not show.</summary>
    private sealed record Published(string State, IReadOnlyDictionary<IssueSource, IReadOnlyList<GitHubTaskList>?> Lists, long? Updated);

    private static readonly Published Nothing = new("loading", new Dictionary<IssueSource, IReadOnlyList<GitHubTaskList>?>(), null);

    private volatile Published _published = Nothing;
    private HashSet<IssueSource> _asked = [];
    private DateTimeOffset _nextPoll = DateTimeOffset.MinValue;
    private long _wake = -1;     // the refresh the last question was asked after
    private long _answered = -1; // and the one its answer is from

    /// <summary>Test seams: the gh process, the count of panel refreshes and the clock.</summary>
    internal Func<string[], CancellationToken, Task<GhRun>> Gh { get; init; } = GitHubCli.RunAsync;
    internal Func<string[], string, CancellationToken, Task<GhRun>> GhInput { get; init; } = GitHubCli.RunAsync;
    internal Func<long> Refreshes { get; init; } = () => Wake.Count;
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    // ---------------------------------------------------------------- what the widgets ask for

    internal static bool IsGitHub(WidgetConfig w) => w.Type == TrelloMonitor.WidgetType && w.Str("source") == Source;

    /// <summary>The sources of one Task board, in the order of its settings; none while its source is not GitHub.</summary>
    internal static IReadOnlyList<IssueSource> SourcesOf(WidgetConfig w)
    {
        if (!IsGitHub(w) || w.Opt("repos") is not { ValueKind: JsonValueKind.Array } repos) return [];
        var label = (w.Str("label") ?? "").Trim().ToLowerInvariant();
        if (label.Length == 0) label = DefaultLabel;
        return repos.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String)
            .Select(r => GitHubStars.Normalize(r.GetString())).OfType<string>()
            .Select(r => new IssueSource(r.ToLowerInvariant(), label)).Distinct().Take(MaxRepos).ToList();
    }

    private static List<IssueSource> Wanted(AgentConfig c) =>
        c.Widgets(enabledPagesOnly: true).SelectMany(SourcesOf).Distinct().ToList();

    /// <summary>The last answer for the Task board this phone names as "page/widget"; never asks GitHub.</summary>
    public GitHubTaskBoard Board(string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, TrelloMonitor.WidgetType) is not { } w || SourcesOf(w) is not { Count: > 0 } sources)
            return new("setup", []);
        // before the answer is read: an answer that comes in between is asked for once more, never missed
        var updating = Interlocked.Read(ref _answered) != Refreshes();
        return Board(sources, _published) with { Updating = updating };
    }

    private static GitHubTaskBoard Board(IReadOnlyList<IssueSource> sources, Published p)
    {
        if (p.State is "noGh" or "signedOut" or "refused") return new(p.State, []);
        var known = sources.Where(p.Lists.ContainsKey).ToList();
        if (known.Count == 0) return new(p.State == "failed" ? "failed" : "loading", []);
        var unreadable = known.Count(s => p.Lists[s] is null);
        if (unreadable == sources.Count) return new("refused", []);
        return new(p.State, known.SelectMany(s => p.Lists[s] ?? []).ToList(), unreadable, p.Updated);
    }

    // ---------------------------------------------------------------- ticking a task

    private const string ReadIssue = "query($id:ID!){node(id:$id){...on Issue{id number title body state viewerCanUpdate labels(first:100){nodes{name}}}}}";
    private const string WriteIssue = "mutation($id:ID!,$body:String!){updateIssue(input:{id:$id,body:$body}){issue{id number title body}}}";

    private readonly SemaphoreSlim _gate = new(1, 1); // one gh question at a time, so an answer is never older than the one before it

    /// <summary>
    /// Ticks or unticks a task of the board this phone names, if that widget's own switch is on. The phone names the issue
    /// and the task by the ids it was given. The issue is read again first; only the character in that task's box changes,
    /// and nothing is written unless its line is in the text exactly once.
    /// </summary>
    public async Task<GitHubTick> SetDone(string? deviceId, string? widget, string? list, string? task, bool done)
    {
        var result = "off";
        IReadOnlyList<IssueSource>? Allowed() => PanelWidgets.Find(config.Get(), deviceId, widget, TrelloMonitor.WidgetType) is { } w && w.Bool("tick") == true
            && SourcesOf(w) is { Count: > 0 } s ? s : null;
        if (Allowed() is not null)
        {
            // not the request's token: a phone that hangs up must not stop gh in the middle of a write
            await _gate.WaitAsync();
            // asked again: the switch may have been turned off while a reading held the gate
            try { if (Allowed() is { } sources) result = await SetDone(sources, list, task, done); }
            catch (Win32Exception) { result = "noGh"; }
            catch (Exception) { result = "failed"; }
            finally { _gate.Release(); }
            log.LogInformation("github task ticked from the phone: {Result}", result); // never the repository, the issue or the task
        }
        return new(result, Board(deviceId, widget));
    }

    private async Task<string> SetDone(IReadOnlyList<IssueSource> sources, string? list, string? task, bool done)
    {
        // only what this board shows can be ticked
        var lists = _published.Lists;
        var (source, shown) = sources.SelectMany(s => (lists.GetValueOrDefault(s) ?? []).Select(l => (s, l))).FirstOrDefault(x => x.l.Id == list);
        if (shown is null || shown.Node.Length == 0 || shown.Tasks.All(t => t.Id != task)) return "changed";

        var (problem, data) = await Ask(ReadIssue, new { id = shown.Node });
        if (problem != null) return problem;
        if (Object(data, "node") is not { } issue || Text(issue, "body") is not { } body) return "refused";
        var labelled = Object(issue, "labels") is { } labels && labels.TryGetProperty("nodes", out var names) && names.ValueKind == JsonValueKind.Array
            && names.EnumerateArray().Any(n => string.Equals(Text(n, "name"), source.Label, StringComparison.OrdinalIgnoreCase));
        if (Text(issue, "state") != "OPEN" || !labelled) { Publish(shown.Node, null, source); return "changed"; }

        Publish(shown.Node, issue);
        if (TaskLines.Parse(body).FirstOrDefault(t => TaskId(shown.Node, t) == task) is not { } found) return "changed";
        if (TaskLines.Count(body, found) != 1) return "twice";
        if (found.Done == done) return "ok"; // ticked on GitHub in the meantime
        if (!(issue.TryGetProperty("viewerCanUpdate", out var can) && can.ValueKind == JsonValueKind.True)) return "refused";

        (problem, data) = await Ask(WriteIssue, new { id = shown.Node, body = TaskLines.SetDone(body, found, done) });
        if (problem != null) return problem;
        if (Object(data, "updateIssue") is not { } update || Object(update, "issue") is not { } written) return "refused";
        Publish(shown.Node, written);
        return "ok";
    }

    /// <summary>Asks GitHub with the query and its values on gh's standard input: an issue's text can be longer than a command line.</summary>
    private async Task<(string? Problem, JsonElement Data)> Ask(string query, object variables)
    {
        var run = await GhInput(["api", "graphql", "--hostname", GitHubHosts.DefaultHost, "--input", "-"], JsonSerializer.Serialize(new { query, variables }), CancellationToken.None);
        if (run.ExitCode == 0 && Data(run.Output) is { } data) return (null, data);
        return (IsSignedOut(run) ? "signedOut" : IsForbidden(run) || Refusals.Any(r => run.Output.Contains(r, StringComparison.Ordinal)) ? "refused" : "failed", default);
    }

    private static readonly string[] Refusals = ["\"NOT_FOUND\"", "\"FORBIDDEN\"", "\"INSUFFICIENT_SCOPES\""];

    /// <summary>Puts an issue just read in the place of its last reading; without one, takes it off <paramref name="only"/>'s lists.</summary>
    private void Publish(string node, JsonElement? issue, IssueSource? only = null) => _published = _published with
    {
        Lists = _published.Lists.ToDictionary(s => s.Key, s => s.Value is null || (only != null && s.Key != only) ? s.Value
            : (IReadOnlyList<GitHubTaskList>)[.. s.Value.Where(l => l.Node != node || issue != null).Select(l => l.Node == node ? ToList(s.Key.Repo, issue!.Value) : l)]),
    };

    // ---------------------------------------------------------------- polling

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Tick(ct);
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One turn of the loop: asks when a reading is due, a repository or label was added, or the panel is refreshed.</summary>
    internal async Task Tick(CancellationToken ct)
    {
        var sources = Wanted(config.Get());
        if (sources.Count == 0)
        {
            _published = Nothing;
            _asked = [];
            _nextPoll = DateTimeOffset.MinValue;
            return;
        }
        var wake = Refreshes();
        if (Time.GetUtcNow() < _nextPoll && wake == _wake && sources.All(_asked.Contains)) return;
        _wake = wake;
        _asked = [.. sources];
        var next = new Published("ok", new Dictionary<IssueSource, IReadOnlyList<GitHubTaskList>?>(), null);
        // not while a tick is being written: a list read before it and published after it would show the task as it was
        try { await _gate.WaitAsync(ct); } catch (OperationCanceledException) { return; }
        try
        {
            foreach (var part in sources.Chunk(MaxSources))
            {
                var read = Read(await Gh(Arguments(part), ct), part, Time.GetUtcNow().ToUnixTimeMilliseconds());
                next = read.State == "ok" ? read with { Lists = next.Lists.Concat(read.Lists).ToDictionary() } : read;
                if (next.State != "ok") break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Win32Exception) { next = Nothing with { State = "noGh" }; } // no such program
        catch (Exception) { next = Nothing with { State = "failed" }; }
        finally
        {
            // no answer this time: the last lists stay, and the widget says so. Any other trouble takes them off the phone
            _published = next.State == "failed" ? _published with { State = "failed" } : next;
            _gate.Release();
        }
        _nextPoll = Time.GetUtcNow() + PollEvery;
        Interlocked.Exchange(ref _answered, wake);
        if (next.State != "ok") log.LogDebug("github task lists: {State}", next.State); // never a repository, a title or a task
    }

    /// <summary>One query for these sources. The names and labels go as variables, never as part of the query.</summary>
    internal static string[] Arguments(IReadOnlyList<IssueSource> sources)
    {
        var query = new StringBuilder("query(");
        for (var i = 0; i < sources.Count; i++) query.Append($"$o{i}:String!,$n{i}:String!,$l{i}:String!,");
        query.Length--;
        query.Append("){");
        for (var i = 0; i < sources.Count; i++)
            query.Append($"r{i}:repository(owner:$o{i},name:$n{i}){{issues(first:{MaxIssues},states:OPEN,labels:[$l{i}],")
                .Append("orderBy:{field:CREATED_AT,direction:DESC}){nodes{id number title body}}}");
        var args = new List<string> { "api", "graphql", "--hostname", GitHubHosts.DefaultHost, "-f", "query=" + query.Append('}') };
        for (var i = 0; i < sources.Count; i++)
        {
            var slash = sources[i].Repo.IndexOf('/');
            // -f, not -F: a value that starts with @ is text here, not a file to read
            args.AddRange(["-f", $"o{i}={sources[i].Repo[..slash]}", "-f", $"n{i}={sources[i].Repo[(slash + 1)..]}", "-f", $"l{i}={sources[i].Label}"]);
        }
        return [.. args];
    }

    private static Published Read(GhRun run, IReadOnlyList<IssueSource> sources, long now)
    {
        // gh exits with 1 also when only one of the repositories could not be read: the others are in its output then
        if (IsSignedOut(run)) return Nothing with { State = "signedOut" };
        if (Data(run.Output) is not { } data) return Nothing with { State = IsForbidden(run) ? "refused" : "failed" };
        var lists = new Dictionary<IssueSource, IReadOnlyList<GitHubTaskList>?>();
        for (var i = 0; i < sources.Count; i++)
            lists[sources[i]] = data.TryGetProperty("r" + i, out var repo) && repo.ValueKind == JsonValueKind.Object
                && repo.TryGetProperty("issues", out var issues) && issues.ValueKind == JsonValueKind.Object
                && issues.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array
                ? nodes.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.Object).Select(n => ToList(sources[i].Repo, n)).ToList() : null;
        // nothing at all, for another reason than a repository GitHub does not show: no answer rather than a refusal
        if (lists.Values.All(l => l is null) && !run.Output.Contains("\"NOT_FOUND\"", StringComparison.Ordinal)
            && !run.Output.Contains("\"FORBIDDEN\"", StringComparison.Ordinal)) return Nothing with { State = "failed" };
        return new("ok", lists, now);
    }

    /// <summary>gh exits with 4 when it has no sign-in; a sign-in GitHub no longer accepts is an HTTP 401.</summary>
    private static bool IsSignedOut(GhRun run) => run.ExitCode == 4 || run.Error.Contains("(HTTP 401)", StringComparison.Ordinal);

    private static bool IsForbidden(GhRun run) => run.Error.Contains("(HTTP 403)", StringComparison.Ordinal)
        && !run.Error.Contains("rate limit", StringComparison.OrdinalIgnoreCase);

    private static JsonElement? Data(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Object ? data.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static GitHubTaskList ToList(string repo, JsonElement issue)
    {
        var number = issue.TryGetProperty("number", out var n) && n.TryGetInt32(out var value) ? value : 0;
        var node = Text(issue, "id") ?? "";
        var tasks = TaskLines.Parse(Text(issue, "body"));
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{repo}#{number}")))[..16];
        return new(id, number, TrelloMonitor.Clean(Text(issue, "title")) ?? "…", tasks.Count(t => t.Done), tasks.Count,
            tasks.Take(MaxTasks).Select(t => new TaskLine(TaskId(node, t), t.Text, t.Done)).ToList()) { Node = node };
    }

    /// <summary>The same for a task's line whether it is ticked or not, and another one once its text changes.</summary>
    private static string TaskId(string node, FoundTask task) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(node + "\n" + task.Line)))[..16];

    private static JsonElement? Object(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
