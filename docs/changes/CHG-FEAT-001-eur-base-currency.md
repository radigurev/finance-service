# CHG-FEAT-001 — EUR is the base currency of finance

> Created: 2026-12-30
> Author: Radoslav Gurev
> Status: Implemented
> Related specs: SDD-CTRY-001, SDD-FIN-001, SDD-FIN-002, SDD-FIN-006, SDD-INV-001, SDD-PAY-001, SDD-PAY-002, SDD-PAY-003, SDD-UI-FIN-001, SDD-UI-FIN-002, SDD-INFRA-009
> Originating ticket: none

---

## 1. Summary

Finance books in EUR and converts every document at its own rate. BGN is accepted only for documents dated before 2026 and for payments of BGN invoices. Exchange differences between an invoice and its payment are posted to 624 (loss) and 724 (gain). A script that the user runs converts the stored amounts.

## 2. Motivation

Bulgaria uses the euro since 1 January 2026, but finance still booked in BGN. The ledger also ignored the rate of the document: it posted every line at the rate 1, and an invoice in a foreign currency without a rate got the rate 1.

## 3. Scope

### In scope
- The base currency, the conversion of invoices, payments and journal lines, and the rate fields of the forms.
- The rule for BGN on new documents and on payments of BGN invoices.
- A journal entry for the exchange difference of a match, and one for its release.
- The script that converts the stored base amounts.

### Out of scope (explicit)
- Rate lookup, revaluation and matching across currencies (SDD-FIN-005).
- A payment in EUR for an invoice in BGN.
- An endpoint that returns the base currency.

## 4. Proposed Behavior

1. The base currency MUST be EUR, and every service MUST take it from `ICountryStrategy.BaseCurrencyCode`.
2. Every base amount MUST be the document amount converted by `ICountryStrategy.ConvertToBase`: an amount in EUR stays as it is, an amount in BGN is divided by 1.95583, any other amount is multiplied by the rate of the document. The result is rounded to cents, half away from zero.
3. The rate of BGN MUST be 0.511292, set by the server. A rate sent for BGN on an invoice or a payment is ignored. A journal line in BGN with another rate MUST fail with `INVALID_LINE_BASE_AMOUNT`.
4. A new document in BGN MUST be dated before 1 January 2026, otherwise it fails with `CURRENCY_NOT_ALLOWED`. The rule is checked where a document is entered or changed, never when it is confirmed, posted, matched or reversed.
5. A payment in BGN dated 2026 or later MUST be accepted when its counterparty has an open invoice in BGN in the same direction.
6. A stored draft in BGN dated 2026 or later MAY be changed and stay in BGN, also with a new date. A payment has to keep its counterparty for that; for another one rule 5 applies.
7. An invoice in a currency other than EUR and BGN MUST have a rate, otherwise it fails with `EXCHANGE_RATE_REQUIRED`. A draft from a Warehouse event is kept without a rate (stored as 0) and MUST NOT be confirmed until the operator has typed one. The posting engine refuses a foreign document without a rate with the same code.
8. When the converted lines of a posting rule differ by one cent, the cent MUST go on the net line.
9. When a match leaves a difference in EUR, Journal MUST post it: customer receipt with a gain debit 411, credit 724; with a loss debit 624, credit 411; supplier payment with a gain debit 401, credit 724; with a loss debit 624, credit 401.
10. The release of a match MUST post the same entry with debit and credit swapped.
11. The date of such an entry is the day (UTC) of the match or of the release, without a time.
12. The conversion script MUST convert the stored base amounts exactly once. It is the only change that may touch posted entries, and it writes an audit row.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-CTRY-001 | §2.1, §2.4, §2.7 | EUR, three new members, four new rule templates |
| SDD-FIN-001 | §2.1, §2.2, §2.7 | Base currency from the strategy, conversion, one cent on a foreign line |
| SDD-FIN-002 | §2.3, §2.5, §2.8 | Rule for BGN, exception for the conversion script |
| SDD-FIN-006 | §2.3 to §2.5, §2.9 | Rate of the document, leftover cent, swapped sides |
| SDD-INV-001 | §2.3, §2.6, §2.14 | Rate required, editable while `Draft`, frozen at confirm |
| SDD-PAY-001 | §1, §2.3, §2.5, §2.6, §2.8 | Fixed rate and rule for BGN, conversion |
| SDD-PAY-002 | §1, §2.9, §2.10 | Exchange difference, posted by Journal |
| SDD-PAY-003 | §2.2 | Conversion |
| SDD-UI-FIN-001 | §2.4, §2.5 | Rate field |
| SDD-UI-FIN-002 | §2.3, §2.10, §3.4 | Fixed rates, posted difference |
| SDD-INFRA-009 | §4 | Two error codes |

## 6. Database Changes

No schema change. The script `src/Databases/Scripts/CHG-FEAT-001_convert-base-currency-to-eur.sql` converts the stored base amounts. The rollback is the backup.

## 7. API Changes

- Optional `exchangeRate` on `PUT /api/v1/invoices/{id}`.
- Optional `exchangeRate` and `swapSides` on `POST /api/v1/posting/apply`.
- New codes `CURRENCY_NOT_ALLOWED` and `EXCHANGE_RATE_REQUIRED` (400) in `CommonErrorCodes`, with texts in both locales.

## 8. Event Contract Changes

- Journal consumes `PaymentAllocatedEvent` and `PaymentDeallocatedEvent` on the queue `RealizedFxDifference`.
- `PaymentDeallocatedEvent` gets two optional fields, `Direction` and `RealizedFxDifference`. Older messages can still be read.

## 9. Frontend Impact

- The invoice form and the posting dialog get a rate field. The payment and journal forms fix the rate of EUR and BGN. For every other currency all four say which way round the rate is typed.
- `frontend/src/shared/utils/currency.ts` holds the base currency and the rate of BGN.
- New keys in both locales: `common.fixedRateHint`, `common.rateHint`, `invoices.exchangeRate`, `postingRules.exchangeRate`, their validation texts and the two error codes.

## 10. Testing

The new tests are listed in the Test Plan of each touched spec.

## 11. Rollout

1. Stop finance when its RabbitMQ queues are empty. Back up `finance_invoices`, `finance_payments` and `finance_journal`.
2. Run the script in your SQL client. It changes all three databases or none, and a second run changes nothing. Its last results must show 0 rows left in BGN and equal debit and credit totals. The local databases were converted on 2026-12-31 with single updates that make the same changes; the script itself has not been run yet.
3. Start the new version only after the script has run. Before that, reports add BGN and EUR as one currency, and no payment may be matched: the match would store and post a wrong exchange difference, and the script then stops until that match is released.
4. Before the first payment in a foreign currency is matched, create the accounts 624 (expense) and 724 (revenue) and the four posting rules of SDD-CTRY-001 §2.4 in the app, and generate the periods of the current year. Seeding stays off until the accountant signs off. Without them the match is saved and the message waits in `RealizedFxDifference_error`; replay it afterwards. When only the period is missing or closed, every attempt also leaves a draft "Exchange difference ..." in the journal: delete these drafts and do not post them.
5. Before an invoice from before 2026 is confirmed, generate the periods of its year. Without them the posting fails with `POSTING_PERIOD_CLOSED`.

## 12. Risks

- A credit or debit note for a BGN invoice is a new document: dated 2026 or later it has to be in EUR.
- A draft from a Warehouse event in BGN dated 2026 or later is not refused (none arrives today, CHG-FIX-009 §3).
- The app holds the base currency and the BGN rate as constants, because no endpoint returns them.
- The confirmed BGN invoices ФПр-2026-000001, -000002 and -000004 have no open item, so they still cannot be matched (CHG-FIX-009 §3). Once the other open BGN invoices of their counterparty are paid, a new payment in BGN for these three is refused as well.
- The error-queue message of ФПр-2026-000001 may still be replayed: BGN is divided whatever rate the message carries.

## 13. Open Questions

None.
