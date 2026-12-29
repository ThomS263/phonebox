namespace PhoneBox.Agent;

// A bridge phone's voluntary report is for display only. It must never feed ChargeGuard.
internal sealed class BridgeBatteries(long lifetimeMs = 45 * 60 * 1000, Func<long>? clock = null) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (DeviceBattery? Reading, long Sequence, long At)> _reports = [];
    private System.Threading.Timer? _expiry; // named in full: Windows Forms has a Timer too
    private long Now => clock?.Invoke() ?? Environment.TickCount64;
    internal int Count { get { lock (_gate) return _reports.Count; } }

    internal bool Report(string id, DeviceBattery? reading, long sequence, Func<bool> authorized)
    {
        lock (_gate)
        {
            // Disconnect blocks the phone before calling Remove under this same lock.
            if (!authorized()) return false;
            var now = Now;
            // Keep only the sequence after a clear. A delayed POST must not bring back an old level.
            if (_reports.TryGetValue(id, out var old) && now - old.At < lifetimeMs && sequence <= old.Sequence)
                return true;
            if (!_reports.ContainsKey(id) && _reports.Count >= 64)
                _reports.Remove(_reports.MinBy(pair => pair.Value.At).Key);
            _reports[id] = (reading?.IdentifiedBy("bridge", id), sequence, now);
            ScheduleExpiry(now);
            return true;
        }
    }

    internal void Remove(string id)
    {
        lock (_gate) if (_reports.Remove(id)) ScheduleExpiry(Now);
    }

    // One timer for all phones, even when no panel is polling. Recheck timestamps after a refresh.
    private void ScheduleExpiry(long now)
    {
        if (_reports.Count == 0)
        {
            _expiry?.Dispose();
            _expiry = null;
            return;
        }
        _expiry ??= new System.Threading.Timer(_ => Expire());
        _expiry.Change(Math.Max(0, lifetimeMs - (now - _reports.Values.Min(r => r.At))), Timeout.Infinite);
    }

    private void Expire()
    {
        lock (_gate)
        {
            var now = Now;
            foreach (var id in _reports.Where(p => now - p.Value.At >= lifetimeMs).Select(p => p.Key).ToArray())
                _reports.Remove(id);
            ScheduleExpiry(now);
        }
    }

    internal DeviceBattery[] Snapshot(string? viewer)
    {
        lock (_gate)
        {
            if (_reports.Count == 0) return [];
            var now = Now;
            return _reports.Where(p => p.Key != viewer && p.Value.Reading is not null && now - p.Value.At < lifetimeMs)
                .OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value.Reading!).ToArray();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _reports.Clear();
            _expiry?.Dispose();
            _expiry = null;
        }
    }
}
