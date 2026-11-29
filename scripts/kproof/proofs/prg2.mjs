// SE-2 (sponsor engine, phase 2): support entries and the due list. Each run makes its own KPROOF fund, program, item,
// warehouse and households.
//
//   1  the schedule: Monthly from the 31st stays on the month's last day (31 Jan, 28 Feb, 31 Mar, 30 Apr); Weekly every
//      7 days; OneTime once; a OneTime entry with an end date 400 Program.DatesInvalid; a range over 366 days 400
//      Program.DueRangeInvalid
//   2  order: priority rank first (rank 1 before rank 3, no priority last), then urgent need lines, then the due date
//   3  cash: available = the fund's account balance, run down the list; shortage = what the balance can't cover
//   4  goods: available = stock (psql) run down the list; value = qty × the program price; a fraction on a whole unit
//      400 Program.QuantityMustBeWhole; an item not in the program 404 Program.ItemNotFound
//   5  need lines: the picker lists the family's open lines only; another family's line 409 Program.EntryNeedLineInvalid; the line can't be closed while the entry runs
//      (409 NeedLine.HasLiveUsage)
//   6  lifecycle: pause leaves the due list, resume returns it; end sets the end date and blocks edits (409
//      Program.EntryInvalidTransition); exiting the enrollment ends its entries; listedOnly keeps only rows inside the lead
//      time
//   7  a monthly sponsorship's enrollment takes no entry (409 Program.EnrollmentLinked)
//   8  gates: the Storekeeper gets 403 on entries and on the due list
import { api, eq, fail, familyBody, familyHead, log, request, sql1, suite } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { unit, group, plainItem } from '../inv3/inv3lib.mjs';

const num = (v) => Number(v ?? 0);

export default async function prg2(f) {
  const s = suite('prg2');
  const admin = f.tokens.admin;
  const tag = `PG2${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const addDays = (d, n) => sql1(`select ('${d}'::date + ${n})::text`);
  const cur = `${today.slice(0, 7)}-01`;

  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `P2${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق دعم ${tag}`, notes: 'KPROOF prg2' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const rank1 = sql1('select "Id" from ben."BeneficiaryPriorities" where "IsActive" order by "Rank" limit 1');
  const rank3 = sql1('select "Id" from ben."BeneficiaryPriorities" where "IsActive" order by "Rank" desc limit 1');
  const family = async (i, priorityId = null) => {
    const name = `KPROOF-PG2 مستفيد ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType], priorityId }), [201])).id;
  };

  // goods: a whole-unit item with 10 in stock at a new main warehouse
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const grp = await group(admin, 'مواد غذائية');
  const item = await plainItem(admin, `KPROOF-صنف دعم ${tag}`, grp, piece);
  const other = await plainItem(admin, `KPROOF-صنف آخر ${tag}`, grp, piece);
  const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP2-${tag}`, nameAr: `KPROOF مخزن دعم ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF prg2' })).id;
  const ob = await api('POST', '/api/inventory/opening-balances', admin, {
    header: { postingDate: today, sourceWarehouseId: null, targetWarehouseId: wh, receiptKind: null, supplierId: null, issueTo: null, familyId: null,
      beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF prg2' },
    lines: [{ itemId: item, uomId: null, qty: 10, rate: 7, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
      serialNumbers: null, autoNumber: false, unitIds: null, notes: null }] });
  await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});

  const root = (await api('POST', '/api/need-categories', admin, { parentId: null, nameAr: `KPROOF-دعم ${tag}`, target: 'Family', isSensitive: false,
    minAge: null, socialStatusIds: [], isSelectable: true, defaultUnit: null, defaultUnitCost: null, sortOrder: 960, isSponsorable: true }, [201])).id;
  const base = (id) => `/api/finance/programs/${id}`;
  const program = async (name, extra = {}) => {
    const id = (await api('POST', '/api/finance/programs', admin, {
      nameAr: `KPROOF-برنامج ${name} ${tag}`, description: null, fundId, startDate: cur, endDate: null, supportsCash: true, supportsGoods: true,
      allowsCashSubstitution: false, leadTimeDays: null, targetFamilies: null, monthlyBudget: null, eligibleCaseTypeIds: [], eligiblePriorityIds: [],
      maxMonthlyIncome: null, notes: 'KPROOF prg2', ...extra }, [201])).id;
    return id;
  };
  const activate = async (pid) => { await api('POST', `${base(pid)}/plan`, admin, {}, [204]); await api('POST', `${base(pid)}/activate`, admin, {}, [204]); };
  const enroll = async (pid, fam) => (await api('POST', `${base(pid)}/enrollments`, admin, { familyId: fam, beneficiaryId: null, needLineId: null, waiting: false, notes: null, shares: [] }, [201])).id;
  const entryBody = (enrollmentId, o) => ({ enrollmentId, needLineId: null, kind: 'Cash', amount: null, programItemId: null, quantity: null,
    startDate: today, endDate: null, frequency: 'Monthly', notes: null, ...o });
  const addEntry = async (pid, enrollmentId, o) => (await api('POST', `${base(pid)}/entries`, admin, entryBody(enrollmentId, o), [201])).id;
  const due = (pid, from, to, listedOnly = false) => api('GET', `${base(pid)}/due?from=${from}&to=${to}&listedOnly=${listedOnly}`, admin);

  const P = await program('رئيسي');
  const progItem = (await api('POST', `${base(P)}/items`, admin, { itemId: item, price: 12.5, warehouseId: wh }, [201])).id;
  await activate(P);

  await s.proof('1', 'Monthly from the 31st, Weekly, OneTime; bad dates and too long a range are refused', async () => {
    const fam = await family(1);
    const e = await enroll(P, fam);
    const m = await addEntry(P, e, { amount: 100, startDate: '2027-01-31', frequency: 'Monthly' });
    const w = await addEntry(P, e, { amount: 10, startDate: '2027-01-04', endDate: '2027-01-31', frequency: 'Weekly' });
    const o = await addEntry(P, e, { amount: 50, startDate: '2027-02-15', frequency: 'OneTime' });
    const d = await due(P, '2027-01-01', '2027-04-30');
    const dates = (id) => d.rows.filter((r) => r.entryId === id).map((r) => r.dueDate);
    eq(dates(m).join(','), '2027-01-31,2027-02-28,2027-03-31,2027-04-30', 'monthly stays on the last day');
    eq(dates(w).join(','), '2027-01-04,2027-01-11,2027-01-18,2027-01-25', 'weekly every 7 days, none after the end');
    eq(dates(o).join(','), '2027-02-15', 'one time once');
    await expectError('POST', `${base(P)}/entries`, admin, entryBody(e, { amount: 5, frequency: 'OneTime', endDate: addDays(today, 3) }), 400, 'Program.DatesInvalid');
    await expectError('GET', `${base(P)}/due?from=2027-01-01&to=2028-01-03`, admin, undefined, 400, 'Program.DueRangeInvalid');
    const list = await api('GET', `${base(P)}/entries?enrollmentId=${e}`, admin);
    eq(list.length, 3, 'three entries'); eq(list.find((x) => x.id === m).frequency, 'Monthly', 'frequency name');
    await api('POST', `${base(P)}/enrollments/${e}/exit`, admin, { reason: 'KPROOF تنظيف', settlement: 'ToPool' }, [204]);
  });

  await s.proof('2', 'order: priority rank, then urgent need lines, then the due date', async () => {
    const Q = await program('ترتيب', { supportsGoods: false });
    await activate(Q);
    const low = await family(2, rank3); const high = await family(3, rank1); const none = await family(4);
    const urgentLine = (await api('POST', `/api/families/${low}/sponsorship-needs`, admin, { categoryId: root, beneficiaryId: null, monthlyAmount: 10, priority: 'Urgent' }, [201])).lineId;
    const low2 = await family(5, rank3);
    const eLow = await enroll(Q, low); const eHigh = await enroll(Q, high); const eNone = await enroll(Q, none); const eLow2 = await enroll(Q, low2);
    const day = '2027-03-10';
    await addEntry(Q, eNone, { amount: 1, startDate: '2027-03-01', frequency: 'OneTime' });
    await addEntry(Q, eLow2, { amount: 1, startDate: '2027-03-02', frequency: 'OneTime' });
    await addEntry(Q, eLow, { amount: 1, startDate: day, frequency: 'OneTime', needLineId: urgentLine });
    await addEntry(Q, eHigh, { amount: 1, startDate: '2027-03-20', frequency: 'OneTime' });
    const d = await due(Q, '2027-03-01', '2027-03-31');
    eq(d.rows.map((r) => r.enrollmentId).join(','), [eHigh, eLow, eLow2, eNone].join(','), 'rank 1, rank 3 urgent, rank 3, none');
    eq(d.rows[1].isUrgent, true, 'urgent flag'); eq(d.rows[3].priorityId, null, 'no priority last');
  });

  await s.proof('3', 'cash: available = the fund balance, run down the list', async () => {
    const R = await program('نقدي', { supportsGoods: false });
    await activate(R);
    await api('POST', '/api/finance/accounts', admin, { nameAr: `KPROOF-خزينة دعم ${tag}`, type: 'Cash', fundId, bankName: null, bankBranch: null,
      accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: 250, openingDate: today, notes: 'KPROOF prg2' }, [201]);
    const e = await enroll(R, await family(6));
    await addEntry(R, e, { amount: 100, startDate: '2027-05-01', frequency: 'Monthly', endDate: '2027-07-31' });
    const d = await due(R, '2027-05-01', '2027-07-31');
    const bal = num(sql1(`select coalesce(sum("Balance"), 0) from fin."FinancialAccounts" where "FundId" = '${fundId}' and "IsActive"`));
    eq(num(d.cashAvailable), bal, 'cash available = psql balance');
    eq(d.rows.map((r) => `${num(r.available)}/${num(r.shortage)}`).join(','), '250/0,150/0,50/50', 'running availability');
    eq(num(d.cashRequired), 300, 'required'); eq(num(d.cashShortage), 50, 'shortage');
  });

  let goodsEnrollment; let goodsEntry;
  await s.proof('4', 'goods: stock run down the list, value at the program price, whole units, program items only', async () => {
    goodsEnrollment = await enroll(P, await family(7));
    await expectError('POST', `${base(P)}/entries`, admin, entryBody(goodsEnrollment, { kind: 'Goods', programItemId: progItem, quantity: 1.5 }), 400, 'Program.QuantityMustBeWhole');
    const foreign = (await api('POST', `${base(await program('آخر'))}/items`, admin, { itemId: other, price: null, warehouseId: wh }, [201])).id;
    await expectError('POST', `${base(P)}/entries`, admin, entryBody(goodsEnrollment, { kind: 'Goods', programItemId: foreign, quantity: 1 }), 404, 'Program.ItemNotFound');
    goodsEntry = await addEntry(P, goodsEnrollment, { kind: 'Goods', programItemId: progItem, quantity: 4, startDate: '2027-06-01', frequency: 'Weekly', endDate: '2027-06-22' });
    const d = await due(P, '2027-06-01', '2027-06-30');
    const stock = num(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId" = '${item}' and "WarehouseId" = '${wh}'`));
    eq(stock, 10, 'psql stock');
    const rows = d.rows.filter((r) => r.entryId === goodsEntry);
    eq(rows.map((r) => `${num(r.available)}/${num(r.shortage)}`).join(','), '10/0,6/0,2/2,0/4', 'running stock');
    eq(num(rows[0].unitValue), 12.5, 'program price'); eq(num(rows[0].value), 50, 'value = 4 × 12.5');
    const g = d.goods.find((x) => x.itemId === item);
    eq(`${num(g.required)}/${num(g.available)}/${num(g.shortage)}/${num(g.value)}`, '16/10/6/200', 'goods total');
  });

  await s.proof('5', 'need lines: another family\'s line refused; a line with a running entry can\'t be closed', async () => {
    const famA = await family(8); const famB = await family(9);
    const lineB = (await api('POST', `/api/families/${famB}/sponsorship-needs`, admin, { categoryId: root, beneficiaryId: null, monthlyAmount: 10, priority: 'Normal' }, [201])).lineId;
    const lineA = (await api('POST', `/api/families/${famA}/sponsorship-needs`, admin, { categoryId: root, beneficiaryId: null, monthlyAmount: 10, priority: 'Normal' }, [201])).lineId;
    const eA = await enroll(P, famA);
    const options = await api('GET', `${base(P)}/enrollments/${eA}/need-lines`, admin, undefined, [200]);
    if (!options.some((o) => o.id === lineA) || options.some((o) => o.id === lineB)) fail(`the need-line picker lists the wrong lines: ${JSON.stringify(options)}`);
    await expectError('POST', `${base(P)}/entries`, admin, entryBody(eA, { amount: 5, needLineId: lineB }), 409, 'Program.EntryNeedLineInvalid');
    const x = await addEntry(P, eA, { amount: 5, needLineId: lineA });
    await expectError('POST', `/api/need-lines/${lineA}/status`, admin, { status: 'Fulfilled', note: null }, 409, 'NeedLine.HasLiveUsage');
    const row = (await api('GET', `${base(P)}/entries?enrollmentId=${eA}`, admin)).find((r) => r.id === x);
    if (!row.needNumber) fail('the entry does not name its need');
  });

  await s.proof('6', 'pause / resume / end, exit ends entries, listedOnly follows the lead time', async () => {
    const window = ['2027-06-01', '2027-06-30'];
    const count = async () => (await due(P, ...window)).rows.filter((r) => r.entryId === goodsEntry).length;
    await api('POST', `${base(P)}/entries/${goodsEntry}/pause`, admin, {}, [204]);
    eq(await count(), 0, 'paused entry leaves the list');
    await api('POST', `${base(P)}/entries/${goodsEntry}/resume`, admin, {}, [204]);
    eq(await count(), 4, 'resumed');
    const e2 = await addEntry(P, goodsEnrollment, { amount: 20, startDate: addDays(today, -40), frequency: 'Monthly' });
    await api('POST', `${base(P)}/entries/${e2}/end`, admin, {}, [204]);
    const ended = (await api('GET', `${base(P)}/entries?enrollmentId=${goodsEnrollment}`, admin)).find((r) => r.id === e2);
    eq(ended.status, 'Ended', 'ended'); eq(ended.endDate, today, 'end date = today');
    await expectError('PUT', `${base(P)}/entries/${e2}`, admin, { needLineId: null, amount: 30, programItemId: null, quantity: null, startDate: today, endDate: null, frequency: 'Monthly', notes: null }, 409, 'Program.EntryInvalidTransition');
    // lead time 5: a row due today+3 is listed, today+20 is not
    const L = await program('مهلة', { leadTimeDays: 5, supportsGoods: false });
    await activate(L);
    const eL = await enroll(L, await family(10));
    await addEntry(L, eL, { amount: 1, startDate: addDays(today, 3), frequency: 'OneTime' });
    await addEntry(L, eL, { amount: 1, startDate: addDays(today, 20), frequency: 'OneTime' });
    const all = await due(L, today, addDays(today, 30));
    const listed = await due(L, today, addDays(today, 30), true);
    eq(all.rows.length, 2, 'two rows'); eq(listed.rows.length, 1, 'one listed'); eq(listed.rows[0].dueDate, addDays(today, 3), 'the near one');
    await api('POST', `${base(L)}/enrollments/${eL}/exit`, admin, { reason: 'KPROOF خروج', settlement: 'ToPool' }, [204]);
    const left = (await api('GET', `${base(L)}/entries?enrollmentId=${eL}`, admin)).map((r) => r.status);
    eq(left.join(','), 'Ended,Ended', 'exit ends every entry');
    log(`  history: ${(await api('GET', `${base(L)}/history`, admin)).map((h) => h.kind).join(',')}`);
  });

  await s.proof('7', 'a monthly sponsorship\'s enrollment takes no entry', async () => {
    const sup = (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-كافل ${tag}`, supplierType: 'DonorIndividual',
      phone: '01000000' + String(Math.floor(Math.random() * 900) + 100), email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF prg2' }, [201])).id;
    const sp = await api('POST', '/api/finance/sponsorships', admin, { model: 2, sponsorSupplierId: sup, familyId: await family(11), beneficiaryId: null,
      fundId, categoryId: null, monthlyAmount: 300, startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF prg2' }, [201]);
    const def = (await api('GET', `/api/finance/programs?fundId=${fundId}`, admin)).find((p) => p.isDefault);
    const en = (await api('GET', `${base(def.id)}/enrollments`, admin)).find((x) => x.sponsorshipId === sp.id);
    await expectError('POST', `${base(def.id)}/entries`, admin, entryBody(en.id, { amount: 5 }), 409, 'Program.EnrollmentLinked');
  });

  await s.proof('8', 'gates: the Storekeeper gets 403 on entries and the due list', async () => {
    eq((await request('GET', `${base(P)}/entries`, { token: f.tokens.sk })).status, 403, 'entries');
    eq((await request('GET', `${base(P)}/due?from=${today}&to=${today}`, { token: f.tokens.sk })).status, 403, 'due');
  });

  return s.results;
}
