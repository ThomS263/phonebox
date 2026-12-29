using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Lyrics from LRCLIB: asked only for a Synced lyrics widget with its lookup on, once per song, the best result picked,
/// and nothing asked for a while after a failure.
/// </summary>
public sealed class LyricsServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-lyrics-" + Guid.NewGuid().ToString("N"));

    public LyricsServiceTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private ConfigStore Config(string widget, bool lookup = true, bool traditional = false)
    {
        var path = Path.Combine(_dir, $"{widget}-{lookup}-{traditional}.json");
        var on = lookup ? "true" : "false";
        var trad = traditional ? "true" : "false";
        var key = widget == "media" ? "lyrics" : "lookup";
        File.WriteAllText(path, $$$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"{{{widget}}}","x":0,"y":0,"w":6,"h":4,"options":{"{{{key}}}":{{{on}}},"traditional":{{{trad}}}}}]}]}""");
        return new ConfigStore(path);
    }

    /// <summary>What the widget "p/w" of <see cref="Config"/> gets for <paramref name="media"/>.</summary>
    private static Task<LyricsResult> Ask(LyricsService lyrics, MediaSnapshot? media, string? widget = "p/w") =>
        lyrics.ForAsync(media, null, widget, CancellationToken.None);

    private sealed class Lrclib(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Asked) Asked.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(answer(request));
        }
    }

    /// <summary>An LRCLIB whose answers the test releases when it wants (a slow network).</summary>
    private sealed class SlowLrclib(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static MediaSnapshot Track(string title, string artist, string album = "", long durMs = 200_000) =>
        new("Spotify", title, artist, album, true, 1000, durMs, 0, true);

    [Fact]
    public async Task NothingIsAskedWithoutALyricsWidget()
    {
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(Config("clock"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("off", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Empty(lrclib.Asked);
    }

    [Fact]
    public async Task TheLookupIsOffUntilTheWidgetTurnsItOn()
    {
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics", lookup: false), NullLogger<LyricsService>.Instance, lrclib);
        Assert.False(lyrics.Wanted(null, "p/w"));
        Assert.Equal("off", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Empty(lrclib.Asked);
    }

    [Fact]
    public async Task AnOversizedAnswerIsAnErrorAndNotParsed()
    {
        // a search answer far past the 2 MB cap (a misbehaving server or proxy): refused, not buffered whole
        var huge = "[" + string.Join(",", Enumerable.Repeat("{\"trackName\":\"" + new string('x', 1000) + "\"}", 3000)) + "]";
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, new Lrclib(_ => Json(huge)));
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
    }

    [Fact]
    public async Task NothingPlayingIsIdle()
    {
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, new Lrclib(_ => Json("[]")));
        Assert.Equal("idle", (await Ask(lyrics, null)).Status);
        Assert.Equal("idle", (await Ask(lyrics, Track("  ", "Artist"))).Status);
    }

    [Fact]
    public async Task AppleMusicsArtistAndAlbumInOneFieldAreSplit()
    {
        // Apple Music for Windows: "Artist — Album" as the artist, no album (#790)
        var lrclib = new Lrclib(req => req.RequestUri!.AbsolutePath == "/api/get"
            ? Json("""{"id":1,"trackName":"Problem Solver","artistName":"Glocky","duration":150,"instrumental":false,"plainLyrics":"one","syncedLyrics":"[00:01.00] one"}""")
            : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var found = await Ask(lyrics, Track("Problem Solver", "Glocky — Northside Melodies", "", 150_000));
        Assert.Equal("ok", found.Status);
        var asked = Assert.Single(lrclib.Asked);
        Assert.Contains("artist_name=Glocky&", asked);
        Assert.Contains("album_name=Northside%20Melodies", asked);
        Assert.Null(LyricsService.SplitArtistAlbum("Simon & Garfunkel"));
        Assert.Null(LyricsService.SplitArtistAlbum("Jay-Z—Kanye")); // no spaces: a name, not two fields
        Assert.Null(LyricsService.SplitArtistAlbum(" — Album"));
    }

    [Fact]
    public async Task AWholeArtistWithADashIsStillSearchedAndATitledTrackIsSplitToo()
    {
        // an artist whose own name has the dash: the exact lookup and the split searches miss, the whole field still searches
        var lrclib = new Lrclib(req => req.RequestUri!.Query.Contains("artist_name=Earth%20%E2%80%94%20Wind")
            ? Json(SearchHit) : req.RequestUri!.AbsolutePath == "/api/get" ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("ok", (await Ask(lyrics, Track("Song", "Earth — Wind", "", 200_000))).Status);
        // with a bracketed note in the title, the whole field is searched without it too
        using var bracketed = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("ok", (await Ask(bracketed, Track("Song (Live)", "Earth — Wind", "", 200_000))).Status);
        Assert.Contains(lrclib.Asked, a => a.Contains("track_name=Song&artist_name=Earth%20%E2%80%94%20Wind"));

        // "Artist - Song" as the title: the field is split before the title is cleaned, so the album is still found
        var exact = new Lrclib(req => Json("[]"));
        using var titled = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, exact);
        await Ask(titled, Track("Glocky - Problem Solver", "Glocky — Northside Melodies", "", 150_000));
        Assert.Contains(exact.Asked, a => a.Contains("album_name=Northside%20Melodies"));
    }

    [Fact]
    public async Task TheExactMatchIsUsedAndRememberedForTheSong()
    {
        var lrclib = new Lrclib(req => req.RequestUri!.AbsolutePath == "/api/get"
            ? Json("""{"id":1,"trackName":"Song","artistName":"Artist","duration":200,"instrumental":false,"plainLyrics":"one\ntwo","syncedLyrics":"[00:01.00] one\n[00:02.50] two"}""")
            : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var first = await Ask(lyrics, Track("Song", "Artist", "Album", 200_400));
        Assert.Equal("ok", first.Status);
        Assert.StartsWith("[00:01.00] one", first.Synced);
        Assert.Equal("one\ntwo", first.Plain);
        Assert.Equal("Song", first.Title);
        var again = await Ask(lyrics, Track("Song", "Artist", "Album", 200_400));
        Assert.Equal(first.Synced, again.Synced);
        var asked = Assert.Single(lrclib.Asked);
        Assert.Contains("track_name=Song", asked);
        Assert.Contains("album_name=Album", asked);
        Assert.Contains("duration=200", asked);
    }

    [Fact]
    public async Task WithoutAnAlbumTheSearchPicksTimedLyricsOfTheClosestLength()
    {
        var lrclib = new Lrclib(_ => Json("""
            [
              {"id":1,"duration":200,"instrumental":false,"plainLyrics":"plain only","syncedLyrics":null},
              {"id":2,"duration":260,"instrumental":false,"plainLyrics":"far","syncedLyrics":"[00:01.00] far"},
              {"id":3,"duration":202,"instrumental":false,"plainLyrics":"near","syncedLyrics":"[00:01.00] near"},
              {"id":4,"duration":201,"instrumental":false,"plainLyrics":null,"syncedLyrics":null}
            ]
            """));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var result = await Ask(lyrics, Track("Never Gonna Give You Up (Official Video)", "Rick Astley - Topic"));
        Assert.Equal("ok", result.Status);
        Assert.Equal("[00:01.00] near", result.Synced);
        Assert.Equal("Rick Astley", result.Artist);
        Assert.Equal("Never Gonna Give You Up", result.Title);
        Assert.StartsWith("/api/search?", Assert.Single(lrclib.Asked));
    }

    [Fact]
    public async Task AMissFromTheExactMatchFallsBackToTheSearchAndThenToNotFound()
    {
        var lrclib = new Lrclib(req => req.RequestUri!.AbsolutePath == "/api/get"
            ? Json("""{"code":404,"name":"TrackNotFound"}""", HttpStatusCode.NotFound)
            : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("notfound", (await Ask(lyrics, Track("Song", "Artist", "Album"))).Status);
        Assert.Equal(2, lrclib.Asked.Count);
    }

    [Fact]
    public async Task ARecordingLongerThanAnHourGoesStraightToTheSearch()
    {
        // /api/get takes 1-3600 s: a longer one would be refused there and start a back-off for every song
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("notfound", (await Ask(lyrics, Track("Live Set", "Artist", "Album", 3_700_000))).Status);
        Assert.StartsWith("/api/search?", Assert.Single(lrclib.Asked));
    }

    private const string SearchHit = """[{"id":1,"duration":200,"instrumental":false,"plainLyrics":"found","syncedLyrics":"[00:01.00] found"}]""";

    /// <summary>
    /// The lyrics come from the search after the exact match failed, and LRCLIB is not left alone afterwards: another
    /// song, asked at the same moment, still reaches it.
    /// </summary>
    private static async Task AssertFoundBySearchWithoutABackOff(LyricsService lyrics, List<string> asked)
    {
        var result = await Ask(lyrics, Track("Song", "Artist", "Album"));
        Assert.Equal("ok", result.Status);
        Assert.Equal("[00:01.00] found", result.Synced);
        lock (asked)
        {
            Assert.Equal(2, asked.Count);
            Assert.StartsWith("/api/get?", asked[0]);
            Assert.StartsWith("/api/search?track_name=Song", asked[1]);
        }
        Assert.Equal("ok", (await Ask(lyrics, Track("Other", "Artist", "Album"))).Status);
        lock (asked) Assert.Equal(4, asked.Count);
    }

    [Fact]
    public async Task AServerErrorFromTheExactMatchFallsBackToTheSearchWithoutABackOff()
    {
        long now = 0;
        var lrclib = new Lrclib(req => req.RequestUri!.AbsolutePath == "/api/get"
            ? Json("oops", HttpStatusCode.ServiceUnavailable)
            : Json(SearchHit));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        await AssertFoundBySearchWithoutABackOff(lyrics, lrclib.Asked);
    }

    [Fact]
    public async Task AnExactMatchThatTimesOutFallsBackToTheSearchWithoutABackOff()
    {
        long now = 0;
        var asked = new List<string>();
        var lrclib = new SlowLrclib(async req =>
        {
            lock (asked) asked.Add(req.RequestUri!.PathAndQuery);
            if (req.RequestUri!.AbsolutePath != "/api/get") return Json(SearchHit);
            // LRCLIB never answers the exact match; the wait ends as HttpClient's own timeout would (10 s is too long for
            // a test), and HttpClient reports it as that timeout
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            await Task.Delay(Timeout.Infinite, timeout.Token);
            return Json("{}");
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        await AssertFoundBySearchWithoutABackOff(lyrics, asked);
    }

    [Theory]
    [InlineData(429, null)]   // asked too often
    [InlineData(503, 600)]    // down, back in 10 minutes
    [InlineData(503, 0)]      // down, with a Retry-After that asks for no wait at all: still a request to slow down
    public async Task AnExactMatchAskedToSlowDownStopsTheLookupAndStartsTheBackOff(int status, int? retryAfterSeconds)
    {
        long now = 0;
        var lrclib = new Lrclib(req =>
        {
            if (req.RequestUri!.AbsolutePath != "/api/get") return Json(SearchHit);
            var res = Json("""{"message":"slow down"}""", (HttpStatusCode)status);
            if (retryAfterSeconds is { } s) res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(s));
            return res;
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist", "Album"))).Status);
        // the search is not tried
        Assert.StartsWith("/api/get?", Assert.Single(lrclib.Asked));

        // the back-off: the first step, or as long as Retry-After asks when that is longer
        var backOff = Math.Max(LyricsService.FirstBackoffMs, (retryAfterSeconds ?? 0) * 1000L);
        now = backOff - 1000;
        Assert.Equal("error", (await Ask(lyrics, Track("Other", "Artist", "Album"))).Status);
        Assert.Single(lrclib.Asked);
        now = backOff + 1;
        await Ask(lyrics, Track("Third", "Artist", "Album"));
        Assert.Equal(2, lrclib.Asked.Count);
    }

    [Fact]
    public async Task ANotFoundThatAsksToSlowDownStopsTheLookupToo()
    {
        var lrclib = new Lrclib(req =>
        {
            if (req.RequestUri!.AbsolutePath != "/api/get") return Json(SearchHit);
            var res = Json("""{"message":"not found"}""", HttpStatusCode.NotFound);
            res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(600));
            return res;
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => 0);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist", "Album"))).Status);
        Assert.StartsWith("/api/get?", Assert.Single(lrclib.Asked)); // the search is not tried
    }

    [Fact]
    public async Task ARefusalWhoseBodyBreaksOffIsStillARefusal()
    {
        var lrclib = new Lrclib(req =>
        {
            if (req.RequestUri!.AbsolutePath != "/api/get") return Json(SearchHit);
            // a 429 whose body never arrives: the connection drops while it is read
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StreamContent(new BrokenStream()) };
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => 0);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist", "Album"))).Status);
        Assert.StartsWith("/api/get?", Assert.Single(lrclib.Asked));
    }

    private sealed class BrokenStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("connection reset");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void QueriesDropTheBracketedExtrasAndTheExtraArtists()
    {
        // a player that names a translated title, a version note and three artists in one string: LRCLIB matches the
        // track name as a whole, so only the bare form can be found
        var queries = LyricsService.Queries(
            "secret base ~君がくれたもの~ (秘密基地 ~你所给予之物~) (10 years after Ver.)",
            "茅野愛衣 (かやの あい)/戸松遥 (とまつ はるか)/早見沙織 (はやみ さおり)").ToList();
        Assert.Equal("secret base ~君がくれたもの~ (秘密基地 ~你所给予之物~) (10 years after Ver.)", queries[0].Title);
        Assert.Equal("茅野愛衣 (かやの あい)/戸松遥 (とまつ はるか)/早見沙織 (はやみ さおり)", queries[0].Artist);
        Assert.Contains(("secret base ~君がくれたもの~", "茅野愛衣"), queries);
        Assert.Contains(("secret base ~君がくれたもの~", ""), queries);
        // an ordinary title has one query, as before
        Assert.Equal([("Song", "Artist")], LyricsService.Queries("Song", "Artist"));
        // and an empty artist must not send the same search twice
        var noArtist = LyricsService.Queries("Song (Mix)", "").ToList();
        Assert.Equal(noArtist.Count, noArtist.Distinct().Count());
        // an artist-only cleanup still falls back to the title alone when both artist-filtered searches miss
        Assert.Contains(("Song", ""), LyricsService.Queries("Song", "A/B"));
    }

    [Fact]
    public async Task ASimplifiedTitleIsSearchedInTraditionalWhenLrclibHasOnlyThat()
    {
        // LRCLIB holds the song in Traditional script: the Simplified searches miss, then the Traditional form is tried
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            return q.Contains("track_name=頭髮", StringComparison.Ordinal) && q.Contains("artist_name=周杰倫", StringComparison.Ordinal)
                ? Json(SearchHit)
                : Json("[]");
        });
        using var lyrics = new LyricsService(Config("lyrics", traditional: true), NullLogger<LyricsService>.Instance, lrclib);
        var result = await Ask(lyrics, Track("头发", "周杰伦"));
        Assert.Equal("ok", result.Status);
        Assert.Equal("头发", result.Title);
        Assert.Equal("周杰伦", result.Artist);
        Assert.Contains(lrclib.Asked, a => Uri.UnescapeDataString(a).Contains("track_name=頭髮"));
        Assert.Contains(lrclib.Asked, a => Uri.UnescapeDataString(a).Contains("artist_name=周杰倫"));
    }

    [Fact]
    public async Task TraditionalSearchesAreOffUntilTheWidgetTurnsThemOn()
    {
        // the option is off by default: the Simplified searches miss and nothing in Traditional is asked
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            return q.Contains("track_name=頭髮", StringComparison.Ordinal) ? Json(SearchHit) : Json("[]");
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("notfound", (await Ask(lyrics, Track("头发", "周杰伦"))).Status);
        Assert.DoesNotContain(lrclib.Asked, a => Uri.UnescapeDataString(a).Contains("頭髮"));
    }

    [Fact]
    public async Task TraditionalSearchesFollowTheMediaWidgetsOwnOptions()
    {
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            return q.Contains("track_name=頭髮", StringComparison.Ordinal) ? Json(SearchHit) : Json("[]");
        });
        using var lyrics = new LyricsService(Config("media", traditional: true), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("ok", (await Ask(lyrics, Track("头发", "周杰伦"))).Status);
    }

    [Fact]
    public async Task ATraditionalAnswerDoesNotServeAWidgetWithTheOptionOff()
    {
        // the same song asked with the option on, then with it off: the cache key keeps them apart
        var config = Path.Combine(_dir, "two-widgets.json");
        File.WriteAllText(config, """{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"on","type":"lyrics","x":0,"y":0,"w":6,"h":4,"options":{"lookup":true,"traditional":true}},{"id":"off","type":"lyrics","x":6,"y":0,"w":6,"h":4,"options":{"lookup":true,"traditional":false}}]}]}""");
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            return q.Contains("track_name=頭髮", StringComparison.Ordinal) ? Json(SearchHit) : Json("[]");
        });
        using var lyrics = new LyricsService(new ConfigStore(config), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("ok", (await Ask(lyrics, Track("头发", "周杰伦"), "p/on")).Status);
        Assert.Equal("notfound", (await Ask(lyrics, Track("头发", "周杰伦"), "p/off")).Status);
    }

    [Fact]
    public void ChineseFormsCoverAmbiguousAndTaiwanCharacters()
    {
        Assert.Contains("頭髮", Chinese.Traditional("头发"));
        Assert.Contains("後來", Chinese.Traditional("后来"));
        Assert.Contains("裡面", Chinese.Traditional("里面"));
        Assert.Contains("看著", Chinese.Traditional("看着"));
        Assert.Equal(["Song"], Chinese.Traditional("Song"));
    }

    [Fact]
    public async Task TraditionalFormsAreNotAskedForOtherLanguages()
    {
        // nothing in "Song" or "Artist" changes, so no extra request is made on a miss
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("notfound", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Single(lrclib.Asked);
    }

    [Fact]
    public async Task ATitleWithBracketedExtrasIsSearchedWithoutThem()
    {
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            return q.Contains("track_name=secret base ~君がくれたもの~", StringComparison.Ordinal)
                && !q.Contains("(秘密基地", StringComparison.Ordinal)
                ? Json("""[{"id":1,"trackName":"secret base ~君がくれたもの~","artistName":"茅野愛衣","duration":352,"instrumental":false,"syncedLyrics":"[00:01.00] one"}]""")
                : Json("[]");
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var result = await Ask(lyrics, Track(
            "secret base ~君がくれたもの~ (秘密基地 ~你所给予之物~) (10 years after Ver.)",
            "茅野愛衣 (かやの あい)/戸松遥 (とまつ はるか)", durMs: 352_504));
        Assert.Equal("ok", result.Status);
        Assert.StartsWith("[00:01.00]", result.Synced);
        Assert.True(lrclib.Asked.Count is > 1 and <= 5, $"asked {lrclib.Asked.Count} times");
    }

    [Fact]
    public void TheSearchPrefersTheSameSongToABetterFormatAndSkipsNonObjects()
    {
        // the search matches keywords: a timed "Coming Home" must not beat a plain "Home" by the same artist
        using var doc = JsonDocument.Parse("""
            [null, 7,
             {"trackName":"Coming Home","artistName":"Example Band","duration":200,"syncedLyrics":"[00:01.00] other song"},
             {"trackName":"Home","artistName":"Example Band","duration":201,"plainLyrics":"this song"}]
            """);
        var best = LyricsService.Best(doc.RootElement, 200, "Home", "Example Band");
        Assert.Equal("this song", best?.Plain);
        Assert.Null(best?.Synced);
    }

    [Fact]
    public void AVideoLongerThanTheSongStillGetsLyricsFromTheWiderWindow()
    {
        // a YouTube upload is the song plus its intro and credits, so its length is rarely the one LRCLIB recorded
        using var doc = JsonDocument.Parse("""
            [{"trackName":"Song","artistName":"Artist","duration":263,"syncedLyrics":"[00:01.00] wide"}]
            """);
        var best = LyricsService.Best(doc.RootElement, 279, "Song", "Artist");
        Assert.Equal("[00:01.00] wide", best?.Synced);
    }

    [Fact]
    public void TheExactWindowStillBeatsTheWiderOne()
    {
        using var doc = JsonDocument.Parse("""
            [{"trackName":"Song","artistName":"Artist","duration":215,"syncedLyrics":"[00:01.00] wide"},
             {"trackName":"Song","artistName":"Artist","duration":200,"plainLyrics":"exact"}]
            """);
        var best = LyricsService.Best(doc.RootElement, 200, "Song", "Artist");
        Assert.Equal("exact", best?.Plain);
        Assert.Null(best?.Synced);
    }

    [Fact]
    public void NothingIsTakenFromARecordingMuchFurtherAway()
    {
        // 172 s is another cut, not the same video with an intro: its line timings would not fit
        using var doc = JsonDocument.Parse("""
            [{"trackName":"Song","artistName":"Artist","duration":172,"syncedLyrics":"[00:01.00] other cut"}]
            """);
        Assert.Null(LyricsService.Best(doc.RootElement, 200, "Song", "Artist"));
    }

    [Fact]
    public async Task AnErrorIsReportedAndNotRememberedForLong()
    {
        long now = 0;
        var calls = 0;
        var lrclib = new Lrclib(_ => { calls++; return Json("oops", HttpStatusCode.InternalServerError); });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Equal(1, calls);
        now += 61_000;
        await Ask(lyrics, Track("Song", "Artist"));
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("", "https://lrclib.net")]
    [InlineData(null, "https://lrclib.net")]
    [InlineData(" https://lyrics.example.com/ ", "https://lyrics.example.com")]
    [InlineData("https://lyrics.example.com:8443/lrc/", "https://lyrics.example.com:8443/lrc")]
    [InlineData("https://lyrics.example.com/api/", "https://lyrics.example.com")]
    [InlineData("http://lyrics.example.com", null)]
    [InlineData("http://192.168.1.5:3300", null)]
    [InlineData("https://me:secret@lyrics.example.com", null)]
    [InlineData("https://lyrics.example.com/?key=1", null)]
    [InlineData("https://lyrics.example.com/#x", null)]
    [InlineData("lyrics.example.com", null)]
    [InlineData("file:///C:/lyrics", null)]
    public void OnlyAnHttpsAddressIsAServer(string? setting, string? server) => Assert.Equal(server, LyricsService.ServerOf(setting));

    /// <summary>A config with the lookup on and <paramref name="server"/> as the user's own server, saved again on change.</summary>
    private ConfigStore WithServer(string server)
    {
        var config = Config("lyrics");
        SetServer(config, server);
        return config;
    }

    private static void SetServer(ConfigStore config, string server) => Assert.Null(config.Save($$$"""
        {"lyrics":{"server":"{{{server}}}"},"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"lyrics","x":0,"y":0,"w":6,"h":4,"options":{"lookup":true}}]}]}
        """));

    [Fact]
    public async Task TheUsersOwnServerIsAskedInsteadOfLrclib()
    {
        var asked = new List<string>();
        var handler = new Lrclib(req =>
        {
            asked.Add(req.RequestUri!.GetLeftPart(UriPartial.Path));
            return req.RequestUri.AbsolutePath.EndsWith("/api/get") ? Json("{}", HttpStatusCode.NotFound)
                : Json("""[{"trackName":"Song","artistName":"Artist","duration":200,"syncedLyrics":"[00:01.00] a","plainLyrics":"a"}]""");
        });
        using var lyrics = new LyricsService(WithServer("https://lyrics.example.com/lrc/"), NullLogger<LyricsService>.Instance, handler);
        var result = await Ask(lyrics, Track("Song", "Artist", "Album"));
        Assert.Equal("ok", result.Status);
        Assert.Equal("server", result.Source);
        Assert.Equal(["https://lyrics.example.com/lrc/api/get", "https://lyrics.example.com/lrc/api/search"], asked);
    }

    [Fact]
    public async Task AnAddressThatCannotBeUsedAsksNobody()
    {
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(WithServer("http://lyrics.example.com"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Empty(lrclib.Asked);
    }

    [Fact]
    public async Task AnotherServerStartsWithoutTheAnswersAndThePauseOfTheOneBefore()
    {
        var hosts = new List<string>();
        var handler = new Lrclib(req =>
        {
            hosts.Add(req.RequestUri!.Host);
            return req.RequestUri.Host == "lrclib.net" ? Json("oops", HttpStatusCode.InternalServerError) : Json("[]");
        });
        var config = WithServer("");
        using var lyrics = new LyricsService(config, NullLogger<LyricsService>.Instance, handler, () => 0);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        SetServer(config, "https://lyrics.example.com");
        Assert.Equal("notfound", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Equal(["lrclib.net", "lyrics.example.com"], hosts);
        SetServer(config, ""); // and its pause still stands when it is chosen again
        Assert.Equal("error", (await Ask(lyrics, Track("Another", "Artist"))).Status);
        Assert.Equal(2, hosts.Count);
    }

    [Fact]
    public async Task ServersThatDifferInTheCaseOfTheirPathKeepTheirAnswersApart()
    {
        var lrclib = new Lrclib(_ => Json("[]"));
        var config = WithServer("https://lyrics.example.com/A");
        using var lyrics = new LyricsService(config, NullLogger<LyricsService>.Instance, lrclib);
        await Ask(lyrics, Track("Song", "Artist"));
        SetServer(config, "https://lyrics.example.com/a");
        await Ask(lyrics, Track("Song", "Artist"));
        Assert.Equal(["/A/api/search", "/a/api/search"], lrclib.Asked.Select(a => a.Split('?')[0]));
    }

    [Fact]
    public async Task AnAddressThatIsTooLongIsNotCutIntoAUsableOne()
    {
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(WithServer("https://lyrics.example.com/".PadRight(300, 'a') + "?x=1"), NullLogger<LyricsService>.Instance, lrclib);
        Assert.Equal("error", (await Ask(lyrics, Track("Song", "Artist"))).Status);
        Assert.Empty(lrclib.Asked);
    }

    [Fact]
    public async Task AServerChangedDuringALookupGetsNoFurtherRequest()
    {
        var hosts = new List<string>();
        ConfigStore config = WithServer("https://old.example.com");
        var handler = new Lrclib(req =>
        {
            hosts.Add(req.RequestUri!.Host);
            SetServer(config, "https://new.example.com");
            return Json("{}", HttpStatusCode.NotFound); // the exact lookup: a search would follow
        });
        using var lyrics = new LyricsService(config, NullLogger<LyricsService>.Instance, handler);
        await Ask(lyrics, Track("Song", "Artist", "Album"));
        Assert.Equal(["old.example.com"], hosts);
    }

    [Fact]
    public void InstrumentalTracksCountAsFound()
    {
        using var doc = JsonDocument.Parse("""{"instrumental":true,"plainLyrics":null,"syncedLyrics":null}""");
        var result = LyricsService.FromEntry(doc.RootElement)!;
        Assert.True(result.Instrumental);
        Assert.Null(result.Synced);
    }

    [Theory]
    [InlineData("Song", "Artist", "Song", "Artist")]
    [InlineData("Artist - Song (Official Music Video)", "ArtistVEVO", "Song", "Artist")]
    // #551: a VEVO channel writes a multi-word name without spaces
    [InlineData("Tan Bionica - Obsesionario En La Mayor", "TanBionicaVEVO", "Obsesionario En La Mayor", "Tan Bionica")]
    [InlineData("Other Band - Song", "TanBionicaVEVO", "Other Band - Song", "TanBionica")]
    [InlineData("The Band - Song", "TheBanditVEVO", "The Band - Song", "TheBandit")]
    [InlineData("Artist - Song [Lyrics]", "", "Song", "Artist")]
    [InlineData("Song - Remastered 2011", "The Beatles", "Song - Remastered 2011", "The Beatles")]
    [InlineData("Song (Live)", "Band - Topic", "Song (Live)", "Band")]
    // a YouTube upload puts the show, the album or the featured artist after the song
    [InlineData("Wren Evans - Thích Em Hơi Nhiều | NỔ The Album", "Wren Evans Official", "Thích Em Hơi Nhiều", "Wren Evans")]
    [InlineData("Song | Live at Lab Radar | Zlab", "Artist", "Song", "Artist")]
    [InlineData("Song ｜ Album", "Artist", "Song", "Artist")]
    [InlineData("| Song", "Artist", "| Song", "Artist")]
    [InlineData(" | Song", "Artist", "| Song", "Artist")]
    [InlineData(" ｜ Song", "Artist", "｜ Song", "Artist")]
    [InlineData("Song (ft. Itsnk)", "Artist", "Song", "Artist")]
    [InlineData("Song (feat. A, B) [Official Audio]", "Artist", "Song", "Artist")]
    public void TitlesAreCleanedForTheSearch(string title, string artist, string expectedTitle, string expectedArtist)
    {
        var (t, a) = LyricsService.CleanQuery(title, artist);
        Assert.Equal(expectedTitle, t);
        Assert.Equal(expectedArtist, a);
    }

    [Fact]
    public async Task EachWidgetDecidesForItself()
    {
        var path = Path.Combine(_dir, "two.json");
        File.WriteAllText(path, """
            {"pages":[{"id":"p","title":"P","enabled":true,"widgets":[
              {"id":"on","type":"lyrics","x":0,"y":0,"w":6,"h":4,"options":{"lookup":true}},
              {"id":"off","type":"lyrics","x":6,"y":0,"w":6,"h":4,"options":{"lookup":false}},
              {"id":"plain","type":"lyrics","x":0,"y":4,"w":6,"h":4}]},
              {"id":"q","title":"Q","enabled":false,"widgets":[
              {"id":"on","type":"lyrics","x":0,"y":0,"w":6,"h":4,"options":{"lookup":true}}]}]}
            """);
        var lrclib = new Lrclib(_ => Json("[]"));
        using var lyrics = new LyricsService(new ConfigStore(path), NullLogger<LyricsService>.Instance, lrclib);

        // another widget with the lookup on does not make this one ask LRCLIB
        foreach (var widget in new[] { "p/off", "q/on", "p/missing", "p", "", null })
            Assert.Equal("off", (await Ask(lyrics, Track("Song", "Artist"), widget)).Status);
        Assert.Empty(lrclib.Asked);

        Assert.Equal("notfound", (await Ask(lyrics, Track("Song", "Artist"), "p/on")).Status);
        Assert.Single(lrclib.Asked);
        // a widget whose settings don't mention the option has it off (the catalog's default)
        Assert.False(lyrics.Wanted(null, "p/plain"));
        Assert.Equal("off", (await Ask(lyrics, Track("Other", "Artist"), "p/plain")).Status);
        Assert.Single(lrclib.Asked);
        Assert.True(lyrics.Wanted(null, "p/on"));
    }

    [Fact]
    public void AMediaWidgetWithItsLyricsOptionIsWanted()
    {
        var path = Path.Combine(_dir, "media.json");
        File.WriteAllText(path, """
            {"pages":[{"id":"p","title":"P","enabled":true,"widgets":[
              {"id":"on","type":"media","x":0,"y":0,"w":6,"h":4,"options":{"lyrics":true}},
              {"id":"off","type":"media","x":6,"y":0,"w":6,"h":4,"options":{"lyrics":false}},
              {"id":"plain","type":"media","x":0,"y":4,"w":6,"h":4}]}]}
            """);
        using var lyrics = new LyricsService(new ConfigStore(path), NullLogger<LyricsService>.Instance,
            new Lrclib(_ => Json("[]")));

        Assert.True(lyrics.Wanted(null, "p/on"));
        Assert.False(lyrics.Wanted(null, "p/off"));
        Assert.False(lyrics.Wanted(null, "p/plain"));
        Assert.False(lyrics.Wanted(null, "p/missing"));
    }

    [Fact]
    public async Task AMediaWidgetReachesTheSearchFallback()
    {
        var path = Path.Combine(_dir, "media-fallback.json");
        File.WriteAllText(path, """
            {"pages":[{"id":"p","title":"P","enabled":true,"widgets":[
              {"id":"w","type":"media","x":0,"y":0,"w":6,"h":4,"options":{"lyrics":true}}]}]}
            """);
        var lrclib = new Lrclib(req => req.RequestUri!.AbsolutePath == "/api/get"
            ? Json("""{"code":404,"name":"TrackNotFound"}""", HttpStatusCode.NotFound)
            : Json("""[{"id":1,"duration":200,"instrumental":false,"plainLyrics":"plain","syncedLyrics":"[00:01.00] found"}]"""));
        using var lyrics = new LyricsService(new ConfigStore(path), NullLogger<LyricsService>.Instance, lrclib);

        // the exact lookup missed: with only a media widget wanting lyrics, the fallback search still runs
        var result = await Ask(lyrics, Track("Song", "Artist"));
        Assert.Equal("ok", result.Status);
        Assert.Equal("[00:01.00] found", result.Synced);
        Assert.Contains(lrclib.Asked, q => q.StartsWith("/api/search?"));
    }

    [Fact]
    public async Task FailuresInARowKeepLrclibAloneForLongerEachTime()
    {
        long now = 0;
        var lrclib = new Lrclib(_ => Json("oops", HttpStatusCode.ServiceUnavailable));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);

        Assert.Equal("error", (await Ask(lyrics, Track("A", "Artist"))).Status);
        Assert.Single(lrclib.Asked);
        // during the back-off, another song does not reach LRCLIB either
        Assert.Equal("error", (await Ask(lyrics, Track("B", "Artist"))).Status);
        Assert.Single(lrclib.Asked);

        now = LyricsService.FirstBackoffMs + 1;
        Assert.Equal("error", (await Ask(lyrics, Track("A", "Artist"))).Status);
        Assert.Equal(2, lrclib.Asked.Count);
        // the second failure in a row doubles the wait
        now += LyricsService.FirstBackoffMs + 1;
        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(2, lrclib.Asked.Count);
        now += LyricsService.FirstBackoffMs + 1;
        await Ask(lyrics, Track("D", "Artist"));
        Assert.Equal(3, lrclib.Asked.Count);
    }

    [Fact]
    public async Task AnUnreachableLrclibIsLeftAloneForAShorterWhileThanARefusal()
    {
        // a timeout or a lost connection is not a request to slow down: a slow route often works on the next try (#2111)
        long now = 0;
        var lrclib = new Lrclib(_ => throw new HttpRequestException("connection reset"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);

        Assert.Equal("error", (await Ask(lyrics, Track("A", "Artist"))).Status);
        Assert.Single(lrclib.Asked);
        now = LyricsService.FirstNetworkBackoffMs - 1;
        await Ask(lyrics, Track("B", "Artist"));
        Assert.Single(lrclib.Asked);
        now = LyricsService.FirstNetworkBackoffMs + 1;
        await Ask(lyrics, Track("B", "Artist"));
        Assert.Equal(2, lrclib.Asked.Count);
        // failures in a row still wait longer each time, up to a few minutes rather than half an hour
        Assert.True(LyricsService.FirstNetworkBackoffMs < LyricsService.FirstBackoffMs);
        Assert.True(LyricsService.MaxNetworkBackoffMs < LyricsService.MaxBackoffMs);
        now += 2 * LyricsService.FirstNetworkBackoffMs - 1;
        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(2, lrclib.Asked.Count);
        now += 2;
        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(3, lrclib.Asked.Count);
    }

    [Fact]
    public void ASlowAnswerHasTwentySecondsToArrive() => Assert.Equal(TimeSpan.FromSeconds(20), LyricsService.RequestTimeout);

    [Fact]
    public async Task RetryAfterFromLrclibIsHonoured()
    {
        long now = 0;
        var lrclib = new Lrclib(_ =>
        {
            var res = Json("""{"message":"slow down"}""", HttpStatusCode.TooManyRequests);
            res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
            return res;
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        Assert.Equal("error", (await Ask(lyrics, Track("A", "Artist"))).Status);
        now = 9 * 60_000;
        await Ask(lyrics, Track("B", "Artist"));
        Assert.Single(lrclib.Asked);
        now = 10 * 60_000 + 1;
        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(2, lrclib.Asked.Count);
    }

    [Fact]
    public async Task ASuccessEndsTheBackOff()
    {
        long now = 0;
        var down = true;
        var lrclib = new Lrclib(_ => down ? Json("oops", HttpStatusCode.BadGateway) : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        await Ask(lyrics, Track("A", "Artist"));
        down = false;
        now = LyricsService.FirstBackoffMs + 1;
        Assert.Equal("notfound", (await Ask(lyrics, Track("B", "Artist"))).Status);
        // the next failure waits the first step again, not twice as long
        down = true;
        await Ask(lyrics, Track("C", "Artist"));
        now += LyricsService.FirstBackoffMs + 1;
        await Ask(lyrics, Track("D", "Artist"));
        Assert.Equal(4, lrclib.Asked.Count);
    }

    [Fact]
    public async Task PhonesAskingAtOnceShareOneLookup()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        var lrclib = new SlowLrclib(async _ =>
        {
            Interlocked.Increment(ref asked);
            await release.Task;
            return Json("[]");
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);

        var asks = Enumerable.Range(0, 20).Select(_ => Task.Run(() => Ask(lyrics, Track("Song", "Artist")))).ToArray();
        // a phone that gives up stops waiting, without cancelling the lookup the others wait for
        using var gaveUp = new CancellationTokenSource();
        var impatient = lyrics.ForAsync(Track("Song", "Artist"), null, "p/w", gaveUp.Token);
        await Task.Delay(200);
        gaveUp.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);

        release.SetResult();
        var results = await Task.WhenAll(asks);
        Assert.All(results, r => Assert.Equal("notfound", r.Status));
        Assert.Equal(1, Volatile.Read(ref asked));
    }

    [Fact]
    public async Task ARetryAfterLongerThanTheBackOffIsHonouredInFull()
    {
        long now = 0;
        var lrclib = new Lrclib(_ =>
        {
            var res = Json("""{"message":"come back tomorrow"}""", HttpStatusCode.TooManyRequests);
            res.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(24));
            return res;
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        await Ask(lyrics, Track("A", "Artist"));
        now = 23 * 3600_000L;
        await Ask(lyrics, Track("B", "Artist"));
        Assert.Single(lrclib.Asked);
        now = 24 * 3600_000L + 1;
        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(2, lrclib.Asked.Count);
    }

    [Fact]
    public async Task TwoFailuresAtOnceKeepTheLongerWait()
    {
        long now = 0;
        var gates = new Dictionary<string, TaskCompletionSource<HttpResponseMessage>>
        {
            ["A"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["B"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var asked = new List<string>();
        var lrclib = new SlowLrclib(req =>
        {
            lock (asked) asked.Add(req.RequestUri!.Query);
            return gates[req.RequestUri!.Query.Contains("track_name=A") ? "A" : "B"].Task;
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);

        // both lookups are under way before either fails
        var a = Ask(lyrics, Track("A", "Artist"));
        var b = Ask(lyrics, Track("B", "Artist"));
        for (var waited = 0; ; waited += 10)
        {
            lock (asked) if (asked.Count == 2) break;
            Assert.True(waited < 5000, "both requests should reach LRCLIB");
            await Task.Delay(10);
        }
        var slowDown = Json("{}", HttpStatusCode.TooManyRequests);
        slowDown.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
        gates["A"].SetResult(slowDown);
        Assert.Equal("error", (await a).Status);
        gates["B"].SetResult(Json("oops", HttpStatusCode.ServiceUnavailable)); // a later failure with a shorter back-off
        Assert.Equal("error", (await b).Status);

        // the 10 minutes LRCLIB asked for still stand: another song five minutes later is not asked for
        now = 5 * 60_000;
        Assert.Equal("error", (await Ask(lyrics, Track("C", "Artist"))).Status);
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public async Task TheSearchFallbackWaitsOutABackOffStartedMeanwhile()
    {
        long now = 0;
        var exact = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tooMany = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new List<string>();
        var lrclib = new SlowLrclib(req =>
        {
            int n;
            lock (asked)
            {
                asked.Add(req.RequestUri!.PathAndQuery);
                n = asked.Count(q => q.StartsWith("/api/get"));
            }
            // the first exact match waits for the test; later ones answer at once, each with its own response
            if (req.RequestUri!.AbsolutePath == "/api/get") return n == 1 ? exact.Task : Task.FromResult(Json("""{"code":404}""", HttpStatusCode.NotFound));
            return req.RequestUri!.Query.Contains("track_name=A") ? tooMany.Task : Task.FromResult(Json("[]"));
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);

        // B's exact match is under way when A is told to slow down for 10 minutes
        var b = Ask(lyrics, Track("B", "Artist", "Album"));
        var a = Ask(lyrics, Track("A", "Artist"));
        for (var waited = 0; ; waited += 10)
        {
            lock (asked) if (asked.Count == 2) break;
            Assert.True(waited < 5000, "both requests should reach LRCLIB");
            await Task.Delay(10);
        }
        var slowDown = Json("{}", HttpStatusCode.TooManyRequests);
        slowDown.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
        tooMany.SetResult(slowDown);
        Assert.Equal("error", (await a).Status);

        // B's exact match is not found: its search would be a second request during the back-off, so it waits
        exact.SetResult(Json("""{"code":404}""", HttpStatusCode.NotFound));
        Assert.Equal("error", (await b).Status);
        Assert.DoesNotContain(asked, q => q.StartsWith("/api/search?track_name=B"));
        Assert.Equal(2, asked.Count);

        // after the back-off, B is looked up again, search included
        now = 10 * 60_000 + 1;
        Assert.Equal("notfound", (await Ask(lyrics, Track("B", "Artist", "Album"))).Status);
        Assert.Contains(asked, q => q.StartsWith("/api/search?track_name=B"));
    }

    [Fact]
    public async Task ExpiredAnswersAreDroppedFromMemory()
    {
        long now = 0;
        // B is found (kept 6 h), A and C are not (30 min)
        var lrclib = new Lrclib(req => req.RequestUri!.Query.Contains("track_name=B")
            ? Json("""[{"id":1,"duration":200,"instrumental":false,"plainLyrics":"b","syncedLyrics":"[00:01.00] b"}]""")
            : Json("[]"));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        await Ask(lyrics, Track("A", "Artist"));
        await Ask(lyrics, Track("B", "Artist"));
        Assert.Equal(2, lyrics.CachedSongs);

        // A's miss has expired; asking for B, answered from memory, already drops it
        now = 31 * 60_000;
        Assert.Equal("ok", (await Ask(lyrics, Track("B", "Artist"))).Status);
        Assert.Equal(1, lyrics.CachedSongs);
        Assert.Equal(2, lrclib.Asked.Count); // B came from memory

        await Ask(lyrics, Track("C", "Artist"));
        Assert.Equal(2, lyrics.CachedSongs);
    }

    private const string WideCut = """[{"trackName":"Song (Live)","artistName":"Artist","duration":215,"syncedLyrics":"[00:01.00] wide"}]""";

    [Fact]
    public async Task ALaterSearchWithinFiveSecondsBeatsAnEarlierOneWithinTwenty()
    {
        // "Song (Live)" is searched as named, then without the bracketed note: the first search finds a cut 15 s longer,
        // the second the song 2 s off. The closer one wins; before, the first search's 15 s match ended the lookup.
        var lrclib = new Lrclib(req => Json(Uri.UnescapeDataString(req.RequestUri!.Query).Contains("track_name=Song (Live)", StringComparison.Ordinal)
            ? WideCut
            : """[{"trackName":"Song","artistName":"Artist","duration":202,"syncedLyrics":"[00:01.00] tight"}]"""));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var found = await Ask(lyrics, Track("Song (Live)", "Artist"));
        Assert.Equal("ok", found.Status);
        Assert.Contains("tight", found.Synced);
        Assert.Equal(2, lrclib.Asked.Count);
    }

    [Fact]
    public async Task TheTitleAloneDoesNotTradeTheArtistsMatchForAnotherArtistsSong()
    {
        // the artist's searches find only the cut 15 s longer; the title alone would find another artist's song of the
        // same name 1 s off, so it is not asked and the artist's match stands
        var lrclib = new Lrclib(req =>
        {
            var q = Uri.UnescapeDataString(req.RequestUri!.Query);
            if (!q.Contains("artist_name=", StringComparison.Ordinal))
                return Json("""[{"trackName":"Song","artistName":"Someone Else","duration":201,"syncedLyrics":"[00:01.00] other"}]""");
            return Json(q.Contains("track_name=Song (Live)", StringComparison.Ordinal) ? WideCut : "[]");
        });
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib);
        var found = await Ask(lyrics, Track("Song (Live)", "Artist"));
        Assert.Contains("wide", found.Synced);
        Assert.Equal(2, lrclib.Asked.Count);
        Assert.All(lrclib.Asked, a => Assert.Contains("artist_name=", a, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALaterSearchThatFailsKeepsTheMatchFoundAndStillStartsTheBackOff()
    {
        long now = 0;
        var lrclib = new Lrclib(req => Uri.UnescapeDataString(req.RequestUri!.Query).Contains("track_name=Song (Live)", StringComparison.Ordinal)
            ? Json(WideCut)
            : Json("""{"message":"slow down"}""", HttpStatusCode.TooManyRequests));
        using var lyrics = new LyricsService(Config("lyrics"), NullLogger<LyricsService>.Instance, lrclib, () => now);
        var found = await Ask(lyrics, Track("Song (Live)", "Artist"));
        Assert.Equal("ok", found.Status);
        Assert.Contains("wide", found.Synced);
        Assert.Equal(2, lrclib.Asked.Count);
        // the 429 still leaves LRCLIB alone: another song is not asked during the back-off
        now = LyricsService.FirstBackoffMs - 1000;
        Assert.Equal("error", (await Ask(lyrics, Track("Other", "Artist"))).Status);
        Assert.Equal(2, lrclib.Asked.Count);
        // and it still counts as a failure in a row: the next refusal waits twice as long, not the first step again
        var next = LyricsService.FirstBackoffMs + 1;
        now = next;
        Assert.Equal("error", (await Ask(lyrics, Track("Third", "Artist"))).Status);
        Assert.Equal(3, lrclib.Asked.Count);
        now = next + LyricsService.FirstBackoffMs + 1000;
        Assert.Equal("error", (await Ask(lyrics, Track("Fourth", "Artist"))).Status);
        Assert.Equal(3, lrclib.Asked.Count);
    }
}
