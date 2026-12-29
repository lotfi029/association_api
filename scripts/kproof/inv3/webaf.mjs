// INV3-W: the API follow-ups the web V3 plan needed (AF-1 … AF-9), one proof group per follow-up, each added in the
// session that built it. Run: node scripts/kproof/inv3/run.mjs webaf
import { api, eq, ok, request, suite, userToken } from '../proofs/lib.mjs';
import { expectError, families, group, plainItem, roleOnlyUser, supplier, tag, unit, attribute } from './inv3lib.mjs';

const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Cairo' }).format(new Date()), sourceWarehouseId: null,
  targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null, familyId: null, beneficiaryId: null,
  purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3-W', ...h,
});

export default async function webaf(admin) {
  const s = suite('inv3-webaf');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF مجموعة ويب ${t}`);

  // ---- AF-2: GET /items?ids= (name resolution never filters) and kind=Stock (Plain + Variant, never a template) ----
  await s.proof('AF-2.1', '?ids= returns an inactive item and a template; every other filter is ignored', async () => {
    const plain = await plainItem(admin, `KPROOF صنف عادي ${t}`, g, piece, `KPW-P-${t}`);
    await api('PUT', `/api/inventory/items/${plain}/active`, admin, { isActive: false });
    const a = await attribute(admin, `KPROOF سمة ويب ${t}`, [['A', 'أ'], ['B', 'ب']]);
    const tpl = (await api('POST', '/api/inventory/items', admin, {
      code: `KPW-T-${t}`, nameAr: `KPROOF قالب ${t}`, itemGroupId: g, stockUomId: piece, isTemplate: true, attributeIds: [a.id], description: null,
    })).id;
    const rows = await api('GET', `/api/inventory/items?ids=${plain}&ids=${tpl}&kind=Plain&lendable=true`, admin);
    eq(rows.map((r) => r.id).sort().join(), [plain, tpl].sort().join(), 'both ids resolved');
    eq(rows.find((r) => r.id === plain).isActive, false, 'the inactive item is returned');
    eq(rows.find((r) => r.id === tpl).kind, 'Template', 'the template is returned');
  });

  await s.proof('AF-2.2', 'kind=Stock lists every stocked item: plain, variant and (ITEM-ATTR) an item with attributes', async () => {
    const a = await attribute(admin, `KPROOF سمة ويب ${t}`, [['A', 'أ'], ['B', 'ب']]);
    const tpl = (await api('GET', `/api/inventory/items?search=KPW-T-${t}&kind=Template`, admin))[0].id;
    await api('POST', `/api/inventory/items/${tpl}/variants`, admin, { combos: [[a.values.A]] });
    await plainItem(admin, `KPROOF صنف نشط ${t}`, g, piece, `KPW-Q-${t}`);
    const rows = await api('GET', `/api/inventory/items?search=${t}&kind=Stock`, admin);
    ok(rows.length >= 2, `kind=Stock rows: ${rows.length}`);
    ok(rows.some((r) => r.kind === 'Template'), 'an item with attributes is stocked (ITEM-ATTR)');
    ok(rows.some((r) => r.kind === 'Variant') && rows.some((r) => r.kind === 'Plain'), 'plain and variant both listed');
  });

  await s.proof('AF-2.3', '?ids= is capped at 200 (400 above)', async () => {
    const ids = Array.from({ length: 201 }, () => crypto.randomUUID());
    // 201 GUIDs may pass Kestrel's 8 KB request line or not: 414 (line refused) and 400 (the validator) both keep the cap.
    const r = await request('GET', `/api/inventory/items?${ids.map((i) => `ids=${i}`).join('&')}`, { token: admin });
    ok(r.status === 400 || r.status === 414, `201 ids -> ${r.status}`);
  });

  // ---- AF-7: the Storekeeper (Stock.View + Transactions.View, no Reports.View) reads balances, low stock and the ledger ----
  await s.proof('AF-7.1', 'Storekeeper: stock-balance, low-stock and stock-ledger 200; issues-by-family stays 403', async () => {
    const sk = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
    eq((await api('GET', '/api/inventory/reports/stock-balance?pageSize=1', sk)).groupBy, 'item', 'stock-balance');
    await api('GET', '/api/inventory/reports/low-stock?pageSize=1', sk);
    ok(Array.isArray((await api('GET', '/api/inventory/reports/stock-ledger?pageSize=1', sk)).rows), 'stock-ledger');
    await expectError('GET', '/api/inventory/reports/issues-by-family', sk, undefined, 403);
    await expectError('GET', '/api/inventory/reports/stock-balance?format=csv', sk, undefined, 403, 'Report.ExportNotPermitted');
  });

  // ---- AF-1 + AF-5: one document by id whatever its type; the PO and receipt-kind filters; the reason on a row ----
  const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPW-WH-${t}`, nameAr: `KPROOF مخزن ويب ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
  const skUser = await roleOnlyUser(admin, 'Storekeeper', 'storekeeper');
  const tea = await plainItem(admin, `KPROOF شاي ويب ${t}`, g, piece, `KPW-TEA-${t}`);
  const vendor = await supplier(admin, true);
  const donor = await supplier(admin, false);
  const po = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: wh, supplierId: vendor, notes: 'KPROOF' })).id;
  const poLine = (await api('POST', `/api/inventory/purchase-orders/${po}/lines`, admin, { purchaseOrderId: po, productId: tea, quantity: 10, notes: null })).id;
  await api('PUT', `/api/inventory/purchase-orders/${po}/send`, admin, {}, [200, 204]);
  const prPo = await api('POST', '/api/inventory/purchase-receipts', admin, {
    header: header({ targetWarehouseId: wh, receiptKind: 'Purchase', supplierId: vendor, purchaseOrderId: po }),
    lines: [line(tea, 4, { rate: 7.5, purchaseOrderLineId: poLine })],
  });
  const prDon = await api('POST', '/api/inventory/purchase-receipts', admin, {
    header: header({ targetWarehouseId: wh, receiptKind: 'Donation', supplierId: donor }), lines: [line(tea, 6, { rate: 7 })],
  });
  const sa = await api('POST', '/api/inventory/stock-adjustments', admin, { header: header({ targetWarehouseId: wh, reason: 'جرد دوري' }), lines: [] });

  await s.proof('AF-1.1', 'GET /documents/{id}: any type for Admin; a StockEntries-only keeper gets 200 on a PR and 404 (never 403) on an SA', async () => {
    eq((await api('GET', `/api/inventory/documents/${sa.id}`, admin)).header.docType, 'StockAdjustment', 'admin reads the SA by id');
    eq((await api('GET', `/api/inventory/documents/${prPo.id}`, admin)).header.docType, 'PurchaseReceipt', 'admin reads the PR by id');
    const sk = await userToken(admin, skUser);
    eq((await api('GET', `/api/inventory/documents/${prPo.id}`, sk)).header.number, prPo.number, 'keeper reads the PR');
    await expectError('GET', `/api/inventory/documents/${sa.id}`, sk, undefined, 404, 'Doc.NotFound');
    await expectError('GET', `/api/inventory/documents/${crypto.randomUUID()}`, sk, undefined, 404, 'Doc.NotFound');
  });

  await s.proof('AF-1.2', '/documents lists only the types the caller may view (G5): the keeper sees the PRs, never the SA', async () => {
    const sk = await userToken(admin, skUser);
    const rows = await api('GET', `/api/inventory/documents?warehouseId=${wh}`, sk);
    ok(rows.some((r) => r.id === prPo.id), 'the PR is listed');
    ok(!rows.some((r) => r.id === sa.id), 'the SA is not listed');
  });

  await s.proof('AF-5.1', 'purchaseOrderId and receiptKind narrow the PR list; a bad receiptKind is 400; an SA row carries its reason', async () => {
    const byPo = await api('GET', `/api/inventory/purchase-receipts?purchaseOrderId=${po}`, admin);
    eq(byPo.map((r) => r.id).join(), prPo.id, 'only the PO-linked receipt');
    const donations = await api('GET', `/api/inventory/purchase-receipts?warehouseId=${wh}&receiptKind=Donation`, admin);
    eq(donations.map((r) => r.id).join(), prDon.id, 'only the donation');
    await expectError('GET', '/api/inventory/purchase-receipts?receiptKind=Gift', admin, undefined, 400);
    const sas = await api('GET', `/api/inventory/stock-adjustments?warehouseId=${wh}`, admin);
    eq(sas.find((r) => r.id === sa.id)?.reason, 'جرد دوري', 'the SA row reason');
  });

  // ---- AF-8: stale-edit detection - If-Match on every document write, ETag back ----
  const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';
  const raw = async (method, path, token, body, ifMatch) => {
    const headers = { Accept: 'application/json', Authorization: `Bearer ${token}` };
    if (body !== undefined) headers['Content-Type'] = 'application/json; charset=utf-8';
    if (ifMatch !== undefined) headers['If-Match'] = ifMatch;
    const res = await fetch(API_URL + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = text; }
    return { status: res.status, data, etag: res.headers.get('etag') };
  };
  const quoted = (v) => `"${v}"`;
  const draft = await api('POST', '/api/inventory/purchase-receipts', admin, {
    header: header({ targetWarehouseId: wh, receiptKind: 'Donation', supplierId: donor }), lines: [line(tea, 1, { rate: 5 })],
  });
  const prPath = `/api/inventory/purchase-receipts/${draft.id}`;
  const hdr = header({ targetWarehouseId: wh, receiptKind: 'Donation', supplierId: donor, notes: 'KPROOF AF-8' });

  await s.proof('AF-8.1', 'GET carries version; a write from it is 204 + a new ETag; the same old version again is 409 Doc.Stale', async () => {
    const v1 = (await api('GET', `/api/inventory/documents/${draft.id}`, admin)).version;
    ok(/^[0-9]+$/.test(v1 ?? ''), `version ${v1}`);
    const h = await raw('PUT', prPath, admin, hdr, quoted(v1));
    eq(h.status, 204, 'header with the current version');
    ok(h.etag && h.etag !== quoted(v1), `new ETag ${h.etag} (was ${v1})`);
    const stale = await raw('PUT', `${prPath}/lines`, admin, { lines: [line(tea, 2, { rate: 5 })] }, quoted(v1));
    eq(`${stale.status} ${stale.data?.title}`, '409 Doc.Stale', 'lines from the old version');
    const fresh = await raw('PUT', `${prPath}/lines`, admin, { lines: [line(tea, 2, { rate: 5 })] }, h.etag);
    eq(fresh.status, 204, 'lines from the ETag the header returned');
    ok(fresh.etag && fresh.etag !== h.etag, `a line write moves the version too (${h.etag} → ${fresh.etag})`);
    eq((await api('GET', `/api/inventory/documents/${draft.id}`, admin)).lines[0].qty, 2, 'the fresh write applied');
  });

  await s.proof('AF-8.2', 'no If-Match = no check (204); a malformed If-Match is 400 Doc.VersionInvalid', async () => {
    eq((await raw('PUT', prPath, admin, hdr)).status, 204, 'no If-Match');
    const bad = await raw('PUT', prPath, admin, hdr, 'abc');
    eq(`${bad.status} ${bad.data?.title}`, '400 Doc.VersionInvalid', 'malformed');
  });

  await s.proof('AF-8.3', 'two concurrent writes from one version: exactly one 204, the other 409 Doc.Stale (the row lock serializes)', async () => {
    const v = (await api('GET', `/api/inventory/documents/${draft.id}`, admin)).version;
    const [a, b] = await Promise.all([
      raw('PUT', prPath, admin, { ...hdr, notes: 'KPROOF AF-8 a' }, quoted(v)),
      raw('PUT', prPath, admin, { ...hdr, notes: 'KPROOF AF-8 b' }, quoted(v)),
    ]);
    const statuses = [a, b].map((r) => `${r.status} ${r.data?.title ?? ''}`.trim()).sort();
    eq(statuses.join(' | '), '204 | 409 Doc.Stale', 'one wins, one is stale');
  });

  // ---- AF-10: stock-balance itemIds (the item list's column and the item page's balances) ----
  await s.proof('AF-10.1', 'stock-balance?itemIds= narrows to named items; a template id takes in its variants; groupBy=warehouse works with it', async () => {
    const wh10 = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPW-B-${t}`, nameAr: `KPROOF مخزن أرصدة ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
    const coffee = await plainItem(admin, `KPROOF بن ويب ${t}`, g, piece, `KPW-C-${t}`);
    const tpl = (await api('GET', `/api/inventory/items?search=KPW-T-${t}&kind=Template`, admin))[0].id;
    const variant = (await api('GET', `/api/inventory/items?templateId=${tpl}`, admin))[0].id;
    const ob = await api('POST', '/api/inventory/opening-balances', admin, {
      header: header({ targetWarehouseId: wh10 }),
      lines: [line(tea, 3, { rate: 4 }), line(coffee, 5, { rate: 9 }), line(variant, 2, { rate: 6 })],
    });
    await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
    const base = `/api/inventory/reports/stock-balance?warehouseId=${wh10}`;
    const all = await api('GET', base, admin);
    eq(all.rows.length, 3, 'three items in the warehouse');
    const one = await api('GET', `${base}&itemIds=${tea}`, admin);
    eq(one.rows.map((r) => `${r.id}:${r.qty}`).join(), `${tea}:3`, 'only the tea row');
    eq(one.totalCount, 1, 'the total counts the narrowed rows');
    const two = await api('GET', `${base}&itemIds=${tea}&itemIds=${coffee}`, admin);
    eq(two.rows.length, 2, 'two named items');
    const byTpl = await api('GET', `${base}&itemIds=${tpl}&groupBy=template`, admin);
    eq(byTpl.rows.map((r) => `${r.id}:${r.qty}`).join(), `${tpl}:2`, 'a template id takes in its variant');
    const byWh = await api('GET', `/api/inventory/reports/stock-balance?itemIds=${coffee}&groupBy=warehouse`, admin);
    eq(byWh.rows.map((r) => `${r.id}:${r.qty}`).join(), `${wh10}:5`, 'per warehouse for one item');
    const none = await api('GET', `${base}&itemIds=${crypto.randomUUID()}`, admin);
    eq(none.rows.length, 0, 'an unknown id gives no rows, not an error');
  });

  // ---- AF-6: the lending register works again for the same item and warehouse ----
  await s.proof('AF-6.1', 'register 2 then 1 of the same item in the same warehouse: 3 units, balance 3, reconcile clean; a hand-made OB still 409', async () => {
    const wh6 = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPW-L-${t}`, nameAr: `KPROOF مخزن عهدة ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
    const bed = await plainItem(admin, `KPROOF سرير ويب ${t}`, g, piece, `KPW-BED-${t}`);
    await api('PUT', `/api/inventory/items/${bed}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    const reg = (count, serials) => api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: bed, warehouseId: wh6, count, condition: 'Good', serialNumbers: serials, notes: null, acquiredOn: null, unitValue: 500,
    });
    const first = await reg(2, [`BED-${t}-1`, `BED-${t}-2`]);
    const second = await reg(1, null);
    eq(`${first.ids.length}+${second.ids.length}`, '2+1', 'unit ids per register');
    const units = await api('GET', `/api/inventory/lendable-units?productId=${bed}&warehouseId=${wh6}&pageSize=200`, admin);
    eq(units.length, 3, 'three units in the warehouse');
    const bal = await api('GET', `/api/inventory/reports/stock-balance?warehouseId=${wh6}&itemIds=${bed}`, admin);
    eq(bal.rows.map((r) => `${r.qty}`).join(), '3', 'the balance is 3');
    const rec = await api('GET', '/api/inventory/lending/reconcile', admin);
    eq(rec.filter((r) => r.itemId === bed).length, 0, 'reconcile has no row for the item');
    const ob = await api('POST', '/api/inventory/opening-balances', admin, {
      header: header({ targetWarehouseId: wh6 }), lines: [line(bed, 1, { rate: 500, autoNumber: true })],
    });
    await expectError('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {}, 409, 'OpeningBalance.ItemHasHistory');
  });

  // ---- AF-4: a family's issues across every warehouse (no warehouse scope); drafts left out; a return listed ----
  await s.proof('AF-4.1', '/families/{id}/issues: org-wide for a StockEntries.View holder who keeps no warehouse; drafts left out; the return listed', async () => {
    const [fam] = await families(admin, 1);
    const wh4 = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPW-F-${t}`, nameAr: `KPROOF مخزن أسرة ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
    const rice = await plainItem(admin, `KPROOF أرز أسرة ${t}`, g, piece, `KPW-R-${t}`);
    const pr = await api('POST', '/api/inventory/purchase-receipts', admin, {
      header: header({ targetWarehouseId: wh4, receiptKind: 'Donation', supplierId: donor }), lines: [line(rice, 10, { rate: 5 })],
    });
    await api('POST', `/api/inventory/purchase-receipts/${pr.id}/submit`, admin, {});
    const si = await api('POST', '/api/inventory/stock-issues', admin, {
      header: header({ sourceWarehouseId: wh4, issueTo: 'Family', familyId: fam }), lines: [line(rice, 3)],
    });
    await api('POST', `/api/inventory/stock-issues/${si.id}/submit`, admin, {});
    const draft = await api('POST', '/api/inventory/stock-issues', admin, {
      header: header({ sourceWarehouseId: wh4, issueTo: 'Family', familyId: fam }), lines: [line(rice, 1)],
    });
    const ret = await api('POST', `/api/inventory/stock-issues/${si.id}/return`, admin, {});
    const rd = await api('GET', `/api/inventory/stock-issues/${ret.id}`, admin);
    await api('PUT', `/api/inventory/stock-issues/${ret.id}/lines`, admin, { lines: [line(rice, 1, { returnAgainstLineId: rd.lines[0].returnAgainstLineId })] });
    await api('POST', `/api/inventory/stock-issues/${ret.id}/submit`, admin, {});
    const outsider = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper-nokeep'));
    const scoped = await api('GET', `/api/inventory/stock-issues?familyId=${fam}&warehouseId=${wh4}`, outsider);
    eq(scoped.length, 0, 'the scoped list hides another warehouse\'s issue');
    const rows = await api('GET', `/api/inventory/families/${fam}/issues?pageSize=200`, outsider);
    const ours = (list) => list.filter((r) => [si.id, ret.id, draft.id].includes(r.id));
    const said = (list) => ours(list).map((r) => `${r.number}:${r.isReturn}:${r.qty}:${r.value ?? '-'}`).sort().join(' ');
    const mine = ours(rows);
    // association_docs#249: the value goes only to a person who holds Inventory.Reports.View.
    eq(said(rows), [`${si.number}:false:-3:-`, `${ret.number}:true:1:-`].sort().join(' '), 'the issue (-3) and its return (+1), never the draft; no value');
    eq(mine.find((r) => r.id === si.id).warehouseId, wh4, 'the issue names its warehouse');
    const sk = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'im-af4'));
    eq(said(await api('GET', `/api/inventory/families/${fam}/issues?pageSize=200`, sk)),
      [`${si.number}:false:-3:-15`, `${ret.number}:true:1:5`].sort().join(' '), 'InventoryManager: with the values');
    ok((await api('GET', `/api/inventory/families/${fam}/issues?page=0&pageSize=1`, sk)).length === 1, 'page=0&pageSize=1 gives one row');
    await expectError('GET', `/api/inventory/families/${fam}/issues`, await userToken(admin, await roleOnlyUser(admin, 'FinanceManager', 'fm-af4')), undefined, 403);
  });

  // ---- AF-9: the purchase-order line keeps its unit ----
  await s.proof('AF-9.1', 'POST /purchase-orders/{id}/lines keeps uomId; the factor is frozen on the line', async () => {
    const box = await unit(admin, `KPROOF علبة ${t}`, `bx${t}`.slice(0, 10), false);
    const cups = await plainItem(admin, `KPROOF أكواب ${t}`, g, piece, `KPW-CUP-${t}`);
    await api('POST', `/api/inventory/items/${cups}/uoms`, admin, { uomId: box, factor: 6 });
    const po9 = (await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: wh, supplierId: vendor, notes: 'KPROOF' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po9}/lines`, admin, { productId: cups, quantity: 2, notes: null, uomId: box });
    await api('POST', `/api/inventory/purchase-orders/${po9}/lines`, admin, { productId: tea, quantity: 3, notes: null });
    const d = await api('GET', `/api/inventory/purchase-orders/${po9}`, admin);
    const c = d.lines.find((l) => l.productId === cups);
    const te = d.lines.find((l) => l.productId === tea);
    eq(`${c.uomId}:${c.conversionFactor}`, `${box}:6`, 'the box unit and its factor');
    eq(te.uomId, piece, 'no unit given = the stock unit');
  });


  // ---- INV3-W6: the preview's problems are the localized sentences, never error codes ----
  await s.proof('W6.1', 'a draft SA with no counted quantity previews «أدخل كمية معدودة…», not Adjustment.CountedRequired', async () => {
    const draft = (await api('POST', '/api/inventory/stock-adjustments', admin, { header: header({ targetWarehouseId: wh, reason: 'جرد دوري' }), lines: [line(tea, 0)] })).id;
    const p = await api('GET', `/api/inventory/stock-adjustments/${draft}/preview`, admin);
    ok(p.canSubmit === false && p.problems.length > 0, 'the draft cannot be submitted');
    ok(p.problems.every((m) => !/^[A-Z][A-Za-z]+\.[A-Za-z]+$/.test(m)), `no raw code: ${JSON.stringify(p.problems)}`);
    ok(p.problems.some((m) => m.includes('كمية معدودة')), `the Arabic sentence: ${JSON.stringify(p.problems)}`);
    ok(!('problemErrors' in p), 'the internal error list never leaves the server');
  });

  return s.results;
}
