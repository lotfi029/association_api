// association_docs#249: prices and values go only to a person who holds Inventory.Reports.View («مدير المخزون»); «أمين المخزن» gets them
// empty, never 0: stock documents, their preview, a family's issues, devices, retirement requests, the stock reports, the dashboard and
// the last price in the supplier catalogue.
// A person who may edit a draft receipt or opening balance sees its prices until it is done, and a save never wipes a hidden one.
// Run: node scripts/kproof/inv3/run.mjs prices
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, ok, suite, today, userToken } from '../proofs/lib.mjs';
import { expectError, families, group, plainItem, roleOnlyUser, supplier, tag, unit } from './inv3lib.mjs';

const R = { ob: 'opening-balances', pr: 'purchase-receipts', si: 'stock-issues' };
const url = (k, id = '') => `/api/inventory/${R[k]}${id ? `/${id}` : ''}`;
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF 249', ...h,
});
/** The named fields of a row as one text; an empty one is «-», so 0 and empty never look the same. */
const read = (row, ...fields) => fields.map((f) => row[f] ?? '-').join(' ');
const LINE = ['rate', 'valuationRate', 'amount'];
const EFFECT = ['rateBefore', 'rateAfter', 'valueBefore', 'valueChange', 'valueAfter'];
const LEDGER = ['incomingRate', 'valuationRate', 'valueDifference', 'valueAfter'];

export default async function prices(admin) {
  const s = suite('inv3-prices');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const g = await group(admin, `KPROOF أسعار ${t}`);
  const main = (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KPX-M-${t}`, nameAr: `KPROOF مخزن الأسعار ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 249',
  })).id;
  const rice = await plainItem(admin, `KPROOF أرز ${t}`, g, piece, `KPX-RICE-${t}`);
  const oil = await plainItem(admin, `KPROOF زيت ${t}`, g, piece, `KPX-OIL-${t}`);
  const donor = await supplier(admin, false);
  const vendor = await supplier(admin, true);
  const [family] = await families(admin, 1);
  const sk = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
  const im = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'inventorymanager'));
  /** A person whose one role holds exactly these permissions. */
  const holder = async (key, permissions) => {
    const name = `KproofPrices${key}`;
    const role = (await api('GET', '/api/roles', admin)).find((r) => r.name === name)
      ?? (await api('POST', '/api/roles', admin, { name, nameAr: `KPROOF أسعار ${key}`, description: 'KPROOF 249' }, [201]));
    await api('PUT', `/api/roles/${role.id}/permissions`, admin, { permissions });
    return userToken(admin, await roleOnlyUser(admin, name, `prices-${key.toLowerCase()}`));
  };
  const draft = (k, token, h, lines) => api('POST', url(k), token, { header: header(h), lines });
  const finish = async (k, d, token) => { await api('POST', `${url(k, d.id)}/submit`, token, {}); return d; };
  const detail = (k, d, token) => api('GET', url(k, d.id), token);
  const preview = (k, d, token) => api('GET', `${url(k, d.id)}/preview`, token);

  // Yesterday 50 rice at 10 and 20 oil at 5.
  await finish('ob', await draft('ob', im, { targetWarehouseId: main, postingDate: dayOffset(-1) }, [line(rice, 50, { rate: 10 }), line(oil, 20, { rate: 5 })]), im);
  const receipt = await draft('pr', sk, { targetWarehouseId: main, receiptKind: 'Donation', supplierId: donor }, [line(rice, 2, { rate: 7 })]);

  await s.proof('249.1', 'a draft receipt: who may edit it sees the price typed on it, and saving it back keeps the price; who only views it does not', async () => {
    const mine = await detail('pr', receipt, sk);
    ok(mine.allowedActions.includes('edit'), 'the storekeeper may edit it');
    eq(read(mine.lines[0], 'rate'), '7', 'the storekeeper sees the price of the draft');
    await api('PUT', `${url('pr', receipt.id)}/lines`, sk, { lines: [line(rice, 2, { rate: mine.lines[0].rate, notes: 'KPROOF' })] });
    eq(read((await detail('pr', receipt, im)).lines[0], 'rate'), '7', 'the price after the save');
    const viewer = await holder('Viewer', ['Inventory.StockEntries.View']);
    const seen = await detail('pr', receipt, viewer);
    eq(read(seen.lines[0], 'qty', 'rate'), '2 -', 'StockEntries.View alone: the quantity, no price');
    eq(read(seen.header, 'totalValue'), '-', 'and no total');
  });

  await s.proof('249.2', 'the effect of a draft: quantities for both, values only for «مدير المخزون»', async () => {
    const [hidden] = (await preview('pr', receipt, sk)).rows;
    eq(read(hidden, 'qtyBefore', 'qtyChange', 'qtyAfter', ...EFFECT), '50 2 52 - - - - -', 'Storekeeper');
    const [shown] = (await preview('pr', receipt, im)).rows;
    eq(read(shown, 'qtyAfter', 'rateBefore', 'valueBefore', 'valueChange', 'valueAfter'), '52 10 500 14 514', 'InventoryManager');
  });

  await s.proof('249.3', 'once the receipt is done its prices are empty for «أمين المخزن»: the document by both addresses, the lists, the effect', async () => {
    await finish('pr', receipt, sk);
    for (const path of [url('pr', receipt.id), `/api/inventory/documents/${receipt.id}`]) {
      const hidden = await api('GET', path, sk);
      eq(read(hidden.lines[0], 'qty', ...LINE), '2 - - -', `Storekeeper ${path}: the line`);
      eq(read(hidden.header, 'totalValue'), '-', `Storekeeper ${path}: the total`);
      const shown = await api('GET', path, im);
      eq(read(shown.lines[0], 'qty', ...LINE), '2 7 7 14', `InventoryManager ${path}: the line`);
      eq(read(shown.header, 'totalValue'), '14', `InventoryManager ${path}: the total`);
    }
    for (const list of [url('pr'), '/api/inventory/documents']) {
      const row = async (token) => (await api('GET', `${list}?warehouseId=${main}`, token)).find((r) => r.id === receipt.id);
      eq(read(await row(sk), 'totalValue'), '-', `Storekeeper ${list}`);
      eq(read(await row(im), 'totalValue'), '14', `InventoryManager ${list}`);
    }
    eq(read((await preview('pr', receipt, sk)).rows[0], 'qtyBefore', 'qtyAfter', ...EFFECT), '50 52 - - - - -', 'Storekeeper: what it did');
    eq(read((await preview('pr', receipt, im)).rows[0], 'qtyAfter', 'valueBefore', 'valueChange', 'valueAfter'), '52 500 14 514', 'InventoryManager: what it did');
  });

  await s.proof('249.4', 'an opening balance: a person who may write it, without Reports.View, sees its prices until it is done', async () => {
    const opener = await holder('Opener', ['Inventory.OpeningBalances.View', 'Inventory.OpeningBalances.Create', 'Inventory.OpeningBalances.Submit', 'Inventory.Warehouses.View', 'Inventory.Products.View']);
    const salt = await plainItem(admin, `KPROOF ملح ${t}`, g, piece, `KPX-SALT-${t}`);
    const ob = await draft('ob', opener, { targetWarehouseId: main }, [line(salt, 4, { rate: 3 })]);
    eq(read((await detail('ob', ob, opener)).lines[0], 'rate'), '3', 'the draft');
    await finish('ob', ob, opener);
    const done = await detail('ob', ob, opener);
    eq(read(done.lines[0], 'qty', ...LINE), '4 - - -', 'once done');
    eq(read(done.header, 'totalValue'), '-', 'and its total');
    eq(read((await detail('ob', ob, im)).lines[0], ...LINE), '3 3 12', 'InventoryManager');
  });

  await s.proof('249.5', 'saving a draft keeps a price the person was not shown, whatever else they change', async () => {
    const issue = await draft('si', admin, { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF' }, [line(rice, 3, { rate: 9 }), line(oil, 1)]);
    const hidden = await detail('si', issue, sk);
    eq(hidden.lines.map((l) => read(l, 'qty', 'rate')).join(' | '), '3 - | 1 -', 'the storekeeper is not shown it');
    await api('PUT', `${url('si', issue.id)}/lines`, sk, { lines: [line(oil, 2), line(rice, 5)] });
    const kept = await detail('si', issue, admin);
    eq(kept.lines.map((l) => read(l, 'qty', 'rate')).join(' | '), '2 - | 5 9', 'the order and the quantities changed, the price stayed');
    await api('DELETE', url('si', issue.id), admin);
  });

  await s.proof('249.6', "a family's issues: the value only for «مدير المخزون»", async () => {
    const issue = await finish('si', await draft('si', sk, { sourceWarehouseId: main, issueTo: 'Family', familyId: family }, [line(oil, 4)]), sk);
    const row = async (token) => (await api('GET', `/api/inventory/families/${family}/issues`, token)).find((r) => r.id === issue.id);
    eq(read(await row(sk), 'qty', 'value'), '-4 -', 'Storekeeper');
    eq(read(await row(im), 'qty', 'value'), '-4 -20', 'InventoryManager');
  });

  await s.proof('249.7', 'the ledger and the balances: quantities for both, values only for «مدير المخزون», and the export only for who sees them', async () => {
    const ledger = `/api/inventory/reports/stock-ledger?itemId=${rice}&from=${today()}`;
    const hidden = await api('GET', ledger, sk);
    eq(read(hidden, 'openingQty', 'openingValue'), '50 -', 'Storekeeper: the opening');
    eq(read(hidden.rows[0], 'qty', 'qtyAfter', ...LEDGER), '2 52 - - - -', 'Storekeeper: the row');
    const shown = await api('GET', ledger, im);
    eq(read(shown, 'openingQty', 'openingValue'), '50 500', 'InventoryManager: the opening');
    eq(read(shown.rows[0], 'qtyAfter', 'incomingRate', 'valueDifference', 'valueAfter'), '52 7 14 514', 'InventoryManager: the row');

    const rows = (groupBy, token, more = '') => api('GET', `/api/inventory/reports/stock-balance?warehouseId=${main}&groupBy=${groupBy}${more}`, token);
    for (const groupBy of ['item', 'template', 'group', 'warehouse']) {
      const none = await rows(groupBy, sk);
      eq(read(none, 'totalValue'), '-', `Storekeeper by ${groupBy}: the total`);
      ok(none.rows.length > 0 && none.rows.every((r) => read(r, 'value', 'rate') === '- -'), `Storekeeper by ${groupBy}: the rows`);
    }
    // rice 514, oil 16 × 5, salt 4 × 3
    const all = await rows('item', im);
    eq(read(all, 'totalValue'), '606', 'InventoryManager: the total');
    eq(read(all.rows.find((r) => r.id === rice), 'qty', 'value'), '52 514', 'InventoryManager: the rice');
    const order = async (token, sort) => (await rows('item', token, `&sort=${sort}`)).rows.map((r) => r.id).join();
    eq(await order(sk, 'value'), await order(sk, '-value'), 'a sort by value tells the storekeeper nothing');

    // Reports.Export brings Reports.View with it, and a denial of View takes both: nobody exports without the values.
    const balance = `/api/inventory/reports/stock-balance?warehouseId=${main}`;
    for (const report of [balance, ledger]) await expectError('GET', `${report}&format=csv`, sk, undefined, 403, 'Report.ExportNotPermitted');
    const res = await fetch(`${API_URL}${balance}&format=csv`, { headers: { Authorization: `Bearer ${im}` } });
    eq(res.status, 200, 'InventoryManager: the export');
    const cells = (await res.text()).split('\n').map((l) => l.split(',')).find((c) => c[0] === `KPX-RICE-${t}`);
    eq(cells.slice(2, 4).map(Number).join(' '), '52 514', 'the exported rice: quantity, value');
  });

  await s.proof('249.8', 'devices and retirement requests: no value for «أمين المخزن»', async () => {
    const chair = await plainItem(admin, `KPROOF كرسي ${t}`, g, piece, `KPX-CHAIR-${t}`);
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    const { ids } = await api('POST', '/api/inventory/lendable-units/register', sk, {
      productId: chair, warehouseId: main, count: 3, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 300,
    });
    const request = async (unitIds) => { const r = await api('POST', '/api/inventory/retirement-requests', sk, { warehouseId: main, reason: 'Damaged', details: 'KPROOF', disposalMethod: null, unitIds, lines: null }); return r.id ?? r; };
    const two = await request(ids.slice(0, 2));
    const one = await request(ids.slice(2));
    for (const [who, token, value, twice] of [['Storekeeper', sk, '-', '-'], ['InventoryManager', im, '300', '600']]) {
      const units = await api('GET', `/api/inventory/lendable-units?productId=${chair}`, token);
      eq(units.map((u) => read(u, 'unitValue')).join(), [value, value, value].join(), `${who}: the devices`);
      eq((await api('GET', `/api/inventory/items/${chair}/lending/units`, token)).map((u) => read(u, 'unitValue')).join(), [value, value, value].join(), `${who}: the devices of the item`);
      eq(read((await api('GET', `/api/inventory/lendable-units/${ids[0]}`, token)).unit, 'unitValue'), value, `${who}: a device`);
      eq(read((await api('GET', `/api/inventory/items/${chair}/lending/overview`, token)).header, 'totalValue'), who === 'Storekeeper' ? '-' : '900', `${who}: the item's devices`);
      eq(read((await api('GET', `/api/inventory/retirement-requests?warehouseId=${main}`, token)).find((r) => r.id === two), 'totalValue'), twice, `${who}: the request in the list`);
      const asked = await api('GET', `/api/inventory/retirement-requests/${two}`, token);
      eq(read(asked.request, 'totalValue'), twice, `${who}: the request`);
      eq(asked.lines.map((l) => read(l, 'unitValueSnapshot')).join(), [value, value].join(), `${who}: its lines`);
    }
    const order = async (token, sort) => (await api('GET', `/api/inventory/retirement-requests?warehouseId=${main}&sort=${sort}`, token)).map((r) => r.id).join();
    eq(await order(im, 'value'), [one, two].join(), 'InventoryManager: the cheap one first');
    eq(await order(sk, 'value'), await order(sk, '-value'), 'a sort by value tells the storekeeper nothing');
  });

  await s.proof('249.9', 'the dashboard: the same counts for everyone who opens it, and a value for nobody (association_docs#250)', async () => {
    const boardOnly = await holder('Board', ['Inventory.Dashboard.View']);
    const board = await api('GET', `/api/inventory/dashboard?warehouseId=${main}`, boardOnly);
    eq(JSON.stringify(board), JSON.stringify(await api('GET', `/api/inventory/dashboard?warehouseId=${main}`, im)), 'Dashboard.View alone, and InventoryManager');
    eq(Object.keys(board).filter((k) => /value/i.test(k)).join(), '', 'no value in it');
  });

  await s.proof('249.10', "a purchase order's money keeps its rule: «أمين المخزن» reads the same estimate as «مدير المخزون»", async () => {
    const po = (await api('POST', '/api/inventory/purchase-orders', im, { warehouseId: main, supplierId: vendor, notes: 'KPROOF 249' })).id;
    await api('POST', `/api/inventory/purchase-orders/${po}/lines`, im, { purchaseOrderId: po, productId: rice, quantity: 3, notes: null });
    const estimate = async (token) => read((await api('GET', `/api/inventory/purchase-orders/${po}`, token)).lines[0], 'estimatedUnitCost');
    ok((await estimate(im)) !== '-', 'the item has an estimate');
    eq(await estimate(sk), await estimate(im), 'the estimate');
  });

  const link = (token, supplierId, productId, over = {}) => api('POST', '/api/supplier-products', token, {
    supplierId, productId, supplierSku: null, lastKnownUnitValue: null, notes: 'KPROOF 249', ...over,
  }, [201]);
  /** The link of the vendor and an item, by either address: the supplier's items, or the item's suppliers. */
  const ofSupplier = async (itemId, token) => (await api('GET', `/api/suppliers/${vendor}/products`, token)).find((l) => l.productId === itemId);
  const ofItem = async (itemId, token) => (await api('GET', `/api/supplier-products/by-product/${itemId}`, token)).find((l) => l.supplierId === vendor);

  await s.proof('249.11', "the last price of a supplier: a supplier's items and an item's suppliers send it to «مدير المخزون» only", async () => {
    const tea = await plainItem(admin, `KPROOF شاي ${t}`, g, piece, `KPX-TEA-${t}`);
    await link(im, vendor, tea, { lastKnownUnitValue: 12.5, supplierSku: 'KPX-1' });
    for (const [where, one] of [["a supplier's items", ofSupplier], ["an item's suppliers", ofItem]]) {
      eq(read(await one(tea, sk), 'supplierSku', 'lastKnownUnitValue'), 'KPX-1 -', `Storekeeper: ${where}`);
      eq(read(await one(tea, im), 'supplierSku', 'lastKnownUnitValue'), 'KPX-1 12.5', `InventoryManager: ${where}`);
    }
  });

  await s.proof('249.12', 'who may link and is not sent the price: making it the preferred one, unlinking and linking again keep the price', async () => {
    const linker = await holder('Linker', ['View', 'Link', 'Unlink', 'SetPreferred'].map((a) => `Inventory.SupplierProducts.${a}`));
    const sugar = await plainItem(admin, `KPROOF سكر ${t}`, g, piece, `KPX-SUGAR-${t}`);
    const price = async () => read(await ofItem(sugar, im), 'lastKnownUnitValue');
    const first = await link(im, vendor, sugar, { lastKnownUnitValue: 20 });
    await api('PUT', `/api/supplier-products/${first.id}/preferred`, linker, {}, [204]);
    eq(read(await ofItem(sugar, linker), 'isPreferred', 'lastKnownUnitValue'), 'true -', 'the linker: preferred, and no price');
    eq(await price(), '20', 'the price once it is the preferred one');
    await api('DELETE', `/api/supplier-products/${first.id}`, linker, undefined, [204]);
    const second = await link(linker, vendor, sugar);
    eq(read(await ofItem(sugar, linker), 'isPreferred', 'lastKnownUnitValue'), 'false -', 'the linker: linked again, and no price');
    eq(await price(), '20', 'linked again with no price: the stored one stays');
    await api('DELETE', `/api/supplier-products/${second.id}`, linker, undefined, [204]);
    await link(linker, vendor, sugar, { lastKnownUnitValue: 22 });
    eq(await price(), '22', 'a price that is sent takes its place');
    const flour = await plainItem(admin, `KPROOF دقيق ${t}`, g, piece, `KPX-FLOUR-${t}`);
    await link(linker, vendor, flour);
    eq(read(await ofItem(flour, im), 'lastKnownUnitValue'), '-', 'a pair that never had one has none, and not 0');
  });

  await s.proof('249.13', 'who is sent the price drops a wrong one by unlinking and linking again with none, and it never comes back', async () => {
    const linker = await holder('Linker', ['View', 'Link', 'Unlink', 'SetPreferred'].map((a) => `Inventory.SupplierProducts.${a}`));
    const honey = await plainItem(admin, `KPROOF عسل ${t}`, g, piece, `KPX-HONEY-${t}`);
    const price = async () => read(await ofItem(honey, im), 'lastKnownUnitValue');
    const wrong = await link(im, vendor, honey, { lastKnownUnitValue: 900 });
    eq(await price(), '900', 'the wrong price');
    await api('DELETE', `/api/supplier-products/${wrong.id}`, im, undefined, [204]);
    const clean = await link(im, vendor, honey);
    eq(await price(), '-', 'InventoryManager: linked again with no price, it has none');
    await api('DELETE', `/api/supplier-products/${clean.id}`, linker, undefined, [204]);
    await link(linker, vendor, honey);
    eq(await price(), '-', 'the linker: the last link had no price, so the one before it stays dropped');
  });

  return s.results;
}
