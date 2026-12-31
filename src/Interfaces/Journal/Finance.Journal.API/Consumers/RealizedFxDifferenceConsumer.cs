using Finance.Common.Enums;
using Finance.Common.Results;
using Finance.Country.Abstractions;
using Finance.Journal.API.Interfaces;
using Finance.ServiceModel.Events.Payments;
using Finance.ServiceModel.Journal;
using Finance.ServiceModel.Posting;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Finance.Journal.API.Consumers;

/// <summary>Posts the exchange difference of an allocation, and takes it back when the allocation is released (SDD-PAY-002 §2.9).</summary>
public sealed class RealizedFxDifferenceConsumer
    : IConsumer<PaymentAllocatedEvent>, IConsumer<PaymentDeallocatedEvent>
{
    private const string GainReceivableRuleKey = "REALIZED_FX_GAIN_AR";
    private const string LossReceivableRuleKey = "REALIZED_FX_LOSS_AR";
    private const string GainPayableRuleKey = "REALIZED_FX_GAIN_AP";
    private const string LossPayableRuleKey = "REALIZED_FX_LOSS_AP";

    private readonly IJournalEntryService _journalEntries;
    private readonly IPostingEngine _postingEngine;
    private readonly ICountryStrategy _countryStrategy;
    private readonly ILogger<RealizedFxDifferenceConsumer> _logger;

    /// <summary>Creates a new <see cref="RealizedFxDifferenceConsumer"/>.</summary>
    /// <param name="journalEntries">The journal-entry service supplying the source-document dedupe lookup.</param>
    /// <param name="postingEngine">The posting engine that materializes and posts the journal entry.</param>
    /// <param name="countryStrategy">The country strategy supplying the base currency.</param>
    /// <param name="logger">The consumer logger.</param>
    public RealizedFxDifferenceConsumer(
        IJournalEntryService journalEntries,
        IPostingEngine postingEngine,
        ICountryStrategy countryStrategy,
        ILogger<RealizedFxDifferenceConsumer> logger)
    {
        ArgumentNullException.ThrowIfNull(journalEntries);
        ArgumentNullException.ThrowIfNull(postingEngine);
        ArgumentNullException.ThrowIfNull(countryStrategy);
        ArgumentNullException.ThrowIfNull(logger);

        _journalEntries = journalEntries;
        _postingEngine = postingEngine;
        _countryStrategy = countryStrategy;
        _logger = logger;
    }

    /// <summary>Posts the exchange difference of the allocation, when there is one.</summary>
    /// <param name="context">The consume context carrying the allocation event.</param>
    public Task Consume(ConsumeContext<PaymentAllocatedEvent> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        PaymentAllocatedEvent message = context.Message;
        if (message.RealizedFxDifference == 0m)
        {
            return Task.CompletedTask;
        }

        ApplyPostingRuleRequest request = BuildRequest(
            message.Direction,
            message.RealizedFxDifference,
            message.AllocatedAt,
            message.DocumentNumber,
            message.MessageId);
        return PostAsync(request, message.MessageId, context.CancellationToken);
    }

    /// <summary>Posts the exchange difference of the released allocation with debit and credit swapped.</summary>
    /// <param name="context">The consume context carrying the release event.</param>
    public Task Consume(ConsumeContext<PaymentDeallocatedEvent> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        PaymentDeallocatedEvent message = context.Message;
        if (message.Direction is not PaymentDirection direction
            || message.RealizedFxDifference is not decimal difference
            || difference == 0m)
        {
            return Task.CompletedTask;
        }

        ApplyPostingRuleRequest request = BuildRequest(
            direction,
            difference,
            message.DeallocatedAt,
            message.DocumentNumber,
            message.MessageId) with { SwapSides = true };
        return PostAsync(request, message.MessageId, context.CancellationToken);
    }

    private async Task PostAsync(
        ApplyPostingRuleRequest request,
        Guid messageId,
        CancellationToken cancellationToken)
    {
        JournalEntryDto? alreadyPosted = await _journalEntries
            .FindPostedBySourceDocumentAsync(
                JournalSourceDocumentTypes.ExchangeDifference, messageId, cancellationToken)
            .ConfigureAwait(false);
        if (alreadyPosted is not null)
        {
            _logger.LogInformation(
                "Journal entry {JournalEntryId} is already posted for allocation message {MessageId}; skipping the replay",
                alreadyPosted.Id,
                messageId);
            return;
        }

        _logger.LogInformation(
            "Posting the exchange difference of allocation message {MessageId} via rule {PostingRuleKey}",
            messageId,
            request.RuleKey);

        Result<JournalEntryDto> posted =
            await _postingEngine.ApplyAsync(request, cancellationToken).ConfigureAwait(false);
        if (!posted.IsSuccess)
        {
            _logger.LogError(
                "Posting the exchange difference failed for allocation message {MessageId}. Code={ErrorCode}",
                messageId,
                posted.ErrorCode);
            throw new InvalidOperationException(
                $"Posting the exchange difference of allocation message {messageId} failed with code {posted.ErrorCode}.");
        }
    }

    private ApplyPostingRuleRequest BuildRequest(
        PaymentDirection direction,
        decimal difference,
        DateTimeOffset occurredAt,
        string documentNumber,
        Guid messageId) => new()
    {
        RuleKey = ResolveRuleKey(direction, difference),
        Amounts = new Dictionary<PostingAmountSource, decimal>
        {
            [PostingAmountSource.Gross] = Math.Abs(difference)
        },
        CurrencyCode = _countryStrategy.BaseCurrencyCode,
        EntryDate = new DateTimeOffset(occurredAt.UtcDateTime.Date, TimeSpan.Zero),
        Description = $"Exchange difference {documentNumber}",
        PostImmediately = true,
        SourceDocumentType = JournalSourceDocumentTypes.ExchangeDifference,
        SourceDocumentId = messageId
    };

    private static string ResolveRuleKey(PaymentDirection direction, decimal difference) =>
        (direction, difference > 0m) switch
        {
            (PaymentDirection.AR, true) => GainReceivableRuleKey,
            (PaymentDirection.AR, false) => LossReceivableRuleKey,
            (PaymentDirection.AP, true) => LossPayableRuleKey,
            (PaymentDirection.AP, false) => GainPayableRuleKey,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null)
        };
}
