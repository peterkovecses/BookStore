namespace BookStore.Testing.Common.Integration;

/// <summary>
/// A clock that follows the system clock but can be moved forward instantly.
/// Unlike <c>FakeTimeProvider</c>, timers keep running in real time, so background polling loops of a running host
/// continue to work while the test skips ahead past expiry times.
/// </summary>
public sealed class AdjustableTimeProvider : TimeProvider
{
    private long _offsetTicks;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow().AddTicks(Interlocked.Read(ref _offsetTicks));

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _offsetTicks, delta.Ticks);
}
