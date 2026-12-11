namespace BookStore.Testing.Common.Integration;

/// <summary>
/// Polls asynchronous state until a condition holds, failing with a descriptive message instead of a bare cancellation.
/// </summary>
public static class Polling
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Repeatedly evaluates <paramref name="probe"/> until <paramref name="condition"/> accepts its result, and returns that result.
    /// </summary>
    /// <param name="probe">Reads the current state.</param>
    /// <param name="condition">Decides whether the state read by <paramref name="probe"/> is the awaited one.</param>
    /// <param name="description">Describes the awaited state; used in the timeout failure message.</param>
    /// <param name="timeout">The maximum time to wait; <see cref="DefaultTimeout"/> when omitted.</param>
    /// <param name="cancellationToken">Cancels the wait, for example when the test is aborted.</param>
    /// <exception cref="TimeoutException">The condition did not hold within <paramref name="timeout"/>.</exception>
    public static async Task<T> WaitUntilAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> condition,
        string description,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? DefaultTimeout;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        var last = default(T);
        try
        {
            while (true)
            {
                last = await probe(deadline.Token);
                if (condition(last))
                {
                    return last;
                }

                await Task.Delay(DefaultInterval, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out after {limit} waiting until {description}. Last observed state: {last}.");
        }
    }

    /// <summary>
    /// Repeatedly evaluates <paramref name="condition"/> until it returns <see langword="true"/>.
    /// </summary>
    /// <param name="condition">Reads the current state and decides whether it is the awaited one.</param>
    /// <param name="description">Describes the awaited state; used in the timeout failure message.</param>
    /// <param name="timeout">The maximum time to wait; <see cref="DefaultTimeout"/> when omitted.</param>
    /// <param name="cancellationToken">Cancels the wait, for example when the test is aborted.</param>
    /// <exception cref="TimeoutException">The condition did not hold within <paramref name="timeout"/>.</exception>
    public static Task WaitUntilAsync(
        Func<CancellationToken, Task<bool>> condition,
        string description,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        WaitUntilAsync(condition, satisfied => satisfied, description, timeout, cancellationToken);

    /// <summary>
    /// Repeatedly evaluates the synchronous <paramref name="condition"/> until it returns <see langword="true"/>.
    /// </summary>
    /// <param name="condition">Decides whether the awaited in-memory state has been reached.</param>
    /// <param name="description">Describes the awaited state; used in the timeout failure message.</param>
    /// <param name="timeout">The maximum time to wait; <see cref="DefaultTimeout"/> when omitted.</param>
    /// <param name="cancellationToken">Cancels the wait, for example when the test is aborted.</param>
    /// <exception cref="TimeoutException">The condition did not hold within <paramref name="timeout"/>.</exception>
    public static Task WaitUntilAsync(
        Func<bool> condition,
        string description,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default) =>
        WaitUntilAsync(_ => Task.FromResult(condition()), description, timeout, cancellationToken);
}
