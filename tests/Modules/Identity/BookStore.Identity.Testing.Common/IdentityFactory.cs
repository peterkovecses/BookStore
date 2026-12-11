namespace BookStore.Identity.Testing.Common;

public sealed class IdentityFactory : MsSqlWebApplicationFactory<Program, DbContext>
{
    public ConcurrentBag<string> GeneratedIds { get; } = [];
    public RecordingLoggerProvider Logs { get; } = new();

    /// <summary>
    /// Clears the state recorded by the shared factory so that every test observes only its own ids and logs.
    /// </summary>
    public void ClearRecordedState()
    {
        GeneratedIds.Clear();
        Logs.Messages.Clear();
    }

    protected override Task InitializeDatabaseAsync(IServiceProvider serviceProvider) =>
        serviceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:book-covers", "UseDevelopmentStorage=true");
        builder.UseSetting("Identity:PasswordRecovery:RateLimiting:Forgot:PermitLimit", "1000");
        builder.UseSetting("Identity:PasswordRecovery:RateLimiting:Reset:PermitLimit", "1000");
        builder.ConfigureServices(services =>
        {
            var idGenerator = Substitute.For<IUserIdGenerator>();
            idGenerator.Create().Returns(_ =>
            {
                var id = Guid.NewGuid().ToString();
                GeneratedIds.Add(id);

                return id;
            });
            services.RemoveAll<IUserIdGenerator>();
            services.AddSingleton(idGenerator);
        });
    }

    protected override void ConfigureCustomServices(IServiceCollection services)
    {
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(logging =>
            logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs)));
    }

    public sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Messages);
        public void Dispose() { }

        private sealed class RecordingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
        }
    }
}
