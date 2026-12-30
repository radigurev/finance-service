/** The currency finance books in. The server stays the authority (SDD-CTRY-001 §2.4). */
export const BASE_CURRENCY = 'EUR';

const LEV = 'BGN';
const LEV_PER_EURO = 1.95583;
const EURO_PER_LEV = 0.511292;

/** The exchange rate nobody may change (EUR and BGN), or `null` when the operator types it. */
export function fixedRate(currencyCode: string): number | null {
  if (currencyCode === BASE_CURRENCY) {
    return 1;
  }
  return currencyCode === LEV ? EURO_PER_LEV : null;
}

/** Converts an amount to the base currency like the server: BGN is divided, the rest is multiplied. */
export function toBase(amount: number, currencyCode: string, exchangeRate: number): number {
  const converted = currencyCode === LEV ? amount / LEV_PER_EURO : amount * exchangeRate;
  return Math.round(converted * 100) / 100;
}
