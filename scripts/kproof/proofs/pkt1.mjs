// PKT1 (association_docs#221, #222, #223, #158): every sponsorship program has a pocket of its own inside «صندوق الكفالات», an order is
// paid from it, and closing the program moves what is left. Proofs:
//   0  setup: a sponsorship officer (may execute, may not post), a finance manager (may post, may not take from pockets), two boxes
//   1  a new program gets its own pocket: never shared, never below zero, no settings, stopped only with its program; the fund that
//      holds it can't stop; no other module is offered it; the list has the parent's pockets as one sum
//   2  a receipt into a pocket names a sponsor: none, or a vendor, is 400; a stopped sponsor is 409
//   3  money out by hand needs the permission and a reason
//   4  an order executed with an account is paid at once
//   5  a short pocket: declined, the order stays unpaid; accepted, the general fund's part is one linked transfer
//   6  without the permission to post: a Draft; it is unpaid until whoever may post does, and a short pocket is asked about then too
//   7  two people paying at once can't spend the pocket twice
//   8  one order for two families: each family's page has its own share; the documents list finds it by sponsor, by both families
//   9  a sponsor's page: what each paid in, and the program's whole spending beside it; amounts null for who may not see money
//  10  a sponsor's payment that waits, a Finance Draft that waits: the program can't close
//  11  closing with money on two accounts: a target and a reason, the permission; one transfer for each account; every total stays;
//      the closed pocket refuses a posting and a reversal
//  12  closing an empty program asks for nothing
//  14  a completed order whose document is reversed can be cancelled and is due again; a program's long name still makes its pocket
//  13  closing while a payment posts: the money is moved or the payment is refused, never left in a stopped pocket
// Every money proof ends with fin_balance_check.sql and fin_party_check.sql (0 rows each).
import { api, eq, fail, familyBody, familyHead, ok, request, sql1, suite, today, waitFor } from './lib.mjs';
import {
  apiLogCount, categoryId, concurrently, createAccount, expectError, financeFixture, FUND, income, pocketOf, postSpnPayment, reverse, submit, txn,
} from './finlib.mjs';
import { assertParty } from './pty.mjs';
import { newUser } from './rvlib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const T = '/api/finance/transactions';
const FUNDS = '/api/finance/funds';
const SPS = '/api/spn/sponsorships';
const ORDERS = '/api/spn/orders';

export default async function pkt1(f) {
  const s = suite('pkt1');
  const { admin } = f.tokens;
  const tag = `PKT${Date.now().toString(36).toUpperCase()}`;
  const fm = (await financeFixture(f)).tokens.financemanager;
  const GEN = FUND.general();
  const ctx = {};

  const total = (fund) => Number(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "FundId" = '${fund}'`));
  const onAccount = (fund, account) => Number(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "FundId" = '${fund}' and "AccountId" = '${account}'`));
  const everything = () => sql1('select sum("Balance") from fin."FinancialAccounts"');
  const docOf = (source) => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${source}'`);
  const supplier = async (label, type = 'DonorIndividual') => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: type, phone: '0106' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF pkt1' }, [201])).id;
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (label) => (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-أسرة ${label} ${tag}`,
    head: familyHead(`KPROOF-أسرة ${label} ${tag}`), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;

  /** An active program with one sponsor who pays everything. */
  const program = async (label, more = '') => {
    const name = `KPROOF-برنامج ${label} ${tag}${more}`;
    const sponsor = await supplier(label);
    const id = (await api('POST', SPS, admin, {
      type: 'Direct', sponsorship: { nameAr: name, targetFamilies: null, startDate: today(), endDate: null, notes: null },
      sponsor: { supplierId: sponsor, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today(), endDate: null, notes: null },
    }, [201])).id;
    await api('POST', `${SPS}/${id}/activate`, admin, undefined, [204]);
    return { id, name, sponsor, member: (await api('GET', `${SPS}/${id}`, admin)).members[0].id, pocket: await pocketOf(id) };
  };
  const record = async (p, amount, member = p.member) => (await api('POST', `${SPS}/${p.id}/payments`, admin,
    { memberId: member, amount, paidOn: today(), reference: 'KPROOF', notes: null }, [201])).id;
  /** A payment of the program's sponsor, posted at once on `account`. */
  const paid = async (p, amount, account = ctx.box, member = p.member) => {
    const id = await record(p, amount, member);
    await api('POST', `/api/spn/payments/${id}/confirm`, admin, { accountId: account }, [204]);
    return id;
  };
  /** An order of one new need for each [family, amount]. */
  const order = async (p, lines) => {
    const needs = [];
    for (const [familyId, amount] of lines) {
      const id = (await api('POST', `/api/spn/families/${familyId}/needs`, admin, {
        need: { beneficiaryId: null, titleAr: `KPROOF مصروف ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: today(),
          endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
        cost: { quantity: null, unitPrice: null, amount }, cashAlternative: null }, [201])).id;
      await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
      await api('POST', `${SPS}/${p.id}/assignments`, admin, { needId: id, memberId: null, fromDate: today() }, [201]);
      needs.push(id);
    }
    const rows = (await api('GET', `/api/spn/due?sponsorshipId=${p.id}`, admin)).rows.filter((r) => needs.includes(r.needId));
    eq(rows.length, lines.length, 'the needs are due');
    return (await api('POST', ORDERS, admin, { sponsorshipId: p.id, kind: 'Cash', rows: rows.map((r) => ({ assignmentId: r.assignmentId, day: r.day })), notes: 'KPROOF' }, [201])).id;
  };
  const pay = (id, body, token = admin) => request('POST', `${ORDERS}/${id}/execute`, { token, body });
  const state = async (id) => {
    const { order: o } = await api('GET', `${ORDERS}/${id}`, admin);
    return `${o.status} ${o.financeState ?? '-'}`;
  };
  const answer = (r) => `${r.status} ${r.data?.title ?? ''}`.trim();
  const hand = async (kind, body) => (await api('POST', `/api/finance/${kind}`, fm, {
    date: today(), accountId: ctx.box, categoryId: categoryId(kind === 'incomes' ? 'DONATIONS' : 'GENERAL-EXP'), paymentMethod: null, reference: null,
    notes: null, ...body }, [201])).id;
  const post = (id, token = fm, body = undefined) => request('POST', `${T}/${id}/submit`, { token, body });
  const close = (p, body = {}, token = admin) => request('POST', `${SPS}/${p.id}/close`, { token, body: { on: today(), ...body } });

  await s.proof(0, 'setup', async () => {
    ctx.officer = (await newUser(admin, 'pkt1officer', ['SponsorshipOfficer'])).token;
    ctx.box = await createAccount(fm, { nameAr: `KPROOF-PKT خزينة ${tag}`, fundId: GEN, opening: 3000 });
    ctx.bank = await createAccount(fm, { nameAr: `KPROOF-PKT بنك ${tag}`, fundId: GEN, opening: 1000 });
    ctx.families = [await family('أ'), await family('ب')];
    ctx.a = await program('أ');
    ctx.b = await program('ب');
  });

  await s.proof(1, 'a new program has its own pocket: not shared, not settable, not offered elsewhere, one sum in the list', async () => {
    const { a, b } = ctx;
    ok(a.pocket !== b.pocket, 'two programs, two pockets');
    const all = await api('GET', `${FUNDS}?includeInactive=true`, fm);
    const row = all.find((x) => x.id === a.pocket) ?? fail('the pocket is not listed');
    const parent = all.find((x) => x.id === row.parentFundId) ?? fail('the pocket has no fund around it');
    eq(`${row.nameAr} ${row.isActive} ${row.allowNegative} ${row.balance}`, `${a.name} true false 0`, 'the pocket');
    eq(parent.servesModule, 'Sponsorships', 'it is inside the fund that serves the sponsorships');
    const inside = all.filter((x) => x.parentFundId === parent.id);
    eq(`${parent.pockets.count} ${parent.pockets.balance}`, `${inside.filter((x) => x.isActive).length} ${inside.reduce((n, x) => n + x.balance, 0)}`, 'the parent\'s sum');
    await expectError('PUT', `${FUNDS}/${a.pocket}`, admin, { nameAr: 'KPROOF', notes: null }, 409, 'Finance.PocketSettings');
    await expectError('POST', `${FUNDS}/${a.pocket}/status`, admin, { isActive: false }, 409, 'Finance.PocketSettings');
    await expectError('POST', `${FUNDS}/${parent.id}/status`, admin, { isActive: false }, 409, 'Finance.FundHasPockets');
    let refused = false;
    try {
      sql1(`update spn."Sponsorships" set "FundId" = '${a.pocket}' where "Id" = '${b.id}'`);
    } catch (e) {
      refused = /UX_Sponsorships_FundId/.test(`${e.stderr ?? ''}${e.message ?? ''}`);
    }
    ok(refused, 'the database refuses a shared pocket');
  });

  await s.proof(2, 'a receipt into a pocket names its sponsor, and not a stopped one', async () => {
    const { a } = ctx;
    const nameless = await hand('incomes', { amount: 10, fundId: a.pocket, sourceSupplierId: null, sourceText: 'فاعل خير' });
    eq(answer(await post(nameless)), '400 Finance.PocketNeedsSponsor', 'no sponsor');
    const good = await hand('incomes', { amount: 40, fundId: a.pocket, sourceSupplierId: a.sponsor, sourceText: null });
    eq(answer(await post(good)), '204', 'the sponsor by name');
    const gone = await supplier('موقوف');
    const late = await hand('incomes', { amount: 10, fundId: a.pocket, sourceSupplierId: gone, sourceText: null });
    await api('PUT', `/api/suppliers/${gone}/active`, admin, { isActive: false }, [204]);
    eq(answer(await post(late)), '409 Party.Inactive', 'a stopped sponsor');
    for (const id of [nameless, late]) await api('POST', `${T}/${id}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    eq(total(a.pocket), 40, 'only the named one is in the pocket');
    assertParty('pkt1 2');
  });

  await s.proof(3, 'money out by hand needs the permission and a reason', async () => {
    const { a } = ctx;
    const out = await hand('expenses', { amount: 15, fundId: a.pocket, payeeSupplierId: null, payeeFamilyId: null, payeeText: 'KPROOF' });
    eq(answer(await post(out)), '403 Finance.PocketNotPermitted', 'the finance manager');
    eq(answer(await post(out, admin)), '400 Finance.PocketReasonRequired', 'with the permission, without a reason');
    await api('POST', `${T}/${out}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    const why = await hand('expenses', { amount: 15, fundId: a.pocket, payeeSupplierId: null, payeeFamilyId: null, payeeText: 'KPROOF', notes: 'KPROOF سبب' });
    eq(answer(await post(why, admin)), '204', 'with both');
    const move = (await api('POST', '/api/finance/fund-transfers', fm, { date: today(), amount: 500, fundId: a.pocket, toFundId: GEN, accountId: ctx.box, reference: null, notes: 'KPROOF سبب' }, [201])).id;
    eq(answer(await post(move)), '403 Finance.PocketNotPermitted', 'a transfer out');
    const short = await post(move, admin);
    eq(`${answer(short)} ${short.data?.canTakeRest} ${short.data?.canGoBelowZero}`, '409 Finance.FundShort false false', 'a transfer never takes more than the pocket has');
    await api('POST', `${T}/${move}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    eq(total(a.pocket), 25, 'the pocket');
    assertParty('pkt1 3');
  });

  await s.proof(4, 'an order executed with an account is paid at once', async () => {
    const { b, families } = ctx;
    await paid(b, 300);
    const o = await order(b, [[families[0], 200]]);
    const check = await api('GET', `${ORDERS}/${o}/execute-check`, admin);
    eq(`${check.total} ${check.canPost} ${check.accounts.some((x) => x.id === ctx.box)}`, '200 true true', 'the check');
    eq(answer(await pay(o, { accountId: ctx.box })), '204', 'executed');
    eq(`${await state(o)} ${total(b.pocket)}`, 'Executed Posted 100', 'paid, from the pocket');
    await new Promise((r) => { setTimeout(r, 3000); }); // the outbox delivers the order's event: nothing more to do
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${o}'`), '1', 'one document');
    assertParty('pkt1 4');
  });

  await s.proof(5, 'a short pocket: declined, nothing happens; accepted, the general fund\'s part comes with it', async () => {
    const { b, families } = ctx;
    const o = await order(b, [[families[0], 160]]);
    const asked = await pay(o, { accountId: ctx.box });
    eq(answer(asked), '409 Finance.FundShort', 'the question');
    const q = asked.data;
    eq(`${q.fundName} ${q.has} ${q.needed} ${q.missing} ${q.canTakeRest} ${q.canGoBelowZero}`, `${b.name} 100 160 60 true false`, 'its figures; below zero is never offered');
    eq(`${await state(o)} ${total(b.pocket)}`, 'Prepared - 100', 'declined: unpaid, nothing written');
    eq(answer(await pay(o, { accountId: ctx.box, consent: { missing: 50, fromGeneral: true } })), '409 Finance.FundShort', 'an older answer asks again');
    eq(answer(await pay(o, { accountId: ctx.box, consent: { missing: 60, fromGeneral: false } })), '409 Finance.FundShort', 'below zero is refused');
    const before = total(GEN);
    eq(answer(await pay(o, { accountId: ctx.box, consent: { missing: 60, fromGeneral: true } })), '204', 'accepted');
    eq(`${await state(o)} ${total(b.pocket)} ${before - total(GEN)}`, 'Executed Posted 0 60', 'paid, the pocket is empty, 60 from the general fund');
    eq((await txn(fm, docOf(o))).linked.map((l) => l.amount).join(), '60', 'one linked transfer');
    assertParty('pkt1 5');
  });

  await s.proof(6, 'without the permission to post: a Draft, unpaid until it is posted, and the question comes then', async () => {
    const { b, families } = ctx;
    const o = await order(b, [[families[1], 80]]);
    eq((await api('GET', `${ORDERS}/${o}/execute-check`, ctx.officer)).canPost, false, 'the officer may not post');
    eq(answer(await pay(o, { accountId: ctx.box }, ctx.officer)), '403 Spn.PostNotPermitted', 'with an account');
    eq(answer(await pay(o, { accountId: null }, ctx.officer)), '204', 'without: executed');
    const doc = await waitFor(() => docOf(o), 'the Draft');
    eq(`${await state(o)} ${total(b.pocket)}`, 'Executed Waiting 0', 'it waits to be posted');
    ok(!(await api('GET', `/api/spn/due?sponsorshipId=${b.id}`, admin)).rows.some((r) => r.familyId === families[1]), 'its family isn\'t offered again');
    const d = await txn(fm, doc);
    await api('PUT', `${T}/${doc}`, fm, { date: d.date, amount: d.amount, accountId: ctx.box, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: null,
      sourceText: null, payeeSupplierId: null, payeeFamilyId: d.payeeFamilyId ?? null, payeeText: d.payeeText ?? null, reference: d.reference, notes: d.notes,
      fromAccountId: null, toAccountId: null }, [204]);
    eq(answer(await post(doc)), '409 Finance.FundShort', 'whoever posts it is asked');
    eq(answer(await post(doc, fm, { consent: { missing: 80, fromGeneral: true } })), '204', 'and answers');
    eq(await state(o), 'Executed Posted', 'paid now');
    assertParty('pkt1 6');
  });

  await s.proof(7, 'two people paying at once can\'t spend the pocket twice', async () => {
    const { b, families } = ctx;
    await paid(b, 100);
    const [one, two] = [await order(b, [[families[0], 90]]), await order(b, [[families[1], 90]])];
    const deadlocks = process.env.AMS_API_LOG ? apiLogCount('40P01') : null;
    const answers = (await concurrently(() => pay(one, { accountId: ctx.box }), () => pay(two, { accountId: ctx.box }))).map(answer).sort();
    eq(answers.join(', '), '204, 409 Finance.FundShort', 'one paid, one asked');
    eq(total(b.pocket), 10, 'the pocket');
    if (deadlocks !== null) eq(apiLogCount('40P01'), deadlocks, 'no deadlock');
    const left = (await state(one)).startsWith('Prepared') ? one : two;
    await api('POST', `${ORDERS}/${left}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    assertParty('pkt1 7');
  });

  await s.proof(8, 'one order for two families: each has its share, and the documents list finds it by either', async () => {
    const { b, families } = ctx;
    await paid(b, 190);
    const o = await order(b, [[families[0], 120], [families[1], 70]]);
    eq(answer(await pay(o, { accountId: ctx.box })), '204', 'paid');
    const doc = docOf(o);
    for (const [familyId, amount] of [[families[0], 120], [families[1], 70]]) {
      const row = (await api('GET', `/api/finance/families/${familyId}/payments`, fm)).items.find((i) => i.transactionId === doc) ?? fail('not on the family\'s page');
      eq(`${row.amount} ${row.source}`, `${amount} Sponsorship`, 'its own share');
      const found = await api('GET', `${T}?partyType=Family&partyId=${familyId}&size=200`, fm);
      ok(found.items.some((i) => i.id === doc), 'found by the family');
    }
    const bySponsor = await api('GET', `${T}?partyType=Sponsor&partyId=${b.sponsor}&size=200`, fm);
    ok(bySponsor.items.length >= 3 && bySponsor.items.every((i) => i.type === 'Income'), 'found by the sponsor: their receipts');
    const spent = await api('GET', `/api/finance/reports/family-received?familyId=${families[0]}`, fm);
    ok(spent.lines.some((l) => l.payerType === 'Program' && l.payerNameAr === b.name && l.amount >= 120), `the program is the payer: ${JSON.stringify(spent.lines)}`);
    assertParty('pkt1 8');
  });

  await s.proof(9, 'a sponsor\'s page: what each paid in, and the program\'s spending, which they share', async () => {
    const p = { name: `KPROOF-دفعة ${tag}` };
    p.id = (await api('POST', SPS, admin, { type: 'Batch', sponsorship: { nameAr: p.name, targetFamilies: 2, startDate: today(), endDate: null, notes: null }, sponsor: null }, [201])).id;
    const sponsors = [await supplier('أول'), await supplier('ثان')];
    const members = [];
    for (const supplierId of sponsors) {
      members.push((await api('POST', `${SPS}/${p.id}/members`, admin, { supplierId, share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null,
        startDate: today(), endDate: null, notes: null }, [201])).id);
    }
    await api('POST', `${SPS}/${p.id}/activate`, admin, undefined, [204]);
    p.pocket = await pocketOf(p.id);
    await paid(p, 100, ctx.box, members[0]);
    const mistake = await paid(p, 30, ctx.box, members[0]);
    await submit(fm, await reverse(fm, docOf(mistake)));
    await paid(p, 60, ctx.box, members[1]);
    await api('POST', `/api/spn/payments/${await record(p, 25, members[1])}/confirm`, admin, undefined, [204]);
    eq(answer(await pay(await order(p, [[ctx.families[0], 150]]), { accountId: ctx.box })), '204', 'the program spends from both');
    const read = async (who, token) => {
      const m = await api('GET', `/api/finance/sponsors/${who}/money`, token);
      return [m.paidIn, m.waiting, ...m.funds.map((x) => `${x.nameAr}:${x.isProgram}:${x.paidIn}:${x.programSpent}`)].join(' ');
    };
    await waitFor(async () => (await read(sponsors[1], fm)).startsWith('60 25'), 'the waiting receipt');
    eq(await read(sponsors[0], fm), `100 0 ${p.name}:true:100:150`, 'the first, without the reversed receipt');
    eq(await read(sponsors[1], fm), `60 25 ${p.name}:true:60:150`, 'the second');
    const own = await api('GET', `${SPS}/${p.id}/money`, admin);
    eq(`${own.received} ${own.spent} ${own.fund.balance} ${own.members.find((m) => m.supplierId === sponsors[0]).paid}`, '185 150 35 100', 'the program\'s own figures leave the reversed receipt out too');
    eq(await read(sponsors[0], ctx.officer), `  ${p.name}:true:null:null`, 'the officer: null, never 0');
    assertParty('pkt1 9');
  });

  await s.proof(14, 'a completed order whose document is reversed can be cancelled, and its family is due again; a long name', async () => {
    const p = await program('طويل', ' طويل'.repeat(30));
    eq(sql1(`select length("NameAr") <= 150 from fin."Funds" where "Id" = '${p.pocket}'`), 't', 'the pocket is made with the name cut');
    await paid(p, 50);
    const o = await order(p, [[ctx.families[1], 50]]);
    eq(answer(await pay(o, { accountId: ctx.box })), '204', 'paid');
    const line = (await api('GET', `${ORDERS}/${o}`, admin)).lines[0].id;
    const form = new FormData();
    form.set('delivered', 'false');
    form.set('note', 'KPROOF لم يحضر');
    const said = await fetch(`${BASE}${ORDERS}/${o}/lines/${line}/confirm`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    eq(`${said.status} ${await state(o)}`, '204 Completed Posted', 'the last line completes it');
    await expectError('POST', `${ORDERS}/${o}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Spn.OrderCannotCancel');
    await submit(fm, await reverse(fm, docOf(o)));
    eq(`${await state(o)} ${total(p.pocket)}`, 'Completed Reversed 50', 'the money is back');
    await api('POST', `${ORDERS}/${o}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    ok((await api('GET', `/api/spn/due?sponsorshipId=${p.id}`, admin)).rows.some((r) => r.familyId === ctx.families[1]), 'due again');
    assertParty('pkt1 14');
  });

  await s.proof(10, 'what waits stops the closing', async () => {
    const p = await program('منتظر');
    const waits = await record(p, 20);
    eq(answer(await close(p)), '409 Spn.PaymentsWaiting', 'a payment not confirmed');
    await api('POST', `/api/spn/payments/${waits}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    const draft = await hand('incomes', { amount: 5, fundId: p.pocket, sourceSupplierId: p.sponsor, sourceText: null });
    eq((await api('GET', `${SPS}/${p.id}/close-check`, admin)).waiting, 1, 'the check counts it');
    eq(answer(await close(p)), '409 Finance.PocketHasWaiting', 'a Draft in Finance');
    eq(sql1(`select "Status" from spn."Sponsorships" where "Id" = '${p.id}'`), '2', 'the program goes on');
    await api('POST', `${T}/${draft}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    ctx.empty = p;
  });

  await s.proof(11, 'closing with money on two accounts: one transfer each, every total stays, and the pocket is shut', async () => {
    const p = await program('إغلاق');
    const first = await paid(p, 400);
    await paid(p, 250, ctx.bank);
    const check = await api('GET', `${SPS}/${p.id}/close-check`, admin);
    eq(`${check.hasMoney} ${check.canMove} ${check.balance} ${check.parts.map((x) => x.amount).sort().join('+')}`, 'true true 650 250+400', 'the check');
    const own = await api('GET', `${SPS}/${p.id}/close-check`, ctx.officer);
    eq(`${own.hasMoney} ${own.canMove} ${own.balance} ${own.parts.length}`, 'true false null 0', 'the officer learns only that there is money');
    eq(answer(await close(p, { toFundId: GEN, reason: 'KPROOF' }, ctx.officer)), '403 Finance.PocketNotPermitted', 'the officer');
    for (const body of [{}, { toFundId: GEN }, { reason: 'KPROOF' }]) eq(answer(await close(p, body)), '400 Finance.PocketTargetRequired', JSON.stringify(body));
    const before = { all: everything(), gen: total(GEN), box: onAccount(GEN, ctx.box), bank: onAccount(GEN, ctx.bank) };
    eq(answer(await close(p, { toFundId: GEN, reason: 'KPROOF انتهى' })), '204', 'closed');
    eq(`${total(p.pocket)} ${total(GEN) - before.gen} ${onAccount(GEN, ctx.box) - before.box} ${onAccount(GEN, ctx.bank) - before.bank}`, '0 650 400 250', 'the money moved, on its own accounts');
    eq(everything(), before.all, 'no account\'s balance changed');
    eq(sql1(`select count(*) || ' ' || count(distinct "AccountId") || ' ' || bool_and("Notes" like '%KPROOF انتهى%') from fin."FinancialTransactions"
      where "Type" = 6 and "FundId" = '${p.pocket}' and "Status" = 3`), '2 2 true', 'one transfer for each account, with the reason');
    eq(sql1(`select f."IsActive" || ' ' || s."Status" from spn."Sponsorships" s join fin."Funds" f on f."Id" = s."FundId" where s."Id" = '${p.id}'`), 'false 4', 'both are closed');
    const undo = await request('POST', `${T}/${docOf(first)}/reverse`, { token: fm, body: { reason: 'KPROOF' } });
    eq(undo.status === 201 ? answer(await post(undo.data.id)) : answer(undo), '409 Finance.FundInactive', 'its documents are not reversed any more');
    assertParty('pkt1 11');
  });

  await s.proof(12, 'closing an empty program asks for nothing', async () => {
    eq((await api('GET', `${SPS}/${ctx.empty.id}/close-check`, ctx.officer)).hasMoney, false, 'nothing in it');
    eq(answer(await close(ctx.empty, {}, ctx.officer)), '204', 'the officer closes it');
    eq(sql1(`select "IsActive"::text from fin."Funds" where "Id" = '${ctx.empty.pocket}'`), 'false', 'the pocket stopped');
  });

  await s.proof(13, 'closing while a receipt posts: no money is left in a stopped pocket', async () => {
    const deadlocks = process.env.AMS_API_LOG ? apiLogCount('40P01') : null;
    const seen = [];
    for (let i = 0; i < 6; i += 1) {
      const p = await program(`سباق ${i}`);
      await paid(p, 10);
      const gift = await hand('incomes', { amount: 7, fundId: p.pocket, sourceSupplierId: p.sponsor, sourceText: null });
      // The receipt is a Draft: the closing sees it waiting, or sees it posted and moves it.
      const [closed, posted] = (await concurrently(() => close(p, { toFundId: GEN, reason: 'KPROOF' }), () => post(gift))).map(answer);
      seen.push(`${closed} / ${posted}`);
      const running = sql1(`select "IsActive"::text from fin."Funds" where "Id" = '${p.pocket}'`) === 'true';
      ok(running || total(p.pocket) === 0, `round ${i}: ${closed} / ${posted}: a stopped pocket is empty`);
      eq(running ? closed : posted, running ? '409 Finance.PocketHasWaiting' : '204', `round ${i}: ${closed} / ${posted}`);
    }
    if (deadlocks !== null) eq(apiLogCount('40P01'), deadlocks, 'no deadlock');
    ok(seen.length === 6, seen.join(', '));
    assertParty('pkt1 13');
  });

  return s.results;
}
