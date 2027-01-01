# CHG-FIX-012 — Warehouse events create no draft invoices

> Created: 2026-12-31
> Author: Radoslav Gurev
> Status: Implemented
> Related specs: SDD-INT-WH-001 (§2.2, §2.3), SDD-INV-001 (§2.8), SDD-UI-FIN-001 (§3.1)
> Originating ticket: CHG-FIX-009 §3

---

## 1. Summary

No shipment, goods receipt or return completed in Warehouse created its draft invoice. Finance listened for message names and fields that Warehouse never sends. It now uses the names and fields of Warehouse, and Warehouse sends customer or supplier, price, currency and product as well.

## 2. Motivation

MassTransit matches messages by namespace and type name. Warehouse publishes `Warehouse.ServiceModel.Events:*`, Finance listened for `Finance.ServiceModel.Integration.Warehouse.Events:*`. Equal names would not have been enough: Finance required GUID ids, a currency and prices, and Warehouse sent whole-number ids and neither currency nor price. Neither side logged anything.

On 2026-12-31 none of the 39 invoices came from Warehouse, although 34 shipments and 36 goods receipts were completed.

## 3. Scope

### In scope
- All five Warehouse messages that lead to a draft, including goods accepted after their receipt was completed.
- The new optional fields in Warehouse (SDD-FULF-001 v1.6 and SDD-PURCH-001 v1.2 in the Warehouse repo).
- More decimals for unit prices and quantities, because a price converted from BGN needs them.

### Out of scope (explicit)
- Drafts for documents completed before the new Invoices starts for the first time.
- Safe sending of events in Warehouse, and a posting rule for debit notes. Both are separate tasks.

## 4. Proposed Behavior

1. A shipment, goods receipt, customer return or supplier return completed in Warehouse MUST create one draft in Finance.
2. Finance's record of a Warehouse message MUST carry Warehouse's type name in `[MessageUrn]` and `[EntityName]`, and MUST use Warehouse's field names and types.
3. A goods receipt line accepted after its receipt was completed MUST get a draft of its own. A line accepted while the receipt is open belongs to the draft of the receipt.
4. A Warehouse number MUST always become the same GUID. A customer and a supplier with the same number MUST get different ones.
5. Prices in BGN MUST be divided by 1.95583 and rounded to six decimals, and the draft MUST be in EUR. An event without a currency MUST give a draft in EUR.
6. A line without a price MUST get the price 0. Every line MUST get the standard VAT rate.
7. The text of a line MUST hold product code, product name and the number of the Warehouse document.
8. Finance MUST store unit prices with six decimals and quantities with four. More decimals MUST be refused with `INVALID_INVOICE_LINE`. Totals keep two.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-INT-WH-001 | §1, §2.2, §2.3, §2.4, §2.6, §3.1, §5, §6, §7 | Names and fields of Warehouse; the fifth consumer; ids, date, currency, price and text |
| SDD-INV-001 | §2.3, §2.8, §3.1, §4, §5, §6, §7 | Decimals of quantity and unit price |
| SDD-UI-FIN-001 | §3.1, §4, §5, §6, §7 | The same limits in the form |

`CLAUDE.md` §0.1 and §0.3 still name two decimals for amounts; for unit prices and quantities SDD-INV-001 §2.8 is the exact rule.

## 6. Database Changes

Migration `20270101011638_WidenInvoiceLinePrecision` in `finance_invoices` changes two columns of the invoice lines: `Quantity` to `DECIMAL(18,4)` and `UnitPrice` to `DECIMAL(18,6)`. It runs when Invoices starts. No backfill: there are 43 lines, with a quantity up to 2.5 and a price up to 300. Going back cuts the extra decimals.

## 7. API Changes

No new endpoint and no new error code. `POST` and `PUT /api/v1/invoices` now refuse extra decimals; before, they were rounded silently.

## 8. Event Contract Changes

Finance publishes nothing new. The queue `GoodsReceiptLineAcceptedInvoice` is new.

| Completed in Warehouse | Warehouse publishes | Finance type | Draft | `SourceDocumentType` |
|---|---|---|---|---|
| Shipment | `ShipmentDispatchedEvent` | `ShipmentCompletedEvent` | Sale Invoice | `Shipment` |
| Goods receipt | `GoodsReceiptCompletedEvent` | `GoodsReceiptCompletedEvent` | Purchase Invoice | `GoodsReceipt` |
| Line accepted later | `GoodsReceiptLineAcceptedEvent` | `GoodsReceiptLineAcceptedEvent` (new) | Purchase Invoice | `GoodsReceiptLine` (new) |
| Customer return | `CustomerReturnReceivedEvent` | `CustomerReturnCompletedEvent` | Credit Note | `CustomerReturn` |
| Supplier return | `SupplierReturnCompletedEvent` | `SupplierReturnShippedEvent` | Debit Note | `SupplierReturn` |

## 9. Frontend Impact

The invoice form shows two new messages, in English and Bulgarian: `invoices.validation.quantityScale` and `invoices.validation.unitPriceScale`.

## 10. Testing

- `WarehouseEvent_PublishedByWarehouse_CreatesItsDraft` — [Unit]
- `CreateDraftAsync_LevOrder_CreatesEuroDraftWithOfficialRate` — [Unit]
- `CreateDraftAsync_ReturnWithoutOrder_CreatesEuroDraftWithPriceZero` — [Unit]
- `CreateDraftAsync_LineText_NamesProductAndDocument` — [Unit]
- `CustomerReturnCompleted_MatchingShipmentInvoice_LinksCreditNote` — [Unit]
- `GoodsReceiptLineAccepted_CreatesDraftOnlyAfterCompletion` — [Unit]
- `Consumer_LinesAcceptedLater_GetOneDraftEach` — [Unit]
- `Validate_LineDecimals_LimitedToTheColumns` — [Unit]
- `InvoiceForm_LineDecimals_AreLimited` — [Unit], frontend
- In Warehouse: `ReceiveAsync_ReturnWithOrder_PublishesPriceCurrencyAndShipment` and `InspectAsync_AcceptedLine_PublishesOnlyAfterCompletion` — [Unit]

## 11. Rollout

1. **Start** the new Purchasing and Fulfillment first, then the new Invoices. A shipment or goods receipt sent by an older Warehouse names no customer or supplier: Invoices logs an error and drops it.
2. **From its first start on,** events wait in the queues even while Finance is off. Documents completed before that get no draft.
3. **Check** with `docker exec platform-rabbitmq rabbitmqctl list_queues name consumers messages` that `GoodsReceiptLineAcceptedInvoice` has a consumer, then complete a goods receipt in Warehouse and open its draft.
4. **Nothing to remove.** The exchanges `Finance.ServiceModel.Integration.Warehouse.Events:*` have no sender and do no harm, nor does the binding of CHG-FIX-009 §11 step 3.

## 12. Risks

- A lost event means a missing draft until Warehouse sends safely (separate task).
- A draft with price 0 can be confirmed (CHG-FIX-010 §3).
- Debit notes cannot be posted yet (separate task).

## 13. Open Questions

None.
