# CHG-FIX-010 — An invoice without VAT is never posted

> Created: 2026-12-30
> Author: Radoslav Gurev
> Status: Implemented
> Related specs: SDD-FIN-006 (§2.3, §2.9), SDD-FIN-001 (§2.4), SDD-INV-001 (§2.5)
> Originating ticket: CHG-FIX-008 §12

---

## 1. Summary

A confirmed invoice or note with a VAT total of 0.00 got no journal entry and showed "Posting…" for good. The posting engine now leaves out a rule line whose amount is 0, so the entry is made from the other two lines and the invoice reaches `Posted`.

## 2. Motivation

0% is a legal VAT rate in Bulgaria and the default of a new invoice line. `PostingEngine.MaterializeLinesAsync` made one journal line for every line of the posting rule, so the VAT line had neither debit nor credit. The journal path rejects such a line with `LINE_HAS_NO_AMOUNT`, as SDD-FIN-001 §2.4 requires. After the retries the message went to `InvoiceConfirmedEvent_error`, and Invoices never heard of a posting.

## 3. Scope

### In scope
- Every posting through the engine: invoices, credit and debit notes, and `POST /api/v1/posting/apply`.

### Out of scope (explicit)
- An invoice with a total of 0.00 is still not posted (`MIN_TWO_LINES_REQUIRED`).
- The line check does not change: a line without an amount stays forbidden.

## 4. Proposed Behavior

1. A rule line whose amount is `0` MUST NOT become a journal line.
2. A missing amount MUST still fail with `MISSING_POSTING_AMOUNT`.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-FIN-006 | §2.3, §2.9, §5, §6.1 | Rule for the amount 0, and its test |
| CHG-FIX-008 | §11, §12 | The open risk is fixed here |

## 6. Database Changes

None.

## 7. API Changes

None.

## 8. Event Contract Changes

None.

## 9. Frontend Impact

None.

## 10. Testing

- `Apply_ZeroTaxSaleInvoice_PostsTwoLineEntry` — [Unit]

## 11. Rollout

1. Deploy Journal, after CHG-FIX-009 is deployed as its §11 describes. Without CHG-FIX-009, Payments can take a replayed message, and the invoice is never posted.
2. Invoices already stuck are not posted by themselves: from `InvoiceConfirmedEvent_error` replay only the messages of invoices that are still `Confirmed`, and none whose entry was made by hand on the Journal screen, because Journal would post a second one.
   - Replay while the period of the invoice is open. In a closed period the replay fails with `POSTING_PERIOD_CLOSED` and leaves four drafts, one per attempt.
   - An invoice confirmed before CHG-FIX-009 may have no open item in Payments. It becomes `Posted`, but no payment can be allocated to it.

## 12. Risks

- A stuck invoice whose message is no longer in the error queue stays `Confirmed`: `POST /api/v1/invoices/{id}/post` answers `INVOICE_NOT_CONFIRMED`.
- An invoice without VAT in a foreign currency is now posted with the exchange rate 1, like one with VAT, so its base amounts are wrong (SDD-PAY-001 §7). A posted entry cannot be edited.

## 13. Open Questions

None.
