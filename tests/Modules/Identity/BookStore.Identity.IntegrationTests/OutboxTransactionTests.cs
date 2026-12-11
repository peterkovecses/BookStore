namespace BookStore.Identity.IntegrationTests;

[Collection("Identity Integration")]
public class OutboxTransactionTests(IdentityFactory factory)
    : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task SaveChanges_WhenUserAndOutboxMessageAreCommitted_ShouldPersistBoth()
    {
        // Arrange
        using var scope = Factory.Services.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var userId = Guid.NewGuid().ToString();
        var eventId = Guid.NewGuid();
        sut.Users.Add(CreateUser(userId));
        sut.OutboxMessages.Add(CreateMessage(eventId));

        // Act
        await sut.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        using var verificationScope = Factory.Services.CreateScope();
        var verification = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await verification.Users.AnyAsync(user => user.Id == userId, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await verification.OutboxMessages.AnyAsync(message => message.Id == eventId, TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Fact]
    public async Task SaveChanges_WhenTransactionIsRolledBack_ShouldPersistNeitherUserNorOutboxMessage()
    {
        // Arrange
        using var scope = Factory.Services.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var userId = Guid.NewGuid().ToString();
        var eventId = Guid.NewGuid();
        var control = new OutboxWorkerTests.WorkerControl();
        await using var services = OutboxWorkerTests.CreateServices(sut.Database.GetConnectionString()!, control);
        var worker = ActivatorUtilities.CreateInstance<OutboxWorker<IdentityOutboxStore>>(services);

        // Act
        await sut.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await sut.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            sut.Users.Add(CreateUser(userId));
            sut.OutboxMessages.Add(CreateMessage(eventId));
            await sut.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        });
        var sentinel = CreateMessage(Guid.NewGuid(), JsonSerializer.Serialize(new OutboxWorkerTests.TestEvent(Slow: false)));
        sut.OutboxMessages.Add(sentinel);
        await sut.SaveChangesAsync(TestContext.Current.CancellationToken);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Polling.WaitUntilAsync(
            cancellationToken => sut.OutboxMessages.AsNoTracking()
                .AnyAsync(message => message.Id == sentinel.Id && message.Status == OutboxStatus.Completed, cancellationToken),
            $"the committed sentinel message {sentinel.Id} is processed",
            cancellationToken: TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);
        worker.Dispose();

        // Assert
        using var verificationScope = Factory.Services.CreateScope();
        var verification = verificationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await verification.Users.AnyAsync(user => user.Id == userId, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await verification.OutboxMessages.AnyAsync(message => message.Id == eventId, TestContext.Current.CancellationToken)).Should().BeFalse();
        control.EventIds.Should().Equal(sentinel.Id);
    }

    private static ApplicationUser CreateUser(string id) => new()
    {
        Id = id,
        FirstName = "Test",
        LastName = "Producer"
    };

    private static OutboxMessage CreateMessage(Guid id, string payload = "{}") => new()
    {
        Id = id,
        EventType = "test.event.v1",
        Payload = payload,
        CorrelationId = id.ToString(),
        CreatedAt = DateTimeOffset.UtcNow
    };
}
