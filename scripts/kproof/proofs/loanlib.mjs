// FINANCE rev. 2 (L2 onward): helpers shared by the loan runners (fin10, fin11, fin15, lwo1, …). Built on lib.mjs and
// finlib.mjs only - the same run mode, target guard and credentials-in-memory rule. Every name is tagged with the run's
// fixture tag, so reruns on the dev database never collide (centers, products and national IDs are unique).
import { api, sql1, today } from './lib.mjs';
import { categoryId, createAccount, FUND, approve, sqlScript, submit, fundOf } from './finlib.mjs';

/** A 14-digit national ID unique to this run: 2 + 13 digits from the tag's time and a counter. */
let nidCounter = 0;
export function nationalId(f) {
  nidCounter += 1;
  const base = String(parseInt(f.tag, 36) % 1e9).padStart(9, '0');
  return `2${base}${String(nidCounter).padStart(4, '0')}`;
}

/** Setup (Loans.Setup) as the finance manager: a center with villages, a project. Returns ids. */
export async function setup(f, token, label = 'L') {
  const center = (await api('POST', '/api/finance/loans/centers', token, { nameAr: `KPROOF-مركز ${label} ${f.tag}` })).id;
  const village = (await api('POST', '/api/finance/loans/villages', token, { centerId: center, nameAr: `KPROOF-قرية ${label} ${f.tag}` })).id;
  const project = (await api('POST', '/api/finance/loans/projects', token, { nameAr: `KPROOF-مشروع ${label} ${f.tag}` })).id;
  return { center, village, project };
}

export async function product(f, token, { name, amount, rate, months }) {
  return (await api('POST', '/api/finance/loans/products', token, { nameAr: `KPROOF-${name} ${f.tag}`, amount, discountRate: rate, months, notes: null })).id;
}

export async function borrower(f, token, { center, village, name = 'مستفيد', phone = null }) {
  const nid = nationalId(f);
  const id = (await api('POST', '/api/finance/borrowers', token, {
    fullName: `KPROOF-${name} ${f.tag}`, nationalId: nid, phone, centerId: center, villageId: village, familyId: null, notes: null,
  })).id;
  return { id, nid };
}

/** A loan-fund cash account (FinanceManager holds AllFunds), funded with an approved donation `fund` dated `date`. */
export async function loanAccount(f, fm, { label = 'خزينة', fund = 0, date = today() } = {}) {
  const account = await createAccount(fm, { nameAr: `KPROOF-${label} القرض ${f.tag}`, fundId: FUND.loan(), opening: 0, date });
  if (fund > 0) {
    const id = (await api('POST', '/api/finance/incomes', fm, {
      date, amount: fund, accountId: account, fundId: fundOf(account), categoryId: categoryId('LOAN-DONATIONS'), paymentMethod: null, sourceSupplierId: null,
      sourceText: 'KPROOF donor', reference: null, notes: 'KPROOF loan fund', kitchenId: null, seasonId: null,
    }, [201])).id;
    await submit(fm, id);
    await approve(fm, id);
  }
  return account;
}

export async function registerLoan(token, { borrowerId, productId, projectId, registrationDate = today(), executionDateOverride = null, guarantor = null, expected = [201] }) {
  const r = await api('POST', '/api/finance/loans', token, {
    borrowerId, newBorrower: null, productId, projectId, registrationDate, executionDateOverride, guarantor, notes: null,
  }, expected);
  return r?.id;
}

export const loanRow = (id) => {
  const [status, payout, collected] = sql1(`select "Status", coalesce("PayoutTransactionId"::text,''), "CollectedAmount" from fin."Loans" where "Id"='${id}'`).split(' | ');
  return { status: Number(status), payout: payout || null, collected: Number(collected) };
};

/** Requests the payout (Loans.Manage) and approves it as the finance manager. Returns the payout document id. */
export async function payout(token, fm, loanId, accountId, { date = null, approveIt = true } = {}) {
  const r = await api('POST', `/api/finance/loans/${loanId}/payout`, token, { accountId, date, method: null, reference: null });
  if (approveIt) await approve(fm, r.transactionId);
  return r.transactionId;
}

/** Records a collection (Loans.Collect) and, unless told otherwise, approves it. Returns the collection document id. */
export async function collect(token, fm, loanId, accountId, amount, { date = today(), approveIt = true } = {}) {
  const r = await api('POST', `/api/finance/loans/${loanId}/collections`, token, { date, amount, accountId, method: null, notes: null });
  if (approveIt) await approve(fm, r.transactionId);
  return r.transactionId;
}

/**
 * association_docs#140: a write-off entry («إعفاء» on a loan) as the API made it before the one-step write-off, still waiting: Draft (1)
 * or Pending (2), for all that remains. `reversalOf` makes the mirror of a posted one. No route makes these any more, so
 * psql lays them. Returns the entry's id.
 */
let entryCounter = 0;
export function waitingWriteOff(f, loanId, { date = today(), reason = 'KPROOF', createdBy, status = 1, reversalOf = null }) {
  entryCounter += 1;
  const category = `'${categoryId('WRITE-OFF')}'`;
  const id = sql1('select gen_random_uuid()');
  const amount = reversalOf ? `(select "Amount" from fin."SimpleEntries" where "Id" = '${reversalOf}')` : 'l."NetDue" - l."CollectedAmount"';
  sqlScript(`INSERT INTO fin."SimpleEntries"("Id","Number","Template","Date","Amount","FromPlace","ToPlace","FromCategoryId","ToCategoryId","PartyText","FundId","LoanId",
      "Description","Reason","Reference","Status","ReversalOfId","IsSystemGenerated","IsActive","CreatedAtUtc","CreatedBy","SubmittedBy","SubmittedAtUtc")
    SELECT '${id}', 'KPW${f.tag}${entryCounter}', 5, '${date}', ${amount}, ${reversalOf ? `1, 6, ${category}, NULL` : `6, 1, NULL, ${category}`}, 'KPROOF', l."FundId", l."Id",
      'إعفاء من المتبقي على ' || l."Number", '${reason}', l."Number", ${status}, ${reversalOf ? `'${reversalOf}'` : 'NULL'}, false, true, now(), '${createdBy}',
      ${status === 2 ? `'${createdBy}', now()` : 'NULL, NULL'}
    FROM fin."Loans" l WHERE l."Id" = '${loanId}';`);
  return id;
}

export const LOAN = { Draft: 1, AwaitingApproval: 2, PayoutPending: 3, Active: 4, Paid: 5, WrittenOff: 6, Cancelled: 7 };
