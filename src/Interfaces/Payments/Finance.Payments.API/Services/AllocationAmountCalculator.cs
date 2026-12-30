using Finance.Country.Abstractions;
using Finance.Payments.DBModel.Models;

namespace Finance.Payments.API.Services;

/// <summary>
/// Computes the per-row allocation amounts via <see cref="ICountryStrategy"/> (SDD-PAY-002 §2.1, §2.9). All
/// arithmetic is <c>decimal</c> and the conversion is delegated to
/// <see cref="ICountryStrategy.ConvertToBase"/> so the country-agnostic core never inlines one — mirroring
/// <see cref="PaymentAmountCalculator"/>. Pure and side-effect-free.
/// </summary>
public sealed class AllocationAmountCalculator
{
    private readonly ICountryStrategy _countryStrategy;

    /// <summary>Creates a new <see cref="AllocationAmountCalculator"/>.</summary>
    /// <param name="countryStrategy">The country strategy owning the conversion (SDD-CTRY-001).</param>
    public AllocationAmountCalculator(ICountryStrategy countryStrategy)
    {
        ArgumentNullException.ThrowIfNull(countryStrategy);
        _countryStrategy = countryStrategy;
    }

    /// <summary>
    /// Computes the base allocated amount and the signed realized-FX difference for one allocation row.
    /// </summary>
    /// <param name="payment">The paying aggregate, supplying its own frozen exchange rate.</param>
    /// <param name="openItem">The matched open item, supplying the invoice's frozen booking rate.</param>
    /// <param name="allocatedAmount">The transactional amount being applied.</param>
    /// <param name="paymentMatches">The other matches of the payment.</param>
    /// <param name="invoiceMatches">The other matches of the invoice.</param>
    /// <returns>The two rounded figures stored on the allocation row.</returns>
    public AllocationAmounts Compute(
        Payment payment,
        InvoiceOpenItem openItem,
        decimal allocatedAmount,
        IEnumerable<PaymentAllocation> paymentMatches,
        IEnumerable<PaymentAllocation> invoiceMatches)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(openItem);

        bool usesUpPayment = payment.AllocatedAmount + allocatedAmount == payment.Amount;
        decimal paymentShare = usesUpPayment
            ? payment.BaseAmount - paymentMatches.Sum(match => match.BaseAllocatedAmount)
            : _countryStrategy.ConvertToBase(allocatedAmount, payment.CurrencyCode, payment.ExchangeRate);

        bool settlesInvoice = openItem.SettledAmount + allocatedAmount == openItem.GrossTotal;
        decimal invoiceShare = _countryStrategy.ConvertToBase(
            settlesInvoice ? openItem.GrossTotal : allocatedAmount,
            openItem.CurrencyCode,
            openItem.BookingExchangeRate);
        if (settlesInvoice)
        {
            invoiceShare -= invoiceMatches.Sum(match => match.BaseAllocatedAmount - match.RealizedFxDifference);
        }

        return new AllocationAmounts
        {
            BaseAllocatedAmount = paymentShare,
            RealizedFxDifference = paymentShare - invoiceShare
        };
    }
}
