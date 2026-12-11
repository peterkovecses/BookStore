namespace BookStore.Testing.Common.Integration;

/// <summary>
/// Specialized WebApplicationFactory for integration testing with EF Core and MSSQL support.
/// Handles database initialization, migrations, and respawning.
/// </summary>
/// <typeparam name="TMarker">Assembly marker interface for API project identification</typeparam>
/// <typeparam name="TDbContext">The DbContext type to use for this API</typeparam>
public abstract class MsSqlWebApplicationFactory<TMarker, TDbContext> : BaseWebApplicationFactory<TMarker>, IDatabaseResettable
    where TMarker : class
    where TDbContext : DbContext
{
    private readonly MsSqlContainer _dbContainer = new MsSqlBuilder(ContainerImages.MsSql)
        .Build();

    private DbConnection _dbConnection = null!;
    private Respawner _respawner = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        
        builder.UseSetting("ConnectionStrings:BookStoreDb", GetConnectionString());
        
        builder.ConfigureTestServices(ConfigureDatabase);
    }

    /// <summary>
    /// Configure the database context. Override when the application's own registration does not use the
    /// <c>BookStoreDb</c> connection string that this factory points at the container.
    /// </summary>
    protected virtual void ConfigureDatabase(IServiceCollection services)
    {
    }

    /// <summary>
    /// Gets the database connection string from the container.
    /// </summary>
    protected string GetConnectionString() => _dbContainer.GetConnectionString();

    /// <summary>
    /// Resets the database to a clean state for the next test.
    /// </summary>
    public virtual async Task ResetDatabaseAsync()
    {
        if (_respawner is not null)
        {
            await _respawner.ResetAsync(_dbConnection);
        }
    }

    /// <summary>
    /// Initialize the test factory and database container.
    /// </summary>
    public override async ValueTask InitializeAsync()
    {
        await _dbContainer.StartAsync();
        
        var connectionString = GetConnectionString();
        _dbConnection = new SqlConnection(connectionString);

        await base.InitializeAsync();

        using var scope = Services.CreateScope();
        await InitializeDatabaseAsync(scope.ServiceProvider);

        await InitializeRespawnerAsync();
    }

    /// <summary>
    /// Initializes the database by applying migrations.
    /// </summary>
    /// <param name="serviceProvider">The service provider to resolve dependencies.</param>
    protected virtual async Task InitializeDatabaseAsync(IServiceProvider serviceProvider)
    {
        var dbContext = serviceProvider.GetRequiredService<TDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    /// <summary>
    /// Cleanup resources (database container and connection).
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            try
            {
                if (_dbConnection is not null)
                {
                    await _dbConnection.DisposeAsync();
                }
            }
            finally
            {
                await _dbContainer.DisposeAsync();
            }
        }
    }

    private async Task InitializeRespawnerAsync()
    {
        await _dbConnection.OpenAsync();
        _respawner = await Respawner.CreateAsync(
            _dbConnection,
            new RespawnerOptions
            {
                DbAdapter = DbAdapter.SqlServer,
                TablesToIgnore = [new Respawn.Graph.Table("__EFMigrationsHistory")]
            });
    }
}