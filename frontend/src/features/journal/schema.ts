import { z } from 'zod';
import { toBase } from '@/shared/utils/currency';

/** Rounds to two-decimal money precision so floating drift does not break the balance check. */
function roundMoney(value: number): number {
  return Math.round(value * 100) / 100;
}

/**
 * A single journal-entry line. Exactly one of debit / credit may carry a positive amount
 * (debit XOR credit); the foreign rate must be positive; the base-currency amounts are the
 * pre-computed equivalents the engine reconciles (SDD-FIN-001 §2.4, §2.7).
 */
export const journalLineSchema = z
  .object({
    accountId: z
      .number({ invalid_type_error: 'journal.validation.accountRequired' })
      .int()
      .positive('journal.validation.accountRequired'),
    currencyCode: z.string().trim().min(1, 'journal.validation.currencyRequired'),
    exchangeRate: z
      .number({ invalid_type_error: 'journal.validation.ratePositive' })
      .positive('journal.validation.ratePositive'),
    debitAmount: z.number().min(0, 'journal.validation.amountNonNegative'),
    creditAmount: z.number().min(0, 'journal.validation.amountNonNegative'),
    description: z.string().trim().max(500, 'journal.validation.lineDescriptionTooLong').optional()
  })
  .superRefine((line, ctx) => {
    const hasDebit = line.debitAmount > 0;
    const hasCredit = line.creditAmount > 0;
    if (hasDebit && hasCredit) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'journal.validation.debitXorCredit',
        path: ['debitAmount']
      });
    }
    if (!hasDebit && !hasCredit) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'journal.validation.lineHasNoAmount',
        path: ['debitAmount']
      });
    }
  });

/**
 * Journal-entry form schema (shared by create + edit). Enforces a memo, an entry date, a
 * minimum of two lines, valid lines, and the double-entry balance invariant on the
 * base-currency amounts (SDD-FIN-001 §2.3, §2.5).
 */
export const journalFormSchema = z
  .object({
    entryDate: z.string().trim().min(1, 'journal.validation.entryDateRequired'),
    description: z
      .string()
      .trim()
      .min(1, 'journal.validation.descriptionRequired')
      .max(500, 'journal.validation.descriptionTooLong'),
    lines: z.array(journalLineSchema).min(2, 'journal.validation.minTwoLines')
  })
  .superRefine((form, ctx) => {
    const lines = withBaseAmounts(form.lines);
    const totalBaseDebit = roundMoney(lines.reduce((sum, line) => sum + line.baseDebitAmount, 0));
    const totalBaseCredit = roundMoney(lines.reduce((sum, line) => sum + line.baseCreditAmount, 0));
    if (totalBaseDebit !== totalBaseCredit) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'journal.validation.unbalanced',
        path: ['lines']
      });
    }
  });

/** The fields of a line that decide its base-currency amounts. */
type ConvertibleLine = Pick<
  z.infer<typeof journalLineSchema>,
  'currencyCode' | 'exchangeRate' | 'debitAmount' | 'creditAmount'
>;

/**
 * Adds the base-currency amounts to the lines. When the lines have one currency and one rate and
 * balance, the cents left by the rounding go one each on the side with more lines, largest first.
 */
export function withBaseAmounts<T extends ConvertibleLine>(
  lines: T[]
): (T & { baseDebitAmount: number; baseCreditAmount: number })[] {
  const converted = lines.map((line) => {
    const rate = Number(line.exchangeRate) || 0;
    return {
      ...line,
      baseDebitAmount: toBase(Number(line.debitAmount) || 0, line.currencyCode, rate),
      baseCreditAmount: toBase(Number(line.creditAmount) || 0, line.currencyCode, rate)
    };
  });

  const sum = (pick: (line: (typeof converted)[number]) => number): number =>
    roundMoney(converted.reduce((total, line) => total + (Number(pick(line)) || 0), 0));
  const isOneRate = lines.every(
    (line) =>
      line.currencyCode === lines[0].currencyCode &&
      Number(line.exchangeRate) === Number(lines[0].exchangeRate)
  );
  if (!isOneRate || sum((line) => line.debitAmount) !== sum((line) => line.creditAmount)) {
    return converted;
  }

  const debits = converted.filter((line) => line.debitAmount > 0);
  const credits = converted.filter((line) => line.creditAmount > 0);
  const takesDebits = debits.length > credits.length;
  const side = takesDebits ? debits : credits;
  side.sort((a, b) => b.debitAmount + b.creditAmount - (a.debitAmount + a.creditAmount));

  const leftover = sum((line) => line.baseDebitAmount) - sum((line) => line.baseCreditAmount);
  const cent = Math.sign(leftover) / 100;
  for (const line of side.slice(0, Math.round(Math.abs(leftover) * 100))) {
    if (takesDebits) {
      line.baseDebitAmount = roundMoney(line.baseDebitAmount - cent);
    } else {
      line.baseCreditAmount = roundMoney(line.baseCreditAmount + cent);
    }
  }
  return converted;
}

/** The form's value shape. */
export type JournalFormValues = z.infer<typeof journalFormSchema>;

/** A single line's form value shape. */
export type JournalLineFormValues = z.infer<typeof journalLineSchema>;
