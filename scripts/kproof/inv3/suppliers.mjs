// association_docs#246: the suppliers page - the vendors found by name or phone, the stopped ones, and the orders that wait for each.
//   246.1  the search: part of a name, or part of a phone whatever separates its digits; a wildcard is a plain letter; paged
//   246.2  active=false is the stopped ones only; stopping takes a supplier there at once, and undoing brings it back
//   246.3  a donor is never among the vendors, by its name or its phone either
//   246.4  one call says how many orders wait for each supplier, and each count is the number of rows its list shows
//   246.5  the count is for who may read the purchase orders; who asks for none, or for too many, is told
// Run: node scripts/kproof/inv3/run.mjs suppliers
import { api, eq, ok, request, suite, today, userToken } from '../proofs/lib.mjs';
import { expectError, group, plainItem, roleOnlyUser, tag, unit } from './inv3lib.mjs';

const SUPPLIERS = '/api/suppliers';
const POS = '/api/inventory/purchase-orders';
const WAITING = `${POS}/awaiting-by-supplier`;
const idsOf = (rows) => rows.map((r) => r.id).sort().join(' ');
const sameIds = (rows, ids, what) => eq(idsOf(rows), [...ids].sort().join(' '), what);

export default async function suppliers(admin) {
  const s = suite('inv3-suppliers');
  const t = tag();
  const make = async (nameAr, phone, supplierType = 'Vendor') => (await api('POST', SUPPLIERS, admin, {
    nameAr: `KPROOF ${nameAr} ${t}`, supplierType, phone, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF 246',
  })).id;
  // Digits of this run only, so another run's suppliers are never found by them.
  const digits = String(Date.now()).slice(-8);
  const written = `010 ${digits.slice(0, 4)}-${digits.slice(4)}`;
  const grain = await make('حبوب', written);
  const dairy = await make('ألبان', null);
  const idle = await make('خضار', null);
  const donor = await make('حبوب متبرع', `011${digits}`, 'DonorIndividual');
  const manager = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'im-po'));
  const keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));
  // Reads the suppliers, and holds no permission of the purchase orders.
  const sponsorships = await userToken(admin, await roleOnlyUser(admin, 'SponsorshipOfficer', 'sup-spn'));

  const vendors = (query, token = manager) => api('GET', `${SUPPLIERS}?${new URLSearchParams({ supplierType: 'Vendor', includeInactive: 'true', ...query })}`, token);

  await s.proof('246.1', 'the vendors are searched by name or phone, and what was found is paged (InventoryManager, Storekeeper)', async () => {
    for (const [who, token] of [['InventoryManager', manager], ['Storekeeper', keeper]]) {
      sameIds(await vendors({ search: `حبوب ${t}` }, token), [grain], `${who}: part of a name`);
      sameIds(await vendors({ search: `010${digits}` }, token), [grain], `${who}: the phone without its separators`);
    }
    sameIds(await vendors({ search: written }), [grain], 'the phone as it was written');
    sameIds(await vendors({ search: `  10${digits.slice(0, 7)} ` }), [grain], 'part of the phone, and the spaces around it');
    sameIds(await vendors({ search: `KPROOF لا أحد ${t}` }), [], 'nothing found');
    ok(!(await vendors({ search: '%' })).some((r) => [grain, dairy, idle].includes(r.id)), 'a wildcard is a plain letter');
    ok(!(await vendors({ search: '-' })).some((r) => [grain, dairy, idle].includes(r.id)), 'a mark alone does not find every phone');
    const page = await request('GET', `${SUPPLIERS}?${new URLSearchParams({ supplierType: 'Vendor', search: t, page: '0', pageSize: '2' })}`, { token: keeper });
    eq(`${page.status} ${page.data.length}`, '200 2', 'one page of the three');
    await api('GET', `${SUPPLIERS}?search=${'x'.repeat(101)}`, manager, undefined, [400]);
  });

  await s.proof('246.2', 'active=false is the stopped ones only, whatever includeInactive says; stopping and undoing move a supplier at once', async () => {
    const stopped = () => vendors({ search: t, active: 'false', includeInactive: 'false' });
    sameIds(await stopped(), [], 'none is stopped');
    await api('PUT', `${SUPPLIERS}/${idle}/active`, manager, { isActive: false }, [204]);
    sameIds(await stopped(), [idle], 'the stopped one');
    sameIds(await vendors({ search: t }), [grain, dairy, idle], 'the whole list keeps it');
    sameIds(await vendors({ search: t, active: 'true' }), [grain, dairy], 'active=true is the others');
    await api('PUT', `${SUPPLIERS}/${idle}/active`, manager, { isActive: true }, [204]);
    sameIds(await stopped(), [], 'and it is back');
  });

  await s.proof('246.3', 'a donor is not among the vendors, by its name or its phone either', async () => {
    ok(!(await vendors({ search: t })).some((r) => r.id === donor), 'by its name');
    ok(!(await vendors({ search: digits })).some((r) => r.id === donor), 'by its phone');
    sameIds(await vendors({ search: `011${digits}`, supplierType: 'Donor' }), [donor], 'it is among the donors');
  });

  // Grain: a draft, a confirmed, a partly received, a wholly received and a cancelled order; two wait. Dairy: one, in another warehouse.
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const rice = await plainItem(admin, `KPROOF أرز موردين ${t}`, await group(admin, 'مواد غذائية'), piece);
  const warehouse = async (name) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: null, nameAr: `KPROOF ${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF 246',
  })).id;
  const main = await warehouse('مخزن موردين');
  const other = await warehouse('مخزن موردين آخر');
  const order = async (supplierId, warehouseId, { confirmed = true, arrived = 0 } = {}) => {
    const { id } = await api('POST', POS, manager, { warehouseId, supplierId, notes: 'KPROOF 246' });
    const { id: lineId } = await api('POST', `${POS}/${id}/lines`, manager, { productId: rice, quantity: 4, notes: null });
    if (confirmed) await api('PUT', `${POS}/${id}/send`, manager, {}, [204]);
    if (!arrived) return id;
    const receipt = await api('POST', '/api/inventory/purchase-receipts', manager, {
      header: {
        postingDate: today(), sourceWarehouseId: null, targetWarehouseId: warehouseId, receiptKind: 'Purchase', supplierId, issueTo: null,
        familyId: null, beneficiaryId: null, purchaseOrderId: id, reason: null, referenceNumber: null, notes: 'KPROOF 246',
      },
      lines: [{
        itemId: rice, uomId: null, qty: arrived, rate: 5, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: lineId,
        serialNumbers: null, autoNumber: false, unitIds: null, notes: null,
      }],
    });
    await api('POST', `/api/inventory/purchase-receipts/${receipt.id}/submit`, manager, {});
    return id;
  };
  await order(grain, main, { confirmed: false });
  await order(grain, main);
  await order(grain, main, { arrived: 1 });
  await order(grain, main, { arrived: 4 });
  const cancelled = await order(grain, main);
  await api('PUT', `${POS}/${cancelled}/cancel`, manager, { reason: 'KPROOF' }, [204]);
  await order(dairy, other);

  const asked = (ids) => `${WAITING}?${ids.map((id) => `supplierIds=${id}`).join('&')}`;
  await s.proof('246.4', 'one call says how many orders wait for each supplier: as many as its list shows (Admin, InventoryManager, Storekeeper)', async () => {
    for (const [who, token] of [['Admin', admin], ['InventoryManager', manager], ['Storekeeper', keeper]]) {
      const counts = Object.fromEntries((await api('GET', asked([grain, dairy, idle]), token)).map((r) => [r.supplierId, r.count]));
      eq(`${counts[grain]} ${counts[dairy]} ${counts[idle]}`, '2 1 undefined', `${who}: one with no order that waits has no row`);
      for (const id of [grain, dairy]) {
        const rows = await api('GET', `${POS}?${new URLSearchParams({ kind: 'All', awaitingReceipt: 'true', supplierId: id })}`, token);
        eq(rows.length, counts[id], `${who}: the list it opens`);
      }
    }
    eq((await api('GET', asked([dairy]), manager)).length, 1, 'only the suppliers that were asked for');
  });

  await s.proof('246.5', 'the count needs Inventory.PurchaseOrders.View; asking for no supplier, or for more than 100, is 400', async () => {
    ok((await vendors({ search: t }, sponsorships)).length > 0, 'SponsorshipOfficer reads the suppliers');
    await expectError('GET', asked([grain]), sponsorships, undefined, 403);
    await api('GET', WAITING, manager, undefined, [400]);
    await api('GET', asked(Array.from({ length: 101 }, () => grain)), manager, undefined, [400]);
  });

  return s.results;
}
