// FCU1 (association_docs#224, #225, #226): Finance without the simple entries, the open amounts and the party accounts.
// The tables and their rows stay (BR-007); nothing writes them any more. Each run makes its own KPROOF data. Proofs:
//   0  every removed route answers 410 with what replaces it, on every method; a caller who isn't signed in gets 401
//   1  the five permissions are gone from the catalog and from every table that stores a name; the clean-up marker is written
//   2  new money - a sponsor's gift, a program's payment, an expense to a family, their reversals - writes no party row, line or account
//   3  a stopped sponsor's new money is refused and stays a Draft (a payment confirmed before too); undoing the old one isn't
//   4  a merged family gets no new money; its page answers as the family it became
//   5  a family with money, by a document or only by an old party row, can't be deleted
//   6  a sponsor with money, by a document or only by an old party row, can't lose the sponsorship type, nor can the type lose the feature
//   7  a transfer between funds is never income or expense, on any report, the kitchen's too, nor when it is undone in either direction
//   8  «ما نملكه وما علينا» holds cash and loans only; the programs' pockets stand under the fund that serves the sponsorships
//   9  the opening-balances setting is hidden and can't be written; a document that settled an old entry is still read
// Every money proof ends with fin_balance_check.sql (0 rows).
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, EXPECTED_CATALOG, fail, familyBody, familyHead, ok, request, sql, sql1, suite, today, waitFor } from './lib.mjs';
import { assertBalanced, categoryId, createAccount, expectError, expense, financeFixture, FUND, fundTransfer, income, moduleFund, pocketOf, reverse, sqlScript, submit, txn } from './finlib.mjs';

const ID = '00000000-0000-7000-8000-000000000001';
const ENTRIES = '/api/finance/entries';
const PARTIES = '/api/finance/party-accounts';
const SPS = '/api/spn/sponsorships';
const Rp = '/api/finance/reports';
/** Every route the simple entries, the party accounts and their reports had, and the two fund lists of old browser tabs. */
const GONE = [
  ['GET', ENTRIES], ['POST', ENTRIES], ['POST', `${ENTRIES}/preview`], ['GET', `${ENTRIES}/open`], ['GET', `${ENTRIES}/${ID}`], ['PUT', `${ENTRIES}/${ID}`],
  ['POST', `${ENTRIES}/${ID}/submit`], ['POST', `${ENTRIES}/${ID}/approve`], ['POST', `${ENTRIES}/${ID}/cancel`], ['POST', `${ENTRIES}/${ID}/reverse`],
  ['GET', PARTIES], ['GET', `${PARTIES}/facets`], ['GET', `${PARTIES}/${ID}`], ['GET', `${PARTIES}/by-party/Sponsor/${ID}`], ['GET', `${PARTIES}/${ID}/statement`],
  ['POST', `${PARTIES}/${ID}/moves`], ['POST', `${PARTIES}/${ID}/close`],
  ['GET', `${Rp}/party-balances`], ['GET', `${Rp}/association-money`], ['GET', '/api/kitchen/lookups/funds'],
];
const NAMES = ['Finance.Entries.View', 'Finance.Entries.Create', 'Finance.Entries.Free', 'Finance.PartyAccounts.Move', 'Beneficiaries.SponsorOrders.ChargeAssociation'];

export default async function fcu1(f) {
  const s = suite('fcu1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, {});
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const cash = await createAccount(fm, { nameAr: `KPROOF-FCU خزينة ${tag}`, fundId: GEN, opening: 5000, date: dayOffset(-20) });
  const ctx = {};

  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (label) => (await api('POST', '/api/families', admin, familyBody({ fullNameAr: `KPROOF-FCU ${label} ${tag}`,
    head: familyHead(`KPROOF-FCU ${label} ${tag}`), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  const sponsorBody = (label, type = 'DonorIndividual') => ({ nameAr: `KPROOF-FCU ${label} ${tag}`, supplierType: type, phone: null, email: null, address: null,
    contactPerson: null, taxNumber: null, notes: null });
  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, sponsorBody(label), [201])).id;
  const stop = (id) => api('PUT', `/api/suppliers/${id}/active`, admin, { isActive: false }, [204]);
  const gift = (sourceSupplierId, amount) => income(fm, { accountId: cash, amount, sourceSupplierId, sourceText: null });
  const toFamily = (payeeFamilyId, amount, expected) => expense(fm, { accountId: cash, amount, payeeFamilyId, payeeText: null, ...(expected ? { expected } : {}) });
  const docOf = (payment) => waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${payment}'`), 'the payment\'s document');
  const status = (id) => sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${id}'`);
  const partyRows = () => sql1(`select (select count(*) from fin."PartyLedger") || ' ' || (select count(*) from fin."PartyAccounts") || ' ' || (select count(*) from fin."TransactionPartyLines")`);
  /** An old party account with one row, as the releases before wrote it; no route makes one any more. */
  const oldParty = (type, partyId) => {
    const number = `KPF${type}${tag}`;
    sqlScript(`with a as (insert into fin."PartyAccounts"("Id","Number","PartyType","PartyId","Status","FreeFundId","IsActive","CreatedAtUtc")
        values (gen_random_uuid(), '${number}', ${type}, '${partyId}', 1, '${GEN}', true, now()) returning "Id")
      insert into fin."PartyLedger"("Id","PartyAccountId","FundId","Direction","Amount","Kind","Date","TransactionId","PostedAtUtc")
        select gen_random_uuid(), a."Id", '${GEN}', 1, 5, 2, '${today()}', '${ctx.plain}', now() from a;`);
    return number;
  };

  await s.proof(0, 'every removed route answers 410 Finance.RouteGone (the kitchen\'s: Kitchen.RouteGone) and names its replacement', async () => {
    const wrong = [];
    for (const [method, path] of GONE) {
      const r = await request(method, path, { token: fm, body: method === 'GET' ? undefined : {} });
      if (r.status !== 410 || !/^(Finance|Kitchen)\.RouteGone$/.test(r.data?.title) || !r.data?.replacedBy) wrong.push(`${method} ${path} -> ${r.status} ${r.data?.title}`);
    }
    eq(wrong.join('\n'), '', `${GONE.length} routes`);
    eq((await fetch(`${API_URL}${ENTRIES}`)).status, 401, 'not signed in');
    eq((await request('GET', '/api/spn/lookups/funds', { token: admin })).status, 410, 'the sponsorships\' old fund list');
  });

  await s.proof(1, 'the five permissions are gone everywhere, once', async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(catalog.filter((p) => NAMES.includes(p.permission)).length, 0, 'none in the catalog');
    const list = NAMES.map((n) => `'${n}'`).join(',');
    eq(sql(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" in (${list}) union all select count(*) from hr."AspNetUserClaims" where "ClaimValue" in (${list})
      union all select count(*) from hr.user_permission_overrides where "Permission" in (${list})`).split('\n').join(' '), '0 0 0', 'no role, person or exception holds one');
    ok(sql1(`select "Value" from hr.settings where "Key" = 'Seed.EntriesPartiesCleanupV1'`), 'the marker');
  });

  await s.proof(2, 'new money writes no party row, line or account; nor does undoing it', async () => {
    ctx.sponsor = await sponsor('كافل');
    ctx.family = await family('أسرة');
    const before = partyRows();
    ctx.gift = await gift(ctx.sponsor, 60);
    ctx.plain = await toFamily(ctx.family, 25);
    for (const id of [ctx.gift, ctx.plain]) await submit(fm, id);
    ctx.program = (await api('POST', SPS, admin, {
      type: 'Direct', sponsorship: { nameAr: `KPROOF-FCU كفالة ${tag}`, targetFamilies: null, startDate: today(), endDate: null, notes: null },
      sponsor: { supplierId: ctx.sponsor, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today(), endDate: null, notes: null } }, [201])).id;
    await api('POST', `${SPS}/${ctx.program}/activate`, admin, undefined, [204]);
    ctx.member = (await api('GET', `${SPS}/${ctx.program}`, admin)).members[0].id;
    ctx.record = async (amount) => (await api('POST', `${SPS}/${ctx.program}/payments`, admin, { memberId: ctx.member, amount, paidOn: today(), reference: 'KPROOF', notes: null }, [201])).id;
    const pay = await ctx.record(90);
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, { accountId: cash }, [204]);
    ctx.paid = await docOf(pay);
    eq(status(ctx.paid), '3', 'the program\'s payment is posted');
    const undone = await toFamily(ctx.family, 10);
    await submit(fm, undone);
    await submit(fm, await reverse(fm, undone));
    eq(partyRows(), before, 'rows, accounts and lines');
    assertBalanced('fcu1 2');
  });

  await s.proof(3, 'a stopped sponsor: new money is refused and waits as a Draft; the old one can still be undone', async () => {
    const late = await gift(ctx.sponsor, 15);
    const early = [await ctx.record(20), await ctx.record(30)];
    await stop(ctx.sponsor);
    await expectError('POST', `/api/finance/transactions/${late}/submit`, fm, undefined, 409, 'Party.Inactive');
    // Recorded before they stopped: confirmed with an account and without one, the document only waits.
    await api('POST', `/api/spn/payments/${early[0]}/confirm`, admin, { accountId: cash }, [204]);
    await api('POST', `/api/spn/payments/${early[1]}/confirm`, admin, undefined, [204]);
    for (const [i, id] of early.entries()) eq(status(await docOf(id)), '1', `payment ${i + 1} waits`);
    eq(sql1(`select count(*) || ' ' || count(*) filter (where processed_utc is not null and error is null) from shared.outbox_messages
      where type like '%SponsorPaymentConfirmed%' and content->>'paymentId' = '${early[1]}'`), '1 1', 'its message was handled once, with no retry');
    await expectError('POST', `${SPS}/${ctx.program}/payments`, admin, { memberId: ctx.member, amount: 5, paidOn: today(), reference: null, notes: null }, 409, 'Party.Inactive');
    eq(status(late), '1', 'the gift waits');
    await submit(fm, await reverse(fm, ctx.gift));
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "ReversesTransactionId" = '${ctx.gift}' and "Status" = 3`), '1', 'the old gift is undone');
    for (const id of [late, await docOf(early[0]), await docOf(early[1])]) await api('POST', `/api/finance/transactions/${id}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    assertBalanced('fcu1 3');
  });

  await s.proof(4, 'a merged family gets no new money; its money is read under the family it became', async () => {
    const [from, into] = [await family('دمج من'), await family('دمج إلى')];
    const paid = await toFamily(from, 40);
    await submit(fm, paid);
    const head = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId" = '${from}' and "IsHead"`);
    await api('POST', `/api/families/${from}/merge`, admin, { intoFamilyId: into, relations: [{ beneficiaryId: head, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF' }, [204]);
    await expectError('POST', '/api/finance/expenses', fm, { date: today(), amount: 5, accountId: cash, fundId: GEN, categoryId: categoryId('GENERAL-EXP'), paymentMethod: null,
      payeeSupplierId: null, payeeFamilyId: from, payeeText: null, reference: null, notes: 'KPROOF' }, 409, 'Finance.BeneficiaryInactive');
    for (const id of [from, into]) eq((await api('GET', `/api/finance/families/${id}/payments`, fm)).received, 40, 'what it received');
    assertBalanced('fcu1 4');
  });

  await s.proof(5, 'a family with money can\'t be deleted: by a document, or only by an old party row', async () => {
    const usages = async (id) => {
      await api('PUT', `/api/families/${id}/active`, admin, { isActive: false }, [204]);
      const body = await expectError('DELETE', `/api/families/${id}`, admin, undefined, 409, 'Beneficiary.InUse');
      return body.usages.filter((u) => u.count > 0).map((u) => `${u.kindAr}: ${u.count}`).join(', ');
    };
    const paid = await family('مدفوع لها');
    await submit(fm, await toFamily(paid, 30));
    eq(await usages(paid), 'مستندات صرف للمستفيد: 1', 'by its document');
    const old = await family('حساب قديم');
    const number = oldParty(2, old);
    eq(await usages(old), `حساب أطراف ${number}: 1`, 'by its old account');
  });

  await s.proof(6, 'a sponsor with money keeps the sponsorship type, and the type keeps the feature', async () => {
    const toVendor = async (id, label) => expectError('PUT', `/api/suppliers/${id}`, admin, sponsorBody(label, 'Vendor'), 409, 'Supplier.HasSponsorships');
    const giver = await sponsor('متبرع');
    const doc = await gift(giver, 12);
    await submit(fm, doc);
    const { number } = await txn(fm, doc);
    ok(JSON.stringify(await toVendor(giver, 'متبرع')).includes(number), 'their document is named');
    const old = await sponsor('حساب قديم');
    const account = oldParty(1, old);
    ok(JSON.stringify(await toVendor(old, 'حساب قديم')).includes(account), 'the old account is named');
    await api('PUT', `/api/suppliers/${await sponsor('بلا مال')}`, admin, sponsorBody('بلا مال', 'Vendor'), [204]);

    const RULE = '/api/suppliers/type-rules/Sponsorship';
    const rule = async () => (await api('GET', '/api/suppliers/type-rules', admin)).find((r) => r.feature === 'Sponsorship').supplierTypeIds;
    const original = await rule();
    const type = sql1(`select "SupplierTypeId" from sup."Suppliers" where "Id" = '${giver}'`);
    try {
      const body = await expectError('PUT', RULE, admin, { supplierTypeIds: original.filter((id) => id !== type) }, 409, 'SupplierType.RuleInUse');
      ok(body.numbers.includes(number) && body.numbers.includes(account), 'both are among the numbers');
      eq([...await rule()].sort().join(), [...original].sort().join(), 'the rule stands');
    } finally {
      await api('PUT', RULE, admin, { supplierTypeIds: original }, [204]);
    }
  });

  await s.proof(7, 'a transfer between funds is never income or expense, on any report, nor when it is undone', async () => {
    const [A, B] = await Promise.all(['A', 'B'].map(async (x) => (await api('POST', '/api/finance/funds', fm, { code: `FCU${x}${tag}`.slice(0, 20), nameAr: `KPROOF-FCU ${x} ${tag}`, notes: null }, [201])).id));
    for (const [fund, amount] of [[A, 1000], [B, 400]]) await submit(fm, await income(fm, { accountId: cash, fundId: fund, amount }));
    const day = `from=${today()}&to=${today()}`;
    const read = async (fund) => {
      const [io, sum, kitchen, statement] = await Promise.all(['income-expense', 'summary', 'kitchen', 'fund-statement'].map((r) => api('GET', `${Rp}/${r}?${day}&fundId=${fund}`, fm)));
      const row = sum.funds.find((x) => x.fundId === fund);
      return { incomes: `${io.income} ${io.expense} ${io.reversedIncome} ${io.reversedExpense} | ${row.income} ${row.expense} | ${kitchen.expense} ${kitchen.expenseReversed}`,
        other: row.other, closing: row.closing, funding: `${kitchen.fundingReceived} ${kitchen.fundingReversed}`, statement: statement.closing };
    };
    const all = async () => { const r = await api('GET', `${Rp}/income-expense?${day}`, fm); return `${r.income} ${r.expense}`; };
    const [before, a0, b0] = [await all(), await read(A), await read(B)];
    const id = await fundTransfer(fm, { fundId: A, toFundId: B, accountId: cash, amount: 120 });
    await submit(fm, id);
    const [a1, b1] = [await read(A), await read(B)];
    eq(`${a1.incomes} / ${b1.incomes}`, `${a0.incomes} / ${b0.incomes}`, 'income and expense as they were');
    eq(`${a1.other} ${b1.other} ${a1.closing} ${b1.closing}`, '-120 120 880 520', 'the summary shows it apart');
    eq(`${a1.funding} / ${b1.funding}`, '0 0 / 120 0', 'the kitchen report: funding, only for the fund that took it');
    eq(await all(), before, 'all the funds together');
    await submit(fm, await reverse(fm, id));
    const [a2, b2] = [await read(A), await read(B)];
    eq(`${a2.incomes} / ${b2.incomes}`, `${a0.incomes} / ${b0.incomes}`, 'undone: still neither');
    eq(`${a2.funding} / ${b2.funding}`, '0 0 / 120 120', 'the funding was taken back from the fund that had it, and from no other');
    eq(`${a2.closing} ${b2.closing} ${a2.statement} ${b2.statement}`, '1000 400 1000 400', 'the balances are back');
    eq(await all(), before, 'all the funds together');
    assertBalanced('fcu1 7');
  });

  await s.proof(8, '«ما نملكه وما علينا»: cash and loans, no open amounts; the pockets under their fund', async () => {
    const p = await api('GET', `${Rp}/position`, fm);
    eq(Object.keys({ ...p, ...p.funds[0] }).filter((k) => /owe|open(?!ingLoans)/i.test(k)).join(), '', 'no open amounts');
    eq(Math.round((p.cash + p.loans - p.net) * 100), 0, 'net = cash + loans');
    const id = await pocketOf(ctx.program);
    const pocket = p.funds.find((x) => x.fundId === id) ?? fail('the program\'s pocket is not listed');
    eq(pocket.parentFundId, moduleFund('Sponsorships'), 'the program stands under «صندوق الكفالات»');
  });

  await s.proof(9, 'the opening-balances setting is hidden; a document that settled an old entry is still read', async () => {
    const KEY = 'Finance.Entries.OpeningBalancesUntil';
    ok(!(await api('GET', '/api/finance/settings', admin)).some((x) => x.key === KEY), 'not listed');
    await expectError('PUT', `/api/finance/settings/${KEY}`, admin, { value: today() }, 404, 'Finance.SettingNotFound');
    const old = await income(fm, { accountId: cash, amount: 40 });
    await submit(fm, old);
    sqlScript(`with e as (insert into fin."SimpleEntries"("Id","Number","Template","Date","Amount","OpenAmount","FromPlace","ToPlace","FromCategoryId","PartyText","FundId","Description","Status",
        "IsSystemGenerated","IsActive","CreatedAtUtc") values (gen_random_uuid(), 'KPE${tag}', 2, '${today()}', 40, 0, 2, 4, '${categoryId('DONATIONS')}', 'KPROOF', '${GEN}', 'KPROOF', 3, false, true, now())
        returning "Id") update fin."FinancialTransactions" set "SettlesEntryId" = e."Id" from e where fin."FinancialTransactions"."Id" = '${old}';`);
    const doc = await txn(fm, old);
    eq(`${doc.status} ${doc.amount}`, 'Approved 40', 'the document');
    ok((await api('GET', `/api/finance/transactions?accountId=${cash}&size=200`, fm)).items.some((x) => x.id === old), 'and its row in the list');
    await submit(fm, await reverse(fm, old));
    assertBalanced('fcu1 9');
  });

  return s.results;
}
