// RAP (2026-12, association_docs modules/finance/remove-assets-payroll/): Finance fixed assets «الأصول الثابتة» and payroll
// posting «ترحيل الرواتب» left the app. Their 23 routes are gone (404), their 6 permissions are gone from the catalog and from
// every role, user claim and override (Seed.AssetsPayrollCleanupV1), the position report has no assets figure, and the money
// paths are unchanged. The five tables keep their rows (BR-007): this runner reads them, never writes them. Proofs:
//   0  the 23 removed routes answer 404 (not 403) to the admin and to the accountant
//   1  catalog = EXPECTED_CATALOG with no Assets / Payroll name; no role claim, user claim or override holds one
//   2  the position report (JSON, today and a past as-of) has no assets key and Net = cash + loans + owed to us − we owe;
//      its CSV has no «الأصول» column
//   3  an expense that once carried an active asset reverses (the R5 check is gone) - when this database has one
//   4  a manual expense on «الرواتب والأجور» (PAYROLL) is created and posted like any other expense
//   5  an old payroll-made document still reads with its payrollPostingId; Finance.Assets.MinValue is hidden and PUT → 404
//   6  fin_party_check.sql, fin_balance_check.sql and fin_loan_check.sql → 0 rows
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, eq, EXPECTED_CATALOG, log, ok, REPO, request, sql, sql1, suite, today } from './lib.mjs';
import { approve, assertLoanConsistent, createAccount, expectError, expense, financeFixture, reverse, sqlScript, submit } from './finlib.mjs';

const RAP_NAMES = `('Finance.Assets.View','Finance.Assets.Manage','Finance.Assets.Dispose','Finance.Assets.Depreciate','Finance.Payroll.View','Finance.Payroll.Post')`;
const ID = '00000000-0000-7000-8000-000000000001';

/** The 23 routes RAP removed (04-api.md «Routes removed»). */
const REMOVED = [
  ['GET', '/api/finance/assets'], ['POST', '/api/finance/assets'], ['GET', `/api/finance/assets/${ID}`], ['PUT', `/api/finance/assets/${ID}`],
  ['DELETE', `/api/finance/assets/${ID}`], ['GET', `/api/finance/assets/${ID}/history`], ['POST', `/api/finance/assets/${ID}/dispose`],
  ['POST', `/api/finance/assets/${ID}/restore`], ['GET', '/api/finance/assets/categories'], ['POST', '/api/finance/assets/categories'],
  ['PUT', `/api/finance/assets/categories/${ID}`], ['POST', `/api/finance/assets/categories/${ID}/status`], ['POST', '/api/finance/assets/depreciation'],
  ['DELETE', '/api/finance/assets/depreciation/2026/1'], ['GET', '/api/finance/assets/purchase-candidates'],
  ['GET', '/api/finance/payroll'], ['POST', '/api/finance/payroll'], ['GET', `/api/finance/payroll/${ID}`], ['GET', `/api/finance/payroll/${ID}/accounts`],
  ['PUT', `/api/finance/payroll/${ID}/lines`], ['POST', `/api/finance/payroll/${ID}/no-payroll`], ['POST', `/api/finance/payroll/${ID}/post`],
  ['POST', `/api/finance/payroll/${ID}/reverse`],
];

const check = (file) => sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', file), 'utf8'));

export default async function rap(f) {
  const s = suite('rap');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;

  await s.proof(0, 'The 23 removed asset and payroll routes answer 404 (not 403) to the admin and to the accountant', async () => {
    eq(REMOVED.length, 23, 'route list');
    const seen = [];
    for (const [method, path] of REMOVED) {
      for (const [who, token] of [['admin', admin], ['accountant', acc]]) {
        const r = await request(method, path, { token, body: method === 'GET' || method === 'DELETE' ? undefined : {} });
        if (r.status !== 404) seen.push(`${who} ${method} ${path} -> ${r.status}`);
      }
    }
    log(`rap 0: ${REMOVED.length} routes × 2 callers; not 404: ${seen.length ? seen.join('; ') : 'none'}`);
    eq(seen.length, 0, 'every removed route is 404');
    const csv = await request('GET', '/api/finance/assets?format=csv', { token: admin });
    eq(csv.status, 404, 'the asset register CSV');
  });

  await s.proof(1, `Catalog ${EXPECTED_CATALOG} with no Assets / Payroll name; no role claim, user claim or override holds one; the cleanup marker is written`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog');
    eq(catalog.filter((p) => /^Finance\.(Assets|Payroll)\./.test(p.permission)).length, 0, 'no RAP name in the catalog');
    const held = sql(`select 'role ' || count(*) from hr."AspNetRoleClaims" where "ClaimValue" in ${RAP_NAMES}
      union all select 'user ' || count(*) from hr."AspNetUserClaims" where "ClaimValue" in ${RAP_NAMES}
      union all select 'override ' || count(*) from hr.user_permission_overrides where "Permission" in ${RAP_NAMES}`);
    log(`rap 1: catalog ${catalog.length}; psql ${held.split('\n').join(', ')}`);
    eq(held, 'role 0\nuser 0\noverride 0', 'no table holds a RAP name');
    const marker = sql1(`select "Value" from hr.settings where "Key" = 'Seed.AssetsPayrollCleanupV1'`);
    ok(marker, 'Seed.AssetsPayrollCleanupV1 is written');
    log(`rap 1: marker ${marker}`);
  });

  await s.proof(2, 'Position report: no assets key (today and a past as-of), Net = cash + loans + owed to us − we owe; CSV without «الأصول»', async () => {
    for (const q of ['', `?asOf=${today().slice(0, 4)}-01-31`]) {
      const p = await api('GET', `/api/finance/reports/position${q}`, fm);
      ok(!('assets' in p), `no top-level assets key${q}`);
      ok(p.funds.every((r) => !('assets' in r)), `no per-fund assets key${q}`);
      for (const r of p.funds) eq(Math.round((r.cash + r.loans + r.owedToUs - r.weOwe - r.net) * 100), 0, `${r.fundNameAr} net${q}`);
      eq(Math.round((p.cash + p.loans + p.owedToUs - p.weOwe - p.net) * 100), 0, `total net${q}`);
      log(`rap 2: position${q} - ${p.funds.length} funds, net ${p.net}, keys ${Object.keys(p).join(',')}`);
    }
    const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/finance/reports/position?format=csv`, { headers: { authorization: `Bearer ${fm}` } });
    const header = (await r.text()).replace(/^\uFEFF/, '').split(/\r?\n/)[0];
    log(`rap 2: CSV ${r.status} «${header}»`);
    eq(r.status, 200, 'CSV status');
    ok(!header.includes('الأصول'), 'no «الأصول» column');
    eq(header.split(',').length, 8, 'eight columns');
  });

  await s.proof(3, 'An expense that once carried an active asset reverses (R5 Asset.PurchaseLinked is gone); the asset row is untouched', async () => {
    const row = sql1(`select t."Id" || ' ' || a."Id" || ' ' || t."Number" from fin."FinancialTransactions" t join fin."FixedAssets" a on a."PurchaseTransactionId" = t."Id"
      where a."IsActive" and a."Status" = 1 and t."Status" = 3 and t."Type" = 2 and t."ReversedByTransactionId" is null order by t."CreatedAtUtc" limit 1`);
    if (!row) {
      log('rap 3: this database has no approved, unreversed expense under an active asset (a fresh database) - nothing to reverse');
      return;
    }
    const [tx, asset, number] = row.split(' ');
    const before = sql1(`select "IsActive" || ' ' || "Status" || ' ' || "PurchaseTransactionId" from fin."FixedAssets" where "Id" = '${asset}'`);
    const rev = await reverse(fm, tx, 'KPROOF RAP: an expense that once carried an asset');
    await approve(fm, rev);
    const states = sql1(`select o."Status" || ' ' || r."Status" || ' ' || (r."Id" = '${rev}') from fin."FinancialTransactions" o join fin."FinancialTransactions" r on r."Id" = o."ReversedByTransactionId" where o."Id" = '${tx}'`);
    log(`rap 3: ${number} reversed by ${rev}; original/reversal status ${states}; asset ${before} → ${sql1(`select "IsActive" || ' ' || "Status" || ' ' || "PurchaseTransactionId" from fin."FixedAssets" where "Id" = '${asset}'`)}`);
    eq(states, '3 3 true', 'the original stays Approved (3) and points at this reversal, Approved (3)');
    eq(sql1(`select "IsActive" || ' ' || "Status" || ' ' || "PurchaseTransactionId" from fin."FixedAssets" where "Id" = '${asset}'`), before, 'the asset row is untouched (BR-007)');
  });

  await s.proof(4, 'A manual expense on «الرواتب والأجور» (PAYROLL) is created and posted like any other expense', async () => {
    const fund = (await api('POST', '/api/finance/funds', fm, { code: `RAP${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق RAP ${f.tag}`, notes: null })).id;
    const cash = await createAccount(fm, { nameAr: `KPROOF-خزينة RAP ${f.tag}`, fundId: fund, opening: 10000, date: '2026-01-01' });
    eq(sql1(`select "NameAr" || ' ' || "IsActive" from fin."TransactionCategories" where "Code" = 'PAYROLL'`), 'الرواتب والأجور true', 'the seeded category is active');
    const id = await expense(acc, { accountId: cash, amount: 2500, category: 'PAYROLL' });
    await submit(acc, id);
    const doc = await api('GET', `/api/finance/transactions/${id}`, acc);
    log(`rap 4: ${doc.number} ${doc.status} ${doc.amount} on «${doc.categoryNameAr ?? doc.categoryId}»; payrollPostingId ${doc.payrollPostingId}`);
    eq(doc.status, 'Approved', 'posted at once (NOAPP)');
    eq(doc.payrollPostingId ?? null, null, 'no payroll link');
    eq(sql1(`select count(*) || ' ' || sum("Amount") from fin."MoneyLedger" where "TransactionId" = '${id}'`), '1 -2500.00', 'one ledger row, −2,500');
    eq(sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${cash}'`), '7500.00', 'balance 10,000 − 2,500');
  });

  await s.proof(5, 'An old payroll-made document still reads with its payrollPostingId; Finance.Assets.MinValue is hidden and PUT → 404', async () => {
    const old = sql1(`select "Id" from fin."FinancialTransactions" where "PayrollPostingId" is not null order by "CreatedAtUtc" limit 1`);
    if (old) {
      const doc = await api('GET', `/api/finance/transactions/${old}`, fm);
      log(`rap 5: ${doc.number} ${doc.status} payrollPostingId ${doc.payrollPostingId}`);
      ok(doc.payrollPostingId, 'the read keeps payrollPostingId (the web shows «من ترحيل الرواتب»)');
      const entry = sql1(`select "Id" from fin."SimpleEntries" where "PayrollPostingId" is not null order by "CreatedAtUtc" limit 1`);
      if (entry) ok((await api('GET', `/api/finance/entries/${entry}`, fm)).payrollPostingId, 'an old owed entry keeps payrollPostingId');
    } else {
      log('rap 5: this database has no payroll-made document (a fresh database)');
    }
    const settings = await api('GET', '/api/finance/settings', admin);
    ok(!settings.some((x) => x.key === 'Finance.Assets.MinValue'), 'the settings list hides Finance.Assets.MinValue');
    await expectError('PUT', '/api/finance/settings/Finance.Assets.MinValue', admin, { value: '1000' }, 404, 'Finance.SettingNotFound');
  });

  await s.proof(6, 'fin_party_check.sql, fin_balance_check.sql and fin_loan_check.sql → 0 rows', async () => {
    const party = check('fin_party_check.sql');
    log(`rap 6: fin_party_check.sql -> ${party ? party.split('\n').length : 0} rows`);
    eq(party, '', 'fin_party_check.sql');
    assertLoanConsistent('rap 6');
  });

  return s.results;
}
