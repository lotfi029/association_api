// association_docs#248 proofs - the five figures of «نظرة عامة»: each is the number of rows of the list it opens.
//   248.1  «عدد الأصناف»: the active items, an item with variants once; a stopped one leaves it
//   248.2  «تحت حد الطلب»: an item under it in two warehouses is one, and so is an item with two such variants
//   248.3  «أجهزة لدى الأسر»: the devices the list shows as with the families, by the warehouse that lent them
//   248.4  «استلام هذا الشهر» and «صرف هذا الشهر»: what was finished this month; no draft, no cancelled one, none of the month before
//   248.5  InventoryManager and Auditor read them; Storekeeper is 403
//   250.1  the answer is these five figures and nothing else: no value, no draft, no donation (association_docs#250)
// Run: node scripts/kproof/inv3/run.mjs overview
import { api, dayOffset, eq, ok, suite, today, userToken } from '../proofs/lib.mjs';
import { attribute, expectError, families, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const ITEMS = '/api/inventory/items';
const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues' };
const url = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 248', ...h,
});

export default async function overview(admin) {
  const s = suite('inv3-overview');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF نظرة ${t}`);
  const wh = async (code) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KO-${code}-${t}`, nameAr: `KPROOF مخزن ${code} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 248',
  })).id;
  const [a, b] = [await wh('A'), await wh('B')];
  const figures = (warehouse = null, token = admin) => api('GET', `/api/inventory/dashboard${warehouse ? `?warehouseId=${warehouse}` : ''}`, token);
  /** How many rows a list has: without a page it sends all of them. */
  const rows = async (path) => (await api('GET', path, admin)).length;
  const allItems = () => rows(`${ITEMS}?kind=Main&active=true`);
  const lowItems = () => rows(`${ITEMS}?kind=Main&active=true&belowMinimum=true`);
  const setActive = (id, isActive) => api('PUT', `${ITEMS}/${id}/active`, admin, { isActive }, [204]);

  const start = await figures();
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, g, piece, `KO-RICE-${t}`);
  const size = await attribute(admin, `KPROOF مقاس نظرة ${t}`, [['L', 'كبير'], ['S', 'صغير']]);
  const chair = (await api('POST', ITEMS, admin, {
    code: `KO-CHAIR-${t}`, nameAr: `KPROOF كرسي ${t}`, itemGroupId: g, stockUomId: piece, attributeIds: [size.id], description: null,
  })).id;
  await api('POST', `${ITEMS}/${chair}/variants`, admin, { combos: [[size.values.L], [size.values.S]] });
  const variants = (await api('GET', `${ITEMS}?templateId=${chair}`, admin)).map((v) => v.id);

  await s.proof('248.1', 'the number of items: the active ones, an item with two variants once, as many as «كل الأصناف» shows; a stopped one leaves it', async () => {
    const now = await figures();
    eq(variants.length, 2, 'the chair has two variants');
    eq(now.itemCount - start.itemCount, 2, 'the rice and the chair: two more, not four');
    eq(now.itemCount, await allItems(), 'the rows of the list');
    await setActive(rice, false);
    eq((await figures()).itemCount, now.itemCount - 1, 'a stopped item is not counted');
    await setActive(rice, true);
  });

  await s.proof('248.2', 'under «حد الطلب»: rice in two warehouses is one item, the chair by its two variants is one; as many as the ready list shows', async () => {
    const was = await figures();
    const level = (item, warehouseId, minQty) => api('PUT', `${ITEMS}/${item}/reorder-levels`, admin, { warehouseId, minQty }, [204]);
    await level(rice, a, 10);
    await level(rice, b, 4);
    for (const v of variants) await level(v, a, 2);
    const now = await figures();
    eq((await api('GET', `/api/inventory/reports/low-stock?itemIds=${rice}&itemIds=${chair}`, admin)).length, 4, 'the report has four rows of them');
    eq(now.belowMinimum - was.belowMinimum, 2, 'two items');
    eq(now.belowMinimum, await lowItems(), 'the rows of the list');
    eq((await figures(a)).belowMinimum, 2, 'the first warehouse: the rice and the chair');
    eq((await figures(b)).belowMinimum, 1, 'the second: the rice');
    await setActive(rice, false);
    eq((await figures()).belowMinimum, now.belowMinimum - 1, 'a stopped item is nobody\'s shortage');
    eq((await figures()).belowMinimum, await lowItems(), 'and the list agrees');
    await setActive(rice, true);
  });

  await s.proof('248.3', 'the devices with the families: as many as the list shows, by the warehouse that lent them; one that came back leaves', async () => {
    const [family] = await families(admin, 1);
    const bed = await plainItem(admin, `KPROOF سرير ${t}`, g, piece, `KO-BED-${t}`);
    await api('PUT', `${ITEMS}/${bed}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    const loan = await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId: family, beneficiaryId: null, warehouseId: a, productId: bed, supplierId: null, count: 3, serialNumbers: null, condition: 'Good',
      unitValue: null, purpose: 'KPROOF', periodType: 'Open', lentOn: today(), expectedReturnDate: null, receiverName: 'KPROOF مستلم',
      receiverNationalId: null, receiverPhone: null, notes: null,
    });
    const listed = (warehouse) => rows(`/api/inventory/lendable-units?status=OnLoan${warehouse ? `&warehouseId=${warehouse}` : ''}`);
    eq((await figures(a)).devicesWithFamilies, 3, 'three devices of one loan');
    eq((await figures(b)).devicesWithFamilies, 0, 'none of the other warehouse');
    const { items } = await api('GET', `/api/inventory/lendings/${loan.id}`, admin);
    await api('POST', `/api/inventory/lendings/${loan.id}/returns`, admin, {
      returnedOn: today(), returnedByName: 'KPROOF', warehouseId: a, notes: null, lines: [{ lendingItemId: items[0].id, conditionIn: 'Good', outcome: 'ToStock', note: null }],
    });
    eq((await figures(a)).devicesWithFamilies, 2, 'one came back');
    eq((await figures(a)).devicesWithFamilies, await listed(a), 'the rows of the list, in one warehouse');
    eq((await figures()).devicesWithFamilies, await listed(null), 'and in all of them');
  });

  await s.proof('248.4', 'the receipts and the issues finished this month, as many as their lists show between the first of the month and today', async () => {
    const donor = await supplier(admin, false);
    const oil = await plainItem(admin, `KPROOF زيت ${t}`, g, piece, `KO-OIL-${t}`);
    const draft = (k, h, lines) => api('POST', url(k), admin, { header: header(h), lines });
    const finish = async (k, h, lines) => {
      const d = await draft(k, h, lines);
      await api('POST', `${url(k, d.id)}/submit`, admin, {});
      return d;
    };
    const receive = (h = {}) => finish('pr', { targetWarehouseId: a, receiptKind: 'Donation', supplierId: donor, ...h }, [line(oil, 10, { rate: 5 })]);
    const issue = { sourceWarehouseId: a, issueTo: 'Internal', reason: 'KPROOF' };
    const first = `${today().slice(0, 8)}01`;
    const monthBefore = dayOffset(-Number(today().slice(8))); // its last day
    ok(monthBefore < first, `${monthBefore} is before ${first}`);
    await receive({ postingDate: monthBefore });
    await receive({ postingDate: first });
    await receive();
    const wrong = await receive();
    await api('POST', `${url('pr', wrong.id)}/cancel`, admin, { reason: 'KPROOF 248' });
    await draft('pr', { targetWarehouseId: a, receiptKind: 'Donation', supplierId: donor }, [line(oil, 1, { rate: 5 })]);
    await finish('si', issue, [line(oil, 2)]);
    await draft('si', issue, [line(oil, 1)]);
    const listed = (k, warehouse) => rows(`${url(k)}?status=Submitted&from=${first}&to=${today()}${warehouse ? `&warehouseId=${warehouse}` : ''}`);
    const now = await figures(a);
    eq(`${now.receiptsThisMonth}/${now.issuesThisMonth}`, '2/1', 'two receipts and one issue');
    eq(`${await listed('pr', a)}/${await listed('si', a)}`, '2/1', 'the rows of their lists');
    const other = await figures(b);
    eq(`${other.receiptsThisMonth}/${other.issuesThisMonth}`, '0/0', 'nothing in the other warehouse');
    const all = await figures();
    eq(`${all.receiptsThisMonth}/${all.issuesThisMonth}`, `${await listed('pr')}/${await listed('si')}`, 'all the warehouses');
  });

  await s.proof('248.5', 'InventoryManager and Auditor read the figures; «أمين المخزن» has no «نظرة عامة»', async () => {
    const mine = await figures();
    const said = (d) => [d.itemCount, d.belowMinimum, d.devicesWithFamilies, d.receiptsThisMonth, d.issuesThisMonth].join('/');
    for (const role of ['InventoryManager', 'Auditor']) {
      eq(said(await figures(null, await userToken(admin, await roleOnlyUser(admin, role, role.toLowerCase())))), said(mine), role);
    }
    await expectError('GET', '/api/inventory/dashboard', await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper')), undefined, 403);
  });

  await s.proof('250.1', 'the answer is the five figures and nothing else: no screen read the values, the drafts, the transfers and the donations', async () => {
    eq(Object.keys(await figures()).sort().join(), 'belowMinimum,devicesWithFamilies,issuesThisMonth,itemCount,receiptsThisMonth', 'its fields');
  });

  return s.results;
}
