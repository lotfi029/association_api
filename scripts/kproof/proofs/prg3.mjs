// SE-3 (sponsor engine, phase 3): money in, orders, the late-sponsor rule, earmarks and delivery. Each run makes its own
// KPROOF fund, account, sponsors, programs, item, warehouse and households.
//
//   1  funding: an earmarked sponsor who paid is charged his share (Sponsor), an earmarked sponsor who has not paid is
//      advanced by the pool (PoolAdvance), an unshared family is paid by the pool (Pool); pool = in − out − earmarked balances
//   2  an order from those rows: the lines carry the funding, charges and debt; funding after = balances and pool moved; the
//      same row again 409 Program.OrderRowTaken
//   3  the late-sponsor rule: a row the pool can't fully advance is Held, and ordering it 409 Program.OrderRowHeld
//   4  maker-checker: the preparer can't approve (409 Program.OrderSelfApproval); cash without an account 400
//      Program.AccountRequired; approval writes one PendingApproval expense per line; a rejected payout stops counting
//   5  delivery: Delivered before the payout is approved 409 Program.NotPaidYet; without a file 400 Program.ProofRequired;
//      NotReceived without a note 400 Program.NoteRequired; Delivered with a proof 204, the proof reads back, again 409
//      Program.LineConfirmed; the order is Completed once every line is confirmed
//   6  emergency order: a reason is required (400); with one 201, IsEmergency
//   7  goods: approval with an edited unit value → Inventory makes a Draft family issue (outbox); submitted → Delivered →
//      Completed
//   8  cancel frees the rows; a program with an open order can't close (409 Program.HasOpenOrders), after cancel it can
//   9  gates: the Storekeeper 403 on orders, the accountant 403 on approve
import { api, eq, fail, familyBody, familyHead, log, request, sql1, suite } from './lib.mjs';
import { API_URL } from '../../lib/ams-client.mjs';
import { approve, categoryId, expectError, financeFixture } from './finlib.mjs';
import { unit, group, plainItem } from '../inv3/inv3lib.mjs';

const num = (v) => Number(v ?? 0);
const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0x0d, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1]);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export default async function prg3(f) {
  const s = suite('prg3');
  const admin = f.tokens.admin;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const tag = `PG3${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = `${today.slice(0, 7)}-01`;

  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `P3${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق أوامر ${tag}`, notes: 'KPROOF prg3' }, [201])).id;
  const accountId = (await api('POST', '/api/finance/accounts', admin, { nameAr: `KPROOF-خزينة أوامر ${tag}`, type: 'Cash', fundId, bankName: null, bankBranch: null,
    accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: 2000, openingDate: today, notes: 'KPROOF prg3' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-PG3 مستفيد ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  let phone = 0;
  const sponsor = async (name) => (await api('POST', '/api/suppliers', admin, { nameAr: `KPROOF-كافل ${name} ${tag}`, supplierType: 'DonorIndividual',
    phone: `0100${String(Date.now()).slice(-5)}${++phone}`, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF prg3' }, [201])).id;

  const base = (id) => `/api/finance/programs/${id}`;
  const program = async (name, extra = {}) => (await api('POST', '/api/finance/programs', admin, {
    nameAr: `KPROOF-برنامج ${name} ${tag}`, description: null, fundId, startDate: cur, endDate: null, supportsCash: true, supportsGoods: false,
    allowsCashSubstitution: false, leadTimeDays: null, targetFamilies: null, monthlyBudget: null, eligibleCaseTypeIds: [], eligiblePriorityIds: [],
    maxMonthlyIncome: null, notes: 'KPROOF prg3', ...extra }, [201])).id;
  const activate = async (pid) => { await api('POST', `${base(pid)}/plan`, admin, {}, [204]); await api('POST', `${base(pid)}/activate`, admin, {}, [204]); };
  const commit = async (pid, sup, amount, isEarmarked) => (await api('POST', `${base(pid)}/sponsors`, admin, {
    sponsorSupplierId: sup, kind: 'Fixed', monthlyAmount: amount, startMonth: cur, endMonth: null, isEarmarked, notes: null }, [201])).id;
  const enroll = async (pid, fam, shares = []) => (await api('POST', `${base(pid)}/enrollments`, admin, {
    familyId: fam, beneficiaryId: null, needLineId: null, waiting: false, notes: null, shares }, [201])).id;
  const entry = async (pid, enrollmentId, o) => (await api('POST', `${base(pid)}/entries`, admin, { enrollmentId, needLineId: null, kind: 'Cash',
    amount: null, programItemId: null, quantity: null, startDate: today, endDate: null, frequency: 'OneTime', notes: null, ...o }, [201])).id;
  const contribute = async (pid, sup, amount) => {
    const id = (await api('POST', `${base(pid)}/contributions`, admin, { supplierId: sup, accountId, amount, date: today, paymentMethod: null, reference: null, notes: 'KPROOF prg3' }, [201])).id;
    await approve(fm, id);
    return id;
  };
  const funding = (pid) => api('GET', `${base(pid)}/funding`, admin);
  const due = (pid) => api('GET', `${base(pid)}/due?from=${today}&to=${today}`, admin);
  const order = (pid, oid) => api('GET', `${base(pid)}/orders/${oid}`, admin);
  const deliver = async (token, pid, oid, lineId, state, { note = null, file = false } = {}) => {
    const form = new FormData();
    form.append('state', state);
    if (note) form.append('note', note);
    if (file) form.append('file', new Blob([PNG]), 'إثبات.png');
    const res = await fetch(`${API_URL}${base(pid)}/orders/${oid}/lines/${lineId}/delivery`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = text; }
    log(`  delivery ${state} -> ${res.status} ${data?.title ?? ''}`);
    return { status: res.status, title: data?.title };
  };

  // the main cash program: A earmarked (paid 150), B earmarked (paid nothing), C unearmarked (paid 500)
  const P = await program('نقدي');
  const [A, B, C] = [await sponsor('أ'), await sponsor('ب'), await sponsor('ج')];
  const cA = await commit(P, A, 100, true); const cB = await commit(P, B, 100, true); await commit(P, C, 500, false);
  await activate(P);
  const f1 = await family(1); const f2 = await family(2); const f3 = await family(3);
  const e1 = await enroll(P, f1, [{ programSponsorId: cA, percent: 100 }]);
  const e2 = await enroll(P, f2, [{ programSponsorId: cB, percent: 100 }]);
  const e3 = await enroll(P, f3);
  const x1 = await entry(P, e1, { amount: 100 }); const x2 = await entry(P, e2, { amount: 100 }); const x3 = await entry(P, e3, { amount: 100 });
  await contribute(P, A, 150); await contribute(P, C, 500);
  let orderId; let lines;

  await s.proof('1', 'funding: Sponsor, PoolAdvance, Pool; pool = in − out − earmarked balances', async () => {
    const fu = await funding(P);
    eq(`${num(fu.moneyIn)}/${num(fu.moneyOut)}/${num(fu.pool)}`, '650/0/500', 'in/out/pool');
    const d = await due(P);
    const by = (e) => d.rows.find((r) => r.entryId === e)?.funding;
    eq(`${by(x1)},${by(x2)},${by(x3)}`, 'Sponsor,PoolAdvance,Pool', 'row funding');
  });

  await s.proof('2', 'an order from the rows: funding, charges and debt; balances and pool move; a taken row is refused', async () => {
    orderId = (await api('POST', `${base(P)}/orders`, admin, { kind: 'Cash', rows: [x1, x2, x3].map((e) => ({ entryId: e, dueDate: today })) }, [201])).id;
    const o = await order(P, orderId);
    eq(o.order.status, 'Prepared', 'prepared'); eq(o.order.lineCount, 3, 'three lines'); eq(num(o.order.value), 300, 'value');
    lines = Object.fromEntries(o.lines.map((l) => [l.entryId, l]));
    eq(lines[x1].funding, 'Sponsor', 'f1 sponsor'); eq(lines[x2].funding, 'PoolAdvance', 'f2 advance'); eq(lines[x3].funding, 'Pool', 'f3 pool');
    eq(`${num(lines[x2].debtAmount)}/${num(lines[x2].poolPart)}`, '100/100', 'f2 debt and pool part');
    eq(lines[x2].charges.map((c) => `${c.sponsorSupplierId === B}:${num(c.amount)}:${num(c.debtAmount)}`).join(','), 'true:100:100', 'B charged with debt');
    eq(lines[x1].charges.map((c) => `${num(c.amount)}:${num(c.debtAmount)}`).join(','), '100:0', 'A charged from his own');
    const fu = await funding(P);
    const sp = (id) => fu.sponsors.find((x) => x.sponsorSupplierId === id);
    eq(`${num(sp(A).balance)}/${num(sp(B).balance)}/${num(sp(B).debt)}`, '50/-100/100', 'A balance, B balance and debt');
    eq(`${num(fu.moneyOut)}/${num(fu.pool)}`, '300/300', 'out/pool');
    eq((await due(P)).rows.filter((r) => [x1, x2, x3].includes(r.entryId)).length, 0, 'ordered rows leave the due list');
    await expectError('POST', `${base(P)}/orders`, admin, { kind: 'Cash', rows: [{ entryId: x1, dueDate: today }] }, 409, 'Program.OrderRowTaken');
  });

  await s.proof('3', 'the late-sponsor rule: a row the pool can\'t fully advance is Held', async () => {
    const e4 = await enroll(P, await family(4), [{ programSponsorId: cB, percent: 100 }]);
    const x4 = await entry(P, e4, { amount: 400 });
    eq((await due(P)).rows.find((r) => r.entryId === x4).funding, 'Held', 'held: pool 300 < 400');
    await expectError('POST', `${base(P)}/orders`, admin, { kind: 'Cash', rows: [{ entryId: x4, dueDate: today }] }, 409, 'Program.OrderRowHeld');
    await api('POST', `${base(P)}/entries/${x4}/end`, admin, {}, [204]);
  });

  await s.proof('4', 'maker-checker; approval writes PendingApproval expenses; a rejected payout stops counting', async () => {
    await expectError('POST', `${base(P)}/orders/${orderId}/approve`, admin, { accountId, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, unitValues: null }, 409, 'Program.OrderSelfApproval');
    await expectError('POST', `${base(P)}/orders/${orderId}/approve`, fm, { accountId: null, categoryId: null, paymentMethod: null, unitValues: null }, 400, 'Program.AccountRequired');
    await api('POST', `${base(P)}/orders/${orderId}/approve`, fm, { accountId, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null, unitValues: null }, [204]);
    const o = await order(P, orderId);
    eq(o.order.status, 'Approved', 'approved');
    eq(o.lines.map((l) => l.transactionStatus).join(','), 'PendingApproval,PendingApproval,PendingApproval', 'one expense per line');
    const rows = Number(sql1(`select count(*) from fin."FinancialTransactions" where "ProgramId" = '${P}' and "Type" = 2 and "Status" = 2`));
    eq(rows, 3, 'psql: three pending expenses on the program');
    lines = Object.fromEntries(o.lines.map((l) => [l.entryId, l]));
    await api('POST', `/api/finance/transactions/${lines[x3].transactionId}/reject`, admin, { reason: 'KPROOF رفض صرف' }, [204]);
    eq(num((await funding(P)).moneyOut), 200, 'a rejected payout stops counting');
  });

  await s.proof('5', 'delivery: paid first, proof or note, once; the order completes', async () => {
    eq((await deliver(acc, P, orderId, lines[x1].id, 'Delivered', { file: true })).title, 'Program.NotPaidYet', 'not paid yet');
    await approve(admin, lines[x1].transactionId); await approve(admin, lines[x2].transactionId);
    eq((await deliver(acc, P, orderId, lines[x1].id, 'Delivered')).title, 'Program.ProofRequired', 'proof required');
    eq((await deliver(acc, P, orderId, lines[x3].id, 'NotReceived')).title, 'Program.NoteRequired', 'note required');
    eq((await deliver(acc, P, orderId, lines[x1].id, 'Delivered', { file: true })).status, 204, 'delivered');
    const proof = await fetch(`${API_URL}${base(P)}/orders/${orderId}/lines/${lines[x1].id}/proof`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(proof.status, 200, 'proof reads back'); eq(Buffer.from(await proof.arrayBuffer()).length, PNG.length, 'proof bytes');
    eq((await deliver(acc, P, orderId, lines[x1].id, 'Delivered', { file: true })).title, 'Program.LineConfirmed', 'once');
    eq((await deliver(acc, P, orderId, lines[x2].id, 'Delivered', { file: true })).status, 204, 'f2 delivered');
    eq((await order(P, orderId)).order.status, 'Approved', 'still open with one line left');
    eq((await deliver(acc, P, orderId, lines[x3].id, 'NotReceived', { note: 'KPROOF لم يستلم' })).status, 204, 'f3 not received');
    const o = await order(P, orderId);
    eq(`${o.order.status}/${o.order.confirmedCount}`, 'Completed/3', 'completed');
  });

  await s.proof('6', 'emergency order: a reason is required', async () => {
    await expectError('POST', `${base(P)}/orders/emergency`, acc, { enrollmentId: e3, kind: 'Cash', amount: 50, programItemId: null, quantity: null, needLineId: null, reason: '' }, 400);
    const id = (await api('POST', `${base(P)}/orders/emergency`, acc, { enrollmentId: e3, kind: 'Cash', amount: 50, programItemId: null, quantity: null,
      needLineId: null, reason: 'KPROOF حالة طارئة' }, [201])).id;
    const o = await order(P, id);
    eq(`${o.order.isEmergency}/${o.lines[0].funding}/${num(o.order.value)}`, 'true/Pool/50', 'emergency from the pool');
    await api('POST', `${base(P)}/orders/${id}/cancel`, acc, { reason: 'KPROOF إلغاء' }, [204]);
  });

  // goods program: an item with 10 in stock
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const item = await plainItem(admin, `KPROOF-صنف أوامر ${tag}`, await group(admin, 'مواد غذائية'), piece);
  const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: `KP3-${tag}`, nameAr: `KPROOF مخزن أوامر ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF prg3' })).id;
  const ob = await api('POST', '/api/inventory/opening-balances', admin, {
    header: { postingDate: today, sourceWarehouseId: null, targetWarehouseId: wh, receiptKind: null, supplierId: null, issueTo: null, familyId: null,
      beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF prg3' },
    lines: [{ itemId: item, uomId: null, qty: 10, rate: 7, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
      serialNumbers: null, autoNumber: false, unitIds: null, notes: null }] });
  await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
  const G = await program('عيني', { supportsCash: false, supportsGoods: true });
  const progItem = (await api('POST', `${base(G)}/items`, admin, { itemId: item, price: 12, warehouseId: wh }, [201])).id;
  await activate(G);
  const gFam = await family(5);
  const gEnr = await enroll(G, gFam);

  await s.proof('7', 'goods: edited unit value, a Draft family issue from Inventory, submitted, delivered, completed', async () => {
    const gx = await entry(G, gEnr, { kind: 'Goods', programItemId: progItem, quantity: 3 });
    eq((await due(G)).rows.find((r) => r.entryId === gx).funding, 'Stock', 'stock covers it');
    const oid = (await api('POST', `${base(G)}/orders`, acc, { kind: 'Goods', rows: [{ entryId: gx, dueDate: today }] }, [201])).id;
    const line = (await order(G, oid)).lines[0];
    eq(`${line.funding}/${num(line.unitValue)}/${num(line.value)}`, 'Stock/12/36', 'program price');
    await api('POST', `${base(G)}/orders/${oid}/approve`, fm, { accountId: null, categoryId: null, paymentMethod: null, unitValues: [{ lineId: line.id, unitValue: 9 }] }, [204]);
    let l = null;
    for (let i = 0; i < 40 && !l?.issueDocumentId; i++) { await sleep(500); l = (await order(G, oid)).lines[0]; }
    if (!l?.issueDocumentId) fail('no stock issue was created from the outbox');
    eq(`${num(l.unitValue)}/${num(l.value)}/${l.issueStatus}`, '9/27/Draft', 'edited value; a Draft issue');
    const doc = sql1(`select "IssueTo" || '/' || "FamilyId" || '/' || "Status" from inv."StockDocuments" where "Id" = '${l.issueDocumentId}'`);
    log(`  issue ${l.issueNumber}: ${doc}`);
    eq((await deliver(acc, G, oid, l.id, 'Delivered', { file: true })).title, 'Program.NotPaidYet', 'issue not submitted yet');
    await api('POST', `/api/inventory/stock-issues/${l.issueDocumentId}/submit`, admin, {});
    eq(num(sql1(`select "ActualQty" from inv."StockBalances" where "ItemId" = '${item}' and "WarehouseId" = '${wh}'`)), 7, 'stock went down by 3');
    eq((await deliver(acc, G, oid, l.id, 'Delivered', { file: true })).status, 204, 'delivered');
    eq((await order(G, oid)).order.status, 'Completed', 'completed');
  });

  await s.proof('8', 'cancel frees rows; a program with an open order can\'t close', async () => {
    const gx = await entry(G, gEnr, { kind: 'Goods', programItemId: progItem, quantity: 2 });
    const o1 = (await api('POST', `${base(G)}/orders`, acc, { kind: 'Goods', rows: [{ entryId: gx, dueDate: today }] }, [201])).id;
    await api('POST', `${base(G)}/orders/${o1}/cancel`, acc, { reason: 'KPROOF إلغاء' }, [204]);
    const o2 = (await api('POST', `${base(G)}/orders`, acc, { kind: 'Goods', rows: [{ entryId: gx, dueDate: today }] }, [201])).id;
    await api('POST', `${base(G)}/enrollments/${gEnr}/exit`, admin, { reason: 'KPROOF خروج', settlement: 'ToPool' }, [204]);
    await expectError('POST', `${base(G)}/close`, admin, { reason: 'KPROOF إغلاق' }, 409, 'Program.HasOpenOrders');
    await api('POST', `${base(G)}/orders/${o2}/cancel`, acc, { reason: 'KPROOF إلغاء' }, [204]);
    await api('POST', `${base(G)}/close`, admin, { reason: 'KPROOF إغلاق' }, [204]);
  });

  await s.proof('9', 'gates: the Storekeeper 403 on orders, the accountant 403 on approve', async () => {
    eq((await request('GET', `${base(P)}/orders`, { token: f.tokens.sk })).status, 403, 'storekeeper');
    eq((await request('POST', `${base(P)}/orders/${orderId}/approve`, { token: acc, body: {} })).status, 403, 'accountant approve');
  });

  return s.results;
}
