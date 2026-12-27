// SFD1 (association_docs#157, #216, #217): an account serves every fund, money moves between funds, and a short fund takes the rest
// from «صندوق الخير العام». Proofs:
//   0  setup: funds A, B and C, one box with money of A and B
//   1  one account, two funds: each document names its fund, a transfer between accounts keeps it
//   2  «تحويل بين الصناديق»: two rows on one account that cancel out; no income, no expense, no line of a bank check; undone whole
//   3  the offer: 409 Finance.FundShort with its figures; accepted, the transfer and the payment post together, linked
//   4  the figure is worked out again: a smaller one than what is missing now asks again; declined, the Draft stays
//   5  «عكس» returns the general fund's part with the payment; the part alone is refused
//   6  who is offered what: a user of fund A only gets no offer and no figure of the general fund; without the money view, no figure
//   7  the general fund has too little: it says so, nothing is offered
//   8  «يسمح بالسالب»: below zero after a confirm, with the name of who confirmed; only this payment is offered, not an older shortage
//   9  a reversal that takes its fund below zero warns, whatever the setting
//  10  two payments at once on one fund: exactly one passes; both with the offer: both pass, no deadlock
//  11  several needs at once: one question for the total, each payment with its own part
//  12  a sponsorship order and a loan payout take the rest the same way
//  13  a count: its difference on the fund picked, the general one when none is; it may go below zero
//  14  a store Draft changes its fund before it is posted
//  16  an opening balance and stopping its fund at once: exactly one passes
//  15  a transfer between two funds from before the switch, one side in each fund, is still undone whole
// Every money proof ends with fin_balance_check.sql, fin_loan_check.sql and fin_party_check.sql (0 rows each).
import { api, dayOffset, eq, fail, familyBody, familyHead, ok, request, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import {
  apiLogCount, assertLoanConsistent, balanceOf, categoryId, createAccount, expectError, expense, financeFixture, FUND, fundTransfer, income, reverse, serveModule,
  setFundAccess, submit, txn,
} from './finlib.mjs';
import { borrower, LOAN, loanRow, product, registerLoan, setup } from './loanlib.mjs';
import { assertParty } from './pty.mjs';
import { newUser } from './rvlib.mjs';

const T = '/api/finance/transactions';
const F = '/api/finance/funds';
const R = '/api/finance/reconciliations';

export default async function sfd1(f) {
  const s = suite('sfd1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  const GEN = FUND.general();
  const ctx = {};

  const total = (fund) => Number(sql1(`select coalesce(sum("Amount"), 0) from fin."MoneyLedger" where "FundId" = '${fund}'`));
  /** The association's own money in a fund: what the fund has less its sponsors' pockets. */
  const own = (fund) => Number(sql1(`select coalesce(sum(case when l."Direction" = 1 then l."Amount" else -l."Amount" end), 0) from fin."PartyLedger" l
    join fin."PartyAccounts" a on a."Id" = l."PartyAccountId" where l."FundId" = '${fund}' and a."PartyType" = 3`));
  const checks = (label) => {
    assertLoanConsistent(label);
    assertParty(label);
  };
  const post = (id, consent = null, token = fm) => request('POST', `${T}/${id}/submit`, { token, body: consent ? { consent } : undefined });
  const posted = async (id, consent = null, token = fm) => {
    const r = await post(id, consent, token);
    if (r.status !== 204) fail(`submit -> ${r.status} ${JSON.stringify(r.data)}`);
  };
  /** The question of a refused posting. */
  const asked = (r) => {
    if (r.status !== 409 || r.data?.title !== 'Finance.FundShort') fail(`expected the question, got ${r.status} ${JSON.stringify(r.data)}`);
    return r.data;
  };
  const figures = (q) => [q.has, q.needed, q.missing, q.after, q.canTakeRest, q.canGoBelowZero, q.reason].join(' ');
  const pay = (fundId, amount, more = {}) => expense(fm, { accountId: ctx.box, fundId, amount, ...more });
  const take = async (fundId, amount, accountId = ctx.box) => submit(fm, await income(fm, { accountId, fundId, amount }));
  const rowsOf = (id) => sql(`select "FundId" || ' ' || "EntryType" || ' ' || "Amount" from fin."MoneyLedger" where "TransactionId" = '${id}' order by "Amount"`);
  const allow = (fund, allowNegative) => api('PUT', `${F}/${fund}/allow-negative`, admin, { allowNegative }, [204]);
  const limitedTo = async (label, fund, denied = []) => {
    const u = await newUser(admin, label, ['FinanceManager']);
    for (const permission of ['Finance.Funds.AllFunds', ...denied]) {
      await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission, reason: `KPROOF SFD1 ${tag}`, expiresAt: null }, [200, 204]);
    }
    if (fund) await setFundAccess(admin, fund, u.id, true);
    return userToken(admin, u);
  };

  await s.proof(0, 'Setup: three funds; one box and one bank with money of A, B and the general fund', async () => {
    const fund = async (letter) => (await api('POST', F, fm, { code: `SFD${letter}${tag}`.slice(0, 20), nameAr: `KPROOF-SFD ${letter} ${tag}`, notes: null }, [201])).id;
    for (const letter of ['A', 'B', 'C']) ctx[letter] = await fund(letter);
    ctx.box = await createAccount(fm, { nameAr: `KPROOF-SFD خزينة ${tag}`, fundId: null, date: dayOffset(-20) });
    ctx.bank = await createAccount(fm, { nameAr: `KPROOF-SFD بنك ${tag}`, type: 'Bank', fundId: null, date: dayOffset(-20), accountNumber: `SFD-${tag}` });
    await take(ctx.A, 100);
    await take(ctx.B, 1000);
    await take(GEN, 5000);
    const unnamed = await expectError('POST', '/api/finance/accounts', fm, {
      nameAr: `KPROOF-SFD ناقص ${tag}`, type: 'Cash', fundId: null, bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null,
      openingBalance: 10, openingDate: today(), notes: null }, 400);
    ok(JSON.stringify(unnamed).includes('الصندوق'), 'a starting balance names its fund');
    checks('sfd1 0');
  });

  await s.proof(1, 'One account, three funds: each part is its fund\'s; a transfer between two accounts keeps one fund', async () => {
    const parts = async (id) => Object.fromEntries((await api('GET', `/api/finance/accounts/${id}`, fm)).funds.map((p) => [p.fundId, p.amount]));
    const box = await parts(ctx.box);
    eq(`${balanceOf(ctx.box)} ${box[ctx.A]} ${box[ctx.B]} ${box[GEN]}`, '6100 100 1000 5000', 'the box and whose money it holds');
    const { id } = await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 300, fundId: ctx.B, fromAccountId: ctx.box, toAccountId: ctx.bank, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201]);
    await posted(id);
    eq(rowsOf(id), `${ctx.B} 4 -300.00\n${ctx.B} 5 300.00`, 'both rows are of fund B');
    eq(`${(await parts(ctx.box))[ctx.B]} ${(await parts(ctx.bank))[ctx.B]} ${total(ctx.B)}`, '700 300 1000', 'its money moved, its total did not');
    checks('sfd1 1');
  });

  await s.proof(2, '«تحويل بين الصناديق»: two rows that cancel out; never income, expense or a line of a bank check; undone whole; refused when it is more than the fund has', async () => {
    const before = await api('GET', `/api/finance/reports/income-expense?from=${today()}&to=${today()}`, fm);
    const id = await fundTransfer(fm, { fundId: ctx.B, toFundId: ctx.C, accountId: ctx.bank, amount: 120 });
    eq((await txn(fm, id)).status, 'Draft', 'it starts as a Draft');
    await posted(id);
    eq(rowsOf(id), `${ctx.B} 10 -120.00\n${ctx.C} 11 120.00`, 'out of B, into C');
    eq(`${balanceOf(ctx.bank)} ${total(ctx.B)} ${total(ctx.C)}`, '300 880 120', 'the bank as it was; the funds changed');
    const after = await api('GET', `/api/finance/reports/income-expense?from=${today()}&to=${today()}`, fm);
    eq(`${after.income} ${after.expense}`, `${before.income} ${before.expense}`, 'no income, no expense');
    const statement = await api('GET', `/api/finance/reports/account-statement?accountId=${ctx.bank}&from=${dayOffset(-30)}&to=${today()}`, fm);
    ok(statement.rows.every((r) => r.transactionId !== id) && statement.closing === 300, 'no line on the account\'s statement');
    const check = (await api('POST', R, fm, { accountId: ctx.bank, kind: 'BankStatement', asOfDate: today(), notes: null }, [201])).id;
    eq((await api('GET', `${R}/${check}/candidates`, fm)).map((c) => c.amount).join(), '300', 'nor in the bank check');
    await api('POST', `${R}/${check}/cancel`, fm, { reason: 'KPROOF' }, [204]);

    await expectError('POST', '/api/finance/fund-transfers', fm, { date: today(), amount: 1, fundId: ctx.B, toFundId: ctx.B, accountId: ctx.bank, reference: null, notes: null }, 400, 'Finance.SameFund');
    const much = await fundTransfer(fm, { fundId: ctx.C, toFundId: ctx.B, accountId: ctx.box, amount: 121 });
    eq(figures(asked(await post(much))), '120 121 1 -1 false false NotPayment', 'more than C has: refused, nothing is offered');
    await allow(ctx.C, true);
    eq(figures(asked(await post(much))), '120 121 1 -1 false true NotPayment', 'C may go below zero: it can be confirmed');
    await allow(ctx.C, false);
    await submit(fm, await reverse(fm, id));
    eq(`${balanceOf(ctx.bank)} ${total(ctx.B)} ${total(ctx.C)}`, '300 1000 0', 'undone');
    checks('sfd1 2');
  });

  await s.proof(3, 'The offer: 409 with what it has, needs and misses; accepted, the transfer and the payment post together and name each other', async () => {
    const id = await pay(ctx.A, 150);
    const ownBefore = own(GEN);
    const general = total(GEN);
    const before = balanceOf(ctx.box);
    const q = asked(await post(id));
    eq(figures(q), '100 150 50 -50 true false ', 'the figures');
    eq(`${q.generalHas} ${q.generalAfter} ${q.generalBelowZero} ${q.fundName}`, `${ownBefore} ${ownBefore - 50} false KPROOF-SFD A ${tag}`, 'the association\'s money in the general fund');
    eq(`${(await txn(fm, id)).status} ${total(ctx.A)} ${balanceOf(ctx.box)}`, `Draft 100 ${before}`, 'nothing moved');

    await posted(id, { missing: 50, fromGeneral: true });
    const doc = await txn(fm, id);
    eq(`${doc.status} ${total(ctx.A)} ${total(GEN)} ${balanceOf(ctx.box)}`, `Approved 0 ${general - 50} ${before - 150}`, 'the payment and its rest');
    const [part] = doc.linked.length === 1 ? doc.linked : fail('the payment does not name its transfer');
    eq(`${part.type} ${part.amount} ${part.isWhole}`, 'FundTransfer 50 false', 'the payment names it');
    ok(part.number.startsWith('FTR_'), part.number);
    const transfer = await txn(fm, part.id);
    eq(`${transfer.status} ${transfer.fundId} ${transfer.toFundId} ${transfer.date} ${transfer.linked[0]?.id} ${transfer.linked[0]?.isWhole}`,
      `Approved ${GEN} ${ctx.A} ${doc.date} ${id} true`, 'and is named by it');
    ctx.paid = { id, part: part.id };
    checks('sfd1 3');
  });

  await s.proof(4, 'The figure is worked out again: more is missing now → the question again; declined, the Draft waits in the work list', async () => {
    await take(ctx.A, 40);
    const id = await pay(ctx.A, 60);
    eq(asked(await post(id)).missing, 20, 'missing 20');
    await submit(fm, await pay(ctx.A, 10));
    eq(asked(await post(id, { missing: 20, fromGeneral: true })).missing, 30, 'another payment went first: 30 now, asked again');
    await take(ctx.A, 5);
    await posted(id, { missing: 30, fromGeneral: true });
    eq(`${(await txn(fm, id)).linked[0].amount} ${total(ctx.A)}`, '25 0', 'less is missing: only that is taken');
    const left = await pay(ctx.A, 70);
    asked(await post(left));
    const list = await api('GET', `${T}?needsAction=true&fundId=${ctx.A}&size=200`, fm);
    ok(list.items.some((x) => x.id === left && x.status === 'Draft'), 'declined: it waits');
    await api('POST', `${T}/${left}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    checks('sfd1 4');
  });

  await s.proof(5, '«عكس» gives the general fund its part back with the payment; the part alone → 409 Finance.FundTransferLinked', async () => {
    const [general, box] = [total(GEN), balanceOf(ctx.box)];
    await expectError('POST', `${T}/${ctx.paid.part}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Finance.FundTransferLinked');
    const onlyA = await limitedTo('sfd1a', ctx.A);
    await expectError('POST', `${T}/${ctx.paid.id}/reverse`, onlyA, { reason: 'KPROOF', post: true }, 403, 'Finance.ReverseNeedsGeneralFund');
    await api('POST', `${T}/${ctx.paid.id}/reverse`, fm, { reason: 'KPROOF', post: true }, [201]);
    eq(`${total(ctx.A)} ${total(GEN)} ${balanceOf(ctx.box)}`, `100 ${general + 50} ${box + 150}`, 'everything is back where it was');
    ok((await txn(fm, ctx.paid.part)).reversedByNumber || sql1(`select "ReversedById" from fin."FinancialTransactions" where "Id" = '${ctx.paid.part}'`), 'the transfer is undone too');
    ctx.onlyA = onlyA;
    checks('sfd1 5');
  });

  await s.proof(6, 'A user of fund A only: no offer, no figure of the general fund, told why; the accountant of all funds finishes it', async () => {
    const id = await pay(ctx.A, 130);
    const q = asked(await post(id, null, ctx.onlyA));
    eq(figures(q), '100 130 30 -30 false false NoAccess', 'its own fund\'s figures, and no offer');
    eq(`${q.generalHas} ${q.generalAfter}`, 'null null', 'nothing of the general fund');
    asked(await post(id, { missing: 30, fromGeneral: true }, ctx.onlyA)); // sent anyway: still no
    eq((await txn(fm, id)).status, 'Draft', 'nothing moved');
    await posted(id, { missing: 30, fromGeneral: true });
    const seen = await txn(ctx.onlyA, id);
    eq(`${seen.linked[0].fundNameAr} ${seen.linked[0].amount}`, 'null 30', 'their page: the part, without the fund\'s name');
    await expectError('GET', `/api/finance/accounts/${ctx.box}`, await limitedTo('sfd1none', null), undefined, 404, 'Finance.AccountNotFound');
    checks('sfd1 6');
  });

  await s.proof(7, 'The general fund has too little: reason GeneralShort, nothing offered; a payment OF the general fund is not completed from itself', async () => {
    // A sponsor's money in the general fund is his: it is not counted in what that fund can give.
    const before = own(GEN);
    await submit(fm, await income(fm, { accountId: ctx.box, fundId: GEN, amount: 40, sourceSupplierId: f.ids.donor }));
    const general = own(GEN);
    eq(`${general} ${total(GEN) >= general + 40}`, `${before} true`, 'the sponsor\'s 40 is not the association\'s');
    await take(ctx.B, general + 2000);
    const id = await pay(ctx.A, general + 1);
    const q = asked(await post(id));
    eq(`${figures(q)} ${q.generalHas}`, `0 ${general + 1} ${general + 1} ${-general - 1} false false GeneralShort ${general}`, 'told what it has');
    asked(await post(id, { missing: general + 1, fromGeneral: true, generalBelowZero: true })); // the general fund may not go below zero
    await api('POST', `${T}/${id}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    const direct = await pay(GEN, total(GEN) + 1);
    eq(asked(await post(direct)).reason, 'IsGeneral', 'the general fund itself');
    await api('POST', `${T}/${direct}/cancel`, fm, { reason: 'KPROOF' }, [204]);
    checks('sfd1 7');
  });

  await s.proof(8, '«يسمح بالسالب»: below zero only after a confirm, and the document says who confirmed; the next offer is for its own payment, not the old shortage', async () => {
    await allow(ctx.A, true);
    const id = await pay(ctx.A, 40);
    eq(figures(asked(await post(id))), '0 40 40 -40 true true ', 'both ways are open');
    await posted(id, { missing: 40, fromGeneral: false });
    const doc = await txn(fm, id);
    const me = await api('GET', '/api/employees/me', fm);
    eq(`${doc.status} ${total(ctx.A)} ${doc.linked.length} ${doc.belowZeroConfirmedByNameAr}`, `Approved -40 0 ${me.displayName}`, 'who confirmed');
    const next = await pay(ctx.A, 30);
    const q = asked(await post(next));
    eq(`${q.has} ${q.missing} ${q.after}`, '-40 30 -70', 'missing: this payment\'s 30, not 70');
    await posted(next, { missing: 30, fromGeneral: true });
    eq(total(ctx.A), -40, 'the old shortage is not this payment\'s to fill');
    ok((await api('GET', '/api/finance/dashboard', fm)).funds.some((x) => x.fundId === ctx.A && x.cash + x.bank === -40), 'the home shows it below zero');
    await allow(ctx.A, false);
    await take(ctx.A, 40);
    checks('sfd1 8');
  });

  await s.proof(9, '«عكس» that takes the fund below zero: warned, whatever the setting; confirmed, it posts', async () => {
    const gift = await income(fm, { accountId: ctx.box, fundId: ctx.A, amount: 80 });
    await submit(fm, gift);
    await submit(fm, await pay(ctx.A, 80));
    const r = await request('POST', `${T}/${gift}/reverse`, { token: fm, body: { reason: 'KPROOF', post: true } });
    eq(figures(asked(r)), '0 80 80 -80 false true NotPayment', 'a warning, not a dead end');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "ReversesTransactionId" = '${gift}'`), '0', 'nothing is left of the refused press');
    await api('POST', `${T}/${gift}/reverse`, fm, { reason: 'KPROOF', post: true, consent: { missing: 80, fromGeneral: false } }, [201]);
    eq(total(ctx.A), -80, 'below zero');
    await take(ctx.A, 80);
    checks('sfd1 9');
  });

  await s.proof(10, 'Two payments at once on one fund: exactly one passes; with the offer both pass; no deadlock', async () => {
    const deadlocks = apiLogCount('40P01');
    for (let round = 0; round < 5; round += 1) {
      await take(ctx.A, 100);
      const ids = [await pay(ctx.A, 70), await expense(fm, { accountId: ctx.bank, fundId: ctx.A, amount: 70 })];
      const seen = await Promise.all(ids.map((id) => post(id)));
      eq(seen.map((r) => r.status).sort().join(), '204,409', `round ${round}`);
      const loser = ids[seen.findIndex((r) => r.status === 409)];
      const [general, more] = [total(GEN), await pay(ctx.A, 10)];
      const both = await Promise.all([[loser, 70], [more, 10]].map(([id, missing]) => post(id, { missing, fromGeneral: true })));
      eq(both.map((r) => r.status).join(), '204,204', `round ${round}, with the offer`);
      eq(`${total(ctx.A)} ${total(GEN)}`, `0 ${general - 50}`, 'only what was missing was taken');
      await submit(fm, (await api('POST', '/api/finance/transfers', fm, { date: today(), amount: 70, fundId: ctx.B, fromAccountId: ctx.box, toAccountId: ctx.bank,
        paymentMethod: null, reference: null, notes: 'KPROOF' }, [201])).id);
    }
    eq(apiLogCount('40P01') - deadlocks, 0, 'no 40P01 in the API log');
    checks('sfd1 10');
  });

  await s.proof(16, 'An opening balance and stopping its fund at once: never a stopped fund with money; an unknown fund is 404', async () => {
    for (let i = 0; i < 4; i++) {
      const { id: fund } = await api('POST', F, admin, { code: `SFR${i}${tag}`.slice(0, 20), nameAr: `KPROOF-سباق ${i} ${tag}`, notes: null }, [201]);
      const body = { nameAr: `KPROOF-حساب سباق ${i} ${tag}`, type: 'Cash', fundId: fund, bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null,
        openingBalance: 10, openingDate: today(), notes: null };
      const [made, stopped] = await Promise.all([
        request('POST', '/api/finance/accounts', { token: fm, body }),
        request('POST', `${F}/${fund}/status`, { token: admin, body: { isActive: false } }),
      ]);
      eq([made.status === 201, stopped.status === 204].filter(Boolean).length, 1, `exactly one passes (${made.status} ${made.data?.title ?? ''} / ${stopped.status} ${stopped.data?.title ?? ''})`);
    }
    await expectError('POST', '/api/finance/accounts', fm, { nameAr: `KPROOF-بلا صندوق ${tag}`, type: 'Cash', fundId: crypto.randomUUID(), bankName: null, bankBranch: null,
      accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: 0, openingDate: today(), notes: null }, 404, 'Finance.FundNotFound');
    checks('sfd1 16');
  });

  await s.proof(11, 'Two needs of two families at once: one question for the total; accepted, two payments with a part each', async () => {
    const needsFund = sql1(`select "Id" from fin."Funds" where "ServesModule" = 3 and "IsActive"`) || fail('no fund serves the needs');
    const has = total(needsFund);
    const leaf = sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
      where c."IsSelectable" and c."IsActive" and (p."Id" = '0f1c0205-0000-7000-8000-000003000000' or p."ParentId" = '0f1c0205-0000-7000-8000-000003000000') order by c."Id" limit 1`);
    const name = `KPROOF-أسرة SFD ${tag}`;
    const other = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name),
      socialStatusId: sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1'),
      caseTypeIds: [sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1')] }), [201])).id;
    const need = async (family, amount) => (await api('POST', `/api/families/${family}/needs`, admin, {
      beneficiaryId: null, categoryId: leaf, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null,
      receiverPhone: null, periodType: null, amount, accountId: ctx.box, expenseCategoryId: categoryId('NEED-AID'), description: `KPROOF SFD ${tag}`, priority: null,
      neededBy: null, notes: null }, [201])).id;
    await take(ctx.B, has + 1000);
    await take(GEN, 1000);
    const needIds = [await need(f.ids.beneficiary, has + 100), await need(other, 60)];
    const press = (more = {}) => request('POST', '/api/finance/expenses/from-needs', { token: admin, body: { needIds, ...more } });
    const q = asked(await press());
    eq(`${q.needed} ${q.missing} ${q.canTakeRest}`, `${has + 160} 160 true`, 'one question');
    eq(sql1(`select count(*) from fin."TransactionNeeds" where "NeedId" in ('${needIds.join("','")}')`), '0', 'nothing made');
    const done = await press({ consent: { missing: 160, fromGeneral: true } });
    eq(`${done.status} ${done.data.made.map((m) => m.status).join()}`, '200 Approved,Approved', 'both posted');
    const parts = await Promise.all(done.data.made.map(async (m) => (await txn(fm, m.id)).linked[0]?.amount ?? 0));
    eq(parts.reduce((a, b) => a + b, 0), 160, `each its own part (${parts})`);
    eq(total(needsFund), 0, 'the needs\' fund');
    await api('POST', `${T}/${done.data.made[1].id}/reverse`, fm, { reason: 'KPROOF', post: true }, [201]);
    eq(total(needsFund), 60 - parts[1], 'one of them undone alone, with its own part');
    checks('sfd1 11');
  });

  /** A cash order of 200 for a new need under a sponsorship. */
  const cashOrder = async (sponsorship, memberId, start, durationTypeId, name) => {
    const need = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF مصروف ${name} ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId, dueDate: start,
        endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 200 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${need}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sponsorship}/assignments`, admin, { needId: need, memberId: null, fromDate: start }, [201]);
    // He says he paid; his income waits, so nothing of it is in the books and the association is asked.
    const { id: payment } = await api('POST', `/api/spn/sponsorships/${sponsorship}/payments`, admin, { memberId, amount: 200, paidOn: today(), reference: 'KPROOF', notes: null }, [201]);
    await api('POST', `/api/spn/payments/${payment}/confirm`, admin, undefined, [204]);
    const due = (await api('GET', `/api/spn/due?sponsorshipId=${sponsorship}`, admin)).rows.find((r) => r.needId === need) ?? fail('the need is not due');
    return (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sponsorship, kind: 'Cash', rows: [{ assignmentId: due.assignmentId, day: due.day }], notes: 'KPROOF' }, [201])).id;
  };

  await s.proof(12, 'A sponsorship order and a loan payout: the same question, the same answer', async () => {
    const base = await setup(f, fm, 'SFD');
    const amount = total(FUND.loan()) + 500;
    await take(ctx.B, amount);
    await take(GEN, 1000);
    const type = await product(f, fm, { name: 'SFD', amount, rate: 0, months: 1 });
    const { id: person } = await borrower(f, fm, { center: base.center, village: base.village, name: 'SFD' });
    const loan = await registerLoan(fm, { borrowerId: person, productId: type, projectId: base.project });
    const payout = (consent = null) => request('POST', `/api/finance/loans/${loan}/payout`, { token: fm, body: { accountId: ctx.box, date: null, method: null, reference: null, consent } });
    eq(asked(await payout()).missing, 500, 'the loans\' fund');
    eq(loanRow(loan).status, LOAN.Draft, 'the loan waits');
    const paid = await payout({ missing: 500, fromGeneral: true });
    eq(`${paid.status} ${loanRow(loan).status} ${total(FUND.loan())}`, `201 ${LOAN.Active} 0`, 'paid out');
    eq((await txn(fm, paid.data.transactionId)).linked[0].amount, 500, 'its part');
    checks('sfd1 12 loan');

    const start = today();
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
    const sp = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة SFD ${tag}`, fundId: ctx.C, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
      sponsor: { supplierId: f.ids.donor, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
    }, [201])).id;
    const spnNeed = (await api('POST', `/api/spn/families/${f.ids.beneficiary}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF مصروف SFD ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: start,
        endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
      cost: { quantity: null, unitPrice: null, amount: 200 }, cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${spnNeed}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId: spnNeed, memberId: null, fromDate: start }, [201]);
    const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;
    // The sponsor paid 200, but the money is not in the books yet: his income still waits.
    const { id: payment } = await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 200, paidOn: today(), reference: 'KPROOF', notes: null }, [201]);
    await api('POST', `/api/spn/payments/${payment}/confirm`, admin, undefined, [204]);
    const [due] = (await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin)).rows;
    const { id: order } = await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp, kind: 'Cash', rows: [{ assignmentId: due.assignmentId, day: due.day }], notes: 'KPROOF' }, [201]);
    const execute = (consent) => request('POST', `/api/spn/orders/${order}/execute`, { token: admin, body: { choice: 'AssociationPaysRest', reason: 'KPROOF', accountId: ctx.box, consent } });
    eq(asked(await execute(null)).missing, 200, 'the sponsorship\'s fund');
    const done = await execute({ missing: 200, fromGeneral: true, generalBelowZero: false });
    eq(done.status, 204, `executed ${JSON.stringify(done.data)}`);
    const doc = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${order}' and "Status" = 3`), 'the order\'s expense');
    eq(`${(await txn(fm, doc)).linked[0].amount} ${total(ctx.C)}`, '200 0', 'its part');
    checks('sfd1 12 order');

    // The association has 200 there, and an order waiting to be posted holds them: the next order can't spend them, account or not.
    await take(ctx.C, 200);
    const waiting = await cashOrder(sp, memberId, start, monthly, 'أول');
    const next = await cashOrder(sp, memberId, start, monthly, 'ثان');
    const run = (id, accountId) => request('POST', `/api/spn/orders/${id}/execute`, { token: admin, body: { choice: 'AssociationPaysRest', reason: 'KPROOF', accountId, consent: null } });
    eq((await run(waiting, null)).status, 204, 'the first waits in Finance');
    const refused = await run(next, ctx.box);
    eq(`${refused.status} ${refused.data?.title} ${total(ctx.C)}`, '409 Party.AssociationInsufficient 200', 'held money is not spent');
    checks('sfd1 12 held');
  });

  await s.proof(13, 'A count: the difference is on the fund picked, on the general one when none is, and may take it below zero', async () => {
    const box = await createAccount(fm, { nameAr: `KPROOF-SFD جرد ${tag}`, fundId: ctx.B, opening: 100, date: dayOffset(-5) });
    const count = async (day, left, fundId) => {
      const { id } = await api('POST', R, fm, { accountId: box, kind: 'CashCount', asOfDate: dayOffset(day), notes: null }, [201]);
      await api('PUT', `${R}/${id}/cash-count`, fm, { lines: [{ denomination: 1, count: left }] }, [204]);
      const { adjustmentTransactionId } = await api('POST', `${R}/${id}/submit`, fm, { reason: 'KPROOF', fundId }, [200]);
      return sql1(`select "FundId" from fin."FinancialTransactions" where "Id" = '${adjustmentTransactionId}'`);
    };
    const c = total(ctx.C);
    eq(await count(-4, 90, ctx.C), ctx.C, 'the fund that was picked');
    eq(total(ctx.C), c - 10, 'below zero, without a question');
    eq(await count(-3, 95, null), GEN, 'the general fund');
    await take(ctx.C, 10);
    checks('sfd1 13');
  });

  await s.proof(14, 'A Draft made by the store: the accountant changes its fund, then posts it', async () => {
    const item = await f.product('SFD');
    const warehouse = (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن SFD ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
    const { id: order } = await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: warehouse, supplierId: f.ids.vendor, notes: 'KPROOF' }, [201]);
    await api('POST', `/api/inventory/purchase-orders/${order}/lines`, admin, { productId: item, quantity: 2, notes: null, uomId: null }, [201]);
    await api('PUT', `/api/inventory/purchase-orders/${order}/send`, admin, undefined, [204]);
    const back = await serveModule(admin, ctx.A, 'Inventory');
    await f.receipt(warehouse, [[item, 2, 10]], { purchaseOrderId: order });
    const id = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourcePurchaseOrderId" = '${order}'`), 'the receipt\'s Draft');
    await back();
    const d = await txn(fm, id);
    eq(`${d.fundId} ${d.amount} ${d.accountId}`, `${ctx.A} 20 null`, 'on the fund that serves the store');
    await api('PUT', `${T}/${id}`, fm, {
      date: d.date, amount: d.amount, accountId: ctx.box, fundId: ctx.B, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: d.payeeSupplierId, payeeFamilyId: null, payeeText: d.payeeText, reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    const b = total(ctx.B);
    await posted(id);
    eq(total(ctx.B), b - 20, 'paid by the other fund');
    checks('sfd1 14');
  });

  await s.proof(15, 'A transfer from before the switch, between accounts of two funds: «عكس» gives each fund and each account its own back', async () => {
    const [a, b, box, bank] = [total(ctx.B), total(ctx.C), balanceOf(ctx.box), balanceOf(ctx.bank)];
    const { id } = await api('POST', '/api/finance/transfers', fm, {
      date: today(), amount: 7, fundId: ctx.B, fromAccountId: ctx.box, toAccountId: ctx.bank, paymentMethod: null, reference: null, notes: 'KPROOF' }, [201]);
    sql(`update fin."FinancialTransactions" set "ToFundId" = '${ctx.C}' where "Id" = '${id}'`); // the API can't make one any more
    await posted(id);
    eq(`${total(ctx.B)} ${total(ctx.C)} ${balanceOf(ctx.box)} ${balanceOf(ctx.bank)}`, `${a - 7} ${b + 7} ${box - 7} ${bank + 7}`, 'as it was posted then');
    await submit(fm, await reverse(fm, id));
    eq(`${total(ctx.B)} ${total(ctx.C)} ${balanceOf(ctx.box)} ${balanceOf(ctx.bank)}`, `${a} ${b} ${box} ${bank}`, 'undone');
    checks('sfd1 15');
  });

  return s.results;
}
