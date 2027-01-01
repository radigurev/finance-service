# SDD-INT-WH-001 — Warehouse → Finance Inbound Event Subscriptions

> Status: Implemented (Batch 16 — core shipped + tested; 68 unit tests green per the CLAUDE.md §0 lifecycle (`Implemented` = code shipped + tests pass + in force, may carry explicit `Deferred:` notes). The five Invoices-bound MassTransit consumers that turn Warehouse domain events into **draft** Finance invoice documents: `GoodsReceiptCompletedEvent` → draft Purchase Invoice, `GoodsReceiptLineAcceptedEvent` → draft Purchase Invoice for one line, `ShipmentCompletedEvent` → draft Sale Invoice, `CustomerReturnCompletedEvent` → draft Credit Note, `SupplierReturnShippedEvent` → draft Debit Note. Each consumer is idempotent (Redis `SETNX` keyed by queue and `MessageId`, plus source-document dedupe) and creates the draft via the SAME domain create path as the manual `POST /api/v1/invoices` (SDD-INV-001) — it does NOT confirm or post. Deferred: counterparty/product enrichment via the Warehouse Refit client (SDD-INT-WH-002).)
> Owner: Finance / Platform
> Last updated: 2026-12-31
> Category: Integration
> Service: `Finance.Invoices.API` — port **6005**, database `finance_invoices` (the consumers live in `Finance.Invoices.API/Consumers/`, SDD-INFRA-006 §2.3)
> Related: SDD-INV-001 (Invoice Lifecycle — the consumers create drafts via the SAME `InvoiceService` create path; they never define a parallel creation flow, never confirm, never post), SDD-INFRA-006 (MassTransit + outbox + `IdempotencyFilter<T>` — every consumer wraps in the idempotency filter; replays from retries/DLQ are safe), SDD-INFRA-004 (Redis — the `SETNX` idempotency store + reference caching; service availability MUST NOT depend on Redis), SDD-INT-AUTH-001 (shared JWT — the consumers run under a service identity; no per-request bearer for bus messages, but S2S enrichment calls to Warehouse use the S2S JWT handler), SDD-INT-WH-002 (Finance → Warehouse Refit — the OUTBOUND counterpart; counterparty/product enrichment, if any, goes through it), SDD-AUDIT-001 (the draft create writes an audit `Create` row — owned by SDD-INV-001), SDD-OBS-001 (structured logging with the inbound `CorrelationId` on the NLog scope; tracing via `traceparent` propagated over the bus), SDD-EVTLOG-001 (the inbound events MAY also be archived)
> ISA-95: Level 4 (Business Planning & Logistics) — cross-domain business-transaction integration (Warehouse Purchasing/Fulfillment → Finance Documents)

---

## 1. Context & Scope

Warehouse and Finance share a single MassTransit + RabbitMQ event mesh (FINANCE-MICROSERVICES-PLAN §7.1). When a logistics event completes in Warehouse — goods received, a shipment dispatched, a customer return processed, a supplier return shipped — Finance must materialize the corresponding **financial document** so the books can later reflect it. This spec defines the **inbound** side of that integration: the five MassTransit consumers that subscribe to Warehouse-owned events and create **draft** Finance invoices.

Five consumers are in scope (the §7.1 rows whose Finance consumer is `Finance.Invoices`):

| Warehouse publishes (`Warehouse.ServiceModel.Events`) | Finance's record | Draft | Invoice `DocumentType` |
|---|---|---|---|
| `GoodsReceiptCompletedEvent` (Purchasing) | `GoodsReceiptCompletedEvent` | **Purchase Invoice** | `PurchaseInvoice` |
| `GoodsReceiptLineAcceptedEvent` (Purchasing), receipt already completed | `GoodsReceiptLineAcceptedEvent` | **Purchase Invoice** for this line | `PurchaseInvoice` |
| `ShipmentDispatchedEvent` (Fulfillment) | `ShipmentCompletedEvent` | **Sale Invoice** | `SaleInvoice` |
| `CustomerReturnReceivedEvent` (Fulfillment) | `CustomerReturnCompletedEvent` | **Credit Note** | `CreditNote` |
| `SupplierReturnCompletedEvent` (Purchasing) | `SupplierReturnShippedEvent` | **Debit Note** | `DebitNote` |

Two governing principles:
1. **Drafts only — never confirm, never post.** A consumer's sole job is to create a `Draft` invoice (SDD-INV-001 §2.3) from the Warehouse event's data, via the SAME `InvoiceService` create path the manual endpoint uses. A human (or a later automated step) reviews, completes, and **confirms** the draft — confirmation/posting is the operator's decision and is owned by SDD-INV-001, not by this integration. This prevents an automatic, unreviewed posting from a logistics event.
2. **Idempotent and replay-safe.** RabbitMQ delivers at-least-once; retries and DLQ recovery can redeliver the same message. Every consumer MUST wrap in `IdempotencyFilter<T>` (Redis `SETNX` keyed by queue and `MessageId`, 7-day TTL — SDD-INFRA-006) AND additionally dedupe on the **Warehouse source-document id** (the goods-receipt / shipment / return id) so that even a *distinct* `MessageId` carrying the *same* source document never creates a second draft. A redelivery MUST be a no-op.

**The inbound event contracts are Warehouse-owned.** Finance does NOT define these event records — Warehouse publishes them. This spec defines the **subset of fields Finance depends on** (the consumption contract) so the implementator knows what to read and what to fail on if absent. The full Warehouse event schema is the Warehouse repo's concern; Finance binds to the JSON shape and tolerates additional fields it does not use (forward-compatible).

**ISA-95 classification.** These consumers integrate Warehouse Level-4 (or Level-3-originated, Level-4-recorded) logistics business transactions into Finance Level-4 Documents (ISA-95 / IEC 62264 Part 1, §5). The consumer performs a Level-4 document-creation operation (a draft invoice) and emits the immutable audit row via the SDD-INV-001 create path. The Warehouse events themselves are immutable domain events Finance only reads. No Level-3 production activity is modelled inside Finance.

**Scope — covered (v1):**
- The five MassTransit consumers (`GoodsReceiptCompletedInvoiceConsumer`, `GoodsReceiptLineAcceptedInvoiceConsumer`, `ShipmentCompletedConsumer`, `CustomerReturnCompletedConsumer`, `SupplierReturnShippedConsumer`) in `Finance.Invoices.API/Consumers/`.
- The consumption contract (fields Finance depends on) for each inbound event.
- The mapping from each event to an SDD-INV-001 draft-create request (document type, direction, counterparty, currency, line items).
- Idempotency: `IdempotencyFilter<T>` on `MessageId` + source-document-id dedupe.
- Failure handling: retryable vs permanent; log-and-acknowledge for permanent business failures (SDD-INFRA-006 §2.3).
- Registration wiring (`UseFinanceIdempotency`, retry/DLQ) per SDD-INFRA-006.

**Scope — excluded (DEFERRED / out of scope):**
- **The two non-Invoices §7.1 events** — explicitly deferred, different services, later phases:
  - `ProductionOrderCompletedEvent` (Production) → `Finance.Journal` (post a COGS entry) — OUT OF SCOPE here; owned by a future Journal-side spec (Plan §9 Phase 3/7).
  - `StockMovementRecordedEvent` (Inventory) → `Finance.Reporting` (inventory valuation snapshot feed) — OUT OF SCOPE here; owned by SDD-RPT-* / a future Reporting consumer (Plan §9 Phase 7).
- **Invoice confirmation/posting** — owned by SDD-INV-001. This spec stops at the draft.
- **Outbound Finance → Warehouse calls** (counterparty/product enrichment, reads) — SDD-INT-WH-002.
- **The Warehouse event publishers / full event schemas** — Warehouse repo.
- **Tax computation** of the draft — performed by the SDD-INV-001 create path via `ICountryStrategy`; this spec only supplies the line net/quantity/price/tax-rate inputs from the event.
- **Saga / multi-step correlation** (e.g. matching a later shipment to an earlier order across events) — a future spec when the first multi-step flow appears (SDD-INFRA-006 out-of-scope note).

## 2. Behavior

> **Consumer contract (SDD-INFRA-006 §2.3).** Consumers live in `Finance.Invoices.API/Consumers/`. Each MUST be registered with `IdempotencyFilter<T>` via `bus.UseFinanceIdempotency()`. Each MUST push the inbound `CorrelationId` onto the NLog scope and log entry/exit with structured templates. A consumer MUST create the draft by calling the SDD-INV-001 `InvoiceService` create method — it MUST NOT construct/persist an `Invoice` directly or duplicate validation/audit logic. `CancellationToken` from the consume context MUST be threaded to the service call.

### 2.1 Common consumer behavior (MUST)
- Each of the five consumers MUST, on receiving its event:
  1. Be short-circuited by `IdempotencyFilter<T>` if the `MessageId` was already processed (Redis `SETNX`, 7-day TTL) — a duplicate `MessageId` MUST be skipped without side effects (SDD-INFRA-006).
  2. Additionally check whether a Finance invoice already exists for the **Warehouse source-document id** (`SourceDocumentId` + `SourceDocumentType`); if one exists, the consumer MUST treat the message as already handled and acknowledge **without** creating a second draft (`[Unit]`-testable dedupe). This guards against a redelivery with a *new* `MessageId` for the *same* source document.
  3. Map the event to an SDD-INV-001 draft-create request (§2.3) and call the `InvoiceService` create method, which creates a `Draft` invoice, computes totals via `ICountryStrategy`, and writes the audit `Create` row (all owned by SDD-INV-001 §2.3).
  4. Persist the `SourceDocumentId` + `SourceDocumentType` on the created invoice so the §2.1.2 dedupe is queryable and so the document is traceable back to its Warehouse origin.
  5. Log success with the created invoice id and the document number, under the inbound `CorrelationId` scope.
- A consumer MUST NOT confirm or post the draft, MUST NOT publish a Finance event of its own (the draft create publishes nothing — SDD-INV-001 §2.3), and MUST NOT write GL.
- The created draft's `CorrelationId` MUST be the inbound event's `CorrelationId` so the document is traceable end-to-end across the mesh (SDD-INFRA-001).

### 2.2 Per-consumer mapping (MUST)
- `GoodsReceiptCompletedInvoiceConsumer` MUST create a `Draft` **Purchase Invoice** (`DocumentType = PurchaseInvoice`, `Direction = AP`), counterparty = the supplier id from the event, lines = the received line items (product id, quantity, unit price). `SourceDocumentType = "GoodsReceipt"`.
- `GoodsReceiptLineAcceptedInvoiceConsumer` MUST create a `Draft` **Purchase Invoice** for one line that was accepted after its receipt was completed (`ReceiptCompleted = true`), counterparty = the supplier. The source document is the line, `SourceDocumentType = "GoodsReceiptLine"`. With `ReceiptCompleted = false` it MUST acknowledge the message without a draft, because the completion of the receipt sends the line again.
- `ShipmentCompletedConsumer` MUST create a `Draft` **Sale Invoice** (`DocumentType = SaleInvoice`, `Direction = AR`), counterparty = the customer id, lines = the shipped line items. `SourceDocumentType = "Shipment"`.
- `CustomerReturnCompletedConsumer` MUST create a `Draft` **Credit Note** (`DocumentType = CreditNote`), counterparty = the customer id, lines = the returned line items. `SourceDocumentType = "CustomerReturn"`. When the event carries the `ShipmentId` of the original order and Finance has the sale invoice of that shipment, the consumer MUST set `CorrectsInvoiceId`. Otherwise the Credit Note stands alone and the operator links it on review.
- `SupplierReturnShippedConsumer` MUST create a `Draft` **Debit Note** (`DocumentType = DebitNote`), counterparty = the supplier id, lines = the returned line items. `SourceDocumentType = "SupplierReturn"`.

### 2.3 Inbound consumption contract (MUST)
- Warehouse owns the messages. Finance's record of a message MUST carry its Warehouse name (`Warehouse.ServiceModel.Events:<type>`, §1) in `[MessageUrn]` and `[EntityName]`, and MUST use Warehouse's field names and types. Fields Finance does not use MUST be ignored.
- Finance reads these fields. `?` marks a field Warehouse may leave out.

  | | Shipment | Goods receipt | Line accepted later | Customer return | Supplier return |
  |---|---|---|---|---|---|
  | Document | `ShipmentId` | `GoodsReceiptId` | `GoodsReceiptLineId` | `CustomerReturnId` | `SupplierReturnId` |
  | Number | `ShipmentNumber` | `GoodsReceiptNumber` | `GoodsReceiptNumber` | `CustomerReturnNumber` | `SupplierReturnNumber` |
  | Date | `DispatchedAtUtc` | `ReceivedAtUtc` | `AcceptedAtUtc` | `ReceivedAtUtc` | `ConfirmedAtUtc` |
  | Counterparty | `CustomerId`? | `SupplierId`? | `SupplierId`? | `CustomerId` | `SupplierId` |
  | Currency | `CurrencyCode`? | - | - | `CurrencyCode`? | - |
  | Other | - | - | `ReceiptCompleted` | `ShipmentId`? | - |

  Each line has `ProductId`, `Quantity`, `UnitPrice`?, `ProductCode`? and `ProductName`?. A line accepted later has them on the message itself. Every message has `CorrelationId`?.
- **Ids.** A Warehouse number MUST always become the same GUID: `0000000k-0000-0000-0000-` followed by the number with 12 digits, where `k` is 1 for a customer, 2 for a supplier and 3 for a document. Customer 42 is `00000001-0000-0000-0000-000000000042`.
- **Date.** Issue date and due date MUST be the day of the event in UTC at 00:00, without the time, also when the event arrives without a time zone. The journal entry takes over this date, and the ledger counts entries up to 00:00 of the last day, so an entry with a time would be missing from the reports of its own day.
- **Currency.** An event without a currency MUST give a draft in the base currency. When the currency has a fixed rate (BGN), the draft MUST be in the base currency, and each unit price MUST be converted at the official rate and rounded to six decimals. Any other currency stays as it is, and the operator adds the rate (SDD-INV-001 §2.3).
- **Price and VAT.** A line without a price MUST get the price 0; the operator fills it in before confirming. Every line MUST get the country's standard tax rate, because Warehouse has none.
- **Text.** A line MUST read `{product code} {product name}, {document number}`, or `Product {product id}, {document number}` when Warehouse sent no code.

### 2.4 Failure handling (MUST — SDD-INFRA-006 §2.3)
- A **permanent business failure** (e.g. the event has zero usable lines, a missing customer or supplier, or a currency the system does not recognize) MUST be logged at error with the inbound `CorrelationId` and the document number, and the message MUST be **acknowledged** (not thrown) so it does NOT poison the queue or loop through the DLQ. The unprocessable event SHOULD be surfaced for operator attention (log + optional dead-letter), NOT retried indefinitely.
- A **retryable infrastructure failure** (DB connection lost, Redis unreachable for the `SETNX`, the `InvoiceService` returns a transient failure) MUST be allowed to throw so MassTransit applies the retry policy (1s → 5s → 15s, then `<queue>_error` DLQ — SDD-INFRA-006 §2.4). On retry, idempotency + source-document dedupe (§2.1) MUST prevent a double draft.
- Idempotency MUST hold across the retry/DLQ boundary: a message reprocessed after a transient failure MUST NOT create a second draft (the `SETNX` claim is only finalized on success, and the source-document dedupe is the backstop).

### 2.5 Cross-cutting obligations (MUST)
- The consumers MUST run under the service's MassTransit configuration registered by `AddFinanceMessageBus<InvoicesDbContext>` with `UseFinanceIdempotency()` (SDD-INFRA-006). They MUST NOT register a bespoke broker connection.
- If a consumer needs to enrich the draft with Warehouse master data (e.g. a counterparty name for display), it MUST go through the SDD-INT-WH-002 Refit client (`CorrelationIdDelegatingHandler` → `ServiceToServiceJwtHandler` → `AddStandardResilienceHandler`) — NEVER a bespoke `HttpClient`. v1 SHOULD store the counterparty id opaquely and defer enrichment to display time (SDD-INV-001 §7), so a Warehouse outage does NOT block draft creation.
- Tracing: the `traceparent` propagated over the bus MUST be honored and the `CorrelationId` stamped onto `Activity.Current` (SDD-OBS-001). Logging MUST use NLog structured templates (no string interpolation).

### 2.6 Edge cases (MUST)
- **Duplicate `MessageId` (retry/DLQ replay).** The `IdempotencyFilter<T>` MUST skip it — no second draft (`[Unit]` via the MassTransit test harness + a faked Redis store).
- **Distinct `MessageId`, same `SourceDocumentId` (re-publish).** The source-document dedupe (§2.1.2) MUST prevent a second draft even though the idempotency key differs.
- **Event with zero usable lines.** Permanent business failure — log + acknowledge; NO draft, NO infinite retry (§2.4).
- **Unknown currency / malformed counterparty.** Permanent business failure — log + acknowledge.
- **Transient DB/Redis failure mid-consume.** MUST throw → MassTransit retries; on success exactly one draft exists (idempotency holds across the retry).
- **`CustomerReturnCompletedEvent` whose originating sale has no matching Finance invoice.** The Credit Note MUST still be created (standalone); the operator links it on review — the consumer MUST NOT fail because the source invoice is absent.
- **A line accepted while its receipt is open.** `ReceiptCompleted` is false: acknowledge without a draft (§2.2). The line is in the draft of the receipt.
- **A `ProductionOrderCompletedEvent` or `StockMovementRecordedEvent` arriving at this service.** OUT OF SCOPE — `Finance.Invoices.API` MUST NOT subscribe to them (they belong to Journal / Reporting). No consumer for them exists here.

## 3. Validation Rules

`Finance.Invoices.API` does not own the inbound event schema (Warehouse does), so there is no FluentValidation request surface for the bus messages. Validation is the consumer's contract check on the fields it depends on (§2.3), enforced in code and asserted by tests, plus the SDD-INV-001 create-path validation that runs when the draft is created.

### 3.1 Consumer contract checks (asserted in code + tests)

| Checked | Rule | On violation |
|---|---|---|
| Document id | > 0 | Permanent failure; log + acknowledge |
| Customer or supplier | Present, > 0 | Permanent failure; log + acknowledge |
| Currency | Three characters when given | Permanent failure; log + acknowledge |
| Lines | At least one with quantity > 0 and a price that is ≥ 0 or missing | Permanent failure; log + acknowledge. An unusable line next to a usable one is left out |
| A field without `?` in §2.3 | Present | The message cannot be read: retry, then `<queue>_error` |

### 3.2 Delegated validation (SDD-INV-001)

When the consumer calls the `InvoiceService` create path, the SDD-INV-001 §3 validation runs (totals reconciliation, tax-rate validity, currency, dates). A failure there is returned as a `Result.Failure(...)` to the consumer, which MUST treat a business failure as a permanent failure (§2.4) — log + acknowledge — and a transient failure as retryable (throw).

### 3.3 State-based

The consumers are stateless message handlers; the only state rule is the idempotency/dedupe (§2.1). The created invoice's state rules are owned by SDD-INV-001.

## 4. Error Rules

The inbound consumers do NOT produce HTTP responses — they are bus message handlers, so there is no ProblemDetails surface for the consume path. Failures are handled per §2.4 (permanent → log + acknowledge; transient → throw → retry/DLQ). This spec therefore introduces **no new error codes**.

- Business failures surfaced by the delegated SDD-INV-001 create path use that spec's `InvoiceErrorCodes` (e.g. `INVOICE_LINES_REQUIRED`, `INVALID_INVOICE_CURRENCY`) — the consumer LOGS the returned code and acknowledges; it does NOT map it to an HTTP status (there is no HTTP caller).
- Idempotency-skip is NOT an error — it is the designed no-op outcome (logged at debug/info).
- The retry/DLQ behavior and the `<queue>_error` dead-letter are owned by SDD-INFRA-006 §2.4.

(For completeness: when SDD-INT-WH-002 enrichment is invoked and Warehouse is unreachable, that is a transient infrastructure failure handled by the Refit client's resilience handler; v1 avoids it by deferring enrichment, so it does not block draft creation.)

## 5. Versioning Notes

The inbound contract is versioned together with the shared Warehouse event contracts. Finance pins to a compatible contract version and tolerates additive Warehouse fields (forward-compatible consumption — §2.3).

- **v1 — Initial specification (Batch 16).** Four idempotent consumers (`GoodsReceiptCompleted` → Purchase Invoice, `ShipmentCompleted` → Sale Invoice, `CustomerReturnCompleted` → Credit Note, `SupplierReturnShipped` → Debit Note) creating `Draft` invoices via the SDD-INV-001 create path; `IdempotencyFilter<T>` (`MessageId`) + source-document-id dedupe; permanent-vs-retryable failure handling; counterparty stored opaquely (enrichment deferred). `ProductionOrderCompletedEvent` → Journal and `StockMovementRecordedEvent` → Reporting are explicitly OUT OF SCOPE / deferred to later phases.
- **v1, CHG-FIX-009 (2026-12-30), non-breaking.** The goods receipt consumer has a queue of its own, `GoodsReceiptCompletedInvoice`. Before, it shared `GoodsReceiptCompleted` with Warehouse Inventory (SDD-INFRA-006 §2.3).
- **CHG-FIX-012 (2026-12-31), non-breaking.** Finance's records carry Warehouse's names and fields, so its events arrive; before, none ever did. New: a consumer for goods accepted later, fixed GUIDs for Warehouse numbers, BGN prices converted to EUR, and price 0 and standard VAT where Warehouse sends nothing (§2.2, §2.3).
- **Adding a new inbound consumer** (e.g. the deferred Journal/Reporting consumers, or a new Warehouse event) is additive — a new consumer class + registration; it does NOT change the existing consumers' contracts.
- **A breaking change to a Warehouse event field Finance depends on** (a removed/renamed required field in §2.3) is breaking and requires a coordinated contract version bump + a `CHG-ENH-*`; additive Warehouse fields are non-breaking (ignored).
- **Auto-confirm/auto-post** of the created draft (skipping manual review) would be a behavior change and requires a `CHG-FEAT-*` — v1 deliberately stops at the draft.

## 6. Test Plan

> Environment: the bus + Redis + SQL are not available offline — consumer behavior is `[Unit]`-tested via MassTransit's in-memory test harness, a faked Redis idempotency store, SQLite in-memory for the invoice persistence, and a faked/real `InvoiceService` create path. Real RabbitMQ/Redis/SQL end-to-end consume tests carry `[Category("Integration")]` and are excluded from the default run. All business tests MUST reference `[Category("SDD-INT-WH-001")]`.

### 6.1 Consumer mapping (Unit — MassTransit test harness + SQLite)

| Test name | Kind |
|---|---|
| `GoodsReceiptCompleted_CreatesDraftPurchaseInvoice_WithSupplierAndLines` | [Unit] |
| `ShipmentCompleted_CreatesDraftSaleInvoice_WithCustomerAndLines` | [Unit] |
| `CustomerReturnCompleted_CreatesDraftCreditNote_WithCustomerAndLines` | [Unit] |
| `SupplierReturnShipped_CreatesDraftDebitNote_WithSupplierAndLines` | [Unit] |
| `Consumer_CreatesDraftViaInvoiceServiceCreatePath_NotDirectPersistence` | [Unit] |
| `Consumer_StampsInboundCorrelationId_OnCreatedDraft` | [Unit] |
| `Consumer_PersistsSourceDocumentIdAndType_ForTraceabilityAndDedupe` | [Unit] |
| `Consumer_DoesNotConfirmOrPost_LeavesInvoiceInDraft` | [Unit] |
| `CustomerReturnCompleted_NoMatchingSourceInvoice_CreatesStandaloneCreditNote` | [Unit] |
| `CustomerReturnCompleted_MatchingShipmentInvoice_LinksCreditNote` | [Unit] |
| `GoodsReceiptLineAccepted_CreatesDraftOnlyAfterCompletion` | [Unit] |
| `WarehouseEvent_PublishedByWarehouse_CreatesItsDraft` | [Unit] — one case per Warehouse message |
| `CreateDraftAsync_LevOrder_CreatesEuroDraftWithOfficialRate` | [Unit] |
| `CreateDraftAsync_ReturnWithoutOrder_CreatesEuroDraftWithPriceZero` | [Unit] |
| `CreateDraftAsync_LineText_NamesProductAndDocument` | [Unit] |

### 6.2 Idempotency & dedupe (Unit)

| Test name | Kind |
|---|---|
| `Consumer_DuplicateMessageId_IsSkipped_ByIdempotencyFilter` | [Unit] |
| `Consumer_DistinctMessageIdSameSourceDocument_DoesNotCreateSecondDraft` | [Unit] |
| `Consumer_TransientFailureThenRetry_CreatesExactlyOneDraft` | [Unit] |
| `Consumer_LinesAcceptedLater_GetOneDraftEach` | [Unit] |

### 6.3 Failure handling & contract checks (Unit)

| Test name | Kind |
|---|---|
| `Consumer_EventWithZeroLines_LogsAndAcknowledges_NoDraft` | [Unit] |
| `Consumer_MalformedCounterparty_LogsAndAcknowledges_NoDraft` | [Unit] |
| `Consumer_UnknownCurrency_LogsAndAcknowledges_NoDraft` | [Unit] |
| `Consumer_TransientInfrastructureFailure_Throws_ForRetry` | [Unit] |
| `Consumer_BusinessFailureFromCreatePath_AcknowledgesNotThrows` | [Unit] |
| `Consumer_ToleratesUnknownWarehouseFields_DoesNotFail` | [Unit] |

### 6.4 Wiring & end-to-end (Integration — `[Category("Integration")]`, excluded from the fast offline run)

> Run against the shared Testcontainers harness (`src/Tests/Finance.IntegrationTesting` — real SQL Server + Redis + RabbitMQ).

| Test name | Kind |
|---|---|
| `GoodsReceiptCompleted_PublishedToBroker_CreatesExactlyOneDraftPurchaseInvoice` | [Integration] |
| `Consumer_Replay_AfterDlqRecovery_DoesNotDoubleCreate` | [Integration] |
| `Consumers_RegisteredWithIdempotencyFilter_AndRetryPolicy` | [Integration] |
| `OutOfScopeEvents_NotSubscribed_ByInvoicesService` (no consumer for `ProductionOrderCompletedEvent`/`StockMovementRecordedEvent`) | [Integration] |

## 7. Resolved Decisions & Open Items

### Resolved
- **Five Invoices-bound consumers only.** `GoodsReceiptCompleted`/`GoodsReceiptLineAccepted`/`ShipmentCompleted`/`CustomerReturnCompleted`/`SupplierReturnShipped` → draft Purchase Invoice / Purchase Invoice / Sale Invoice / Credit Note / Debit Note. `ProductionOrderCompletedEvent` (→ Journal) and `StockMovementRecordedEvent` (→ Reporting) are explicitly OUT OF SCOPE / deferred to later phases and other services.
- **Drafts only.** Consumers create `Draft` invoices via the SDD-INV-001 `InvoiceService` create path; they never confirm or post. Confirmation is the operator's reviewed decision (SDD-INV-001).
- **Idempotency twofold.** `IdempotencyFilter<T>` on `MessageId` (SDD-INFRA-006) PLUS source-document-id dedupe — a redelivery with a new `MessageId` for the same source document still creates only one draft.
- **Failure policy.** Permanent business failure → log + acknowledge (no queue poisoning); transient infrastructure failure → throw → MassTransit retry/DLQ. Idempotency holds across the boundary.
- **Counterparty opaque in v1.** `CounterpartyId` stored as a GUID built from the Warehouse number (§2.3) (no FK, no blocking enrichment); display-time enrichment via SDD-INT-WH-002 is deferred so a Warehouse outage never blocks draft creation.
- **No new error codes / no HTTP surface.** The consumers are bus handlers; business failures reuse SDD-INV-001's `InvoiceErrorCodes` for logging only.
- **Warehouse's names and fields (CHG-FIX-012).** Finance binds to them by attribute, without a shared assembly (§2.3). A credit note finds its sale invoice by shipment (§2.2).

### Open / deferred (for the Phase-2 implementator)
- **Source-document dedupe storage.** Whether the `(SourceDocumentType, SourceDocumentId)` dedupe is a unique index on `invoices` or a separate inbox-projection table — implementator decides; a unique filtered index on the invoice columns is the simplest and is recommended.
- **Default tax rate when the event omits one.** Whether to default to `ICountryStrategy`'s standard rate or to leave the draft for operator completion — recommend defaulting to the standard rate and flagging the draft for review.
- **Archival.** Whether the inbound Warehouse events are also archived to the EventLog (SDD-EVTLOG-001) in addition to creating the draft — recommend yes for auditability; confirm with SDD-EVTLOG-001.
