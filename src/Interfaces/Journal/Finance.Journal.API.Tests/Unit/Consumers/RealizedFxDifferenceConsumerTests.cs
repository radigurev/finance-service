using Finance.Common.Enums;
using Finance.Common.ErrorCodes;
using Finance.Common.Results;
using Finance.Country.Abstractions;
using Finance.Country.BG;
using Finance.Journal.API.Consumers;
using Finance.Journal.API.Interfaces;
using Finance.ServiceModel.Events.Payments;
using Finance.ServiceModel.Journal;
using Finance.ServiceModel.Posting;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace Finance.Journal.API.Tests.Unit.Consumers;

/// <summary>Unit tests for <see cref="RealizedFxDifferenceConsumer"/> over a mocked posting engine (SDD-PAY-002 §2.9).</summary>
[TestFixture]
[Category("SDD-PAY-002")]
public sealed class RealizedFxDifferenceConsumerTests
{
    private static readonly DateTimeOffset MatchedAt = new(2026, 7, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MatchDay = new(2026, 7, 15, 0, 0, 0, TimeSpan.Zero);

    private Mock<IJournalEntryService> _journalEntries = null!;
    private Mock<IPostingEngine> _postingEngine = null!;
    private RealizedFxDifferenceConsumer _consumer = null!;
    private ApplyPostingRuleRequest? _captured;

    /// <summary>Creates fresh mocks and a consumer before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        _captured = null;
        _journalEntries = new Mock<IJournalEntryService>();
        _postingEngine = new Mock<IPostingEngine>();
        ArrangePosting(Result<JournalEntryDto>.Success(PostedEntry()));
        _consumer = new RealizedFxDifferenceConsumer(
            _journalEntries.Object,
            _postingEngine.Object,
            new BulgariaStrategy(),
            NullLogger<RealizedFxDifferenceConsumer>.Instance);
    }

    [TestCase(PaymentDirection.AR, 3.71, "REALIZED_FX_GAIN_AR")]
    [TestCase(PaymentDirection.AR, -3.71, "REALIZED_FX_LOSS_AR")]
    [TestCase(PaymentDirection.AP, 3.71, "REALIZED_FX_LOSS_AP")]
    [TestCase(PaymentDirection.AP, -3.71, "REALIZED_FX_GAIN_AP")]
    public async Task Consume_Allocated_PostsByDirectionAndSign(
        PaymentDirection direction,
        decimal difference,
        string expectedRuleKey)
    {
        // Arrange
        PaymentAllocatedEvent message = Allocated(difference) with { Direction = direction };

        // Act
        await _consumer.Consume(ContextFor(message));

        // Assert
        Assert.That(_captured, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_captured!.RuleKey, Is.EqualTo(expectedRuleKey));
            Assert.That(_captured.Amounts[PostingAmountSource.Gross], Is.EqualTo(3.71m));
            Assert.That(_captured.CurrencyCode, Is.EqualTo("EUR"));
            Assert.That(_captured.EntryDate, Is.EqualTo(MatchDay));
            Assert.That(_captured.Description, Is.EqualTo("Exchange difference RCT-2026-000001"));
            Assert.That(_captured.SourceDocumentType, Is.EqualTo("ExchangeDifference"));
            Assert.That(_captured.SourceDocumentId, Is.EqualTo(message.MessageId));
            Assert.That(_captured.PostImmediately, Is.True);
            Assert.That(_captured.SwapSides, Is.False);
        });
    }

    [Test]
    public async Task Consume_Deallocated_PostsTheSameRuleWithSwappedSides()
    {
        // Arrange
        PaymentDeallocatedEvent message = Deallocated(PaymentDirection.AR, 3.71m);

        // Act
        await _consumer.Consume(ContextFor(message));

        // Assert
        Assert.That(_captured, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_captured!.RuleKey, Is.EqualTo("REALIZED_FX_GAIN_AR"));
            Assert.That(_captured.SwapSides, Is.True);
            Assert.That(_captured.EntryDate, Is.EqualTo(MatchDay));
        });
    }

    [Test]
    public async Task Consume_ZeroOrMissingDifference_PostsNothing()
    {
        // Arrange
        PaymentAllocatedEvent withoutDifference = Allocated(0.00m);
        PaymentDeallocatedEvent olderMessage = Deallocated(direction: null, difference: null);

        // Act
        await _consumer.Consume(ContextFor(withoutDifference));
        await _consumer.Consume(ContextFor(olderMessage));

        // Assert
        Assert.That(_captured, Is.Null);
    }

    [Test]
    public async Task Consume_EntryAlreadyPosted_PostsNothing()
    {
        // Arrange
        PaymentAllocatedEvent message = Allocated(3.71m);
        _journalEntries
            .Setup(s => s.FindPostedBySourceDocumentAsync(
                JournalSourceDocumentTypes.ExchangeDifference, message.MessageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PostedEntry());

        // Act
        await _consumer.Consume(ContextFor(message));

        // Assert
        Assert.That(_captured, Is.Null);
    }

    [Test]
    public void Consume_PostingFails_Throws()
    {
        // Arrange
        ArrangePosting(Result<JournalEntryDto>.Failure(PostingErrorCodes.POSTING_RULE_NOT_FOUND));

        // Act
        AsyncTestDelegate consume = () => _consumer.Consume(ContextFor(Allocated(3.71m)));

        // Assert
        Assert.That(consume, Throws.InvalidOperationException);
    }

    private void ArrangePosting(Result<JournalEntryDto> outcome)
    {
        _postingEngine
            .Setup(e => e.ApplyAsync(It.IsAny<ApplyPostingRuleRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ApplyPostingRuleRequest, CancellationToken>((request, _) => _captured = request)
            .ReturnsAsync(outcome);
    }

    private static PaymentAllocatedEvent Allocated(decimal difference) => new()
    {
        MessageId = Guid.NewGuid(),
        CorrelationId = "corr-fx-1",
        OccurredAt = MatchedAt,
        PaymentId = Guid.NewGuid(),
        DocumentNumber = "RCT-2026-000001",
        InvoiceId = Guid.NewGuid(),
        Direction = PaymentDirection.AR,
        CounterpartyId = Guid.NewGuid(),
        CurrencyCode = "USD",
        AllocatedAmount = 333.33m,
        BaseAllocatedAmount = 307.82m,
        RealizedFxDifference = difference,
        InvoiceSettledAmount = 333.33m,
        InvoiceSettlementStatus = SettlementStatus.Settled,
        AllocatedAt = MatchedAt
    };

    private static PaymentDeallocatedEvent Deallocated(PaymentDirection? direction, decimal? difference) => new()
    {
        MessageId = Guid.NewGuid(),
        CorrelationId = "corr-fx-1",
        OccurredAt = MatchedAt,
        PaymentId = Guid.NewGuid(),
        DocumentNumber = "RCT-2026-000001",
        InvoiceId = Guid.NewGuid(),
        Direction = direction,
        ReleasedAmount = 333.33m,
        BaseReleasedAmount = 307.82m,
        RealizedFxDifference = difference,
        InvoiceSettledAmount = 0.00m,
        InvoiceSettlementStatus = SettlementStatus.Unsettled,
        DeallocatedAt = MatchedAt
    };

    private static JournalEntryDto PostedEntry() => new()
    {
        Id = Guid.NewGuid(),
        EntryNumber = "JE-2026-000001",
        EntryDate = MatchedAt,
        Description = "Exchange difference RCT-2026-000001",
        BaseCurrencyCode = "EUR",
        Status = JournalEntryStatus.Posted,
        CreatedAt = MatchedAt,
        PostedAt = MatchedAt,
        Lines = [],
        RowVersion = "AQIDBAUGBwg="
    };

    private static ConsumeContext<TEvent> ContextFor<TEvent>(TEvent message)
        where TEvent : class
    {
        Mock<ConsumeContext<TEvent>> context = new();
        context.SetupGet(c => c.Message).Returns(message);
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        return context.Object;
    }
}
