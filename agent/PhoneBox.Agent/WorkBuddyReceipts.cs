namespace PhoneBox.Agent;

/// <summary>
/// WorkBuddy's silent-path receipts: why a prompt was left to WorkBuddy's own window instead of
/// the phone, as short stable codes the phone's self-check card can show. Only the code and the
/// moment it happened are kept — never the reason text, which can carry the question or the chat's
/// words. A small ring buffer holds the latest ones, newest last, so the phone always reads the
/// most recent skip; the count is how many have happened since the agent started (capped at the
/// buffer's size, so it never grows without bound).
/// One store belongs to one agent: the <see cref="ApprovalStore"/> owns it, so a test's records
/// can never meet another test's.
/// </summary>
public sealed class WorkBuddyReceipts(TimeProvider? clock = null)
{
    /// <summary>How many skips are remembered; the oldest falls off the end.</summary>
    public const int Capacity = 16;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly (string Code, long At)[] _ring = new (string Code, long At)[Capacity];
    private int _head;   // the next slot to write
    private int _count;  // entries in the ring (never more than Capacity)

    /// <summary>Records a skip under its stable code, stamped with the current Unix milliseconds.</summary>
    public void Record(string code)
    {
        var at = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_gate)
        {
            _ring[_head] = (code, at);
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
    }

    /// <summary>The latest skip, or null when none was recorded.</summary>
    public (string Code, long At)? Latest()
    {
        lock (_gate)
        {
            if (_count == 0) return null;
            return _ring[(_head - 1 + Capacity) % Capacity];
        }
    }

    /// <summary>How many skips were recorded since the agent started, capped at <see cref="Capacity"/>.</summary>
    public int Count
    {
        get { lock (_gate) return _count; }
    }

    /// <summary>
    /// The stable code a skip's reason maps to — a short ASCII enum, never the reason text itself.
    /// The reasons are matched by their fixed phrases, newest first, so a reason that mentions a
    /// form (the elicitation's own text does) still lands under its own code.
    /// </summary>
    public static string CodeFor(string reason)
    {
        if (reason.Contains("not a JSON object")) return "no-object";
        if (reason.Contains("No enabled AI sessions widget")) return "no-widget";
        if (reason.Contains("Only when I am away")) return "away";
        if (reason.Contains("no question text")) return "no-question";
        if (reason.Contains("turned off while the card waited")) return "off";
        if (reason.Contains("has not been seen since the agent started") || reason.Contains("was last seen")) return "no-phone";
        if (reason.Contains("already has")) return "too-many";
        if (reason.Contains("form")) return "bad-form";
        return "unknown";
    }
}
