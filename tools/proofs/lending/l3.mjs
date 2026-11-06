// LR L3 gate (plan §12, owner review R2/R3): lending. Two concurrent handovers of one unit → one 204 + one 409; Open with a
// date → 400; Fixed without a date → 400; an Open loan never overdue; SetEndDate on a Fixed loan → 409; handover without a
// pledge → 400; suspended household → 200 + warning (R3, LR-DEV-3), inactive → 409; stock drops by the units lent; D7.
import { api, expectError, invariantD7, log, request, sql1, today, dayOffset } from './lrlib.mjs';
import { eq, ok, suite } from '../../../scripts/kproof/proofs/lib.mjs';
import { uploadPledge } from './upload.mjs';

export default async function l3(w) {
  const s = suite('l3');
  const { ids, tokens: t } = w;
  const draft = (body, token = t.sk, expected = [201]) => api('POST', '/api/inventory/lendings', token, {
    familyId: ids.famA, beneficiaryId: null, needLineId: null, warehouseId: ids.w1, purpose: 'KPROOF LR إعارة للتنقل', periodType: 'Fixed',
    lentOn: null, expectedReturnDate: dayOffset(30), receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: '01000000001',
    isHistorical: false, notes: null, unitIds: [], ...body,
  }, expected);
  w.draft = draft;

  await s.proof('3.1', 'Open with a date → 400; Fixed without a date → 400 (Lending.InvalidPeriod)', async () => {
    await expectError('POST', '/api/inventory/lendings', t.sk, { familyId: ids.famA, warehouseId: ids.w1, purpose: 'x', periodType: 'Open', expectedReturnDate: dayOffset(5), receiverName: 'x', isHistorical: false }, 400, 'Lending.InvalidPeriod');
    await expectError('POST', '/api/inventory/lendings', t.sk, { familyId: ids.famA, warehouseId: ids.w1, purpose: 'x', periodType: 'Fixed', expectedReturnDate: null, receiverName: 'x', isHistorical: false }, 400, 'Lending.InvalidPeriod');
  });

  await s.proof('3.2', 'handover without the pledge → 400 Lending.PledgeRequired; with it → 204, unit OnLoan, stock −1, LendingOut row', async () => {
    const [unit] = (await w.units(ids.wheelchair)).filter((u) => u.status === 'Available');
    const d = await draft({ beneficiaryId: ids.memberA, unitIds: [unit.id] });
    await expectError('PUT', `/api/inventory/lendings/${d.id}/handover`, t.sk, {}, 400, 'Lending.PledgeRequired');
    await uploadPledge(t.sk, d.id);
    const stockBefore = w.stock(ids.wheelchair, ids.w1);
    await api('PUT', `/api/inventory/lendings/${d.id}/handover`, t.sk, {}, [204]);
    const after = await api('GET', `/api/inventory/lendable-units/${unit.id}`, t.sk);
    log(`  stock ${stockBefore} → ${w.stock(ids.wheelchair, ids.w1)}; unit ${after.unit.unitNumber} ${after.unit.status}, holder ${after.unit.holder?.lendingNumber}`);
    eq(after.unit.status, 'OnLoan', 'unit OnLoan');
    eq(after.unit.holder?.lendingNumber, d.number, 'holder');
    eq(w.stock(ids.wheelchair, ids.w1), stockBefore - 1, 'stock −1');
    eq(sql1(`select count(*) from inv."StockTransactions" where "SourceDocumentId"='${d.id}' and "TransactionType"=9 and "Quantity"=-1`), '1', 'one LendingOut −1 row');
    eq(sql1(`select count(*) from shared.outbox_messages where type like 'Inventory.Contracts.Events.LendingHandedOver%' and content::text like '%${d.id}%'`), '1', 'LendingHandedOver on the outbox');
    w.lendingA = d;
  });

  await s.proof('3.3', 'two concurrent handovers of the same unit → one 204 + one 409 LendableUnit.StatusChanged', async () => {
    const [unit] = (await w.units(ids.wheelchair)).filter((u) => u.status === 'Available');
    const a = await draft({ familyId: ids.famA, unitIds: [unit.id] });
    const b = await draft({ familyId: ids.famB, unitIds: [unit.id] });
    await uploadPledge(t.sk, a.id);
    await uploadPledge(t.sk, b.id);
    const [ra, rb] = await Promise.all([a, b].map((d) => request('PUT', `/api/inventory/lendings/${d.id}/handover`, { token: t.sk, body: {} })));
    const statuses = [ra.status, rb.status].sort().join(',');
    const loser = [ra, rb].find((r) => r.status === 409);
    log(`  concurrent handovers → ${ra.status} / ${rb.status} (${loser?.data?.title})`);
    eq(statuses, '204,409', 'one 204 + one 409');
    eq(loser.data.title, 'LendableUnit.StatusChanged', 'the loser code');
    eq(sql1(`select count(*) from inv."LendingItems" where "UnitId"='${unit.id}' and "HandedOverAtUtc" is not null and "ClosedAtUtc" is null`), '1', 'exactly one open line for the unit');
  });

  await s.proof('3.4', 'an Open loan is never overdue; a Fixed loan due tomorrow is due-soon; SetEndDate on a Fixed loan → 409', async () => {
    const [bed] = (await w.units(ids.crutch)).filter((u) => u.status === 'Available');
    const open = await draft({ periodType: 'Open', expectedReturnDate: null, unitIds: [bed.id] });
    await uploadPledge(t.sk, open.id);
    await api('PUT', `/api/inventory/lendings/${open.id}/handover`, t.sk, {}, [204]);
    const overdue = await api('GET', '/api/inventory/lendings?due=overdue&pageSize=200&page=0', t.sk);
    ok(!overdue.some((l) => l.id === open.id), 'the Open loan is not in due=overdue');
    const row = (await api('GET', `/api/inventory/lendings/${open.id}`, t.sk)).lending;
    eq(`${row.isOverdue}/${row.periodType}`, 'false/Open', 'Open, not overdue');
    await expectError('PUT', `/api/inventory/lendings/${w.lendingA.id}/period`, t.sk, { changeType: 'SetEndDate', newDate: dayOffset(40), reason: 'KPROOF' }, 409, 'Lending.InvalidPeriodChange');
    await api('PUT', `/api/inventory/lendings/${w.lendingA.id}/period`, t.sk, { changeType: 'Extend', newDate: dayOffset(60), reason: 'KPROOF تمديد' }, [204]);
    const detail = await api('GET', `/api/inventory/lendings/${w.lendingA.id}`, t.sk);
    eq(`${detail.periodChanges.length}/${detail.periodChanges[0].changeType}/${detail.periodChanges[0].newDate}`, `1/Extend/${dayOffset(60)}`, 'history row old → new');
    await api('PUT', `/api/inventory/lendings/${open.id}/period`, t.sk, { changeType: 'SetEndDate', newDate: dayOffset(1), reason: 'KPROOF موعد' }, [204]);
    const soon = await api('GET', '/api/inventory/lendings?due=dueSoon&pageSize=200&page=0', t.sk);
    ok(soon.some((l) => l.id === open.id), 'now Fixed and due within 7 days → due-soon');
    w.openLending = open;
  });

  await s.proof('3.5', 'suspended household → 201 + warning (R3); inactive → 409 Lending.FamilyInactive; member of another household → 400', async () => {
    await api('POST', `/api/families/${ids.famB}/status`, t.admin, { status: 'Suspended', reason: 'KPROOF إيقاف مؤقت' }, [204]);
    const r = await draft({ familyId: ids.famB });
    ok(r.warnings.length === 1 && r.warnings[0].includes('موقوف'), `warning: ${r.warnings[0]}`);
    log(`  suspended → 201 warnings «${r.warnings[0]}»`);
    await api('POST', `/api/families/${ids.famC}/status`, t.admin, { status: 'Inactive', reason: 'KPROOF غير نشط' }, [204]);
    await expectError('POST', '/api/inventory/lendings', t.sk, { familyId: ids.famC, warehouseId: ids.w1, purpose: 'x', periodType: 'Open', receiverName: 'x', isHistorical: false }, 409, 'Lending.FamilyInactive');
    await expectError('POST', '/api/inventory/lendings', t.sk, { familyId: ids.famB, beneficiaryId: ids.memberA, warehouseId: ids.w1, purpose: 'x', periodType: 'Open', receiverName: 'x', isHistorical: false }, 400, 'Lending.MemberNotInFamily');
    await api('POST', `/api/families/${ids.famC}/status`, t.admin, { status: 'Active', reason: null }, [204]);
    await api('POST', `/api/families/${ids.famB}/status`, t.admin, { status: 'Active', reason: null }, [204]);
  });

  await s.proof('3.6', 'historical (R2): Storekeeper → 403; manager → a past lentOn, no pledge, handover 204', async () => {
    await expectError('POST', '/api/inventory/lendings', t.sk, { familyId: ids.famB, warehouseId: ids.w1, purpose: 'x', periodType: 'Open', receiverName: 'x', isHistorical: true }, 403, 'Lending.HistoricalNotPermitted');
    const [unit] = (await w.units(ids.crutch)).filter((u) => u.status === 'Available');
    const h = await draft({ familyId: ids.famB, isHistorical: true, periodType: 'Open', expectedReturnDate: null, lentOn: today(), unitIds: [unit.id] }, t.im);
    await expectError('PUT', `/api/inventory/lendings/${h.id}/handover`, t.im, { lentOn: dayOffset(1) }, 400, 'Lending.InvalidLentOn');
    await api('PUT', `/api/inventory/lendings/${h.id}/handover`, t.im, { lentOn: today() }, [204]);
  });

  await s.proof('3.7', 'D7 invariant holds after the handovers', async () => { eq(invariantD7(), '', 'D7'); });
  return s.results;
}
