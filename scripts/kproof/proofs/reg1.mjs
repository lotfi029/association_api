// REG1 («الحركات», ticket 149): the register's one search box finds a name, a number or an amount, and a hit never tells more
// than the row itself shows this caller. Each run makes its own KPROOF data, tagged with the run's tag.
//
//   0  setup: accounts of three funds, a vendor, a sponsor, a family with one member, a borrower and one document of every kind
//   1  a name: supplier, sponsor (his income and its posted reversal), family, free payee, free source, borrower - exactly their
//      documents, and the row shows the name found; a reversal, Draft or posted, is found and named by its original's party
//   2  the number, the reference and the statement, as before
//   3  an amount in every writing: 1500 / 1,500 / 1500.00 / Arabic-Indic digits, with their separators; a near amount and a badly
//      grouped number find nothing
//   4  %, _ and \ are letters, never wildcards
//   5  fund scope: a kitchen-fund-only accountant finds no name, amount or number of another fund; a total of 0 says so too
//   6  what the row does not show is not found: a member, a phone, a national id, a free text standing behind a supplier; and the
//      number of a health-hidden need, while the family it pays is found as the row names it
//   7  paging: the pages of a search hold every row once and the total is theirs
//   8  every filter together with a search = the search's rows that pass the filter
//   9  the whole register, for the admin and for the scoped accountant: a search = the rows whose shown texts hold it
//  10  toFundNameAr: the other fund of a transfer between funds, null inside one fund and when it is out of scope
// The runner ends with the balance and party checks (0 rows each).
// Not proved here: Finance.SearchTooBroad (it needs more than 20,000 names).
import { api, dayOffset, eq, familyBody, familyHead, freshNationalId, log, ok, sql, sql1, suite, today } from './lib.mjs';
import { categoryId, createAccount, expense, financeFixture, FUND, income, reverse, submit, txn, fundOf, feedNeeds, fundTransfer } from './finlib.mjs';
import { borrower, collect, loanAccount, payout, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';

const T = '/api/finance/transactions';
const MEDICAL = '0f1c0205-0000-7000-8000-000001000000'; // the need category root that is health data (nwf)
const sorted = (ids) => [...ids].sort().join(' ');
const arabic = (text) => text.replace(/[0-9]/g, (d) => String.fromCharCode(0x0660 + Number(d)));
const phone = () => `0109${String(Math.floor(Math.random() * 9e6) + 1e6)}`;

export default async function reg1(f) {
  const s = suite('reg1');
  const { admin } = f.tokens;
  const { tag } = f;
  const note = `KPROOF-REG1 ${tag}`;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const ka = fin.tokens.kitchenaccountant;
  const accountant = fin.tokens.accountant; // sees every fund; no Members.Health
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const ctx = {};
  const doc = {}; // what → document id
  const name = {
    vendor: `مورد الأقمشة ${tag}`, sponsor: `كافل الأيتام ${tag}`, family: `أسرة الحارث ${tag}`, member: `رب البيت ${tag}`,
    payee: `سباك الحي ${tag}`, source: `صندوق المسجد ${tag}`, behind: `نص خلف المورد ${tag}`,
  };

  /** Every page of the list, as { rows, total }; fails when a page's total changes or a row comes twice. */
  const find = async (query, token = admin, size = 200) => {
    const rows = [];
    let total;
    for (let page = 1; ; page += 1) {
      const body = await api('GET', `${T}?${new URLSearchParams({ size, page, ...query })}`, token);
      total ??= body.totalCount;
      eq(body.totalCount, total, 'the same total on every page');
      rows.push(...body.items);
      if (body.items.length === 0 || rows.length >= total) break;
    }
    eq(new Set(rows.map((r) => r.id)).size, rows.length, 'no row twice');
    eq(rows.length, total, 'the total is the number of rows');
    return { rows, total };
  };
  const ids = async (query, token = admin) => sorted((await find(query, token)).rows.map((r) => r.id));
  /** The search finds exactly these documents. */
  const only = async (search, expected, what, token = admin) => {
    const { rows, total } = await find({ search }, token);
    eq(sorted(rows.map((r) => r.id)), sorted(expected), `${what} «${search}»`);
    eq(total, expected.length, `${what}: the total`);
    return rows;
  };

  await s.proof(0, 'setup: one document of every kind', async () => {
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-REG1 خزينة ${tag}`, fundId: GEN, opening: 50000 });
    ctx.cash2 = await createAccount(fm, { nameAr: `KPROOF-REG1 خزينة ثانية ${tag}`, fundId: GEN, opening: 0 });
    ctx.kitchenCash = await createAccount(fm, { nameAr: `KPROOF-REG1 خزينة المطبخ ${tag}`, fundId: KIT, opening: 50000 });
    ctx.supplierPhone = phone();
    const supplier = async (nameAr, supplierType) => (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-${nameAr}`, supplierType, phone: ctx.supplierPhone, email: null, address: null, contactPerson: null, taxNumber: null, notes: note }, [201])).id;
    ctx.vendor = await supplier(name.vendor, 'Vendor');
    ctx.sponsor = await supplier(name.sponsor, 'DonorIndividual');
    const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1`);
    ctx.familyPhone = phone();
    ctx.memberNid = freshNationalId();
    ctx.family = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-${name.family}`, phone: ctx.familyPhone, caseTypeIds: [caseType],
      head: familyHead(`KPROOF-${name.member}`, { nationalId: ctx.memberNid }) }), [201])).id;

    // An amount no document has yet, with and without piastres.
    do ctx.amount = 1001 + Math.floor(Math.random() * 8900);
    while (sql1(`select count(*) from fin."FinancialTransactions" where "Amount" in (${ctx.amount}, ${ctx.amount}.25)`) !== '0');

    doc.vendor = await expense(admin, { accountId: ctx.cash, amount: ctx.amount, payeeSupplierId: ctx.vendor, payeeText: name.behind, notes: note });
    doc.vendorKitchen = await expense(admin, { accountId: ctx.kitchenCash, amount: 11, payeeSupplierId: ctx.vendor, payeeText: name.behind, notes: note });
    doc.sponsor = await income(admin, { accountId: ctx.cash, amount: 12, category: 'DONATIONS', sourceSupplierId: ctx.sponsor, sourceText: null, notes: note });
    doc.family = await expense(admin, { accountId: ctx.cash, amount: 13, payeeFamilyId: ctx.family, payeeText: null, notes: note });
    doc.payee = await expense(fm, { accountId: ctx.cash, amount: Number(`${ctx.amount}.25`), payeeText: name.payee, notes: note });
    doc.source = await income(fm, { accountId: ctx.cash, amount: 14, sourceText: name.source, date: dayOffset(-3), notes: note });
    ctx.reference = `مرجع-REG1-${tag}`;
    const transfer = async (fromAccountId, toAccountId, amount, reference = null) => (await api('POST', '/api/finance/transfers', admin, {
      date: today(), amount, fundId: fundOf(fromAccountId), fromAccountId, toAccountId, paymentMethod: null, reference, notes: note }, [201])).id;
    doc.toKitchen = await fundTransfer(admin, { fundId: GEN, toFundId: KIT, accountId: ctx.cash, amount: 15, reference: ctx.reference, notes: note });
    doc.fromKitchen = await fundTransfer(admin, { fundId: KIT, toFundId: GEN, accountId: ctx.kitchenCash, amount: 16, notes: note });
    doc.inside = await transfer(ctx.cash, ctx.cash2, 17);

    await submit(admin, doc.sponsor);
    doc.sponsorReversal = await reverse(admin, doc.sponsor, note);
    await submit(admin, doc.sponsorReversal);
    // Reversals that carry no party of their own: a supplier's, a free payee's and a free source's posted, a family's left a Draft.
    for (const what of ['vendorKitchen', 'payee', 'source', 'family']) {
      await submit(admin, doc[what]);
      doc[`${what}Reversal`] = await reverse(admin, doc[what], note);
      if (what !== 'family') await submit(admin, doc[`${what}Reversal`]);
    }

    const account = await loanAccount(f, admin, { label: 'خزينة REG1', fund: 2000 });
    const at = await setup(f, admin, 'REG1');
    const productId = await product(f, admin, { name: 'قرض REG1', amount: 1000, rate: 0, months: 10 });
    const b = await borrower(f, admin, { ...at, name: 'مقترض REG1' });
    const loan = await registerLoan(admin, { borrowerId: b.id, productId, projectId: at.project });
    doc.payout = await payout(admin, admin, loan, account);
    doc.collection = await collect(admin, admin, loan, account, 100);
    assertParty('reg1 0');
  });

  await s.proof(1, 'a name finds exactly its documents, and the row shows that name', async () => {
    const shown = (r) => [r.counterpartyNameAr, r.party?.nameAr, r.borrowerName].filter(Boolean).join(' | ');
    for (const [what, text, expected] of [
      ['a supplier', name.vendor, [doc.vendor, doc.vendorKitchen, doc.vendorKitchenReversal]],
      ['a sponsor (the reversal through its party rows)', name.sponsor, [doc.sponsor, doc.sponsorReversal]],
      ['a family', name.family, [doc.family, doc.familyReversal]],
      ['a free payee', name.payee, [doc.payee, doc.payeeReversal]],
      ['a free source', name.source, [doc.source, doc.sourceReversal]],
      ['a borrower', `مقترض REG1 ${tag}`, [doc.payout, doc.collection]],
    ]) {
      const rows = await only(text, expected, what);
      for (const r of rows) ok(shown(r).includes(text), `${what}: ${r.number} shows it (${shown(r)})`);
      for (const r of rows.filter((x) => x.type === 'Reversal')) {
        eq(r.counterpartyNameAr, rows.find((x) => x.id === r.reversesTransactionId).counterpartyNameAr, `${what}: ${r.number} names its original's other party`);
      }
    }
    await only(`  ${name.vendor}  `, [doc.vendor, doc.vendorKitchen, doc.vendorKitchenReversal], 'spaces around the text');
  });

  await s.proof(2, 'the number, the reference and the statement are still found', async () => {
    const { number } = await txn(admin, doc.toKitchen);
    await only(number, [doc.toKitchen], 'the number');
    await only(number.toLowerCase(), [doc.toKitchen], 'the number in small letters');
    await only(ctx.reference, [doc.toKitchen], 'the reference');
    const stated = sql(`select "Id" from fin."FinancialTransactions" where "Notes" like '%${note}%' or "Reference" like '%${note}%'`).split('\n').filter(Boolean);
    ok(stated.length >= 9, `the statement is on this run's documents (${stated.length})`);
    await only(note, stated, 'the statement');
  });

  await s.proof(3, 'an amount is found in every writing, exactly', async () => {
    const plain = String(ctx.amount);
    const grouped = `${plain[0]},${plain.slice(1)}`;
    // A bare number may also stand inside a number or a text, so those rows must hold it; a decimal or a grouped one can't.
    for (const text of [plain, arabic(plain)]) {
      const { rows } = await find({ search: text });
      ok(rows.some((r) => r.id === doc.vendor), `«${text}» finds the document of ${plain}`);
      for (const r of rows.filter((x) => x.amount !== ctx.amount)) {
        ok(JSON.stringify([r.number, r.notes, r.counterpartyNameAr, r.party?.nameAr, r.borrowerName, (await txn(admin, r.id)).reference]).includes(text),
          `«${text}»: ${r.number} (${r.amount}) holds the text itself`);
      }
    }
    for (const text of [grouped, `${plain}.00`, `${grouped}.00`, arabic(grouped), arabic(`${plain}.00`), arabic(plain[0]) + '٬' + arabic(plain.slice(1)) + '٫' + arabic('00')]) {
      await only(text, [doc.vendor], 'the amount');
    }
    for (const text of [`${plain}.25`, `${grouped}.25`, arabic(`${plain}.25`)]) await only(text, [doc.payee, doc.payeeReversal], 'the amount with piastres');
    await only(`${plain}.26`, [], 'a near amount');
    await only(`${plain.slice(0, 2)},${plain.slice(2)}`, [], 'a badly grouped number');
  });

  await s.proof(4, '%, _ and \\ are letters, never wildcards', async () => {
    for (const text of [`REG1%${tag}`, `REG1_${tag}`, `مورد%${tag}`, `مورد_الأقمشة ${tag}`, `أسرة_الحارث ${tag}`, `كافل%${tag}`, `سباك_الحي ${tag}`,
      `مقترض_REG1 ${tag}`, `${tag}\\`, `%${tag}%`]) {
      await only(text, [], 'a wildcard');
    }
  });

  await s.proof(5, 'fund scope: a kitchen-fund-only accountant finds nothing of another fund', async () => {
    const kitchen = await only(name.vendor, [doc.vendorKitchen, doc.vendorKitchenReversal], 'the supplier: the kitchen document and its reversal only', ka);
    ok(kitchen.every((r) => r.counterpartyNameAr.includes(name.vendor)), 'both rows name the supplier');
    const { number } = await txn(admin, doc.vendor);
    for (const [what, text] of [
      ['a sponsor', name.sponsor], ['a family', name.family], ['a free payee', name.payee], ['a free source', name.source],
      ['a borrower', `مقترض REG1 ${tag}`], ['a number', number], ['an amount', `${ctx.amount}.00`], ['an amount with piastres', `${ctx.amount}.25`]]) {
      await only(text, [], `${what} of another fund`, ka);
      ok((await find({ search: text })).total > 0, `${what}: there for the admin`);
    }
    await only(note, [doc.vendorKitchen, doc.toKitchen, doc.fromKitchen], 'the statement: the kitchen side only', ka);
  });

  await s.proof(6, 'what the row does not show is not found, a health-hidden need included', async () => {
    for (const id of [doc.vendor, doc.vendorKitchen]) { // the second is reversed: its reversal hides the text too
      eq(sql1(`select "PayeeText" from fin."FinancialTransactions" where "Id" = '${id}'`), name.behind, 'the free text is stored behind the supplier');
    }
    for (const [what, text] of [
      ['a text behind the supplier', name.behind], ['a member of the family', name.member], ['the family\'s phone', ctx.familyPhone],
      ['a national id', ctx.memberNid], ['a supplier\'s phone', ctx.supplierPhone]]) {
      await only(text, [], what);
    }

    const category = sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
      where c."IsSelectable" and c."IsActive" and (p."Id" = '${MEDICAL}' or p."ParentId" = '${MEDICAL}') order by c."Id" limit 1`);
    const need = (await api('POST', `/api/families/${ctx.family}/needs`, admin, {
      beneficiaryId: sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${ctx.family}'`), categoryId: category, kind: 'Finance', itemId: null,
      quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null, receiverPhone: null, periodType: null, amount: 18,
      accountId: ctx.cash, expenseCategoryId: categoryId('NEED-AID'), description: null, priority: null, neededBy: null, notes: null }, [201])).id;
    await feedNeeds(admin);
    const r = await api('POST', '/api/finance/expenses/from-needs', admin, { needIds: [need] }, [200]);
    eq(r.made.length, 1, `one expense (refused: ${JSON.stringify(r.refused)})`);
    doc.need = r.made[0].id;
    const needNumber = sql1(`select "Number" from ben."Needs" where "Id" = '${need}'`);
    const chips = (await txn(accountant, doc.need)).needs;
    ok(chips.length === 1 && chips[0].hidden && chips[0].number === null, `the need is hidden from the accountant (${JSON.stringify(chips)})`);
    for (const token of [accountant, admin]) {
      ok(!(await find({ search: needNumber }, token)).rows.some((x) => x.id === doc.need), 'the hidden need\'s number does not find its expense');
      const rows = await only(name.family, [doc.family, doc.familyReversal, doc.need], 'the family, as every row names it', token);
      ok(rows.every((x) => x.counterpartyNameAr.includes(name.family)), 'every row shows the family');
    }
    assertParty('reg1 6');
  });

  await s.proof(7, 'paging: a search\'s pages hold every row once and share one total', async () => {
    const whole = await find({ search: note });
    ok(whole.total >= 9, `enough rows (${whole.total})`);
    for (const size of [2, 5]) {
      eq((await find({ search: note }, admin, size)).rows.map((r) => r.id).join(' '), whole.rows.map((r) => r.id).join(' '), `pages of ${size}: the same rows in the same order`);
    }
    const past = await api('GET', `${T}?${new URLSearchParams({ search: note, size: 2, page: 500 })}`, admin);
    eq(`${past.items.length} ${past.totalCount}`, `0 ${whole.total}`, 'a page past the end is empty with the same total');
    eq((await find({ search: '   ', fundId: KIT, from: today() })).total, (await find({ fundId: KIT, from: today() })).total, 'an empty search is no search');
  });

  await s.proof(8, 'every filter together with a search', async () => {
    const me = sql1(`select "CreatedBy" from fin."FinancialTransactions" where "Id" = '${doc.vendor}'`);
    const all = (await find({ search: tag })).rows;
    const donations = categoryId('DONATIONS');
    const waiting = (r) => r.status === 'Draft' || r.status === 'PendingApproval';
    for (const [query, keep] of [
      [{ type: 'Income' }, (r) => r.type === 'Income'],
      [{ type: 'Expense' }, (r) => r.type === 'Expense'],
      [{ type: 'Transfer' }, (r) => r.type === 'Transfer'],
      [{ status: 'Draft' }, (r) => r.status === 'Draft'],
      [{ status: 'Approved' }, (r) => r.status === 'Approved'],
      [{ source: 'Loans' }, (r) => r.source === 'Loans'],
      [{ fundId: KIT }, (r) => r.fundId === KIT || r.toFundId === KIT],
      [{ accountId: ctx.kitchenCash }, (r) => [r.accountId, r.fromAccountId, r.toAccountId].includes(ctx.kitchenCash)],
      [{ categoryId: donations }, (r) => r.categoryId === donations],
      [{ from: today() }, (r) => r.date >= today()],
      [{ to: dayOffset(-1) }, (r) => r.date <= dayOffset(-1)],
      [{ createdByMe: true }, (r) => r.createdBy === me],
      [{ needsAction: true }, (r) => waiting(r) || r.needsReview && !['Rejected', 'Cancelled'].includes(r.status)],
      [{ needsReview: false }, (r) => !r.needsReview],
      [{ partyType: 'Sponsor', partyId: ctx.sponsor }, (r) => r.party?.id === ctx.sponsor],
      [{ partyType: 'Family', partyId: ctx.family }, (r) => r.party?.id === ctx.family],
      [{ type: 'Expense', status: 'Draft', fundId: GEN, accountId: ctx.cash, source: 'Manual', from: today(), to: today() },
        (r) => r.type === 'Expense' && r.status === 'Draft' && r.fundId === GEN && r.accountId === ctx.cash && r.source === 'Manual' && r.date === today()],
    ]) {
      const expected = all.filter(keep);
      ok(expected.length > 0, `${JSON.stringify(query)}: keeps some of the ${all.length}`);
      ok('needsReview' in query || expected.length < all.length, `${JSON.stringify(query)}: drops some of the ${all.length}`);
      eq(await ids({ search: tag, ...query }), sorted(expected.map((r) => r.id)), `the search with ${JSON.stringify(query)}`);
    }
    eq(await ids({ search: name.vendor, type: 'Expense', fundId: KIT }), doc.vendorKitchen, 'a name with a type and a fund');
    eq(await ids({ search: `${ctx.amount}.00`, type: 'Income' }), '', 'an amount under the wrong type');
  });

  await s.proof(9, 'the whole register: a search = the rows whose shown texts hold it, for the admin and in scope', async () => {
    const references = new Map(sql(`select "Id", replace("Reference", E'\\n', ' ') from fin."FinancialTransactions" where "Reference" is not null`)
      .split('\n').filter(Boolean).map((l) => [l.slice(0, 36), l.slice(39)]));
    for (const [who, token] of [['admin', admin], ['kitchen accountant', ka]]) {
      const { rows } = await find({}, token);
      for (const text of [tag, 'أسرة', 'كافل', 'مورد', 'مقترض', '%', '\\']) {
        const holds = (r) => [r.number, r.notes, r.counterpartyNameAr, r.party?.nameAr, r.borrowerName, references.get(r.id)]
          .some((v) => v?.toLowerCase().includes(text.toLowerCase()));
        const expected = rows.filter(holds);
        eq(await ids({ search: text }, token), sorted(expected.map((r) => r.id)), `${who}: «${text}»`);
        log(`  ${who}: «${text}» -> ${expected.length} of ${rows.length}`);
      }
    }
  });

  await s.proof(10, 'toFundNameAr: the other fund of a transfer between funds, never one out of scope', async () => {
    const fundName = (id) => sql1(`select "NameAr" from fin."Funds" where "Id" = '${id}'`);
    const row = async (id, token) => (await find({ search: note }, token)).rows.find((r) => r.id === id);
    eq((await row(doc.toKitchen, admin)).toFundNameAr, fundName(KIT), 'to the kitchen fund');
    eq((await row(doc.fromKitchen, admin)).toFundNameAr, fundName(GEN), 'to the general fund');
    eq((await row(doc.inside, admin)).toFundNameAr, null, 'inside one fund');
    eq((await row(doc.vendor, admin)).toFundNameAr, null, 'an expense');
    eq((await row(doc.toKitchen, ka)).toFundNameAr, fundName(KIT), 'the scoped accountant: their own fund');
    eq((await row(doc.fromKitchen, ka)).toFundNameAr, null, 'the scoped accountant: a fund they can\'t see');
    assertParty('reg1 end');
  });

  return s.results;
}
