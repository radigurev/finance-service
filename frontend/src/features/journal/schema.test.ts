import { describe, it, expect } from 'vitest';
import { journalFormSchema, journalLineSchema, withBaseAmounts } from './schema';

function debitLine(over: Partial<Record<string, unknown>> = {}) {
  return { accountId: 1, currencyCode: 'EUR', exchangeRate: 1, debitAmount: 100, creditAmount: 0, ...over };
}
function creditLine(over: Partial<Record<string, unknown>> = {}) {
  return { accountId: 2, currencyCode: 'EUR', exchangeRate: 1, debitAmount: 0, creditAmount: 100, ...over };
}

describe('journalLineSchema (SDD-FIN-001)', () => {
  it('accepts a debit-only line', () => {
    expect(journalLineSchema.safeParse(debitLine()).success).toBe(true);
  });

  it('rejects a line that has both debit and credit (debit XOR credit)', () => {
    const result = journalLineSchema.safeParse(debitLine({ creditAmount: 50 }));
    expect(result.success).toBe(false);
    expect(issueMessages(result)).toContain('journal.validation.debitXorCredit');
  });

  it('rejects a line that has neither debit nor credit', () => {
    const result = journalLineSchema.safeParse(debitLine({ debitAmount: 0, creditAmount: 0 }));
    expect(result.success).toBe(false);
    expect(issueMessages(result)).toContain('journal.validation.lineHasNoAmount');
  });

  it('rejects a non-positive exchange rate', () => {
    const result = journalLineSchema.safeParse(debitLine({ exchangeRate: 0 }));
    expect(result.success).toBe(false);
    expect(issueMessages(result)).toContain('journal.validation.ratePositive');
  });
});

describe('journalFormSchema (SDD-FIN-001 balance invariant)', () => {
  it('accepts a balanced two-line entry', () => {
    const result = journalFormSchema.safeParse({
      entryDate: '2026-06-01',
      description: 'Opening balance',
      lines: [debitLine(), creditLine()]
    });
    expect(result.success).toBe(true);
  });

  it('rejects fewer than two lines', () => {
    const result = journalFormSchema.safeParse({
      entryDate: '2026-06-01',
      description: 'x',
      lines: [debitLine()]
    });
    expect(result.success).toBe(false);
    expect(issueMessages(result)).toContain('journal.validation.minTwoLines');
  });

  it('rejects an unbalanced entry on the base-currency totals', () => {
    const result = journalFormSchema.safeParse({
      entryDate: '2026-06-01',
      description: 'Lopsided',
      lines: [debitLine({ debitAmount: 100 }), creditLine({ creditAmount: 80 })]
    });
    expect(result.success).toBe(false);
    expect(issueMessages(result)).toContain('journal.validation.unbalanced');
  });

  it('balances using the foreign rate so the base amounts reconcile', () => {
    // 50 USD @ 0.923456 debit balances 46.17 EUR credit at rate 1.
    const result = journalFormSchema.safeParse({
      entryDate: '2026-06-01',
      description: 'FX',
      lines: [
        debitLine({ currencyCode: 'USD', exchangeRate: 0.923456, debitAmount: 50 }),
        creditLine({ creditAmount: 46.17 })
      ]
    });
    expect(result.success).toBe(true);
  });
});

describe('withBaseAmounts', () => {
  const lev = { currencyCode: 'BGN', exchangeRate: 0.511292 };

  it('puts the cent left by the rounding on the largest line of the longer side', () => {
    const lines = withBaseAmounts([
      creditLine({ ...lev, creditAmount: 2 }),
      creditLine({ ...lev, creditAmount: 10 }),
      debitLine({ ...lev, debitAmount: 12 })
    ]);
    expect(lines.map((line) => line.baseCreditAmount)).toEqual([1.02, 5.12, 0]);
    expect(lines[2].baseDebitAmount).toBe(6.14);
  });

  it('leaves an entry that does not balance as it is', () => {
    const lines = withBaseAmounts([
      debitLine({ ...lev, debitAmount: 12 }),
      creditLine({ ...lev, creditAmount: 10 })
    ]);
    expect(lines[0].baseDebitAmount).toBe(6.14);
    expect(lines[1].baseCreditAmount).toBe(5.11);
  });

  it('moves no cent between lines with different rates', () => {
    const lines = withBaseAmounts([
      debitLine({ currencyCode: 'USD', exchangeRate: 0.92, debitAmount: 100 }),
      creditLine({ currencyCode: 'USD', exchangeRate: 0.9201, creditAmount: 60 }),
      creditLine({ currencyCode: 'USD', exchangeRate: 0.9202, creditAmount: 40 })
    ]);
    expect(lines[0].baseDebitAmount).toBe(92);
    expect(lines.map((line) => line.baseCreditAmount)).toEqual([0, 55.21, 36.81]);
  });
});

type ParseResultLike = { success: true } | { success: false; error: { issues: { message: string }[] } };

function issueMessages(result: ParseResultLike): string[] {
  return result.success ? [] : result.error.issues.map((i) => i.message);
}
