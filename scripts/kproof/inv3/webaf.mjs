// INV3-W: the API follow-ups the web V3 plan needed (AF-1 … AF-9), one proof group per follow-up, each added in the
// session that built it. Run: node scripts/kproof/inv3/run.mjs webaf
import { api, eq, ok, request, suite, userToken } from '../proofs/lib.mjs';
import { expectError, group, plainItem, roleOnlyUser, tag, unit, attribute } from './inv3lib.mjs';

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

  await s.proof('AF-2.2', 'kind=Stock lists plain items and variants, never a template', async () => {
    const a = await attribute(admin, `KPROOF سمة ويب ${t}`, [['A', 'أ'], ['B', 'ب']]);
    const tpl = (await api('GET', `/api/inventory/items?search=KPW-T-${t}&kind=Template`, admin))[0].id;
    await api('POST', `/api/inventory/items/${tpl}/variants`, admin, { combos: [[a.values.A]] });
    await plainItem(admin, `KPROOF صنف نشط ${t}`, g, piece, `KPW-Q-${t}`);
    const rows = await api('GET', `/api/inventory/items?search=${t}&kind=Stock`, admin);
    ok(rows.length >= 2, `kind=Stock rows: ${rows.length}`);
    ok(rows.every((r) => r.kind !== 'Template'), 'no template under kind=Stock');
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

  return s.results;
}
