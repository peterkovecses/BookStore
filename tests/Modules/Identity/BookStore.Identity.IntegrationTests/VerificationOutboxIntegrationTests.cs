namespace BookStore.Identity.IntegrationTests;

[Collection("Identity Integration")]
public sealed class VerificationOutboxIntegrationTests(IdentityFactory factory)
    : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task ExecuteAsync_WhenVerificationExpiresAndIsResent_ShouldDeliverFreshLinkAndConfirmAccount()
    {
        // Arrange
        const string registrationPath = "/api/identity/registration";
        const string resendPath = "/api/identity/verification/resend";
        const string confirmationPath = "/api/identity/verification/confirmation";
        var cancellationToken = TestContext.Current.CancellationToken;
        var email = $"{Guid.NewGuid():N}@example.com";
        var clock = new AdjustableTimeProvider();
        await using var host = Factory.WithMailpitDelivery(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        }));
        using var client = host.CreateClient();
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        using var mailpit = new HttpClient { BaseAddress = Factory.MailpitAddress };
        using var registration = await client.PostAsJsonAsync(registrationPath, new RegistrationRequest
        {
            Email = email,
            Password = "Password1!",
            FirstName = "Jane",
            LastName = "Doe"
        }, cancellationToken);
        registration.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var user = await db.Users.SingleAsync(item => item.Email == email, cancellationToken);
        var original = await db.OutboxMessages.SingleAsync(cancellationToken);
        var circuit = host.Services.GetRequiredService<IEmailDispatchAvailability>();
        circuit.GetType().GetMethod("Complete")!.Invoke(circuit, [false, true, false]);
        circuit.GetAvailability().IsAvailable.Should().BeFalse();
        var worker = ActivatorUtilities.CreateInstance<OutboxWorker<IdentityOutboxStore>>(host.Services);

        try
        {
            // Act
            await worker.StartAsync(cancellationToken);
            var deferred = await WaitForDeferralAsync(db, original.Id, cancellationToken);
            deferred.AttemptCount.Should().Be(0);
            deferred.CumulativeAttemptCount.Should().Be(0);
            using var deferredMessages = await mailpit.GetFromJsonAsync<JsonDocument>("/api/v1/messages", cancellationToken);
            deferredMessages!.RootElement.GetProperty("total").GetInt32().Should().Be(0);
            await worker.StopAsync(cancellationToken);
            worker.Dispose();
            var originalEvent = JsonSerializer.Deserialize<VerificationEmailRequested>(original.Payload)!;
            clock.Advance(originalEvent.ExpiresAt.AddSeconds(1) - clock.GetUtcNow());
            await db.OutboxMessages.Where(item => item.Id == original.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.NextAttemptAt, (DateTimeOffset?)null), cancellationToken);
            worker = ActivatorUtilities.CreateInstance<OutboxWorker<IdentityOutboxStore>>(host.Services);
            await worker.StartAsync(cancellationToken);
            await WaitForStatusAsync(db, original.Id, OutboxStatus.Expired, cancellationToken);
            using var emptyMessages = await mailpit.GetFromJsonAsync<JsonDocument>("/api/v1/messages", cancellationToken);
            emptyMessages!.RootElement.GetProperty("total").GetInt32().Should().Be(0);
            using var resend = await client.PostAsJsonAsync(resendPath, new { Email = email }, cancellationToken);
            resend.StatusCode.Should().Be(HttpStatusCode.NoContent);
            var fresh = (await Polling.WaitUntilAsync(
                token => db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(
                    item => item.Id != original.Id && item.EventType == VerificationRequestFactory.EventType, token),
                message => message is not null,
                "a fresh verification outbox message is queued",
                cancellationToken: cancellationToken))!;
            await WaitForStatusAsync(db, fresh.Id, OutboxStatus.Completed, cancellationToken);
            using var messages = await mailpit.GetFromJsonAsync<JsonDocument>("/api/v1/messages", cancellationToken);
            var id = messages!.RootElement.GetProperty("messages")[0].GetProperty("ID").GetString();
            using var message = await mailpit.GetFromJsonAsync<JsonDocument>($"/api/v1/message/{id}", cancellationToken);
            var text = message!.RootElement.GetProperty("Text").GetString()!;
            var link = Regex.Match(text, @"https://[^\s]+").Value;
            var query = QueryHelpers.ParseQuery(new Uri(link).Query);
            using var confirmation = await client.PostAsJsonAsync(confirmationPath, new
            {
                UserId = query["userId"].ToString(),
                Token = query["token"].ToString()
            }, cancellationToken);
            db.ChangeTracker.Clear();
            var confirmed = await db.Users.SingleAsync(item => item.Id == user.Id, cancellationToken);

            // Assert
            messages.RootElement.GetProperty("total").GetInt32().Should().Be(1);
            new Uri(link).GetLeftPart(UriPartial.Path).Should().Be("https://localhost/verify-email");
            query["userId"].ToString().Should().Be(user.Id);
            query["token"].ToString().Should().NotBeNullOrEmpty();
            fresh.Id.Should().NotBe(original.Id);
            confirmation.StatusCode.Should().Be(HttpStatusCode.NoContent);
            confirmed.EmailConfirmed.Should().BeTrue();
        }

        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
        }
    }

    private static Task<OutboxMessage> WaitForDeferralAsync(IdentityDbContext db, Guid id, CancellationToken cancellationToken) =>
        Polling.WaitUntilAsync(
            token => db.OutboxMessages.AsNoTracking().SingleAsync(item => item.Id == id, token),
            message => message.Status == OutboxStatus.Pending && message.NextAttemptAt is not null,
            $"outbox message {id} is deferred",
            cancellationToken: cancellationToken);

    private static Task WaitForStatusAsync(IdentityDbContext db, Guid id, OutboxStatus status, CancellationToken cancellationToken) =>
        Polling.WaitUntilAsync(
            token => db.OutboxMessages.AsNoTracking().AnyAsync(item => item.Id == id && item.Status == status, token),
            $"outbox message {id} is {status}",
            cancellationToken: cancellationToken);
}
