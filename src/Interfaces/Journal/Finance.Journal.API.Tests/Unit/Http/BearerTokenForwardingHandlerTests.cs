using System.Net;
using Finance.Journal.API.Http;
using Finance.Journal.API.Interfaces;
using Finance.Journal.API.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Net.Http.Headers;
using Moq;
using NUnit.Framework;
using Refit;
using Warehouse.Auth.Contracts;

namespace Finance.Journal.API.Tests.Unit.Http;

/// <summary>Unit tests for the token <see cref="BearerTokenForwardingHandler"/> puts on gateway reads (SDD-INT-AUTH-001 §2.6).</summary>
[TestFixture]
[Category("SDD-INT-AUTH-001")]
public sealed class BearerTokenForwardingHandlerTests
{
    private static readonly LoginRequest Credentials = new()
    {
        Username = "finance_journal",
        Password = "service-password"
    };

    private CapturingHandler _inner = null!;
    private Mock<IHttpContextAccessor> _httpContextAccessor = null!;
    private Mock<IAuthLoginClient> _loginClient = null!;
    private HttpClient _client = null!;

    /// <summary>Builds the handler over a capturing inner handler, with no user request and a 30-minute login.</summary>
    [SetUp]
    public void SetUp()
    {
        _inner = new CapturingHandler();
        _httpContextAccessor = new Mock<IHttpContextAccessor>();
        _loginClient = new Mock<IAuthLoginClient>();
        SetUpLogin(TimeSpan.FromMinutes(30));

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceUser:Username"] = Credentials.Username,
                ["ServiceUser:Password"] = Credentials.Password
            })
            .Build();
        ServiceUserTokenCache serviceUserToken = new(_loginClient.Object, configuration);
        _client = new HttpClient(new BearerTokenForwardingHandler(_httpContextAccessor.Object, serviceUserToken)
        {
            InnerHandler = _inner
        })
        {
            BaseAddress = new Uri("https://gateway.local")
        };
    }

    /// <summary>Disposes the client and its handlers.</summary>
    [TearDown]
    public void TearDown() => _client.Dispose();

    [Test]
    public async Task GatewayRead_WhileConsumingEvent_CarriesServiceToken()
    {
        // Act
        await _client.GetAsync("/api/v1/accounts/1");

        // Assert
        Assert.That(_inner.LastRequest!.Headers.Authorization?.ToString(), Is.EqualTo("Bearer service-token"));
        VerifyLogins(Times.Once());
    }

    [TestCase("Bearer user-token")]
    [TestCase(null)]
    public async Task GatewayRead_InsideUserRequest_ForwardsUserToken(string? inboundAuthorization)
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.Headers[HeaderNames.Authorization] = inboundAuthorization;
        _httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(context);

        // Act
        await _client.GetAsync("/api/v1/accounts/1");

        // Assert
        Assert.That(_inner.LastRequest!.Headers.Authorization?.ToString(), Is.EqualTo(inboundAuthorization));
        _loginClient.VerifyNoOtherCalls();
    }

    [TestCase(1800, 1)]
    [TestCase(30, 2)]
    public async Task GatewayRead_SecondRead_LogsInAgainOnlyNearExpiry(int secondsLeft, int expectedLogins)
    {
        // Arrange
        SetUpLogin(TimeSpan.FromSeconds(secondsLeft));

        // Act
        await _client.GetAsync("/api/v1/accounts/1");
        await _client.GetAsync("/api/v1/accounts/2");

        // Assert
        VerifyLogins(Times.Exactly(expectedLogins));
    }

    [Test]
    public async Task GatewayRead_LoginRefused_IsNotReportedAsMissingAccount()
    {
        // Arrange
        ApiException refused = await BuildUnauthorizedAsync();
        _loginClient
            .Setup(client => client.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(refused);
        GatewayReferenceDataReader reader = new(
            RestService.For<IAccountReadClient>(_client),
            Mock.Of<ICurrencyReadClient>(),
            NullLogger<GatewayReferenceDataReader>.Instance);

        // Act
        AsyncTestDelegate read = () => reader.ResolveAccountIdByCodeAsync("503", CancellationToken.None);

        // Assert
        Assert.That(read, Throws.InvalidOperationException.With.InnerException.SameAs(refused));
    }

    private void SetUpLogin(TimeSpan lifetime) =>
        _loginClient
            .Setup(client => client.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LoginResponse
            {
                AccessToken = "service-token",
                RefreshToken = "refresh-token",
                ExpiresAt = DateTime.UtcNow + lifetime
            });

    private void VerifyLogins(Times times) =>
        _loginClient.Verify(client => client.LoginAsync(Credentials, It.IsAny<CancellationToken>()), times);

    private static async Task<ApiException> BuildUnauthorizedAsync()
    {
        using HttpResponseMessage response = new(HttpStatusCode.Unauthorized);
        return await ApiException.Create(
            new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login"),
            HttpMethod.Post,
            response,
            new RefitSettings());
    }

    /// <summary>Records the last outbound request and short-circuits with an empty 200 response.</summary>
    private sealed class CapturingHandler : HttpMessageHandler
    {
        /// <summary>The most recent request observed by the handler.</summary>
        public HttpRequestMessage? LastRequest { get; private set; }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
