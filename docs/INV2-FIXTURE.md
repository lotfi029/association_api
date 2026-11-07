# INV2 old-document fixture (S0, owner amendments A1/A2)

Built through the OLD API on the cloud dev database (`ams_modular`, localhost:5544) on 2026-11-06, after
`cloud-setup.sh`, `cloud-seed-users.sh`, `cloud-kproof-data.sh` and before any code change. Synthetic KPROOF data only.
Script: `scripts/inv2/fixture.mjs` (uses `scripts/kproof/proofs/lib.mjs` `fixture()` + the lending pledge helper).
Run: `. $HOME/.inv2-env && AMS_KPROOF_CONFIRM=ams_modular node scripts/inv2/fixture.mjs`.

It ran twice: the first run stopped at the transfer step (a wrong column name in the script), the second (tag
`MW5J47EG`) completed. The first run's documents (receipts, a lendable receipt + lending, distributions, returns) stay
as extra fixture data (BR-007: nothing deleted). The ids of the complete run are in
`/home/user/backups/fixture-run2.log` (outside the repo).

## Coverage (run `MW5J47EG`; A2 checklist)

| A2 item | Document(s) | Result |
|---|---|---|
| Receipts Draft / Confirmed / Cancelled | `draft` (2 lines, one tracked), several Confirmed, `cancelled` (Confirmed → Cancelled), `cancelledDraft` (Draft → Cancelled, FIX-4 M1) | ✔ |
| Vendor receipt on a PO, PO ClosedShort | PO 10 units, receipt `onPo` 6 units, close-short → PO status 6 (ClosedShort) | ✔ |
| Lendable receipt with units (one lent) | `lendable` (3 serials) → 3 units; one handed over on a Fixed lending | ✔ |
| Two lines on one batch | `twoLinesOneBatch`: tracked 30 + 20 on batch `INV2-B1-…` | ✔ |
| Untracked line without value | `twoLinesOneBatch` line 3 (untracked, `unitValue` null) | ✔ |
| Distribution Draft | `draft` | ✔ |
| Confirmed with proof | `withProof` (PNG proof file) | ✔ |
| FEFO split across 2 batches | `fefoSplit`: 55 of the tracked product (B1 holds 50) → 2 item rows | ✔ |
| Batch override | `override`: 4 from batch B2 explicitly | ✔ |
| DS source = Supplier | `sourceSupplier` (donor) | ✔ |
| Distribution Cancelled | `cancelled` | ✔ |
| Return FromBeneficiary linked | `fromFamilyLinked` (source = `fefoSplit`) | ✔ |
| Return ToSupplier | `toSupplier` | ✔ |
| Return Cancelled | `cancelled` (ToSupplier, Confirmed → Cancelled) | ✔ |
| Transfer Draft / Dispatched / Received full | `draft`, `dispatched`, `receivedFull` | ✔ |
| Transfer Received short (+ TransitLoss adjustment) | `receivedShort` 5 → 3 received; TransitLoss adjustment created (Confirmed) | ✔ |
| Transfer Cancelled after dispatch | `cancelledAfterDispatch` | ✔ |
| Adjustment Draft | `draft` | ✔ |
| Adjustment Confirmed tracked | `trackedConfirmed` (Damaged, batch C1, −1) | ✔ |
| Adjustment Confirmed untracked + and − | `untrackedPlus` (+3), `untrackedMinus` (−4) | ✔ |
| Adjustment Other with text | `otherWithText` (warehouse 2) | ✔ |
| Kitchen issue on a request (Confirmed) + Draft | `confirmed` (request, delivery received by the kitchen), `draft` | ✔ |
| Kitchen return receipt Pending + Received short | `pending`, `receivedShort` (first line 1 short, reason given) | ✔ |
| Merged family with a distribution | family 2 with a Confirmed distribution `merged`, then merged into family 1 (204) | ✔ |

## Counts after both runs (baseline `/home/user/backups/inv2-baseline-S0.txt`)

Status codes: receipts/distributions/returns/adjustments/kitchen issues 1 Draft · 2 Confirmed · 3 Cancelled;
transfers 1 Draft · 2 Dispatched · 3 Received · 4 Cancelled; kitchen return receipts 1 Pending · 2 Received;
return direction 1 FromBeneficiary · 2 ToSupplier.

| Table | Per status | Items |
|---|---|---|
| StockReceipts | Draft 2, Confirmed 13, Cancelled 4 | StockReceiptItems 28 |
| Distributions | Draft 2, Confirmed 10, Cancelled 2 | DistributionItems 16; DistributionProofFiles 2 |
| StockReturns | FromBeneficiary·Confirmed 2, ToSupplier·Confirmed 2, ToSupplier·Cancelled 2 | StockReturnItems 6 |
| StockTransfers | Draft 2, Dispatched 3, Received 3, Cancelled 1 | StockTransferItems 9 |
| StockAdjustments | Draft 1, Confirmed 5 (incl. 1 TransitLoss) | StockAdjustmentItems 6 |
| KitchenIssues | Draft 1, Confirmed 1 | KitchenIssueItems 3 |
| KitchenReturnReceipts | Pending 1, Received 1 | KitchenReturnReceiptItems 3 |

Ledger rows per `SourceDocumentType`: StockReceipt 24, Distribution 16, StockReturn 8, StockTransfer 11,
StockAdjustment 4, KitchenIssue 2, KitchenReturnReceipt 2, Lending 2 (69 rows). Stock: 24 rows, total 212.000.
Products batch-tracked 8 of 14 (the S1 count to keep — owner S4).
