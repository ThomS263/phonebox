using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

[Collection("WorkBuddy names")] // ReadWorkBuddy goes through the static WorkBuddyTitles cache (see WorkBuddyNamesTests)
public sealed class WorkBuddyTitlesTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("phonebox-workbuddy-titles-").FullName;
    private readonly long _now = 1_800_000_000_000;

    public WorkBuddyTitlesTests()
    {
        // the transcript listing is cached for half a minute in a real run; a test writes and reads at once
        SessionMonitor.ForgetWorkBuddyDiscovery();
    }

    /// <summary>Writes the snapshot the way WorkBuddy saves it: one items array under a per-user
    /// uuid folder, each item a chat the sidebar lists. The write time is pinned so the cache's
    /// stamp never depends on the wall clock; the overload takes the pin, because two
    /// same-length titles written inside one clock tick must still read as a change.</summary>
    private void Snapshot(params (string Id, string Title)[] items) => Snapshot(_now, items);

    private void Snapshot(long writtenAt, params (string Id, string Title)[] items)
    {
        var dir = Path.Combine(_home, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df");
        Directory.CreateDirectory(dir);
        var list = items.Select(i => (object)new { id = i.Id, title = i.Title, kind = "task", state = "idle" }).ToList();
        var path = Path.Combine(dir, "sidebar-list-snapshot.json");
        File.WriteAllText(path,
            JsonSerializer.Serialize(new { version = 3, savedAt = 1L, items = list }));
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
    }

    /// <summary>A transcript moved to a fixed time, same shape the fallback tests write.</summary>
    private void Write(string workspace, string sessionId, long writtenAt, params string[] records)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "projects", workspace));
        File.WriteAllText(Path.Combine(dir.FullName, sessionId + ".jsonl"),
            string.Join('\n', records) + "\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(Path.Combine(dir.FullName, sessionId + ".jsonl"),
            DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
    }

    private static string Record(string type, string? cwd, string extra = "") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = type,
            ["sessionId"] = "x",
            ["cwd"] = cwd,
            ["timestamp"] = 1,
        }).TrimEnd('}') + extra + "}";

    [Fact]
    public void ReadsTheChatTitleBySessionId()
    {
        Snapshot(("84731045-a62c-4ad4-8365-009159cf302f", "查看GitHub分支的维护者反馈"));
        Assert.Equal("查看GitHub分支的维护者反馈", WorkBuddyTitles.For("84731045-a62c-4ad4-8365-009159cf302f", _home));
    }

    [Fact]
    public void NullForAnUnlistedChat()
    {
        Snapshot(("aaaaaaaa-1111-2222-3333-444444444444", "别的会话"));
        Assert.Null(WorkBuddyTitles.For("84731045-a62c-4ad4-8365-009159cf302f", _home));
        Assert.Null(WorkBuddyTitles.For(null, _home));
    }

    [Fact]
    public void PicksUpANewTitleWithoutARestart()
    {
        Snapshot(("s1", "第一个标题"));
        Assert.Equal("第一个标题", WorkBuddyTitles.For("s1", _home));
        // re-write whole: the serializer escapes non-ASCII, so a string Replace on the
        // file text would never land. The fresh write moves the stamp: the clock is
        // pinned, and this write is pinned one tick later — two same-length titles
        // inside one tick would be indistinguishable to the stamp.
        Snapshot(_now + 1, ("s1", "改过的标题"));
        Assert.Equal("改过的标题", WorkBuddyTitles.For("s1", _home));
    }

    [Fact]
    public void BrokenSnapshotKeepsTheOldTitles()
    {
        Snapshot(("s1", "好标题"));
        Assert.Equal("好标题", WorkBuddyTitles.For("s1", _home));
        var file = Path.Combine(_home, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df", "sidebar-list-snapshot.json");
        File.WriteAllText(file, "{ not json");
        File.SetLastWriteTimeUtc(file, DateTimeOffset.FromUnixTimeMilliseconds(_now).UtcDateTime);
        // an unreadable snapshot is not a refresh: the old titles stay until a readable write lands
        Assert.Equal("好标题", WorkBuddyTitles.For("s1", _home));
        File.WriteAllText(file, JsonSerializer.Serialize(new { version = 3, items = new[] { new { id = "s1", title = "新标题" } } }));
        Assert.Equal("新标题", WorkBuddyTitles.For("s1", _home));
    }

    [Fact]
    public void TheAiTitleRecordAnswersItsOwnWord()
    {
        using var doc = JsonDocument.Parse("""{"type":"ai-title","aiTitle":"新会话标题","sessionId":"s1"}""");
        Assert.Equal("新会话标题", WorkBuddyTitles.TitleOfRecord(doc.RootElement));
        using var none = JsonDocument.Parse("""{"type":"ai-title"}""");
        Assert.Null(WorkBuddyTitles.TitleOfRecord(none.RootElement));
    }

    /// <summary>A title of spaces is no title: answered as null, so it cannot take the place a
    /// snapshot title or a folder name could still fill.</summary>
    [Fact]
    public void AWhitespaceAiTitleIsNoTitleAtAll()
    {
        using var blanks = JsonDocument.Parse("""{"type":"ai-title","aiTitle":"   ","sessionId":"s1"}""");
        Assert.Null(WorkBuddyTitles.TitleOfRecord(blanks.RootElement));
        using var tab = JsonDocument.Parse("""{"type":"ai-title","aiTitle":"\t\n","sessionId":"s1"}""");
        Assert.Null(WorkBuddyTitles.TitleOfRecord(tab.RootElement));
        using var empty = JsonDocument.Parse("""{"type":"ai-title","aiTitle":"","sessionId":"s1"}""");
        Assert.Null(WorkBuddyTitles.TitleOfRecord(empty.RootElement));
    }

    /// <summary>The end-to-end shape the bug lives in: a chat in a workspace nobody named is shown
    /// by its folder name today. With the snapshot in place the row carries the chat's title.</summary>
    [Fact]
    public void AChatInAnUnnamedWorkspaceIsNamedByItsSnapshotTitle()
    {
        const string id = "84731045-a62c-4ad4-8365-009159cf302f";
        Snapshot((id, "查看GitHub分支的维护者反馈"));
        // a transcript mid-turn, written a minute ago: busy, and in need of a name
        Write("d-work-2026-12-07-05-54-51", id, _now - 60_000,
            Record("message", "D:/work/2026-12-07-05-54-51"));
        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: true));
        Assert.Equal("查看GitHub分支的维护者反馈", row.Name);
        Assert.Equal("busy", row.Status);
    }

    /// <summary>The ai-title record in the tail names the chat even without the snapshot: the
    /// transcript is the fresher source, and a chat titled moments ago is covered before the
    /// snapshot's save cadence catches up.</summary>
    [Fact]
    public void AChatIsNamedByTheTailAiTitleWithoutASnapshot()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0001";
        Write("d-work-2026-12-07-06-00-00", id, _now - 60_000,
            Record("message", "D:/work/2026-12-07-06-00-00"),
            """{"type":"ai-title","aiTitle":"尾部标题生效","timestamp":1}""");
        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: true));
        Assert.Equal("尾部标题生效", row.Name);
    }

    /// <summary>The workspace you named yourself still wins: a display name outranks the chat's
    /// own title, both in the transcript row and in a status-file row.</summary>
    [Fact]
    public void AWorkspaceDisplayNameStillWins()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy"));
        var workspaces = new Dictionary<string, object>
        {
            ["d:/work/named"] = new { id = "d:/work/named", path = "D:/work/named", displayName = "季度报告整理" },
        };
        File.WriteAllText(Path.Combine(dir.FullName, "workspace-display-names.json"),
            JsonSerializer.Serialize(new { version = 1, workspaces }));
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0002";
        Snapshot((id, "快照标题"));
        Write("d-work-named", id, _now - 60_000,
            Record("message", "D:/work/named"),
            """{"type":"ai-title","aiTitle":"快照标题","timestamp":1}""");
        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: true));
        Assert.Equal("季度报告整理", row.Name);
    }

    /// <summary>A snapshot under a second user folder, written later, is the one read: the newest
    /// snapshot on the machine is the app's current user, whatever folder it lives in. The old
    /// file's time comes from the fixture's own clock, never the wall clock: a timestamp taken
    /// from <c>DateTime.UtcNow</c> would drift into the future relative to <c>_now</c> once the
    /// calendar reaches <c>_now + 30 days</c>, and the "old" file would start winning.</summary>
    [Fact]
    public void TheNewestUserFoldersSnapshotIsTheOneRead()
    {
        var old = Path.Combine(_home, ".workbuddy", "00000000-0000-0000-0000-000000000000", "sidebar-list-snapshot.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, JsonSerializer.Serialize(new { version = 3, items = new[] { new { id = "s1", title = "旧用户的快照" } } }));
        File.SetLastWriteTimeUtc(old, DateTimeOffset.FromUnixTimeMilliseconds(_now - 30L * 24 * 60 * 60 * 1000).UtcDateTime);
        // the newest snapshot wins, and the lookup keeps whatever home it was asked about
        Snapshot(("s1", "当前用户的快照"));
        Assert.Equal("当前用户的快照", WorkBuddyTitles.For("s1", _home));
    }

    /// <summary>The pick between two snapshots is the file time and nothing else: the same two
    /// files with their times swapped answer the other way, and neither answer consults the wall
    /// clock. This is what keeps the test above honest long after the fixture's date passes.</summary>
    [Fact]
    public void TheSnapshotPickFollowsTheFileTimeNotTheCalendar()
    {
        var other = Path.Combine(_home, ".workbuddy", "00000000-0000-0000-0000-000000000000", "sidebar-list-snapshot.json");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, JsonSerializer.Serialize(new { version = 3, items = new[] { new { id = "s1", title = "另一个目录的快照" } } }));
        Snapshot(("s1", "当前目录的快照"));
        // the other file is older than this home's snapshot: its title is not the answer
        File.SetLastWriteTimeUtc(other, DateTimeOffset.FromUnixTimeMilliseconds(_now - 1).UtcDateTime);
        Assert.Equal("当前目录的快照", WorkBuddyTitles.For("s1", _home));
        // move it one tick past this home's snapshot and it becomes the file that is read
        File.SetLastWriteTimeUtc(other, DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);
        Assert.Equal("另一个目录的快照", WorkBuddyTitles.For("s1", _home));
    }

    /// <summary>A snapshot far larger than any real one is skipped unread rather than parsed
    /// on every frame: WorkBuddy writes the file itself and it stays small, so an over-cap
    /// file is not the app's own, and its titles are nobody's.</summary>
    [Fact]
    public void ASnapshotOverTheCapIsSkippedUnread()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0003";
        var dir = Path.Combine(_home, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "sidebar-list-snapshot.json");
        var junk = new string('x', (int)(9 * 1024 * 1024));
        File.WriteAllText(path, "{\"version\":3,\"items\":[],\"pad\":\"" + junk + "\"}");
        Assert.Null(WorkBuddyTitles.For(id, _home));
        // the transcript row it would have named falls back to the folder, and the
        // chat is not lost over its name
        Write("d-work-2026-12-07-06-00-00", id, _now - 60_000,
            Record("message", "D:/work/2026-12-07-06-00-00"));
        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: true));
        Assert.Equal("2026-12-07-06-00-00", row.Name);
    }

    /// <summary>With several user-uuid folders, every folder's snapshot is read and merged:
    /// a chat whose snapshot lives in one folder is found even when another folder was
    /// written later. Before, only the newest folder's file was read, so a chat that had
    /// moved between accounts lost its title.</summary>
    [Fact]
    public void TitlesMergeAcrossEveryUserFolder()
    {
        const string idA = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0007";
        const string idB = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0008";
        // folder A holds chat A, folder B holds chat B; B's file is written later
        var dirA = Path.Combine(_home, ".workbuddy", "11111111-1111-1111-1111-111111111111");
        Directory.CreateDirectory(dirA);
        File.WriteAllText(Path.Combine(dirA, "sidebar-list-snapshot.json"),
            JsonSerializer.Serialize(new { version = 3, items = new[] { new { id = idA, title = "用户A的会话" } } }));
        File.SetLastWriteTimeUtc(Path.Combine(dirA, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now).UtcDateTime);

        var dirB = Path.Combine(_home, ".workbuddy", "22222222-2222-2222-2222-222222222222");
        Directory.CreateDirectory(dirB);
        File.WriteAllText(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            JsonSerializer.Serialize(new { version = 3, items = new[] { new { id = idB, title = "用户B的会话" } } }));
        File.SetLastWriteTimeUtc(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);

        // both chats are named, whichever folder they live in
        Assert.Equal("用户A的会话", WorkBuddyTitles.For(idA, _home));
        Assert.Equal("用户B的会话", WorkBuddyTitles.For(idB, _home));
    }

    /// <summary>When two folders name the same chat, the newest folder's snapshot wins —
    /// the app's current user — exactly as it did when only the newest file was read.</summary>
    [Fact]
    public void TheNewestFolderWinsForTheSameChat()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0009";
        var dirA = Path.Combine(_home, ".workbuddy", "33333333-3333-3333-3333-333333333333");
        Directory.CreateDirectory(dirA);
        File.WriteAllText(Path.Combine(dirA, "sidebar-list-snapshot.json"),
            JsonSerializer.Serialize(new { version = 3, items = new[] { new { id, title = "旧文件夹的标题" } } }));
        File.SetLastWriteTimeUtc(Path.Combine(dirA, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now).UtcDateTime);

        var dirB = Path.Combine(_home, ".workbuddy", "44444444-4444-4444-4444-444444444444");
        Directory.CreateDirectory(dirB);
        File.WriteAllText(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            JsonSerializer.Serialize(new { version = 3, items = new[] { new { id, title = "新文件夹的标题" } } }));
        File.SetLastWriteTimeUtc(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);

        Assert.Equal("新文件夹的标题", WorkBuddyTitles.For(id, _home));
    }

    /// <summary>A snapshot that cannot be read is not a licence to answer from another home's
    /// titles: home A's map must not name a chat asked for under home B. The stale map is kept
    /// for the file it came from (a rewrite there recovers at once), and a read of any other file
    /// is no answer at all — the folder still names the row.</summary>
    [Fact]
    public void AStaleSnapshotFromOneHomeIsNotServedToAnother()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0004";
        var homeA = Directory.CreateTempSubdirectory("phonebox-workbuddy-titles-a-").FullName;
        var homeB = Directory.CreateTempSubdirectory("phonebox-workbuddy-titles-b-").FullName;
        try
        {
            // home A has a readable snapshot that names the chat
            var dirA = Path.Combine(homeA, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df");
            Directory.CreateDirectory(dirA);
            var pathA = Path.Combine(dirA, "sidebar-list-snapshot.json");
            File.WriteAllText(pathA, JsonSerializer.Serialize(new
            {
                version = 3, savedAt = 1L,
                items = new[] { new { id, title = "Home A title", kind = "task", state = "idle" } },
            }));
            File.SetLastWriteTimeUtc(pathA, DateTimeOffset.FromUnixTimeMilliseconds(_now).UtcDateTime);
            Assert.Equal("Home A title", WorkBuddyTitles.For(id, homeA));

            // home B's snapshot is caught half-written (truncated JSON): that is the "try again"
            // branch, not the "definitely empty" one, and B must not be answered with A's map
            var dirB = Path.Combine(homeB, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df");
            Directory.CreateDirectory(dirB);
            var pathB = Path.Combine(dirB, "sidebar-list-snapshot.json");
            File.WriteAllText(pathB, "{\"version\":3,\"items\":[{\"id\":\"" + id + "\",\"tit");
            File.SetLastWriteTimeUtc(pathB, DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);
            Assert.Null(WorkBuddyTitles.For(id, homeB));
        }
        finally
        {
            try { Directory.Delete(homeA, true); } catch { }
            try { Directory.Delete(homeB, true); } catch { }
        }
    }

    /// <summary>A malformed snapshot (cold cache) must not hide the healthy one: the healthy
    /// file's titles are served while the malformed one is skipped.</summary>
    [Fact]
    public void MalformedSnapshotDoesNotHideHealthyOnes()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0010";
        // folder A has a malformed snapshot, folder B has a healthy one
        var dirA = Path.Combine(_home, ".workbuddy", "malformed-folder");
        Directory.CreateDirectory(dirA);
        File.WriteAllText(Path.Combine(dirA, "sidebar-list-snapshot.json"), "{ not json");
        File.SetLastWriteTimeUtc(Path.Combine(dirA, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now).UtcDateTime);

        var dirB = Path.Combine(_home, ".workbuddy", "healthy-folder");
        Directory.CreateDirectory(dirB);
        File.WriteAllText(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            JsonSerializer.Serialize(new { version = 3, items = new[] { new { id, title = "健康快照的标题" } } }));
        File.SetLastWriteTimeUtc(Path.Combine(dirB, "sidebar-list-snapshot.json"),
            DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);

        // cold cache: the healthy snapshot's title is served despite the malformed one
        Assert.Equal("健康快照的标题", WorkBuddyTitles.For(id, _home));
    }

    /// <summary>One folder's snapshot half-written: its titles stay as they were, next to what the other folder
    /// says now.</summary>
    [Fact]
    public void AHalfWrittenSnapshotKeepsItsOwnTitlesWhileAnotherIsRead()
    {
        const string idA = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0021", idB = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0022";
        string Write(string folder, string text, long at)
        {
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", folder)).FullName, "sidebar-list-snapshot.json");
            File.WriteAllText(file, text);
            File.SetLastWriteTimeUtc(file, DateTimeOffset.FromUnixTimeMilliseconds(_now + at).UtcDateTime);
            return file;
        }
        string Items(string id, string title) => JsonSerializer.Serialize(new { version = 3, items = new[] { new { id, title } } });
        Write("folder-a", Items(idA, "A"), 0);
        Write("folder-b", Items(idB, "B"), 1);
        Assert.Equal("A", WorkBuddyTitles.For(idA, _home));
        Write("folder-a", "{ half", 2);
        Write("folder-b", Items(idB, "B2"), 3);
        Assert.Equal("A", WorkBuddyTitles.For(idA, _home));
        Assert.Equal("B2", WorkBuddyTitles.For(idB, _home));
        Write("folder-a", Items(idA, "A2"), 4);
        Assert.Equal("A2", WorkBuddyTitles.For(idA, _home));
    }

    /// <summary>When a snapshot is being rewritten (locked or half-written), the last good
    /// titles from the cache stay until a readable write lands.</summary>
    [Fact]
    public void RewrittenFileKeepsCachedTitles()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0011";
        Snapshot((id, "缓存的标题"));
        Assert.Equal("缓存的标题", WorkBuddyTitles.For(id, _home));
        // rewrite with truncated JSON (simulates a half-written file)
        var file = Path.Combine(_home, ".workbuddy", "6081763b-0ce3-4c1a-b3ae-fa4369c2c3df", "sidebar-list-snapshot.json");
        File.WriteAllText(file, "{\"version\":3,\"items\":[{\"id\":\"" + id + "\",\"tit");
        File.SetLastWriteTimeUtc(file, DateTimeOffset.FromUnixTimeMilliseconds(_now + 1).UtcDateTime);
        // the cached titles stay while the file is being rewritten
        Assert.Equal("缓存的标题", WorkBuddyTitles.For(id, _home));
    }

    /// <summary>The shape a WorkBuddy reader publishes: the chat title is in Name/Project, Title stays
    /// null, and the workspace name it would use without titles is kept on the row.</summary>
    private static AgentSession ChatRow() =>
        new("workbuddy:sess-1", "workbuddy", "My Chat Title", "My Chat Title", "idle", null, 1, 1,
            UntitledName: "workspace-name");

    private ConfigStore TitlesConfig(bool? shareTitles)
    {
        Directory.CreateDirectory(_home);
        var path = Path.Combine(_home, "config-" + Guid.NewGuid().ToString("N") + ".json");
        // WorkBuddy rows have to be enabled or Snapshot filters them out before any title check
        File.WriteAllText(path, "{\"workbuddy\":{\"sessions\":true"
            + (shareTitles is null ? "" : ",\"shareSessionTitles\":" + (shareTitles.Value ? "true" : "false"))
            + "}}");
        return new ConfigStore(path);
    }

    /// <summary>The bug was the two-second window after the switch went off: the published row still
    /// carried the title because only the next refresh would rewrite it. The read-time projection
    /// has to drop it now, on both paths that send sessions to the phone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TurningSharingOffDropsTheChatTitleAtOnce(bool on)
    {
        var sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance, TitlesConfig(on)) { Sessions = [ChatRow()] };
        var row = Assert.Single(sessions.Snapshot());
        Assert.Equal(on ? "My Chat Title" : "workspace-name", row.Name);
        Assert.Equal(on ? "My Chat Title" : "workspace-name", row.Project);
        Assert.Null(row.Title);

        var (conversation, _) = sessions.ConversationSource("workbuddy:sess-1");
        Assert.Equal(on ? "My Chat Title" : "workspace-name", Assert.Single(conversation).Name);
    }

    /// <summary>No saved value for the title switch reads as off, just like the other tools.</summary>
    [Fact]
    public void AnUnsavedTitleSwitchFallsBackToTheUntitledName()
    {
        var sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance, TitlesConfig(null)) { Sessions = [ChatRow()] };
        var row = Assert.Single(sessions.Snapshot());
        Assert.Equal("workspace-name", row.Name);
        Assert.Equal("workspace-name", row.Project);
    }

    /// <summary>With no config at all there are no WorkBuddy rows to carry a title in the first place.</summary>
    [Fact]
    public void WithoutAConfigNoWorkBuddyTitleComesOut()
    {
        var sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance) { Sessions = [ChatRow()] };
        Assert.Empty(sessions.Snapshot());
    }

    /// <summary>Both readers keep the fallback name on the row even while titles are on — otherwise
    /// turning the switch off would have nothing to fall back to until the next refresh.</summary>
    [Fact]
    public void AStatusFileRowKeepsItsUntitledName()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0005";
        Snapshot((id, "快照标题"));
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "sessions"));
        File.WriteAllText(Path.Combine(dir.FullName, "37.json"), JsonSerializer.Serialize(new
        {
            pid = 37, kind = "interactive", sessionId = id, cwd = "D:/work/status-folder",
            startedAt = _now - 60_000, lastHeartbeat = _now - 60_000,
        }));
        var on = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => true, nowMs: _now, titles: true));
        Assert.Equal("快照标题", on.Name);
        Assert.Equal("status-folder", on.UntitledName);
        var off = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => true, nowMs: _now, titles: false));
        Assert.Equal("status-folder", off.Name);
        Assert.Equal("status-folder", off.UntitledName);
    }

    [Fact]
    public void ATranscriptRowKeepsItsUntitledName()
    {
        const string id = "aaaaaaaa-bbbb-cccc-dddd-eeeeffff0006";
        Snapshot((id, "快照标题"));
        Write("d-work-transcript", id, _now - 60_000, Record("message", "D:/work/transcript-folder"));
        var on = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: true));
        Assert.Equal("快照标题", on.Name);
        Assert.Equal("transcript-folder", on.UntitledName);
        var off = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, titles: false));
        Assert.Equal("transcript-folder", off.Name);
        Assert.Equal("transcript-folder", off.UntitledName);
    }

    public void Dispose()
    {
        try { Directory.Delete(_home, true); } catch { }
    }
}
