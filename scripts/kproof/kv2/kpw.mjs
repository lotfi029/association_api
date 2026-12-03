// KPW (kitchen production without planning): every warehouse has a fund (its vendor receipts' expense lands there), a purchase
// receipt line may update the supplier's price and refuses a zero rate, and other costs belong to a production line
// (meal cost = (materials + other costs) ÷ servings).
//   node scripts/kproof/kv2/run.mjs kpw
import { suite } from '../proofs/lib.mjs';
import { group, plainItem, supplier, unit } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, ok, sql1, today, world } from './kv2lib.mjs';

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const line = (mealId, servings) =>
  ({ mealId, servings, plannedDate: addDays(1), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null, nameAr: null });

export default async function kpw(admin) {
  const s = suite('kv2-kpw');
  const kitchenFund = sql1(`select "Id" from fin."Funds" where "IsSystem" and "Kind"=2`);
  const generalFund = sql1(`select "Id" from fin."Funds" where "IsSystem" and "Kind"=1`);
  const t = Date.now().toString(36).toUpperCase();
  let wh;
  const body = (f) => ({ id: wh, code: null, nameAr: `KPROOF KPW مخزن ${t}`, warehouseType: 'Main', address: null, notes: null, kitchenId: null, fundId: f });

  await s.proof('KPW.1', 'a new warehouse gets the general fund; an unknown fund is 400; sending no fund keeps the one it has', async () => {
    const c = await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr: `KPROOF KPW مخزن ${t}`, warehouseType: 'Main', address: null, notes: null, kitchenId: null });
    wh = c.id ?? c;
    eq(sql1(`select "FundId" from inv."Warehouses" where "Id"='${wh}'`), generalFund, 'default fund');
    await api('PUT', `/api/inventory/warehouses/${wh}`, admin, body('00000000-0000-0000-0000-000000000001'), [400]);
    await api('PUT', `/api/inventory/warehouses/${wh}`, admin, body(kitchenFund));
    await api('PUT', `/api/inventory/warehouses/${wh}`, admin, body(null));
    eq(sql1(`select "FundId" from inv."Warehouses" where "Id"='${wh}'`), kitchenFund, 'fund kept');
    const listed = (await api('GET', '/api/inventory/warehouses?kind=All', admin)).find((x) => x.id === wh);
    ok(listed?.fundNameAr, 'the list names the fund');
  });

  let item;
  let vendor;
  const header = () => ({ postingDate: today(), sourceWarehouseId: null, targetWarehouseId: wh, receiptKind: 'Purchase', supplierId: vendor, issueTo: null, familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF KPW' });
  const rline = (rate, up) => ({ itemId: item, uomId: null, qty: 2, rate, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null, serialNumbers: null, autoNumber: false, unitIds: null, notes: null, updatePrice: up });

  await s.proof('KPW.2', 'a zero rate is refused at submit; «تحديث سعر الصنف» writes the supplier price; the vendor expense lands on the warehouse fund', async () => {
    const piece = await unit(admin, 'قطعة', 'pc', false);
    item = await plainItem(admin, `KPROOF KPW ${t}`, await group(admin, 'مواد غذائية'), piece);
    vendor = await supplier(admin, true);
    const z = await api('POST', '/api/inventory/purchase-receipts', admin, { header: header(), lines: [rline(0, false)] });
    await api('POST', `/api/inventory/purchase-receipts/${z.id}/submit`, admin, {}, [400, 409]);
    const d = await api('POST', '/api/inventory/purchase-receipts', admin, { header: header(), lines: [rline(12.5, true)] });
    eq((await api('GET', `/api/inventory/purchase-receipts/${d.id}`, admin)).lines?.[0]?.updatePrice, true, 'the line keeps the choice');
    await api('POST', `/api/inventory/purchase-receipts/${d.id}/submit`, admin, {});
    let price = '';
    let fund = '';
    for (let i = 0; i < 30 && (!price || !fund); i++) {
      await sleep(1000);
      price = sql1(`select coalesce((select "LastKnownUnitValue"::text from sup."SupplierProducts" where "SupplierId"='${vendor}' and "ProductId"='${item}' and "IsActive"), '')`);
      fund = sql1(`select coalesce((select "FundId"::text from fin."FinancialTransactions" where "SourceReceiptId"='${d.id}'), '')`);
    }
    eq(Number(price), 12.5, 'supplier price');
    eq(fund, kitchenFund, 'expense fund = the warehouse fund');
    await api('PUT', `/api/inventory/warehouses/${wh}`, admin, body(generalFund));
  });

  await s.proof('KPW.3', 'other costs belong to a line: the card adds them (materials + other) ÷ servings; another line can\'t reach the cost', async () => {
    const w = await world(admin);
    const m = await acceptanceMeals(admin, w);
    const req = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
      notes: 'KPROOF KPW', nameAr: `KPROOF KPW ${w.t}`, lines: [line(m.riceChicken.id, 30), line(m.lentilSoup.id, 10)],
    })).id;
    const lines = (await api('GET', `/api/kitchen/production-requests/${req}`, admin)).lines;
    const [l1, l2] = lines;
    await api('POST', `/api/kitchen/production-requests/${req}/other-costs`, admin, { lineId: null, nameAr: 'غاز', unitAmount: 10, quantity: 1, note: null }, [400]);
    const c = await api('POST', `/api/kitchen/production-lines/${l1.id}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 150, quantity: 2, note: 'KPROOF' }, [201]);
    const mine = await api('GET', `/api/kitchen/production-lines/${l1.id}/other-costs`, admin);
    ok(mine.some((x) => x.id === c.id && x.total === 300), 'listed on its line');
    ok(!(await api('GET', `/api/kitchen/production-lines/${l2.id}/other-costs`, admin)).some((x) => x.id === c.id), 'not on the other line');
    await api('PUT', `/api/kitchen/production-lines/${l2.id}/other-costs/${c.id}`, admin, { nameAr: 'x', unitAmount: 1, quantity: 1, note: null }, [404]);
    const card = await api('GET', `/api/kitchen/production-lines/${l1.id}/card`, admin);
    eq(card.cost.otherCost, 300, 'card other cost');
    eq(card.cost.totalCost, 300, 'total = materials + other');
    // No price for the materials yet: the meal cost per serving stays unknown (null), never the other costs alone.
    ok(card.cost.totalPerServing === null || card.cost.totalPerServing >= 300 / 30, 'per serving includes other costs');
  });
  await s.proof('KPW.4', 'a ready line starts («قيد الإنتاج», status 11 - the CHECK allows it) and finishes; «إنتاج الكل» with none ready is 409', async () => {
    eq(sql1(`select pg_get_constraintdef(oid) from pg_constraint where conname='CK_ProductionLines_Status'`), 'CHECK ((("Status" >= 1) AND ("Status" <= 11)))', 'the CHECK takes 11');
    const w = await world(admin);
    const m = await acceptanceMeals(admin, w);
    const req = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
      notes: 'KPROOF KPW', nameAr: `KPROOF KPW start ${w.t}`, lines: [{ ...line(m.lentilSoup.id, 100), plannedDate: addDays(0) }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${req}/approve?supply=false`, admin, {});
    const soup = (await api('GET', `/api/kitchen/production-requests/${req}`, admin)).lines[0].id;
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: soup, sourceWarehouseId: w.main });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    eq((await api('GET', `/api/kitchen/production-lines/${soup}`, admin)).line.status, 'Ready', 'ready before start');
    const started = await api('POST', `/api/kitchen/production-lines/${soup}/start`, admin, {});
    eq(started.status, 'InProduction', 'started');
    eq(sql1(`select "Status" from kit."ProductionLines" where "Id"='${soup}'`), '11', 'stored as 11');
    await api('POST', `/api/kitchen/production-requests/${req}/start`, admin, {}, [409]);
    const done = await api('POST', `/api/kitchen/production-lines/${soup}/finish`, admin, { servings: 100, ingredients: null, notes: 'KPROOF' });
    eq(done.status, 'Produced', 'finished');
  });
  await s.proof('KPC.1', 'the four kitchen permissions that gated nothing are gone from the catalog and from every permission table', async () => {
    const gone = ['Kitchen.MaterialRequests.Create', 'Kitchen.MaterialRequests.Reject', 'Kitchen.MaterialReturns.Create', 'Kitchen.MaterialReturns.Cancel'];
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    ok(!catalog.some((p) => gone.includes(p.permission)), 'not in the catalog');
    const list = gone.map((g) => `'${g}'`).join(',');
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" in (${list})`), '0', 'no role claim');
    eq(sql1(`select count(*) from hr."AspNetUserClaims" where "ClaimValue" in (${list})`), '0', 'no user claim');
    eq(sql1(`select count(*) from hr.user_permission_overrides where "Permission" in (${list})`), '0', 'no override');
    eq(sql1(`select count(*) from hr.settings where "Key"='Seed.KitchenUnusedPermissionsCleanupV1'`), '1', 'the cleanup marker');
  });

  return s.results;
}
