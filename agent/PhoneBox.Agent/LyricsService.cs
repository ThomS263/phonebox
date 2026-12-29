using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>What the Synced lyrics widget shows for the track playing now.</summary>
/// <param name="Status">ok, notfound, idle (nothing playing), off (the asking widget's lookup is turned off) or error.</param>
/// <param name="Source">"file" for the user's own .lrc file (<see cref="LyricsFiles"/>), "server" for their own LRCLIB-compatible
/// server (<see cref="LyricsConfig.Server"/>), null for LRCLIB.</param>
/// <param name="Synced">LRC text ("[mm:ss.xx] line") when LRCLIB has timed lyrics; the phone follows the position with it.</param>
/// <param name="Words">When the words of the timed lines are sung, where the user's own file says so; null otherwise.</param>
public sealed record LyricsResult(string Status, string? Title = null, string? Artist = null, string? Synced = null,
    string? Plain = null, bool Instrumental = false, string? Source = null, IReadOnlyList<LyricWords>? Words = null);

/// <summary>The word times of the line that starts at <paramref name="At"/> (ms). Its pieces joined are the line's text; an
/// empty last piece is where the line ends.</summary>
public sealed record LyricWords(long At, IReadOnlyList<LyricPiece> Pieces);
/// <summary>A piece of a line, one word or a syllable of one with the space after it, and when it starts (ms).</summary>
public sealed record LyricPiece(long At, string Text);

/// <summary>
/// Lyrics from LRCLIB (https://lrclib.net), a free and open lyrics database that needs no account or key. The agent asks
/// it, not the phone, and only for a Synced lyrics widget on an enabled page whose "Look up lyrics on LRCLIB" is turned on
/// (off by default, per widget) or a media widget with its "Look up lyrics on LRCLIB" option on; it
/// sends the title, artist, album and length of the track playing now, nothing else. Answers are kept in memory only
/// (a found track for 6 hours, a miss for 30 minutes, at most <see cref="CacheSize"/> songs), so a song is looked up
/// once however often the phones ask. After a failure no request goes to LRCLIB for a while, longer after each failure
/// in a row (from <see cref="FirstBackoffMs"/> to <see cref="MaxBackoffMs"/>), or as long as its Retry-After asks; when
/// LRCLIB could not be reached at all, a shorter while (<see cref="FirstNetworkBackoffMs"/> to <see cref="MaxNetworkBackoffMs"/>).
/// With an address of the user's own (<see cref="LyricsConfig.Server"/>) that server is asked the same way, and lrclib.net never.
/// </summary>
public sealed partial class LyricsService : IDisposable
{
    public const string Host = "https://lrclib.net";
    internal const int CacheSize = 100;
    internal const int ServerMax = 300; // characters of the user's own server address
    /// <summary>How many Traditional Chinese forms of the searches are tried at most for one track.</summary>
    private const int TraditionalQueryLimit = 12;
    internal const long FirstBackoffMs = 60_000, MaxBackoffMs = 30 * 60_000;
    /// <summary>
    /// The pause after LRCLIB could not be reached at all (a timeout, a lost connection): shorter than after a refusal,
    /// because nothing asked PhoneBox to slow down and a slow route often works again on the next try (#2111).
    /// </summary>
    internal const long FirstNetworkBackoffMs = 15_000, MaxNetworkBackoffMs = 5 * 60_000;
    /// <summary>How long one request may take: a search answer can still be arriving after 10 s on a slow route (#2111).</summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    private readonly ConfigStore _config;
    private readonly ILogger<LyricsService> _log;
    private readonly HttpClient _http;
    private readonly Func<long> _clock;
    private readonly LyricsFiles _files = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (LyricsResult Result, long Until)> _cache = [];
    private readonly Dictionary<string, Task<LyricsResult>> _pending = []; // the lookup under way per song, under _gate
    // per server, after a failure: how many in a row, and no request before this (clock ms)
    private readonly Dictionary<string, (int Failures, long QuietUntil)> _pauses = [];

    public LyricsService(ConfigStore config, ILogger<LyricsService> log, HttpMessageHandler? handler = null, Func<long>? clock = null)
    {
        _config = config;
        _log = log;
        _clock = clock ?? (() => Environment.TickCount64);
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10), AllowAutoRedirect = false,
            // a search answer is mostly lyrics text: compressed, it is about a tenth of the size
            AutomaticDecompression = DecompressionMethods.All,
        })
        {
            Timeout = RequestTimeout,
            MaxResponseContentBufferSize = 2 * 1024 * 1024, // a song's lyrics are a few KB; a search answer is a short list
        };
        // LRCLIB asks clients to say who they are
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PhoneBox/{AppPaths.Version} (+https://github.com/ersinkoc/phonebox)");
    }

    /// <summary>
    /// The lookup is per widget and off by default: <paramref name="widget"/> ("pageId/widgetId", or "pageId/stackId:cardId"
    /// for a Smart Stack card) must be a Synced lyrics widget on an enabled page this phone shows, with "Look up lyrics on
    /// LRCLIB" explicitly turned on, or a media widget with its "Look up lyrics on LRCLIB" option on. Another widget's option does not count.
    /// </summary>
    public bool Wanted(string? deviceId, string? widget) =>
        PanelWidgets.Find(_config.Get(), deviceId, widget, "lyrics")?.Bool("lookup") == true
        || PanelWidgets.Find(_config.Get(), deviceId, widget, "media")?.Bool("lyrics") == true;

    /// <summary>
    /// Whether the widget also asks for Traditional Chinese searches when the searches as the player named the track
    /// find nothing: its own option (off by default), on top of the lookup being on.
    /// </summary>
    private bool TraditionalWanted(string? deviceId, string? widget) =>
        PanelWidgets.Find(_config.Get(), deviceId, widget, "lyrics") is { } lyrics
            ? lyrics.Bool("lookup") == true && lyrics.Bool("traditional") == true
            : PanelWidgets.Find(_config.Get(), deviceId, widget, "media") is { } media
              && media.Bool("lyrics") == true && media.Bool("traditional") == true;

    /// <summary>The lyrics of the track playing now (or paused), as the asking widget shows them.</summary>
    public async Task<LyricsResult> ForAsync(MediaSnapshot? media, string? deviceId, string? widget, CancellationToken ct)
    {
        // the user's own files come first, and need no lookup: a Synced lyrics widget may use them with LRCLIB off
        var lookup = Wanted(deviceId, widget);
        var traditional = TraditionalWanted(deviceId, widget);
        var folder = LyricsFiles.Usable(_config.Get().Lyrics.Folder);
        if (!lookup && (folder is null || PanelWidgets.Find(_config.Get(), deviceId, widget, "lyrics") is null)) return new LyricsResult("off");
        if (media is null || string.IsNullOrWhiteSpace(media.Title)) return new LyricsResult("idle");
        // Apple Music for Windows puts the album after the artist ("Glocky — Northside Melodies") and leaves the album empty:
        // split before the title is cleaned (which compares the artist with the title), and keep the whole field as one
        // more search, for an artist whose own name has such a dash
        var album = media.Album?.Trim() ?? "";
        var rawArtist = media.Artist;
        string? combined = null;
        if (album.Length == 0 && SplitArtistAlbum((rawArtist ?? "").Trim()) is { } split)
        {
            combined = rawArtist!.Trim();
            (rawArtist, album) = split;
        }
        var (title, artist) = CleanQuery(media.Title, rawArtist);
        if (title.Length == 0) return new LyricsResult("idle");
        lock (_gate) Prune(_clock()); // an answer that expired goes with the next request, also one the folder answers
        // apart from LRCLIB's answers and pauses below: another widget's lookup must not answer for one that has it off
        if (folder is not null && await Task.Run(() => _files.Find(folder, title, artist), ct) is { } own) return own with { Title = title, Artist = artist };
        if (!lookup) return new LyricsResult("notfound", title, artist);
        // an address that can't be used asks nobody: falling back to lrclib.net would tell it what the user kept from it
        if (ServerOf(_config.Get().Lyrics.Server) is not { } server) return new LyricsResult("error", title, artist);
        var seconds = media.DurMs > 0 ? (int)Math.Round(media.DurMs / 1000.0) : 0;
        var key = KeyOf(server, title, artist, album, seconds, combined, traditional);
        Task<LyricsResult> task;
        lock (_gate)
        {
            var now = _clock();
            Prune(now); // an answer that expired goes now, even when this one comes from the cache
            if (_cache.TryGetValue(key, out var hit) && hit.Until > now) return hit.Result with { Title = title, Artist = artist };
            // one request per song, however many phones or widgets ask at once: the lookup is started under the lock, so
            // only one caller starts it and the others wait for that one. A finished lookup that is still listed has had
            // its answer cached (LookUp caches before it completes), and that answer has expired since: start a new one.
            if (!_pending.TryGetValue(key, out var running) || running.IsCompleted)
            {
                running = Task.Run(() => LookUp(server, title, artist, album, seconds, combined, traditional));
                _pending[key] = running;
                // forgotten once it is done (only this lookup: a newer one for the same song stays)
                _ = running.ContinueWith(done =>
                {
                    lock (_gate)
                        if (_pending.TryGetValue(key, out var listed) && listed == done) _pending.Remove(key);
                }, TaskScheduler.Default);
            }
            task = running;
        }
        // a phone that gives up stops waiting; the lookup itself is not cancelled, the others still get it
        var result = await task.WaitAsync(ct);
        return result with { Title = title, Artist = artist };
    }

    private async Task<LyricsResult> LookUp(string server, string title, string artist, string album, int seconds, string? combined, bool traditional)
    {
        LyricsResult result;
        long keep;
        // LRCLIB failed a moment ago: no request until the back-off is over; the song is asked again after it
        if (PausedFor(server) is > 0 and var quiet) return Remember(server, title, artist, album, seconds, new LyricsResult("error"), quiet, combined, traditional);
        try
        {
            // set when a search failed (or a back-off began) after a match was found: that match is the answer, but the
            // failures in a row keep counting, so the next one waits longer
            var failed = new StrongBox<bool>();
            result = await Fetch(server, title, artist, album, seconds, combined, traditional, failed);
            keep = result.Status switch { "ok" => 6 * 3600_000L, "off" => 0, _ => 30 * 60_000L };
            if (server != Host) result = result with { Source = "server" };
            if (!failed.Value) lock (_gate) if (_pauses.TryGetValue(server, out var p)) _pauses[server] = (0, p.QuietUntil); // a pause another lookup began stands
        }
        catch (LrclibPausedException paused)
        {
            // another lookup failed while this one was under way: wait for the same back-off, without counting a failure
            result = new LyricsResult("error");
            keep = paused.LeftMs;
        }
        catch (Exception ex)
        {
            // a warning, so agent.log says why (the back-off below keeps it rare); no track names in it
            _log.LogWarning("lyrics: LRCLIB lookup failed: {Msg} ({Cause})", ex.Message, ex.GetBaseException().Message);
            result = new LyricsResult("error");
            keep = BackOff(server, ex);
        }
        return Remember(server, title, artist, album, seconds, result, keep, combined, traditional);
    }

    /// <summary>
    /// Where lyrics are asked for: lrclib.net while the setting is empty, else the user's own server, without a slash or
    /// the "/api" of its requests at the end (it may be in a folder of a site). Only an https address without a user name, a query or a fragment; null
    /// for anything else.
    /// </summary>
    internal static string? ServerOf(string? setting)
    {
        var s = (setting ?? "").Trim();
        if (s.Length == 0) return Host;
        if (s.Length > ServerMax) return null;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Length > 0
            && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0
            ? ApiFolder().Replace(u.GetLeftPart(UriPartial.Path), "") : null;
    }

    [GeneratedRegex("(/api)?/*$", RegexOptions.IgnoreCase)]
    private static partial Regex ApiFolder();

    /// <summary>Counts a failure and leaves LRCLIB alone for a while; returns how long (ms).</summary>
    private long BackOff(string server, Exception ex)
    {
        lock (_gate)
        {
            // after a refusal (an HTTP error answer) 1, 2, 4… minutes for failures in a row, at most 30, longer when LRCLIB's
            // Retry-After asks for it; when LRCLIB could not be reached at all, 15, 30, 60… seconds, at most 5 minutes
            var (before, until) = _pauses.GetValueOrDefault(server);
            var failures = Math.Min(before + 1, 16);
            var unreachable = ex is OperationCanceledException || (ex is HttpRequestException && ex is not LrclibRefusedException);
            var (first, max) = unreachable ? (FirstNetworkBackoffMs, MaxNetworkBackoffMs) : (FirstBackoffMs, MaxBackoffMs);
            var keep = Math.Min(first << (failures - 1), max);
            if (ex is LrclibRefusedException { RetryAfter: { } wait }) keep = Math.Max((long)wait.TotalMilliseconds, keep);
            // two lookups failing at once: the longer wait (an earlier Retry-After, say) stands
            _pauses[server] = (failures, Math.Max(until, _clock() + keep));
            return keep;
        }
    }

    /// <summary>How many answers are held now (tests: expired ones are dropped).</summary>
    internal int CachedSongs
    {
        get { lock (_gate) return _cache.Count; }
    }

    /// <summary>How long LRCLIB is still left alone after a failure (ms), or 0.</summary>
    private long PausedFor(string server)
    {
        lock (_gate) return Math.Max(0, _pauses.GetValueOrDefault(server).QuietUntil - _clock());
    }

    /// <summary>Drops the answers that are no longer valid (call with <see cref="_gate"/> held).</summary>
    private void Prune(long now)
    {
        foreach (var gone in _cache.Where(kv => kv.Value.Until <= now).Select(kv => kv.Key).ToList()) _cache.Remove(gone);
    }

    /// <summary>
    /// Keeps an answer for <paramref name="keep"/> ms, at most <see cref="CacheSize"/> songs. Expired answers are dropped
    /// whenever lyrics are asked for (and here), so memory holds only answers that would still be used.
    /// </summary>
    // the whole artist field (when it was split) belongs to the key: it is one more search, so a lookup without it is another
    private static string KeyOf(string server, string title, string artist, string album, int seconds, string? combined, bool traditional = false) =>
        server + '\n' + string.Join('\n', artist, title, album, seconds, combined ?? "").ToLowerInvariant() + (traditional ? "\nzh-hant" : "");

    private LyricsResult Remember(string server, string title, string artist, string album, int seconds, LyricsResult result, long keep, string? combined = null, bool traditional = false)
    {
        var key = KeyOf(server, title, artist, album, seconds, combined, traditional);
        lock (_gate)
        {
            var now = _clock();
            Prune(now);
            if (_cache.Count >= CacheSize && !_cache.ContainsKey(key))
                foreach (var old in _cache.OrderBy(kv => kv.Value.Until).Take(_cache.Count - CacheSize + 1).Select(kv => kv.Key).ToList())
                    _cache.Remove(old);
            _cache[key] = (result, now + keep);
        }
        return result;
    }

    private async Task<LyricsResult> Fetch(string server, string title, string artist, string album, int seconds, string? combined, bool traditional, StrongBox<bool> failed)
    {
        // the address was changed since this was asked for: nothing goes to the old one
        if (ServerOf(_config.Get().Lyrics.Server) != server) throw new LrclibPausedException(0);
        // the exact match first (it needs the album and the length), then a search by title and artist
        if (album.Length > 0 && seconds is > 0 and <= 3600 && artist.Length > 0)
        {
            var url = $"{server}/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}"
                + $"&album_name={Uri.EscapeDataString(album)}&duration={seconds}";
            // an exact lookup that times out, loses the connection or meets a server error goes on to the search; a
            // refusal that asks to slow down (429, or any Retry-After) still stops here
            try
            {
                // the status line and the headers decide before the body is read: a body that breaks off after a 429
                // must not turn the refusal into a failure that goes on to the search
                using var cts = new CancellationTokenSource(_http.Timeout);
                using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                // the header itself counts, whatever the status: a Retry-After of 0 or a past date is still a request to
                // slow down; other answers below 500 are refusals too, except 404 (not in the database: search instead)
                if (!res.IsSuccessStatusCode
                    && (res.Headers.RetryAfter is not null || ((int)res.StatusCode < 500 && res.StatusCode != HttpStatusCode.NotFound)))
                    throw Refused(res);
                if (res.IsSuccessStatusCode)
                {
                    await res.Content.LoadIntoBufferAsync(_http.MaxResponseContentBufferSize, cts.Token);
                    using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
                    if (FromEntry(doc.RootElement) is { } exact) return exact;
                }
                else if (res.StatusCode != HttpStatusCode.NotFound)
                    _log.LogInformation("lyrics: exact lookup failed ({Msg}), trying the search", Refused(res).Message);
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException and not LrclibRefusedException)
            {
                _log.LogInformation("lyrics: exact lookup failed ({Msg}), trying the search", ex.GetBaseException().Message);
            }
        }
        // The searches, widest first: as the player named the track, then with the extra artists and the bracketed
        // extras dropped. A player often carries a translation in brackets or a version note ("(10 years after Ver.)")
        // in the title and several artists in one string; LRCLIB matches the track name as a whole, so such a title
        // finds nothing even when the song is there. An ordinary title has one query here, as before.
        // With an artist field that was split ("Artist — Album"), the whole field's searches come first, then the split artist's.
        // Each search first looks for a length within five seconds. A match only within twenty (a video's cut) is kept
        // while the later searches look for a closer one, so an earlier search's 15 s match no longer ends the lookup
        // before a later one's 3 s match.
        // After the searches as the player named the track, their Traditional Chinese forms are tried, for LRCLIB
        // entries whose titles or artists are in Traditional script while the player names them in Simplified.
        LyricsResult? wide = null;
        var queries = (combined is null ? Queries(title, artist) : Queries(title, combined).Concat(Queries(title, artist)).Distinct()).ToList();
        IEnumerable<(string Title, string Artist)> extra = traditional ? TraditionalQueries(queries) : [];
        foreach (var (queryTitle, queryArtist) in queries.Concat(extra))
        {
            // the title alone is for when the artist's searches found nothing: it must not trade the artist's match for
            // another artist's song of the same name and length (with a split artist field it comes before the split
            // artist's searches, which still run)
            if (wide is not null && queryArtist.Length == 0 && artist.Length > 0) continue;
            // a failure of another lookup may have started a back-off meanwhile: no further request during it
            if (PausedFor(server) is > 0 and var left)
            {
                failed.Value = true; // another lookup's failure: its count stands
                return wide ?? throw new LrclibPausedException(left);
            }
            // the address was changed meanwhile: nothing more goes to the old one
            if (ServerOf(_config.Get().Lyrics.Server) != server) throw new LrclibPausedException(0);
            // no widget wants lyrics any more (its option was turned off while the exact lookup ran): no further request
            if (!_config.Get().Widgets(enabledPagesOnly: true).Any(w => (w.Type == "lyrics" && w.Bool("lookup") == true) || (w.Type == "media" && w.Bool("lyrics") == true)))
                return new LyricsResult("off");
            var search = $"{server}/api/search?track_name={Uri.EscapeDataString(queryTitle)}"
                + (queryArtist.Length > 0 ? $"&artist_name={Uri.EscapeDataString(queryArtist)}" : "");
            try
            {
                using var res = await _http.GetAsync(search);
                if (!res.IsSuccessStatusCode) throw Refused(res);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (Best(doc.RootElement, seconds, queryTitle, queryArtist, wide: false) is { } hit) return hit;
                wide ??= Best(doc.RootElement, seconds, queryTitle, queryArtist);
            }
            catch (Exception ex) when (wide is not null)
            {
                // a later search failed: the back-off starts as for any failure, and the match already found is used,
                // as it was before the later searches were tried
                _log.LogWarning("lyrics: LRCLIB lookup failed: {Msg} ({Cause})", ex.Message, ex.GetBaseException().Message);
                BackOff(server, ex);
                failed.Value = true;
                return wide;
            }
        }
        return wide ?? new LyricsResult("notfound");
    }

    /// <summary>
    /// The same searches in Traditional Chinese, for LRCLIB entries whose titles or artists are in Traditional script
    /// while the player names them in Simplified; at most <see cref="TraditionalQueryLimit"/> of them, after all the
    /// original searches.
    /// </summary>
    private static IEnumerable<(string Title, string Artist)> TraditionalQueries(IReadOnlyList<(string Title, string Artist)> queries)
    {
        var seen = queries.ToHashSet();
        var added = 0;
        foreach (var (title, artist) in queries)
        {
            foreach (var pair in Chinese.Traditional(title, artist))
            {
                if (!seen.Add(pair)) continue;
                yield return pair;
                if (++added >= TraditionalQueryLimit) yield break;
            }
        }
    }

    /// <summary>
    /// The searches to try for one track, widest first: as the player named it, then with the extra artists dropped
    /// (a string like "A (…)/B (…)" names them together), then with the bracketed extras of the title dropped too
    /// ("(Chinese title)", "(10 years after Ver.)"). Duplicates are left out, so an ordinary title costs one search.
    /// </summary>
    internal static IEnumerable<(string Title, string Artist)> Queries(string title, string artist)
    {
        var first = FirstArtist(artist);
        var bare = WithoutTrailingGroups(title);
        // a title and artist as they are: one query, as before
        if (bare == title && first == artist) return [(title, artist)];
        var candidates = new List<(string Title, string Artist)> { (title, artist) };
        if (first != artist) candidates.Add((title, first));
        if (bare != title)
        {
            candidates.Add((bare, artist));
            if (first != artist) candidates.Add((bare, first));
        }
        // the title alone, tried last when the artist-filtered searches above found nothing
        candidates.Add((bare, ""));
        return candidates.Distinct();
    }

    /// <summary>The first artist of a string that names several ("A (…)/B (…)" or "A &amp; B"), without its own bracketed note.</summary>
    /// <summary>
    /// "Artist — Album" (an em dash with a space on each side, as Apple Music for Windows reports a track with no album of its
    /// own) as its two parts; null for any other artist (#790).
    /// </summary>
    internal static (string Artist, string Album)? SplitArtistAlbum(string artist)
    {
        var at = artist.IndexOf(" \u2014 ", StringComparison.Ordinal);
        if (at <= 0) return null;
        var left = artist[..at].Trim();
        var right = artist[(at + 3)..].Trim();
        return left.Length > 0 && right.Length > 0 ? (left, right) : null;
    }

    internal static string FirstArtist(string artist)
    {
        var a = artist.Trim();
        var cut = a.IndexOfAny(['/', '、', '&', ';', '；', ',']);
        if (cut > 0) a = a[..cut].Trim();
        return TrailingGroup().Replace(a, "").Trim();
    }

    /// <summary>A title without the bracketed notes at its end: "(Chinese title)", "[Live]", "(10 years after Ver.)".</summary>
    internal static string WithoutTrailingGroups(string title)
    {
        var t = title.Trim();
        while (true)
        {
            var shorter = TrailingGroup().Replace(t, "").Trim();
            if (shorter == t || shorter.Length == 0) return t;
            t = shorter;
        }
    }

    /// <summary>An answer that is not lyrics: its status, and how long LRCLIB asks to wait (Retry-After), if it says.</summary>
    private static LrclibRefusedException Refused(HttpResponseMessage res)
    {
        TimeSpan? wait = res.Headers.RetryAfter?.Delta;
        if (wait is null && res.Headers.RetryAfter?.Date is { } at) wait = at - DateTimeOffset.UtcNow;
        return new LrclibRefusedException((int)res.StatusCode, wait is { Ticks: > 0 } ? wait : null);
    }

    /// <summary>
    /// Of LRCLIB's search results: the same title and artist first (the search matches keywords, so "Home" also finds
    /// "Coming Home"), then timed lyrics before plain ones, then the length closest to the track's. A video is the song
    /// plus its intro and credits, so when nothing is within five seconds the closest within twenty is taken instead
    /// (unless <paramref name="wide"/> is false: the lookup tries its other searches within five seconds first).
    /// </summary>
    internal static LyricsResult? Best(JsonElement results, int seconds, string title = "", string artist = "", bool wide = true)
    {
        if (results.ValueKind != JsonValueKind.Array) return null;
        static string Field(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        int Same(JsonElement e) =>
            (title.Length > 0 && string.Equals(Field(e, "trackName"), title, StringComparison.OrdinalIgnoreCase) ? 2 : 0)
            + (artist.Length > 0 && string.Equals(Field(e, "artistName"), artist, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        var seen = results.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.Object)
            .Select(e => (Entry: e, Result: FromEntry(e), Off: e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? Math.Abs(d.GetDouble() - seconds) : 999))
            .Where(x => x.Result is not null)
            .ToList();
        // further away than twenty seconds is a different cut, whose line timings would not fit this video anyway
        LyricsResult? Pick(double window) => seen
            .Where(x => seconds <= 0 || x.Off <= window)
            .OrderByDescending(x => Same(x.Entry))
            .ThenByDescending(x => x.Result!.Synced is not null)
            .ThenBy(x => seconds > 0 ? x.Off : 0)
            .Select(x => x.Result)
            .FirstOrDefault();
        return Pick(5) ?? (wide ? Pick(20) : null);
    }

    /// <summary>One LRCLIB record, or null when it holds no lyrics at all.</summary>
    internal static LyricsResult? FromEntry(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        static string? Text(JsonElement o, string name) =>
            o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        var instrumental = e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True;
        var synced = Text(e, "syncedLyrics");
        var plain = Text(e, "plainLyrics");
        if (!instrumental && synced is null && plain is null) return null;
        return new LyricsResult("ok", Synced: synced, Plain: plain, Instrumental: instrumental);
    }

    /// <summary>
    /// Title and artist as a lyrics database knows them. A video's title often carries the artist ("Artist - Song") and
    /// extras such as "(Official Video)" or "[Lyrics]", and a YouTube channel name can end in " - Topic" or "VEVO".
    /// </summary>
    internal static (string Title, string Artist) CleanQuery(string title, string? artist)
    {
        // an upload puts the show, the album or the channel after a bar: "Song | Live at Lab Radar | Zlab". Only a bar
        // with something in front of it counts (not just spaces), so a title that starts with one is left alone rather than emptied.
        var bar = title.IndexOfAny(['|', '｜']);
        if (bar > 0 && title[..bar].Trim().Length > 0) title = title[..bar];
        var t = Extras().Replace(title, "").Trim();
        var a = (artist ?? "").Trim();
        if (a.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) a = a[..^8].Trim();
        if (a.EndsWith("VEVO", StringComparison.Ordinal) && a.Length > 4) a = a[..^4].Trim();
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            var left = t[..dash].Trim();
            var right = t[(dash + 3)..].Trim();
            // "Artist - Song": the part that names the channel's artist (or any part, without an artist) is the artist.
            // A VEVO channel drops the spaces ("TanBionicaVEVO" for "Tan Bionica"): equal without them counts too, but
            // only equal, so "The Band" is not taken for "TheBandit".
            if (right.Length > 0 && (a.Length == 0 || left.Contains(a, StringComparison.OrdinalIgnoreCase) || a.Contains(left, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Spaces().Replace(left, ""), Spaces().Replace(a, ""), StringComparison.OrdinalIgnoreCase)))
            {
                a = left;
                t = right;
            }
        }
        return (Spaces().Replace(t, " ").Trim(), Spaces().Replace(a, " ").Trim());
    }

    /// <summary>A title without "(Official Video)" and the like.</summary>
    internal static string WithoutExtras(string title) => Extras().Replace(title, "").Trim();

    /// <summary>For the settings page: how many lyric files a folder has, or null when it can't be used.</summary>
    public Task<int?> CountFiles(string? folder, CancellationToken ct) => Task.Run(() => _files.Count(folder), ct);

    [GeneratedRegex(@"\s*[\(\[](?:official|lyric|lyrics|audio|video|hd|hq|4k|visualizer|visualiser|music video|clip officiel|videoclip|mv|ft\.|feat\.|featuring)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();

    /// <summary>A trailing bracketed group in either width: "(…)", "[…]", "（…）", "【…】".</summary>
    [GeneratedRegex(@"\s*(?:\([^()]*\)|\[[^\[\]]*\]|（[^（）]*）|【[^【】]*】)\s*$")]
    private static partial Regex TrailingGroup();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public void Dispose() => _http.Dispose();
}

/// <summary>A lookup that reached a back-off started by another one (LRCLIB is left alone for <see cref="LeftMs"/>).</summary>
internal sealed class LrclibPausedException(long leftMs) : Exception("LRCLIB is paused after a failure")
{
    public long LeftMs { get; } = leftMs;
}

/// <summary>LRCLIB answered with an error status (429 when asked too often, 5xx when it is down).</summary>
public sealed class LrclibRefusedException(int status, TimeSpan? retryAfter) : HttpRequestException($"LRCLIB answered {status}")
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
