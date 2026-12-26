// FINANCE (F1 onward): helpers shared by the fin*.mjs runners. Built on lib.mjs only - the same run mode, target guard,
// credentials-in-memory rule and fixture.
//
// The finance kproof users (users.json: kproof.accountant, kproof.financemanager, kproof.kitchenaccountant) are made HERE,
// idempotently and through the API, in both run modes (docs/FINANCE-EXEC-PLAN.md L2):
//   - found by e-mail (then national id) first; created only if missing; the role assigned only if not held;
//   - logged in through lib.mjs userToken, which gives a local user the AMS_SEED_ADMIN_PASSWORD user-secret (LOCAL) or
//     AMS_TEST_PASSWORD (CLOUD) - a temporary password set by the admin in memory first, never written or printed.
// seed-users.mjs / kproof-data.mjs are cloud-only by their own header (they would reset every kproof password on the dev
// database), so users.json lists the finance users for a cloud seed and this file creates them everywhere.
//
// N2: the kitchen-only accountant's deny override (Finance.Funds.AllFunds) and its FundAccess to the Kitchen fund are set
// BEFORE that user's first login in a run (financeFixture), and a proof that changes permissions or fund access logs in
// again - a permission change only reaches the JWT on the next login.

import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, DB, fail, log, MODE, REPO, request, sql1, today, userToken, waitFor, PG_CONTAINER } from './lib.mjs';

/** Calls the API and fails unless it answers `status` with the error code `code` (ProblemDetails `title`). Returns the body. */
export async function expectError(method, path, token, body, status, code) {
  const r = await request(method, path, { token, body });
  const title = r.data && typeof r.data === 'object' ? r.data.title : undefined;
  if (r.status !== status || (code && title !== code)) {
    fail(`${method} ${path} -> ${r.status} ${title ?? ''} ${r.data?.detail ?? ''} (expected ${status} ${code ?? ''})`);
  }
  log(`  ${method} ${path} -> ${r.status} ${title ?? ''} «${r.data?.detail ?? ''}»`);
  return r.data;
}

/** fin_balance_check.sql: every account's Balance = Σ its ledger rows, every ledger row's fund = its account's fund. */
export function balanceProblems() {
  return sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_balance_check.sql'), 'utf8'));
}

export function assertBalanced(label) {
  const problems = balanceProblems();
  if (problems) fail(`${label}: fin_balance_check.sql returned rows:\n${problems}`);
  log(`  ${label}: fin_balance_check.sql -> 0 rows`);
}

/** R7: fin_balance_check.sql AND fin_sponsorship_check.sql, both 0 rows. */
export function assertConsistent(label) {
  assertBalanced(label);
  const problems = sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_sponsorship_check.sql'), 'utf8'));
  if (problems) fail(`${label}: fin_sponsorship_check.sql returned rows:\n${problems}`);
  log(`  ${label}: fin_sponsorship_check.sql -> 0 rows`);
}

/** Rev. 2 (L3 onward): fin_balance_check.sql AND fin_loan_check.sql, both 0 rows. */
export function assertLoanConsistent(label) {
  assertBalanced(label);
  const problems = sqlScript(readFileSync(join(REPO, 'scripts', 'kproof', 'sql', 'fin_loan_check.sql'), 'utf8'));
  if (problems) fail(`${label}: fin_loan_check.sql returned rows:
${problems}`);
  log(`  ${label}: fin_loan_check.sql -> 0 rows`);
}

/** The id of a category by its immutable code (SPONSOR, DONATIONS, GENERAL-EXP, KITCHEN-PURCH, …). */
export const categoryId = (code) => sql1(`select "Id" from fin."TransactionCategories" where "Code" = '${code}'`);

/** Draft income / expense through the API; returns the id. FRD-A6: the counterparty and statement fields are optional; their
 * defaults keep the body every other runner sends (no supplier / family, «KPROOF» text and notes). */
export async function income(token, { accountId, amount, date = today(), category = 'DONATIONS', method = null, kitchenId = null, seasonId = null, expected = [201],
  sourceSupplierId = null, sourceText = 'KPROOF', notes = 'KPROOF' }) {
  const r = await api('POST', '/api/finance/incomes', token, {
    date, amount, accountId, categoryId: categoryId(category), paymentMethod: method, sourceSupplierId, sourceText,
    reference: null, notes, kitchenId, seasonId,
  }, expected);
  return r?.id;
}

export async function expense(token, { accountId, amount, date = today(), category = 'GENERAL-EXP', method = null, kitchenId = null, seasonId = null, expected = [201],
  payeeSupplierId = null, payeeFamilyId = null, payeeText = 'KPROOF', notes = 'KPROOF' }) {
  const r = await api('POST', '/api/finance/expenses', token, {
    date, amount, accountId, categoryId: categoryId(category), paymentMethod: method, payeeSupplierId, payeeFamilyId,
    payeeText, reference: null, notes, kitchenId, seasonId, productionOrderId: null,
  }, expected);
  return r?.id;
}

export const submit = (token, id, expected = [204]) => api('POST', `/api/finance/transactions/${id}/submit`, token, undefined, expected);
// NOAPP (2026-12-10): there is no approve route any more - `submit` posts. `approve` is kept for the older runners: a
// document already posted is returned as is; a Draft is submitted. A proof that expects approval to FAIL (self-approval,
// a different approver, a reject) tests a rule that no longer exists and is listed in lib.mjs RETIRED_PROOFS.
export async function approve(token, id, expected = [200]) {
  if (!expected.includes(200)) return api('POST', `/api/finance/transactions/${id}/approve`, token, undefined, expected);
  const doc = await api('GET', `/api/finance/transactions/${id}`, token);
  if (doc?.status === 'Draft') await api('POST', `/api/finance/transactions/${id}/submit`, token, undefined, [204]);
  return api('GET', `/api/finance/transactions/${id}`, token);
}
export const reverse = async (token, id, reason = 'KPROOF reversal', expected = [201]) =>
  (await api('POST', `/api/finance/transactions/${id}/reverse`, token, { reason }, expected))?.id;
export const txn = (token, id) => api('GET', `/api/finance/transactions/${id}`, token);
export const balanceOf = (accountId) => Number(sql1(`select "Balance" from fin."FinancialAccounts" where "Id" = '${accountId}'`));
export const ledgerRows = (transactionId) => Number(sql1(`select count(*) from fin."MoneyLedger" where "TransactionId" = '${transactionId}'`));

/** Sets a fin.Settings value as the admin (Finance.Settings.Manage). */
export const setSetting = (admin, key, value) => api('PUT', `/api/finance/settings/${key}`, admin, { value }, [204]);

/** Two requests at the same time; returns both { status, data } (never throws on a non-2xx). */
export async function concurrently(a, b) {
  return Promise.all([a(), b()]);
}

/** Creates an account through the API (Accounts.Manage); returns its id. */
export async function createAccount(token, { nameAr, type = 'Cash', fundId, opening = 0, date = today(), bankName = null, accountNumber = null }) {
  return (await api('POST', '/api/finance/accounts', token, {
    nameAr, type, fundId, bankName: type === 'Bank' ? (bankName ?? 'KPROOF Bank') : null, bankBranch: null,
    accountNumber: type === 'Bank' ? (accountNumber ?? '000-KPROOF') : null, iban: null, custodianEmployeeId: null,
    openingBalance: opening, openingDate: date, notes: 'KPROOF',
  }, [201])).id;
}

const USERS = JSON.parse(readFileSync(join(REPO, 'scripts', 'kproof', 'users.json'), 'utf8'));
const def = (userName) => USERS.users.find((u) => u.userName === userName) ?? fail(`users.json has no ${userName}`);

/** Runs a multi-statement SQL script (psql -f -, quiet, unaligned). Used for proofs that must roll back what they try. */
export function sqlScript(text) {
  const args = ['-U', 'postgres', '-d', DB, '-At', '-q', '-v', 'ON_ERROR_STOP=1', '-f', '-'];
  const out = MODE === 'LOCAL'
    ? execFileSync('docker', ['exec', '-i', PG_CONTAINER, 'psql', ...args], { encoding: 'utf8', input: text })
    : execFileSync('psql', ['-h', 'localhost', '-p', '5544', ...args], { encoding: 'utf8', input: text, env: process.env });
  return out.trim();
}

/** The one department / job title / contract type a new kproof employee needs (users.json departmentCode, else any active). */
export async function employeeRefs(admin) {
  const departments = await api('GET', '/api/departments', admin);
  const department = departments.find((d) => d.code === USERS.departmentCode && d.isActive) ?? departments.find((d) => d.isActive);
  if (!department) fail('no active department for a kproof employee');
  return { department };
}

/** Finds (by e-mail, then national id) or creates the users.json employee, and gives it its role. Returns { id, userName }. */
export async function ensureUser(admin, userName) {
  const u = def(userName);
  let row = sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = lower('${u.email}') or "NationalId" = '${u.nationalId}' limit 1`);
  if (!row) {
    const refs = await employeeRefs(admin);
    await api('POST', '/api/employees', admin, {
      firstNameAr: u.firstNameAr, lastNameAr: u.lastNameAr,
      nationalId: u.nationalId, departmentId: refs.department.id,
      hireDate: USERS.hireDate, notes: 'KPROOF finance user', email: u.email,
    }, [201]);
    row = sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = lower('${u.email}') limit 1`);
    log(`created employee ${row}`);
  }
  const [id, actualUserName] = row.split(' | ');
  // A role needs system access first (409 Employee.AccessNotGranted) - seed-users.mjs's order: grant (through userToken,
  // which also sets the kproof password in memory), then the role. financeFixture logs in again after this.
  if (!(await api('GET', `/api/employees/${id}`, admin)).hasSystemAccess) await userToken(admin, { id, userName: actualUserName });
  const role = (await api('GET', '/api/roles', admin)).find((r) => r.name === u.role) ?? fail(`role ${u.role} not found`);
  const held = await api('GET', `/api/employees/${id}/roles`, admin);
  if (!held.some((r) => r.id === role.id)) {
    await api('POST', `/api/employees/${id}/roles/${role.id}`, admin, undefined, [200, 201, 204]);
    log(`granted role ${u.role} to ${actualUserName}`);
  }
  return { id, userName: actualUserName };
}

export const FUND = {
  general: () => sql1(`select "Id" from fin."Funds" where "Kind" = 1`),
  kitchen: () => sql1(`select "Id" from fin."Funds" where "Kind" = 2`),
  loan: () => sql1(`select "Id" from fin."Funds" where "Kind" = 4`),
};

/**
 * The finance users of this run, logged in: { users: { accountant, financemanager, kitchenaccountant }, tokens: {...} }.
 * `scoped` (F2 onward) makes the kitchen accountant kitchen-fund-only before its first login (N2).
 */
export async function financeFixture(f, { scoped = false, loans = false } = {}) {
  const admin = f.tokens.admin;
  const users = {
    accountant: await ensureUser(admin, 'kproof.accountant'),
    financemanager: await ensureUser(admin, 'kproof.financemanager'),
    kitchenaccountant: await ensureUser(admin, 'kproof.kitchenaccountant'),
  };
  // Finance rev. 2: the loans officer (Loans View/Manage/Collect, no AllFunds) - made here like the others.
  if (loans) users.loansofficer = await ensureUser(admin, 'kproof.loansofficer');
  if (scoped) await scopeKitchenAccountant(admin, users.kitchenaccountant);
  const tokens = {
    accountant: await userToken(admin, users.accountant),
    financemanager: await userToken(admin, users.financemanager),
    kitchenaccountant: await userToken(admin, users.kitchenaccountant),
  };
  if (loans) tokens.loansofficer = await userToken(admin, users.loansofficer);
  return { users, tokens };
}

/** Rev. 2: adds (or, with `grant` false, removes) one employee's FundAccess row on a fund, keeping everyone else's. */
export async function setFundAccess(admin, fundId, employeeId, grant = true) {
  const access = await api('GET', `/api/finance/funds/${fundId}/access`, admin);
  const has = access.some((a) => a.employeeId === employeeId);
  if (grant === has) return;
  const ids = access.map((a) => a.employeeId).filter((id) => id !== employeeId);
  await api('PUT', `/api/finance/funds/${fundId}/access`, admin, { employeeIds: grant ? [...ids, employeeId] : ids }, [204]);
}

/** A per-user GRANT override (idempotent). The user must log in again for it to reach the token (N2). */
export async function grantPermission(admin, user, permission) {
  const granted = sql1(`select 1 from hr.user_permission_overrides where "UserId" = '${user.id}' and "Permission" = '${permission}' and "IsGranted" and "IsActive"`);
  if (!granted) {
    await api('POST', `/api/employees/${user.id}/permissions/grant`, admin,
      { permission, reason: 'KPROOF: kitchen-fund-only approver', expiresAt: null }, [200, 204]);
  }
}

/** Occurrences of a text in the running API's console log (AMS_API_LOG) - e.g. 40P01 for the no-deadlock proofs. */
export function apiLogCount(text) {
  const path = process.env.AMS_API_LOG;
  if (!path || !existsSync(path)) fail('AMS_API_LOG is not set to the running API\'s log file');
  return readFileSync(path, 'utf8').split(text).length - 1;
}

/** N2: deny Finance.Funds.AllFunds to the kitchen accountant (a per-user override) and give it the Kitchen fund only. */
export async function scopeKitchenAccountant(admin, user) {
  const denied = sql1(`select 1 from hr.user_permission_overrides where "UserId" = '${user.id}' and "Permission" = 'Finance.Funds.AllFunds' and not "IsGranted" and "IsActive"`);
  if (!denied) {
    await api('POST', `/api/employees/${user.id}/permissions/deny`, admin,
      { permission: 'Finance.Funds.AllFunds', reason: 'KPROOF: kitchen-fund-only accountant', expiresAt: null }, [200, 204]);
  }
  const kitchenFund = FUND.kitchen();
  const access = await api('GET', `/api/finance/funds/${kitchenFund}/access`, admin);
  if (!access.some((a) => a.employeeId === user.id)) {
    await api('PUT', `/api/finance/funds/${kitchenFund}/access`, admin, { employeeIds: [...access.map((a) => a.employeeId), user.id] }, [204]);
  }
}

/** PTY phase 2: a confirmed SPN payment becomes a Draft income in Finance; only posted money is in the sponsor's pocket.
 * Waits for the draft, puts it on `accountId` and posts it. Returns the document id. */
export async function postSpnPayment(token, paymentId, accountId) {
  const doc = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${paymentId}'`),
    'finance draft of the sponsor payment');
  const d = await api('GET', `/api/finance/transactions/${doc}`, token);
  if (d.status !== 'Approved') {
    await api('PUT', `/api/finance/transactions/${doc}`, token, {
      date: d.date, amount: d.amount, accountId, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: d.sourceText, payeeSupplierId: d.payeeSupplierId ?? null, payeeFamilyId: d.payeeFamilyId ?? null, payeeText: d.payeeText ?? null,
      reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null }, [204]);
    await submit(token, doc);
  }
  return doc;
}
