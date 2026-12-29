namespace PhoneBox.Agent;

/// <summary>One display's place on the desktop, in the coordinates the pointer uses there.</summary>
public readonly record struct DisplayRect(int X, int Y, int Width, int Height);

/// <summary>The displays the Camera widget captures and points at: 1 is the main one, 0 the whole desktop.</summary>
public static partial class DisplayLayout
{
    internal static Func<IReadOnlyList<DisplayRect>>? Fake;

    public static IReadOnlyList<DisplayRect> All()
    {
        if (Fake is not null) return Fake();
        try { return Native(); }
        catch (Exception) { return []; }
    }

    /// <summary>Null when that display is gone.</summary>
    public static DisplayRect? Area(int display)
    {
        var all = All();
        if (display == 0) return Union(all);
        return display >= 1 && display <= all.Count ? all[display - 1] : null;
    }

    internal static DisplayRect? Union(IReadOnlyList<DisplayRect> all)
    {
        if (all.Count == 0) return null;
        int left = all.Min(d => d.X), top = all.Min(d => d.Y);
        int right = all.Max(d => d.X + d.Width), bottom = all.Max(d => d.Y + d.Height);
        return new DisplayRect(left, top, right - left, bottom - top);
    }

    // what each phone's picture of a display was captured from: a tap on it means nothing on another layout
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int), DisplayRect> Shown = new();

    internal static void Show(string? deviceId, int display, DisplayRect? area)
    {
        if (area is not { } a) return;
        if (Shown.Count > 64) Shown.Clear(); // a few phones and displays at most; never grows without bound
        Shown[(deviceId ?? "", display)] = a;
    }

    /// <summary>The area a tap on this phone's picture of the display falls on (the whole desktop for an unplugged one, like
    /// its picture), or null when no picture was recorded for it or the displays changed since that picture.</summary>
    internal static DisplayRect? Touched(string? deviceId, int display) =>
        (Area(display) ?? Area(0)) is { } now && Shown.TryGetValue((deviceId ?? "", display), out var then) && then == now ? now : null;

    internal static void ForgetShown() => Shown.Clear();

    /// <summary>x and y run from 0 to 1 across the area.</summary>
    internal static (int X, int Y) Point(DisplayRect area, double x, double y) =>
        (area.X + (int)Math.Round(Math.Clamp(x, 0, 1) * Math.Max(area.Width - 1, 0)),
         area.Y + (int)Math.Round(Math.Clamp(y, 0, 1) * Math.Max(area.Height - 1, 0)));

    /// <summary>The main display first, then left to right and top to bottom.</summary>
    internal static List<DisplayRect> Order(IEnumerable<(DisplayRect Rect, bool Main)> displays) =>
        [.. displays.OrderByDescending(d => d.Main).ThenBy(d => d.Rect.X).ThenBy(d => d.Rect.Y).Select(d => d.Rect)];

#if !WINDOWS
    // the screen is captured on Windows only, so there is no display to point at elsewhere yet
    internal static int? CaptureOutput(DisplayRect area) => null;

    private static IReadOnlyList<DisplayRect> Native() => [];
#endif
}
