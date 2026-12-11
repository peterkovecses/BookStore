namespace BookStore.UI.UnitTests.Features.Authentication.Shared;

public sealed class AuthenticationPagesTests : BunitTestContext
{
    private const string ApiBaseAddress = "https://api.example.com";
    private const string VerificationLinkIdentifier = "bookStoreVerificationLink.take";
    private const string PasswordResetLinkIdentifier = "bookStoreVerificationLink.takePasswordReset";
    private const string SessionStorageGetItem = "sessionStorage.getItem";
    private const string VerificationCooldownKey = "bookstore.verification-resend-until";
    private const string PasswordRecoveryCooldownKey = "bookstore.password-recovery-until";
    private const string EncodedToken = "encoded-token";

    [Fact]
    public void Register_WhenOpened_ShouldRenderRequiredFields()
    {
        // Arrange
        string[] expected = ["firstName", "lastName", "email", "password", "confirmPassword"];
        var http = CreateHttpClient(HttpStatusCode.NoContent);
        Services.AddSingleton(new RegistrationClient(http));
        Services.AddSingleton(provider => new PasswordPolicyClient(http, provider.GetRequiredService<ILogger<PasswordPolicyClient>>()));

        // Act
        var sut = RenderComponent<Register>();

        // Assert
        var actual = sut.FindAll("input").Select(input => input.Id);
        actual.Should().Contain(expected);
    }

    [Fact]
    public void VerificationPending_WhenOpened_ShouldExplainNeutralResend()
    {
        // Arrange
        JSInterop.Setup<string?>(SessionStorageGetItem, VerificationCooldownKey).SetResult(null);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new RegistrationClient(CreateHttpClient(HttpStatusCode.NoContent)));

        // Act
        var sut = RenderComponent<VerificationPending>();

        // Assert
        sut.Find("p").TextContent.Should().Contain("If the address is eligible").And.Contain("Delivery is not guaranteed");
        sut.Find("#resendEmail").GetAttribute("type").Should().Be("email");
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, "[role=status]", "Your email is confirmed", "login")]
    [InlineData(HttpStatusCode.BadRequest, "[role=alert]", "invalid or expired", "verification-pending")]
    [InlineData(HttpStatusCode.TooManyRequests, "[role=alert]", "confirmation is unavailable", "verification-pending")]
    public void VerifyEmail_WhenApiResponds_ShouldRenderSafeFeedback(
        HttpStatusCode response, string feedbackSelector, string expected, string expectedLink)
    {
        // Arrange
        JSInterop.Setup<IdentityLink?>(VerificationLinkIdentifier).SetResult(new IdentityLink("user", EncodedToken));
        Services.AddSingleton(new RegistrationClient(CreateHttpClient(response)));

        // Act
        var sut = RenderComponent<VerifyEmail>();

        // Assert
        sut.WaitForAssertion(() => sut.Find(feedbackSelector).TextContent.Should().Contain(expected));
        LinkTargets(sut).Should().Contain(expectedLink);
        sut.Markup.Should().NotContain(EncodedToken);
    }

    [Fact]
    public void VerifyEmail_WhenLinkIsMissing_ShouldOfferResend()
    {
        // Arrange
        const string expectedLink = "verification-pending";
        JSInterop.Setup<IdentityLink?>(VerificationLinkIdentifier).SetResult(null);
        Services.AddSingleton(new RegistrationClient(CreateHttpClient(HttpStatusCode.NoContent)));

        // Act
        var sut = RenderComponent<VerifyEmail>();

        // Assert
        sut.WaitForAssertion(() => sut.Find("[role=alert]").TextContent.Should().Contain("invalid or expired"));
        LinkTargets(sut).Should().Contain(expectedLink);
    }

    [Fact]
    public void ForgotPassword_WhenOpened_ShouldExplainNeutralResponse()
    {
        // Arrange
        const string expectedLink = "login";
        JSInterop.Setup<string?>(SessionStorageGetItem, PasswordRecoveryCooldownKey).SetResult(null);
        AddPasswordRecoveryServices();

        // Act
        var sut = RenderComponent<ForgotPassword>();

        // Assert
        sut.Find("p").TextContent.Should().Contain("If the address is eligible");
        sut.Find("#email").GetAttribute("type").Should().Be("email");
        LinkTargets(sut).Should().Contain(expectedLink);
    }

    [Fact]
    public void ResetPassword_WhenLinkIsMissing_ShouldOfferNewLinkWithoutPasswordForm()
    {
        // Arrange
        JSInterop.Setup<IdentityLink?>(PasswordResetLinkIdentifier).SetResult(null);
        AddPasswordRecoveryServices();

        // Act
        var sut = RenderComponent<ResetPassword>();

        // Assert
        AssertNewLinkOffered(sut);
    }

    [Fact]
    public void ResetPassword_WhenLinkIsValid_ShouldRenderPasswordFieldsWithoutLinkData()
    {
        // Arrange
        const string userId = "user-1";
        JSInterop.Setup<IdentityLink?>(PasswordResetLinkIdentifier).SetResult(new IdentityLink(userId, EncodedToken));
        AddPasswordRecoveryServices();

        // Act
        var sut = RenderComponent<ResetPassword>();

        // Assert
        sut.Find("#newPassword").GetAttribute("type").Should().Be("password");
        sut.Find("#confirmPassword").GetAttribute("type").Should().Be("password");
        sut.Markup.Should().NotContain(EncodedToken).And.NotContain(userId);
    }

    [Theory]
    [InlineData("", "encoded-token")]
    [InlineData("user-1", "")]
    [InlineData("user-1", "invalid%token")]
    [InlineData("user-1", "invalid token")]
    public void ResetPassword_WhenLinkIsMalformed_ShouldOfferNewLinkWithoutPasswordForm(string userId, string token)
    {
        // Arrange
        JSInterop.Setup<IdentityLink?>(PasswordResetLinkIdentifier).SetResult(new IdentityLink(userId, token));
        AddPasswordRecoveryServices();

        // Act
        var sut = RenderComponent<ResetPassword>();

        // Assert
        AssertNewLinkOffered(sut);
    }

    private static void AssertNewLinkOffered(IRenderedComponent<ResetPassword> sut)
    {
        sut.Find("[role=alert]").TextContent.Should().Contain("invalid, expired or already used");
        LinkTargets(sut).Should().Contain("forgot-password");
        sut.FindAll("#newPassword").Should().BeEmpty();
    }

    private static IEnumerable<string?> LinkTargets(IRenderedFragment sut) =>
        sut.FindAll("a").Select(link => link.GetAttribute("href"));

    private void AddPasswordRecoveryServices()
    {
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new PasswordRecoveryClient(CreateHttpClient(HttpStatusCode.NoContent)));
        Services.AddSingleton(new AuthenticationSession(CreateHttpClient(HttpStatusCode.NoContent), new TestSessionLock()));
    }

    private static HttpClient CreateHttpClient(HttpStatusCode status) =>
        new(new Handler(status)) { BaseAddress = new Uri(ApiBaseAddress) };

    private sealed class Handler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class TestSessionLock : ISessionLock
    {
        public Task AcquireAsync() => Task.CompletedTask;
        public Task ReleaseAsync() => Task.CompletedTask;
    }
}
