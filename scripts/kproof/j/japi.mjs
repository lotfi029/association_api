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

if (want('s2')) {
  await s.proof('2.1', 'A new unit takes max + 1; a taken order on create and on edit → 409 Lookup.SortOrderTaken with the Arabic message', async () => {
    const max = Number(sql1(`select coalesce(max("SortOrder"),0) from inv."UnitsOfMeasure"`));
    const a = await created('/api/inventory/uoms', admin, { nameAr: name('ترتيب أ'), symbol: null, allowsFractions: true });
    eq(Number(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${a}'`)), max + 1, 'max + 1');
    const r = await api('POST', '/api/inventory/uoms', admin, { nameAr: name('ترتيب ب'), symbol: null, allowsFractions: true, sortOrder: max + 1 }, [409]);
    eq(r.title, 'Lookup.SortOrderTaken', 'code');
    ok(r.detail.includes(`الترتيب ${max + 1} مستخدم في`), `Arabic detail: ${r.detail}`);
    const b = await created('/api/inventory/uoms', admin, { nameAr: name('ترتيب ج'), symbol: null, allowsFractions: true });
    const e = await api('PUT', `/api/inventory/uoms/${b}`, admin, { nameAr: name('ترتيب ج'), symbol: null, allowsFractions: true, sortOrder: max + 1 }, [409]);
    eq(e.title, 'Lookup.SortOrderTaken', 'edit code');
  });

  await s.proof('2.2', 'Reorder swaps two units in one transaction (deferred constraint) → 204, the swap is in the database', async () => {
    const x = await created('/api/inventory/uoms', admin, { nameAr: name('تبديل س'), symbol: null, allowsFractions: true });
    const y = await created('/api/inventory/uoms', admin, { nameAr: name('تبديل ص'), symbol: null, allowsFractions: true });
    const ox = Number(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${x}'`));
    const oy = Number(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${y}'`));
    await api('PUT', '/api/inventory/uoms/reorder', admin, [{ id: x, sortOrder: oy }, { id: y, sortOrder: ox }], [204]);
    eq(Number(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${x}'`)), oy, 'x took y');
    eq(Number(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${y}'`)), ox, 'y took x');
    log(`swap ${ox}<->${oy}`);
  });

  await s.proof('2.3', 'A reorder onto a row it does not name fails at COMMIT → 409 Lookup.SortOrderTaken (deferred constraint, mapped by name); nothing changed', async () => {
    const x = await created('/api/inventory/uoms', admin, { nameAr: name('تعارض س'), symbol: null, allowsFractions: true });
    const other = sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"<>'${x}' order by "SortOrder" limit 1`);
    const before = sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${x}'`);
    const r = await api('PUT', '/api/inventory/uoms/reorder', admin, [{ id: x, sortOrder: Number(other) }], [409]);
    eq(r.title, 'Lookup.SortOrderTaken', 'commit-time code');
    eq(sql1(`select "SortOrder" from inv."UnitsOfMeasure" where "Id"='${x}'`), before, 'rolled back');
  });

  await s.proof('2.4', 'Ten concurrent group creates under one parent all succeed with distinct orders (advisory key)', async () => {
    const parent = await created('/api/inventory/item-groups', admin, { nameAr: name('أب'), parentId: null });
    const ids = await Promise.all([...Array(10).keys()].map((i) => created('/api/inventory/item-groups', admin, { nameAr: name(`ابن ${i}`), parentId: parent })));
    const orders = sql1(`select string_agg("SortOrder"::text, ',' order by "SortOrder") from inv."ItemGroups" where "ParentId"='${parent}'`);
    eq(orders, '1,2,3,4,5,6,7,8,9,10', 'orders 1..10');
    eq(ids.length, 10, 'ten created');
  });

  await s.proof('2.5', 'Groups: a child order is per parent (two parents may both hold 1); reorder across parents → 400 Lookup.ReorderScope; Storekeeper → 403', async () => {
    const p1 = await created('/api/inventory/item-groups', admin, { nameAr: name('أب ١'), parentId: null });
    const p2 = await created('/api/inventory/item-groups', admin, { nameAr: name('أب ٢'), parentId: null });
    const c1 = await created('/api/inventory/item-groups', admin, { nameAr: name('ابن ١'), parentId: p1 });
    const c2 = await created('/api/inventory/item-groups', admin, { nameAr: name('ابن ٢'), parentId: p2 });
    eq(sql1(`select "SortOrder" from inv."ItemGroups" where "Id"='${c1}'`), sql1(`select "SortOrder" from inv."ItemGroups" where "Id"='${c2}'`), 'both 1');
    const r = await api('PUT', '/api/inventory/item-groups/reorder', admin, [{ id: c1, sortOrder: 2 }, { id: c2, sortOrder: 1 }], [400]);
    eq(r.title, 'Lookup.ReorderScope', 'scope');
    await api('PUT', '/api/inventory/item-groups/reorder', tokens.Storekeeper, [{ id: c1, sortOrder: 1 }], [403]);
    const list = await api('GET', '/api/inventory/item-groups', admin);
    ok(list.find((g) => g.id === c1)?.sortOrder === 1, 'list returns sortOrder');
  });

  await s.proof('2.6', 'Attributes and their values: a value order is per attribute, 0 = max + 1, taken → 409, values reorder → 204', async () => {
    const att = await created('/api/inventory/item-attributes', admin, { nameAr: name('مقاس') });
    const v1 = await created(`/api/inventory/item-attributes/${att}/values`, admin, { value: 'صغير', code: `S${tag}`.slice(0, 20), sortOrder: 0 });
    const v2 = await created(`/api/inventory/item-attributes/${att}/values`, admin, { value: 'كبير', code: `L${tag}`.slice(0, 20), sortOrder: 0 });
    eq(sql1(`select string_agg("SortOrder"::text, ',' order by "SortOrder") from inv."ItemAttributeValues" where "AttributeId"='${att}'`), '1,2', 'values 1,2');
    const r = await api('POST', `/api/inventory/item-attributes/${att}/values`, admin, { value: 'وسط', code: `M${tag}`.slice(0, 20), sortOrder: 1 }, [409]);
    eq(r.title, 'Lookup.SortOrderTaken', 'value taken');
    await api('PUT', `/api/inventory/item-attributes/${att}/values/reorder`, admin, [{ id: v1, sortOrder: 2 }, { id: v2, sortOrder: 1 }], [204]);
    eq(sql1(`select "Value" from inv."ItemAttributeValues" where "AttributeId"='${att}' and "SortOrder"=1`), 'كبير', 'swapped');
    const att2 = await created('/api/inventory/item-attributes', admin, { nameAr: name('لون') });
    ok(Number(sql1(`select "SortOrder" from inv."ItemAttributes" where "Id"='${att2}'`)) > Number(sql1(`select "SortOrder" from inv."ItemAttributes" where "Id"='${att}'`)), 'attribute max + 1');
  });
}

if (want('s3')) {
  await s.proof('3.1', 'A unit name taken after trimming / folding spaces and case → 409 UnitOfMeasure.NameTaken (create and edit, Arabic message)', async () => {
    const n = name('وحدة فريدة');
    const a = await created('/api/inventory/uoms', admin, { nameAr: n, symbol: null, allowsFractions: true });
    const r = await api('POST', '/api/inventory/uoms', admin, { nameAr: `  ${n.replace(/ /g, '   ')}  `, symbol: null, allowsFractions: true }, [409]);
    eq(r.title, 'UnitOfMeasure.NameTaken', 'create code');
    eq(r.detail, 'توجد وحدة قياس بهذا الاسم.', 'Arabic detail');
    const b = await created('/api/inventory/uoms', admin, { nameAr: name('وحدة أخرى'), symbol: null, allowsFractions: true });
    const e = await api('PUT', `/api/inventory/uoms/${b}`, admin, { nameAr: n.toLowerCase(), symbol: null, allowsFractions: true }, [409]);
    eq(e.title, 'UnitOfMeasure.NameTaken', 'edit code');
    await api('PUT', `/api/inventory/uoms/${a}`, admin, { nameAr: n, symbol: 'x', allowsFractions: true }, [204]); // its own name is fine
  });

  await s.proof('3.2', 'Lendable: PUT /items/{id}/lendable sets it, the detail shows it, ?lendable=true lists it; the item list carries isLendable', async () => {
    const grp = sql1(`select "Id" from inv."ItemGroups" where "IsActive" order by "CreatedAtUtc" limit 1`);
    const uom = sql1(`select "Id" from inv."UnitsOfMeasure" where "IsActive" and not "AllowsFractions" order by "CreatedAtUtc" limit 1`);
    const item = await created('/api/inventory/items', admin, { code: null, nameAr: name('كرسي متحرك'), itemGroupId: grp, stockUomId: uom, isTemplate: false, attributeIds: null, description: null });
    let d = await api('GET', `/api/inventory/items/${item}`, admin);
    eq(d.item.isLendable, false, 'default not lendable');
    await api('PUT', `/api/inventory/items/${item}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);
    d = await api('GET', `/api/inventory/items/${item}`, admin);
    eq(d.item.isLendable, true, 'now lendable');
    eq(d.lendableLocked, false, 'not locked (no units, no ledger)');
    const list = await api('GET', `/api/inventory/items?lendable=true&search=${encodeURIComponent('كرسي متحرك ' + tag)}`, admin);
    ok(list.some((i) => i.id === item && i.isLendable === true), 'listed by ?lendable=true');
    const none = await api('GET', `/api/inventory/items?lendable=false&search=${encodeURIComponent('كرسي متحرك ' + tag)}`, admin);
    ok(!none.some((i) => i.id === item), 'not in ?lendable=false');
  });
}

const failed = s.results.filter((r) => !r.pass);
console.log(`\njapi: ${s.results.length - failed.length}/${s.results.length} passed`);
for (const r of failed) console.log(`FAIL ${r.id}: ${r.error}`);
process.exit(failed.length ? 1 : 0);
