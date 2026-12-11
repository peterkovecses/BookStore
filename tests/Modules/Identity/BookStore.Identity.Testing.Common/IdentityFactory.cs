namespace BookStore.Identity.Testing.Common;

/// <summary>
/// Shared Identity test host backed by a SQL Server and a Mailpit container.
/// The default host keeps email delivery disabled; use <see cref="WithMailpitDelivery"/> for tests that deliver email.
/// </summary>
public sealed class IdentityFactory : MsSqlWebApplicationFactory<Program, DbContext>
{
    private const int SmtpPort = 1025;
    private const int HttpPort = 8025;
    private readonly IContainer _mailpit = new ContainerBuilder(ContainerImages.Mailpit)
        .WithPortBinding(SmtpPort, true)
        .WithPortBinding(HttpPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(SmtpPort))
        .Build();

    public ConcurrentBag<string> GeneratedIds { get; } = [];
    public RecordingLoggerProvider Logs { get; } = new();
    public Uri MailpitAddress => new($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(HttpPort)}");

    /// <summary>
    /// Clears the state recorded by the shared factory so that every test observes only its own ids and logs.
    /// </summary>
    public void ClearRecordedState()
    {
        GeneratedIds.Clear();
        Logs.Messages.Clear();
    }

    /// <summary>
    /// Creates a separate host that delivers email to Mailpit with short outbox and SMTP circuit timings.
    /// The host owns its own singletons (such as the SMTP circuit breaker), so changes to them do not leak to other tests.
    /// </summary>
    public WebApplicationFactory<Program> WithMailpitDelivery(Action<IWebHostBuilder>? configure = null) =>
        WithWebHostBuilder(builder =>
        {
            builder.UseSetting("EmailDispatcher:Smtp:Host", _mailpit.Hostname);
            builder.UseSetting("EmailDispatcher:Smtp:Port", _mailpit.GetMappedPublicPort(SmtpPort).ToString());
            builder.UseSetting("EmailDispatcher:Smtp:Security", "None");
            builder.UseSetting("EmailDispatcher:Smtp:Username", "");
            builder.UseSetting("EmailDispatcher:Smtp:Password", "");
            builder.UseSetting("EmailDispatcher:Smtp:FromAddress", "sender@example.com");
            builder.UseSetting("EmailDispatcher:Smtp:MaxAttempts", "1");
            builder.UseSetting("EmailDispatcher:Smtp:CircuitFailureThreshold", "1");
            builder.UseSetting("EmailDispatcher:Smtp:CircuitBreakSeconds", "5");
            builder.UseSetting("Identity:Verification:TokenLifetime", "00:00:20");
            builder.UseSetting("Outbox:PollInterval", "00:00:00.100");
            builder.ConfigureServices(services =>
            {
                // Mailpit is a local, unauthenticated test sink; retain the production validator with a development environment.
                var descriptor = services.Single(service =>
                    service.ImplementationType?.FullName == "BookStore.EmailDispatcher.Infrastructure.Smtp.SmtpSettingsValidator");
                services.Remove(descriptor);
                var environment = Substitute.For<IHostEnvironment>();
                environment.EnvironmentName.Returns(Environments.Development);
                services.AddSingleton(descriptor.ServiceType, Activator.CreateInstance(descriptor.ImplementationType!, environment)!);
            });
            configure?.Invoke(builder);
        });

    /// <summary>
    /// Resets the database and removes every message captured by Mailpit.
    /// </summary>
    public override async Task ResetDatabaseAsync()
    {
        await base.ResetDatabaseAsync();
        using var mailpit = new HttpClient { BaseAddress = MailpitAddress };
        using var response = await mailpit.DeleteAsync("/api/v1/messages");
        response.EnsureSuccessStatusCode();
    }

    public override async ValueTask InitializeAsync()
    {
        await _mailpit.StartAsync();
        await base.InitializeAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            await _mailpit.DisposeAsync();
        }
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
