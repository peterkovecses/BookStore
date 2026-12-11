namespace BookStore.UI.UnitTests.Features.Authentication.Registration;

public sealed class RegistrationFormTests : BunitTestContext
{
    private const string WeakPassword = "weak";
    private const string RegistrationUnavailableMessage = "Registration is unavailable. Please try again.";

    [Theory]
    [InlineData("")]
    [InlineData("Different1!")]
    public void Submit_WhenConfirmationIsInvalid_ShouldShowFeedbackAndClearPasswords(string confirmation)
    {
        // Arrange
        var handler = new Handler(_ => PolicyResponse(6));
        var sut = RenderForm(handler);
        FillForm(sut, "Password1!", confirmation);

        // Act
        sut.Find("form").Submit();

        // Assert
        sut.Find("#confirm-password-errors").TextContent.Should().NotBeNullOrWhiteSpace();
        sut.Find("#password").GetAttribute("value").Should().BeEmpty();
        sut.Find("#confirmPassword").GetAttribute("value").Should().BeEmpty();
        handler.PostCount.Should().Be(0);
    }

    [Fact]
    public void Submit_WhenConfiguredPolicyRejectsPassword_ShouldNotSendRegistration()
    {
        // Arrange
        var handler = new Handler(_ => PolicyResponse(12));
        var sut = RenderForm(handler);
        FillForm(sut, "Short1!", "Short1!");

        // Act
        sut.Find("form").Submit();

        // Assert
        sut.Find("#password-errors").TextContent.Should().Contain("12");
        sut.Find("#password").GetAttribute("value").Should().BeEmpty();
        sut.Find("#confirmPassword").GetAttribute("value").Should().BeEmpty();
        handler.PostCount.Should().Be(0);
    }

    [Fact]
    public void Submit_WhenPolicyIsUnavailableAndServerAccepts_ShouldShowPendingAndClearPasswords()
    {
        // Arrange
        var handler = new Handler(request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : RegistrationResponse(HttpStatusCode.NoContent));
        var sut = RenderForm(handler);
        FillForm(sut, WeakPassword, WeakPassword);
        var model = BoundModel(sut);

        // Act
        sut.Find("form").Submit();

        // Assert
        AssertSentWithoutConfirmation(handler);
        sut.Find("h1").TextContent.Should().Be("Check your email");
        sut.FindAll("[role=alert]").Should().BeEmpty();
        model.Password.Should().BeEmpty();
        model.ConfirmPassword.Should().BeEmpty();
    }

    [Fact]
    public void Submit_WhenPolicyIsUnavailableAndServerRejectsPassword_ShouldShowServerErrorAndClearPasswords()
    {
        // Arrange
        var handler = new Handler(request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : RegistrationResponse(HttpStatusCode.BadRequest));
        var sut = RenderForm(handler);
        FillForm(sut, WeakPassword, WeakPassword);

        // Act
        sut.Find("form").Submit();

        // Assert
        AssertSentWithoutConfirmation(handler);
        sut.Find("#password-errors").TextContent.Should().Contain("Server rejected password");
        sut.FindAll("[role=alert]").Should().BeEmpty();
        AssertPasswordsCleared(sut);
    }

    [Fact]
    public void Submit_WhenPolicyAndRegistrationAreUnavailable_ShouldShowUnavailableErrorAndClearPasswords()
    {
        // Arrange
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var sut = RenderForm(handler);
        FillForm(sut, WeakPassword, WeakPassword);

        // Act
        sut.Find("form").Submit();

        // Assert
        AssertSentWithoutConfirmation(handler);
        sut.Find("[role=alert]").TextContent.Should().Be(RegistrationUnavailableMessage);
        AssertPasswordsCleared(sut);
    }

    [Fact]
    public void Submit_WhenPolicyChanges_ShouldUseNewPolicyInsteadOfPreviousPolicy()
    {
        // Arrange
        var handler = new Handler(request => request.Method == HttpMethod.Get
            ? PolicyResponse(12)
            : RegistrationResponse(HttpStatusCode.NoContent));
        var sut = RenderForm(handler);
        FillForm(sut, "Short1!", "Short1!");
        sut.Find("form").Submit();
        handler.Respond = request => request.Method == HttpMethod.Get
            ? PolicyResponse(6)
            : RegistrationResponse(HttpStatusCode.NoContent);
        sut.Find("#password").Change("Short1!");
        sut.Find("#confirmPassword").Change("Short1!");

        // Act
        sut.Find("form").Submit();

        // Assert
        handler.PostCount.Should().Be(1);
        sut.Find("h1").TextContent.Should().Be("Check your email");
    }

    [Fact]
    public void Submit_WhenPreviouslyRetrievedPolicyBecomesUnavailable_ShouldNotUseStalePolicy()
    {
        // Arrange
        var handler = new Handler(_ => PolicyResponse(12));
        var sut = RenderForm(handler);
        FillForm(sut, "Short1!", "Short1!");
        sut.Find("form").Submit();
        handler.Respond = request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : RegistrationResponse(HttpStatusCode.NoContent);
        sut.Find("#password").Change("Short1!");
        sut.Find("#confirmPassword").Change("Short1!");

        // Act
        sut.Find("form").Submit();

        // Assert
        handler.PostCount.Should().Be(1);
        sut.Find("h1").TextContent.Should().Be("Check your email");
    }

    [Fact]
    public void Submit_WhenRegistrationNetworkFails_ShouldClearBothPasswordsAndShowError()
    {
        // Arrange
        var handler = new Handler(request => request.Method == HttpMethod.Get
            ? PolicyResponse(6)
            : throw new HttpRequestException());
        var sut = RenderForm(handler);
        FillForm(sut, "Password1!", "Password1!");

        // Act
        sut.Find("form").Submit();

        // Assert
        AssertPasswordsCleared(sut);
        sut.Find("[role=alert]").TextContent.Should().Be(RegistrationUnavailableMessage);
    }

    [Fact]
    public void ChangePassword_WhenConfirmationWasMatching_ShouldUpdateMismatchFeedback()
    {
        // Arrange
        var sut = RenderForm(new Handler(_ => PolicyResponse(6)));
        FillForm(sut, "Password1!", "Password1!");

        // Act
        sut.Find("#password").Change("Different1!");

        // Assert
        sut.Find("#confirm-password-errors").TextContent.Should().Contain("do not match");
    }

    private IRenderedComponent<Register> RenderForm(Handler handler)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com") };
        Services.AddSingleton(new RegistrationClient(http));
        Services.AddSingleton(provider => new PasswordPolicyClient(http, provider.GetRequiredService<ILogger<PasswordPolicyClient>>()));

        return RenderComponent<Register>();
    }

    private static RegistrationModel BoundModel(IRenderedComponent<Register> form) =>
        (RegistrationModel)form.FindComponent<EditForm>().Instance.EditContext!.Model;

    private static void AssertSentWithoutConfirmation(Handler handler)
    {
        handler.PostCount.Should().Be(1);
        handler.Body.Should().NotContain("confirmPassword");
    }

    private static void AssertPasswordsCleared(IRenderedComponent<Register> form)
    {
        form.Find("#password").GetAttribute("value").Should().BeEmpty();
        form.Find("#confirmPassword").GetAttribute("value").Should().BeEmpty();
    }

    private static void FillForm(IRenderedComponent<Register> form, string password, string confirmation)
    {
        form.Find("#firstName").Change("Jane");
        form.Find("#lastName").Change("Doe");
        form.Find("#email").Change("jane@example.com");
        form.Find("#password").Change(password);
        form.Find("#confirmPassword").Change(confirmation);
    }

    private static HttpResponseMessage PolicyResponse(int length) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new PasswordPolicy
        {
            SchemaVersion = 1, RequiredLength = length, RequiredUniqueChars = 1,
            RequireDigit = true, RequireLowercase = true, RequireUppercase = true, RequireNonAlphanumeric = true
        })
    };

    private static HttpResponseMessage RegistrationResponse(HttpStatusCode status) => new(status)
    {
        Content = status == HttpStatusCode.BadRequest
            ? JsonContent.Create(new { errors = new Dictionary<string, string[]> { ["Password"] = ["Server rejected password"] } })
            : null
    };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = respond;
        internal int PostCount { get; private set; }
        internal string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                PostCount++;
                Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            }

            return Respond(request);
        }
    }
}
