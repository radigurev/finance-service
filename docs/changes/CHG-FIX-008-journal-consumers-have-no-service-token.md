# CHG-FIX-008 — The Journal event consumers have no token for their gateway reads

> Created: 2026-12-27
> Author: CHG-FIX-004 investigation
> Status: Implemented
> Related specs: SDD-FIN-002 (§2.6), SDD-FIN-004 (§2.7), SDD-PAY-001 (§2.5, §2.7), SDD-INV-001 (§2.5), SDD-INT-AUTH-001 (§2.6), SDD-INFRA-005 (§2.1)
> Originating ticket: CHG-FIX-004

---

## 1. Summary

The three Journal event consumers read accounts, currencies and period status through the Finance Gateway, but a consumer runs outside any HTTP request, so there is no user token to forward and every such read is answered with 401. As a result nothing is posted automatically for a confirmed invoice or payment, and since CHG-FIX-004 no `PaymentReversedEvent` can reverse a still-`Posted` entry. The consumers need a service token. Behind the 401 a second, older fault blocked the same posting: list endpoints lost the value of a filter in the query string, so no account could be found by its code (§2).

## 2. Motivation

**Cause.** All three gateway clients of the Journal service get their token from `BearerTokenForwardingHandler` alone (`src/Interfaces/Journal/Finance.Journal.API/Program.cs:177-195`). The handler copies the inbound `Authorization` header from the ambient `HttpContext` (`Http/BearerTokenForwardingHandler.cs:42`), which is null in a consumer.

**Posting (pre-existing).**
- `PostingEngine.cs:141-148` resolves each account code through `GET /api/v1/accounts`, which needs `finance.account:read` (`AccountsController.cs:47`). `GatewayReferenceDataReader.cs:127-134` turns the 401 into `null`.
- `PaymentConfirmedEventConsumer.cs:94-102` and `InvoiceConfirmedEventConsumer.cs:93-101` then throw with `POSTING_RULE_ACCOUNT_NOT_FOUND`. The document stays `Confirmed` and the message is dead-lettered.

**Reversal (since CHG-FIX-004).**
- `PaymentReversedEventConsumer.cs:56-63` skips an already-`Reversed` entry. For a `Posted` entry it calls `ReverseAsync`, whose period lookup needs `finance.period:read` (`FiscalPeriodsController.cs:71`). The guard fails closed on the 401 and returns `POSTING_PERIOD_CLOSED`.
- Every consume for a `Posted` entry is therefore dead-lettered after three retries, open periods included. The payment is already `Reversed`; its entry stays `Posted`.
- This is reachable although automatic posting fails: an operator can post a payment's entry with `POST /api/v1/posting/apply`, passing `SourceDocumentType`/`SourceDocumentId` (`ApplyPostingRuleRequest.cs:42-48`; no validator restricts them). The next `PaymentConfirmedEvent` then only re-publishes `PaymentPostedEvent` (`PaymentConfirmedEventConsumer.cs:73-82`) and the payment becomes `Posted`.
- Way out until this is fixed: an operator reverses the entry with `POST /api/v1/journal-entries/{id}/reverse` and their own token; a replay of the message then ends in the no-op.

**Posting, second cause (found on 2026-12-27, once the token was fixed).**
- The Posting Engine finds an account with `GET /api/v1/accounts?Filters[0].Field=Code&Filters[0].Operator=eq&Filters[0].Value=503`. The answer was 400 `INVALID_FILTER_VALUE` for every user, and `GatewayReferenceDataReader.cs:127-134` reported that as a missing account too.
- `FilterCriterion.Value` is declared as `object?` (`src/Finance.GenericFiltering/Models/FilterCriterion.cs:18`), and ASP.NET Core does not fill such a property from a query string. All list endpoints that filter share this; the year filter on the Periods screen failed the same way.

**Documentation that contradicts the code.**
- SDD-FIN-004 §2.7 (`:103`, `:330`) and `CLAUDE.md:135` name a `ServiceToServiceJwtHandler`. No such class exists in `src`.
- `CHG-ENH-003:119` says the event handshake keeps working while every endpoint returns 403. It does not: the consumers depend on the same permission-gated endpoints.

## 3. Scope

### In scope
- A token for the gateway reads made by `InvoiceConfirmedEventConsumer`, `PaymentConfirmedEventConsumer` and `PaymentReversedEventConsumer`.
- The value of a filter in the query string of every list endpoint that filters (SDD-INFRA-005 §2.1).

### Out of scope (explicit)
- The period guard and the reversal logic (SDD-FIN-002 §2.6, CHG-FIX-004).

## 4. Proposed Behavior

1. A gateway read made while consuming an event MUST carry a service token holding `finance.account:read`, `finance.nomenclature:read` (`CurrenciesController.cs:57`) and `finance.period:read`.
2. A request made on behalf of a user MUST keep forwarding the user's token.
3. A `PaymentReversedEvent` for a `Posted` entry in an open period MUST reverse it.
4. If the period closed after the payment's own check (SDD-PAY-001 §2.7), the consume MUST still fail until the period is reopened.
5. The value of a filter in the query string of a list endpoint that filters MUST reach the filter, so that the account lookup of the Posting Engine returns the account with that code.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-FIN-002 | §2.6 | Remove the known gap |
| SDD-FIN-004 | §2.7, §7 | Describe the handler chain that exists |
| SDD-PAY-001 | §2.7 | Remove the note that the consume fails |
| SDD-INT-AUTH-001 | §2.6 (new), §5-§7 | Record how service tokens are issued |
| CHG-ENH-003 | §8 | Correct the statement about the event handshake |
| SDD-INFRA-005 | §2.1, §5-§7 | Filter values in the query string |
| SDD-INFRA-001 | §1 | Name the new binder provider |

## 6. Database Changes

None.

## 7. API Changes

No new or changed endpoint, field or error code. A list filter with a value works; before, it returned 400 `INVALID_FILTER_VALUE`. Two lists ignored filters before and still do: `GET /api/v1/general-ledger/accounts/{accountId}` and `GET /api/v1/counterparty-balances` (SDD-INFRA-005 §2.1).

## 8. Event Contract Changes

None.

## 9. Frontend Impact

No change in the frontend code. The year filter on the Periods screen starts to work.

## 10. Testing

One test per rule in §4:
- `GatewayRead_WhileConsumingEvent_CarriesServiceToken` — [Unit]
- `GatewayRead_InsideUserRequest_ForwardsUserToken` — [Unit]
- `Integration_PaymentReversedEvent_PostedEntryInOpenPeriod_ReversesEntry` — [Integration]
- `Integration_PaymentReversedEvent_PeriodClosedAfterPaymentCheck_FailsUntilReopened` — [Integration]
- `GatewayRead_SecondRead_LogsInAgainOnlyNearExpiry` — [Unit]
- `GatewayRead_LoginRefused_IsNotReportedAsMissingAccount` — [Unit]
- `BindQueryString_FilterWithValue_KeepsTheValue` — [Unit]
- `List_FilterByCode_ReturnsOnlyThatAccount` — [Integration]

## 11. Rollout

In every environment, in this order:
1. In auth-service (Warehouse screens Roles and Users, or its API) create a role with exactly `finance.account:read`, `finance.nomenclature:read` and `finance.period:read`, for example `Finance Journal Service`, and an active user with that role, for example `finance_journal`. Role names allow letters, digits and spaces; user names letters, digits and underscores.
2. Set `ServiceUser:Username` and `ServiceUser:Password` for Journal. In Docker: `JOURNAL_SERVICE_USERNAME` and `JOURNAL_SERVICE_PASSWORD` in `.env`.
3. Deploy all Finance services. The filter fix is in the shared web library, and Journal depends on it in Accounts.
4. Recover what failed before, at most about 15 messages a minute, because posting an invoice makes 12 gateway reads (a payment 9) and the gateway allows 200 requests a minute per caller. Leave out a document whose entry was already made by hand on the Journal screen: Journal does not recognise that entry and posts a second one.
   - Payments still `Confirmed`: `POST /api/v1/payments/{id}/post`, which answers 409 `PAYMENT_POSTING_PENDING` and sends the event again. Never replay `PaymentConfirmedEvent_error`: for a payment that was posted this way and reversed later, the old message posts a second entry.
   - Invoices: as long as CHG-FIX-009 is not deployed, stop Payments first, or it can take a replayed message and the invoice is never posted (§12). From `InvoiceConfirmedEvent_error` replay only the messages of invoices that are still `Confirmed`. For an invoice cancelled in the meantime the message posts an entry without a valid document (`CHG-FIX-005`). Start Payments again when the invoices are `Posted`; one without VAT stays `Confirmed` until CHG-FIX-010 is deployed and its message is replayed again (§12). The replayed invoices get no open item in Payments.
   - Reversals: replay `PaymentReversedEvent_error`. An entry that is already `Reversed` is skipped.

## 12. Risks

- Invoice and reversal messages dead-lettered before the fix are not retried on their own; they need the replay in §11 step 4.
- Journal does not start without the two settings. A wrong password or a missing permission does not stop the start: the consumes fail and are dead-lettered, as before.
- Documents without an active posting rule still fail with `POSTING_RULE_NOT_FOUND`; rule seeding is off by default (`CHG-ENH-003` §11).
- A posting that fails at the period check leaves one draft entry per attempt (`PostingEngine.cs:202-216`). Until now the 401 came before the draft. Drafts do not count in the ledger.
- Two queues are each read by two services, because the consumers have the same name, so a message reaches only one of the two. Not part of this fix; fixed by CHG-FIX-009.
  - `InvoiceConfirmedEvent`, Journal and Payments (seen both ways in the UI test). If Journal takes the message, the invoice gets no open item in Payments. If Payments takes it, the invoice stays `Confirmed` without an entry; no message is left to replay, and `POST /api/v1/invoices/{id}/post` answers `INVOICE_NOT_CONFIRMED`.
  - `InvoicePostedEvent`, Invoices and Payments (read in the code). If Payments takes the message, the entry is `Posted` but the invoice stays `Confirmed` and can still be cancelled. Payments has no open item for it, so the message ends in `InvoicePostedEvent_error`; replay it from there, and as long as CHG-FIX-009 is not deployed, stop Payments first (CHG-FIX-009 §11 step 5).
- An invoice without VAT is still not posted: the tax line of its rule gets the amount 0 and is rejected with `LINE_HAS_NO_AMOUNT` (`PostingEngine.cs:153-170`, `JournalEntryLineRequestValidator.cs:17-20`). Read in the code, not part of this fix. Fixed by CHG-FIX-010.

## 13. Open Questions

None. Decided on 2026-12-27: Journal logs in as its own service user through the existing login endpoint, and auth-service does not change (SDD-INT-AUTH-001 §2.6).
