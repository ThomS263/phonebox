using System.ComponentModel;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class GitHubTaskListsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-tasks-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();
    private readonly ListLogger<GitHubTaskLists> _log = new();
    private readonly List<string[]> _calls = [];
    private long _refreshes;
    private Func<GhRun> _answer = () => new(0, """{"data":{}}""", "");

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-24T12:00:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public GitHubTaskListsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static object Board(string id, string[]? repos, string source = "github", string? label = null) =>
        new { id, type = "trello", x = 0, y = 0, w = 4, h = 4, options = new { source, repos, label } };

    private static string Json(bool pageEnabled, params object[] widgets) => JsonSerializer.Serialize(new
    {
        // the agent keeps one page on, so the widgets' page is the second one
        pages = new[]
        {
            new { id = "home", title = "Home", enabled = true, widgets = Array.Empty<object>() },
            new { id = "p", title = "P", enabled = pageEnabled, widgets },
        },
    });

    private (ConfigStore Store, GitHubTaskLists Lists) Start(string json)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        var store = new ConfigStore(path);
        return (store, new GitHubTaskLists(store, _log) { Time = _clock, Refreshes = () => _refreshes, Gh = (args, _) => { _calls.Add(args); return Task.FromResult(_answer()); }, GhInput = (args, input, _) => Task.FromResult(GitHub(args, input)) });
    }

    private static object Issue(int number, string title, string body) => new { number, title, body };
    private static GhRun Answer(params object?[] repos) => new(repos.Contains(null) ? 1 : 0, JsonSerializer.Serialize(new
    {
        data = repos.Select((r, i) => (Key: "r" + i, r)).ToDictionary(x => x.Key, x => x.r is null ? null : new { issues = new { nodes = x.r } }),
        errors = repos.Contains(null) ? new object[] { new { type = "NOT_FOUND" } } : [],
    }), repos.Contains(null) ? "gh: Could not resolve to a Repository" : "");

    // ---------------------------------------------------------------- when it asks

    [Fact]
    public async Task Gh_is_asked_only_for_a_board_with_the_source_and_a_repository_on_an_enabled_page()
    {
        string[] one = ["o/r"];
        foreach (var json in new[] { Json(true, Board("t", one, "trello")), Json(true, Board("t", [])), Json(true, Board("t", ["not a repo"])), Json(false, Board("t", one)) })
        {
            var (_, lists) = Start(json);
            await lists.Tick(default);
            Assert.Empty(_calls);
        }
        var (_, on) = Start(Json(true, Board("t", one)));
        await on.Tick(default);
        Assert.Single(_calls);
    }

    [Fact]
    public async Task One_query_serves_every_repository_every_three_minutes_and_names_go_as_variables()
    {
        var (_, lists) = Start(Json(true, Board("a", ["o/one", "https://github.com/O/Two"], label: "@Phone \"x\""), Board("b", ["O/ONE"], label: "@phone \"X\"")));
        await lists.Tick(default);
        var args = Assert.Single(_calls);
        Assert.Equal(["api", "graphql", "--hostname", "github.com"], args[..4]);
        Assert.DoesNotContain("-F", args); // -F would read a file named by a label that starts with @
        Assert.Contains("n1=two", args);
        Assert.Contains("l0=@phone \"x\"", args);
        Assert.DoesNotContain(args, a => a.StartsWith("n2=")); // the same repository and label, once
        var query = args.Single(a => a.StartsWith("query="));
        Assert.DoesNotContain("two", query);
        Assert.DoesNotContain("phone", query);
        Assert.DoesNotContain("mutation", query);

        _clock.Now += TimeSpan.FromSeconds(179);
        await lists.Tick(default);
        Assert.Single(_calls);
        _clock.Now += TimeSpan.FromSeconds(2);
        await lists.Tick(default);
        Assert.Equal(2, _calls.Count);
    }

    [Fact]
    public async Task Sources_past_one_query_go_in_a_second_one()
    {
        _answer = () => Answer([.. Enumerable.Repeat<object?>(new[] { Issue(1, "T", "- [ ] a") }, 40)]);
        var (_, lists) = Start(Json(true, [.. Enumerable.Range(0, 6).Select(b => Board("b" + b, [.. Enumerable.Range(0, 8).Select(r => $"o/r{b}-{r}")]))]));
        await lists.Tick(default);
        Assert.Equal(2, _calls.Count);
        Assert.Contains("n7=r5-7", _calls[1]);
        Assert.Equal(("ok", 8), (lists.Board(null, "p/b5").State, lists.Board(null, "p/b5").Lists.Count));
    }

    [Fact]
    public async Task A_refresh_asks_at_once_and_the_phone_is_told_until_the_answer_is_there()
    {
        _answer = () => Answer((object)new[] { Issue(1, "Old", "- [ ] a") });
        var (_, lists) = Start(Json(true, Board("t", ["o/r"])));
        await lists.Tick(default);
        Assert.False(lists.Board(null, "p/t").Updating);
        _refreshes++;
        Assert.True(lists.Board(null, "p/t").Updating);
        _answer = () => Answer((object)new[] { Issue(1, "New", "- [ ] a") });
        await lists.Tick(default);
        var board = lists.Board(null, "p/t");
        Assert.Equal((false, "New"), (board.Updating, Assert.Single(board.Lists).Title));
    }

    // ---------------------------------------------------------------- what the phone gets

    [Fact]
    public async Task The_phone_gets_numbers_titles_and_tasks_only_and_the_log_nothing()
    {
        _answer = () => Answer((object)new[] { Issue(7, "Secret **plan**", "Private words\n- [x] One\n- [ ] Two\nhttps://example.com/hidden") });
        var (store, lists) = Start(Json(true, Board("t", ["acme/hush"])));
        await lists.Tick(default);
        var board = lists.Board(null, "p/t");
        Assert.Equal("ok", board.State);
        var list = Assert.Single(board.Lists);
        Assert.Equal((7, 1, 2), (list.Number, list.Done, list.Total));
        Assert.Equal([("One", true), ("Two", false)], list.Tasks.Select(t => (t.Text, t.Done)));
        var sent = JsonSerializer.Serialize(board) + JsonSerializer.Serialize(store.Get().ToPublic());
        foreach (var secret in new[] { "acme", "hush", "Private words", "example.com" }) Assert.DoesNotContain(secret, sent);
        Assert.DoesNotContain(_log.Lines, l => l.Contains("acme") || l.Contains("Secret") || l.Contains("One"));
    }

    [Fact]
    public async Task Each_board_gets_its_own_repositories_and_an_unknown_one_none()
    {
        _answer = () => Answer(new[] { Issue(1, "First", "- [ ] a") }, new[] { Issue(1, "Second", "- [ ] b") });
        var (_, lists) = Start(Json(true, Board("a", ["o/one"]), Board("b", ["o/two"])));
        Assert.Equal("loading", lists.Board(null, "p/a").State);
        await lists.Tick(default);
        var (a, b) = (Assert.Single(lists.Board(null, "p/a").Lists), Assert.Single(lists.Board(null, "p/b").Lists));
        Assert.Equal(("First", "Second"), (a.Title, b.Title));
        Assert.NotEqual(a.Id, b.Id); // both are issue 1
        Assert.Equal("setup", lists.Board(null, "p/nope").State);
        Assert.Equal("setup", lists.Board(null, null).State);
    }

    [Fact]
    public async Task Many_tasks_are_capped_but_all_counted()
    {
        _answer = () => Answer((object)new[] { Issue(1, "Long", string.Join('\n', Enumerable.Range(0, 130).Select(i => $"- [x] {i}"))) });
        var (_, lists) = Start(Json(true, Board("t", ["o/r"])));
        await lists.Tick(default);
        var list = Assert.Single(lists.Board(null, "p/t").Lists);
        Assert.Equal((100, 130, 130), (list.Tasks.Count, list.Done, list.Total));
    }

    // ---------------------------------------------------------------- when it goes wrong

    [Theory]
    [InlineData(4, "", "To get started with GitHub CLI, please run:  gh auth login", "signedOut")]
    [InlineData(1, """{"message":"Bad credentials"}""", "gh: Bad credentials (HTTP 401)", "signedOut")]
    [InlineData(1, """{"message":"Forbidden"}""", "gh: Forbidden (HTTP 403)", "refused")]
    [InlineData(1, """{"message":"x"}""", "gh: API rate limit exceeded (HTTP 403)", "failed")]
    [InlineData(1, """{"data":{"r0":null},"errors":[{"type":"NOT_FOUND"}]}""", "gh: Could not resolve", "refused")]
    [InlineData(1, """{"data":{"r0":null},"errors":[{"type":"FORBIDDEN"}]}""", "gh: SAML", "refused")]
    [InlineData(1, "", "error connecting to api.github.com", "failed")]
    [InlineData(0, "not json", "", "failed")]
    public async Task A_problem_is_named(int exit, string output, string error, string state)
    {
        _answer = () => new(exit, output, error);
        var (_, lists) = Start(Json(true, Board("t", ["o/r"])));
        await lists.Tick(default);
        Assert.Equal(state, lists.Board(null, "p/t").State);
    }

    [Fact]
    public async Task A_missing_gh_is_named()
    {
        _answer = () => throw new Win32Exception(2);
        var (_, lists) = Start(Json(true, Board("t", ["o/r"])));
        await lists.Tick(default);
        Assert.Equal("noGh", lists.Board(null, "p/t").State);
    }

    [Fact]
    public async Task A_repository_that_is_not_shown_does_not_hide_the_others()
    {
        _answer = () => Answer(new[] { Issue(1, "Kept", "- [ ] a") }, null);
        var (_, lists) = Start(Json(true, Board("t", ["o/one", "o/two"])));
        await lists.Tick(default);
        var board = lists.Board(null, "p/t");
        Assert.Equal(("ok", 1, 1), (board.State, board.Lists.Count, board.Unreadable));
    }

    [Fact]
    public async Task No_answer_keeps_the_last_lists_and_a_sign_out_takes_them_away()
    {
        _answer = () => Answer(new object?[] { new[] { Issue(1, "Kept", "- [ ] a") } });
        var (_, lists) = Start(Json(true, Board("t", ["o/r"])));
        await lists.Tick(default);
        _answer = () => new(1, "", "error connecting to api.github.com");
        _clock.Now += GitHubTaskLists.PollEvery;
        await lists.Tick(default);
        Assert.Equal(("failed", 1), (lists.Board(null, "p/t").State, lists.Board(null, "p/t").Lists.Count));
        _answer = () => new(4, "", "");
        _clock.Now += GitHubTaskLists.PollEvery;
        await lists.Tick(default);
        Assert.Equal(("signedOut", 0), (lists.Board(null, "p/t").State, lists.Board(null, "p/t").Lists.Count));
    }

    [Fact]
    public void A_GitHub_board_does_not_start_Trello()
    {
        Assert.False(TrelloMonitor.Wanted(Start(Json(true, Board("t", ["o/r"]))).Store.Get()));
        foreach (var source in new[] { "trello", "", "unknown" }) // the panel draws a source it doesn't know as Trello
            Assert.True(TrelloMonitor.Wanted(Start(Json(true, Board("t", null, source))).Store.Get()));
    }

    [Fact]
    public void The_phone_may_read_and_tick_the_lists_over_Wi_Fi()
    {
        Assert.True(Lan.AllowedOverLan("/api/task-lists"));
        Assert.True(Lan.AllowedOverLan("/api/task-lists/tick"));
    }

    // ---------------------------------------------------------------- ticking a task

    private string _body = "", _state = "OPEN", _label = "phonebox";
    private bool _mayEdit = true;
    private GhRun? _readFails, _writeFails;
    private readonly List<string> _written = [];

    /// <summary>GitHub with one issue: answers the reading before a tick and takes the new text.</summary>
    private GhRun GitHub(string[] args, string input)
    {
        Assert.Equal(["api", "graphql", "--hostname", "github.com", "--input", "-"], args); // no text in the command line
        var asked = JsonDocument.Parse(input).RootElement;
        Assert.Equal("NODE", asked.GetProperty("variables").GetProperty("id").GetString());
        if (!asked.GetProperty("query").GetString()!.StartsWith("mutation"))
            return _readFails ?? new(0, JsonSerializer.Serialize(new { data = new { node = new { id = "NODE", number = 7, title = "T", body = _body, state = _state, viewerCanUpdate = _mayEdit, labels = new { nodes = new[] { new { name = _label } } } } } }), "");
        if (_writeFails is { } failure) return failure;
        _written.Add(_body = asked.GetProperty("variables").GetProperty("body").GetString()!);
        return new(0, JsonSerializer.Serialize(new { data = new { updateIssue = new { issue = new { id = "NODE", number = 7, title = "T", body = _body } } } }), "");
    }

    /// <summary>A board that shows this text, and the ids of its list and of the task with this text.</summary>
    private async Task<(GitHubTaskLists Lists, string List, string Task)> Shown(string body, string task, bool tick = true)
    {
        _body = body;
        _answer = () => Answer((object)new[] { new { id = "NODE", number = 7, title = "T", body } });
        var (_, lists) = Start(Json(true, new { id = "t", type = "trello", x = 0, y = 0, w = 4, h = 4, options = new { source = "github", repos = new[] { "o/r" }, tick } }));
        await lists.Tick(default);
        var list = Assert.Single(lists.Board(null, "p/t").Lists);
        return (lists, list.Id, list.Tasks.First(t => t.Text == task).Id);
    }

    [Theory]
    [InlineData("Text é\r\n\r\n- [ ] One\r\n- [ ] Two\r\n", "Two", true, "Text é\r\n\r\n- [ ] One\r\n- [x] Two\r\n")]
    [InlineData("- [X] One\n- [x] Two", "One", false, "- [ ] One\n- [x] Two")]
    [InlineData("1. a\n\t- [ ] **b** [ ] c  \n", "b [ ] c", true, "1. a\n\t- [x] **b** [ ] c  \n")]
    [InlineData("- - [ ] a\n  - [ ] b", "a", true, "- - [x] a\n  - [ ] b")]
    [InlineData("- [ ] a\n  - [ ] a", "a", true, "- [x] a\n  - [ ] a")] // not the same line: the second one is indented
    public async Task A_tick_changes_only_that_box(string body, string task, bool done, string expected)
    {
        var (lists, list, id) = await Shown(body, task);
        var tick = await lists.SetDone(null, "p/t", list, id, done);
        Assert.Equal("ok", tick.Result);
        Assert.Equal(expected, Assert.Single(_written));
        // the phone gets the new state at once, under the same id, so it can be undone
        Assert.Equal(done, Assert.Single(tick.Board.Lists).Tasks.First(t => t.Id == id).Done);
        Assert.Equal("ok", (await lists.SetDone(null, "p/t", list, id, !done)).Result);
        Assert.Equal(2, _written.Count);
    }

    [Fact]
    public async Task The_text_as_it_is_now_is_changed_not_the_one_read_before()
    {
        var (lists, list, id) = await Shown("- [ ] One\n- [ ] Two", "Two");
        _body = "New first line\n- [x] One\n- [ ] Two\n- [ ] Three";
        var tick = await lists.SetDone(null, "p/t", list, id, true);
        Assert.Equal("New first line\n- [x] One\n- [x] Two\n- [ ] Three", Assert.Single(_written));
        Assert.Equal((2, 3), (tick.Board.Lists[0].Done, tick.Board.Lists[0].Total));
    }

    [Theory]
    [InlineData("- [ ] One\n- [ ] Two, reworded", "changed")]
    [InlineData("- [ ] One\n```\n- [ ] Two\n```", "changed")]
    [InlineData("- [ ] Two\n- [x] Two", "twice")]
    [InlineData("- [ ] Two\n```\n- [ ] Two\n```", "twice")]
    [InlineData("- [ ] One\n- [x] Two", "ok")] // ticked on GitHub in the meantime
    public async Task Nothing_is_written_unless_the_line_is_there_once_and_not_ticked_yet(string now, string result)
    {
        var (lists, list, id) = await Shown("- [ ] One\n- [ ] Two", "Two");
        _body = now;
        Assert.Equal(result, (await lists.SetDone(null, "p/t", list, id, true)).Result);
        Assert.Empty(_written);
    }

    [Fact]
    public async Task The_switch_is_off_by_default_and_each_widget_has_its_own()
    {
        var (lists, list, id) = await Shown("- [ ] One", "One", tick: false);
        Assert.Equal("off", (await lists.SetDone(null, "p/t", list, id, true)).Result);
        (lists, list, id) = await Shown("- [ ] One", "One");
        Assert.Equal("off", (await lists.SetDone(null, "p/other", list, id, true)).Result);
        Assert.Equal("changed", (await lists.SetDone(null, "p/t", "other", id, true)).Result);
        Assert.Equal("changed", (await lists.SetDone(null, "p/t", list, "other", true)).Result);
        Assert.Empty(_written);
    }

    [Fact]
    public async Task An_issue_that_is_closed_or_lost_its_label_is_not_changed_and_leaves_the_board()
    {
        foreach (var (state, label) in new[] { ("CLOSED", "phonebox"), ("OPEN", "other") })
        {
            var (lists, list, id) = await Shown("- [ ] One", "One");
            (_state, _label) = (state, label);
            var tick = await lists.SetDone(null, "p/t", list, id, true);
            Assert.Equal(("changed", 0), (tick.Result, tick.Board.Lists.Count));
        }
        Assert.Empty(_written);
    }

    [Fact]
    public async Task A_refused_or_failed_tick_is_named_and_the_log_says_nothing_of_the_task()
    {
        var (lists, list, id) = await Shown("- [ ] Secret", "Secret");
        async Task<string> Result() => (await lists.SetDone(null, "p/t", list, id, true)).Result;
        _mayEdit = false;
        Assert.Equal("refused", await Result());
        _mayEdit = true;
        _writeFails = new(1, """{"data":{"updateIssue":null},"errors":[{"type":"FORBIDDEN"}]}""", "gh: no");
        Assert.Equal("refused", await Result());
        _writeFails = new(1, "", "error connecting to api.github.com");
        Assert.Equal("failed", await Result());
        Assert.False(lists.Board(null, "p/t").Lists[0].Tasks[0].Done);
        _readFails = new(4, "", "");
        Assert.Equal("signedOut", await Result());
        Assert.Empty(_written);
        Assert.Contains(_log.Lines, l => l.Contains("refused"));
        Assert.DoesNotContain(_log.Lines, l => l.Contains("Secret") || l.Contains("o/r") || l.Contains("NODE"));
    }

    [Fact]
    public async Task GitHubs_id_of_the_issue_stays_on_the_computer()
    {
        var (lists, _, _) = await Shown("- [ ] One", "One");
        Assert.DoesNotContain("NODE", JsonSerializer.Serialize(lists.Board(null, "p/t")));
    }

    // ---------------------------------------------------------------- which lines are tasks

    [Theory]
    [InlineData("- [ ] a\n* [x] b\n+ [X] c\n1. [ ] d\n2) [x] e", "a|b!|c!|d|e!")]
    [InlineData("- [ ] a\r\n  - [x] nested\r\n    - [ ] deeper\r\n", "a|nested!|deeper")]
    [InlineData("- a\n\t- [ ] with a tab", "with a tab")]
    [InlineData("- []\n- [ ]\n- [ ]no\n-[ ] no\n[ ] no\n- [y] no\n> - [ ] quoted", "")]
    [InlineData("```\n- [ ] code\n```\n- [ ] after", "after")]
    [InlineData("````md\n```\n- [ ] code\n```\n````\n- [ ] after", "after")]
    [InlineData("~~~\n- [ ] code\n```\n- [ ] still\n~~~\n- [ ] after", "after")]
    [InlineData("- [ ] a\n  ```\n  - [ ] code\n  ```\n- [ ] b", "a|b")]
    [InlineData("- [ ] a\n  ```\n  - [ ] never closed\n- [ ] b", "a|b")]
    [InlineData("```not a block```\n- [ ] a", "a")]
    [InlineData("Text\n\n    - [ ] indented code\n\n- [ ] a", "a")]
    [InlineData("- a\n\nText\n\n    - [ ] indented code", "")]
    [InlineData("-      [ ] code in an item\n- [ ] a", "a")]
    [InlineData("<!-- - [ ] hidden -->\n<!--\n- [ ] hidden\n-->\n- [ ] a", "a")]
    [InlineData("<pre>\n- [ ] code\n</pre>\n- [ ] a", "a")]
    [InlineData("-\t\t[ ] code\n-\t[ ] a", "a")]
    [InlineData("- ```\n  - [ ] hidden\n  ```\n- [ ] visible", "visible")]
    [InlineData("- <!--\n  - [ ] hidden\n  -->\n- [ ] visible", "visible")]
    [InlineData("- <!--\n  - [ ] never closed\n- [ ] visible", "visible")]
    [InlineData("- - [ ] a\n  - [x] b", "a|b!")]
    [InlineData("- a\n  - b\n  - [ ] c\n- [ ] d", "c|d")]
    [InlineData("- a\n```\ncode\n```\n    - [ ] indented code", "")]
    [InlineData(null, "")]
    public void Task_lines(string? body, string expected) =>
        Assert.Equal(expected, string.Join('|', TaskLines.Parse(body).Select(t => t.Text + (t.Done ? "!" : ""))));

    [Theory]
    [InlineData("**Bold**, *it*, __b__, _i_ and ~~gone~~", "Bold, it, b, i and gone")]
    [InlineData("Keep snake_case_name and 2 * 3", "Keep snake_case_name and 2 * 3")]
    [InlineData("Run `a_b **c**` and ``x ` y``", "Run a_b **c** and x ` y")]
    [InlineData("See [the *guide*](https://example.com/a_(b)) ![pic](x.png) [ref][1]", "See the guide pic ref")]
    [InlineData("[guide](https://example.com/a_(b_(c))) (see (it))", "guide (see (it))")]
    [InlineData("[![Build](https://example.com/b.svg)](https://example.com/run) is green", "Build is green")]
    [InlineData("[open](https://example.com/a_(b", "[open](https://example.com/a_(b")]
    [InlineData(@"\*not bold\* &amp; <b>tag</b> <!-- no -->", "*not bold* & tag")]
    [InlineData("&lt;img src=x onerror=alert(1)&gt;", "<img src=x onerror=alert(1)>")] // text, which the panel never reads as HTML
    [InlineData("<br>", null)]
    public void Plain_text(string markdown, string? expected) => Assert.Equal(expected, TaskLines.PlainText(markdown));

    [Theory]
    [InlineData("<!--{0}-->\n- [ ] a")]
    [InlineData("<!--\n{0}-->\n- [ ] a")]
    [InlineData("- <pre>{0}</pre>\n- [ ] a")]
    public void The_end_of_a_block_is_found_on_a_very_long_line(string body)
    {
        foreach (var filler in new[] { 'x', ' ' })
            Assert.Equal("a", Assert.Single(TaskLines.Parse(string.Format(body, new string(filler, 5000)))).Text);
    }

    [Fact]
    public void A_long_task_is_cut() => Assert.Equal(200, TaskLines.PlainText(new string('a', 5000))!.Length);
}
