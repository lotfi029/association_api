-- KITCHEN-API-FIX-6 (N1, W4/W5): synthetic data for the FIX2Costing backfill - SCRATCH DATABASES ONLY.
--
-- Run on a scratch database migrated up to (not including) 20260928072234_FIX2Costing, then apply the kitchen
-- idempotent script. It refuses to run anywhere except a database named ams_modular_fix6*. FK triggers are skipped
-- (session_replication_role = replica, needs a superuser): the backfill only joins PurchaseOrderLines,
-- ProductionOrders.PurchaseOrderId and ProductionOrderLines.ActualQty, so no kitchen, meal, product or warehouse rows
-- are needed. Fixed GUIDs, so the result query below is repeatable.
--
-- (a) the review's case: a PO line of 1 unit shared by 7 orders; 6 need 1 each, the last (highest Number) needs 0.
--     Old SQL: 6 × 0.167 = 1.002, last = -0.002 (dropped), the check RAISEs. New SQL: 0.165, 0.167 × 5, 0 = 1.000.
-- (b) the last order needs everything: 2 orders need 0, the last needs 1 → last 1, others 0.
-- (c) a PO line whose PO has no orders → no share rows, and the check skips it.

DO $$ BEGIN
  IF current_database() !~ '^ams_modular_fix6' THEN
    RAISE EXCEPTION 'fix6_n1_case.sql is for scratch databases only (ams_modular_fix6*), not %', current_database();
  END IF;
END $$;

BEGIN;
SET LOCAL session_replication_role = replica;

-- purchase orders (Status 2 = Sent, Source 2 = kitchen)
INSERT INTO inv."PurchaseOrders" ("Id", "Number", "WarehouseId", "Status", "Source", "IsActive", "CreatedAtUtc") VALUES
  ('f6000000-0000-0000-0000-00000000a001', 'KPF6-PO-A', 'f6000000-0000-0000-0000-0000000000f1', 2, 2, true, now()),
  ('f6000000-0000-0000-0000-00000000b001', 'KPF6-PO-B', 'f6000000-0000-0000-0000-0000000000f1', 2, 2, true, now()),
  ('f6000000-0000-0000-0000-00000000c001', 'KPF6-PO-C', 'f6000000-0000-0000-0000-0000000000f1', 2, 2, true, now());

INSERT INTO inv."PurchaseOrderLines" ("Id", "PurchaseOrderId", "ProductId", "Quantity", "ReceivedQuantity", "IsActive", "CreatedAtUtc") VALUES
  ('f6000000-0000-0000-0000-00000000a002', 'f6000000-0000-0000-0000-00000000a001', 'f6000000-0000-0000-0000-00000000a0a0', 1, 0, true, now()),
  ('f6000000-0000-0000-0000-00000000b002', 'f6000000-0000-0000-0000-00000000b001', 'f6000000-0000-0000-0000-00000000b0b0', 1, 0, true, now()),
  ('f6000000-0000-0000-0000-00000000c002', 'f6000000-0000-0000-0000-00000000c001', 'f6000000-0000-0000-0000-00000000c0c0', 5, 0, true, now());

-- production orders on PO A (7) and PO B (3); Status 5 = AwaitingPurchase
INSERT INTO kit."ProductionOrders" ("Id", "Number", "KitchenId", "MealId", "Servings", "Status", "TotalCost", "ValuedQty", "UnvaluedQty", "IsActive", "CreatedAtUtc", "PurchaseOrderId")
SELECT ('f6000000-0000-0000-0000-0000000a0' || lpad(i::text, 3, '0'))::uuid, 'KPF6-A-' || i,
       'f6000000-0000-0000-0000-0000000000e1', 'f6000000-0000-0000-0000-0000000000e2', 10, 5, 0, 0, 0, true, now(),
       'f6000000-0000-0000-0000-00000000a001'
FROM generate_series(1, 7) i;
INSERT INTO kit."ProductionOrders" ("Id", "Number", "KitchenId", "MealId", "Servings", "Status", "TotalCost", "ValuedQty", "UnvaluedQty", "IsActive", "CreatedAtUtc", "PurchaseOrderId")
SELECT ('f6000000-0000-0000-0000-0000000b0' || lpad(i::text, 3, '0'))::uuid, 'KPF6-B-' || i,
       'f6000000-0000-0000-0000-0000000000e1', 'f6000000-0000-0000-0000-0000000000e2', 10, 5, 0, 0, 0, true, now(),
       'f6000000-0000-0000-0000-00000000b001'
FROM generate_series(1, 3) i;

-- the needs (order lines of the PO line's product): (a) 1,1,1,1,1,1,0; (b) 0,0,1
INSERT INTO kit."ProductionOrderLines" ("Id", "OrderId", "ProductId", "PlannedQty", "ActualQty", "IsActive", "CreatedAtUtc")
SELECT ('f6000000-0000-0000-0000-0000001a0' || lpad(i::text, 3, '0'))::uuid, ('f6000000-0000-0000-0000-0000000a0' || lpad(i::text, 3, '0'))::uuid,
       'f6000000-0000-0000-0000-00000000a0a0', CASE WHEN i = 7 THEN 0 ELSE 1 END, CASE WHEN i = 7 THEN 0 ELSE 1 END, true, now()
FROM generate_series(1, 7) i;
INSERT INTO kit."ProductionOrderLines" ("Id", "OrderId", "ProductId", "PlannedQty", "ActualQty", "IsActive", "CreatedAtUtc")
SELECT ('f6000000-0000-0000-0000-0000001b0' || lpad(i::text, 3, '0'))::uuid, ('f6000000-0000-0000-0000-0000000b0' || lpad(i::text, 3, '0'))::uuid,
       'f6000000-0000-0000-0000-00000000b0b0', CASE WHEN i = 3 THEN 1 ELSE 0 END, CASE WHEN i = 3 THEN 1 ELSE 0 END, true, now()
FROM generate_series(1, 3) i;

COMMIT;

-- After the kitchen script, the result:
--   SELECT po."Number", o."Number", s."MissingQty" FROM kit."ProductionOrderPurchaseShares" s
--   JOIN kit."ProductionOrders" o ON o."Id" = s."ProductionOrderId" JOIN inv."PurchaseOrders" po ON po."Id" = s."PurchaseOrderId"
--   WHERE po."Number" LIKE 'KPF6-%' ORDER BY 1, 2;
