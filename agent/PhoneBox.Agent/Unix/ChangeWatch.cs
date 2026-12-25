namespace PhoneBox.Agent;

/// <summary>
/// One long-running tool whose output lines report changes (<c>pactl subscribe</c> for the volume, <c>playerctl --follow</c>
/// for Now playing; #1749), run only while something asks, like PulseMeters' captures: <see cref="Ask"/> starts it, it is
/// stopped once nothing has asked for the idle time, and one that could not start or ended by itself is tried again after
/// the retry time. Until then its owner reads on its own schedule, as without it.
/// </summary>
internal sealed class ChangeWatch : IDisposable
{
    // lines to the first callback, the second once it ended, the third its exit code; disposing stops it, null cannot start.
    // Never calls back from inside the call: _watch is only set once it returns, so that end would be dropped
    private readonly Func<Action<string>, Action, Action<int>, IDisposable?> _start;
    private readonly Action<string> _line;
    private readonly Action? _started, _settled, _ended;
    private readonly Func<long>? _retryDelay;
    private readonly Func<int, bool>? _onExit;
    private readonly long _idleMs, _retryMs, _settleMs;
    private readonly Func<long> _now;
    private readonly Lock _lock = new();
    private IDisposable? _watch;  // guarded by _lock
    private long _gen;            // guarded by _lock: a stopped or replaced tool's lines and end are stale
    private Timer? _sweep;        // guarded by _lock
    private long _retryAt = long.MinValue / 2, _lastAsked, _startedAt; // guarded by _lock
    private bool _disposed;       // guarded by _lock: nothing is started again while the agent stops
    private bool _isSettled;      // guarded by _lock
    private bool _retryImmediately; // guarded by _lock

    /// <param name="settleMs">how long after a start it does not count yet (pactl reports nothing until it has subscribed)</param>
    /// <param name="started">called just before each start, under the watch's lock (what happened unwatched is unknown)</param>
    /// <param name="settled">called, under the watch's lock, by the first ask once a start has settled (a tool that says
    /// nothing when it is ready may have missed a change until then)</param>
    /// <param name="ended">called once a running tool ended by itself</param>
    internal ChangeWatch(Func<Action<string>, Action, IDisposable?> start, Action<string> line, long idleMs, long retryMs,
        long settleMs = 0, Action? started = null, Action? settled = null, Action? ended = null, Func<long>? now = null,
        Func<long>? retryDelay = null)
        : this((lineCallback, endCallback, _) => start(lineCallback, endCallback), line, idleMs, retryMs,
            settleMs, started, settled, ended, now, retryDelay)
    { }

    internal ChangeWatch(Func<Action<string>, Action, Action<int>, IDisposable?> start, Action<string> line, long idleMs, long retryMs,
        long settleMs = 0, Action? started = null, Action? settled = null, Action? ended = null, Func<long>? now = null,
        Func<long>? retryDelay = null, Func<int, bool>? onExit = null)
    {
        _start = start; _line = line; _idleMs = idleMs; _retryMs = retryMs; _settleMs = settleMs;
        _started = started; _settled = settled; _ended = ended; _now = now ?? (() => Environment.TickCount64);
        _retryDelay = retryDelay; _onExit = onExit;
    }

    /// <summary>
    /// Whether the tool reports changes now, starting it when none runs. Every caller is something asking, so this also
    /// keeps it running until <see cref="Sweep"/> finds nothing asked for the idle time.
    /// </summary>
    public bool Ask()
    {
        var now = _now();
        lock (_lock)
        {
            if (_disposed) return false;
            _lastAsked = now;
            if (_watch is not null)
            {
                if (now - _startedAt < _settleMs) return false;
                if (!_isSettled) { _isSettled = true; if (_settleMs > 0) _settled?.Invoke(); }
                return true;
            }
            if (now < _retryAt) return false;
            var gen = ++_gen;
            _started?.Invoke();
            // an end reported while this is still starting waits for _lock, so it finds _watch set
            // a line is handled under the lock, so a stale one cannot land after a stop or the next start's reset
            _watch = _start(l => { lock (_lock) if (_gen == gen) _line(l); }, () => Ended(gen), code => Exited(gen, code));
            if (_watch is null) { _retryAt = now + _retryMs; return false; }
            _sweep ??= new Timer(_ => Sweep(), null, _idleMs, _idleMs);
            _startedAt = now;
            _isSettled = _settleMs <= 0;
            return _isSettled;
        }
    }

    /// <summary>Whether the tool runs and reports changes now, without asking (it is not kept running by this).</summary>
    public bool Reporting { get { lock (_lock) return _watch is not null && _now() - _startedAt >= _settleMs; } }

    /// <summary>Whether the tool runs now; without the lock, which a start holds for a few milliseconds.</summary>
    public bool Running => Volatile.Read(ref _watch) is not null;

    private void Ended(long gen)
    {
        lock (_lock)
        {
            if (gen != _gen || _watch is null) return;
            _gen++;
            _watch.Dispose(); _watch = null;
            _retryAt = _now() + (_retryImmediately ? 0 : (_retryDelay?.Invoke() ?? _retryMs));
            _retryImmediately = false;
        }
        _ended?.Invoke();
    }

    private void Exited(long gen, int exitCode)
    {
        lock (_lock)
        {
            if (gen != _gen || _watch is null) return;
            _retryImmediately = _onExit?.Invoke(exitCode) == true;
        }
    }

    /// <summary>Stops the tool once nothing has asked for the idle time; the timer stops with it.</summary>
    internal void Sweep()
    {
        lock (_lock)
            if (_now() - _lastAsked >= _idleMs) Stop();
    }

    private void Stop()
    {
        _gen++;
        _retryImmediately = false;
        _watch?.Dispose(); _watch = null;
        _sweep?.Dispose(); _sweep = null;
    }

    public void Dispose() { lock (_lock) { _disposed = true; Stop(); } }
}
