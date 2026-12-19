// WA (web chain, association_web docs/WEB-CHAIN-PLAN.md): the additive reads the web client needs and no role could
// reach. G-A1: GET /api/finance/lookups/employees?search&ids&take - the employee picker of a fund's access list and of an
// account's custodian (any of Finance.Funds.AssignAccess, Finance.Accounts.Manage), through IEmployeeDirectory.
// Users: kproof.financemanager (holds both), kproof.accountant and kproof.kitchenaccountant (hold neither).
import { api, eq, log, ok, request, suite } from './lib.mjs';
import { financeFixture } from './finlib.mjs';

export default async function wa(f) {
  const s = suite('wa');
  const { admin } = f.tokens;
  const fin = await financeFixture(f, { scoped: true, loans: true });
  const fm = fin.tokens.financemanager;
  const path = '/api/finance/lookups/employees';

  await s.proof(1, 'G-A1 FinanceManager: search finds the kproof employees (active only), ids-mode resolves exactly the ids given', async () => {
    const found = await api('GET', `${path}?search=KPROOF&take=50`, fm);
    ok(found.length >= 11, `search KPROOF -> ${found.length} rows`);
    ok(found.every((e) => e.isActive), 'search-mode is active-only');
    ok(found.every((e) => e.employeeNumber && e.fullNameAr && !('email' in e) && !('nationalId' in e)), 'id, number, name, active - nothing else');
    const ids = [fin.users.accountant.id, fin.users.kitchenaccountant.id];
    const byIds = await api('GET', `${path}?${ids.map((i) => `ids=${i}`).join('&')}`, fm);
    eq(byIds.map((e) => e.id).sort().join(','), [...ids].sort().join(','), 'ids-mode returns exactly the two ids');
    log(`  search KPROOF -> ${found.length}; ids -> ${byIds.map((e) => `${e.employeeNumber} ${e.fullNameAr}`).join(', ')}`);
  });

  // R2-FIX-2 (F-1) admitted Finance.Assets.Manage (the asset custodian picker), which both accountants held. RAP (2026-12):
  // that case left with fixed assets - the gate is Funds.AssignAccess or Accounts.Manage again, which neither accountant nor
  // the loans officer holds.
  await s.proof(2, 'G-A1 gate (RAP): the Kitchen-only accountant, the Accountant and the loans officer 403 (no AssignAccess / Accounts.Manage); Admin 200', async () => {
    for (const [who, token] of [['kitchenaccountant', fin.tokens.kitchenaccountant], ['accountant', fin.tokens.accountant], ['loansofficer', fin.tokens.loansofficer]]) {
      eq((await request('GET', `${path}?search=KPROOF`, { token })).status, 403, `${who} status`);
    }
    const r = await request('GET', `${path}?search=KPROOF`, { token: admin });
    eq(r.status, 200, 'admin status');
  });

  await s.proof(3, 'G-A1 validation: more than 200 ids is refused (400 validator, or 414 when the URL itself is too long); take is clamped to 50', async () => {
    // 201 GUIDs make a ~8.5 KB query string, past Kestrel's request-line limit: the server answers 414 before the
    // validator runs. Either way the request is refused; the validator (MaxIds 200) guards what fits in a URL.
    const many = Array.from({ length: 201 }, () => crypto.randomUUID());
    const r = await request('GET', `${path}?${many.map((i) => `ids=${i}`).join('&')}`, { token: fm });
    ok([400, 414].includes(r.status), `201 ids -> ${r.status}`);
    log(`  201 ids -> ${r.status}`);
    const big = await api('GET', `${path}?take=500`, fm);
    ok(big.length <= 50, `take=500 -> ${big.length} rows (≤ 50)`);
  });

  return s.results;
}
