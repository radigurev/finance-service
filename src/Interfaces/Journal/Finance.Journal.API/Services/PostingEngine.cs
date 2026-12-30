using Finance.Common.ErrorCodes;
using Finance.Common.Results;
using Finance.Country.Abstractions;
using Finance.Journal.API.Interfaces;
using Finance.Journal.DBModel;
using Finance.Journal.DBModel.Models;
using Finance.ServiceModel.Journal;
using Finance.ServiceModel.Posting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Finance.Journal.API.Services;

/// <summary>
/// Default <see cref="IPostingEngine"/> (SDD-FIN-006 §2.3). Resolves an active posting rule, materializes
/// balanced lines via an enum-driven <c>AmountSource</c> mapping, performs a defensive early balance
/// check, then DELEGATES to <see cref="IJournalEntryService"/> for materialization, numbering, audit,
/// posting, and the outbox. It reimplements none of that and emits no new event (SDD-FIN-006 §1, §2.6).
/// </summary>
public sealed class PostingEngine : IPostingEngine
{
    private const decimal BaseCurrencyRate = 1.000000m;
    private const decimal RoundingLeftover = 0.01m;

    private readonly JournalDbContext _db;
    private readonly IReferenceDataReader _referenceData;
    private readonly IJournalEntryService _journalEntries;
    private readonly ICountryStrategy _countryStrategy;
    private readonly ILogger<PostingEngine> _logger;

    /// <summary>Creates a new <see cref="PostingEngine"/>.</summary>
    /// <param name="db">The journal database context (rule resolution).</param>
    /// <param name="referenceData">The seam resolving account selector codes to postable ids.</param>
    /// <param name="journalEntries">The journal-entry service the engine delegates posting to.</param>
    /// <param name="countryStrategy">The country strategy supplying the base currency and the conversion.</param>
    /// <param name="logger">Structured logger for apply diagnostics.</param>
    public PostingEngine(
        JournalDbContext db,
        IReferenceDataReader referenceData,
        IJournalEntryService journalEntries,
        ICountryStrategy countryStrategy,
        ILogger<PostingEngine> logger)
    {
        _db = db;
        _referenceData = referenceData;
        _journalEntries = journalEntries;
        _countryStrategy = countryStrategy;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<JournalEntryDto>> ApplyAsync(
        ApplyPostingRuleRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        PostingRule? rule = await ResolveActiveRuleAsync(request.RuleKey, cancellationToken).ConfigureAwait(false);
        if (rule is null)
        {
            return Result<JournalEntryDto>.Failure(
                PostingErrorCodes.POSTING_RULE_NOT_FOUND,
                $"No active posting rule was found for key '{request.RuleKey}'.");
        }

        Result<decimal> exchangeRate = ResolveExchangeRate(request);
        if (!exchangeRate.IsSuccess)
        {
            return Result<JournalEntryDto>.Failure(exchangeRate.ErrorCode!, exchangeRate.Detail);
        }

        Result<List<(PostingAmountSource Source, JournalEntryLineRequest Line)>> materialized =
            await MaterializeLinesAsync(rule, request, exchangeRate.Value, cancellationToken).ConfigureAwait(false);
        if (!materialized.IsSuccess)
        {
            return Result<JournalEntryDto>.Failure(materialized.ErrorCode!, materialized.Detail);
        }

        Result<List<JournalEntryLineRequest>> balanced = CheckBalanced(materialized.Value!);
        if (!balanced.IsSuccess)
        {
            return Result<JournalEntryDto>.Failure(balanced.ErrorCode!, balanced.Detail);
        }

        return await DelegateToJournalAsync(rule, request, balanced.Value!, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<PostingRule?> ResolveActiveRuleAsync(string ruleKey, CancellationToken cancellationToken)
    {
        return await _db.PostingRules
            .AsNoTracking()
            .Include(rule => rule.Lines)
            .FirstOrDefaultAsync(rule => rule.RuleKey == ruleKey && rule.IsActive, cancellationToken)
            .ConfigureAwait(false);
    }

    private Result<decimal> ResolveExchangeRate(ApplyPostingRuleRequest request)
    {
        if (string.Equals(
            request.CurrencyCode, _countryStrategy.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return Result<decimal>.Success(BaseCurrencyRate);
        }

        decimal? exchangeRate = _countryStrategy.FixedExchangeRate(request.CurrencyCode) ?? request.ExchangeRate;
        if (exchangeRate is not > 0m)
        {
            return Result<decimal>.Failure(
                CommonErrorCodes.EXCHANGE_RATE_REQUIRED,
                $"An amount in {request.CurrencyCode} cannot be posted without an exchange rate.");
        }

        return Result<decimal>.Success(exchangeRate.Value);
    }

    private async Task<Result<List<(PostingAmountSource Source, JournalEntryLineRequest Line)>>> MaterializeLinesAsync(
        PostingRule rule,
        ApplyPostingRuleRequest request,
        decimal exchangeRate,
        CancellationToken cancellationToken)
    {
        List<(PostingAmountSource Source, JournalEntryLineRequest Line)> lines = [];
        foreach (PostingRuleLine line in rule.Lines.OrderBy(line => line.LineNumber))
        {
            Result<decimal> amount = ResolveAmount(line, request.Amounts);
            if (!amount.IsSuccess)
            {
                return Result<List<(PostingAmountSource, JournalEntryLineRequest)>>.Failure(
                    amount.ErrorCode!, amount.Detail);
            }

            if (amount.Value == 0m)
            {
                continue;
            }

            Result<int> accountId =
                await ResolveAccountAsync(line, request.AccountOverrides, cancellationToken).ConfigureAwait(false);
            if (!accountId.IsSuccess)
            {
                return Result<List<(PostingAmountSource, JournalEntryLineRequest)>>.Failure(
                    accountId.ErrorCode!, accountId.Detail);
            }

            lines.Add((line.AmountSource, BuildLine(line, accountId.Value, amount.Value, request, exchangeRate)));
        }

        return Result<List<(PostingAmountSource, JournalEntryLineRequest)>>.Success(lines);
    }

    private static Result<decimal> ResolveAmount(
        PostingRuleLine line,
        IReadOnlyDictionary<PostingAmountSource, decimal> amounts)
    {
        if (amounts.TryGetValue(line.AmountSource, out decimal value))
        {
            return Result<decimal>.Success(value);
        }

        return Result<decimal>.Failure(
            PostingErrorCodes.MISSING_POSTING_AMOUNT,
            $"The apply context is missing an amount for source '{line.AmountSource}'.");
    }

    private async Task<Result<int>> ResolveAccountAsync(
        PostingRuleLine line,
        IReadOnlyDictionary<string, string>? overrides,
        CancellationToken cancellationToken)
    {
        string code = line.AccountSelector;
        if (overrides is not null && overrides.TryGetValue(line.AccountSelector, out string? overrideCode))
        {
            code = overrideCode;
        }

        int? accountId =
            await _referenceData.ResolveAccountIdByCodeAsync(code, cancellationToken).ConfigureAwait(false);
        if (accountId is null)
        {
            return Result<int>.Failure(
                PostingErrorCodes.POSTING_RULE_ACCOUNT_NOT_FOUND,
                $"Account selector code '{code}' resolved to no postable account.");
        }

        return Result<int>.Success(accountId.Value);
    }

    private JournalEntryLineRequest BuildLine(
        PostingRuleLine line,
        int accountId,
        decimal amount,
        ApplyPostingRuleRequest request,
        decimal exchangeRate)
    {
        bool isDebit = (line.DebitOrCredit == PostingDebitOrCredit.Debit) != request.SwapSides;
        decimal baseAmount = _countryStrategy.ConvertToBase(amount, request.CurrencyCode, exchangeRate);
        return new JournalEntryLineRequest
        {
            AccountId = accountId,
            DebitAmount = isDebit ? amount : 0m,
            CreditAmount = isDebit ? 0m : amount,
            CurrencyCode = request.CurrencyCode,
            ExchangeRate = exchangeRate,
            BaseDebitAmount = isDebit ? baseAmount : 0m,
            BaseCreditAmount = isDebit ? 0m : baseAmount
        };
    }

    /// <summary>Checks that the lines balance and moves a cent left by the conversion onto the net line.</summary>
    private static Result<List<JournalEntryLineRequest>> CheckBalanced(
        IReadOnlyList<(PostingAmountSource Source, JournalEntryLineRequest Line)> materialized)
    {
        List<JournalEntryLineRequest> lines = [.. materialized.Select(item => item.Line)];
        decimal debits = lines.Sum(line => line.DebitAmount);
        decimal credits = lines.Sum(line => line.CreditAmount);
        if (decimal.Round(debits, 2) != decimal.Round(credits, 2))
        {
            return Unbalanced(debits, credits);
        }

        decimal baseDebits = lines.Sum(line => line.BaseDebitAmount);
        decimal baseCredits = lines.Sum(line => line.BaseCreditAmount);
        decimal leftover = baseDebits - baseCredits;
        if (leftover == 0m)
        {
            return Result<List<JournalEntryLineRequest>>.Success(lines);
        }

        int netIndex = materialized.ToList().FindIndex(item => item.Source == PostingAmountSource.Net);
        if (Math.Abs(leftover) > RoundingLeftover || netIndex < 0)
        {
            return Unbalanced(baseDebits, baseCredits);
        }

        JournalEntryLineRequest net = lines[netIndex];
        lines[netIndex] = net.DebitAmount != 0m
            ? net with { BaseDebitAmount = net.BaseDebitAmount - leftover }
            : net with { BaseCreditAmount = net.BaseCreditAmount + leftover };

        return Result<List<JournalEntryLineRequest>>.Success(lines);
    }

    private static Result<List<JournalEntryLineRequest>> Unbalanced(decimal debits, decimal credits)
    {
        return Result<List<JournalEntryLineRequest>>.Failure(
            PostingErrorCodes.POSTING_RULE_UNBALANCED,
            $"Materialized lines do not net to zero (debits {debits}, credits {credits}).");
    }

    private async Task<Result<JournalEntryDto>> DelegateToJournalAsync(
        PostingRule rule,
        ApplyPostingRuleRequest request,
        IReadOnlyList<JournalEntryLineRequest> lines,
        CancellationToken cancellationToken)
    {
        CreateJournalEntryRequest createRequest = new()
        {
            EntryDate = request.EntryDate,
            Description = BuildDescription(rule, request),
            Lines = lines,
            SourceDocumentType = request.SourceDocumentType,
            SourceDocumentId = request.SourceDocumentId
        };

        Result<JournalEntryDto> draft = await _journalEntries
            .CreateDraftAsync(createRequest, _countryStrategy.BaseCurrencyCode, cancellationToken)
            .ConfigureAwait(false);
        if (!draft.IsSuccess || !request.PostImmediately)
        {
            return draft;
        }

        _logger.LogInformation(
            "Posting rule {RuleKey} produced draft {EntryId}; posting immediately.",
            rule.RuleKey,
            draft.Value!.Id);

        PostJournalEntryRequest postRequest = new() { RowVersion = draft.Value!.RowVersion };
        return await _journalEntries.PostAsync(draft.Value!.Id, postRequest, cancellationToken).ConfigureAwait(false);
    }

    private static string BuildDescription(PostingRule rule, ApplyPostingRuleRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            return request.Description;
        }

        return $"{rule.RuleKey}: {rule.Description}";
    }
}
