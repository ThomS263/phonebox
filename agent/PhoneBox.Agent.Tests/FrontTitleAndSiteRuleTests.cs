using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The "window in front has a title" and "a website is open in front" rule conditions (#943): matched on the computer,
/// with nothing of the title or the address in what reaches the phone or the log.
/// </summary>
public sealed class FrontTitleAndSiteRuleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-tests-" + Guid.NewGuid().ToString("N"));
    private readonly PushStore _push;
    private readonly Lines _log = new();

    public FrontTitleAndSiteRuleTests()
    {
        Directory.CreateDirectory(_dir);
        _push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "data.json"));
    }

    public void Dispose()
    {
        _push.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class Lines : ILogger<RuleEngine>
    {
        public readonly List<string> All = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => All.Add(format(state, ex));
    }

    private RuleEngine Engine(string rule)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{\"rules\":[" + rule + "]}");
        var cfg = new ConfigStore(path);
        return new RuleEngine(cfg, _push, new SessionMonitor(NullLogger<SessionMonitor>.Instance), new MediaMonitor(NullLogger<MediaMonitor>.Instance),
            new SystemMonitor(NullLogger<SystemMonitor>.Instance), new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance), new CalendarMonitor(cfg, NullLogger<CalendarMonitor>.Instance),
            new ObsMonitor(cfg, NullLogger<ObsMonitor>.Instance), new QuotaMonitor(NullLogger<QuotaMonitor>.Instance), new GitHubMonitor(NullLogger<GitHubMonitor>.Instance),
            new BatteryMonitor(NullLogger<BatteryMonitor>.Instance), new PingMonitor(), new AudioControl(), _log);
    }

    [Theory]
    [InlineData("192.168.1.50", "192.168.1.50", true)]
    [InlineData("http://192.168.1.50/Dashboard", "192.168.1.50", true)]
    [InlineData("192.168.1.50/Dashboard", "http://192.168.1.50/", true)]
    [InlineData("192.168.1.50", "192.168.1.5", false)]
    [InlineData("192.168.1.50:32400/web", "192.168.1.50", false)]   // another service on the same machine
    [InlineData("192.168.1.50:32400/web", "192.168.1.50:32400", true)]
    [InlineData("192.168.1.50:32400/web", "192.168.1.50:*", true)]
    [InlineData("google.com/search?q=192.168.1.50", "192.168.1.50", false)]
    [InlineData("https://www.youtube.com/watch?v=x", "youtube.com", true)]
    [InlineData("music.youtube.com", "youtube.com", true)]
    [InlineData("notyoutube.com", "youtube.com", false)]
    [InlineData("youtube.com.example.org", "youtube.com", false)]
    [InlineData("github.com/pulls?q=is", "GitHub.com/pulls", true)]
    [InlineData("github.com/pullstar", "github.com/pulls", false)]
    [InlineData("github.com/pulls.json", "github.com/pulls", false)]
    [InlineData("github.com/pulls/123", "github.com/pulls", true)]
    [InlineData("github.com/pulls/123", "github.com/pulls/", true)]
    [InlineData("github.com/pulls", "github", true)]
    [InlineData("tower.local/Main", "tower", true)]
    [InlineData("192.168.1.50", "192", false)]
    [InlineData("[::1]:8080/a", "[::1]:8080", true)]
    [InlineData("about:blank", "about", false)]
    [InlineData("chrome://settings", "settings", false)]
    [InlineData("some typed words", "some", false)]
    [InlineData("", "github", false)]
    [InlineData(null, "github", false)]
    public void AnAddressIsTheSiteARuleNames(string? address, string wanted, bool same) =>
        Assert.Equal(same, SiteAddress.Matches(address, wanted));

    [Theory]
    [InlineData("title-in-front", "inbox|tower")]
    [InlineData("url-in-front", "example.com|192.168.1.50")]
    public void TheRuleFollowsTheWindowAndTellsNothingAboutIt(string when, string match)
    {
        var engine = Engine($$"""{"id":"nas","name":"NAS","when":"{{when}}","match":"{{match}}","then":"goto","page":"nas","whileActive":true}""");
        long now = 1_000_000;
        engine.Ticks = () => now;
        string? seen = when == "title-in-front" ? "Tower/Dashboard secret" : "192.168.1.50/Dashboard?secret";
        engine.TitleProbe = engine.UrlProbe = () => seen;
        engine.Evaluate();
        Assert.Contains("nas", engine.Active());
        var sent = Assert.Single(_push.Since(0), e => e.Kind == "goto");
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(sent));
        Assert.DoesNotContain(_log.All, l => l.Contains("secret") || l.Contains("1.50"));

        seen = null; // another app
        engine.Evaluate();
        now += RuleEngine.ReleaseSec * 1000 + 100;
        engine.Evaluate();
        Assert.DoesNotContain("nas", engine.Active());
        Assert.Contains(_push.Since(0), e => e.Kind == "back");
    }

    [Theory]
    [InlineData("Lofi beats secret", "Someone", true, true)]
    [InlineData("Other", "DAFT PUNK secret", true, true)]  // the artist counts too
    [InlineData("Lofi beats", "Someone", false, false)]    // paused
    [InlineData("Other", "Someone", true, false)]
    public void WhatPlaysIsMatchedByTitleOrArtistAndNotTold(string title, string artist, bool playing, bool holds)
    {
        var engine = Engine("""{"id":"m","name":"M","when":"media-title","match":"lofi|daft punk","then":"goto","page":"music","whileActive":true}""");
        engine.MediaProbe = () => new MediaSnapshot("Spotify", title, artist, "", playing, 0, 0, 0, false);
        engine.Evaluate();
        Assert.Equal(holds, engine.Active().Contains("m"));
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(_push.Since(0)));
        Assert.DoesNotContain(_log.All, l => l.Contains("secret"));
    }

    [Fact]
    public void EitherTheTitleOrTheAddressIsEnoughInAnAnyGroup()
    {
        var engine = Engine("""{"id":"nas","name":"NAS","when":"any","conditions":[{"when":"title-in-front","match":"Tower"},{"when":"url-in-front","match":"192.168.1.50"}],"then":"goto","page":"nas","whileActive":true}""");
        engine.TitleProbe = () => "A title that changes";
        engine.UrlProbe = () => "192.168.1.50/Main";
        engine.Evaluate();
        Assert.Contains("nas", engine.Active());
    }

    [Theory]
    [InlineData("title-in-front")]
    [InlineData("url-in-front")]
    [InlineData("media-title")]
    public void ARuleWithNothingToMatchStaysOff(string when)
    {
        var engine = Engine($$"""{"id":"nas","name":"NAS","when":"{{when}}","then":"goto","page":"nas","whileActive":true}""");
        engine.TitleProbe = engine.UrlProbe = () => "example.com";
        engine.MediaProbe = () => new MediaSnapshot("Spotify", "A title", "An artist", "", true, 0, 0, 0, false);
        engine.Evaluate();
        Assert.Empty(engine.Active());
    }

    [Fact]
    public void TypingInTheAddressBarOrHidingItKeepsThePage()
    {
        Assert.Equal("a.example", AddressBar.Next("a.example", new("half typ", Editing: true)));
        Assert.Equal("a.example", AddressBar.Next("a.example", null));
        Assert.Null(AddressBar.Next("a.example", new("", Editing: true)));
        Assert.Equal("b.example", AddressBar.Next("a.example", new("b.example", Editing: false)));
        Assert.Null(AddressBar.Next(null, new("half typ", Editing: true)));
    }
}
