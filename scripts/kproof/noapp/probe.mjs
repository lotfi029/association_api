// NOAPP (no approval engine): a quick live probe of the removed approval routes and the catalog.
//   AMS_API_URL (default http://localhost:5280), AMS_ADMIN_USER (default admin@local), AMS_ADMIN_PASSWORD
//   (default AMS_SEED_ADMIN_PASSWORD). Proofs 1-2 only read (random ids); proof 3 writes KPROOF data.
//   1  the permission catalog has 168 entries and none of the 10 removed Approve names
//   2  every removed approve / reject / pending route answers 410 Approval.RouteGone with a replacedBy
//   3  Finance one step: a Draft income is posted by its submit (Approved, the balance moves); an expense above the
//      balance stays Draft at submit (409 Finance.InsufficientBalance). Writes one KPROOF account and two documents.
import { randomUUID } from 'node:crypto';

const base = process.env.AMS_API_URL ?? 'http://localhost:5280';
const user = process.env.AMS_ADMIN_USER ?? 'admin@local';
const password = process.env.AMS_ADMIN_PASSWORD ?? process.env.AMS_SEED_ADMIN_PASSWORD;
if (!password) { console.error('AMS_ADMIN_PASSWORD (or AMS_SEED_ADMIN_PASSWORD) is not set'); process.exit(2); }

const REMOVED = [
  'Finance.Transactions.Approve', 'Finance.Entries.Approve', 'Finance.Reconciliation.Approve', 'Finance.Loans.Approve',
  'Inventory.PurchaseOrders.FinanceApprove', 'Inventory.Adjustments.Approve', 'Inventory.Retirement.Approve',
  'Beneficiaries.SponsorNeeds.Approve', 'Beneficiaries.SponsorPayments.Approve', 'Beneficiaries.SponsorOrders.Approve',
];
const id = () => randomUUID();
const GONE = [
  ['POST', `/api/finance/transactions/${id()}/approve`], ['POST', `/api/finance/transactions/${id()}/reject`],
  ['GET', '/api/finance/approvals'], ['POST', `/api/finance/loans/${id()}/approve`], ['GET', '/api/finance/loans/pending'],
  ['GET', '/api/finance/loans/pending/count'], ['POST', `/api/finance/reconciliations/${id()}/approve`],
  ['POST', `/api/finance/entries/${id()}/approve`], ['POST', `/api/finance/entries/${id()}/reject`],
  ['POST', `/api/spn/needs/${id()}/approve`], ['POST', `/api/spn/costs/${id()}/decide`],
  ['POST', `/api/spn/payments/${id()}/decide`], ['POST', `/api/spn/orders/${id()}/approve`],
  ['PUT', `/api/inventory/purchase-orders/${id()}/send-for-approval`], ['PUT', `/api/inventory/retirement-requests/${id()}/reject`],
  ['POST', `/api/kitchen/production-lines/${id()}/approve`], ['POST', `/api/kitchen/meal-distributions/${id()}/approve`],
];

let failed = 0;
const check = (cond, msg) => { console.log(`${cond ? 'PASS' : 'FAIL'} ${msg}`); if (!cond) failed++; };

const login = await fetch(`${base}/api/auth/login`, {
  method: 'POST', headers: { 'Content-Type': 'application/json', Origin: base }, body: JSON.stringify({ userNameOrEmail: user, password }),
});
if (!login.ok) { console.error(`login failed ${login.status}`); process.exit(2); }
const { accessToken } = await login.json();
const auth = { Authorization: `Bearer ${accessToken}` };

const catRes = await fetch(`${base}/api/permissions/catalog`, { headers: auth });
if (!catRes.ok) { console.error(`catalog ${catRes.status}`); process.exit(2); }
const catalog = await catRes.json();
const names = catalog.map((p) => p.permission ?? p.name);
check(catalog.length === 168, `1 catalog has ${catalog.length} entries (expected 168)`);
check(!REMOVED.some((n) => names.includes(n)), '1 no removed Approve name in the catalog');

for (const [method, path] of GONE) {
  const r = await fetch(`${base}${path}`, { method, headers: { ...auth, 'Content-Type': 'application/json' }, body: method === 'GET' ? undefined : '{}' });
  const body = await r.json().catch(() => ({}));
  check(r.status === 410 && body.title === 'Approval.RouteGone' && !!(body.replacedBy ?? body.extensions?.replacedBy), `2 ${method} ${path.replace(/[0-9a-f-]{36}/, '{id}')} → ${r.status} ${body.title ?? ''}`);
}

const call = async (method, path, body) => {
  const r = await fetch(`${base}${path}`, { method, headers: { ...auth, 'Content-Type': 'application/json' }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text();
  return { status: r.status, data: text ? JSON.parse(text) : null };
};
const today = new Date().toISOString().slice(0, 10);
const funds = (await call('GET', '/api/finance/funds')).data;
const general = (funds.items ?? funds).find((f) => f.kind === 'General' || f.kind === 1);
const account = await call('POST', '/api/finance/accounts', {
  nameAr: `KPROOF NOAPP ${Date.now()}`, type: 'Cash', fundId: general.id, openingBalance: 0, openingDate: today,
});
const cats = (await call('GET', `/api/finance/lookups/categories?direction=Income&fundId=${general.id}`)).data;
const outCats = (await call('GET', `/api/finance/lookups/categories?direction=Expense&fundId=${general.id}`)).data;
const income = await call('POST', '/api/finance/incomes', { date: today, amount: 100, accountId: account.data.id, categoryId: (cats.items ?? cats).find((c) => c.code === "DONATIONS")?.id, paymentMethod: 'Cash' });
const submitted = await call('POST', `/api/finance/transactions/${income.data.id}/submit`);
const doc = (await call('GET', `/api/finance/transactions/${income.data.id}`)).data;
const acc = (await call('GET', `/api/finance/accounts/${account.data.id}`)).data;
check(submitted.status < 300 && doc.status === 'Approved' && Number(acc.balance) === 100,
  `3 income submit → ${submitted.status}, status ${doc.status}, balance ${acc.balance}`);
const expense = await call('POST', '/api/finance/expenses', { date: today, amount: 500, accountId: account.data.id, categoryId: (outCats.items ?? outCats).find((c) => c.code === "GENERAL-EXP")?.id, paymentMethod: 'Cash', payeeText: 'KPROOF' });
const refused = await call('POST', `/api/finance/transactions/${expense.data.id}/submit`);
const still = (await call('GET', `/api/finance/transactions/${expense.data.id}`)).data;
check(refused.status === 409 && refused.data?.title === 'Finance.InsufficientBalance' && still.status === 'Draft',
  `3 expense above balance → ${refused.status} ${refused.data?.title ?? ''}, status ${still.status}`);
console.log(failed ? `${failed} failed` : 'all passed');
process.exit(failed ? 1 : 0);
