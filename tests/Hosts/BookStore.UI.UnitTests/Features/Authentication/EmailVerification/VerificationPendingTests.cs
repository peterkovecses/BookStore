namespace BookStore.UI.UnitTests.Features.Authentication.EmailVerification;

public sealed class VerificationPendingTests : BunitTestContext
{
    private const string StorageKey = "bookstore.verification-resend-until";

    [Fact]
    public void Submit_WhenAccepted_ShouldCountDownAndEnableAtExpiry()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var sut = RenderPage(clock, handler);
        sut.Find("#resendEmail").Change("jane@example.com");

        // Act
        sut.Find("form").Submit();

        // Assert
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
        Countdown(sut).Should().Contain("60 seconds");
        Message(sut).Should().Contain("may be sent");
        clock.Advance(TimeSpan.FromSeconds(59));
        sut.WaitForAssertion(() => Countdown(sut).Should().Be("You can request another email in 1 second."));
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        sut.WaitForAssertion(() => sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeFalse());
        handler.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "valid email")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "could not be completed")]
    [InlineData(HttpStatusCode.TooManyRequests, "Too many requests")]
    public void Submit_WhenRequestFails_ShouldShowErrorWithoutStartingCooldown(HttpStatusCode status, string expected)
    {
        // Arrange
        var handler = new Handler(_ => new HttpResponseMessage(status));
        var sut = RenderPage(new FakeTimeProvider(), handler);
        sut.Find("#resendEmail").Change("jane@example.com");

        // Act
        sut.Find("form").Submit();

        // Assert
        Message(sut).Should().Contain(expected);
        sut.FindAll("p[role=status]").Should().BeEmpty();
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Submit_WhenServerReturnsCooldown_ShouldShowRemainingWait()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));

            return response;
        });
        var sut = RenderPage(clock, handler);
        sut.Find("#resendEmail").Change("jane@example.com");

        // Act
        sut.Find("form").Submit();

        // Assert
        Message(sut).Should().Contain("Too many requests");
        Countdown(sut).Should().Contain("7 seconds");
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(7));
        sut.WaitForAssertion(() => sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeFalse());
    }

    [Fact]
    public void Open_WhenStoredCooldownExists_ShouldRestoreCooldownWithoutSending()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var expiry = clock.GetUtcNow().AddSeconds(10).ToUnixTimeMilliseconds().ToString();
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var sut = RenderPage(clock, handler, expiry);

        // Act
        sut.Find("#resendEmail").Change("jane@example.com");
        sut.Find("form").Submit();

        // Assert
        Countdown(sut).Should().Contain("10 seconds");
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
        handler.Count.Should().Be(0);
    }

    [Fact]
    public void Dispose_WhenCooldownIsRunning_ShouldStopRefreshingCountdown()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var expiry = clock.GetUtcNow().AddSeconds(10).ToUnixTimeMilliseconds().ToString();
        var sut = RenderPage(clock, new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)), expiry);
        var expected = sut.RenderCount;

        // Act
        DisposeComponents();
        var act = () => clock.Advance(TimeSpan.FromMinutes(1));

        // Assert
        act.Should().NotThrow();
        sut.RenderCount.Should().Be(expected);
    }

    [Fact]
    public void Submit_WhenRequestIsInFlight_ShouldNotSendDuplicate()
    {
        // Arrange
        var pending = new TaskCompletionSource<HttpResponseMessage>();
        var handler = new Handler(_ => pending.Task);
        var sut = RenderPage(new FakeTimeProvider(), handler);
        sut.Find("#resendEmail").Change("jane@example.com");

        // Act
        sut.Find("form").Submit();
        sut.Find("form").Submit();

        // Assert
        sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
        handler.Count.Should().Be(1);
        pending.SetResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        sut.WaitForAssertion(() => sut.Find("button[type=submit]").HasAttribute("disabled").Should().BeFalse());
    }

    private IRenderedComponent<VerificationPending> RenderPage(FakeTimeProvider clock, Handler handler, string? stored = null)
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", StorageKey).SetResult(stored);
        JSInterop.SetupVoid("sessionStorage.setItem", invocation => Equals(invocation.Arguments[0], StorageKey)).SetVoidResult();
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton(new RegistrationClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com") }));

        return RenderComponent<VerificationPending>();
    }

    private static string Countdown(IRenderedComponent<VerificationPending> page) => page.Find("p[role=status]").TextContent;

    private static string Message(IRenderedComponent<VerificationPending> page) => page.Find("div[role=status]").TextContent;

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        internal Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : this(request => Task.FromResult(respond(request))) { }
        internal int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;

            return respond(request);
        }
    }
}
