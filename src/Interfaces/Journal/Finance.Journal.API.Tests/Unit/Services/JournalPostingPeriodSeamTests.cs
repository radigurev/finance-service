using Finance.Common.Enums;
using Finance.Common.ErrorCodes;
using Finance.Common.Results;
using Finance.Journal.API.Tests.Builders;
using Finance.Journal.API.Tests.Fixtures;
using Finance.Journal.API.Workflow;
using Finance.Journal.DBModel.Models;
using Finance.ServiceModel.Events.Journal;
using Finance.ServiceModel.Journal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace Finance.Journal.API.Tests.Unit.Services;

/// <summary>
/// End-to-end seam tests proving SDD-FIN-004 activates the dormant Batch-10 <c>POSTING_PERIOD_CLOSED</c>
/// rule (SDD-FIN-004 §2.7, §6.4; SDD-FIN-002 §2.7). The real <see cref="GatewayPostingPeriodGuard"/> — wired
/// to a faked Periods reader — is injected into the live <see cref="Finance.Journal.API.Services.JournalEntryService"/>
/// posting and reversal paths in place of the default mocked guard. A closed period must block posting and
/// reversal and publish no event; an open period must let both succeed (reversal: SDD-FIN-002 §2.6, §6.6).
/// </summary>
[TestFixture]
[Category("SDD-FIN-004")]
[Category("SDD-FIN-002")]
public sealed class JournalPostingPeriodSeamTests
{
    private SqliteJournalDbContextScope _scope = null!;
    private FakePeriodReadClient _periods = null!;
    private JournalEntryServiceTestHarness _harness = null!;

    /// <summary>Creates a SQLite-backed harness driven by the real gateway period guard before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        _scope = SqliteJournalDbContextFactory.Create();
        _periods = new FakePeriodReadClient();
        GatewayPostingPeriodGuard guard = new(_periods, NullLogger<GatewayPostingPeriodGuard>.Instance);
        _harness = JournalEntryServiceTestHarness.BuildWithGuard(_scope.Context, guard);
    }

    /// <summary>Disposes the SQLite scope after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        _scope.Dispose();
    }

    /// <summary>
    /// Posting a balanced draft whose period the Periods service reports as closed returns
    /// POSTING_PERIOD_CLOSED through the real guard and publishes no event (§2.7, §6.4).
    /// </summary>
    [Test]
    public async Task Post_IntoClosedPeriod_ReturnsPostingPeriodClosed_ViaRealGuard()
    {
        // Arrange — the real guard reads the faked Periods service, which reports the period as closed.
        _periods.ReturnsClosedPeriod();
        JournalEntry draft = await PersistDraftAsync();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.PostAsync(
            draft.Id, RowVersionRequest(draft), CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(JournalErrorCodes.POSTING_PERIOD_CLOSED));
            Assert.That(_harness.PublishedEvents.OfType<JournalEntryPostedEvent>(), Is.Empty);
        });
    }

    /// <summary>
    /// Posting a balanced draft whose period the Periods service reports as open succeeds through the real
    /// guard and publishes the posted event (§2.7, §6.4).
    /// </summary>
    [Test]
    public async Task Post_IntoOpenPeriod_Succeeds_ViaRealGuard()
    {
        // Arrange — the real guard reads the faked Periods service, which reports the period as open.
        _periods.ReturnsOpenPeriod();
        JournalEntry draft = await PersistDraftAsync();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.PostAsync(
            draft.Id, RowVersionRequest(draft), CancellationToken.None);

        // Assert
        Assert.That(result.IsSuccess, Is.True, result.ErrorCode);
        Assert.Multiple(() =>
        {
            Assert.That(result.Value!.Status, Is.EqualTo(JournalEntryStatus.Posted));
            Assert.That(_harness.PublishedEvents.OfType<JournalEntryPostedEvent>().Count(), Is.EqualTo(1));
        });
    }

    // ---- Reversal (SDD-FIN-002 §2.6 step 0, §6.6; CHG-FIX-004) ----

    /// <summary>Reversing an entry whose period has since closed returns POSTING_PERIOD_CLOSED (§2.6, §6.6).</summary>
    [Test]
    public async Task Reverse_OriginalEntryDateInClosedPeriod_ReturnsPostingPeriodClosed()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        _periods.ReturnsClosedPeriod();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.ReverseAsync(
            posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(JournalErrorCodes.POSTING_PERIOD_CLOSED));
        });
    }

    /// <summary>A rejected reversal leaves the original Posted, with no new history row and no reversing row (§2.6).</summary>
    [Test]
    public async Task Reverse_ClosedPeriod_LeavesOriginalPosted_NoTransition()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        int historyRows = await _scope.Context.JournalEntryStatusHistory.CountAsync();
        _periods.ReturnsClosedPeriod();

        // Act
        await _harness.Service.ReverseAsync(posted.Id, ReverseRequest(posted), CancellationToken.None);
        List<JournalEntry> entries = await _scope.Context.JournalEntries.AsNoTracking().ToListAsync();
        int historyRowsAfter = await _scope.Context.JournalEntryStatusHistory.CountAsync();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(entries.Single(entry => entry.Id == posted.Id).Status, Is.EqualTo(JournalEntryStatus.Posted));
            Assert.That(entries.Where(entry => entry.ReversesEntryId is not null), Is.Empty);
            Assert.That(historyRowsAfter, Is.EqualTo(historyRows));
        });
    }

    /// <summary>A rejected reversal consumes no gapless JE number (§2.6; SDD-INFRA-003).</summary>
    [Test]
    public async Task Reverse_ClosedPeriod_AllocatesNoSequenceNumber()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        _harness.SequenceMock.Invocations.Clear();
        _periods.ReturnsClosedPeriod();

        // Act
        await _harness.Service.ReverseAsync(posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        _harness.SequenceMock.Verify(
            s => s.NextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>A rejected reversal writes no audit row and publishes no event (§2.6).</summary>
    [Test]
    public async Task Reverse_ClosedPeriod_WritesNoAuditRow_AndEnqueuesNoEvent()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        int auditRows = _harness.RecordedAudits.Count;
        int events = _harness.PublishedEvents.Count;
        _periods.ReturnsClosedPeriod();

        // Act
        await _harness.Service.ReverseAsync(posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(_harness.RecordedAudits, Has.Count.EqualTo(auditRows));
            Assert.That(_harness.PublishedEvents, Has.Count.EqualTo(events));
        });
    }

    /// <summary>The period is looked up for the original's EntryDate, not for the time of the request (§2.6).</summary>
    [Test]
    public async Task Reverse_EvaluatesPeriodGuardOverOriginalEntryDate_NotRequestDate()
    {
        // Arrange
        DateTimeOffset entryDate = new(2026, 6, 3, 0, 0, 0, TimeSpan.Zero);
        JournalEntry posted = await PostedEntryAsync();
        _periods.RequestedDates.Clear();

        // Act
        await _harness.Service.ReverseAsync(posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.That(_periods.RequestedDates, Is.EqualTo(new[] { entryDate }));
    }

    /// <summary>Reversing an entry whose date no period covers returns POSTING_PERIOD_CLOSED (§2.6, §2.12).</summary>
    [Test]
    public async Task Reverse_NoPeriodForOriginalEntryDate_ReturnsPostingPeriodClosed()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        _periods.ReturnsNoPeriodForDate();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.ReverseAsync(
            posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.That(result.ErrorCode, Is.EqualTo(JournalErrorCodes.POSTING_PERIOD_CLOSED));
    }

    /// <summary>An unreachable Periods service blocks reversal: the guard fails closed (§2.7).</summary>
    [Test]
    public async Task Reverse_PeriodsServiceUnreachable_FailsClosed_ReturnsPostingPeriodClosed()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();
        _periods.ThrowsServiceUnreachable();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.ReverseAsync(
            posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.That(result.ErrorCode, Is.EqualTo(JournalErrorCodes.POSTING_PERIOD_CLOSED));
    }

    /// <summary>In an open period reversal still posts a sign-flipped entry dated as the original (§2.6).</summary>
    [Test]
    public async Task Reverse_OpenPeriod_StillPostsSignFlippedEntry_WithOriginalEntryDate()
    {
        // Arrange
        JournalEntry posted = await PostedEntryAsync();

        // Act
        Result<JournalEntryDto> result = await _harness.Service.ReverseAsync(
            posted.Id, ReverseRequest(posted), CancellationToken.None);

        // Assert
        Assert.That(result.IsSuccess, Is.True, result.ErrorCode);
        Assert.Multiple(() =>
        {
            Assert.That(result.Value!.Status, Is.EqualTo(JournalEntryStatus.Posted));
            Assert.That(result.Value.EntryDate, Is.EqualTo(posted.EntryDate));
            Assert.That(
                result.Value.Lines.Select(line => (line.AccountId, line.DebitAmount, line.CreditAmount)),
                Is.EquivalentTo(posted.Lines.Select(line => (line.AccountId, line.CreditAmount, line.DebitAmount))));
        });
    }

    // ---- Helpers ----

    private async Task<JournalEntry> PersistDraftAsync()
    {
        Result<JournalEntryDto> created = await _harness.Service.CreateDraftAsync(
            CreateJournalEntryRequestBuilder.Create().Build(),
            JournalEntryServiceTestHarness.BaseCurrencyCode,
            CancellationToken.None);
        Assert.That(created.IsSuccess, Is.True, created.ErrorCode);
        _scope.Context.ChangeTracker.Clear();
        return await _scope.Context.JournalEntries
            .Include(entry => entry.Lines)
            .AsNoTracking()
            .SingleAsync(entry => entry.Id == created.Value!.Id, CancellationToken.None);
    }

    private async Task<JournalEntry> PostedEntryAsync()
    {
        JournalEntry draft = await PersistDraftAsync();
        Result<JournalEntryDto> posted = await _harness.Service.PostAsync(
            draft.Id, RowVersionRequest(draft), CancellationToken.None);
        Assert.That(posted.IsSuccess, Is.True, posted.ErrorCode);
        _scope.Context.ChangeTracker.Clear();
        return await _scope.Context.JournalEntries
            .Include(entry => entry.Lines)
            .AsNoTracking()
            .SingleAsync(entry => entry.Id == draft.Id, CancellationToken.None);
    }

    private static PostJournalEntryRequest RowVersionRequest(JournalEntry entry)
    {
        return new PostJournalEntryRequest { RowVersion = Convert.ToBase64String(entry.RowVersion) };
    }

    private static ReverseJournalEntryRequest ReverseRequest(JournalEntry entry)
    {
        return new ReverseJournalEntryRequest
        {
            Reason = "Wrong counterparty",
            RowVersion = Convert.ToBase64String(entry.RowVersion)
        };
    }
}
