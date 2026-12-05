// PNK (production without kitchens, owner plan 2026-12-04): a production line stands alone - it picks its own fund and
// warehouse; since KL-A6 it draws on that warehouse's shared stock (nothing moves at approval), a PO from the line lands
// there and its surplus stays shared; warehouses have categories; supplier types are rows.
//   node scripts/kproof/kv2/run.mjs pnk
// Every stock figure is read back from psql (inv.StockBalances, kit.LineMaterialMovements), never from the API's echo.
import { suite } from '../proofs/lib.mjs';
import { group, plainItem, unit } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, ok, opening, previewToken, sql1 } from './kv2lib.mjs';

const T = {
  vendor: '019ae000-0000-7000-8000-000000005701',
  donor: '019ae000-0000-7000-8000-000000005702',
};
const GENERAL_CATEGORY = '0193a000-0000-7000-8000-00000000c001';
const num = (q) => Number(sql1(q));
const qty = (item, wh) => num(`select coalesce((select "ActualQty" from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'), 0)`);
const moved = (line, item, kind) =>
  num(`select coalesce(sum("Qty"),0) from kit."LineMaterialMovements" where "LineId"='${line}' and "ItemId"='${item}' and "Kind"=${kind}`);
const RECEIVED = 1; // LineMaterialKind.Received

export async function pnkWorld(admin) {
  const t = Date.now().toString(36).toUpperCase();
  const kg = await unit(admin, 'كيلو', 'kg', true);
  const grp = await group(admin, 'مواد غذائية');
  const items = {};
  for (const [k, n] of [['rice', 'أرز'], ['chicken', 'دجاج'], ['oil', 'زيت'], ['onion', 'بصل'], ['lentils', 'عدس']]) {
    items[k] = await plainItem(admin, `KPROOF PNK ${n} ${t}`, grp, kg);
  }
  const warehouse = async (nameAr, categoryId = GENERAL_CATEGORY) => {
    const c = await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr, warehouseType: 'Main', address: null, notes: null, categoryId, fundId: null });
    return c.id ?? c;
  };
  const main = await warehouse(`KPROOF PNK رئيسي ${t}`);
  const empty = await warehouse(`KPROOF PNK فارغ ${t}`);
  await opening(admin, main, [[items.rice, 100, 30], [items.chicken, 100, 120], [items.oil, 20, 70], [items.onion, 50, 15], [items.lentils, 50, 45]]);
  // KL-A6: the hidden kitchen store is gone; a line uses a warehouse from «مخازن المطبخ», and a document with no line the default.
  for (const id of [main, empty]) await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: id, makeDefault: false });
  const store = sql1(`select kw."WarehouseId" from kit."KitchenWarehouses" kw join inv."Warehouses" w on w."Id"=kw."WarehouseId" where kw."IsDefault" and w."IsActive" limit 1`);
  ok(store, 'a default kitchen warehouse exists');
  const general = sql1(`select "Id" from fin."Funds" where "IsSystem" and "Kind"=1`);
  const w = { t, items, main, empty, store, general, warehouse };
  w.meals = await acceptanceMeals(admin, w);
  return w;
}

const newLine = (admin, mealId, servings, extra = {}) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
});
const lineId = (r) => r.id ?? r;
const status = (admin, id) => api('GET', `/api/kitchen/production-lines/${id}`, admin).then((l) => l.line.status);
const supplierBody = (nameAr, typeId) => ({ nameAr, supplierType: null, phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF PNK', supplierTypeId: typeId });

export default async function pnk(admin) {
  const s = suite('kv2-pnk');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;

  await s.proof('PNK.1', 'a warehouse needs a category; a category «خارج المخزون الرئيسي» hides its warehouses from the main list only', async () => {
    await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr: `KPROOF PNK بلا تصنيف ${w.t}`, warehouseType: 'Main', address: null, notes: null, fundId: null }, [400]);
    const cat = await api('POST', '/api/inventory/warehouse-categories', admin, { nameAr: `KPROOF PNK خارجي ${w.t}`, outsideMainStock: true, notes: null }, [201]);
    const hidden = await w.warehouse(`KPROOF PNK خارجي ${w.t}`, cat.id);
    const mainList = await api('GET', '/api/inventory/warehouses', admin);
    ok(!mainList.some((x) => x.id === hidden), 'not in the main list');
    ok(mainList.some((x) => x.id === w.main), 'the main warehouse is listed');
    ok((await api('GET', '/api/inventory/warehouses?kind=All', admin)).some((x) => x.id === hidden), 'in kind=All');
  });

  let donor;
  await s.proof('PNK.2', 'supplier types are rows: a vendor can\'t sponsor a line, and a sponsoring donor can\'t become a vendor', async () => {
    const vendor = (await api('POST', '/api/suppliers', admin, supplierBody(`KPROOF PNK مورد ${w.t}`, T.vendor), [201])).id;
    donor = (await api('POST', '/api/suppliers', admin, supplierBody(`KPROOF PNK متبرع ${w.t}`, T.donor), [201])).id;
    eq(sql1(`select "SupplierTypeId" from sup."Suppliers" where "Id"='${vendor}'`), T.vendor, 'type id stored');
    await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: m.lentilSoup.id, servings: 5, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: vendor, fundId: null, warehouseId: null, nameAr: null,
    }, [409]);
    lineId(await newLine(admin, m.lentilSoup.id, 5, { sponsorSupplierId: donor }));
    await api('PUT', `/api/suppliers/${donor}`, admin, { id: donor, ...supplierBody(`KPROOF PNK متبرع ${w.t}`, T.vendor) }, [409]);
  });

  let l1;
  await s.proof('PNK.3', 'approval needs a fund and a warehouse; then the line draws on its own warehouse - no stock moves (KL-A6)', async () => {
    l1 = lineId(await newLine(admin, m.lentilSoup.id, 10));
    await api('POST', `/api/kitchen/production-lines/${l1}/approve`, admin, {}, [409]);
    const before = qty(i.lentils, w.main);
    await api('PUT', `/api/kitchen/production-lines/${l1}`, admin, { servings: 10, plannedDate: addDays(1), recipeVersionId: null, fundId: w.general, warehouseId: w.main, setSources: true });
    await api('POST', `/api/kitchen/production-lines/${l1}/approve`, admin, {});
    eq(moved(l1, i.lentils, RECEIVED), 0, 'nothing is moved at approval');
    eq(qty(i.lentils, w.main), before, 'the warehouse balance is unchanged');
    eq(await status(admin, l1), 'Ready', 'line ready from its own warehouse');
  });

  let l2;
  await s.proof('PNK.4', 'a PO from the line lands in the line\'s warehouse; the line takes its need and the surplus stays shared there', async () => {
    l2 = lineId(await newLine(admin, m.riceChicken.id, 20, { fundId: w.general, warehouseId: w.empty }));
    await api('POST', `/api/kitchen/production-lines/${l2}/approve`, admin, {});
    ok((await status(admin, l2)) !== 'Ready', 'nothing to give from an empty warehouse');
    const po = await api('POST', `/api/kitchen/production-lines/${l2}/purchase-order`, admin, {});
    const poId = po.purchaseOrderId;
    // The kitchen PO is created by Inventory from the outbox after the commit - wait for it.
    for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${poId}'`) === '0'; k++) await new Promise((r) => setTimeout(r, 500));
    eq(sql1(`select "WarehouseId" from inv."PurchaseOrders" where "Id"='${poId}'`), w.empty, 'destination = the line\'s warehouse');
    // One more chicken than the line needs, while the order is a draft: the surplus stays in the warehouse, shared.
    const draft = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    const chickenLine = draft.lines.find((x) => x.productId === i.chicken);
    ok(chickenLine, 'the PO names the chicken');
    await api('PUT', `/api/inventory/purchase-orders/lines/${chickenLine.id}`, admin, { lineId: chickenLine.id, quantity: Number(chickenLine.quantity) + 1, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${poId}/send-for-approval`, admin, {}, [204]); // KL-A3
    await api('PUT', `/api/inventory/purchase-orders/${poId}/send`, admin, {}, [200, 204]);
    const detail = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    const chickenBefore = qty(i.chicken, w.empty);
    await api('POST', `/api/kitchen/purchase-orders/${poId}/receive`, admin, {
      lines: detail.lines.map((x) => ({ purchaseOrderLineId: x.id, qty: Number(x.quantity), rate: 10, updatePrice: false })), notes: 'KPROOF PNK',
    });
    eq(Number((qty(i.chicken, w.empty) - chickenBefore).toFixed(3)), 6, 'the warehouse got 5 + 1 chicken');
    for (let k = 0; k < 20 && (await status(admin, l2)) !== 'Ready'; k++) await new Promise((r) => setTimeout(r, 500));
    eq(await status(admin, l2), 'Ready', 'line ready after the receipt');
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=2&warehouseId=${w.empty}`, admin);
    eq(Number(p.items.find((x) => x.itemId === i.chicken).inWarehouse), 1, 'the surplus chicken is shared for the next line');
    const preview = await api('GET', `/api/kitchen/production-lines/${l2}/delete-preview`, admin);
    const b = preview.blockers.find((x) => x.code === 'Delete.HasDependents');
    ok(b && b.entity && b.entityId && b.order > 0, 'a blocker names its record and its order (PNK.7)');
  });

  await s.proof('PNK.5', 'start and finish with a small extra and other costs: the meal cost per serving includes both', async () => {
    const x = await api('POST', '/api/kitchen/extras', admin, {
      lineId: l1, itemId: i.rice, quantity: 0.05, kind: 'OutsideRecipe', reasonCategory: 'Other', reasonText: 'KPROOF PNK', charge: 'Production',
    });
    eq(x.status, 'Approved', 'a small extra is approved at once');
    await api('POST', `/api/kitchen/production-lines/${l1}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 50, quantity: 2, note: 'KPROOF' }, [201]);
    eq(await status(admin, l1), 'Ready', 'still ready (the rice comes from the line warehouse)');
    await api('POST', `/api/kitchen/production-lines/${l1}/start`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${l1}/finish`, admin, { servings: 10, ingredients: null, notes: 'KPROOF PNK' });
    const card = await api('GET', `/api/kitchen/production-lines/${l1}/card`, admin);
    eq(card.cost.otherCost, 100, 'other cost');
    ok(card.cost.actualCost > 0, 'materials cost');
    eq(Number(card.cost.actualTotalPerServing.toFixed(2)), Number(((card.cost.actualCost + 100) / 10).toFixed(2)), '(materials + other) ÷ servings');
    ok(card.materials.some((r) => r.isExtra), 'the extra is a row of the card');
  });

  await s.proof('PNK.6', 'ready meals move to a warehouse and come back', async () => {
    const out = await api('POST', `/api/kitchen/production-lines/${l1}/meals/to-warehouse`, admin, { quantity: 4, warehouseId: w.main, notes: 'KPROOF' });
    ok(out, 'moved');
    const remaining = num(`select coalesce(sum("RemainingQty"),0) from kit."MealBatches" where "ProductionLineId"='${l1}'`);
    eq(remaining, 6, 'six left in the kitchen');
    await api('POST', `/api/kitchen/production-lines/${l1}/meals/from-warehouse`, admin, { quantity: 4, warehouseId: w.main, notes: 'KPROOF' });
    eq(num(`select coalesce(sum("RemainingQty"),0) from kit."MealBatches" where "ProductionLineId"='${l1}'`), 10, 'back to ten');
  });

  await s.proof('PNK.7', 'a delete with dependents is refused (409) and the token is required', async () => {
    await api('DELETE', `/api/kitchen/production-lines/${l2}`, admin, { reason: 'KPROOF PNK', token: null }, [409]);
    const token = await previewToken(admin, `/api/kitchen/production-lines/${l2}`);
    await api('DELETE', `/api/kitchen/production-lines/${l2}`, admin, { reason: 'KPROOF PNK', token }, [409]);
  });

  await s.proof('PNK.8', 'the kitchens, seasons and production-request routes are gone (410)', async () => {
    for (const p of ['/api/kitchens', '/api/kitchen/seasons', '/api/kitchen/production-requests', '/api/kitchen/fund']) {
      await api('GET', p, admin, undefined, [410]);
    }
  });

  return s.results;
}
