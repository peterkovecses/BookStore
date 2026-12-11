namespace BookStore.Testing.Common.Integration;

/// <summary>
/// Generic base class for integration tests using a factory with database reset capability.
/// </summary>
/// <typeparam name="TMarker">The marker type for the WebApplicationFactory</typeparam>
/// <typeparam name="TFactory">The WebApplicationFactory type that implements IAsyncLifetime and IDatabaseResettable</typeparam>
public abstract class IntegrationTestBase<TMarker, TFactory>(TFactory factory) : IAsyncLifetime
    where TMarker : class
    where TFactory : WebApplicationFactory<TMarker>, IAsyncLifetime
{
    /// <summary>
    /// The HTTP client to use for API calls.
    /// </summary>
    protected readonly HttpClient Client = factory.CreateClient();

    /// <summary>
    /// The factory instance used to create the HTTP client.
    /// </summary>
    protected readonly TFactory Factory = factory;

    /// <summary>
    /// The user ID used for the token when <see cref="SetAuthHeader"/> is called without one.
    /// </summary>
    protected const int DefaultUserId = 1;

    /// <summary>
    /// Set the authorization header with a JWT token.
    /// </summary>
    /// <param name="userId">The user ID to use for the token.</param>
    protected void SetAuthHeader(int userId = DefaultUserId)
    {
        var authToken = JwtHelpers.GenerateToken(userId);
        Client.DefaultRequestHeaders.SetAuthorizationHeader(authToken);
    }

    /// <summary>
    /// Initialize the test (called before each test).
    /// </summary>
    public virtual ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Cleanup after the test (reset database).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Factory is IDatabaseResettable resettable)
        {
            await resettable.ResetDatabaseAsync();
        }
    }
}