using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// WorkBuddy's silent-path receipts: why a prompt was left to WorkBuddy's own window instead of
/// the phone, as short stable codes the phone's self-check card can show. Only the code and the
/// moment it happened are kept — never the reason text, which can carry the question or the chat's
/// words. A small ring buffer holds the latest ones, newest last, so the phone always reads the
/// most recent skip; the count is how many have happened since the agent started (capped at the
/// buffer's size, so it never grows without bound). The receipts belong to the test's own
/// <see cref="ApprovalStore"/> — no static state, so no class can see another's records.
/// </summary>
public sealed class WorkBuddyReceiptsTests
{
    private sealed class FixedClock(long epochMs) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            DateTimeOffset.FromUnixTimeMilliseconds(epochMs);
    }

    /// <summary>An ApprovalStore with its own receipts on a fixed clock — one per test.</summary>
    private static WorkBuddyReceipts NewReceipts(TimeProvider? clock = null) =>
        new ApprovalStore(new PushStore(NullLogger<PushStore>.Instance, Path.Combine(Path.GetTempPath(), "pb-receipts-" + Guid.NewGuid().ToString("N") + ".json")),
            NullLogger<ApprovalStore>.Instance, clock ?? TimeProvider.System).Receipts;

    /// <summary>
    /// Every WorkBuddy skip reason maps to a short ASCII enum — never the reason text itself,
    /// which can carry the question or the chat's words. The codes are stable and recognisable
    /// on the phone without any sentence from the computer.
    /// </summary>
    [Fact]
    public void EverySkipReasonMapsToAStableCode()
    {
        // the known WorkBuddy skip reasons (from WorkBuddyElicitation.cs, ClaudeHook.cs and
        // ApprovalStore.cs), each mapped to its expected stable code
        var cases = new (string Reason, string Code)[]
        {
            ("the elicitation input is not a JSON object, so the form is left to WorkBuddy", "no-object"),
            ("No enabled AI sessions widget allows WorkBuddy phone approvals", "no-widget"),
            ("the computer is in use (Only when I am away)", "away"),
            ("the elicitation carries no question text this reads, so the form is left to WorkBuddy", "no-question"),
            ("the elicitation carries no requested_schema, so the form is left to WorkBuddy", "bad-form"),
            ("the elicitation's requested_schema is not an object schema this reads, so the form is left to WorkBuddy", "bad-form"),
            ("the form's schema has no properties (the A2A approval form, which stays WorkBuddy's own), so the form is left to WorkBuddy", "bad-form"),
            ("the form's schema has more than one field, which is not a form this reads, so the form is left to WorkBuddy", "bad-form"),
            ("the form's only field is not a string field this reads, so the form is left to WorkBuddy", "bad-form"),
            ("the form's only field is an oneOf/anyOf form, which is not one this handler answers, so the form is left to WorkBuddy", "bad-form"),
            ("the form's choices are not a list this reads, so the form is left to WorkBuddy", "bad-form"),
            ("the form's choices are not a non-empty list of strings this reads, so the form is left to WorkBuddy", "bad-form"),
            ("the form has more than six choices, which is more than a card can offer, so the form is left to WorkBuddy", "bad-form"),
            ("a choice is longer than a card can show, so the form is left to WorkBuddy", "bad-form"),
            ("two of the form's choices read the same once the labels are capped, so the form is left to WorkBuddy", "bad-form"),
            ("a switch for answers on the phone was turned off while the card waited; the answer is dropped", "off"),
            ("the phone has not been seen since the agent started", "no-phone"),
            ("the phone was last seen 60 s ago", "no-phone"),
            ("remote machine X already has 20 cards waiting", "too-many"),
            ("some unknown reason that does not match any phrase", "unknown"),
        };

        foreach (var (reason, expected) in cases)
        {
            var code = WorkBuddyReceipts.CodeFor(reason);
            Assert.Equal(expected, code);
            // the code is a short ASCII enum, never the reason text itself
            Assert.DoesNotContain(reason, code);
        }
    }

    /// <summary>
    /// The ring buffer holds at most <see cref="WorkBuddyReceipts.Capacity"/> entries.
    /// Once full, the oldest falls off (FIFO).
    /// </summary>
    [Fact]
    public void RingBufferDropsTheOldestWhenFull()
    {
        var receipts = NewReceipts(new FixedClock(1_000_000));

        // fill the ring
        for (var i = 0; i < WorkBuddyReceipts.Capacity; i++)
            receipts.Record($"code-{i}");

        // the latest is the last one written
        var latest = receipts.Latest();
        Assert.True(latest.HasValue);
        Assert.Equal($"code-{WorkBuddyReceipts.Capacity - 1}", latest.Value.Code);
        Assert.Equal(WorkBuddyReceipts.Capacity, receipts.Count);

        // one more pushes the oldest out: code-0 is gone, code-16 is the newest
        receipts.Record("code-16");
        latest = receipts.Latest();
        Assert.True(latest.HasValue);
        Assert.Equal("code-16", latest.Value.Code);
        // count stays at Capacity (the ring is full, not growing)
        Assert.Equal(WorkBuddyReceipts.Capacity, receipts.Count);
    }

    /// <summary>
    /// The count starts at 0 and grows with each record, capped at <see cref="WorkBuddyReceipts.Capacity"/>.
    /// </summary>
    [Fact]
    public void CountTracksRecordedSkips()
    {
        var receipts = NewReceipts();

        Assert.Equal(0, receipts.Count);
        Assert.Null(receipts.Latest());

        receipts.Record("no-object");
        Assert.Equal(1, receipts.Count);
        Assert.Equal("no-object", receipts.Latest()?.Code);

        receipts.Record("away");
        Assert.Equal(2, receipts.Count);
        Assert.Equal("away", receipts.Latest()?.Code);

        // fill past Capacity
        for (var i = 0; i < WorkBuddyReceipts.Capacity; i++)
            receipts.Record($"code-{i}");

        Assert.Equal(WorkBuddyReceipts.Capacity, receipts.Count);
    }

    /// <summary>
    /// The timestamp on a receipt is the moment Record was called, in Unix milliseconds.
    /// </summary>
    [Fact]
    public void ReceiptCarriesTheMomentItWasRecorded()
    {
        var receipts = NewReceipts(new FixedClock(2_000_000));

        receipts.Record("off");
        var r = receipts.Latest();
        Assert.True(r.HasValue);
        Assert.Equal(2_000_000, r.Value.At);
    }

    /// <summary>
    /// A WorkBuddy skip only leaves a receipt while a WorkBuddy phone feature is on: with both
    /// switches off nothing about a skip reaches the phone (the maintainer's review of #2667).
    /// The settings are saved through the store itself, so every read answers what was last
    /// written — no file-stat race. The receipts belong to this test's own ApprovalStore,
    /// so no parallel class can reach them.
    /// </summary>
    [Fact]
    public void SkippedRecordsAReceiptOnlyWhileAWorkBuddySwitchIsOn()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb-receipt-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(dir, "events.json"));
            var log = new Capture();
            var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
            var store = new ApprovalStore(push, log, cfg);
            var receipts = store.Receipts;

            // both switches off: the skip is logged but no receipt is recorded
            Assert.Null(cfg.Save("""{"workBuddy":{"phoneApprovals":false,"answerElicitations":false}}"""));
            store.Skipped("WorkBuddy", "the computer is in use (Only when I am away)");
            Assert.Equal(0, receipts.Count);
            Assert.Null(receipts.Latest());

            // one switch on (phone approvals): the receipt is recorded
            Assert.Null(cfg.Save("""{"workBuddy":{"phoneApprovals":true}}"""));
            store.Skipped("WorkBuddy", "the computer is in use (Only when I am away)");
            Assert.Equal(1, receipts.Count);
            Assert.Equal("away", receipts.Latest()?.Code);

            // the other switch alone (answer elicitations) also records
            Assert.Null(cfg.Save("""{"workBuddy":{"answerElicitations":true}}"""));
            store.Skipped("WorkBuddy", "the elicitation input is not a JSON object, so the form is left to WorkBuddy");
            Assert.Equal(2, receipts.Count);
            Assert.Equal("no-object", receipts.Latest()?.Code);

            // a non-WorkBuddy source never records a receipt, whatever the switches say
            store.Skipped("Claude Code", "the computer is in use (Only when I am away)");
            Assert.Equal(2, receipts.Count);

            push.Dispose();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private sealed class Capture : ILogger<ApprovalStore>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
}
