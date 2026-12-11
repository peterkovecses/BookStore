namespace BookStore.UI.UnitTests.Features.Authentication.Shared;

/// <summary>
/// Delegates to an inner <see cref="TimeProvider"/> and records the timers it creates,
/// so tests can assert that a component releases its timers when disposed.
/// </summary>
internal sealed class TimerTrackingTimeProvider(TimeProvider inner) : TimeProvider
{
    private readonly List<TrackedTimer> _timers = [];

    internal int ActiveTimers
    {
        get
        {
            lock (_timers)
            {
                return _timers.Count(timer => !timer.IsDisposed);
            }
        }
    }

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override long GetTimestamp() => inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TrackedTimer(inner.CreateTimer(callback, state, dueTime, period));
        lock (_timers)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    private sealed class TrackedTimer(ITimer inner) : ITimer
    {
        private int _disposed;

        internal bool IsDisposed => Volatile.Read(ref _disposed) == 1;

        public bool Change(TimeSpan dueTime, TimeSpan period) => inner.Change(dueTime, period);

        public void Dispose()
        {
            Interlocked.Exchange(ref _disposed, 1);
            inner.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _disposed, 1);

            return inner.DisposeAsync();
        }
    }
}
