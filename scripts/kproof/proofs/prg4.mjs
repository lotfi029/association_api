// SE-4 (sponsor engine, phase 4): in-kind supply, the sponsor statement, reminders, the forecast, the dashboard and the
// family timeline. Each run makes its own KPROOF fund, account, sponsors, programs, item, warehouse and households.
//
//   1  in-kind supply: a non-sponsor 409 Program.SponsorNotOnProgram; the program price is the default unit value; Inventory
//      makes a Draft donation receipt (outbox); the goods are Pending until it is submitted, then Counted
//   2  the sponsor statement: cash + counted goods per month, the running difference, the payments list; hideNames gives
//      «أسرة 1» and no family id; a range over 24 months 400 Program.StatementRangeInvalid
//   3  reminders: the behind sponsor first, with his remaining and months behind; a sponsor who paid is not behind
//   4  forecast: committed vs cash required per month; months 0 or 7 400 Program.ForecastRangeInvalid
//   5  dashboard: enrollments, sponsors, cash and goods this month, pending goods, the next 30 days
//   6  the family timeline: Enrolled, the support entry and the order line, newest first
//   7  gates: the Storekeeper 403 on the dashboard, the accountant 403 on recording goods
import { api, eq, fail, familyBody, familyHead, log, ok, request, sql1, suite } from './lib.mjs';
import { approve, financeFixture } from './finlib.mjs';
import { unit, group, plainItem } from '../inv3/inv3lib.mjs';

const num = (v) => Number(v ?? 0);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export default async function prg4(f) {
  const s = suite('prg4');
  const admin = f.tokens.admin;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const tag = `PG4${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = `${today.slice(0, 7)}-01`;

  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `P4${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق رؤى ${tag}`, notes: 'KPROOF prg4' }, [201])).id;
  const accountId = (await api('POST', '/api/finance/accounts', admin, { nameAr: `KPROOF-خزينة رؤى ${tag}`, type: 'Cash', fundId, bankName: null, bankBranch: null,
    accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: 1000, openingDate: today, notes: 'KPROOF prg4' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-PG4 مستفيد ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  let phone = 0;
  const sponsor = async (name) => (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-كافل ${name} ${tag}`, supplierType: 'DonorIndividual',
    phone: `0100${String(Date.now()).slice(-5)}${++phone}`, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF prg4' }, [201])).id;
  const base = (id) => `/api/finance/programs/${id}`;

  // an item with stock, a program supporting cash and goods
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const item = await plainItem(admin, `KPROOF-صنف رؤى ${tag}`, await group(admin, 'مواد غذائية'), piece);
  const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP4-${tag}`, nameAr: `KPROOF مخزن رؤى ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF prg4' })).id;
  const P = (await api('POST', '/api/finance/programs', admin, {
    nameAr: `KPROOF-برنامج رؤى ${tag}`, description: null, fundId, startDate: cur, endDate: null, supportsCash: true, supportsGoods: true,
    allowsCashSubstitution: false, leadTimeDays: null, targetFamilies: null, monthlyBudget: null, eligibleCaseTypeIds: [], eligiblePriorityIds: [],
    maxMonthlyIncome: null, notes: 'KPROOF prg4' }, [201])).id;
  const progItem = (await api('POST', `${base(P)}/items`, admin, { itemId: item, price: 12, warehouseId: wh }, [201])).id;
  await api('POST', `${base(P)}/plan`, admin, {}, [204]);
  await api('POST', `${base(P)}/activate`, admin, {}, [204]);
  const A = await sponsor('أ');
  const B = await sponsor('ب');
  const stranger = await sponsor('غريب');
  const commitA = (await api('POST', `${base(P)}/sponsors`, admin, { sponsorSupplierId: A, kind: 'Fixed', monthlyAmount: 100, startMonth: cur, endMonth: null, isEarmarked: true, notes: null }, [201])).id;
  await api('POST', `${base(P)}/sponsors`, admin, { sponsorSupplierId: B, kind: 'Fixed', monthlyAmount: 80, startMonth: cur, endMonth: null, isEarmarked: false, notes: null }, [201]);
  const fam1 = await family(1);
  const enr1 = (await api('POST', `${base(P)}/enrollments`, admin, { familyId: fam1, beneficiaryId: null, needLineId: null, waiting: false, notes: null,
    shares: [{ programSponsorId: commitA, percent: 100 }] }, [201])).id;
  const entry1 = (await api('POST', `${base(P)}/entries`, admin, { enrollmentId: enr1, needLineId: null, kind: 'Cash', amount: 50, programItemId: null,
    quantity: null, startDate: today, endDate: null, frequency: 'OneTime', notes: null }, [201])).id;
  // A pays 60 cash; B pays the whole 80
  const pay = async (sup, amount) => approve(fm, (await api('POST', `${base(P)}/contributions`, admin, { supplierId: sup, accountId, amount, date: today,
    paymentMethod: null, reference: null, notes: 'KPROOF prg4' }, [201])).id);
  await pay(A, 60);
  await pay(B, 80);

  let receiptId = null;
  await s.proof('1', 'in-kind supply: sponsor check, default unit value, a Draft donation receipt, Pending then Counted', async () => {
    const body = { supplierId: stranger, programItemId: progItem, quantity: 3, unitValue: null, date: today, notes: 'KPROOF prg4' };
    await expectTitle(request('POST', `${base(P)}/goods-contributions`, { token: admin, body }), 409, 'Program.SponsorNotOnProgram');
    const id = (await api('POST', `${base(P)}/goods-contributions`, admin, { ...body, supplierId: A }, [201])).id;
    let row = null;
    for (let i = 0; i < 40 && !row?.receiptId; i++) { await sleep(500); row = (await api('GET', `${base(P)}/goods-contributions?supplierId=${A}`, admin)).find((r) => r.id === id); }
    if (!row?.receiptId) fail('no donation receipt was created from the outbox');
    eq(`${num(row.unitValue)}/${num(row.value)}/${row.status}`, '12/36/Pending', 'program price; pending');
    eq(sql1(`select "DocType" || '/' || "ReceiptKind" || '/' || "Status" from inv."StockDocuments" where "Id" = '${row.receiptId}'`), '2/2/1', 'psql: a Draft donation PR');
    receiptId = row.receiptId;
    await api('POST', `/api/inventory/purchase-receipts/${receiptId}/submit`, admin, {});
    row = (await api('GET', `${base(P)}/goods-contributions`, admin)).find((r) => r.id === id);
    eq(row.status, 'Counted', 'counted once the receipt is submitted');
    eq(num(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId" = '${item}' and "WarehouseId" = '${wh}'`)), 3, 'stock in');
  });

  await s.proof('2', 'the sponsor statement: cash + goods, running difference, hidden names, range check', async () => {
    const st = await api('GET', `${base(P)}/sponsors/${commitA}/statement?from=${cur}&to=${cur}`, admin);
    const m = st.months[0];
    eq(`${num(m.required)}/${num(m.cash)}/${num(m.goods)}/${num(m.paid)}/${num(m.difference)}/${num(m.running)}`, '100/60/36/96/-4/-4', 'month figures');
    eq(st.payments.map((p) => `${p.kind}:${num(p.amount)}`).sort().join(','), 'Cash:60,Goods:36', 'payments');
    eq(`${num(st.totalPaid)}/${num(st.remaining)}`, '96/4', 'totals');
    ok(st.families.some((x) => x.familyId === fam1), 'the family is named');
    const hidden = await api('GET', `${base(P)}/sponsors/${commitA}/statement?from=${cur}&to=${cur}&hideNames=true`, admin);
    eq(`${hidden.namesHidden}/${hidden.families[0].label}/${hidden.families[0].familyId}`, 'true/أسرة 1/null', 'hidden names');
    const far = new Date(`${cur}T00:00:00Z`); far.setUTCMonth(far.getUTCMonth() - 30);
    await expectTitle(request('GET', `${base(P)}/sponsors/${commitA}/statement?from=${far.toISOString().slice(0, 10)}&to=${cur}`, { token: admin }),
      400, 'Program.StatementRangeInvalid');
  });

  await s.proof('3', 'reminders: the behind sponsor with his remaining; the paid sponsor is not behind', async () => {
    const r = await api('GET', `${base(P)}/reminders?month=${cur}`, admin);
    const a = r.sponsors.find((x) => x.sponsorSupplierId === A);
    const b = r.sponsors.find((x) => x.sponsorSupplierId === B);
    eq(`${num(a.thisMonthRequired)}/${num(a.thisMonthPaid)}/${num(a.remaining)}/${a.monthsBehind}`, '100/96/4/1', 'A behind by 4');
    eq(`${num(b.remaining)}/${b.monthsBehind}`, '0/0', 'B paid');
    eq(r.sponsors[0].sponsorSupplierId, A, 'the behind sponsor first');
    ok(a.phone, 'A has a phone for the WhatsApp link');
  });

  await s.proof('4', 'forecast: committed and cash required per month; range check', async () => {
    const fc = await api('GET', `${base(P)}/forecast?months=3`, admin);
    eq(fc.months.length, 3, 'three months');
    const next = fc.months[1];
    eq(num(next.committed), 180, 'next month: both sponsors owe in full');
    eq(num(fc.months[0].cashRequired), 50, 'this month: the one-time 50');
    await expectTitle(request('GET', `${base(P)}/forecast?months=7`, { token: admin }), 400, 'Program.ForecastRangeInvalid');
    await expectTitle(request('GET', `${base(P)}/forecast?months=0`, { token: admin }), 400, 'Program.ForecastRangeInvalid');
  });

  await s.proof('5', 'dashboard: enrollments, sponsors, money this month, the next 30 days', async () => {
    const d = await api('GET', `${base(P)}/dashboard`, admin);
    log(`  dashboard ${JSON.stringify({ a: d.activeEnrollments, s: d.activeSponsors, c: d.cashThisMonth, g: d.goodsThisMonth, n: d.next30 })}`);
    eq(`${d.activeEnrollments}/${d.activeSponsors}`, '1/2', 'counts');
    eq(`${num(d.committedThisMonth)}/${num(d.cashThisMonth)}/${num(d.goodsThisMonth)}/${num(d.collectedThisMonth)}`, '180/140/36/176', 'this month');
    eq(`${num(d.pendingGoodsValue)}/${num(d.moneyIn)}`, '0/140', 'pending goods and money in');
    eq(`${d.next30.rows}/${num(d.next30.cashRequired)}`, '1/50', 'the one-time row is due');
  });

  await s.proof('6', 'the family timeline: enrolled, the entry, an order line', async () => {
    const row = (await api('GET', `${base(P)}/due?from=${today}&to=${today}`, admin)).rows.find((r) => r.entryId === entry1);
    await api('POST', `${base(P)}/orders`, admin, { kind: 'Cash', rows: [{ entryId: entry1, dueDate: row.dueDate }], notes: null }, [201]);
    const t = await api('GET', `/api/finance/programs/families/${fam1}/timeline?programId=${P}`, admin);
    const kinds = t.map((e) => e.kind);
    ok(kinds.includes('Enrolled') && kinds.includes('EntryStarted') && kinds.includes('Support'), `kinds ${kinds.join(',')}`);
    eq(t.find((e) => e.kind === 'Support').state, 'Pending', 'the line is pending');
    ok(t.every((e, i) => i === 0 || e.date <= t[i - 1].date), 'newest first');
  });

  await s.proof('7', 'gates: the Storekeeper 403 on the dashboard, the accountant 403 on recording goods', async () => {
    eq((await request('GET', `${base(P)}/dashboard`, { token: f.tokens.sk })).status, 403, 'storekeeper');
    eq((await request('POST', `${base(P)}/goods-contributions`, { token: acc, body: { supplierId: A, programItemId: progItem, quantity: 1, unitValue: null, date: today, notes: null } })).status,
      403, 'accountant');
  });

  return s.results;
}

async function expectTitle(promise, status, title) {
  const res = await promise;
  eq(`${res.status} ${res.data?.title ?? ''}`, `${status} ${title}`, title);
}
