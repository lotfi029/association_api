// FINANCE rev. 2 L7-L8 (docs/FINANCE-R2-PLAN.md §3.6; review A1, R2, R3, R7; D-19, D-20): payroll posting by department
// totals, then (L8) the position report. Five tagged HR departments carry the prototype sheet; the other departments of
// the database stay 0. Two tagged Other funds stand in for the prototype's General and Kitchen funds (the dev General
// fund is reconciled as of today, which R3 refuses - proved here on a third tagged fund instead, so the proof holds on a
// fresh database too). Each run takes a free (year, month) slot in 2090-2099, so dev reruns never collide on the
// one-live-sheet-per-month index. The tagged departments are deactivated at the end.
import { api, eq, log, ok, sql, sql1, suite, today } from './lib.mjs';
import { approve, assertLoanConsistent, createAccount, expectError, financeFixture, income, reverse, submit } from './finlib.mjs';

const SHEET = [
  { dep: 'الإدارة', g: 3600, ins: 400, tax: 150, oth: 0, fund: 'A' },
  { dep: 'المحاسبة', g: 1900, ins: 210, tax: 60, oth: 0, fund: 'A' },
  { dep: 'المطبخ — طهاة', g: 2100, ins: 230, tax: 0, oth: 100, fund: 'B' },
  { dep: 'المطبخ — خدمات', g: 1000, ins: 110, tax: 0, oth: 0, fund: 'B' },
  { dep: 'الأنشطة والبحث الاجتماعي', g: 1500, ins: 100, tax: 0, oth: 0, fund: 'A' },
];

export default async function fin14(f) {
  const s = suite('fin14');
  const { admin } = f.tokens;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const P = '/api/finance/payroll';
  const ctx = { deps: [] };

  const freeSlot = (skip = []) => {
    let n = parseInt(f.tag, 36) % 120;
    for (let i = 0; i < 120; i++, n = (n + 1) % 120) {
      const year = 2090 + Math.floor(n / 12);
      const month = (n % 12) + 1;
      if (skip.some((x) => x.year === year && x.month === month)) continue;
      if (sql1(`select count(*) from fin."PayrollPostings" where "Year" = ${year} and "Month" = ${month} and "Status" <> 3`) === '0') return { year, month };
    }
    throw new Error('no free payroll slot in 2090-2099');
  };
  const fund = async (code, name, opening) => {
    const id = (await api('POST', '/api/finance/funds', fm, { code: `${code}${f.tag}`.slice(0, 20), nameAr: `KPROOF-${name} ${f.tag}`, nameEn: null, notes: null })).id;
    const account = await createAccount(fm, { nameAr: `KPROOF-خزينة ${name} ${f.tag}`, fundId: id, opening, date: '2026-01-01' });
    return { id, account, name: `KPROOF-${name} ${f.tag}` };
  };
  const linesFor = (map) => SHEET.map((r, i) => ({
    departmentId: ctx.deps[i], gross: r.g, insurance: r.ins, tax: r.tax, other: r.oth, employerShare: 0, fundId: map[r.fund].id,
  }));

  await s.proof(0, 'Setup: five tagged HR departments, tagged funds A/B (the prototype\'s General/Kitchen), C (reconciled today), D (short)', async () => {
    for (const [i, r] of SHEET.entries()) {
      ctx.deps.push((await api('POST', '/api/departments', admin, { code: `F14${f.tag}${i}`.slice(0, 20), nameAr: `KPROOF-${r.dep} ${f.tag}`, nameEn: null })).id);
    }
    ctx.A = await fund('F14A', 'رواتب عام', 100000);
    ctx.B = await fund('F14B', 'رواتب مطبخ', 100000);
    ctx.C = await fund('F14C', 'رواتب مسوى', 1000);
    ctx.D = await fund('F14D', 'رواتب قليل', 100);
    // C: a cash count as of today with no difference, approved - the fund is reconciled as of today.
    const R = '/api/finance/reconciliations';
    const r = (await api('POST', R, acc, { accountId: ctx.C.account, kind: 'CashCount', asOfDate: today(), notes: `KPROOF ${f.tag}` })).id;
    await api('PUT', `${R}/${r}/cash-count`, acc, { lines: [{ denomination: 200, count: 5 }] }, [204]);
    await api('POST', `${R}/${r}/submit`, acc, { reason: null }, [204]);
    await api('POST', `${R}/${r}/approve`, fm, undefined, [200, 204]);
    ctx.slot = freeSlot();
    log(`fin14 0: departments ${ctx.deps.length}; funds A ${ctx.A.id} B ${ctx.B.id} C ${ctx.C.id} (reconciled ${today()}) D ${ctx.D.id}; slot ${ctx.slot.year}-${ctx.slot.month}`);
  });

  await s.proof(1, 'The draft: one line per active HR department, headcount from HR (a real department = psql active count), tagged lines 0', async () => {
    ctx.sheet = (await api('POST', P, fm, { year: ctx.slot.year, month: ctx.slot.month })).id;
    const d = await api('GET', `${P}/${ctx.sheet}`, fm);
    const active = Number(sql1(`select count(*) from hr.departments where "IsActive"`));
    log(`fin14 1: ${d.number} ${d.status}; lines ${d.lines.length}, active HR departments ${active}`);
    eq(d.lines.length, active, 'one line per active department');
    const real = d.lines.find((l) => !ctx.deps.includes(l.departmentId) && l.headcount > 0) ?? d.lines.find((l) => !ctx.deps.includes(l.departmentId));
    if (real) {
      const hc = Number(sql1(`select count(*) from hr."AspNetUsers" where "DepartmentId" = '${real.departmentId}' and "EmploymentStatus" = 1`));
      log(`fin14 1: «${real.departmentName}» headcount ${real.headcount} = psql active employees ${hc}`);
      eq(real.headcount, hc, 'headcount from HR');
    }
    ok(d.lines.filter((l) => ctx.deps.includes(l.departmentId)).every((l) => l.headcount === 0 && l.gross === 0), 'tagged lines start at 0');
    await expectError('POST', P, fm, { year: ctx.slot.year, month: ctx.slot.month }, 409, 'Payroll.MonthAlreadyPosted');
  });

  await s.proof(2, 'A1: accounts for only one of the two funds → 409 Payroll.AccountFundMismatch with both funds listed', async () => {
    await api('PUT', `${P}/${ctx.sheet}/lines`, fm, { lines: linesFor({ A: ctx.A, B: ctx.B }) }, [204]);
    const e = await expectError('POST', `${P}/${ctx.sheet}/post`, fm, { accounts: [{ fundId: ctx.A.id, accountId: ctx.A.account }] }, 409, 'Payroll.AccountFundMismatch');
    log(`fin14 2: funds listed ${JSON.stringify(e.funds)}`);
    ok(e.funds.some((x) => x.fundId === ctx.A.id) && e.funds.some((x) => x.fundId === ctx.B.id), 'both funds listed');
    await expectError('POST', `${P}/${ctx.sheet}/post`, fm, { accounts: [{ fundId: ctx.A.id, accountId: ctx.B.account }, { fundId: ctx.B.id, accountId: ctx.A.account }] }, 409, 'Payroll.AccountFundMismatch');
  });

  await s.proof(3, 'R3: a line on a fund reconciled today → 409 Finance.PeriodReconciled naming it; on a fund that can\'t pay → 409 Finance.InsufficientBalance naming it; nothing created', async () => {
    const before = Number(sql1(`select count(*) from fin."FinancialTransactions" where "PayrollPostingId" = '${ctx.sheet}'`));
    await api('PUT', `${P}/${ctx.sheet}/lines`, fm, { lines: linesFor({ A: ctx.C, B: ctx.B }) }, [204]);
    const e1 = await expectError('POST', `${P}/${ctx.sheet}/post`, fm, { accounts: [{ fundId: ctx.C.id, accountId: ctx.C.account }, { fundId: ctx.B.id, accountId: ctx.B.account }] }, 409, 'Finance.PeriodReconciled');
    log(`fin14 3: PeriodReconciled names ${e1.fundNameAr}`);
    eq(e1.fundId, ctx.C.id, 'names fund C');
    await api('PUT', `${P}/${ctx.sheet}/lines`, fm, { lines: linesFor({ A: ctx.A, B: ctx.D }) }, [204]);
    const e2 = await expectError('POST', `${P}/${ctx.sheet}/post`, fm, { accounts: [{ fundId: ctx.A.id, accountId: ctx.A.account }, { fundId: ctx.D.id, accountId: ctx.D.account }] }, 409, 'Finance.InsufficientBalance');
    log(`fin14 3: InsufficientBalance names ${e2.fundNameAr}`);
    eq(e2.fundId, ctx.D.id, 'names fund D');
    const after = Number(sql1(`select count(*) from fin."FinancialTransactions" where "PayrollPostingId" = '${ctx.sheet}'`))
      + Number(sql1(`select count(*) from fin."SimpleEntries" where "PayrollPostingId" = '${ctx.sheet}'`));
    eq(after, before, 'no document or entry left behind (the whole post rolled back)');
    eq(sql1(`select "Status" from fin."PayrollPostings" where "Id" = '${ctx.sheet}'`), '1', 'still Draft');
  });

  await s.proof(4, 'Post the prototype sheet: net 8,740 → Pending expenses A 6,080 + B 2,660 dated today; owed entries (auto-approved) insurance 1,050 + tax 210', async () => {
    await api('PUT', `${P}/${ctx.sheet}/lines`, fm, { lines: linesFor({ A: ctx.A, B: ctx.B }) }, [204]);
    const r = await api('POST', `${P}/${ctx.sheet}/post`, fm, { accounts: [{ fundId: ctx.A.id, accountId: ctx.A.account }, { fundId: ctx.B.id, accountId: ctx.B.account }] });
    log(`fin14 4: payments ${JSON.stringify(r.payments.map((p) => [p.number, p.fundNameAr, p.amount]))}`);
    log(`fin14 4: owed ${JSON.stringify(r.owed.map((o) => [o.number, o.fundNameAr, o.partyText, o.amount]))}`);
    const d = await api('GET', `${P}/${ctx.sheet}`, fm);
    eq(d.net, 8740, 'net 8,740');
    eq(d.status, 'Posted', 'Posted');
    eq(r.payments.find((p) => p.fundId === ctx.A.id).amount, 6080, 'A 6,080');
    eq(r.payments.find((p) => p.fundId === ctx.B.id).amount, 2660, 'B 2,660');
    const ins = r.owed.filter((o) => o.partyText === 'التأمينات الاجتماعية').reduce((t, o) => t + o.amount, 0);
    const tax = r.owed.filter((o) => o.partyText === 'مصلحة الضرائب').reduce((t, o) => t + o.amount, 0);
    eq(ins, 1050, 'insurance 1,050');
    eq(tax, 210, 'tax 210');
    const docs = sql(`select "Number" || ' ' || "Status" || ' ' || "Date" || ' ' || "Amount" from fin."FinancialTransactions" where "PayrollPostingId" = '${ctx.sheet}' order by "Number"`);
    const entries = sql(`select "Number" || ' ' || "Status" || ' ' || "Date" || ' ' || "Amount" || ' open ' || "OpenAmount" || ' system ' || "IsSystemGenerated" from fin."SimpleEntries" where "PayrollPostingId" = '${ctx.sheet}' order by "Number"`);
    log(`fin14 4: psql documents\n${docs}\n  psql entries\n${entries}`);
    ok(docs.split('\n').every((l) => l.includes(' 2 ') && l.includes(today())), 'PendingApproval (2), dated the posting day');
    ok(entries.split('\n').every((l) => l.includes(' 3 ') && l.includes('system t')), 'entries Approved (3), system');
    const open = await api('GET', `/api/finance/entries/open?side=weOwe&fundId=${ctx.A.id}`, fm);
    eq(open.reduce((t, o) => t + o.openAmount, 0), 920, 'fund A owes 710 + 210');
    ctx.payA = r.payments.find((p) => p.fundId === ctx.A.id).transactionId;
    ctx.payB = r.payments.find((p) => p.fundId === ctx.B.id).transactionId;
  });

  await s.proof(5, 'A second sheet for the same month → 409 Payroll.MonthAlreadyPosted', async () => {
    await expectError('POST', P, fm, { year: ctx.slot.year, month: ctx.slot.month }, 409, 'Payroll.MonthAlreadyPosted');
  });

  await s.proof(6, 'R2: reverse after approving A\'s payment → 409 Payroll.HasApprovedPayments; after that payment\'s reversal is approved → 204, B cancelled, owed entries Reversed, nothing open', async () => {
    await approve(admin, ctx.payA);
    await expectError('POST', `${P}/${ctx.sheet}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Payroll.HasApprovedPayments');
    const rev = await reverse(fm, ctx.payA);
    await approve(admin, rev);
    await api('POST', `${P}/${ctx.sheet}/reverse`, fm, { reason: 'KPROOF تصحيح المسير' }, [204]);
    const states = sql(`select "Number" || ' ' || "Status" from fin."FinancialTransactions" where "PayrollPostingId" = '${ctx.sheet}' order by "Number"`);
    const entries = sql(`select "Number" || ' ' || "Status" from fin."SimpleEntries" where "PayrollPostingId" = '${ctx.sheet}' order by "Number"`);
    log(`fin14 6: documents\n${states}\n  entries\n${entries}`);
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${ctx.payB}'`), '5', 'B cancelled');
    ok(entries.split('\n').every((l) => l.endsWith(' 6')), 'owed entries Reversed (6)');
    eq((await api('GET', `/api/finance/entries/open?side=weOwe&fundId=${ctx.A.id}`, fm)).length, 0, 'nothing open in A');
    eq(sql1(`select "Status" from fin."PayrollPostings" where "Id" = '${ctx.sheet}'`), '3', 'posting Reversed');
  });

  await s.proof(7, 'The month is free again: re-post; an owed entry with a settlement → reverse 409 Entry.HasSettlements; reverse the settlement, then the sheet reverses', async () => {
    ctx.sheet2 = (await api('POST', P, fm, { year: ctx.slot.year, month: ctx.slot.month })).id;
    await api('PUT', `${P}/${ctx.sheet2}/lines`, fm, { lines: linesFor({ A: ctx.A, B: ctx.B }) }, [204]);
    const r = await api('POST', `${P}/${ctx.sheet2}/post`, fm, { accounts: [{ fundId: ctx.A.id, accountId: ctx.A.account }, { fundId: ctx.B.id, accountId: ctx.B.account }] });
    const tax = r.owed.find((o) => o.partyText === 'مصلحة الضرائب');
    const pay = (await api('POST', '/api/finance/expenses', acc, {
      date: today(), amount: 100, accountId: ctx.A.account, categoryId: '00000000-0000-0000-0000-000000000000', paymentMethod: null, payeeSupplierId: null,
      payeeBeneficiaryId: null, payeeText: null, reference: null, notes: 'KPROOF', kitchenId: null, seasonId: null, productionOrderId: null, settlesEntryId: tax.entryId,
    }, [201])).id;
    await submit(acc, pay);
    await approve(admin, pay);
    await expectError('POST', `${P}/${ctx.sheet2}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Entry.HasSettlements');
    const rev = await reverse(fm, pay);
    await approve(admin, rev);
    await api('POST', `${P}/${ctx.sheet2}/reverse`, fm, { reason: 'KPROOF' }, [204]);
    eq(sql1(`select "Status" from fin."PayrollPostings" where "Id" = '${ctx.sheet2}'`), '3', 'reversed after the settlement was reversed');
  });

  await s.proof(8, 'No payroll this month: a Draft marked no-payroll is Posted with no lines and no documents; SR-8.5 no employee column on either payroll table', async () => {
    const slot = freeSlot([ctx.slot]);
    const id = (await api('POST', P, fm, { year: slot.year, month: slot.month })).id;
    await api('POST', `${P}/${id}/no-payroll`, fm, undefined, [204]);
    const row = sql1(`select "Status" || ' ' || "NoPayroll" || ' lines ' || (select count(*) from fin."PayrollPostingLines" where "PostingId" = '${id}') || ' docs ' || (select count(*) from fin."FinancialTransactions" where "PayrollPostingId" = '${id}') from fin."PayrollPostings" where "Id" = '${id}'`);
    log(`fin14 8: no-payroll ${slot.year}-${slot.month}: ${row}`);
    eq(row, '2 true lines 0 docs 0', 'Posted, NoPayroll, no lines, no documents');
    await api('POST', `${P}/${id}/reverse`, fm, { reason: 'KPROOF' }, [204]);
    const cols = sql(`select table_name || '.' || column_name from information_schema.columns where table_schema = 'fin' and table_name in ('PayrollPostings', 'PayrollPostingLines') and (column_name ilike '%employee%' or column_name ilike '%salary%' or column_name ilike '%name%') order by 1`);
    log(`fin14 8: columns matching employee/salary/name: ${cols.replace(/\n/g, ', ') || '(none)'}`);
    eq(cols, 'PayrollPostingLines.DepartmentName', 'only the department name snapshot');
    await expectError('POST', P, acc, { year: slot.year, month: slot.month }, 403, '');
  });

  await s.proof(9, 'Cleanup: the tagged departments are deactivated (later drafts never carry them); balance and loan checks 0 rows', async () => {
    for (const id of ctx.deps) await api('PUT', `/api/departments/${id}/active`, admin, { isActive: false }, [204]);
    assertLoanConsistent('fin14 9');
  });

  return s.results;
}
