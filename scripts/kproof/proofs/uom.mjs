// UOM (the unit is chosen on each movement line; a balance is per (item, unit)). PROGRESS ## UOM.
//   1  one item received in two units -> two batches and two balances; a line with no unit takes the item's default
//   2  an issue in unit A draws only unit A's batches and is refused beyond A's stock (unit B untouched)
//   3  an item with no default unit: a line without a unit -> StockEntry.UnitRequired; the first receipt sets the default
//   4  the whole-number rule follows the LINE's unit; a tracked batch number in another unit -> Batch.AttributesConflict
//   5  a PO-linked line in another unit -> StockEntry.UnitMustBeDefault; a PO line on an item with no default -> Product.DefaultUnitMissing
//   6  a count has one row per unit, adjusts only that unit; low stock counts the default unit only
//   7  read rows carry the unit (entry detail, available stock, preview, stock list); the unit list opens to a storekeeper
//   8  Kitchen: a recipe ingredient for an item with no default unit -> Product.DefaultUnitMissing
// Every write is KPROOF data in the run's own fixture (BR-007: nothing is deleted).
import { api, eq, ok, request, sql, sql1, suite, today, dayOffset } from './lib.mjs';

export default async function uom(f) {
  const s = suite('uom');
  const A = f.tokens.admin;
  const SE = '/api/inventory/stock-entries';
  const W = f.ids.main;
  const hdr = (h) => ({
    entryType: null, purpose: null, postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, supplierId: null,
    familyId: null, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null,
    stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: `KPROOF-${f.tag}`, notes: 'KPROOF UOM', ...h,
  });
  const receive = (lines, extra = {}, expected = [201]) =>
    api('POST', SE, A, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: W, supplierId: f.ids.donor, ...extra }), lines, submit: true }, expected);
  const refused = async (label, method, path, body, status, code) => {
    const r = await request(method, path, { token: A, body });
    eq(r.status, status, `${label}: status`);
    eq(r.data?.title, code, `${label}: code`);
    ok(/[؀-ۿ]/.test(r.data?.detail ?? ''), `${label}: Arabic detail (got ${r.data?.detail})`);
  };
  const unit = async (n, allowsFractions) =>
    (await api('POST', '/api/inventory/units-of-measure', A, { nameAr: `KPROOF-وحدة ${n} ${f.tag}`, symbol: null, allowsFractions })).id;
  const product = async (n, { unitId = f.ids.unit, tracked = false } = {}) => (await api('POST', '/api/inventory/products', A, {
    sku: null, nameAr: `KPROOF-صنف وحدات ${n} ${f.tag}`, categoryId: f.ids.category, unitOfMeasureId: unitId, isBatchTracked: tracked, shelfLifeDays: null, description: null,
  })).id;
  const balance = (p, u) => Number(sql1(`select coalesce(sum(s."Quantity"),0) from inv."Stock" s join inv."ProductBatches" b on b."Id"=s."BatchId"
    where s."ProductId"='${p}' and s."WarehouseId"='${W}' and b."UnitOfMeasureId"='${u}'`));

  const carton = await unit('كرتونة', false);
  const bottle = await unit('زجاجة', false);
  const kilo = f.ids.unit; // allows fractions
  let oil;

  await s.proof('1', 'two units -> two batches and two balances; a line with no unit takes the default', async () => {
    oil = await product('زيت', { unitId: carton });
    await receive([{ productId: oil, quantity: 10, unitValue: 100 }, { productId: oil, quantity: 24, unitValue: 5, unitOfMeasureId: bottle }]);
    eq(balance(oil, carton), 10, 'carton balance (default unit)');
    eq(balance(oil, bottle), 24, 'bottle balance');
    eq(sql1(`select count(distinct "UnitOfMeasureId") from inv."ProductBatches" where "ProductId"='${oil}'`), '2', 'two batch units');
  });

  await s.proof('2', 'an issue in one unit never touches the other; beyond that unit\'s stock is refused', async () => {
    const issue = (q, u, expected = [201]) => api('POST', SE, A, {
      header: hdr({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: W, familyId: f.ids.beneficiary, stockSource: 'Any' }),
      lines: [{ productId: oil, quantity: q, unitOfMeasureId: u }], submit: true,
    }, expected);
    await issue(6, bottle);
    eq(balance(oil, bottle), 18, 'bottle 24 - 6');
    eq(balance(oil, carton), 10, 'carton untouched');
    const r = await request('POST', SE, { token: A, body: { header: hdr({ entryType: 'Issue', purpose: 'Family', sourceWarehouseId: W, familyId: f.ids.beneficiary, stockSource: 'Any' }), lines: [{ productId: oil, quantity: 15, unitOfMeasureId: carton }], submit: true } });
    eq(r.status, 409, `15 cartons with 10 on hand is refused (got ${r.data?.title})`);
    eq(balance(oil, carton), 10, 'carton still 10');
  });

  await s.proof('3', 'no default unit: a unit-less line is refused; the first receipt sets the default', async () => {
    const p = await product('بلا وحدة', { unitId: null });
    eq(sql1(`select coalesce("UnitOfMeasureId"::text,'null') from inv."Products" where "Id"='${p}'`), 'null', 'created with no unit');
    await refused('unit-less line', 'POST', SE, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: W, supplierId: f.ids.donor }), lines: [{ productId: p, quantity: 3 }], submit: true }, 400, 'StockEntry.UnitRequired');
    await receive([{ productId: p, quantity: 3, unitOfMeasureId: bottle }]);
    eq(sql1(`select "UnitOfMeasureId" from inv."Products" where "Id"='${p}'`), bottle, 'default unit taken from the first receipt');
  });

  await s.proof('4', 'whole numbers by the line unit; a tracked batch number reused in another unit is refused', async () => {
    const p = await product('كسور', { unitId: kilo });
    await refused('2.5 bottles', 'POST', SE, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: W, supplierId: f.ids.donor }), lines: [{ productId: p, quantity: 2.5, unitOfMeasureId: bottle }], submit: true }, 400, 'StockEntry.QuantityMustBeInteger');
    await receive([{ productId: p, quantity: 2.5 }]);
    eq(balance(p, kilo), 2.5, '2.5 in the default (fractional) unit');
    const t = await product('متتبع', { unitId: carton, tracked: true });
    await receive([{ productId: t, quantity: 2, batchNumber: `KPU-${f.tag}`, expiryDate: dayOffset(100) }]);
    await refused('same batch, other unit', 'POST', SE, { header: hdr({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: W, supplierId: f.ids.donor }),
      lines: [{ productId: t, quantity: 2, batchNumber: `KPU-${f.tag}`, expiryDate: dayOffset(100), unitOfMeasureId: bottle }], submit: true }, 409, 'Batch.AttributesConflict');
  });

  await s.proof('5', 'purchase orders are in the default unit', async () => {
    const po = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: W, supplierId: f.ids.vendor, notes: 'KPROOF UOM' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, A, { productId: oil, quantity: 5, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${po}/send`, A, undefined, [204]);
    await refused('PO line in bottles', 'POST', SE, { header: hdr({ entryType: 'Receipt', purpose: 'Purchase', targetWarehouseId: W, supplierId: f.ids.vendor, purchaseOrderId: po }),
      lines: [{ productId: oil, quantity: 5, unitValue: 90, unitOfMeasureId: bottle }], submit: true }, 400, 'StockEntry.UnitMustBeDefault');
    const none = await product('بلا وحدة 2', { unitId: null });
    const po2 = (await api('POST', '/api/inventory/purchase-orders', A, { warehouseId: W, supplierId: f.ids.vendor, notes: 'KPROOF UOM' })).id;
    await refused('PO line, no default', 'POST', `/api/inventory/purchase-orders/${po2}/lines`, { productId: none, quantity: 1, notes: null }, 409, 'Product.DefaultUnitMissing');
  });

  await s.proof('6', 'a count has one row per unit and adjusts only that unit; low stock counts the default unit', async () => {
    const c = await api('POST', '/api/inventory/stock-counts', A, { warehouseId: W, countDate: today(), isOpening: false, reason: 'Periodic', reasonText: null, notes: 'KPROOF UOM' });
    const d = await api('GET', `/api/inventory/stock-counts/${c.id}`, A);
    const rows = d.items.filter((i) => i.productId === oil);
    eq(rows.length, 2, 'two rows for the oil');
    const bottleRow = rows.find((r) => r.unitOfMeasureId === bottle);
    ok(bottleRow && bottleRow.unitNameAr.includes('زجاجة'), 'the bottle row names its unit');
    eq(Number(bottleRow.systemQuantity), 18, 'bottle system quantity');
    await api('PUT', `/api/inventory/stock-counts/${c.id}`, A, { countDate: today(), reason: 'Periodic', reasonText: null, notes: 'KPROOF UOM', lines: [{ itemId: bottleRow.id, countedQuantity: 20 }], removeItemIds: [] }, [204]);
    await api('POST', `/api/inventory/stock-counts/${c.id}/submit`, A, undefined, [200]);
    eq(balance(oil, bottle), 20, 'bottle counted up to 20');
    eq(balance(oil, carton), 10, 'carton untouched');
    await api('PUT', `/api/inventory/products/${oil}/minimum-stock-levels/${W}`, A, { minimumQuantity: 15 }, [204]);
    const low = await api('GET', `/api/inventory/reports/low-stock?warehouseId=${W}&page=0&pageSize=200`, A);
    const row = low.items.find((r) => r.productId === oil);
    ok(row && Number(row.currentQuantity) === 10, `low stock counts 10 cartons, not 30 mixed (got ${row?.currentQuantity})`);
  });

  await s.proof('7', 'read rows carry the unit; the unit list opens to a storekeeper', async () => {
    const avail = await api('GET', `${SE}/available-stock?warehouseId=${W}&productId=${oil}`, A);
    eq(new Set(avail.map((r) => r.unitOfMeasureId)).size, 2, 'available stock rows in two units');
    const prev = await api('GET', `${SE}/allocation-preview?warehouseId=${W}&productId=${oil}&quantity=1&unitOfMeasureId=${bottle}`, A);
    ok(prev.rows.every((r) => r.unitOfMeasureId === bottle), 'preview inside the unit');
    eq(Number(prev.available), 20, 'preview available = bottles only');
    const stock = await api('GET', `/api/inventory/stock?warehouseId=${W}&productId=${oil}&page=0&pageSize=50`, A);
    ok(stock.items.every((r) => r.unitOfMeasureId), 'stock list rows carry a unit');
    const keeper = f.tokens.sk;
    if (keeper) {
      const r = await request('GET', '/api/inventory/units-of-measure', { token: keeper });
      eq(r.status, 200, 'unit list for a stock-entry user');
    }
  });

  await s.proof('8', 'Kitchen refuses an item with no default unit', async () => {
    const none = await product('بلا وحدة 3', { unitId: null });
    const meal = sql1(`select "Id" from kit."Meals" where "IsActive" order by "CreatedAtUtc" limit 1`);
    ok(meal, 'a meal exists');
    await refused('ingredient', 'POST', `/api/meals/${meal}/ingredients`, { productId: none, quantityPerYield: 1 }, 409, 'Product.DefaultUnitMissing');
  });

  return s.results;
}
