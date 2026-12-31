// EXP-F (association_docs#331): the finance documents chosen in a list, in one file: POST /api/finance/{transactions,loans,reconciliations}/export
// { ids, format }. Needs pdftotext (poppler-utils).
//
//   0  setup: one of each kind of movement, a loan being repaid, a loan not paid out yet and a cancelled one, a count and a bank check
//   1  one PDF: each document from a new page, in the order asked, with what its voucher says
//   2  a draft is stamped «مسودة», a cancelled one «ملغى», a posted one neither
//   3  the sheet: a row for each, in the order asked
//   4  a loan: the borrower's statement, with what was paid and the whole schedule; a row each in the sheet
//   5  a count and a bank check: the figures, the count by denomination, the movements that were on the statement
//   6  who may not: 404 outside their funds, 403 without the page's permission or, for a sheet, Finance.Reports.Export; 400 for a bad request
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, ok, suite, today } from './lib.mjs';
import { createAccount, expense, financeFixture, FUND, fundTransfer, income, reverse, setFundAccess, submit, txn } from './finlib.mjs';
import { borrower, collect, loanAccount, payout, product, registerLoan, setup } from './loanlib.mjs';
import { exportReader } from './exportlib.mjs';

const T = '/api/finance/transactions';
const L = '/api/finance/loans';
const R = '/api/finance/reconciliations';
const NOWHERE = '0193a000-0000-7000-8000-0000000fffff';
const shown = (day) => day.split('-').reverse().join('/');

export default async function exf1(f) {
  const s = suite('exf1');
  const { admin } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f, { loans: true, scoped: true });
  const { financemanager: fm, accountant: acc, kitchenaccountant: kitchen, loansofficer: officer } = fin.tokens;
  const { refused, pages, has, hasNot, count, sheet, rowOf } = exportReader('/api/finance', tag, fm);
  const d = {};
  const box = `KPROOF-خزينة تصدير ${tag}`;
  const bank = `KPROOF-بنك تصدير ${tag}`;
  const named = async (id) => ({ id, number: (await txn(fm, id)).number });
  const posted = async (id) => {
    await submit(fm, id);
    return named(id);
  };

  await s.proof(0, 'Setup: every kind of movement; loans in three states; a count and a bank check', async () => {
    const general = FUND.general();
    const opened = { fundId: general, date: dayOffset(-10) };
    const boxId = await createAccount(fm, { nameAr: box, opening: 9000, ...opened });
    const bankId = await createAccount(fm, { nameAr: bank, type: 'Bank', opening: 1000, ...opened });
    d.income = await posted(await income(fm, { accountId: boxId, fundId: general, amount: 1234.5, method: 'Cash', sourceText: `KPROOF-متبرع ${tag}`, notes: `KPROOF-بيان ${tag}` }));
    d.expense = await named(await expense(fm, { accountId: boxId, fundId: general, amount: 77, payeeText: `KPROOF-مستلم ${tag}` }));
    d.cancelled = await named(await expense(fm, { accountId: boxId, fundId: general, amount: 55 }));
    await api('POST', `${T}/${d.cancelled.id}/cancel`, fm, { reason: 'KPROOF' }, [200, 204]);
    d.transfer = await posted((await api('POST', '/api/finance/transfers', fm, {
      date: dayOffset(-2), amount: 300, fromAccountId: boxId, toAccountId: bankId, fundId: general, reference: `REF${tag}`, notes: 'KPROOF' }, [201])).id);
    const other = (await api('POST', '/api/finance/funds', fm, { code: `XF${tag}`.slice(0, 20), nameAr: `KPROOF-صندوق تصدير ${tag}`, notes: null }, [201])).id;
    d.between = await posted(await fundTransfer(fm, { fundId: general, toFundId: other, accountId: boxId, amount: 40 }));
    const wrong = await income(fm, { accountId: boxId, fundId: general, amount: 66 });
    await submit(fm, wrong);
    d.wrong = await named(wrong);
    d.reversal = await posted(await reverse(fm, wrong));

    const base = await setup(f, fm, 'EXF');
    const type = await product(f, fm, { name: 'EXF 1200', amount: 1200, rate: 0, months: 12 });
    const cash = await loanAccount(f, fm, { label: 'خزينة EXF', fund: 5000 });
    const loan = async (name) => {
      const { id: borrowerId, nid } = await borrower(f, acc, { center: base.center, village: base.village, name });
      const id = await registerLoan(acc, { borrowerId, productId: type, projectId: base.project });
      return { id, nid, name: `KPROOF-${name} ${tag}`, number: (await api('GET', `${L}/${id}`, fm)).loan.number };
    };
    d.loan = await loan('مقترض');
    await payout(acc, fm, d.loan.id, cash);
    d.collection = await named(await collect(acc, fm, d.loan.id, cash, 100));
    await collect(acc, fm, d.loan.id, cash, 60);
    d.newLoan = await loan('منتظر');
    d.noLoan = await loan('متراجع');
    await api('POST', `${L}/${d.noLoan.id}/cancel`, acc, { reason: 'KPROOF' }, [200, 204]);

    const check = async (accountId, kind, asOfDate) => {
      const { id } = await api('POST', R, fm, { accountId, kind, asOfDate, notes: `KPROOF-ملاحظة ${tag}` }, [201]);
      return { id, number: (await api('GET', `${R}/${id}`, fm)).number };
    };
    d.count = await check(boxId, 'CashCount', today());
    await api('PUT', `${R}/${d.count.id}/cash-count`, fm, { lines: [{ denomination: 200, count: 49 }, { denomination: 50, count: 2 }] }, [204]);
    d.bankCheck = await check(bankId, 'BankStatement', dayOffset(-1));
    const [moved] = await api('GET', `${R}/${d.bankCheck.id}/candidates`, fm);
    await api('PUT', `${R}/${d.bankCheck.id}/cleared-items`, fm, { ledgerEntryIds: [moved.ledgerEntryId] }, [204]);
    await api('PUT', `${R}/${d.bankCheck.id}/statement-balance`, fm, { statementBalance: 1300 }, [204]);
    await api('POST', `${R}/${d.bankCheck.id}/submit`, fm, { reason: null }, [200, 204]);
  });

  await s.proof(1, 'One PDF: each document from a new page, in the order asked, with what its voucher says', async () => {
    const p = await pages('transactions', [d.transfer.id, d.income.id, d.expense.id, d.between.id, d.reversal.id]);
    eq(p.length, 5, 'pages');
    [d.transfer, d.income, d.expense, d.between, d.reversal].forEach((doc, i) => has(p[i], doc.number, 'رواد للأعمال الخيرية', 'صفحة 1 من 1', 'المحاسب'));
    has(p[0], 'تحويل', 'من حساب', box, 'إلى حساب', bank, '300', shown(dayOffset(-2)), `REF${tag}`, 'مُرحّل');
    has(p[1], 'قبض', 'استلمنا من', `KPROOF-متبرع ${tag}`, '1,234.50', 'نقدًا', `KPROOF-بيان ${tag}`, box, 'المستلم');
    has(p[2], 'صرف', `KPROOF-مستلم ${tag}`, '77', 'المدير المالي');
    has(p[3], 'تحويل بين الصناديق', 'من صندوق', 'إلى صندوق', `KPROOF-صندوق تصدير ${tag}`);
    has(p[4], 'عكس', '66', d.wrong.number);
    has((await pages('transactions', [d.wrong.id]))[0], d.reversal.number);
    eq((await pages('transactions', [d.income.id, d.income.id])).length, 1, 'one document asked for twice');
  });

  await s.proof(2, 'A draft is stamped «مسودة», a cancelled one «ملغى», a posted one neither', async () => {
    const [draft, cancelled, done] = await pages('transactions', [d.expense.id, d.cancelled.id, d.income.id]);
    eq(count(draft, 'مسودة'), 2, 'the draft: its status and the stamp');
    has(cancelled, 'ملغي', 'ملغى');
    hasNot(done, 'مسودة', 'ملغى', 'ملغي');
  });

  await s.proof(3, 'The sheet has a row for each document, in the order asked', async () => {
    const rows = await sheet('transactions', [d.expense.id, d.income.id, d.transfer.id, d.collection.id, d.wrong.id]);
    const at = (doc) => rows.indexOf(rowOf(rows, doc.number));
    ok(at(d.expense) < at(d.income) && at(d.income) < at(d.transfer), 'the order');
    const says = (doc, ...words) => words.forEach((w) => ok(rowOf(rows, doc.number).includes(w), `«${w}» in ${rowOf(rows, doc.number)}`));
    says(d.income, 'قبض', '1234.5', box, `KPROOF-متبرع ${tag}`, 'مُرحّل', shown(today()));
    says(d.expense, 'صرف', '77', 'مسودة');
    says(d.transfer, 'تحويل', '300', box, bank);
    says(d.collection, '100', d.loan.number);
    says(d.wrong, d.reversal.number);
  });

  await s.proof(4, 'A loan: the borrower’s statement with what was paid and the whole schedule; a row each in the sheet', async () => {
    const whole = await pages('loans', [d.loan.id]);
    whole.forEach((page, i) => eq(count(page, 'الاسم') > 0, count(page, 'توقيع المستفيد') > 0, `page ${i + 1}: who signs is with where they sign`));
    const p = whole.join('');
    has(p, 'كشف حساب مستفيد', d.loan.number, d.loan.name, d.loan.nid, 'قيمة التمويل', '1,200', 'سجل الأقساط المدفوعة', 'المبلغ يختلف عن القسط', 'جدول الأقساط الكامل', 'مدفوع', 'جزئي', 'توقيع المستفيد');
    const [draft] = await pages('loans', [d.newLoan.id]);
    has(draft, d.newLoan.name, 'مسودة');
    const [gone] = await pages('loans', [d.noLoan.id]);
    has(gone, d.noLoan.name, 'ملغى');
    hasNot(p, 'مسودة', 'ملغى');
    const rows = await sheet('loans', [d.newLoan.id, d.loan.id]);
    ok(rows.indexOf(rowOf(rows, d.newLoan.number)) < rows.indexOf(rowOf(rows, d.loan.number)), 'the order');
    ok(['1200', '160', '1040', d.loan.name, d.loan.nid].every((w) => rowOf(rows, d.loan.number).includes(w)), `the loan: ${rowOf(rows, d.loan.number)}`);
  });

  await s.proof(5, 'A count and a bank check: the figures, the count by denomination, the movements of the statement', async () => {
    const [c, b] = await pages('reconciliations', [d.count.id, d.bankCheck.id]);
    has(c, 'جرد خزينة', d.count.number, box, 'المعدود فعليًا', '9,900', 'العد بالفئات', '49', `KPROOF-ملاحظة ${tag}`);
    eq(count(c, 'مسودة'), 2, 'a count not saved yet: its status and the stamp');
    has(b, 'مطابقة بنك', d.bankCheck.number, bank, 'رصيد الكشف', '1,300', d.transfer.number, 'ظهرت', 'مُرحّل');
    const rows = await sheet('reconciliations', [d.bankCheck.id, d.count.id]);
    ok(['مطابقة بنك', bank, '1300', '0'].every((w) => rowOf(rows, d.bankCheck.number).includes(w)), `the bank check: ${rowOf(rows, d.bankCheck.number)}`);
    ok(rowOf(rows, d.count.number).includes('9900'), 'the count');
  });

  await s.proof(6, 'Who may not: another fund’s document, a page that is not theirs, a sheet without Reports.Export, a bad request', async () => {
    await refused('a document of another fund', 404, 'Finance.TransactionNotFound', 'transactions', [d.income.id], 'pdf', kitchen);
    await refused('no such document beside a real one', 404, null, 'transactions', [d.income.id, NOWHERE], 'pdf');
    await refused('no such loan', 404, null, 'loans', [NOWHERE], 'pdf');
    await refused('no such check', 404, null, 'reconciliations', [NOWHERE], 'pdf');
    await refused('the loans officer has no «الحركات»', 403, null, 'transactions', [d.collection.id], 'pdf', officer);
    await refused('nor «الجرد والمطابقة»', 403, null, 'reconciliations', [d.count.id], 'pdf', officer);
    await setFundAccess(admin, FUND.loan(), fin.users.loansofficer.id);
    has((await pages('loans', [d.loan.id], officer))[0], d.loan.number);
    await refused('the loans officer asks for the sheet', 403, 'Report.ExportNotPermitted', 'loans', [d.loan.id], 'xlsx', officer);
    for (const list of ['transactions', 'loans', 'reconciliations']) {
      await refused(`${list}: no ids`, 400, null, list, [], 'pdf');
      await refused(`${list}: a CSV`, 400, null, list, [NOWHERE], 'csv');
      eq((await fetch(`${API_URL}/api/finance/${list}/export`, { method: 'POST' })).status, 401, `${list}: no token`);
    }
    await refused('101 documents', 400, null, 'transactions', Array.from({ length: 101 }, (_, i) => NOWHERE.slice(0, -3) + String(i).padStart(3, '0')), 'pdf');
  });

  return s.results;
}
