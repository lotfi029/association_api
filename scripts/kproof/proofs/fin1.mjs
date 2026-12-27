// FINANCE F1 (docs/FINANCE-EXEC-PLAN.md §6): the fin schema, the permissions and the roles. Every proof tries what the rule
// forbids and reads the database back: the catalog and role counts, 30 tables and 12 sequences (Finance rev. 2), the insert-only ledger and
// status trail (UPDATE / DELETE / TRUNCATE each raise), the no-overdraft CHECK, zero cross-schema foreign keys, the
// idempotent seed (Arabic round-trip, L1) and the finance users' logins (L2). Nothing here writes a lasting row: the
// immutability proofs run inside a transaction that is rolled back.
import { api, eq, EXPECTED_CATALOG, EXPECTED_ROLE_CLAIMS, log, ok, sql, sql1, suite } from './lib.mjs';
import { financeFixture, sqlScript } from './finlib.mjs';

const { KitchenManager, InventoryManager, Cook, Storekeeper, HR, Manager, Employee } = EXPECTED_ROLE_CLAIMS;
const OTHER_ROLES = { KitchenManager, InventoryManager, Cook, Storekeeper, HR, Manager, Employee };

export default async function fin1(f) {
  const s = suite('fin1');
  const admin = f.tokens.admin;

  // RAP (2026-12): rewritten from the lib.mjs counts (catalog 165, Finance 27 after RAP -6) and un-retired. Every non-View
  // action is implied by its own View, except PTY's PartyAccounts.Move (implied by Transactions.View).
  await s.proof(1, `Catalog ${EXPECTED_CATALOG}: 29 Finance permissions (RAP: no Assets / Payroll), every non-View implied by its View (PTY: Move by Transactions.View), 5 dangerous`, async () => {
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog'); // KX: + Kitchen.Extras.*; BS: lib.mjs EXPECTED_CATALOG
    const fin = catalog.filter((p) => p.module === 'Finance');
    eq(fin.length, 29, 'Finance permissions'); // RR: + Settings.Manage; docs#213: + Funds.AllowNegative
    eq(fin.filter((p) => /^Finance\.(Assets|Payroll)\./.test(p.permission)).length, 0, 'no Assets / Payroll permission (RAP)');
    for (const p of fin) {
      const view = p.permission === 'Finance.PartyAccounts.Move' ? 'Finance.Transactions.View' : `Finance.${p.entity}.View`;
      if (p.action === 'View' || p.permission === 'Finance.Settings.Manage') eq(p.impliedBy, null, `${p.permission} impliedBy`);
      else eq(p.impliedBy, view, `${p.permission} impliedBy`);
    }
    eq(fin.filter((p) => p.isDangerous).map((p) => p.permission).sort().join(','),
      'Finance.Entries.Free,Finance.Funds.AllFunds,Finance.Funds.AllowNegative,Finance.Loans.WriteOff,Finance.PartyAccounts.Move', 'dangerous');
    log(`fin1 1: catalog ${catalog.length}, Finance ${fin.length}`);
  });

  // RAP (2026-12): every count from lib.mjs EXPECTED_ROLE_CLAIMS (FinanceManager 32, Accountant 22) and un-retired.
  await s.proof(2, `Role claims = lib.mjs: Admin ${EXPECTED_ROLE_CLAIMS.Admin}, FinanceManager ${EXPECTED_ROLE_CLAIMS.FinanceManager}, Accountant ${EXPECTED_ROLE_CLAIMS.Accountant}, LoansOfficer ${EXPECTED_ROLE_CLAIMS.LoansOfficer}; no role holds an Assets / Payroll name`, async () => {
    const roles = Object.fromEntries(sql(`select r."Name", count(c."Id") from hr."AspNetRoles" r left join hr."AspNetRoleClaims" c on c."RoleId" = r."Id" group by 1`)
      .split('\n').map((l) => l.split(' | ')));
    log(`fin1 2: ${JSON.stringify(roles)}`);
    for (const [role, n] of Object.entries({ Admin: EXPECTED_ROLE_CLAIMS.Admin, FinanceManager: EXPECTED_ROLE_CLAIMS.FinanceManager, Accountant: EXPECTED_ROLE_CLAIMS.Accountant, LoansOfficer: EXPECTED_ROLE_CLAIMS.LoansOfficer, ...OTHER_ROLES })) eq(Number(roles[role] ?? 0), n, `${role} claims`);
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" where "ClaimValue" like 'Finance.Assets.%' or "ClaimValue" like 'Finance.Payroll.%'`), '0', 'no role claim names an Assets / Payroll permission (RAP)');
    const accountant = sql(`select c."ClaimValue" from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id" = c."RoleId" where r."Name" = 'Accountant' order by 1`).split('\n');
    for (const forbidden of ['Finance.Transactions.Approve', 'Finance.Reconciliation.Approve', 'Finance.Accounts.Manage', 'Finance.Funds.Manage', 'Finance.Funds.AssignAccess', 'Finance.Categories.Manage']) {
      ok(!accountant.includes(forbidden), `Accountant must not hold ${forbidden}`);
    }
    ok(accountant.includes('Finance.Funds.AllFunds'), 'Accountant holds AllFunds');
    eq(sql1(`select count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id" = c."RoleId" where c."ClaimValue" like 'Finance.%' and r."Name" not in ('Admin', 'FinanceManager', 'Accountant', 'LoansOfficer', 'Auditor')`), '0', 'no Finance claim on another role');
    eq(sql1(`select count(*) from hr.settings where "Key" in ('Seed.FinanceRolesV1', 'Seed.FinanceRolesV2')`), '2', 'markers');
    const officer = sql(`select c."ClaimValue" from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id" = c."RoleId" where r."Name" = 'LoansOfficer' order by 1`).split('\n');
    eq(officer.join(','), 'Finance.Loans.Collect,Finance.Loans.Manage,Finance.Loans.View', 'LoansOfficer claims');
  });

  await s.proof(3, 'Schema: 34 fin tables (association_docs#140: + LoanWriteOffs, LoanWriteOffReversals), 13 document sequences (rev. 2: +15 tables, ln/stl/fa/prl)', async () => {
    eq(sql1(`select count(*) from pg_tables where schemaname = 'fin'`), '34', 'fin tables');
    const seqs = sql(`select sequence_name from information_schema.sequences where sequence_schema = 'fin' order by 1`);
    eq(seqs.split('\n').join(','), 'adj_number_seq,exp_number_seq,fa_number_seq,fac_number_seq,ftr_number_seq,inc_number_seq,ln_number_seq,prl_number_seq,rec_number_seq,rev_number_seq,spn_number_seq,stl_number_seq,trf_number_seq', 'sequences');
  });

  await s.proof(4, 'Insert-only ledger and status trail: UPDATE, DELETE and TRUNCATE each raise; Balance -1 fails the CHECK (all rolled back)', async () => {
    // One transaction: a scratch account + an Opening ledger row + an income + its history row, then every forbidden
    // statement in its own sub-block (a savepoint), each error captured; the whole transaction is rolled back.
    const out = sqlScript(`
BEGIN;
CREATE TEMP TABLE proof_result(op text, outcome text) ON COMMIT DROP;
DO $proof$
DECLARE acc uuid := gen_random_uuid(); led uuid := gen_random_uuid(); tx uuid := gen_random_uuid(); hist uuid := gen_random_uuid();
        fund uuid; cat uuid;
BEGIN
  SELECT "Id" INTO fund FROM fin."Funds" WHERE "Kind" = 1;
  SELECT "Id" INTO cat FROM fin."TransactionCategories" WHERE "Code" = 'DONATIONS';
  INSERT INTO fin."FinancialAccounts"("Id","Number","NameAr","Type","FundId","OpeningBalance","OpeningDate","Balance","IsActive","CreatedAtUtc")
    VALUES (acc, 'KPROOF-F1', 'KPROOF', 1, fund, 5, current_date, 5, true, now());
  INSERT INTO fin."MoneyLedger"("Id","AccountId","FundId","TransactionId","Amount","EntryType","Date","PostedAtUtc","PostedBy")
    VALUES (led, acc, fund, NULL, 5, 1, current_date, now(), gen_random_uuid());
  INSERT INTO fin."FinancialTransactions"("Id","Number","Type","Date","Amount","AccountId","FundId","FundKind","IsInterFund","CategoryId","Status","IsSystemGenerated","NeedsReview","IsActive","CreatedAtUtc")
    VALUES (tx, 'KPROOF-F1', 1, current_date, 1, acc, fund, 1, false, cat, 1, false, false, true, now());
  INSERT INTO fin."TransactionStatusHistory"("Id","TransactionId","FromStatus","ToStatus","AtUtc") VALUES (hist, tx, NULL, 1, now());
  BEGIN UPDATE fin."MoneyLedger" SET "Amount" = 6 WHERE "Id" = led; INSERT INTO proof_result VALUES ('ledger UPDATE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('ledger UPDATE', SQLERRM); END;
  BEGIN DELETE FROM fin."MoneyLedger" WHERE "Id" = led; INSERT INTO proof_result VALUES ('ledger DELETE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('ledger DELETE', SQLERRM); END;
  BEGIN TRUNCATE fin."MoneyLedger" CASCADE; INSERT INTO proof_result VALUES ('ledger TRUNCATE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('ledger TRUNCATE', SQLERRM); END;
  BEGIN UPDATE fin."TransactionStatusHistory" SET "Reason" = 'x' WHERE "Id" = hist; INSERT INTO proof_result VALUES ('history UPDATE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('history UPDATE', SQLERRM); END;
  BEGIN DELETE FROM fin."TransactionStatusHistory" WHERE "Id" = hist; INSERT INTO proof_result VALUES ('history DELETE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('history DELETE', SQLERRM); END;
  BEGIN TRUNCATE fin."TransactionStatusHistory"; INSERT INTO proof_result VALUES ('history TRUNCATE', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('history TRUNCATE', SQLERRM); END;
  BEGIN UPDATE fin."FinancialAccounts" SET "Balance" = -1 WHERE "Id" = acc; INSERT INTO proof_result VALUES ('Balance = -1', 'NO ERROR');
  EXCEPTION WHEN others THEN INSERT INTO proof_result VALUES ('Balance = -1', SQLERRM); END;
END $proof$;
SELECT op || ' => ' || outcome FROM proof_result;
ROLLBACK;
`);
    log(`fin1 4:\n${out}`);
    const lines = Object.fromEntries(out.split('\n').map((l) => l.split(' => ')));
    for (const op of ['ledger UPDATE', 'ledger DELETE', 'ledger TRUNCATE']) ok(/fin\.MoneyLedger is insert-only/.test(lines[op] ?? ''), `${op} raised the insert-only error`);
    for (const op of ['history UPDATE', 'history DELETE', 'history TRUNCATE']) ok(/fin\.TransactionStatusHistory is insert-only/.test(lines[op] ?? ''), `${op} raised the insert-only error`);
    ok(/CK_FinancialAccounts_Balance/.test(lines['Balance = -1'] ?? ''), 'Balance = -1 violated CK_FinancialAccounts_Balance');
    eq(sql1(`select count(*) from fin."FinancialAccounts" where "Number" = 'KPROOF-F1'`), '0', 'rolled back');
  });

  await s.proof(5, 'Zero foreign keys cross into or out of the fin schema (C8)', async () => {
    const rows = sql(`select c.conname from pg_constraint c
      join pg_class t1 on t1.oid = c.conrelid join pg_namespace n1 on n1.oid = t1.relnamespace
      join pg_class t2 on t2.oid = c.confrelid join pg_namespace n2 on n2.oid = t2.relnamespace
      where c.contype = 'f' and n1.nspname <> n2.nspname and 'fin' in (n1.nspname, n2.nspname)`);
    eq(rows, '', 'cross-schema foreign keys');
    log(`fin1 5: fin foreign keys (all inside fin): ${sql1(`select count(*) from pg_constraint c join pg_class t on t.oid = c.conrelid join pg_namespace n on n.oid = t.relnamespace where c.contype = 'f' and n.nspname = 'fin'`)}`);
  });

  await s.proof(6, 'Seed: three system funds (rev. 2 loan fund; Arabic round-trip), 15 system + 2 starter categories (RAP: no asset categories), settings', async () => {
    eq(sql(`select "Code" || ' ' || "NameAr" || ' ' || "IsSystem" from fin."Funds" where "IsSystem" order by "Kind"`),
      'GEN صندوق الخير العام true\nKIT صندوق المطبخ true\nLOAN صندوق القرض الحسن true', 'system funds');
    eq(sql1(`select count(*) from fin."TransactionCategories" where "IsSystem"`), '15', 'system categories');
    eq(sql1(`select string_agg("Code" || ':' || "Kind", ',' order by "Code") from fin."TransactionCategories" where "IsSystem"`),
      'ASSET-PURCH:3,ASSET-SALE:0,KITCHEN-PURCH:0,LOAN-DONATIONS:0,LOAN-PAYOUT:1,LOAN-REPAY:2,PAYROLL:4,PAYROLL-INS:4,RECON-IN:0,RECON-OUT:0,SETTLE-COLLECT:5,SETTLE-PAY:5,SPONSOR:0,STORE-PURCH:0,WRITE-OFF:0',
      'system category codes and kinds');
    eq(sql1(`select "NameAr" from fin."TransactionCategories" where "Code" = 'PAYROLL'`), 'الرواتب والأجور', 'payroll category (Arabic round-trip)');
    // RAP (2026-12): asset categories are no longer seeded (fixed assets removed); old rows stay.
    const settings = Object.fromEntries(sql(`select "Key", "Value" from fin."Settings"`).split('\n').map((l) => l.split(' | ')));
    eq(Object.keys(settings).length, 9, 'settings (BS-A5: the overpayment policy row is gone)');
    eq(settings['Finance.Loans.LateGraceDays'], '5', 'loan grace');
    eq(settings['Finance.Loans.DaysToExecution'], '0', 'days to execution');
    // RAP (2026-12): Finance.Assets.MinValue is no longer seeded (an old row stays, unused).
    eq(settings['Finance.Entries.OpeningBalancesUntil'], '(none)', 'opening balances until');
    eq(settings['Finance.RequireDifferentApprover'], 'false', 'O3 default');
    eq(settings['Finance.SponsorshipGraceDays'], '0', 'grace (BS-A9 D1a: 0 - late from the first day)');
    eq(settings['Finance.SponsorshipOverpaymentPolicy'], undefined, 'BS-A5: the overpayment policy setting is gone');
  });

  await s.proof(7, 'The finance users exist with their roles and log in (L2)', async () => {
    const fin = await financeFixture(f);
    for (const [name, token] of Object.entries(fin.tokens)) ok(typeof token === 'string' && token.length > 20, `${name} token`);
    const roles = (id) => sql(`select r."Name" from hr."AspNetUserRoles" ur join hr."AspNetRoles" r on r."Id" = ur."RoleId" where ur."UserId" = '${id}' order by 1`);
    eq(roles(fin.users.accountant.id), 'Accountant', 'accountant role');
    eq(roles(fin.users.financemanager.id), 'FinanceManager', 'financemanager role');
    eq(roles(fin.users.kitchenaccountant.id), 'Accountant', 'kitchenaccountant role');
    log(`fin1 7: ${Object.values(fin.users).map((u) => u.userName).join(', ')}`);
  });

  return s.results;
}
