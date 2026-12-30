namespace Finance.Common.ErrorCodes;

/// <summary>
/// Cross-cutting machine-readable error codes shared by every Finance domain.
/// Used as the <c>title</c> field of ProblemDetails responses and in
/// FluentValidation <c>.WithErrorCode(...)</c> calls.
/// </summary>
public static class CommonErrorCodes
{
    /// <summary>An unclassified failure with no more specific code available.</summary>
    public const string GENERIC_ERROR = nameof(GENERIC_ERROR);

    /// <summary>One or more shape, range, or business validations failed.</summary>
    public const string VALIDATION_FAILED = nameof(VALIDATION_FAILED);

    /// <summary>A row version mismatch was detected during a concurrent write. Single source for this code.</summary>
    public const string CONCURRENT_MODIFICATION = nameof(CONCURRENT_MODIFICATION);

    /// <summary>The currency is not accepted for a document with this date.</summary>
    public const string CURRENCY_NOT_ALLOWED = nameof(CURRENCY_NOT_ALLOWED);

    /// <summary>A document in a foreign currency has no exchange rate.</summary>
    public const string EXCHANGE_RATE_REQUIRED = nameof(EXCHANGE_RATE_REQUIRED);
}
