using System.Globalization;
using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using Finance.Common.Enums;
using Finance.IntegrationTesting;
using Finance.Journal.API.Tests.Builders;
using Finance.Journal.API.Tests.Integration.TestDoubles;
using Finance.Journal.DBModel;
using Finance.Journal.DBModel.Models;
using Finance.ServiceModel.Events.Payments;
using Finance.ServiceModel.Periods;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Warehouse.Auth.Contracts;
using WireMock;
using WireMock.RequestBuilders;
using Response = WireMock.ResponseBuilders.Response;

namespace Finance.Journal.API.Tests.Integration;

/// <summary>Runs the real reversal consumer and gateway clients against a stub gateway that requires the service token.</summary>
[TestFixture]
[Category("Integration")]
[Category("SDD-FIN-002")]
[Category("SDD-PAY-001")]
[Category("SDD-INT-AUTH-001")]
public sealed class PaymentReversedEventIntegrationTests
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string PeriodPath = "/api/v1/periods/by-date";
    private const string ServiceToken = "service-token";

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private FinanceApiFactory<Program> _factory = null!;
    private FakePeriodReadClient _periods = null!;
    private DatabaseResetter _resetter = null!;

    /// <summary>Stubs the gateway, boots the host and waits until its consumers are connected.</summary>
    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _periods = new FakePeriodReadClient();
        StubGateway();

        _factory = new FinanceApiFactory<Program>();
        HttpClient client = _factory.CreateClient();
        await WaitUntilAsync(
            async () => (await client.GetAsync("/health/ready")).StatusCode == HttpStatusCode.OK,
            "the Journal host is ready");

        _resetter = new DatabaseResetter(
            IntegrationTestSetup.Containers.SqlConnectionStringForDatabase("finance_journal_test"));
    }

    /// <summary>Resets DB rows, the recorded gateway requests and the period status before each test.</summary>
    [SetUp]
    public async Task SetUp()
    {
        await _resetter.ResetAsync();
        IntegrationTestSetup.Gateway.ResetLogEntries();
        _periods.Status = FiscalPeriodStatus.Open;
    }

    /// <summary>Disposes the host factory after the fixture.</summary>
    [OneTimeTearDown]
    public async Task OneTimeTearDown() => await _factory.DisposeAsync();

    [Test]
    public async Task Integration_PaymentReversedEvent_PostedEntryInOpenPeriod_ReversesEntry()
    {
        // Arrange
        Guid entryId = await SeedPostedEntryAsync();

        // Act
        await PublishReversalAsync(entryId);
        await WaitUntilAsync(() => IsReversedAsync(entryId), "the entry of the reversed payment is Reversed");

        // Assert
        JournalEntry? reversal = await FindEntryAsync(entry => entry.ReversesEntryId == entryId);
        Assert.That(reversal?.Status, Is.EqualTo(JournalEntryStatus.Posted));
    }

    [Test]
    public async Task Integration_PaymentReversedEvent_PeriodClosedAfterPaymentCheck_FailsUntilReopened()
    {
        // Arrange
        Guid entryId = await SeedPostedEntryAsync();
        _periods.Status = FiscalPeriodStatus.Closed;

        // Act
        await PublishReversalAsync(entryId);
        await WaitUntilAsync(() => Task.FromResult(CountPeriodReads() >= 2), "the failed consume is retried");
        JournalEntry? whileClosed = await FindEntryAsync(entry => entry.Id == entryId);
        _periods.Status = FiscalPeriodStatus.Open;
        await WaitUntilAsync(() => IsReversedAsync(entryId), "the entry is Reversed after the period is reopened");

        // Assert
        Assert.That(whileClosed?.Status, Is.EqualTo(JournalEntryStatus.Posted));
    }

    private void StubGateway()
    {
        LoginResponse login = new()
        {
            AccessToken = ServiceToken,
            RefreshToken = "refresh-token",
            ExpiresAt = DateTime.UtcNow.AddMinutes(30)
        };

        IntegrationTestSetup.Gateway
            .Given(Request.Create().WithPath(LoginPath).UsingPost())
            .RespondWith(Response.Create()
                .WithHeader("Content-Type", "application/json")
                .WithBody(JsonSerializer.Serialize(login, WebJson)));

        IntegrationTestSetup.Gateway
            .Given(Request.Create().WithPath(PeriodPath).UsingGet()
                .WithHeader("Authorization", $"Bearer {ServiceToken}"))
            .RespondWith(Response.Create()
                .WithHeader("Content-Type", "application/json")
                .WithBody(BuildPeriodBodyAsync));

        IntegrationTestSetup.Gateway
            .Given(Request.Create().WithPath(PeriodPath).UsingGet())
            .AtPriority(10)
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.Unauthorized));
    }

    private async Task<string> BuildPeriodBodyAsync(IRequestMessage request)
    {
        DateTimeOffset date = DateTimeOffset.Parse(
            request.GetParameter("date")!.Single(),
            CultureInfo.InvariantCulture);
        FiscalPeriodDto period = await _periods.GetByDateAsync(date, CancellationToken.None);
        return JsonSerializer.Serialize(period, WebJson);
    }

    private async Task<Guid> SeedPostedEntryAsync()
    {
        JournalEntry entry = PostedEntrySeedBuilder.Create()
            .WithEntryNumber("JE-2026-900001")
            .WithDebit(503, 120m)
            .WithCredit(411, 120m)
            .Build();

        using IServiceScope scope = _factory.Services.CreateScope();
        JournalDbContext db = scope.ServiceProvider.GetRequiredService<JournalDbContext>();
        db.JournalEntries.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }

    private async Task PublishReversalAsync(Guid entryId)
    {
        IBus bus = _factory.Services.GetRequiredService<IBus>();
        await bus.Publish(new PaymentReversedEvent
        {
            MessageId = Guid.NewGuid(),
            CorrelationId = "integration-corr",
            OccurredAt = DateTimeOffset.UtcNow,
            PaymentId = Guid.NewGuid(),
            DocumentNumber = "RCT-2026-000001",
            JournalEntryId = entryId,
            Reason = "Payment recorded twice"
        });
    }

    private static int CountPeriodReads() =>
        IntegrationTestSetup.Gateway.LogEntries.Count(entry => entry.RequestMessage.Path == PeriodPath);

    private async Task<bool> IsReversedAsync(Guid entryId) =>
        (await FindEntryAsync(entry => entry.Id == entryId))?.Status == JournalEntryStatus.Reversed;

    private async Task<JournalEntry?> FindEntryAsync(
        Expression<Func<JournalEntry, bool>> predicate)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        JournalDbContext db = scope.ServiceProvider.GetRequiredService<JournalDbContext>();
        return await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(predicate);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string expectation)
    {
        DateTime deadline = DateTime.UtcNow + WaitTimeout;
        while (!await condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), $"Timed out waiting until {expectation}.");
            await Task.Delay(PollInterval);
        }
    }
}
