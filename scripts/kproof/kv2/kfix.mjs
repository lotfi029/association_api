// FIX-K1 / K3 / K4 / K5: the kitchen fixes. One world (kv2lib), a soup line of 100 servings with its materials received and a
// 40-serving run, then one of each record the new reports read: a manual meal waste (2), a general write-off of onion (confirmed),
// a line return of lentils, a line extra, and a season sponsor with a pledge.
//
//   KF.1  K3: the five new reports (meal-waste, write-offs, returns, store-stock, extras) each list the record with the stored
//         figures; paging writes X-Total-Count
//   KF.2  K3: a Cook staffed on the kitchen (no Kitchen.Costing.View) reads the same rows with every money field null
//   KF.3  K4: ?format=csv - Admin gets a UTF-8 CSV with Arabic headers (no Latin letter in the header line) for every row report;
//         the Cook (no Kitchen.Reports.Export) is 403 Report.ExportNotPermitted before the query; ?format=xml is 400
//   KF.4  K1: the sponsor letter as PDF and Word (letterhead renderer) for Admin, with the pledge in the Word body; the Cook's
//         letter has no pledge; an unknown sponsor is 404 Season.SponsorNotFound
//   KF.5  K5: a delete with no token is 409 Delete.TokenRequired (with the preview), a stale token 409 Delete.PlanChanged - the
//         record is still there (nothing is deleted by this proof)
import { inflateRawSync } from 'node:zlib';
import { request, suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();

async function raw(path, token) {
  const res = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: res.status, type: res.headers.get('content-type') ?? '', total: res.headers.get('x-total-count'), bytes: Buffer.from(await res.arrayBuffer()) };
}

/** The text of word/document.xml inside a .docx (a zip) - enough of a zip reader for one deflated entry. */
function docxText(buf) {
  for (let i = 0; i < buf.length - 30; i++) {
    if (buf.readUInt32LE(i) !== 0x04034b50) continue;
    const method = buf.readUInt16LE(i + 8);
    const size = buf.readUInt32LE(i + 18);
    const nameLen = buf.readUInt16LE(i + 26);
    const extraLen = buf.readUInt16LE(i + 28);
    const name = buf.subarray(i + 30, i + 30 + nameLen).toString('utf8');
    const start = i + 30 + nameLen + extraLen;
    if (name === 'word/document.xml') {
      const data = buf.subarray(start, start + size);
      return (method === 8 ? inflateRawSync(data) : data).toString('utf8').replace(/<[^>]+>/g, '');
    }
  }
  return '';
}

export default async function kfix(admin) {
  const s = suite('kv2-kfix');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const soup = m.lentilSoup.id;
  const ids = {};

  const q = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF kfix',
    lines: [{ mealId: soup, servings: 100, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
  })).id;
  await api('POST', `/api/kitchen/production-requests/${q}/approve?supply=false`, admin, {});
  const line = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
  const mr = await api('POST', `/api/kitchen/production-lines/${line}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
  await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
  await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
  ids.batch = (await api('POST', '/api/kitchen/production-runs', admin, {
    lineId: line, runDate: null, startAtUtc: hoursAgo(3), endAtUtc: hoursAgo(2), servings: 40, ingredients: null, notes: 'KPROOF kfix',
  })).batchId;
  ids.waste = (await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: ids.batch, quantity: 2, reason: 'Spoiled', notes: 'KPROOF kfix' })).id;
  ids.writeOff = (await api('POST', '/api/kitchen/write-offs', admin, { kitchenId: w.kitchenId, lineId: null, reason: 'Expired', notes: 'KPROOF kfix', lines: [{ itemId: w.items.onion, qty: 3 }] })).id;
  await api('POST', `/api/kitchen/write-offs/${ids.writeOff}/confirm`, admin, {});
  ids.ret = (await api('POST', '/api/kitchen/returns', admin, { kitchenId: w.kitchenId, lineId: line, targetWarehouseId: w.main, reason: 'KPROOF kfix مرتجع', lines: [{ itemId: w.items.lentils, qty: 1 }] })).id;
  ids.extra = (await api('POST', '/api/kitchen/extras', admin, {
    lineId: line, itemId: w.items.lentils, quantity: 1, kind: 'RecipeIncrease', reasonCategory: 'RecipeShortfall', reasonText: 'KPROOF kfix عدس إضافي', charge: 'Production',
  })).id;
  const donor = sql1(`select "Id" from sup."Suppliers" where "SupplierType" in (2, 3, 4) and "IsActive" order by "CreatedAtUtc" desc limit 1`)
    || sql1(`select "Id" from sup."Suppliers" where "IsActive" order by "CreatedAtUtc" desc limit 1`);
  await api('POST', `/api/kitchen/seasons/${w.season}/sponsors`, admin, { supplierId: donor, role: 'Meals', contributionAr: 'KPROOF وجبات kfix', pledgedAmount: 4321, notes: null }, [200, 201]);
  const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
  if (!(await api('GET', `/api/kitchens/${w.kitchenId}/staff`, admin)).some((x) => x.employeeId === cook.id)) {
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204]);
  }
  const cookToken = await userToken(admin, cook);
  const k = `kitchenId=${w.kitchenId}`;

  await s.proof('KF.1', 'K3: the five new reports list this run\'s records with the stored figures; paging writes X-Total-Count', async () => {
    const waste = (await api('GET', `/api/kitchen/reports/meal-waste?${k}`, admin)).find((r) => r.wasteId === ids.waste);
    ok(waste && waste.quantity === 2 && waste.reason === 'Spoiled' && waste.value !== null, `waste row ${JSON.stringify(waste)}`);
    const wo = (await api('GET', `/api/kitchen/reports/write-offs?${k}`, admin)).find((r) => r.writeOffId === ids.writeOff);
    const woValue = sql1(`select sum("Value") from kit."MaterialWriteOffLines" where "WriteOffId" = '${ids.writeOff}'`);
    ok(wo && Number(wo.qty) === 3 && wo.status === 'Confirmed', `write-off row ${JSON.stringify(wo)}`);
    eq(Number(wo.value).toFixed(2), Number(woValue).toFixed(2), 'write-off value = stored');
    const ret = (await api('GET', `/api/kitchen/reports/returns?${k}`, admin)).find((r) => r.returnId === ids.ret);
    ok(ret && Number(ret.qty) === 1 && ret.lineNumber, `return row ${JSON.stringify(ret)}`);
    const store = await api('GET', `/api/kitchen/reports/store-stock?${k}`, admin);
    const screen = await api('GET', `/api/kitchen/store?kitchenId=${w.kitchenId}`, admin);
    for (const it of screen.items.filter((i) => i.qty !== 0)) {
      const row = store.find((r) => r.itemId === it.itemId);
      ok(row && Number(row.qty) === Number(it.qty) && Number(row.attributed) === Number(it.attributed), `store row ${it.itemNameAr} = /api/kitchen/store`);
    }
    const extra = (await api('GET', `/api/kitchen/reports/extras?${k}`, admin)).find((r) => r.extraId === ids.extra);
    ok(extra && extra.kind === 'RecipeIncrease' && Number(extra.quantity) === 1, `extra row ${JSON.stringify(extra)}`);
    const paged = await raw(`/api/kitchen/reports/write-offs?${k}&page=0&pageSize=1`, admin);
    eq(paged.status, 200, 'paged'); ok(Number(paged.total) >= 1, `X-Total-Count ${paged.total}`);
    log(`  waste ${waste.number} value ${waste.value}; write-off ${wo.number} ${wo.value}; return ${ret.number}; store rows ${store.length}; extra ${extra.number}`);
  });

  await s.proof('KF.2', 'K3: the Cook (no Kitchen.Costing.View) reads the same rows with every money field null', async () => {
    const waste = (await api('GET', `/api/kitchen/reports/meal-waste?${k}`, cookToken)).find((r) => r.wasteId === ids.waste);
    const wo = (await api('GET', `/api/kitchen/reports/write-offs?${k}`, cookToken)).find((r) => r.writeOffId === ids.writeOff);
    const ret = (await api('GET', `/api/kitchen/reports/returns?${k}`, cookToken)).find((r) => r.returnId === ids.ret);
    const store = await api('GET', `/api/kitchen/reports/store-stock?${k}`, cookToken);
    const extra = (await api('GET', `/api/kitchen/reports/extras?${k}`, cookToken)).find((r) => r.extraId === ids.extra);
    ok(waste && waste.value === null, 'waste value null'); ok(wo && wo.value === null, 'write-off value null'); ok(ret && ret.value === null, 'return value null');
    ok(store.length > 0 && store.every((r) => r.rate === null && r.value === null), 'store money null');
    ok(extra && extra.estimatedValue === null, 'extra value null');
  });

  await s.proof('KF.3', 'K4: ?format=csv for every row report (Arabic headers) to Admin; the Cook is 403 Report.ExportNotPermitted; ?format=xml is 400', async () => {
    const routes = ['missed', 'planning-history', 'production-cost', 'materials', 'production-time', 'production-requests', 'cost-per-serving', 'transfers',
      'meal-waste', 'write-offs', 'returns', 'store-stock', 'extras'];
    for (const r of routes) {
      const res = await raw(`/api/kitchen/reports/${r}?${k}&format=csv`, admin);
      eq(res.status, 200, `${r} csv`);
      ok(res.type.startsWith('text/csv'), `${r} content type ${res.type}`);
      const text = res.bytes.toString('utf8').replace(/^﻿/, '');
      const header = text.split(/\r?\n/)[0];
      ok(header.length > 0 && !/[A-Za-z]/.test(header), `${r} header is Arabic: ${header}`);
    }
    const wo = (await raw(`/api/kitchen/reports/write-offs?${k}&format=csv`, admin)).bytes.toString('utf8');
    ok(wo.includes('منتهي الصلاحية') && wo.includes('مؤكد'), 'enum values are Arabic in the CSV');
    await expectError('GET', `/api/kitchen/reports/write-offs?${k}&format=csv`, cookToken, undefined, 403, 'Report.ExportNotPermitted');
    await expectError('GET', `/api/kitchen/reports/write-offs?${k}&format=xml`, admin, undefined, 400, 'Report.FormatInvalid');
  });

  await s.proof('KF.4', 'K1: the sponsor letter as PDF and Word; the pledge shows to Admin only; an unknown sponsor is 404', async () => {
    const path = `/api/kitchen/reports/season/${w.season}/letters/${donor}`;
    const pdf = await raw(`${path}?format=pdf`, admin);
    eq(pdf.status, 200, 'pdf'); eq(pdf.bytes.subarray(0, 4).toString('latin1'), '%PDF', 'a PDF');
    const docx = await raw(`${path}?format=docx`, admin);
    eq(docx.status, 200, 'docx'); eq(docx.bytes.subarray(0, 2).toString('latin1'), 'PK', 'a Word file');
    const adminText = docxText(docx.bytes);
    ok(adminText.includes('4,321'), 'the pledge in the admin letter');
    ok(adminText.includes('خطاب شكر وتقدير'), 'the letter title');
    const cookDocx = await raw(`${path}?format=docx`, cookToken);
    eq(cookDocx.status, 200, 'cook docx');
    ok(!docxText(cookDocx.bytes).includes('4,321'), 'no pledge without Kitchen.Costing.View');
    await expectError('GET', `/api/kitchen/reports/season/${w.season}/letters/${w.kitchenId}`, admin, undefined, 404, 'Season.SponsorNotFound');
    log(`  pdf ${pdf.bytes.length} bytes, docx ${docx.bytes.length} bytes`);
  });

  await s.proof('KF.5', 'K5: delete without a token → 409 Delete.TokenRequired (with the preview); a stale token → 409 Delete.PlanChanged; nothing deleted', async () => {
    const preview = await api('GET', `/api/kitchen/meal-waste/${ids.waste}/delete-preview`, admin);
    ok(preview.token, 'the preview has a token');
    const none = await request('DELETE', `/api/kitchen/meal-waste/${ids.waste}`, { token: admin, body: { reason: 'KPROOF kfix', cascade: true, token: null } });
    eq(`${none.status}|${none.data?.title}`, '409|Delete.TokenRequired', 'no token');
    ok(none.data?.preview?.token === preview.token, 'the 409 carries the preview');
    const stale = await request('DELETE', `/api/kitchen/meal-waste/${ids.waste}`, { token: admin, body: { reason: 'KPROOF kfix', cascade: true, token: 'stale' } });
    eq(`${stale.status}|${stale.data?.title}`, '409|Delete.PlanChanged', 'stale token');
    eq(sql1(`select count(*) from kit."MealWaste" where "Id" = '${ids.waste}'`), '1', 'the waste is still there');
  });

  return s.results;
}
