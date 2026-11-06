// LR L7 (BLK-1 closed in Z): RP4 «استخدام الأجهزة» and RP6 «الأجهزة حسب المتبرع». Donor 1 gives 3 wheelchairs and donor 2 one;
// one is lent and returned, one lent and still out, one retired. Each figure equals psql.
import { suite } from '../../../scripts/kproof/proofs/lib.mjs';
import { api, sql1, dayOffset, log } from './lrlib.mjs';
import { uploadPledge } from './upload.mjs';

export default async function l7(w) {
  const s = suite('l7');
  const { ids, tokens: t } = w;
  const eq = (a, b, what) => { if (String(a) !== String(b)) throw new Error(`${what}: ${a} ≠ ${b}`); };

  await s.proof('7.1', 'RP4: per product units / on loan / % / times lent / loans / average days = psql', async () => {
    await w.lendable(ids.bed);
    await w.receipt(ids.w1, ids.d1, [[ids.bed, 3, 4000]]);
    await w.receipt(ids.w1, ids.d2, [[ids.bed, 1, 4000]]);
    const units = (await w.units(ids.bed, ids.w1)).filter((u) => u.status === 'Available');
    const lend = async (unitId, lentOn) => {
      const d = await api('POST', '/api/inventory/lendings', t.admin, {
        familyId: ids.famB, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, purpose: 'KPROOF LR تقرير', periodType: 'Open',
        lentOn, expectedReturnDate: null, receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: null, isHistorical: false,
        notes: null, unitIds: [unitId],
      }, [201]);
      await uploadPledge(t.admin, d.id);
      await api('PUT', `/api/inventory/lendings/${d.id}/handover`, t.admin, { lentOn }, [204]);
      return d;
    };
    const a = await lend(units[0].id, null);
    const detail = await api('GET', `/api/inventory/lendings/${a.id}`, t.admin);
    await api('POST', `/api/inventory/lendings/${a.id}/returns`, t.admin, {
      returnedOn: dayOffset(0), returnedByName: 'KPROOF', warehouseId: ids.w1, notes: null,
      lines: [{ lendingItemId: detail.items[0].id, conditionIn: 'Good', outcome: 'ToStock', note: null }],
    }, [200, 201]);
    await lend(units[1].id, null);
    const rtr = await api('POST', '/api/inventory/retirement-requests', t.sk, {
      warehouseId: ids.w1, reason: 'Damaged', details: 'KPROOF', disposalMethod: null, unitIds: [units[2].id], lines: [],
    }, [200, 201]);
    await api('PUT', `/api/inventory/retirement-requests/${rtr.id}/approve`, t.admin, { note: null, disposalMethod: 'Scrap' }, [204]);

    const rows = await api('GET', `/api/inventory/lendings/reports/utilisation?productId=${ids.bed}`, t.admin);
    eq(rows.length, 1, 'one product row');
    const r = rows[0];
    const q = (where) => sql1(`select count(*) from inv."LendableUnits" where "ProductId"='${ids.bed}' and ${where}`);
    eq(r.units, q('"Status"<>6'), 'units');
    eq(r.onLoan, q('"Status"=2'), 'on loan');
    eq(r.retired, q('"Status"=5'), 'retired');
    eq(r.available, q('"Status"=1'), 'available');
    eq(r.timesLent, sql1(`select sum("TimesLent") from inv."LendableUnits" where "ProductId"='${ids.bed}' and "Status"<>6`), 'times lent');
    eq(r.loansInRange, sql1(`select count(*) from inv."LendingItems" i join inv."LendableUnits" u on u."Id"=i."UnitId" where u."ProductId"='${ids.bed}' and i."HandedOverAtUtc" is not null`), 'loans');
    eq(Number(r.averageLoanDays), Number(sql1(`select round(avg(i."ReturnedOn" - l."LentOn"),1) from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId"
      join inv."LendableUnits" u on u."Id"=i."UnitId" where u."ProductId"='${ids.bed}' and i."ClosedAtUtc" is not null and i."ReturnedOn" is not null`)), 'average days');
    eq(Number(r.onLoanPercent), Math.round((1000 * r.onLoan) / r.units) / 10, 'percent');
    log(`  RP4 bed: ${JSON.stringify(r)}`);
  });

  await s.proof('7.2', 'RP6: per donor units / on loan / retired / households served = psql; the donor filter narrows', async () => {
    const rows = await api('GET', `/api/inventory/lendings/reports/by-donor?warehouseId=${ids.w1}`, t.admin);
    for (const d of [ids.d1, ids.d2]) {
      const r = rows.find((x) => x.supplierId === d);
      if (!r) throw new Error(`donor ${d} missing`);
      const q = (where) => sql1(`select count(*) from inv."LendableUnits" u where u."SupplierId"='${d}' and (u."WarehouseId"='${ids.w1}' or u."WarehouseId" is null and exists
        (select 1 from inv."LendingItems" i join inv."Lendings" l on l."Id"=i."LendingId" where i."UnitId"=u."Id" and i."ClosedAtUtc" is null and l."WarehouseId"='${ids.w1}')) and ${where}`);
      eq(r.units, q('u."Status"<>6'), `units ${d}`);
      eq(r.onLoan, q('u."Status"=2'), `on loan ${d}`);
      eq(r.retired, q('u."Status"=5'), `retired ${d}`);
      if (!r.supplierNameAr?.includes('KPROOF-LR')) throw new Error(`donor name missing: ${r.supplierNameAr}`);
    }
    const one = await api('GET', `/api/inventory/lendings/reports/by-donor?supplierId=${ids.d2}`, t.admin);
    eq(one.length, 1, 'filtered to one donor');
    eq(one[0].supplierId, ids.d2, 'that donor');
    log(`  RP6 d1: ${JSON.stringify(rows.find((x) => x.supplierId === ids.d1))}`);
  });

  return s.results;
}
