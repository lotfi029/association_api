// KLF (the KL review fixes, owner plan 2026-12-09): materials left on a closed line stay with it until returned by hand
// (H3), a PO sent for approval is locked (M4), a line PO's items are whole and priced once (M3), the default kitchen
// warehouse can't be deactivated (M6), a large extra puts a Ready line back to waiting (L4), and «جهات الصرف» are gone.
//   node scripts/kproof/kv2/run.mjs klf
import { suite } from '../proofs/lib.mjs';
import { expectError } from '../proofs/finlib.mjs';
import { plainItem, unit, group } from '../inv3/inv3lib.mjs';
import { addDays, api, eq, ok, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const status = (admin, id) => api('GET', `/api/kitchen/production-lines/${id}`, admin).then((l) => l.line.status);
const newLine = (admin, mealId, servings, extra = {}) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
}).then((r) => r.id ?? r);

export default async function klf(admin) {
  const s = suite('kv2-klf');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;

  let line, poId;
  await s.proof('KLF.1', 'M4: a kitchen PO sent for approval can no longer be edited (409 PurchaseOrder.SentForApproval)', async () => {
    line = await newLine(admin, m.riceChicken.id, 20, { fundId: w.general, warehouseId: w.empty });
    await api('POST', `/api/kitchen/production-lines/${line}/approve`, admin, {});
    poId = (await api('POST', `/api/kitchen/production-lines/${line}/purchase-order`, admin, {})).purchaseOrderId;
    for (let k = 0; k < 40 && sql1(`select count(*) from inv."PurchaseOrders" where "Id"='${poId}'`) === '0'; k++) await wait(500);
    await api('PUT', `/api/inventory/purchase-orders/${poId}/send-for-approval`, admin, {}, [204]);
    const d = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    const l = d.lines[0];
    await expectError('PUT', `/api/inventory/purchase-orders/lines/${l.id}`, admin, { lineId: l.id, quantity: Number(l.quantity) + 1, notes: null }, 409, 'PurchaseOrder.SentForApproval');
    await expectError('DELETE', `/api/inventory/purchase-orders/lines/${l.id}`, admin, undefined, 409, 'PurchaseOrder.SentForApproval');
  });

  await s.proof('KLF.2', 'H3: a line finished with fewer servings keeps its materials until «إرجاع للمخزن»', async () => {
    await api('PUT', `/api/inventory/purchase-orders/${poId}/send`, admin, {}, [200, 204]);
    const d = await api('GET', `/api/inventory/purchase-orders/${poId}`, admin);
    await api('POST', `/api/kitchen/purchase-orders/${poId}/receive`, admin, {
      lines: d.lines.map((x) => ({ purchaseOrderLineId: x.id, qty: Number(x.quantity), rate: 10, updatePrice: false })), notes: 'KPROOF KLF',
    });
    for (let k = 0; k < 20 && (await status(admin, line)) !== 'Ready'; k++) await wait(500);
    eq(await status(admin, line), 'Ready', 'ready after the receipt');
    await api('POST', `/api/kitchen/production-lines/${line}/start`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${line}/finish`, admin, { servings: 10, ingredients: null, notes: 'KPROOF KLF' });
    const list = await api('GET', '/api/kitchen/production-lines/leftovers', admin);
    const mine = list.find((x) => x.lineId === line);
    ok(mine, 'the closed line is listed with its leftovers');
    const chicken = mine.items.find((x) => x.itemId === i.chicken);
    eq(Number(chicken.qty), 2.5, 'half the chicken (20 × 0.25 bought, 10 × 0.25 used) stays with the line');
    ok(mine.warehouseId === w.empty, 'in the line\'s warehouse');
    await api('POST', `/api/kitchen/production-lines/${line}/return-leftover`, admin, { items: [{ itemId: i.chicken, qty: 1 }] });
    const after = (await api('GET', '/api/kitchen/production-lines/leftovers', admin)).find((x) => x.lineId === line);
    eq(Number(after.items.find((x) => x.itemId === i.chicken).qty), 1.5, 'returned by hand, the rest stays');
  });

  await s.proof('KLF.3', 'M3: a line PO item is a whole number in a unit without fractions, and one item has one price', async () => {
    const pc = await unit(admin, 'حبة', 'pc', false);
    const egg = await plainItem(admin, `KPROOF KLF بيض ${w.t}`, await group(admin, 'مواد غذائية'), pc);
    const l2 = await newLine(admin, m.lentilSoup.id, 5, { fundId: w.general, warehouseId: w.empty });
    await api('POST', `/api/kitchen/production-lines/${l2}/approve`, admin, {});
    const body = (items) => ({ lineIds: null, destinationWarehouseId: null, fundId: null, supplierId: null, purchaseOrderId: null, requestedDeliveryDate: null, items, notes: null, sendForApproval: false });
    await expectError('POST', `/api/kitchen/production-lines/${l2}/purchase-order`, admin,
      body([{ itemId: egg, quantity: 1.5, uomId: null, unitPrice: null, lineId: null }]), 400, 'Supply.PurchaseItemNotWhole');
    await expectError('POST', `/api/kitchen/production-lines/${l2}/purchase-order`, admin,
      body([{ itemId: i.lentils, quantity: 1, uomId: null, unitPrice: 40, lineId: null }, { itemId: i.lentils, quantity: 2, uomId: null, unitPrice: 45, lineId: null }]), 400, 'Supply.PurchaseItemPriceConflict');
  });

  await s.proof('KLF.4', 'M6: the default kitchen warehouse can\'t be deactivated (409 Warehouse.KitchenDefault)', async () => {
    await expectError('PUT', `/api/inventory/warehouses/${w.store}/active`, admin, { isActive: false }, 409, 'Warehouse.KitchenDefault');
    eq(sql1(`select "IsActive" from inv."Warehouses" where "Id"='${w.store}'`), 't', 'still active');
  });

  await s.proof('KLF.5', 'L4: an extra larger than the warehouse holds puts a Ready line back to «بانتظار المواد»', async () => {
    const l3 = await newLine(admin, m.lentilSoup.id, 5, { fundId: w.general, warehouseId: w.main });
    await api('POST', `/api/kitchen/production-lines/${l3}/approve`, admin, {});
    eq(await status(admin, l3), 'Ready', 'ready from the main warehouse');
    await api('POST', '/api/kitchen/extras', admin, {
      lineId: l3, itemId: i.lentils, quantity: 5000, kind: 'OutsideRecipe', reasonCategory: 'Other', reasonText: 'KPROOF KLF', charge: 'Production',
    });
    eq(await status(admin, l3), 'AwaitingMaterials', 'waiting for the extra');
  });

  await s.proof('KLF.6', '«جهات الصرف» are gone: the route answers 410, the permissions and the table are removed (catalog 178)', async () => {
    await api('GET', '/api/kitchen/destinations', admin, undefined, [410]);
    const cat = await api('GET', '/api/permissions/catalog', admin);
    const names = (cat.items ?? cat).flatMap((g) => g.permissions ? g.permissions.map((p) => p.permission ?? p.name) : [g.permission ?? g.name]);
    ok(!names.some((n) => n.startsWith('Kitchen.Destinations.')), 'no Kitchen.Destinations.* permission');
    eq(names.length, 178, 'catalog');
    eq(sql1(`select count(*) from information_schema.tables where table_schema='kit' and table_name='DistributionDestinations'`), '0', 'table dropped');
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" like 'Kitchen.Destinations.%'`), '0', 'no role claim left');
  });

  return s.results;
}
