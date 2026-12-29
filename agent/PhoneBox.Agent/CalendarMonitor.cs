using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed record CalendarEvent(string Title, long Start, long End, bool AllDay, string? Location, string Calendar, string Color)
{
    /// <summary>
    /// The event's own page when its ICS carries one (the holiday feeds do); it stays on this computer: the phone
    /// sends the event's opaque <see cref="Id"/> back and the agent opens the address that names. Null for events
    /// whose ICS has no URL (a personal Google export): the agent then refuses the open and says so.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Url { get; init; }

    /// <summary>
    /// An opaque id for this event (a hash of the feed, the start and the title): what the phone sends back when a
    /// widget allows opening, and what the agent refuses once it is no longer in its list. Stable across refreshes,
    /// so a tap between two renders opens the event that was under the finger.
    /// </summary>
    public string Id => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes(Source + '\u0000' + Start + '\u0000' + Title + '\u0000' + AllDay)))[..16];

    /// <summary>
    /// True when a tap on this event can open its page on this computer: the event carries an http or https address
    /// and a widget on an enabled page allows opening. The phone makes a row tappable on this, so a row without a
    /// page is not tappable at all.
    /// </summary>
    public bool CanOpen { get; init; }

    /// <summary>
    /// Which feed the event came from, for telling events apart when two feeds share a name (or have none): a hash of
    /// the feed's address, so the address itself never shows. Internal, so it stays out of what the phone receives.
    /// </summary>
    internal string Source { get; init; } = "";

    internal static string SourceOf(string url) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim())))[..16];
}

public sealed record CalendarSnapshot(IReadOnlyList<CalendarEvent> Events, long Updated, IReadOnlyList<string> Errors);

/// <summary>
/// Upcoming events from iCalendar (ICS) feeds — Google's "secret address in iCal format", Outlook's published
/// calendar link, iCloud public calendars, any CalDAV server's export — and, on a Mac, from the calendars of this Mac's
/// Calendar app ("mac-calendar:" addresses, read by <see cref="IMacCalendars"/>). Fetched every 10 minutes; the URLs stay on
/// this computer (they are secrets), the phone gets events for two weeks by default, or up to a month when an Agenda requests it.
/// Recurring events are expanded for the usual rules (daily / weekly / monthly / yearly, INTERVAL, COUNT, UNTIL,
/// BYDAY, EXDATE, RDATE, moved occurrences via RECURRENCE-ID).
/// </summary>
public sealed class CalendarMonitor(ConfigStore config, ILogger<CalendarMonitor> log, IMacCalendars? mac = null) : BackgroundService
{
    private const int DefaultDaysAhead = 14;
    private const int MaxDaysAhead = 31;
    /// <summary>
    /// More room than a news feed gets: Google's secret iCal address sends the calendar's whole history, not only the
    /// upcoming events (a busy calendar from 2018 passes 10 MB, #2244), while the cap still bounds a hostile or broken answer.
    /// </summary>
    internal const int MaxBytes = 32 * 1024 * 1024;
    /// <summary>How long one feed's text may be decoded and parsed before the refresh moves on to the next source.</summary>
    internal static readonly TimeSpan DefaultProcessingBudget = TimeSpan.FromSeconds(10);
    /// <summary>The budget of one feed, by its address; a test gives one feed none.</summary>
    internal Func<string, TimeSpan> ProcessingBudget { get; init; } = _ => DefaultProcessingBudget;
    private const string Accept = "text/calendar, */*;q=0.1";
    private volatile CalendarSnapshot _snap = new([], 0, []);
    private string _sourcesKey = "";
    private int _daysAhead;

    /// <summary>Test seam: the HTTP handler behind the fetches (the real ones refuse loopback, and private addresses except for local hosts).</summary>
    internal HttpMessageHandler? Handler { get; init; }

    // fetched as the feeds are (FeedHttp): no redirect into this computer or, from a public host, into the network,
    // and a size cap; two clients, so a pooled connection to a local host never carries a request that must stay public
    private HttpClient? _public, _local;
    private HttpClient Client(bool local) => local
        ? _local ??= new HttpClient(Handler ?? FeedHttp.CreateHandler(allowPrivate: true), disposeHandler: Handler is null) { Timeout = Timeout.InfiniteTimeSpan }
        : _public ??= new HttpClient(Handler ?? FeedHttp.CreateHandler(allowPrivate: false), disposeHandler: Handler is null) { Timeout = Timeout.InfiniteTimeSpan };

    public CalendarSnapshot Snapshot() => _snap;

    /// <summary>
    /// What the phone gets: each event says whether a tap can open its page. Worked out for each request, not when the
    /// feeds are read, so that switching a widget's option shows at once.
    /// </summary>
    public CalendarSnapshot ForPhone()
    {
        var snap = _snap;
        return OpenAllowed() ? snap with { Events = snap.Events.Select(e => e with { CanOpen = HasWebAddress(e.Url) }).ToList() } : snap;
    }

    /// <summary>Opening an event's page starts the browser on this computer, like the feeds' "open".</summary>
    internal Action<Uri> Opener { get; init; } = FeedMonitor.OpenInBrowser;

    /// <summary>Whether a widget on an enabled page allows opening events on this computer (the widget's option).</summary>
    public bool OpenAllowed() => config.Get().Widgets(enabledPagesOnly: true)
        .Any(w => w.Type is "agenda" or "nextup" && w.Bool("open") == true);

    /// <summary>Opens the event the phone names by its opaque id; an id that is no longer in the list is refused.</summary>
    public string? Open(string id)
    {
        if (!OpenAllowed()) return "Opening events on the computer is off for this widget";
        var events = Snapshot().Events;
        if (string.IsNullOrEmpty(id) || events.FirstOrDefault(e => e.Id == id) is not { } ev) return "That event is no longer in the list";
        if (!HasWebAddress(ev.Url)) return "That event has no web address of its own";
        try { Opener(new Uri(ev.Url!)); }
        catch (Exception ex) { log.LogWarning("calendar: could not open the event page: {Msg}", ex.Message); return "Could not open it on the computer"; }
        log.LogInformation("calendar event opened from the phone");
        return null;
    }

    /// <summary>True when the address is an absolute http or https one: what an event's own page can be.</summary>
    internal static bool HasWebAddress(string? url) =>
        url is { } u && Uri.TryCreate(u, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public override void Dispose()
    {
        _public?.Dispose();
        _local?.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// The address to fetch for a configured calendar: webcal:// and webcals:// (what calendar apps publish) become
    /// https://; anything else but http(s), or an address with a user name or password in it, is null.
    /// </summary>
    internal static string? FetchAddress(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured)) return null;
        var url = configured.Trim();
        if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[9..];
        else if (url.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[10..];
        else if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        return FeedHttp.ParseTarget(url)?.AbsoluteUri;
    }

    /// <summary>The ICS text of one calendar address, through the guarded fetch.</summary>
    internal async Task<string> FetchAsync(string configured, CancellationToken ct)
    {
        var url = FetchAddress(configured) ?? throw new HttpRequestException("the address must start with https://, http:// or webcal://, without a user name or password");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var r = await FeedHttp.GetAsync(Client, url, null, null, timeout.Token, MaxBytes, Accept);
            // ICS is UTF-8 (RFC 5545); a byte order mark is skipped. Decoding shares the fetch's 20 s deadline.
            using var reader = new StreamReader(new MemoryStream(r.Body ?? []), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException("no answer in 20 s"); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var next = DateTime.MinValue;
        var wakes = Wake.Count;
        while (!ct.IsCancellationRequested)
        {
            var cfg = config.Get();
            var sources = cfg.Calendars.Where(c => !string.IsNullOrWhiteSpace(c.Url)).ToList();
            var daysAhead = RequestedDaysAhead(cfg);
            var key = string.Join("|", sources.Select(s => s.Url + s.Name + s.Color));
            // every 10 minutes, right after the calendars or the requested window change, and on /api/refresh
            if (key != _sourcesKey || daysAhead != _daysAhead || DateTime.UtcNow >= next || Wake.Count != wakes)
            {
                _sourcesKey = key;
                _daysAhead = daysAhead;
                wakes = Wake.Count;
                await RefreshWindow(sources, daysAhead, ct);
                next = DateTime.UtcNow.AddMinutes(10);
            }
            await Wake.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }

    /// <summary>Keep the ordinary two-week window unless an enabled Agenda (including Smart Stack cards) asks for more.</summary>
    internal static int RequestedDaysAhead(AgentConfig cfg)
    {
        var daysAhead = DefaultDaysAhead;
        foreach (var widget in cfg.Widgets(enabledPagesOnly: true).Where(w => w.Type == "agenda"))
        {
            if (widget.Opt("days") is { ValueKind: JsonValueKind.Number } option && option.TryGetDouble(out var days) && double.IsFinite(days))
                daysAhead = Math.Max(daysAhead, (int)Math.Ceiling(Math.Clamp(days, DefaultDaysAhead, MaxDaysAhead)));
        }
        return daysAhead;
    }

    private readonly Dictionary<string, List<CalendarEvent>> _lastGood = [];

    internal Task Refresh(List<CalendarSource> sources, CancellationToken ct) => RefreshWindow(sources, RequestedDaysAhead(config.Get()), ct);

    private async Task RefreshWindow(List<CalendarSource> sources, int daysAhead, CancellationToken ct)
    {
        var events = new List<CalendarEvent>();
        var errors = new List<string>();
        var from = DateTime.UtcNow.Date.AddDays(-1);
        // A longer widget uses local days; allow a day at the far end for phones west of UTC.
        // Keep the original UTC window for people who haven't chosen an extended Agenda.
        var to = from.AddDays(daysAhead + (daysAhead > DefaultDaysAhead ? 2 : 1));
        // the calendars of this Mac are read together, in one run of the calendar reader
        var macSources = sources.Where(s => MacCalendarSource.IdOf(s.Url) is not null).ToList();
        MacCalendarEvents? macEvents = null;
        HashSet<string>? macMissing = null;
        string? macError = null;
        if (macSources.Count > 0)
        {
            try
            {
                if (mac is null) throw new InvalidOperationException("only on macOS");
                macEvents = await mac.EventsAsync(macSources.Select(s => MacCalendarSource.IdOf(s.Url)!).Distinct().ToList(),
                    new DateTimeOffset(from).ToUnixTimeMilliseconds(), new DateTimeOffset(to).ToUnixTimeMilliseconds(), ct);
                macMissing = [.. macEvents.Missing];
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { macError = ex.Message; }
        }
        foreach (var src in sources)
        {
            var name = string.IsNullOrWhiteSpace(src.Name) ? "Calendar" : src.Name;
            if (MacCalendarSource.IdOf(src.Url) is { } id)
            {
                if (macEvents is null || macMissing!.Contains(id))
                {
                    errors.Add($"{name}: {(macEvents is null ? macError : "not on this Mac any more")}");
                    if (_lastGood.TryGetValue(src.Url, out var kept)) events.AddRange(kept);
                    continue;
                }
                var fromMac = MacEvents(macEvents.Events, id, name, src.Color, CalendarEvent.SourceOf(src.Url));
                _lastGood[src.Url] = fromMac;
                events.AddRange(fromMac);
                continue;
            }
            if (MacCalendarSource.IsMacSource(src.Url))
            {
                errors.Add($"{name}: not a calendar of this Mac");
                if (_lastGood.TryGetValue(src.Url, out var kept)) events.AddRange(kept);
                continue;
            }
            try
            {
                var text = await FetchAsync(src.Url, ct);
                var source = CalendarEvent.SourceOf(src.Url);
                var fresh = ParseWithinBudget(text, from, to, name, src.Color, source, ProcessingBudget(src.Url), ct);
                _lastGood[src.Url] = fresh;
                events.AddRange(fresh);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors.Add($"{name}: {ex.Message}");
                // keep the last good events of this feed (by its address: names are optional and may repeat)
                if (_lastGood.TryGetValue(src.Url, out var last)) events.AddRange(last);
            }
        }
        foreach (var gone in _lastGood.Keys.Except(sources.Select(s => s.Url)).ToList()) _lastGood.Remove(gone);
        // A failed feed can retain a previously longer window; don't send those extra events after the setting is reduced.
        var toMs = new DateTimeOffset(to).ToUnixTimeMilliseconds();
        _snap = new(events.Where(e => e.Start < toMs).OrderBy(e => e.Start).ThenBy(e => e.Title).ToList(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), errors);
        if (sources.Count > 0) log.LogInformation("calendars: {Count} events{Errors}", events.Count, errors.Count > 0 ? "; " + string.Join("; ", errors) : "");
    }

    /// <summary>The events of one calendar of this Mac, named and coloured as its source in the settings.</summary>
    internal static List<CalendarEvent> MacEvents(IEnumerable<MacCalendarEvent> events, string calendarId, string name, string? color, string source) =>
        events.Where(e => e.Calendar == calendarId && e.End >= e.Start)
            .Select(e => new CalendarEvent(e.Title, e.Start, e.End, e.AllDay, string.IsNullOrWhiteSpace(e.Location) ? null : e.Location, name, color ?? "#60a5fa") { Source = source })
            .ToList();

    /// <summary>
    /// Parses one feed's events within <see cref="ProcessingBudget"/>: the fetch deadline does not cover decoding the
    /// text and expanding recurrences, and this refresh loop is shared, so one expensive feed is dropped for this
    /// round (keeping its last good events like any other failed source) instead of holding the other calendars back.
    /// </summary>
    private List<CalendarEvent> ParseWithinBudget(string text, DateTime from, DateTime to, string name, string? color, string source, TimeSpan budget, CancellationToken ct)
    {
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (budget > TimeSpan.Zero) processing.CancelAfter(budget);
        else processing.Cancel(); // at once, not whenever a timer gets to run
        try
        {
            var parsed = Ics.Parse(text, from, to, TimeZoneInfo.Local, processing.Token)
                .Select(e => e with { Calendar = name, Color = color ?? "#60a5fa", Source = source }).ToList();
            processing.Token.ThrowIfCancellationRequested(); // the budget may have run out in the last event
            return parsed;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"the feed took longer than {BudgetText(budget)} to process");
        }
    }

    private static string BudgetText(TimeSpan budget) => budget.TotalSeconds >= 1
        ? budget.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s"
        : budget.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";

    /// <summary>The event happening now (not all-day), if any, optionally only those whose title contains one of the names.</summary>
    public CalendarEvent? Current(string[] names)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return _snap.Events.FirstOrDefault(e => !e.AllDay && e.Start <= now && e.End > now
            && (names.Length == 0 || names.Any(n => e.Title.Contains(n, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// The next events (not all-day) that start within <paramref name="minutes"/>, optionally by title: the soonest one,
    /// and any other starting at the same time. Empty when none.
    /// </summary>
    public IReadOnlyList<CalendarEvent> StartingSoon(string[] names, int minutes) =>
        StartingNext(_snap.Events, names, minutes, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    /// <summary>
    /// From <paramref name="minutes"/> before an event's start until the start itself, so a rule acts when the window
    /// opens and lets go when the meeting begins ("a calendar event is on" takes over from there). Overlapping windows
    /// keep it on without a gap; the rule engine acts again when the soonest event changes, so each event gets its
    /// action. All-day events don't count: they have no start worth a reminder.
    /// </summary>
    internal static IReadOnlyList<CalendarEvent> StartingNext(IEnumerable<CalendarEvent> events, string[] names, int minutes, long nowMs)
    {
        var soon = events.Where(e => !e.AllDay && e.Start > nowMs && e.Start - nowMs <= minutes * 60_000L
                && (names.Length == 0 || names.Any(n => e.Title.Contains(n, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        if (soon.Count == 0) return [];
        var first = soon.Min(e => e.Start);
        return soon.Where(e => e.Start == first).ToList(); // events starting together leave the window together
    }

    /// <summary>The soonest of <see cref="StartingNext"/>, if any.</summary>
    internal static CalendarEvent? StartingSoon(IEnumerable<CalendarEvent> events, string[] names, int minutes, long nowMs) =>
        StartingNext(events, names, minutes, nowMs).FirstOrDefault();
}

/// <summary>A small iCalendar reader: VEVENTs with time zones and the common recurrence rules.</summary>
public static class Ics
{
    private sealed class Prop(string name, Dictionary<string, string> pars, string value)
    {
        public string Name = name; public Dictionary<string, string> Params = pars; public string Value = value;
        /// <summary>The zone its TZID names; null without one, or when neither this computer nor the feed knows it.</summary>
        public TimeZoneInfo? Zone;
    }

    public static IEnumerable<CalendarEvent> Parse(string text, DateTime fromUtc, DateTime toUtc) => Parse(text, fromUtc, toUtc, TimeZoneInfo.Local);

    /// <param name="local">The zone of floating times and of TZIDs that neither this computer nor the feed knows (the computer's own zone).</param>
    internal static IEnumerable<CalendarEvent> Parse(string text, DateTime fromUtc, DateTime toUtc, TimeZoneInfo local, CancellationToken ct = default)
    {
        var events = new List<List<Prop>>();
        List<Prop>? cur = null;
        var nestedDepth = 0;
        var feedZones = new FeedZones();
        foreach (var line in Unfold(text))
        {
            ct.ThrowIfCancellationRequested();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { cur = []; nestedDepth = 0; continue; }
            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase)) { if (cur is not null) events.Add(cur); cur = null; continue; }
            if (cur is null) { feedZones.Read(line); continue; }
            // VALARM can have its own DURATION and other event-like properties.
            if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase)) { nestedDepth++; continue; }
            if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase)) { nestedDepth = Math.Max(0, nestedDepth - 1); continue; }
            if (nestedDepth > 0) continue;
            var p = ParseLine(line);
            if (p is not null) cur.Add(p);
        }
        // only now: a feed may define its zones after the events that use them
        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var p in e)
                if (p.Params.TryGetValue("TZID", out var tz)) p.Zone = FindZone(tz) ?? feedZones.Find(tz);
        }

        // moved or cancelled occurrences of recurring events: UID + original start
        var overrides = new HashSet<(string, long)>();
        // without a TZID of its own, the original start is on the clock its series starts on
        var seriesZones = new Dictionary<string, TimeZoneInfo?>();
        foreach (var e in events.Where(e => e.All(p => p.Name != "RECURRENCE-ID")))
            if (e.FirstOrDefault(p => p.Name == "UID")?.Value is { } id && e.FirstOrDefault(p => p.Name == "DTSTART") is var first)
                seriesZones.TryAdd(id, first?.Value.Trim().EndsWith('Z') == true ? TimeZoneInfo.Utc : first?.Zone);
        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            var rid = e.FirstOrDefault(p => p.Name == "RECURRENCE-ID");
            var uid = e.FirstOrDefault(p => p.Name == "UID")?.Value;
            if (rid is null || uid is null) continue;
            if (!rid.Params.ContainsKey("TZID")) rid.Zone = seriesZones.GetValueOrDefault(uid);
            if (ToUtc(rid, out _, local) is { } r) overrides.Add((uid, r.Ticks));
        }

        var result = new List<CalendarEvent>();
        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            if (e.FirstOrDefault(p => p.Name == "STATUS")?.Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true) continue;
            var dtStart = e.FirstOrDefault(p => p.Name == "DTSTART");
            if (dtStart is null || ToUtc(dtStart, out var allDay, local) is not { } start) continue;
            var dtEnd = e.FirstOrDefault(p => p.Name == "DTEND");
            var remainingTicks = DateTime.MaxValue.Ticks - start.Ticks;
            var end = dtEnd is not null && ToUtc(dtEnd, out _, local) is { } en ? en
                : e.FirstOrDefault(p => p.Name == "DURATION") is { } dur && TryDuration(dur.Value, out var d)
                    && d.Ticks >= -start.Ticks && d.Ticks <= remainingTicks ? start + d : start;
            // An all-day event with no end, or one on the day it starts as some feeds write it, lasts that day.
            if (allDay && end <= start) end = start.AddTicks(Math.Min(TimeSpan.TicksPerDay, remainingTicks));
            var length = end - start;
            var title = Unescape(e.FirstOrDefault(p => p.Name == "SUMMARY")?.Value ?? "(no title)");
            var location = e.FirstOrDefault(p => p.Name == "LOCATION")?.Value is { Length: > 0 } loc ? Unescape(loc) : null;
            var uid = e.FirstOrDefault(p => p.Name == "UID")?.Value ?? "";
            var url = e.FirstOrDefault(p => p.Name == "URL")?.Value;
            var rrule = e.FirstOrDefault(p => p.Name == "RRULE")?.Value;
            var isOverride = e.Any(p => p.Name == "RECURRENCE-ID");
            // dates added to the series one by one (RDATE), with or without a rule
            var added = isOverride ? [] : e.Where(p => p.Name == "RDATE").ToList();

            IEnumerable<DateTime> starts = [start];
            IEnumerable<(DateTime Start, TimeSpan Length)> extra = [];
            if ((rrule is not null || added.Count > 0) && !isOverride)
            {
                // a local start (floating, or a TZID nobody knows) keeps its wall-clock time in the
                // computer's zone, like ToUtc reads it; only a UTC start ("...Z") repeats in UTC
                var zone = dtStart.Value.Trim().EndsWith('Z') ? null : dtStart.Zone ?? local;
                var clock = zone ?? TimeZoneInfo.Utc; // of an added or left-out time that names no zone
                var exdates = new HashSet<long>(e.Where(p => p.Name == "EXDATE")
                    .SelectMany(p => p.Value.Split(',').Select(v => ToUtc(new Prop("EXDATE", p.Params, v) { Zone = p.Params.ContainsKey("TZID") ? p.Zone : clock }, out _, local)))
                    .Where(x => x is not null).Select(x => x!.Value.Ticks));
                bool Takes(DateTime s) => !exdates.Contains(s.Ticks) && !overrides.Contains((uid, s.Ticks));
                extra = added.SelectMany(p => p.Value.Split(',').Select(v => AddedDate(v, p, clock, allDay, length, local)))
                    .Where(x => x is not null).Select(x => x!.Value).Where(x => Takes(x.Start));
                // Older occurrences may still overlap the window; fast-forward from their earliest possible start.
                var earliestStart = fromUtc.AddTicks(-Math.Min(fromUtc.Ticks, Math.Max(0, length.Ticks)));
                // the clock time of the series: a first start skipped by a clock change moves alone, not the later ones with it
                var wall = allDay || zone is null ? start : DateTime.ParseExact(dtStart.Value.Trim(), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
                starts = (rrule is null ? starts : Expand(start, wall, rrule, zone, allDay, earliestStart, toUtc, local, ct)).Where(Takes);
            }
            var listed = new HashSet<long>(); // an added date the rule gives too is one occurrence
            void Add(DateTime s, TimeSpan lasts)
            {
                var f = s + lasts;
                // noted even when it is over: the rule's own, longer occurrence must not take its place
                if (!listed.Add(s.Ticks) || (f <= fromUtc && !(lasts == TimeSpan.Zero && s >= fromUtc))) return;
                result.Add(new CalendarEvent(title, Ms(s), Ms(f), allDay, location, "", "") { Url = string.IsNullOrWhiteSpace(url) ? null : url });
            }
            foreach (var (s, lasts) in extra)
            {
                ct.ThrowIfCancellationRequested();
                if (s < toUtc && lasts.Ticks >= -s.Ticks && lasts.Ticks <= DateTime.MaxValue.Ticks - s.Ticks) Add(s, lasts);
            }
            try
            {
                foreach (var s in starts)
                {
                    if (s >= toUtc) break;
                    Add(s, length);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // a rule that steps past the year 9999 (a weekday, a time of day, the event's length) ends that event's
                // repeats there; the occurrences before it and the rest of the feed stay
            }
        }
        return result;
    }

    /// <summary>
    /// One value of an RDATE: a date or a time like the series' own start, or a period ("start/end" or "start/duration")
    /// that lasts as long as it says. Null for one that can't be read, or a date in a series with a time of day.
    /// </summary>
    private static (DateTime Start, TimeSpan Length)? AddedDate(string value, Prop p, TimeZoneInfo seriesZone, bool allDay, TimeSpan length, TimeZoneInfo local)
    {
        var zone = p.Params.ContainsKey("TZID") ? p.Zone : seriesZone;
        DateTime? Read(string v, out bool day) => ToUtc(new Prop(p.Name, p.Params, v) { Zone = zone }, out day, local);
        var parts = value.Split('/', 2);
        if (Read(parts[0], out var isDay) is not { } start || isDay != allDay) return null;
        if (parts.Length == 1) return (start, length);
        if (TryDuration(parts[1].Trim(), out var d)) return d < TimeSpan.Zero ? null : (start, d);
        return Read(parts[1], out var endsOnDay) is { } end && endsOnDay == allDay && end >= start ? (start, end - start) : null;
    }

    private static long Ms(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    /// <summary>Occurrence starts (UTC) of a recurring event; wall-clock times stay put across DST changes.</summary>
    private static IEnumerable<DateTime> Expand(DateTime firstUtc, DateTime local, string rrule, TimeZoneInfo? zone, bool allDay, DateTime fromUtc, DateTime toUtc, TimeZoneInfo localZone, CancellationToken ct)
    {
        var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in rrule.Split(';'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && !r.TryAdd(pair[0], pair[1]))
            {
                // A repeated rule part makes the recurrence ambiguous. Keep DTSTART and the rest of the calendar.
                yield return firstUtc;
                yield break;
            }
        }
        var freq = r.GetValueOrDefault("FREQ", "").ToUpperInvariant();
        var interval = int.TryParse(r.GetValueOrDefault("INTERVAL"), out var iv) && iv > 0 ? iv : 1;
        var count = int.TryParse(r.GetValueOrDefault("COUNT"), out var c) ? c : int.MaxValue;
        // UNTIL can be a plain date on an event with a time of day (Google Calendar writes some): that day is the last one, on the event's own clock
        var untilIsDate = false;
        DateTime? until = null;
        if (r.TryGetValue("UNTIL", out var u))
        {
            // without a Z it is a time on the event's own clock, not on this computer's; of an all-day event only its date counts
            var dateOnly = allDay && !u.TrimEnd().EndsWith('Z');
            until = ToUtc(new Prop("UNTIL", dateOnly ? new() { ["VALUE"] = "DATE" } : [], u) { Zone = zone }, out untilIsDate, localZone);
        }
        // each list holds a value once, and every value no period has becomes one that matches nothing (the 0th, the 54th
        // weekday): a rule listing them by the million would otherwise keep one period busy for hours, between two looks at
        // the cancellation token. They are not dropped, as an empty list means no filter and would repeat every day.
        var byDay = r.TryGetValue("BYDAY", out var bd) ? bd.Split(',').Select(ParseDay).Where(x => x is not null).Select(x => x!.Value is var (nth, day) && nth is >= -53 and <= 53 ? (nth, day) : (54, x.Value.Item2)).Distinct().ToList() : [];
        var byMonthDay = r.TryGetValue("BYMONTHDAY", out var bmd) ? bmd.Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n != 0).Select(n => n is >= -31 and <= 31 ? n : 0).Distinct().ToList() : [];
        var byMonth = r.TryGetValue("BYMONTH", out var bm) ? bm.Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n is >= 1 and <= 12).Distinct().ToList() : [];
        var wkst = r.TryGetValue("WKST", out var ws) && ParseDay(ws) is { Item1: 0 } start ? start.Item2 : DayOfWeek.Monday;
        var bySetPos = r.TryGetValue("BYSETPOS", out var bsp) ? bsp.Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n != 0).Select(n => n is >= -366 and <= 366 ? n : 0).Distinct().ToList() : [];
        var yearDayFilters = (byDay.Count > 0 || byMonthDay.Count > 0)
            && !r.ContainsKey("BYWEEKNO") && !r.ContainsKey("BYYEARDAY");

        // work in the event's local wall-clock time
        DateTime ToUtcTime(DateTime l) => allDay || zone is null ? l : SafeToUtc(l, zone);

        // without COUNT, skip the periods long before the window (a daily stand-up that started years ago)
        var skip = 0;
        if (count == int.MaxValue && fromUtc > firstUtc)
        {
            var days = (fromUtc - firstUtc).TotalDays;
            var periodDays = freq switch { "DAILY" => 1.0, "WEEKLY" => 7, "MONTHLY" => 31, "YEARLY" => 366, _ => double.MaxValue };
            skip = Math.Max(0, (int)(days / (periodDays * interval)) - 2);
        }
        // A huge but valid INTERVAL must not overflow the period arithmetic or the date adds below:
        // an AddDays/AddMonths/AddYears past DateTime.MaxValue throws and takes the whole feed down.
        var maxDays = (DateTime.MaxValue.Date - local.Date).Days;
        var maxMonths = (9999 - local.Year) * 12 + 12 - local.Month;
        var maxFilterYears = Math.Min(9999, toUtc.Year + 1) - local.Year;
        var emitted = 0;
        for (var period = skip; period < skip + 3000 && emitted < count; period++)
        {
            ct.ThrowIfCancellationRequested();
            var n = (long)period * interval;
            IEnumerable<DateTime> candidates = freq switch
            {
                // BYDAY limits a daily rule to those weekdays (Thunderbird's "every weekday")
                "DAILY" => n <= maxDays && local.AddDays(n) is var day && (byDay.Count == 0 || byDay.Any(b => b.Item2 == day.DayOfWeek)) ? [day] : [],
                "WEEKLY" => n <= maxDays / 7 ? WeekDays(local, (int)n, byDay, wkst) : [],
                "MONTHLY" => n <= maxMonths ? MonthDays(local, (int)n, byDay, byMonthDay) : [],
                // BYMONTH (with BYDAY / BYMONTHDAY) picks days within those months: "second Sunday of May"
                "YEARLY" when byMonth.Count > 0 => byMonth.SelectMany(m => n * 12 + m - local.Month is var mo && mo <= maxMonths ? MonthDays(local, (int)mo, byDay, byMonthDay) : Enumerable.Empty<DateTime>()),
                "YEARLY" when yearDayFilters => n <= maxFilterYears ? YearDays(local, (int)n, byDay, byMonthDay) : [],
                // AddYears turns 29 February into the 28th; RFC 5545 skips the invalid date (leap-day birthdays)
                "YEARLY" => n <= 9999 - local.Year && local.AddYears((int)n) is var year && year.Day == local.Day ? [year] : [],
                _ => period == 0 ? [local] : [],
            };
            // YEARLY uses BYMONTH to generate candidates. For faster rules it limits them.
            if (byMonth.Count > 0 && freq is ("DAILY" or "WEEKLY" or "MONTHLY"))
                candidates = candidates.Where(date => byMonth.Contains(date.Month));
            if (byMonthDay.Count > 0 && freq == "DAILY")
                candidates = candidates.Where(date => MatchesMonthDay(date, byMonthDay));
            var set = candidates.Distinct().Order().ToList();
            // BYSETPOS picks from each period's set: "the last weekday of the month" (Outlook) is BYDAY=MO,…,FR;BYSETPOS=-1
            if (bySetPos.Count > 0)
            {
                var all = set;
                set = bySetPos.Select(p => p > 0 ? p - 1 : p < 0 ? all.Count + p : -1).Where(i => i >= 0 && i < all.Count).Distinct().Order().Select(i => all[i]).ToList();
            }
            var any = false;
            foreach (var l in set)
            {
                any = true;
                if (l < local) continue;
                var utc = ToUtcTime(l);
                if (until is not null && (untilIsDate ? l.Date : utc) > until) yield break;
                if (utc >= toUtc) yield break;
                if (++emitted > count) yield break;
                yield return utc;
            }
            if (!any && freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) yield break;
        }
    }

    /// <param name="wkst">The day weeks start on (RRULE WKST, Monday by default); it decides which days share a week with INTERVAL.</param>
    private static IEnumerable<DateTime> WeekDays(DateTime first, int weeks, List<(int Nth, DayOfWeek Day)> byDay, DayOfWeek wkst = DayOfWeek.Monday)
    {
        var weekStart = first.Date.AddDays(-(((int)first.DayOfWeek - (int)wkst + 7) % 7)).AddDays(weeks * 7);
        if (byDay.Count == 0) { yield return first.AddDays(weeks * 7); yield break; }
        foreach (var (_, day) in byDay)
            yield return weekStart.AddDays(((int)day - (int)wkst + 7) % 7) + first.TimeOfDay;
    }

    private static IEnumerable<DateTime> MonthDays(DateTime first, int months, List<(int Nth, DayOfWeek Day)> byDay, List<int> byMonthDay)
    {
        var m = new DateTime(first.Year, first.Month, 1).AddMonths(months);
        var days = DateTime.DaysInMonth(m.Year, m.Month);
        int MonthDay(int day) => day > 0 ? day : days + day + 1;
        if (byDay.Count > 0)
        {
            foreach (var (nth, day) in byDay)
            {
                var all = Enumerable.Range(1, days).Select(d => m.AddDays(d - 1)).Where(d => d.DayOfWeek == day).ToList();
                IEnumerable<DateTime> matching = nth switch
                {
                    0 => all,
                    > 0 when nth <= all.Count => [all[nth - 1]],
                    < 0 when nth >= -all.Count => [all[all.Count + nth]],
                    _ => [],
                };
                foreach (var d in matching)
                    if (byMonthDay.Count == 0 || byMonthDay.Any(md => MonthDay(md) == d.Day))
                        yield return d + first.TimeOfDay;
            }
            yield break;
        }
        foreach (var md in byMonthDay.Count > 0 ? byMonthDay : [first.Day])
        {
            var d = MonthDay(md);
            if (d >= 1 && d <= days) yield return m.AddDays(d - 1) + first.TimeOfDay;
        }
    }

    private static IEnumerable<DateTime> YearDays(DateTime first, int years, List<(int Nth, DayOfWeek Day)> byDay, List<int> byMonthDay)
    {
        var start = new DateTime(first.Year + years, 1, 1) + first.TimeOfDay;
        var days = DateTime.IsLeapYear(start.Year) ? 366 : 365;
        for (var offset = 0; offset < days; offset++)
        {
            var date = start.AddDays(offset);
            if (byMonthDay.Count > 0 && !MatchesMonthDay(date, byMonthDay)) continue;
            var weekdayFromStart = offset / 7 + 1;
            var weekdayFromEnd = -((days - 1 - offset) / 7 + 1);
            if (byDay.Count == 0 || byDay.Any(day => day.Day == date.DayOfWeek
                && (day.Nth == 0 || day.Nth == weekdayFromStart || day.Nth == weekdayFromEnd)))
                yield return date;
        }
    }

    private static bool MatchesMonthDay(DateTime date, List<int> days) =>
        days.Contains(date.Day) || days.Contains(date.Day - DateTime.DaysInMonth(date.Year, date.Month) - 1);

    private static (int, DayOfWeek)? ParseDay(string s)
    {
        s = s.Trim();
        if (s.Length < 2) return null;
        var code = s[^2..].ToUpperInvariant();
        var nth = s.Length > 2 && int.TryParse(s[..^2], out var n) ? n : 0;
        DayOfWeek? day = code switch
        {
            "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
            "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null,
        };
        return day is null ? null : (nth, day.Value);
    }

    /// <summary>DTSTART-style value to UTC. Dates (all-day) stay at midnight, without a zone.</summary>
    private static DateTime? ToUtc(Prop p, out bool allDay, TimeZoneInfo? local = null)
    {
        var v = p.Value.Trim();
        allDay = v.Length == 8 || p.Params.GetValueOrDefault("VALUE") == "DATE";
        if (allDay)
            return DateTime.TryParseExact(v[..Math.Min(8, v.Length)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
        var utc = v.EndsWith('Z');
        if (!DateTime.TryParseExact(v.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        if (utc) return DateTime.SpecifyKind(t, DateTimeKind.Utc);
        return SafeToUtc(t, p.Zone ?? local ?? TimeZoneInfo.Local);
    }

    private static DateTime SafeToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // skipped by a DST change: read with the offset just before it, which moves it by the whole gap, also one longer than an hour
        var before = local;
        while (zone.IsInvalidTime(before)) before = before.AddMinutes(-15);
        if (before != local) return DateTime.SpecifyKind(local - zone.GetUtcOffset(before), DateTimeKind.Utc);
        // iCalendar selects the earlier instant when the same wall-clock time occurs twice.
        if (zone.IsAmbiguousTime(local))
            return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime;
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    private static readonly Dictionary<string, TimeZoneInfo?> Zones = [];

    private static TimeZoneInfo? FindZone(string id)
    {
        id = id.Trim('"');
        lock (Zones)
        {
            if (Zones.TryGetValue(id, out var z)) return z;
            // a Windows id on macOS/Linux and an IANA id on Windows go through WindowsZones (#1040);
            // "/mozilla.org/20050126_1/Europe/Tallinn" and similar prefixes are tried by their last two parts
            z = WindowsZones.Find(id) ?? WindowsZones.Find(string.Join('/', id.Split('/').TakeLast(2)));
            return Zones[id] = z;
        }
    }

    /// <summary>
    /// The time zones a feed defines itself (VTIMEZONE), for the TZIDs this computer does not know: Exchange
    /// writes "Customized Time Zone" or "tzone://Microsoft/Utc" and puts the offsets only in there.
    /// </summary>
    private sealed class FeedZones
    {
        private readonly Dictionary<string, TimeZoneInfo> _zones = new(StringComparer.OrdinalIgnoreCase);
        private List<List<Prop>>? _parts; // of the VTIMEZONE being read: its own lines, then those of each STANDARD and DAYLIGHT

        public TimeZoneInfo? Find(string id) => _zones.GetValueOrDefault(id.Trim());

        /// <summary>Takes the next line outside the events.</summary>
        public void Read(string line)
        {
            if (line.Equals("BEGIN:VTIMEZONE", StringComparison.OrdinalIgnoreCase)) _parts = [];
            if (_parts is null || ParseLine(line) is not { } p) return;
            if (p.Name == "BEGIN") _parts.Add([p]);
            else if (!line.Equals("END:VTIMEZONE", StringComparison.OrdinalIgnoreCase)) _parts[^1].Add(p);
            else
            {
                var id = Unescape(Value(_parts[0], "TZID"));
                if (Build(id, _parts[1..]) is { } zone) _zones[id] = zone;
                _parts = null;
            }
        }

        /// <summary>
        /// One offset all year, or the newest yearly pair of changes ("the last Sunday of March"). Null for anything else:
        /// its times are then read in the computer's zone, like those of a TZID the feed does not define.
        /// </summary>
        private static TimeZoneInfo? Build(string id, List<List<Prop>> parts)
        {
            var offsets = parts.Select(Offset).Distinct().ToList();
            if (offsets.Count == 0 || offsets.Contains(null)) return null;
            try
            {
                if (offsets.Count == 1) return TimeZoneInfo.CreateCustomTimeZone(id, offsets[0]!.Value, id, id);
                var daylight = parts.Where(IsDaylight).MaxBy(Start);
                var standard = parts.Where(p => !IsDaylight(p)).MaxBy(Start);
                if (standard is null || daylight is null || Change(standard) is not { } toStandard || Change(daylight) is not { } toDaylight) return null;
                // changes listed by date since then (Morocco's pause for Ramadan) don't fit in a yearly pair
                var since = new[] { Value(standard, "DTSTART"), Value(daylight, "DTSTART") }.Min(StringComparer.Ordinal);
                if (parts.SelectMany(p => p).Where(p => p.Name == "RDATE").SelectMany(p => p.Value.Split(','))
                    .Any(d => string.CompareOrdinal(d.Trim(), since) > 0)) return null;
                var offset = Offset(standard)!.Value;
                // not in the years 1 and 9999: next to a change there, a time in UTC can be one no DateTime can hold
                var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2, 1, 1), new DateTime(9998, 12, 31),
                    Offset(daylight)!.Value - offset, toDaylight, toStandard);
                return TimeZoneInfo.CreateCustomTimeZone(id, offset, id, id, id, [rule]);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidTimeZoneException)
            {
                return null; // an offset or a rule no zone can have
            }
        }

        private static bool IsDaylight(List<Prop> part) => part[0].Value.Trim().Equals("DAYLIGHT", StringComparison.OrdinalIgnoreCase);

        private static string Value(List<Prop> part, string name) => part.FirstOrDefault(p => p.Name == name)?.Value.Trim() ?? "";

        /// <summary>When a part took effect, on the clock before the change.</summary>
        private static DateTime? Start(List<Prop> part) =>
            DateTime.TryParseExact(Value(part, "DTSTART"), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

        /// <summary>TZOFFSETTO: "+0530", "-0800". One with seconds is read too, but no TimeZoneInfo can have it, so <see cref="Build"/> gives up.</summary>
        private static TimeSpan? Offset(List<Prop> part)
        {
            var v = Value(part, "TZOFFSETTO");
            return v.Length > 0 && v[0] is '+' or '-' && TimeSpan.TryParseExact(v[1..], ["hhmm", "hhmmss"], CultureInfo.InvariantCulture, out var t)
                ? v[0] == '-' ? -t : t : null;
        }

        /// <summary>A part's yearly change, for a rule that still runs and names a month and its nth or last weekday.</summary>
        private static TimeZoneInfo.TransitionTime? Change(List<Prop> part)
        {
            var rule = Value(part, "RRULE").ToUpperInvariant().Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Where(r => r != "INTERVAL=1" && !r.StartsWith("WKST=", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
            if (rule is not [var byDay, var byMonth, "FREQ=YEARLY"] || !byDay.StartsWith("BYDAY=", StringComparison.Ordinal)
                || !byMonth.StartsWith("BYMONTH=", StringComparison.Ordinal) || !int.TryParse(byMonth[8..], out var month)
                || ParseDay(byDay[6..]) is not { Item1: -1 or (>= 1 and <= 4) } day || Start(part) is not { } start) return null;
            return TimeZoneInfo.TransitionTime.CreateFloatingDateRule(DateTime.MinValue + start.TimeOfDay, month, day.Item1 == -1 ? 5 : day.Item1, day.Item2);
        }
    }

    private static bool TryDuration(string v, out TimeSpan d)
    {
        // P1DT2H30M, PT45M, P1W
        d = TimeSpan.Zero;
        var m = System.Text.RegularExpressions.Regex.Match(v, @"^([+-])?P(?:([0-9]+)W)?(?:([0-9]+)D)?(?:T(?:([0-9]+)H)?(?:([0-9]+)M)?(?:([0-9]+)S)?)?$");
        if (!m.Success) return false;
        int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
        try
        {
            d = new TimeSpan(checked(G(2) * 7 + G(3)), G(4), G(5), G(6));
            if (m.Groups[1].Value == "-") d = -d;
            return true;
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Unfold(string text)
    {
        var sb = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t')) { sb.Append(raw, 1, raw.Length - 1); continue; }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(raw);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    private static Prop? ParseLine(string line)
    {
        // NAME;PARAM=VALUE;PARAM="VA:LUE":value — the first colon outside quotes ends the name part
        var quoted = false;
        var colon = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) { colon = i; break; }
        }
        if (colon <= 0) return null;
        var head = line[..colon].Split(';');
        var pars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in head.Skip(1))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) pars[kv[0].ToUpperInvariant()] = kv[1].Trim('"');
        }
        return new Prop(head[0].ToUpperInvariant(), pars, line[(colon + 1)..]);
    }

    /// <summary>TEXT escapes (\\ \; \, \n \N), read left to right so "\\n" stays a backslash and an "n".</summary>
    private static string Unescape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) { sb.Append(s[i]); continue; }
            var next = s[++i];
            switch (next)
            {
                case 'n' or 'N': sb.Append(' '); break;
                case '\\' or ',' or ';': sb.Append(next); break;
                default: sb.Append('\\').Append(next); break; // not an escape: keep both characters
            }
        }
        return sb.ToString().Trim();
    }
}
