// The notification center (association_docs#292), ticket 302: the finance kinds, by each person's funds: 29 to 33.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//    1  33: a fund that falls below zero reaches who manages the funds, and is done when money is back
//    2  33: its texts for 2, 5 and 11
//    3  31: a document a receipt made reaches who posts; done when it is posted, and waits again when it is to be reviewed
//    4  31: its texts for 2, 5 and 11
//    5  29: an installment near its day, then late after the grace days and not before; done when it is collected
//    6  29: its texts for 2, 5 and 11, near and late; the loans page says «قريبًا» of the same loans
//    7  30: a follow-up day reaches the person who set it and nobody else; a later contact or the end of the loan ends it
//    8  30: its texts for 2, 5 and 11
//    9  32: an account not checked reaches who may check it with every fund, and is done when it is counted
//   10  32: its texts for 2, 5 and 11, and its days are the finance setting that the home and the accounts list follow
//   11  two people with different funds have different numbers and records; a fund taken from a person hides its records
//   12  the same for the loans and the automatic documents; a document moved to another fund leaves
//      the people of the old one and is told to those of the new one
//
// Several matters in one check: `atOnce` holds the check back by its own lock while they are made.
import { api, DB, dayOffset, eq, ok, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { psqlSpawn } from '../../lib/psql.mjs';
import { assertBalanced, assertLoanConsistent, createAccount, expectError, expense, financeFixture, FUND, fundTransfer, income, setFundAccess, setSetting, submit, txn } from './finlib.mjs';
import { borrower, collect, product, setup } from './loanlib.mjs';
import { LIST, check, mine, morning, one, unread } from './ntflib.mjs';
import { employeeNames, newUser } from './rvlib.mjs';

employeeNames({
  ntffmanager: 'مدير مالي الإشعارات', ntffaccountant: 'محاسب الإشعارات', ntffloans: 'مسؤول قروض الإشعارات', ntffcook: 'طاه بلا مالية',
  ntffa: 'مدير صندوق أ', ntffb: 'مدير صندوق ب', ntffreader: 'قارئ الحسابات', ntffnofund: 'مسؤول قروض بلا صندوق', ntffcolleague: 'زميل مسؤول القروض',
});

const [INSTALLMENT, FOLLOW_UP, ENTRY, UNCHECKED, BELOW_ZERO] = [29, 30, 31, 32, 33];
const T = '/api/finance/transactions';
const F = '/api/finance/funds';
const L = '/api/finance/loans';
const R = '/api/finance/reconciliations';
const LOCK = 0x4e5446; // NotificationCheck

const times = (count, make) => Promise.all(Array.from({ length: count }, make));

/** A date some months later, on the last day of a shorter month: as the installments are laid. */
const plusMonths = (date, months) => {
  const [y, m, d] = date.split('-').map(Number);
  const last = new Date(Date.UTC(y, m - 1 + months + 1, 0)).getUTCDate();
  return new Date(Date.UTC(y, m - 1 + months, Math.min(d, last))).toISOString().slice(0, 10);
};

export default async function ntffin(f) {
  const s = suite('ntffin', { sameDay: true });
  const { admin } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, { loans: true });
  const fm = fin.tokens.financemanager;
  let made = 0;

  const fund = async (name, allowNegative = false) => {
    made += 1;
    const nameAr = `KPROOF-${name} ${tag}-${made}`;
    return { id: (await api('POST', F, admin, { code: `NTF${made}${tag}`.slice(0, 20), nameAr, notes: null, allowNegative }, [201])).id, nameAr };
  };
  let box;
  /** A cash box with money of the general fund, so that every payment here is carried. */
  const cash = async () => {
    if (!box) {
      box = await createAccount(admin, { nameAr: `KPROOF-خزينة الإشعارات ${tag}`, fundId: null, date: dayOffset(-1) });
      await submit(admin, await income(admin, { accountId: box, fundId: FUND.general(), amount: 100000 }));
    }
    return box;
  };
  /** The fund pays what it does not have, after the question. */
  const payBelowZero = async (of, amount) => {
    const id = await expense(admin, { accountId: await cash(), fundId: of.id, amount });
    await api('POST', `${T}/${id}/submit`, admin, { consent: { missing: amount, fromGeneral: false } }, [204]);
    return id;
  };
  const feed = async (of, amount) => submit(admin, await fundTransfer(admin, { fundId: FUND.general(), toFundId: of.id, accountId: await cash(), amount }));

  /** Whoever works in these funds only. */
  const limitedTo = async (label, role, ...funds) => {
    const u = await newUser(admin, label, [role]);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'Finance.Funds.AllFunds', reason: 'KPROOF', expiresAt: null }, [200, 204]);
    for (const of of funds) await setFundAccess(admin, of.id, u.id, true);
    return { ...u, token: await userToken(admin, u) };
  };
  /** What a person is told of these records, by the line. */
  const told = async (person, kind, ...names) => (await mine(person.token, kind)).filter((n) => names.some((name) => n.lineAr.includes(name)));
  const isTold = (person, kind, name) => waitFor(async () => (await told(person, kind, name))[0], `kind ${kind}: ${name}`, 30000);
  const isDone = (person, kind, name) => waitFor(async () => (await told(person, kind, name))[0]?.isDone, `«تم» of kind ${kind}: ${name}`, 30000);

  /** What `make` does is seen by one check: none runs while it works, because its lock is held. */
  const atOnce = async (make) => {
    const holder = psqlSpawn(['-U', 'postgres', '-d', DB, '-At', '-q'], { stdin: true, stdio: ['pipe', 'pipe', 'inherit'] });
    try {
      await new Promise((resolve, reject) => {
        holder.stdout.once('data', resolve);
        holder.once('error', reject);
        holder.stdin.write(`select 'held' from pg_advisory_lock(${LOCK});\n`);
      });
      return await make();
    } finally {
      holder.stdin.end();
    }
  };

  // ---------------- 33 ----------------
  await s.proof(1, '33: a fund below zero reaches who manages the funds, and is done when money is back in it', async () => {
    const [manager, accountant, cook] = [await newUser(admin, 'ntffmanager', ['FinanceManager']), await newUser(admin, 'ntffaccountant', ['Accountant']), await newUser(admin, 'ntffcook', ['Cook'])];
    const [below, above] = [await fund('صندوق سالب', true), await fund('صندوق موجب')];
    await feed(above, 100);
    await payBelowZero(below, 250.75);
    const row = await isTold(manager, BELOW_ZERO, below.nameAr);
    eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, `صندوق برصيد سالب | ${below.nameAr} | finance 1 true false`, 'the text, without the amount');
    eq(JSON.stringify((await one(manager.token, row.id)).records), JSON.stringify([{ recordId: below.id, nameAr: below.nameAr }]), 'it opens the fund');
    ok((await told({ token: admin }, BELOW_ZERO, below.nameAr)).length === 1, 'مدير النظام');
    eq((await told(manager, BELOW_ZERO, above.nameAr)).length, 0, 'a fund with money is not told');
    for (const [who, person] of [['an accountant', accountant], ['a cook', cook]]) eq((await mine(person.token, BELOW_ZERO)).length, 0, `${who}: nothing`);

    await feed(below, 100);
    await check();
    eq((await told(manager, BELOW_ZERO, below.nameAr))[0].isDone, false, 'still below zero');
    await feed(below, 150.75);
    await isDone(manager, BELOW_ZERO, below.nameAr);
    assertBalanced('ntffin 1');
  });

  await s.proof(2, '33: the texts for 2, 5 and 11 funds', async () => {
    for (const [count, title] of [[2, 'صندوقان برصيد سالب'], [5, '5 صناديق برصيد سالب'], [11, '11 صندوقًا برصيد سالب']]) {
      const reader = await newUser(admin, 'ntffreader', ['FinanceManager']);
      const funds = [];
      for (let i = 0; i < count; i += 1) funds.push(await fund('صندوق', true));
      await atOnce(async () => {
        for (const of of funds) await payBelowZero(of, 10);
      });
      await waitFor(async () => (await mine(reader.token, BELOW_ZERO)).length > 0, title, 30000);
      eq((await mine(reader.token, BELOW_ZERO)).map((n) => n.titleAr).join(), title, `${count}: one`);
      for (const of of funds) await feed(of, 10);
    }
  });

  // ---------------- 31 ----------------
  let item;
  /** The Draft expense that a receipt makes. */
  const receiptEntry = async () => {
    item ??= await f.product('NTF');
    const receipt = await f.receipt(f.ids.main, [[item, 2, 10]]);
    const id = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceReceiptId" = '${receipt}'`), 'the receipt\'s Draft');
    return { id, receipt, number: sql1(`select "Number" from fin."FinancialTransactions" where "Id" = '${id}'`) };
  };
  const cancelEntry = (entry) => api('POST', `${T}/${entry.id}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);

  await s.proof(3, '31: a document made by a receipt reaches who posts it; done when posted, and it waits again when it is to be reviewed', async () => {
    const [accountant, officer] = [await newUser(admin, 'ntffaccountant', ['Accountant']), await newUser(admin, 'ntffloans', ['LoansOfficer'])];
    const entry = await receiptEntry();
    const byHand = await txn(fm, await expense(fm, { accountId: await cash(), fundId: FUND.general(), amount: 5 }));
    const row = await isTold(accountant, ENTRY, entry.number);
    eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.isLate}`, `حركة تلقائية بانتظار الترحيل أو المراجعة | ${entry.number} | finance false`, 'the text and the number');
    eq((await one(accountant.token, row.id)).records.map((r) => r.recordId).join(), entry.id, 'it opens the document');
    ok((await told({ token: fm }, ENTRY, entry.number)).length === 1, 'مدير مالي');
    ok((await told({ token: admin }, ENTRY, entry.number)).length === 1, 'مدير النظام');
    eq((await mine(officer.token, ENTRY)).length, 0, 'not who may not post');
    await check();
    eq((await told(accountant, ENTRY, byHand.number)).length, 0, 'a Draft someone wrote is not automatic');
    await cancelEntry(byHand);

    const d = await txn(admin, entry.id);
    await api('PUT', `${T}/${entry.id}`, admin, {
      date: d.date, amount: d.amount, accountId: await cash(), fundId: FUND.general(), categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: d.payeeSupplierId, payeeFamilyId: null, payeeText: d.payeeText, reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    await check();
    eq((await told(accountant, ENTRY, entry.number))[0].isDone, false, 'completed, and still to be posted');
    await submit(admin, entry.id);
    await isDone(accountant, ENTRY, entry.number);

    await f.cancelEntry(entry.receipt);
    await waitFor(async () => !(await told(accountant, ENTRY, entry.number))[0].isDone, 'to be reviewed', 30000);
    eq((await told(accountant, ENTRY, entry.number)).map((n) => n.id).join(), row.id, 'the same one');
    await api('POST', `${T}/${entry.id}/review`, accountant.token, undefined, [204]);
    await isDone(accountant, ENTRY, entry.number);
    assertBalanced('ntffin 3');
  });

  await s.proof(4, '31: the texts for 2, 5 and 11 documents', async () => {
    for (const [count, title] of [
      [2, 'حركتان تلقائيتان بانتظار الترحيل أو المراجعة'], [5, '5 حركات تلقائية بانتظار الترحيل أو المراجعة'], [11, '11 حركة تلقائية بانتظار الترحيل أو المراجعة'],
    ]) {
      const reader = await newUser(admin, 'ntffreader', ['Accountant']);
      const entries = await atOnce(async () => {
        const all = [];
        for (let i = 0; i < count; i += 1) all.push(await receiptEntry());
        return all;
      });
      await waitFor(async () => (await mine(reader.token, ENTRY)).length > 0, title, 30000);
      eq((await mine(reader.token, ENTRY)).map((n) => n.titleAr).join(), title, `${count}: one`);
      for (const entry of entries) await cancelEntry(entry);
    }
  });

  // ---------------- 29, 30 ----------------
  let lending;
  /** A loan whose first installment is due on one of these days from today, the first that a loan can have, and the next a month later. */
  const lend = async (name, ...days) => {
    lending ??= (async () => ({
      ...(await setup(f, admin, 'NTF')), product: await product(f, admin, { name: 'قرض الإشعارات', amount: 1200, rate: 0, months: 12 }),
    }))();
    const where = await lending;
    const n = (made += 1); // several are made side by side
    const execution = days.map((n) => ({ due: dayOffset(n), from: plusMonths(dayOffset(n), -1) })).find((d) => plusMonths(d.from, 1) === d.due);
    const { id: borrowerId } = await borrower(f, admin, { ...where, name: `${name} ${n}` });
    const id = (await api('POST', `${L}/opening`, admin, {
      borrowerId, newBorrower: null, productId: where.product, projectId: where.project, registrationDate: execution.from, executionDateOverride: execution.from,
      guarantor: null, notes: 'KPROOF', collectedToDate: 0, asOfDate: today(),
    }, [201])).id;
    await api('POST', `${L}/${id}/activate`, admin, undefined, [200, 204]);
    return { id, nameAr: `KPROOF-${name} ${n} ${tag}` };
  };
  /** Time passes over a loan: its first installment is due on one of these days from today now, as if it had always been. */
  const nowDue = (loan, ...days) => {
    const from = days.map((n) => plusMonths(dayOffset(n), -1)).find((d, i) => plusMonths(d, 1) === dayOffset(days[i]));
    sql(`update fin."Loans" set "RegistrationDate" = '${from}', "ExecutionDate" = '${from}', "ExecutionDateOverride" = '${from}' where "Id" = '${loan.id}';
         update fin."LoanInstallments" set "DueDate" = (date '${from}' + make_interval(months => "SeqNo"))::date where "LoanId" = '${loan.id}';
         update ntf."Matters" m set "Date" = i."DueDate" from fin."LoanInstallments" i where i."Id" = m."RecordId" and i."LoanId" = '${loan.id}' and m."SolvedAtUtc" is null`);
  };
  const NEAR = [3, 2, 1, 0];
  const LATE = [-6, -7, -8, -9];
  const IN_GRACE = [-4, -3, -2, -1];
  const officerOf = async (label) => {
    const officer = await newUser(admin, label, ['LoansOfficer']);
    await setFundAccess(admin, FUND.loan(), officer.id, true);
    return officer;
  };

  await s.proof(5, '29: an installment is told 3 days before its day, and once when it is late: after the grace days', async () => {
    const [officer, accountant, cook] = [await officerOf('ntffloans'), await newUser(admin, 'ntffaccountant', ['Accountant']), await newUser(admin, 'ntffcook', ['Cook'])];
    await morning(INSTALLMENT);
    const [near, far] = [await lend('مقترض قريب', ...NEAR), await lend('مقترض بعيد', 7, 6, 5, 4)];
    await check();
    eq((await told(officer, INSTALLMENT, near.nameAr)).length, 0, 'told today already: nothing before the next morning');
    await morning(INSTALLMENT);
    const [row] = await told(officer, INSTALLMENT, near.nameAr);
    ok(row, 'مسؤول القروض');
    eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total} ${row.isLate}`, `استحقاق قسط خلال 3 أيام | ${near.nameAr} | finance 1 false`, 'the text and the borrower');
    eq(JSON.stringify((await one(officer.token, row.id)).records), JSON.stringify([{ recordId: near.id, nameAr: near.nameAr }]), 'it opens the loan');
    for (const [who, person] of [['محاسب', accountant], ['مدير مالي', { token: fm }], ['مدير النظام', { token: admin }]]) eq((await told(person, INSTALLMENT, near.nameAr)).length, 1, who);
    eq((await mine(cook.token, INSTALLMENT)).length, 0, 'not a cook');
    eq((await told(officer, INSTALLMENT, far.nameAr)).length, 0, 'nor of one a week away');

    nowDue(near, ...IN_GRACE);
    await morning(INSTALLMENT);
    eq((await told(officer, INSTALLMENT, near.nameAr)).map((n) => `${n.id} ${n.isDone} ${n.isLate}`).join(), `${row.id} false false`, 'past its day, inside the grace days: as it was');
    nowDue(near, ...LATE);
    await morning(INSTALLMENT);
    eq((await told(officer, INSTALLMENT, near.nameAr)).map((n) => `${n.titleAr} ${n.isLate} ${n.isUnread}`).join(), 'تأخر سداد قسط true true', 'late: in the place of the earlier one');
    await morning(INSTALLMENT);
    eq((await told(officer, INSTALLMENT, near.nameAr)).length, 1, 'never a third time');

    await collect(admin, admin, near.id, await cash(), 100);
    await isDone(officer, INSTALLMENT, near.nameAr);

    const waits = await lend('مقترض بالمهلة', ...IN_GRACE);
    try {
      await setSetting(admin, 'Finance.Loans.LateGraceDays', '0');
      await morning(INSTALLMENT);
      eq((await told(officer, INSTALLMENT, waits.nameAr)).map((n) => n.titleAr).join(), 'تأخر سداد قسط', 'the grace days are the setting of the loans');
    } finally {
      await setSetting(admin, 'Finance.Loans.LateGraceDays', '5');
    }
    assertLoanConsistent('ntffin 5');
  });

  await s.proof(6, '29: the texts for 2, 5 and 11 installments, and the loans page has the same ones as near', async () => {
    for (const [count, near, late] of [
      [2, 'استحقاق قسطين خلال 3 أيام', 'تأخر سداد قسطين'], [5, 'استحقاق 5 أقساط خلال 3 أيام', 'تأخر سداد 5 أقساط'], [11, 'استحقاق 11 قسطًا خلال 3 أيام', 'تأخر سداد 11 قسطًا'],
    ]) {
      await morning(INSTALLMENT);
      const reader = await officerOf('ntffreader');
      const loans = { near: await times(count, () => lend('قريب', ...NEAR)), late: await times(count, () => lend('متأخر', ...LATE)), far: [await lend('بعيد', 7, 6, 5, 4)] };
      await morning(INSTALLMENT);
      eq((await mine(reader.token, INSTALLMENT)).map((n) => `${n.titleAr} ${n.isLate}`).sort().join(' / '), [`${near} false`, `${late} true`].sort().join(' / '), `${count}: one each`);
      const page = new Map((await api('GET', `${L}?lifecycle=Active`, reader.token)).map((l) => [l.id, `${l.figures.dueSoon} ${l.figures.late}`]));
      const read = (of) => [...new Set(of.map((l) => page.get(l.id)))].join();
      eq(`${read(loans.near)} / ${read(loans.late)} / ${read(loans.far)}`, 'true 0 / false 1 / false 0', 'the page: near, late, neither');
    }
  });

  /** A person's contact with a borrower, to be followed up on this day. */
  const contact = (person, loan, followUpOn) =>
    api('POST', `${L}/${loan.id}/contacts`, person.token, { reason: 'DueThisMonth', outcome: 'Promised', followUpOn, note: null }, [201]);

  await s.proof(7, '30: a follow-up reaches the person who set it, on its day; a later contact or the end of the loan ends it', async () => {
    const [mineToo, colleague] = [await officerOf('ntffloans'), await officerOf('ntffcolleague')];
    const [called, paid, later] = [await lend('متابعة', 20, 19, 18, 17), await lend('متابعة تنتهي', 20, 19, 18, 17), await lend('متابعة لاحقة', 20, 19, 18, 17)];
    await contact(mineToo, called, today());
    await contact(colleague, paid, today());
    await contact(mineToo, later, dayOffset(1));
    await morning(FOLLOW_UP);
    const [row] = await told(mineToo, FOLLOW_UP, called.nameAr);
    ok(row, 'who set it');
    eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.total}`, `موعد متابعة مستفيد اليوم | ${called.nameAr} | finance 1`, 'the text and the borrower');
    eq(JSON.stringify((await one(mineToo.token, row.id)).records), JSON.stringify([{ recordId: called.id, nameAr: called.nameAr }]), 'it opens the loan');
    eq((await mine(colleague.token, FOLLOW_UP)).map((n) => n.lineAr).join(), paid.nameAr, 'the colleague: their own only');
    for (const [who, token] of [['مدير النظام', admin], ['مدير مالي', fm]]) eq((await told({ token }, FOLLOW_UP, called.nameAr, paid.nameAr)).length, 0, `${who} did not set it`);
    eq((await told(mineToo, FOLLOW_UP, later.nameAr)).length, 0, 'tomorrow is not today');

    await contact(colleague, called, null);
    await isDone(mineToo, FOLLOW_UP, called.nameAr);
    await collect(admin, admin, paid.id, await cash(), 1200);
    await isDone(colleague, FOLLOW_UP, paid.nameAr);
  });

  await s.proof(8, '30: the texts for 2, 5 and 11 borrowers', async () => {
    for (const [count, title] of [[2, 'موعد متابعة مستفيدين اليوم'], [5, 'موعد متابعة 5 مستفيدين اليوم'], [11, 'موعد متابعة 11 مستفيدًا اليوم']]) {
      const officer = await officerOf('ntffreader');
      await morning(FOLLOW_UP);
      await times(count, async () => contact(officer, await lend('متابعة', 20, 19, 18, 17), today()));
      await morning(FOLLOW_UP);
      eq((await mine(officer.token, FOLLOW_UP)).map((n) => n.titleAr).join(), title, `${count}: one`);
    }
  });

  // ---------------- 32 ----------------
  /** An account opened this many days ago, that nobody has checked. */
  const unchecked = async (days, type = 'Cash') => {
    const n = (made += 1);
    const nameAr = `KPROOF-حساب بلا مراجعة ${tag}-${n}`;
    return { id: await createAccount(admin, { nameAr, type, fundId: null, date: dayOffset(-days), ...(type === 'Bank' ? { accountNumber: `NTF-${tag}-${n}` } : {}) }), nameAr };
  };

  await s.proof(9, '32: an account not checked for 30 days reaches who has every fund and may check it; done when it is counted', async () => {
    const [accountant, officer, limited] = [await newUser(admin, 'ntffaccountant', ['Accountant']), await officerOf('ntffloans'), await limitedTo('ntffa', 'Accountant', await fund('صندوق المحاسب'))];
    await morning(UNCHECKED);
    const [old, recent] = [await unchecked(31), await unchecked(30)];
    await morning(UNCHECKED);
    const [row] = await told(accountant, UNCHECKED, old.nameAr);
    ok(row, 'محاسب');
    eq(`${row.titleAr} | ${row.lineAr} | ${row.module} ${row.isLate}`, `حساب بلا مراجعة منذ 30 يومًا | ${old.nameAr} | finance false`, 'the text and the account');
    eq((await one(accountant.token, row.id)).records.map((r) => r.recordId).join(), old.id, 'it opens the account');
    for (const [who, token] of [['مدير مالي', fm], ['مدير النظام', admin]]) eq((await told({ token }, UNCHECKED, old.nameAr)).length, 1, who);
    eq((await told(accountant, UNCHECKED, recent.nameAr)).length, 0, '30 days are not more than 30');
    eq((await mine(officer.token, UNCHECKED)).length, 0, 'not who may not check');
    eq((await mine(limited.token, UNCHECKED)).length, 0, 'nor who has one fund only');
    await expectError('POST', R, limited.token, { accountId: old.id, kind: 'CashCount', asOfDate: today(), notes: null }, 403, 'Reconciliation.NeedsAllFunds');

    const { id } = await api('POST', R, accountant.token, { accountId: old.id, kind: 'CashCount', asOfDate: today(), notes: null }, [201]);
    await api('PUT', `${R}/${id}/cash-count`, accountant.token, { lines: [{ denomination: 1, count: 0 }] }, [204]);
    await api('POST', `${R}/${id}/submit`, accountant.token, { reason: null, fundId: null }, [200, 204]);
    await isDone(accountant, UNCHECKED, old.nameAr);
  });

  await s.proof(10, '32: the texts for 2, 5 and 11 accounts, and the days are a finance setting that the pages follow', async () => {
    for (const [count, title] of [[2, 'حسابان بلا مراجعة منذ 30 يومًا'], [5, '5 حسابات بلا مراجعة منذ 30 يومًا'], [11, '11 حسابًا بلا مراجعة منذ 30 يومًا']]) {
      await morning(UNCHECKED);
      const reader = await newUser(admin, 'ntffreader', ['Accountant']);
      await times(count, () => unchecked(31));
      await morning(UNCHECKED);
      eq((await mine(reader.token, UNCHECKED)).map((n) => n.titleAr).join(), title, `${count}: one`);
    }

    const DAYS = 'Finance.Accounts.CheckAfterDays';
    eq((await api('GET', '/api/finance/settings', admin)).find((x) => x.key === DAYS)?.value, '30', 'the setting as it comes');
    for (const value of ['0', '366', 'x']) await expectError('PUT', `/api/finance/settings/${DAYS}`, admin, { value }, 400);
    const reader = await newUser(admin, 'ntffreader', ['Accountant']);
    const [ten, eleven] = [await unchecked(10), await unchecked(11)];
    const home = async () => (await api('GET', '/api/finance/dashboard', admin)).accountsNotReconciled.map((a) => a.accountId);
    ok(!(await home()).includes(eleven.id), 'the home: not yet');
    try {
      await setSetting(admin, DAYS, '10');
      await morning(UNCHECKED);
      const [row] = await mine(reader.token, UNCHECKED);
      eq(row.titleAr.endsWith('بلا مراجعة منذ 10 أيام'), true, `its days: ${row.titleAr}`);
      const ids = (await one(reader.token, row.id)).records.map((r) => r.recordId);
      eq(`${ids.includes(eleven.id)} ${ids.includes(ten.id)}`, 'true false', 'the notification');
      const shown = await home();
      eq(`${shown.includes(eleven.id)} ${shown.includes(ten.id)}`, 'true false', 'the home');
      eq((await api('GET', '/api/finance/accounts', admin)).find((a) => a.id === ten.id).checkAfterDays, 10, 'the accounts list');
      eq((await api('GET', `${LIST}/kinds`, reader.token)).find((k) => k.kind === UNCHECKED).number, 10, 'what the person reads in «ما يصلني»');
    } finally {
      await setSetting(admin, DAYS, '30');
    }
  });

  // ---------------- the funds of a person ----------------
  await s.proof(11, 'Two people with different funds have different numbers and records; a fund taken from a person hides its records', async () => {
    const [a, b] = [await fund('صندوق أ', true), await fund('صندوق ب', true)];
    const a2 = await fund('صندوق أ الثاني', true);
    const [ofA, ofB, ofNone] = [await limitedTo('ntffa', 'FinanceManager', a, a2), await limitedTo('ntffb', 'FinanceManager', b), await limitedTo('ntffnofund', 'FinanceManager')];
    const all = await newUser(admin, 'ntffmanager', ['FinanceManager']);
    await atOnce(async () => {
      for (const of of [a, a2, b]) await payBelowZero(of, 10);
    });
    await isTold(all, BELOW_ZERO, a.nameAr);
    const seen = async (person) => {
      const rows = await mine(person.token, BELOW_ZERO);
      const records = await Promise.all(rows.map((n) => one(person.token, n.id)));
      return `${rows.map((n) => n.titleAr).join()} | ${records.flatMap((r) => r.records.map((x) => x.nameAr)).sort().join()} | ${await unread(person.token)}`;
    };
    const names = (...funds) => funds.map((x) => x.nameAr).sort().join();
    eq(await seen(all), `3 صناديق برصيد سالب | ${names(a, a2, b)} | 1`, 'every fund');
    eq(await seen(ofA), `صندوقان برصيد سالب | ${names(a, a2)} | 1`, 'the first person: two');
    eq(await seen(ofB), `صندوق برصيد سالب | ${names(b)} | 1`, 'the second: one');
    eq(await seen(ofNone), ' |  | 0', 'no fund, nothing');

    await setFundAccess(admin, a2.id, ofA.id, false);
    eq(await seen(ofA), `صندوق برصيد سالب | ${names(a)} | 1`, 'one fund taken: its record is hidden');
    await setFundAccess(admin, a.id, ofA.id, false);
    eq(await seen(ofA), ' |  | 0', 'the other too: nothing remains');
    await setFundAccess(admin, a.id, ofA.id, true);
    eq(await seen(ofA), `صندوق برصيد سالب | ${names(a)} | 1`, 'given back: it is there again');
    for (const of of [a, a2, b]) await feed(of, 10);
  });

  await s.proof(12, 'The funds of a person count for the loans and the automatic documents too', async () => {
    const [officer, none] = [await officerOf('ntffloans'), await newUser(admin, 'ntffnofund', ['LoansOfficer'])];
    const other = await fund('صندوق آخر');
    const outside = await limitedTo('ntffb', 'Accountant', other);
    await morning(INSTALLMENT);
    const loan = await lend('مقترض الصندوق', ...NEAR);
    await morning(INSTALLMENT);
    eq(`${(await told(officer, INSTALLMENT, loan.nameAr)).length} ${(await mine(none.token, INSTALLMENT)).length} ${(await mine(outside.token, INSTALLMENT)).length}`, '1 0 0', 'the fund of the loan');
    const first = await receiptEntry();
    const inside = await limitedTo('ntffa', 'Accountant', { id: (await txn(admin, first.id)).fundId });
    const entry = await receiptEntry();
    await isTold(inside, ENTRY, entry.number);
    eq((await mine(outside.token, ENTRY)).length, 0, 'a document of another fund');
    const d = await txn(admin, entry.id);
    await api('PUT', `${T}/${entry.id}`, admin, {
      date: d.date, amount: d.amount, accountId: null, fundId: other.id, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: null, sourceText: null,
      payeeSupplierId: d.payeeSupplierId, payeeFamilyId: null, payeeText: d.payeeText, reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    await check();
    eq((await told(inside, ENTRY, entry.number)).length, 0, 'moved to another fund: it leaves the people of the old one');
    eq((await told({ token: fm }, ENTRY, entry.number)).length, 1, 'and stays with who has both, not told again');
    eq((await told(outside, ENTRY, entry.number)).map((n) => `${n.titleAr} ${n.isUnread}`).join(), 'حركة تلقائية بانتظار الترحيل أو المراجعة true', 'the people of the new fund are told: for them it came now');
    for (const each of [first, entry]) await cancelEntry(each);
  });

  return s.results;
}
