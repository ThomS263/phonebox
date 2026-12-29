using System.Globalization;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class ConfigStoreCacheTests : IDisposable
{
    private static readonly DateTime StampBase = new(637_000_000_000_000_000, DateTimeKind.Utc);
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    // an upper bound for threads to be scheduled on a loaded runner; a passing run does not wait for it
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-config-cache-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new();

    private string ConfigPath => Path.Combine(_dir, "config.json");

    public ConfigStoreCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void FirstGetReadsTheFile()
    {
        Write(Night("01:11"), 1);

        Assert.Equal("01:11", CachedStore().Get().Night.Start);
    }

    [Fact]
    public void OneArgumentConstructorImmediatelyObservesAnExternalWrite()
    {
        Write(Night("01:11"), 1);
        var store = new ConfigStore(ConfigPath);
        var first = store.Get();

        Write(Night("02:22"), 2);
        var second = store.Get();

        Assert.NotSame(first, second);
        Assert.Equal("02:22", second.Night.Start);
    }

    [Fact]
    public void NegativeIntervalDisablesCaching()
    {
        Write(Night("01:11"), 1);
        var store = new ConfigStore(ConfigPath, TimeSpan.FromTicks(-1), _time);
        var first = store.Get();

        Write(Night("02:22"), 2);
        var second = store.Get();

        Assert.NotSame(first, second);
        Assert.Equal("02:22", second.Night.Start);
    }

    [Fact]
    public void TtlHitReturnsTheSameInstanceDespiteAChangedFile()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();

        Write(Night("02:22"), 2);
        var hit = store.Get();

        Assert.Same(first, hit);
        Assert.Equal("01:11", hit.Night.Start);
    }

    [Fact]
    public void GetLiveBypassesTheTtlAndPublishesTheFreshSnapshot()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var cached = store.Get();

        Write(Night("02:22"), 2);
        var diskVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;
        Assert.Same(cached, store.Get());

        var live = store.GetLive();

        Assert.Equal("02:22", live.Config.Night.Start);
        Assert.Equal(diskVersion, live.Version);
        Assert.Same(live.Config, store.Get());
    }

    [Fact]
    public void ExpirationObservesAChangedFile()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();
        Write(Night("02:22"), 2);

        _time.Advance(Interval);
        var refreshed = store.Get();

        Assert.NotSame(first, refreshed);
        Assert.Equal("02:22", refreshed.Night.Start);
    }

    [Fact]
    public void UnchangedStatReusesTheConfigAndAdvancesTheCheckedTime()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();

        _time.Advance(Interval);
        Assert.Same(first, store.Get());

        Write(Night("02:22"), 2);
        _time.Advance(Interval - TimeSpan.FromMilliseconds(1));
        Assert.Same(first, store.Get());

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("02:22", store.Get().Night.Start);
    }

    [Fact]
    public void BackwardTimestampDoesNotUseTheCache()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();
        Write(Night("02:22"), 2);

        _time.Set(-1);
        var refreshed = store.Get();

        Assert.NotSame(first, refreshed);
        Assert.Equal("02:22", refreshed.Night.Start);
    }

    [Fact]
    public void VersionMembersBypassTheTtl()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var firstVersion = store.Version;

        Write(Night("02:22"), 2);
        var secondVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;
        Assert.Equal(secondVersion, store.Version);

        Write(Night("03:33"), 3);
        Assert.True(store.VersionConflict(secondVersion.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal("03:33", store.Get().Night.Start);

        Write(Night("04:44"), 4);
        var fourthVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;
        Assert.Equal(fourthVersion.ToString(CultureInfo.InvariantCulture), store.VersionText);
        Assert.NotEqual(firstVersion, fourthVersion);
        Assert.Equal("04:44", store.Get().Night.Start);
    }

    [Fact]
    public void SaveUsesFreshExternalShortcutIdsAndPublishesTheSavedConfig()
    {
        Write("{}", 1);
        var store = CachedStore();
        store.Get();
        Write("""{"shortcuts":[{"id":"fresh","label":"Existing","cmd":"run"}]}""", 2);

        Assert.Null(store.Save("""{"shortcuts":[{"label":"Fresh","cmd":"run"}]}"""));
        var saved = store.Get();

        Assert.Equal("fresh-2", Assert.Single(saved.Shortcuts).Id);
        Assert.Same(saved, store.Get());
        Assert.Equal("fresh-2", Assert.Single(new ConfigStore(ConfigPath).Get().Shortcuts).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoteEditKeepsExternalAndLocalChangesWithoutMutatingTheCachedConfig(bool supplyFreshVersion)
    {
        Write("""{"night":{"start":"01:11"},"pages":[{"id":"p","widgets":[{"id":"n","type":"note","options":{"text":"old"}}]}]}""", 1);
        var store = CachedStore();
        var cached = store.Get();
        Write("""{"night":{"start":"04:44"},"pages":[{"id":"p","widgets":[{"id":"n","type":"note","options":{"text":"old"}}]}]}""", 2);
        var diskVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;

        Assert.Same(cached, store.Get());
        Assert.Equal("01:11", store.Get().Night.Start);
        Assert.Equal("old", Widget(store.Get(), "n").Opt("text")?.GetString());

        var result = NoteEdit.Apply(store, "p", "n", "hello", supplyFreshVersion ? diskVersion : null);

        Assert.Equal(200, result.Status);
        Assert.Equal("01:11", cached.Night.Start);
        Assert.Equal("old", Widget(cached, "n").Opt("text")?.GetString());
        AssertSaved(store, "04:44", c => Assert.Equal("hello", Widget(c, "n").Opt("text")?.GetString()));
    }

    [Fact]
    public void ChecklistEditKeepsExternalAndLocalChangesWithoutMutatingTheCachedConfig()
    {
        Write("""{"night":{"start":"01:11"},"pages":[{"id":"p","widgets":[{"id":"cl","type":"checklist","options":{"items":["Milk"]}}]}]}""", 1);
        var store = CachedStore();
        var cached = store.Get();
        Write("""{"night":{"start":"04:44"},"pages":[{"id":"p","widgets":[{"id":"cl","type":"checklist","options":{"items":["Milk"]}}]}]}""", 2);
        var diskVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;

        Assert.Same(cached, store.Get());
        Assert.Equal("01:11", store.Get().Night.Start);
        Assert.Equal(["Milk"], ChecklistEdit.Read(Widget(store.Get(), "cl")));

        var result = ChecklistEdit.Apply(store, "p", "cl", "add", null, "Butter", null, diskVersion);

        Assert.Equal(200, result.Status);
        Assert.Equal("01:11", cached.Night.Start);
        Assert.Equal(["Milk"], ChecklistEdit.Read(Widget(cached, "cl")));
        AssertSaved(store, "04:44", c => Assert.Equal(["Milk", "Butter"], ChecklistEdit.Read(Widget(c, "cl"))));
    }

    [Fact]
    public void DiscordFavoritesKeepsExternalAndLocalChangesWithoutMutatingTheCachedConfig()
    {
        Write("""{"night":{"start":"01:11"},"pages":[{"id":"p","widgets":[{"id":"d","type":"discord","options":{"favGuilds":["111"]}}]}]}""", 1);
        var store = CachedStore();
        var cached = store.Get();
        Write("""{"night":{"start":"04:44"},"pages":[{"id":"p","widgets":[{"id":"d","type":"discord","options":{"favGuilds":["111"]}}]}]}""", 2);
        var diskVersion = File.GetLastWriteTimeUtc(ConfigPath).Ticks;

        Assert.Same(cached, store.Get());
        Assert.Equal("01:11", store.Get().Night.Start);
        Assert.Equal(["111"], DiscordFavorites.Read(Widget(store.Get(), "d"), DiscordFavorites.GuildsKey));

        var result = DiscordFavorites.Apply(store, "p", "d", "guild", "333", true, (_, _) => true, diskVersion);

        Assert.Equal(200, result.Status);
        Assert.Equal("01:11", cached.Night.Start);
        Assert.Equal(["111"], DiscordFavorites.Read(Widget(cached, "d"), DiscordFavorites.GuildsKey));
        AssertSaved(store, "04:44", c => Assert.Equal(["111", "333"], DiscordFavorites.Read(Widget(c, "d"), DiscordFavorites.GuildsKey)));
    }

    [Fact]
    public void TouchInvalidatesTheSnapshot()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();
        Write(Night("02:22"), 2);
        Assert.Same(first, store.Get());

        store.Touch();
        var refreshed = store.Get();

        Assert.NotSame(first, refreshed);
        Assert.Equal("02:22", refreshed.Night.Start);
    }

    [Fact]
    public void PersistGeneratedPublishesTheConfigItRepairs()
    {
        Write("""{"lan":{"token":"old-phone","webhookToken":"old-webhook"}}""", 1);
        var store = CachedStore();
        store.Get();
        Write("""{"lan":{"token":"new-phone","webhookToken":"new-webhook"},"pages":[{"id":"p","icon":"âŒ¨ï¸\u008f","widgets":[{"type":"note"}]}]}""", 2);

        store.PersistGenerated();
        var published = store.Get();
        var onDisk = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(ConfigPath), ConfigStore.ReadOpts)!;

        Assert.Equal("new-phone", published.Lan.Token);
        Assert.Equal("new-webhook", published.Lan.WebhookToken);
        Assert.Equal("⌨️", Assert.Single(published.Pages).Icon);
        Assert.Equal(published.Lan.Token, onDisk.Lan.Token);
        Assert.Equal(Assert.Single(published.Pages).Icon, Assert.Single(onDisk.Pages).Icon);
        Assert.Same(published, store.Get());
        Assert.Equal(File.GetLastWriteTimeUtc(ConfigPath).Ticks, store.Version);
    }

    [Fact]
    public async Task ConcurrentPostSaveGetsObserveThePublishedConfig()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        store.Get();

        // Queue all readers before starting the save without blocking workers needed by the writer.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Task.Run(async () =>
        {
            await start.Task;
            Assert.Null(store.Save(Night("02:22")));
        });
        var readers = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            await writer;
            return store.Get();
        })).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(readers).WaitAsync(Patience);

        Assert.All(results, config => Assert.Equal("02:22", config.Night.Start));
        Assert.All(results, config => Assert.Same(results[0], config));
    }

    [Fact]
    public void MissingFileIsRetriedWithoutWaitingForTheTtl()
    {
        var store = CachedStore();
        var missing = store.Get();
        Assert.False(File.Exists(ConfigPath));

        Write(Night("02:22"), 1);
        var recovered = store.Get();

        Assert.NotSame(missing, recovered);
        Assert.Equal("02:22", recovered.Night.Start);
    }

    [Fact]
    public void ReadErrorIsRetriedWithoutWaitingForAnotherTtl()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.Get();
        _time.Advance(Interval);
        Write("{ invalid", 2);

        Assert.Same(first, store.Get());

        Write(Night("02:22"), 2);
        var recovered = store.Get();
        Assert.NotSame(first, recovered);
        Assert.Equal("02:22", recovered.Night.Start);
    }

    [Fact]
    public void CachedVersionComesFromTheStatCacheUntilItExpires()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        var first = store.CachedVersion;
        Assert.Equal(StampBase.AddSeconds(1).Ticks, first);

        Write(Night("02:22"), 2);
        Assert.Equal(first, store.CachedVersion); // within the interval: no stat of the file
        Assert.Equal(StampBase.AddSeconds(2).Ticks, store.Version); // the live one for a save's conflict check

        _time.Advance(Interval);
        Assert.Equal(StampBase.AddSeconds(2).Ticks, store.CachedVersion);
    }

    [Fact]
    public void CachedVersionFollowsAnOwnSaveAtOnce()
    {
        Write(Night("01:11"), 1);
        var store = CachedStore();
        _ = store.CachedVersion;

        Assert.Null(store.Save(Night("03:33"), null, out var saved));
        Assert.Equal(saved, store.CachedVersion);
    }

    [Fact]
    public void CachedVersionIsLiveWithoutAStatInterval()
    {
        Write(Night("01:11"), 1);
        var store = new ConfigStore(ConfigPath);
        _ = store.CachedVersion;

        Write(Night("02:22"), 2);
        Assert.Equal(StampBase.AddSeconds(2).Ticks, store.CachedVersion);
    }

    private ConfigStore CachedStore() => new(ConfigPath, Interval, _time);

    private static WidgetConfig Widget(AgentConfig config, string id) =>
        config.Pages.Single().Widgets!.Single(widget => widget.Id == id);

    private void AssertSaved(ConfigStore store, string externalNight, Action<AgentConfig> assertLocal)
    {
        var published = store.Get();
        Assert.Equal(externalNight, published.Night.Start);
        assertLocal(published);

        var onDisk = new ConfigStore(ConfigPath).Get();
        Assert.Equal(externalNight, onDisk.Night.Start);
        assertLocal(onDisk);
    }

    private void Write(string json, int stamp)
    {
        File.WriteAllText(ConfigPath, json);
        File.SetLastWriteTimeUtc(ConfigPath, StampBase.AddSeconds(stamp));
    }

    private static string Night(string start) => $$$"""{"night":{"start":"{{{start}}}"}}""";

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _timestamp);

        public void Advance(TimeSpan value) => Interlocked.Add(ref _timestamp, value.Ticks);

        public void Set(long value) => Interlocked.Exchange(ref _timestamp, value);
    }
}
