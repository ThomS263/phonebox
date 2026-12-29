using System.Diagnostics;

namespace PhoneBox.Agent;

internal sealed class StaWorker
{
    internal static readonly StaWorker Catalog = new();
    internal static readonly StaWorker Media = new();
    private readonly object Gate = new();
    private bool running;

    internal object Invoke(Func<object?> action, int timeoutMs) =>
        Invoke(action, timeoutMs, thread => thread.Start());

    internal object Invoke(Func<object?> action, int timeoutMs, Action<Thread> startThread)
    {
        var stopwatch = Stopwatch.StartNew();
        lock (Gate)
        {
            var deadline = timeoutMs;
            while (running)
            {
                var remaining = deadline - stopwatch.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException();
                Monitor.Wait(Gate, (int)Math.Min(remaining, int.MaxValue));
            }
            if (deadline - stopwatch.ElapsedMilliseconds <= 0) throw new TimeoutException();
            running = true;
        }

        object? result = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
            finally
            {
                lock (Gate)
                {
                    running = false;
                    Monitor.PulseAll(Gate);
                }
            }
        });
        try
        {
            if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            startThread(thread);
        }
        catch
        {
            lock (Gate)
            {
                running = false;
                Monitor.PulseAll(Gate);
            }
            throw;
        }
        var remainingForJoin = (int)Math.Max(0, timeoutMs - stopwatch.ElapsedMilliseconds);
        if (remainingForJoin <= 0 || !thread.Join(remainingForJoin)) throw new TimeoutException();
        if (error is not null) throw error;
        return result ?? Array.Empty<object>();
    }
}
