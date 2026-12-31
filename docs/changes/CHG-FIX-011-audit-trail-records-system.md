# CHG-FIX-011 — The audit trail records every user as `system`

> Created: 2026-12-31
> Author: Radoslav Gurev
> Status: Implemented
> Related specs: SDD-AUDIT-001 (§2.3), SDD-INT-AUTH-001 (§2.7)
> Originating ticket: none

---

## 1. Summary

Every audit entry of a service named `system`, also when a signed-in user made the change. The services now take the user name from `username`, the claim the login token really has.

## 2. Motivation

The class that reads the current user, `HttpContextCurrentUserAccessor`, has a copy in six services. Every copy looked for the claims `name`, `unique_name`, `preferred_username` and `email`, and the token of auth-service has none of them. The class then fell back to `system` without an error. All 582 entries the services wrote from 2026-12-27 to 2026-12-31 say `system`; users made about 335 of them.

No test noticed: the unit tests replace the class, and the token of the integration tests had `unique_name`.

## 3. Scope

### In scope
- The user name in the audit entries of Accounts, Invoices, Journal, Nomenclature, Payments and Periods.

### Out of scope (explicit)
- The user id. `UserId` and the user columns of the documents stay the empty GUID (SDD-AUDIT-001 §7).
- Entries written by event consumers. They keep `system` (SDD-AUDIT-001 §2.3).
- Entries written before this fix. The table is insert-only (SDD-AUDIT-001 §2.5).
- One shared class instead of six copies. SDD-PAY-001 §7 keeps that for a change of its own.

## 4. Proposed Behavior

1. An audit entry a service writes in a user's request MUST name the signed-in user, taken from the claim `username`.
2. An audit entry a service writes without a user's request MUST name `system`.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-AUDIT-001 | §2.3, §5, §6, §7 | Rule for the name and its tests; the missing user id as an open item |
| SDD-INT-AUTH-001 | §2.7 (new), §5, §6 | The claim that holds the user name |

## 6. Database Changes

None.

## 7. API Changes

None.

## 8. Event Contract Changes

None.

## 9. Frontend Impact

None.

## 10. Testing

- `GetUsername_LoginToken_ReturnsTheUserName` — [Unit], all six services
- `GetUsername_WithoutRequest_ReturnsSystem` — [Unit], the three services with event consumers
- `Create_WritesOutboxMessageAndAuditRow_InSameTransaction` — [Integration], now also checks the name. The token of the integration tests has the claim `username`, like a real one.

## 11. Rollout

1. Deploy the six services, in any order. There is no migration.
2. Check it: edit a draft payment as a signed-in user. `SELECT TOP 1 Username FROM finance_payments.audit.OperationsEvents WHERE EventType = 'PaymentUpdated' ORDER BY Id DESC` returns that user's name. Without the filter the newest entry can be one that a service wrote by itself, with `system`.

## 12. Risks

- A service that still runs the old version keeps writing `system`.
- If auth-service renames the claim, the entries say `system` again, without an error.
- A user named `system` could not be told apart from a service (SDD-AUDIT-001 §7).

## 13. Open Questions

None.
