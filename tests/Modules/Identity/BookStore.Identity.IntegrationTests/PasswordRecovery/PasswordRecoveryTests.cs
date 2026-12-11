namespace BookStore.Identity.IntegrationTests.PasswordRecovery;

[Collection("Identity Integration")]
public sealed class PasswordRecoveryTests(IdentityFactory factory)
    : IdentityIntegrationTestBase(factory), IClassFixture<IdentityFactory>
{
    private const string OldPassword = "Password1!";
    private const string NewPassword = "Different2!";
    private const string ResetPath = "/api/identity/password/reset";
    private const string ForgotPath = "/api/identity/password/forgot";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reset_WhenTokenIsValid_ShouldConfirmAccountAndRevokeAllSessions(bool confirmed)
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(confirmed);
        await AddSessionAsync(userId);
        await AddSessionAsync(userId);
        using var sut = Factory.CreateClient();

        // Act
        using var actual = await sut.PostAsJsonAsync(ResetPath, new { UserId = userId, Token = token, NewPassword },
            TestContext.Current.CancellationToken);
        using var repeated = await sut.PostAsJsonAsync(ResetPath, new { UserId = userId, Token = token, NewPassword },
            TestContext.Current.CancellationToken);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(email))!;

        // Assert
        actual.StatusCode.Should().Be(HttpStatusCode.NoContent);
        repeated.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        user.EmailConfirmed.Should().BeTrue();
        (await users.CheckPasswordAsync(user, NewPassword)).Should().BeTrue();
        (await users.CheckPasswordAsync(user, OldPassword)).Should().BeFalse();
        (await db.RefreshTokens.Where(item => item.UserId == userId).AllAsync(item => item.Revoked,
            TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Theory]
    [InlineData("invalid", "Different2!")]
    [InlineData("tampered", "Different2!")]
    [InlineData("valid", "weak")]
    public async Task Reset_WhenTokenOrPasswordIsInvalid_ShouldPreservePasswordAndSessions(string tokenKind, string password)
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(false);
        await AddSessionAsync(userId);
        using var sut = Factory.CreateClient();

        // Act
        using var actual = await sut.PostAsJsonAsync(ResetPath, new
        {
            UserId = userId,
            Token = tokenKind switch
            {
                "valid" => token,
                "tampered" => (token[0] == 'A' ? "B" : "A") + token[1..],
                _ => "invalid"
            },
            NewPassword = password
        }, TestContext.Current.CancellationToken);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(email))!;

        // Assert
        actual.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        user.EmailConfirmed.Should().BeFalse();
        (await users.CheckPasswordAsync(user, OldPassword)).Should().BeTrue();
        (await db.RefreshTokens.SingleAsync(item => item.UserId == userId, TestContext.Current.CancellationToken)).Revoked.Should().BeFalse();
    }

    [Fact]
    public async Task Reset_WhenRequestsRace_ShouldAllowOnlyOneSuccess()
    {
        // Arrange
        var (userId, _, token) = await CreateUserAsync(true);
        await AddSessionAsync(userId);
        using var sut = Factory.CreateClient();
        await using var otherHost = Factory.WithWebHostBuilder(_ => { });
        using var other = otherHost.CreateClient();
        var request = new { UserId = userId, Token = token, NewPassword };

        // Act
        var responses = await Task.WhenAll(sut.PostAsJsonAsync(ResetPath, request, TestContext.Current.CancellationToken),
            other.PostAsJsonAsync(ResetPath, request, TestContext.Current.CancellationToken));

        // Assert
        responses.Select(response => response.StatusCode).Should().BeEquivalentTo([HttpStatusCode.NoContent, HttpStatusCode.BadRequest]);
        foreach (var response in responses) response.Dispose();
    }

    [Fact]
    public async Task Reset_WhenRevocationFails_ShouldRollBackPasswordAndConfirmation()
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(false);
        await AddSessionAsync(userId);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER [identity].[FailPasswordRecoveryTest] ON [identity].[RefreshTokens] AFTER UPDATE AS THROW 51000, 'Simulated failure', 1;",
            TestContext.Current.CancellationToken);
        try
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var sut = new ResetPasswordHandler(scope.ServiceProvider.GetRequiredService<IIdentityDbContext>(), users);
            var command = new ResetPasswordCommand(userId, token, NewPassword);

            // Act
            var act = () => sut.HandleAsync(command, TestContext.Current.CancellationToken);

            // Assert
            await act.Should().ThrowAsync<SqlException>();
            using var verifyScope = Factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var verifyUsers = verifyScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await verifyUsers.FindByEmailAsync(email))!;
            user.EmailConfirmed.Should().BeFalse();
            (await verifyUsers.CheckPasswordAsync(user, OldPassword)).Should().BeTrue();
            (await verifyDb.RefreshTokens.SingleAsync(item => item.UserId == userId, TestContext.Current.CancellationToken)).Revoked.Should().BeFalse();
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [identity].[FailPasswordRecoveryTest]", CancellationToken.None);
        }
    }

    [Fact]
    public async Task Forgot_WhenAccountExistsOrIsUnknown_ShouldPersistIndistinguishableProtectedRequests()
    {
        // Arrange
        var (_, email, _) = await CreateUserAsync(true);
        var unknown = $"{Guid.NewGuid():N}@example.com";
        using var sut = Factory.CreateClient();

        // Act
        using var existing = await sut.PostAsJsonAsync(ForgotPath, new { Email = email }, TestContext.Current.CancellationToken);
        using var missing = await sut.PostAsJsonAsync(ForgotPath, new { Email = unknown }, TestContext.Current.CancellationToken);
        using var existingRepeated = await sut.PostAsJsonAsync(ForgotPath, new { Email = email }, TestContext.Current.CancellationToken);
        using var missingRepeated = await sut.PostAsJsonAsync(ForgotPath, new { Email = unknown }, TestContext.Current.CancellationToken);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var messages = await db.OutboxMessages.Where(item => item.EventType == PasswordRecoveryRequested.EventType)
            .OrderByDescending(item => item.CreatedAt).Take(2).ToListAsync(TestContext.Current.CancellationToken);

        // Assert
        existing.StatusCode.Should().Be(HttpStatusCode.NoContent);
        missing.StatusCode.Should().Be(existing.StatusCode);
        existing.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(60));
        missing.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(60));
        existingRepeated.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        missingRepeated.StatusCode.Should().Be(existingRepeated.StatusCode);
        existingRepeated.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero);
        missingRepeated.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero);
        messages.Should().HaveCount(2);
        messages.Should().OnlyContain(item => !item.Payload.Contains(email) && !item.Payload.Contains(unknown));
    }

    [Fact]
    public async Task Forgot_WhenConcurrentAcrossHostsAndCooldownExpires_ShouldQueueOncePerWindow()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(_ => now);
        WebApplicationFactory<Program> CreateHost() => Factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
            }));
        await using var firstHost = CreateHost();
        await using var secondHost = CreateHost();
        using var first = firstHost.CreateClient();
        using var second = secondHost.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        var cancellationToken = TestContext.Current.CancellationToken;
        using var scope = firstHost.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var initial = await db.OutboxMessages.CountAsync(message => message.EventType == PasswordRecoveryRequested.EventType, cancellationToken);

        // Act
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(index =>
            (index % 2 == 0 ? first : second).PostAsJsonAsync(ForgotPath, new { Email = email }, cancellationToken)));
        await using var restartedHost = CreateHost();
        using var restarted = restartedHost.CreateClient();
        now = now.AddSeconds(59);
        using var beforeExpiry = await restarted.PostAsJsonAsync(ForgotPath, new { Email = email.ToUpperInvariant() }, cancellationToken);
        now = now.AddSeconds(1);
        using var atExpiry = await restarted.PostAsJsonAsync(ForgotPath, new { Email = email }, cancellationToken);
        using var verification = await restarted.PostAsJsonAsync("/api/identity/verification/resend", new { Email = email }, cancellationToken);

        // Assert
        responses.Count(response => response.StatusCode == HttpStatusCode.NoContent).Should().Be(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(7);
        beforeExpiry.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        beforeExpiry.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(1));
        atExpiry.StatusCode.Should().Be(HttpStatusCode.NoContent);
        atExpiry.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(60));
        verification.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await db.OutboxMessages.CountAsync(message => message.EventType == PasswordRecoveryRequested.EventType, cancellationToken))
            .Should().Be(initial + 2);
        foreach (var response in responses) response.Dispose();
    }

    [Fact]
    public async Task Forgot_WhenOutboxInsertFails_ShouldRollBackCooldown()
    {
        // Arrange
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<IEmailRequestCooldownStore>();
        var email = $"{Guid.NewGuid():N}@example.com";
        var id = Guid.NewGuid();
        var message = new OutboxMessage
        {
            Id = id, EventType = PasswordRecoveryRequested.EventType, Payload = "{}", CorrelationId = id.ToString(),
            CreatedAt = TimeProvider.System.GetUtcNow()
        };
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var duplicate = new OutboxMessage
        {
            Id = id, EventType = message.EventType, Payload = "{}", CorrelationId = id.ToString(), CreatedAt = message.CreatedAt
        };

        // Act
        Func<Task> act = async () => await store.EnqueueAsync(EmailRequestPurpose.PasswordRecovery, email, duplicate, TestContext.Current.CancellationToken);

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        using var verifyScope = Factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"password-recovery:{email.ToUpperInvariant()}")));
        (await verify.VerificationResendCooldowns.AnyAsync(item => item.EmailHash == hash, TestContext.Current.CancellationToken))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Forgot_WhenRateLimitIsExceeded_ShouldRejectFurtherRequests()
    {
        // Arrange
        await using var host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:PasswordRecovery:RateLimiting:Forgot:PermitLimit", "1"));
        using var sut = host.CreateClient();
        var firstRequest = new { Email = $"{Guid.NewGuid():N}@example.com" };
        var secondRequest = new { Email = $"{Guid.NewGuid():N}@example.com" };

        // Act
        using var first = await sut.PostAsJsonAsync(ForgotPath, firstRequest, TestContext.Current.CancellationToken);
        using var second = await sut.PostAsJsonAsync(ForgotPath, secondRequest, TestContext.Current.CancellationToken);

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.NoContent);
        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData(ForgotPath, "{}")]
    [InlineData(ForgotPath, """{"email":null}""")]
    [InlineData(ForgotPath, """{"email":""}""")]
    [InlineData(ResetPath, "{}")]
    [InlineData(ResetPath, """{"userId":null,"token":"token","newPassword":"Password1!"}""")]
    [InlineData(ResetPath, """{"userId":"user","token":null,"newPassword":"Password1!"}""")]
    [InlineData(ResetPath, """{"userId":"user","token":"token","newPassword":null}""")]
    [InlineData(ResetPath, """{"userId":"","token":"","newPassword":""}""")]
    public async Task Endpoint_WhenRequiredFieldsAreMissingNullOrEmpty_ShouldReturnBadRequest(string path, string json)
    {
        // Arrange
        using var sut = Factory.CreateClient();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        // Act
        using var actual = await sut.PostAsync(path, content, TestContext.Current.CancellationToken);
        var body = await actual.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        actual.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.ToLowerInvariant().Should().NotContain("exception");
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("status").GetInt32().Should().Be((int)HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reset_WhenRateLimitIsExceeded_ShouldRejectFurtherRequests()
    {
        // Arrange
        await using var host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:PasswordRecovery:RateLimiting:Reset:PermitLimit", "1"));
        using var sut = host.CreateClient();
        var request = new { UserId = "unknown", Token = "invalid", NewPassword };

        // Act
        using var first = await sut.PostAsJsonAsync(ResetPath, request, TestContext.Current.CancellationToken);
        using var second = await sut.PostAsJsonAsync(ResetPath, request, TestContext.Current.CancellationToken);

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Reset_WhenOldSessionsExist_ShouldRequireNewLogin()
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(true);
        using var sut = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = false
        });
        using var login = await SendAuthenticationAsync(sut, "/api/identity/login", new { Email = email, Password = OldPassword });
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        // Act
        using var reset = await sut.PostAsJsonAsync(ResetPath, new { UserId = userId, Token = token, NewPassword },
            TestContext.Current.CancellationToken);
        using var refresh = await SendAuthenticationAsync(sut, "/api/identity/refresh", cookie: cookie);
        using var newLogin = await SendAuthenticationAsync(sut, "/api/identity/login", new { Email = email, Password = NewPassword });

        // Assert
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        newLogin.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reset_WhenRefreshRaces_ShouldRevokeAnyIssuedSuccessor()
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(true);
        using var sut = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = false
        });
        using var login = await SendAuthenticationAsync(sut, "/api/identity/login", new { Email = email, Password = OldPassword });
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        // Act
        var responses = await Task.WhenAll(
            sut.PostAsJsonAsync(ResetPath, new { UserId = userId, Token = token, NewPassword }, TestContext.Current.CancellationToken),
            SendAuthenticationAsync(sut, "/api/identity/refresh", cookie: cookie));
        using var reset = responses[0];
        using var refresh = responses[1];
        var refreshCookie = refresh.StatusCode == HttpStatusCode.OK
            ? refresh.Headers.GetValues("Set-Cookie").Single().Split(';')[0]
            : cookie;
        using var successor = await SendAuthenticationAsync(sut, "/api/identity/refresh", cookie: refreshCookie);

        // Assert
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        successor.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        refresh.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Reset_WhenOldPasswordLoginRaces_ShouldNotLeaveAnActiveSession()
    {
        // Arrange
        var (userId, email, token) = await CreateUserAsync(true);
        using var sut = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = false
        });

        // Act
        var responses = await Task.WhenAll(
            sut.PostAsJsonAsync(ResetPath, new { UserId = userId, Token = token, NewPassword }, TestContext.Current.CancellationToken),
            SendAuthenticationAsync(sut, "/api/identity/login", new { Email = email, Password = OldPassword }));
        using var reset = responses[0];
        using var login = responses[1];
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var activeSessions = await db.RefreshTokens.CountAsync(item => item.UserId == userId && !item.Revoked,
            TestContext.Current.CancellationToken);

        // Assert
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        login.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Unauthorized);
        activeSessions.Should().Be(0);
    }

    private static async Task<HttpResponseMessage> SendAuthenticationAsync(HttpClient client, string path, object? body = null, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Origin", "https://ui.example.test");
        request.Headers.Add("X-BookStore-Request", "1");
        if (body is not null) request.Content = JsonContent.Create(body);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<(string UserId, string Email, string Token)> CreateUserAsync(bool confirmed)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(), Email = email, UserName = email,
            FirstName = "Jane", LastName = "Doe", EmailConfirmed = confirmed
        };
        (await users.CreateAsync(user, OldPassword)).Succeeded.Should().BeTrue();
        var token = await users.GeneratePasswordResetTokenAsync(user);

        return (user.Id, email, WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)));
    }

    private async Task AddSessionAsync(string userId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.RefreshTokens.Add(new RefreshToken
        {
            Hash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), FamilyId = Guid.NewGuid(),
            UserId = userId, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
