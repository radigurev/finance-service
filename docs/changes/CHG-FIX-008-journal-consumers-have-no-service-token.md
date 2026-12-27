# CHG-FIX-008 — The Journal event consumers have no token for their gateway reads

> Created: 2026-12-27
> Author: CHG-FIX-004 investigation
> Status: Implemented
> Related specs: SDD-FIN-002 (§2.6), SDD-FIN-004 (§2.7), SDD-PAY-001 (§2.5, §2.7), SDD-INV-001 (§2.5), SDD-INT-AUTH-001 (§7)
> Originating ticket: CHG-FIX-004

---

## 1. Summary

The three Journal event consumers read accounts, currencies and period status through the Finance Gateway, but a consumer runs outside any HTTP request, so there is no user token to forward and every such read is answered with 401. As a result nothing is posted automatically for a confirmed invoice or payment, and since CHG-FIX-004 no `PaymentReversedEvent` can reverse a still-`Posted` entry. The consumers need a service token.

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

**Documentation that contradicts the code.**
- SDD-FIN-004 §2.7 (`:103`, `:330`) and `CLAUDE.md:135` name a `ServiceToServiceJwtHandler`. No such class exists in `src`.
- `CHG-ENH-003:119` says the event handshake keeps working while every endpoint returns 403. It does not: the consumers depend on the same permission-gated endpoints.

## 3. Scope

### In scope
- A token for the gateway reads made by `InvoiceConfirmedEventConsumer`, `PaymentConfirmedEventConsumer` and `PaymentReversedEventConsumer`.

### Out of scope (explicit)
- The period guard and the reversal logic (SDD-FIN-002 §2.6, CHG-FIX-004).

## 4. Proposed Behavior

1. A gateway read made while consuming an event MUST carry a service token holding `finance.account:read`, `finance.nomenclature:read` (`CurrenciesController.cs:57`) and `finance.period:read`.
2. A request made on behalf of a user MUST keep forwarding the user's token.
3. A `PaymentReversedEvent` for a `Posted` entry in an open period MUST reverse it.
4. If the period closed after the payment's own check (SDD-PAY-001 §2.7), the consume MUST still fail until the period is reopened.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-FIN-002 | §2.6 | Remove the known gap |
| SDD-FIN-004 | §2.7, §7 | Describe the handler chain that exists |
| SDD-PAY-001 | §2.7 | Remove the note that the consume fails |
| SDD-INT-AUTH-001 | §7 | Record how service tokens are issued |
| CHG-ENH-003 | §8 | Correct the statement about the event handshake |

## 6. Database Changes

None.

## 7. API Changes

None.

## 8. Event Contract Changes

None.

## 9. Frontend Impact

None.

## 10. Testing

One test per rule in §4:
- `GatewayRead_WhileConsumingEvent_CarriesServiceToken` — [Unit]
- `GatewayRead_InsideUserRequest_ForwardsUserToken` — [Unit]
- `Integration_PaymentReversedEvent_PostedEntryInOpenPeriod_ReversesEntry` — [Integration]
- `Integration_PaymentReversedEvent_PeriodClosedAfterPaymentCheck_FailsUntilReopened` — [Integration]
- `GatewayRead_SecondRead_LogsInAgainOnlyNearExpiry` — [Unit]
- `GatewayRead_LoginRefused_IsNotReportedAsMissingAccount` — [Unit]

## 11. Rollout

In every environment, in this order:
1. In auth-service (Warehouse screens Roles and Users, or its API) create a role with exactly `finance.account:read`, `finance.nomenclature:read` and `finance.period:read`, for example `Finance Journal Service`, and an active user with that role, for example `finance_journal`. Role names allow letters, digits and spaces; user names letters, digits and underscores.
2. Set `ServiceUser:Username` and `ServiceUser:Password` for Journal. In Docker: `JOURNAL_SERVICE_USERNAME` and `JOURNAL_SERVICE_PASSWORD` in `.env`.
3. Deploy Journal.
4. Recover what failed before. Payments still `Confirmed`: `POST /api/v1/payments/{id}/post`, which answers 409 `PAYMENT_POSTING_PENDING` and sends the event again. Invoices and reversals: replay `InvoiceConfirmedEvent_error` and `PaymentReversedEvent_error`, at most about 20 messages a minute, because one posting makes 9 gateway reads and the gateway allows 200 requests a minute per caller.

## 12. Risks

- Messages dead-lettered before the fix are not retried on their own; they need a replay.
- Journal does not start without the two settings. A wrong password or a missing permission does not stop the start: the consumes fail and are dead-lettered, as before.
- Documents without an active posting rule still fail with `POSTING_RULE_NOT_FOUND`; rule seeding is off by default (`CHG-ENH-003` §11).
- A posting that fails at the period check leaves one draft entry per attempt (`PostingEngine.cs:202-216`). Until now the 401 came before the draft. Drafts do not count in the ledger.
- Journal and Payments both have an `InvoiceConfirmedEventConsumer` on a queue of the same name, so a confirmed invoice most likely reaches only one of them. Not confirmed, and not part of this fix.

## 13. Open Questions

None. Decided on 2026-12-27: Journal logs in as its own service user through the existing login endpoint, and auth-service does not change (SDD-INT-AUTH-001 §2.6).
