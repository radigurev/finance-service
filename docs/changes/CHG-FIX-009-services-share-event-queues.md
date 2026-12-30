# CHG-FIX-009 — Services share event queues

> Created: 2026-12-30
> Author: CHG-FIX-008 follow-up
> Status: Implemented
> Related specs: SDD-INFRA-006 (§2.3, §2.5), SDD-PAY-002 (§2.3), SDD-INT-WH-001 (§2.2, §7)
> Originating ticket: CHG-FIX-008 §12

---

## 1. Summary

Three event queues were read by two services each, so every event on them reached only one of the two. The three Finance consumers that shared a class name with another service now have names, and so queues, of their own. The duplicate filter counts per queue, because otherwise it would drop the copy of the second service without an error.

## 2. Motivation

MassTransit names a queue after the consumer class, and RabbitMQ gives each message in a queue to one reader.

| Queue | Read by | Missing when the other one got the event |
|---|---|---|
| `InvoiceConfirmedEvent` | Journal, Payments | the journal entry, or the open item |
| `InvoicePostedEvent` | Invoices, Payments | the status `Posted` on the invoice, or on the open item |
| `GoodsReceiptCompleted` | Finance Invoices, Warehouse Inventory | the stock of the receipt, because Finance cannot read the message (not seen yet) |

None of the five invoices confirmed on 2026-12-27 reached both Journal and Payments: two have an entry and no open item, two have an open item and no entry, and one has neither.

The filter kept one Redis key per `MessageId` for all Finance services, and every copy of an event has the same `MessageId`.

## 3. Scope

### In scope
- A queue of its own for each of the three consumers, and a duplicate check per queue.
- Steps for the operator to check the queues and to remove what nobody reads (§11).

### Out of scope (explicit)
- Events that reached only one service before this fix stay missing in the other.
- The four Warehouse events. Finance receives none of them, with or without a queue of its own, because MassTransit matches messages by namespace and type name:

  | Finance listens for, in `Finance.ServiceModel.Integration.Warehouse.Events` | Warehouse publishes, in `Warehouse.ServiceModel.Events` |
  |---|---|
  | `GoodsReceiptCompletedEvent` | `GoodsReceiptCompletedEvent` |
  | `ShipmentCompletedEvent` | `ShipmentDispatchedEvent` |
  | `CustomerReturnCompletedEvent` | `CustomerReturnReceivedEvent` |
  | `SupplierReturnShippedEvent` | `SupplierReturnCompletedEvent` |

  Equal names would not be enough: Finance needs GUID ids, a currency and unit prices, and Warehouse sends whole-number ids and neither currency nor price. Connecting them is a change of its own.

## 4. Proposed Behavior

1. Every service that subscribes to an event MUST get its own copy of it.
2. A message MUST count as a duplicate only when the same queue already processed it.
3. Consumer class names MUST be unique across all services on the broker, Warehouse included.

## 5. Affected Specs

| Spec ID | Section | Change |
|---|---|---|
| SDD-INFRA-006 | §1, §2.3, §2.5, §5, §6 | Rules for class names and for the duplicate key |
| SDD-PAY-002 | §2.3, §5 | New names of two consumers |
| SDD-INT-WH-001 | §1, §2.2, §5, §7 | New name of one consumer; the known gap from §3 |
| SDD-INV-001, SDD-PAY-001, SDD-EVTLOG-001 | §2.15; §2.14; §1, §2.3 | Wording of the duplicate key |
| CHG-FIX-008 | §11, §12 | Payments no longer has to be stopped for a replay |

`CLAUDE.md` §0.3 A still says "keyed by `MessageId`"; SDD-INFRA-006 §2.5 is the exact rule.

## 6. Database Changes

None.

## 7. API Changes

None.

## 8. Event Contract Changes

No event changes. Three queues are new:

| Service | Consumer before | Consumer now | Queue now |
|---|---|---|---|
| Payments | `InvoiceConfirmedEventConsumer` | `InvoiceConfirmedOpenItemConsumer` | `InvoiceConfirmedOpenItem` |
| Payments | `InvoicePostedEventConsumer` | `InvoicePostedOpenItemConsumer` | `InvoicePostedOpenItem` |
| Invoices | `GoodsReceiptCompletedConsumer` | `GoodsReceiptCompletedInvoiceConsumer` | `GoodsReceiptCompletedInvoice` |

Journal, Invoices and Warehouse Inventory keep the old queues. The duplicate key changes from `finance:processed:{MessageId}` to `finance:processed:{queue}:{MessageId}`.

## 9. Frontend Impact

None.

## 10. Testing

- `ConsumerClassNames_AcrossFinanceServices_AreUnique` — [Unit]
- `ConsumerClassNames_AcrossFinanceServices_AreNotUsedByWarehouse` — [Unit]
- `Send_SameMessageOnAnotherQueue_IsForwardedAgain` — [Unit]

## 11. Rollout

In every environment, in this order. Only the operator changes anything on the broker.

1. **Deploy** Journal, Invoices, Payments and EventLog together, and confirm no invoice until Payments and Invoices have started. Their new queues exist only from that first start on, and an event sent earlier never reaches them.
2. **Check** with `docker exec platform-rabbitmq rabbitmqctl list_queues name consumers messages`. Each of these queues has one consumer per running copy of its service: `InvoiceConfirmedEvent`, `InvoiceConfirmedOpenItem`, `InvoicePostedEvent`, `InvoicePostedOpenItem`, `GoodsReceiptCompletedInvoice` and, while Warehouse runs, `GoodsReceiptCompleted`. One too many means that an old version still runs.
3. **Remove one binding.** This change leaves no queue without a reader, but the old version of Invoices left a link behind. On the RabbitMQ management page (port 15672) open the exchange `Finance.ServiceModel.Integration.Warehouse.Events:GoodsReceiptCompletedEvent` and unbind `GoodsReceiptCompleted`. The binding to `GoodsReceiptCompletedInvoice` stays. Nothing publishes to this exchange today; once something does, Warehouse would get messages it cannot read.
4. **Look for older leftovers.** Queues in use on 2026-12-30:

   | Service | Queues |
   |---|---|
   | Finance Journal | `InvoiceConfirmedEvent`, `PaymentConfirmedEvent`, `PaymentReversedEvent` |
   | Finance Invoices | `InvoicePostedEvent`, `GoodsReceiptCompletedInvoice`, `ShipmentCompleted`, `CustomerReturnCompleted`, `SupplierReturnShipped`, `PaymentAllocatedEvent`, `PaymentDeallocatedEvent` |
   | Finance Payments | `InvoiceConfirmedOpenItem`, `InvoicePostedOpenItem`, `InvoiceCancelledEvent`, `InvoiceReversedEvent`, `PaymentPostedEvent` |
   | Finance EventLog | `AccountCreatedEvent`, `AccountUpdatedEvent`, `AccountDeactivatedEvent`, `CurrencyCreatedEvent`, `CurrencyUpdatedEvent`, `CurrencyDeactivatedEvent` |
   | Warehouse Inventory | `GoodsReceiptCompleted`, `GoodsReceiptLineAccepted`, `MaterialConsumedEvent`, `ProductionOutputEvent`, `InventoryStockEvents` |
   | Warehouse Quality | `GoodsReceiptCompletedEvent`, `ProductionOutputInspection` |
   | Warehouse EventLog | `AuthAuditLoggedEvent`, `CustomerEventOccurredEvent`, `FulfillmentEventOccurredEvent`, `InventoryEventOccurredEvent`, `ProductionEventOccurredEvent`, `PurchaseEventOccurredEvent`, `QualityEventOccurredEvent` |

   A queue is a leftover only if its name, without the ending `_error` or `_skipped`, is not in this table. 0 consumers does not prove it: a stopped service shows 0, and nothing ever reads an `_error` queue. Look at the messages of a leftover first. Then delete the queue, and the exchange with the same name, on the management page.
5. **Repair invoices that are still `Confirmed` although their entry is `Posted`.** Their message is in `InvoicePostedEvent_error`. Replay it into `InvoicePostedEvent`: only Invoices reads that queue now, and it sets the invoice to `Posted`. Payments does not have to be stopped. The open item stays missing (§3).

## 12. Risks

- Every posted credit note now leaves one message in `InvoicePostedOpenItem_error`, because Payments keeps no open item for it. This is expected and loses no data (SDD-PAY-002 §2.3). Before, it happened only when Payments got the event.
- For an invoice or a debit note, a message in `InvoicePostedOpenItem_error` means that its open item is missing in Payments. An invoice confirmed before this fix leaves one when its message is replayed from `InvoiceConfirmedEvent_error` (CHG-FIX-008 §11 step 4), because its confirmation reached only Journal (§3).
- `ConsumerClassNameTests` holds a copy of the Warehouse class names. A consumer added in Warehouse later is covered by the rule in Warehouse, not by this test.

## 13. Open Questions

None.
