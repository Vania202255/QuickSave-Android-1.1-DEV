using System;
using System.Threading;

namespace QuickSave.Core;

/// <summary>
/// In-process single-flight guard. Only one QuickSave save/load transaction may run at a
/// time. Besides the atomic flag it tracks an owner token and start timestamp so that a
/// stuck operation (for example after a swallowed game exception) is reported and can be
/// cleared by a watchdog instead of blocking QuickSave forever.
/// </summary>
internal sealed class BusyGuard
{
    private int busy;
    private long startTicks;
    private long counter;
    private string operation = string.Empty;

    public bool IsBusy => Volatile.Read(ref this.busy) != 0;

    public string CurrentOperation
    {
        get
        {
            lock (this)
            {
                return this.operation;
            }
        }
    }

    public TimeSpan BusyFor
    {
        get
        {
            long start = Interlocked.Read(ref this.startTicks);
            if (start == 0)
            {
                return TimeSpan.Zero;
            }

            return TimeSpan.FromTicks(DateTime.UtcNow.Ticks - start);
        }
    }

    public bool TryAcquire(string name, out string token)
    {
        token = string.Empty;
        if (Interlocked.CompareExchange(ref this.busy, 1, 0) != 0)
        {
            return false;
        }

        Interlocked.Increment(ref this.counter);
        lock (this)
        {
            this.operation = name + "#" + this.counter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            token = this.operation;
        }

        Interlocked.Exchange(ref this.startTicks, DateTime.UtcNow.Ticks);
        return true;
    }

    public void Release(string token)
    {
        lock (this)
        {
            if (!string.Equals(this.operation, token, StringComparison.Ordinal))
            {
                // A stale token must never clear a newer operation.
                return;
            }

            this.operation = string.Empty;
            Interlocked.Exchange(ref this.startTicks, 0);
            Volatile.Write(ref this.busy, 0);
        }
    }

    /// <summary>Clears a guard that has been held longer than <paramref name="maxAge"/>.</summary>
    public bool TryBreakStuck(TimeSpan maxAge, out string previousOperation)
    {
        lock (this)
        {
            previousOperation = this.operation;
            if (Volatile.Read(ref this.busy) == 0 || this.BusyFor < maxAge)
            {
                return false;
            }

            this.operation = string.Empty;
            Interlocked.Exchange(ref this.startTicks, 0);
            Volatile.Write(ref this.busy, 0);
            return true;
        }
    }
}
