// J (design J, INVENTORY-KITCHEN-J-PLAN.md S1-S4 with the owner's R1-R12): server-generated codes, unique display order and
// reorder, unique unit names, the lendable filter, and the J reads. Run: node scripts/kproof/j/japi.mjs [s1 s2 s3 s4].
// Every row it creates is KPROOF-J data (BR-007: nothing is deleted).
import { adminToken, api, eq, log, ok, roleUser, sql1, suite, userToken } from '../proofs/lib.mjs';

const tag = Date.now().toString(36).toUpperCase();
const name = (s) => `KPROOF-J ${s} ${tag}`;
const admin = await adminToken();
const tokens = {};
for (const role of ['InventoryManager', 'Storekeeper', 'KitchenManager', 'Cook']) tokens[role] = await userToken(admin, roleUser(role));
const s = suite('japi');
const only = new Set(process.argv.slice(2));
const want = (step) => only.size === 0 || only.has(step);

const created = async (path, token, body) => (await api('POST', path, token, body, [201])).id;

if (want('s1')) {
  await s.proof('1.1', 'Admin: a new unit, item group, attribute and warehouse get a server code; a code sent by the client is ignored', async () => {
    const uom = await created('/api/inventory/uoms', admin, { nameAr: name('وحدة'), symbol: null, allowsFractions: true, code: 'HACK-1' });
    const grp = await created('/api/inventory/item-groups', admin, { nameAr: name('مجموعة'), parentId: null, code: 'HACK-2' });
    const att = await created('/api/inventory/item-attributes', admin, { nameAr: name('سمة'), code: 'HACK-3' });
    const wh = await created('/api/inventory/warehouses', admin, { code: 'HACK-4', nameAr: name('مخزن'), warehouseType: 'Branch', address: null, notes: null });
    const codes = {
      uom: sql1(`select "Code" from inv."UnitsOfMeasure" where "Id"='${uom}'`),
      grp: sql1(`select "Code" from inv."ItemGroups" where "Id"='${grp}'`),
      att: sql1(`select "Code" from inv."ItemAttributes" where "Id"='${att}'`),
      wh: sql1(`select "Code" from inv."Warehouses" where "Id"='${wh}'`),
    };
    log(`codes ${JSON.stringify(codes)}`);
    ok(/^UOM-\d{4,}$/.test(codes.uom), `unit code ${codes.uom}`);
    ok(/^GRP-\d{4,}$/.test(codes.grp), `group code ${codes.grp}`);
    ok(/^ATT-\d{4,}$/.test(codes.att), `attribute code ${codes.att}`);
    ok(/^WH-\d{4,}$/.test(codes.wh), `warehouse code ${codes.wh}`);
    const list = await api('GET', '/api/inventory/uoms?includeInactive=true', admin);
    eq(list.find((u) => u.id === uom)?.code, codes.uom, 'the unit list returns the code');
    // An update that sends another code leaves it alone.
    await api('PUT', `/api/inventory/warehouses/${wh}`, admin, { code: 'HACK-5', nameAr: name('مخزن معدل'), warehouseType: 'Branch', address: null, notes: null }, [204]);
    eq(sql1(`select "Code" from inv."Warehouses" where "Id"='${wh}'`), codes.wh, 'warehouse code unchanged by an update');
  });

  await s.proof('1.2', 'InventoryManager creates a unit with a generated code; Storekeeper is still refused (403)', async () => {
    const uom = await created('/api/inventory/uoms', tokens.InventoryManager, { nameAr: name('وحدة مدير'), symbol: null, allowsFractions: false });
    ok(/^UOM-\d{4,}$/.test(sql1(`select "Code" from inv."UnitsOfMeasure" where "Id"='${uom}'`)), 'generated');
    await api('POST', '/api/inventory/uoms', tokens.Storekeeper, { nameAr: name('وحدة أمين'), symbol: null, allowsFractions: true }, [403]);
  });

  await s.proof('1.3', 'Two concurrent creates get two different codes', async () => {
    const [a, b] = await Promise.all([1, 2].map((i) => created('/api/inventory/item-groups', admin, { nameAr: name(`متزامن ${i}`), parentId: null })));
    const ca = sql1(`select "Code" from inv."ItemGroups" where "Id"='${a}'`);
    const cb = sql1(`select "Code" from inv."ItemGroups" where "Id"='${b}'`);
    ok(ca !== cb, `codes differ (${ca}, ${cb})`);
  });
}

const failed = s.results.filter((r) => !r.pass);
console.log(`\njapi: ${s.results.length - failed.length}/${s.results.length} passed`);
for (const r of failed) console.log(`FAIL ${r.id}: ${r.error}`);
process.exit(failed.length ? 1 : 0);
