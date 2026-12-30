// NWF N1 (the needs workflow, Beneficiaries side): one need = one item, typed at creation. Each proof makes its own
// KPROOF data through the API and checks the API against psql. Plan: association_docs modules/beneficiaries/needs-workflow
// 07-implementation-plan.md (N1 proofs 1-12).
//
//   1  create the three kinds (Issue / Lending / Finance); default warehouse = most free stock, none → «بيانات ناقصة»;
//      the lending receiver defaults to the family head; accountId without Finance.Transactions.View is 404
//  68  the default warehouse and account fill every new need (stock or not); no Finance permission: shown, not changeable
//  69  the Accountant (Beneficiaries.Needs.ViewMoney, no Inventory.Beneficiaries.View) reads and executes money needs only:
//      no stock need, no medical one, no attachment, no family; the FinanceManager holds it too
//   2  root rules (target, selectable) refuse; a sensitive need is 404 / absent without Members.Health, and can't be created
//   3  edit: a Draft changes every field (the kind too, D4); a final need changes its notes only (409 Need.NotDraft)
//   4  cancel needs a reason; a cancelled need is final
//   5  delete: 403 without Needs.Delete, 204 with it, then 404; an audit row (the linked → Need.InUse half is N2)
//   6  the migration's end state on this database (no NeedLines, legacy ids kept, lendings cleared, audit rows)
//   7  a death cancels the person's Draft needs («وفاة»); a merge moves Draft needs only, final ones stay
//   8  the waiting list's need kind: the «غير متاح» Draft needs (N2 reader), health filter, the count
//   9  case figures (Q3): open count and open finance amount; the amount is null without Finance.Transactions.View
//  10  the dossier export prints the needs section; the medical need is absent without Members.Health
//  11  NeedDocumentCompleted is idempotent on replay (outbox row inserted by the proof)
//  12  NeedDocumentReversed before NeedDocumentCompleted ends as «معكوس»; the late Completed is skipped
//  13  SPN (security review): a sponsorship need the migration marked sensitive stays «احتياج مخفي», notes null and no
//      title match, without Members.Health
//  14  deleting a medical need keeps its audit rows hidden without Members.Health (LegacySensitiveIds); a pre-NWF money
//      line the migration marked sensitive keeps its note hidden, also after a Health user saves the tab (ids are kept)
// N1b (D26-D29, 07 "N1b"):
//  15  income has no need link (column gone) and keeps its (person, type) uniqueness
//  16  convert 3 expense lines in one call: each its own Draft need, source set, listed under its line; a finance
//      amount under the line is null without Finance.Transactions.View
//  17  one invalid row (unknown or another family's line) creates nothing and names that row
//  18  a line with a Draft need is refused (Expense.HasOpenNeed), allowed again once the need is cancelled
//  19  «يُعلَّم مكتملًا الآن» completes the line and the family expense total drops; a completed line can't be converted;
//      reopen puts it back
//  20  «يكتمل عند اكتمال الاحتياج» completes the line when NeedDocumentCompleted is handled
//  21  two equal expense lines are allowed (D29)
//  22  deleting the line leaves the need with no source
//  23  the list save keeps a line's id and status; an id that is not this family's line is 404; a write's totals hide the
//      open finance amount without Finance.Transactions.View
//  24  a medical need is left out under its line without Members.Health (owner: 08 §3.3 over 04), and converting the line
//      again answers the generic Expense.CannotConvert, which names no need
//  25  review fix 2: a need moved with its person is edited under the new family (204, no deadlock); a need moved while
//      the edit waited on the old family's key answers 409 Need.Moved (deterministic: a psql session holds the key)
//  26  review fix 2: a need event whose need moved under a held family key throws NeedMovedRetryException on the first
//      delivery (rolled back, no inbox row) and completes the need under its new family on the retry
// N2 (Inventory makes documents from needs; 07's N2 list, renumbered 27-40):
//  27  «تنفيذ» issue: created and submitted in one call, stock moves, the need is Completed, no Draft left
//  28  one issue per (family, warehouse); a need short in its own warehouse splits over the others, fullest first
//  29  «غير متاح» (Need.NotAvailable, extensions.free) and «بيانات ناقصة» (Need.Incomplete) refused per need
//  30  stock held by another Draft issue: nothing is created, the need stays Draft
//  31  without StockEntries.Submit: a Draft («بانتظار الإكمال»), a second press refused, a Submit user finishes it → Completed;
//      403 without Inventory.Beneficiaries.View (Need.ViewRequired) and without the press permission
//  32  Inventory.RequireDistributionProof on → Draft (O2)
//  33  cancel the submitted issue → «معكوس», stock back
//  34  three identical presses at once: one document, the others refused, zero deadlocks
//  35  lending: handed over in the press → Completed; partial return «مرتجع جزئيًا»; full return → «مُعاد»
//  36  «شراء»: one Draft PO per warehouse (O1), summed missing quantity, need rows, «قيد الشراء», Need.OnOpenOrder,
//      PurchaseOrder.LineHasNeeds; after the receipt «متاح»
//  37  deleting a linked need → Need.InUse naming the document
//  38  a health-hidden need is Need.NotFound with no number on every press, like an unknown id
//  39  201 ids → 400 (Arabic), duplicates / empty → 400; kitchen stores and inactive warehouses are never used (O3)
//  40  a death keeps a need with a live Draft; a move is refused (Family.HasOpenNeedDocuments), a merge too; /needs/supply = psql
// N3 (Finance makes expenses from needs; 07's N3 list, renumbered 41-52; every money step ends with fin_balance_check.sql
// at 0 rows):
//  41  «تنفيذ» money need: the expense is created and posted in one call, payee the family, dated today, reference the
//      need number; the need is Completed; the family's page shows the money
//  42  one expense per (family, account, category): two needs share one, a third with another category gets its own
//  43  the account short of money: Finance.InsufficientBalance, nothing is created, the needs stay Draft
//  44  without Finance.Transactions.Submit: a Draft («بانتظار الإكمال»), a second press refused, a Submit user posts it → Completed
//  45  an account outside the caller's funds: Finance.AccountNotFound (404 class), nothing created
//  46  reverse the expense and post the reversal → «معكوس», the money back
//  47  cancelling a Draft expense frees the need (a new press works)
//  48  three identical presses at once: one expense, the others refused, zero 40P01
//  49  a health-hidden need is Need.NotFound with no number, like an unknown id; with Health the notes skip its number
//  50  input bars: 201 ids → 400 (Arabic); «بيانات ناقصة» (no account / category) → Need.Incomplete; an Inventory need → KindMismatch
//  51  deleting a need with an expense → Need.InUse naming it («المالية»); the expense read carries need chips (hidden
//      chip without Health)
//  52  the generic move refusal (owner, N2 review): without Members.Health and only hidden blocking needs, the 409 names
//      «الأسرة», never the person; with Health it names the person
// N4 (the dashboard reads; 07's N4 list, renumbered 53-66):
//  53  GET /api/needs in the board order (Priority → CreatedAtUtc → Id) = psql; X-Total-Count
//  54  each tag filter = the rows carrying the tag; «بيانات ناقصة», «قيد الشراء», «بانتظار الإكمال» (Inventory + Finance) = psql
//  55  facets = the list: each status, each Draft tag, the total, completedThisMonth (psql); status and tag are ignored
//  56  «أصبح متاحًا»: Draft inventory needs tagged «متاح» with no document; the badge = facets.available; a press removes it
//  57  a finance amount is null (never 0) on the board without Finance.Transactions.View
//  58  paging: none = all; 0-based pages; 1..500; bad bounds 400 (Arabic)
//  59  a medical need is absent without Members.Health: list, search, by id, facets, band, waitingOnItem, the issue chip
//  60  filters (familyId, beneficiaryId, kind, itemId, priority, status, from/to, search) = psql
//  61  by id: the stock card = /needs/supply; «المستندات» lists the PO, the issue and the expense with their states
//  62  freeQty and waitingOnItem on the rows = the card and psql
//  63  unknown filter values, from after to, a long search: 400 with Arabic messages (list and facets)
//  64  5,000 KPROOF perf needs (seeded once, never deleted): list and facets ≤ 300 ms, by id ≤ 150 ms, tag timing reported
//  65  a page of 20 and a page of 500 run the same number of SQL statements (EF's command log)
//  66  403 on every board route without Inventory.Beneficiaries.View
//  67  a Draft made from needs: item, quantity, amount and family are locked, warehouse or account, date and notes are not; it stays linked
//  73  «عكس» from a need: a split need and every need sharing its issues are reversed together, all or nothing; an expense is
//      reversed and posted in one call, a waiting Draft reversal is finished, a refused posting leaves none behind
//  72  an expense type suggests its need category (set, refused, removed); needs made from expenses stay saved when the money is
//      short, the expenses stay open
//  74  the families list: the need each family waits for, per caller; the last aid = the tables; the follow-up filter = its count
//  75  GET /families/{id}/aid: needs, distributions and lendings in one list, newest first; one gift is one row; a medical need
//      and every document of it (an amended issue and a lending too, also an old lending with no need) stay hidden without
//      Members.Health; a merged-in family's
//      aid is listed; a cancelled return is not; paging, 403, 404 (sponsorships: spn3 7)
//  76  the family's lending routes without Members.Health: a device lent for a medical need is absent from the lists and their totals,
//      the summary, events, counts, pledges, CSV and statement, also when only its need says it is health data; an ordinary one stays
//  77  the families list: the next need's tags and missing = the need's own read at the reader's own step («غير متاح», «قيد الشراء», a waiting
//      Draft, missing data); a medical need's are nowhere without Members.Health
//  71  the work list: each need's turn (Now, Step, Other, Done) per caller, the tabs, their counts and the rows agree
//  70  «/preview» on the four presses: the plan equals what the press then makes, writes nothing, counts stock and money across
//      its own documents, gives each refusal's reason; a chosen warehouse or account is used, a bad or forbidden one refused
// 07's "reopen refused on a duplicate open line" is not a step: D29 removed expense uniqueness, so there is nothing to refuse.
import { existsSync, mkdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { psqlSpawn } from '../../lib/psql.mjs';
import { api, DB, eq, fail, familyBody, familyHead, freshNationalId, log, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { assertBalanced, balanceOf, categoryId, createAccount, expectError, feedNeeds, financeFixture, FUND, grantPermission, reverse, submit, txn } from './finlib.mjs';
import { attempt, newUser, refreshTokens } from './rvlib.mjs';
import { download, pdfText } from './ex1.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', marriage: '0f1c0205-0000-7000-8000-000002000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const OUT = '/tmp/kproof-nwf';
const EVENT = (name) => `Beneficiaries.Contracts.Events.${name}, Beneficiaries.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null`;

export default async function nwf(f) {
  const s = suite('nwf');
  // --nwf-from=<n>: while building, run only the steps from n on (the setup still runs); the full suite runs them all.
  const from = Number(process.argv.find((x) => x.startsWith('--nwf-from='))?.slice('--nwf-from='.length) ?? 0);
  const runStep = s.proof;
  let admin = f.tokens.admin;
  let im = f.tokens.im; // Beneficiaries View/Update/Health, no Finance.Transactions.View, no Needs.Delete
  let sk = f.tokens.sk; // Beneficiaries View only, no Health
  // The runner outlives the 15-minute access token (the event waits): re-issue the fixture tokens every 10 minutes,
  // before a proof or a section's setup (the helpers read admin / im / sk at call time).
  let minted = Date.now();
  const fresh = async () => {
    if (Date.now() - minted < 10 * 60000) return;
    ({ admin, im, sk } = await refreshTokens(f));
    minted = Date.now();
  };
  s.proof = async (id, title, fn) => {
    if (Number(id) < from) return log(`SKIP nwf ${id} (--nwf-from=${from})`);
    await fresh();
    return runStep(id, title, fn);
  };
  const tag = `NWF${Date.now().toString(36).toUpperCase()}`;
  mkdirSync(OUT, { recursive: true });

  // ---------- helpers ----------
  const selectable = (root) => sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
    where c."IsSelectable" and c."IsActive" and (p."Id" = '${root}' or p."ParentId" = '${root}') order by c."Id" limit 1`);
  const leaf = { medical: selectable(ROOT.medical), appliances: selectable(ROOT.appliances) };
  const account = sql1(`select "Id" from fin."FinancialAccounts" where "IsActive" order by "Number" limit 1`);
  const expense = sql1(`select "Id" from fin."TransactionCategories" where "IsActive" and "Direction" = 2 and "Kind" = 0 and "Code" not like 'SPONSOR%' order by "Code" limit 1`);
  ok(leaf.medical && leaf.appliances && account && expense, 'master data: selectable medical and appliance nodes, an account, an expense category');

  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1`);
  const makeFamily = async (label, members = []) => {
    const id = (await api('POST', '/api/families', admin, familyBody({
      fullNameAr: `KPROOF-NWF ${label} ${tag}`, caseTypeIds: [caseType], head: familyHead(`KPROOF-NWF رب ${label} ${tag}`),
      members: members.map(([name, relation, gender]) => ({ fullNameAr: `KPROOF-NWF ${name} ${label} ${tag}`, relation, gender, nationalId: freshNationalId(gender) })),
    }), [201])).id;
    const rows = await api('GET', `/api/families/${id}/beneficiaries`, admin);
    return { id, rows, head: rows.find((m) => m.isHead), by: (rel) => rows.find((m) => m.relation === rel) };
  };
  const input = (o) => ({
    beneficiaryId: null, kind: 'Inventory', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null,
    receiverPhone: null, periodType: null, amount: null, accountId: null, expenseCategoryId: null, description: null, priority: null,
    neededBy: null, notes: null, ...o,
  });
  const create = (fam, o, token = admin, expected = [201]) => api('POST', `/api/families/${fam}/needs`, token, input(o), expected);
  const read = (id, token = admin) => api('GET', `/api/needs/${id}`, token);
  const issueNeed = (fam, item, o = {}) => create(fam, { categoryId: leaf.appliances, itemId: item, quantity: 2, ...o });
  const financeNeed = (fam, amount, o = {}) => create(fam, { categoryId: leaf.appliances, kind: 'Finance', amount, accountId: account, expenseCategoryId: expense, ...o });
  const status = (id) => sql1(`select "Status" || ' | ' || coalesce("CompletedByDocNumber", '∅') || ' | ' || coalesce("StatusReason", '∅') from ben."Needs" where "Id"='${id}'`);

  // An outbox row for a need event, then wait until the dispatcher has handled it.
  const inject = (name, payload) => {
    const eventId = sql1('select gen_random_uuid()');
    const content = JSON.stringify({ eventId, occurredAtUtc: new Date().toISOString(), ...payload }).replace(/'/g, "''");
    sql(`insert into shared.outbox_messages (id, type, content, occurred_utc, attempts) values ('${eventId}', '${EVENT(name)}', '${content}'::jsonb, now(), 0)`);
    return eventId;
  };
  const handled = (eventId, label) => waitFor(() => {
    const r = sql1(`select coalesce(processed_utc::text, 'null') || ' | ' || attempts || ' | ' || coalesce(error, '') from shared.outbox_messages where id='${eventId}'`);
    return r && !r.startsWith('null') ? r : null;
  }, `outbox ${label} processed`);
  const docEvent = (needIds, docType, docNumber, extra = {}) => ({ needIds, docType, docId: sql1('select gen_random_uuid()'), docNumber, on: sql1(`select (now() at time zone 'Africa/Cairo')::date`), ...extra });

  // A plain item with stock in the fixture's main warehouse, a lendable one, and one with no stock anywhere.
  const stocked = await f.product('NWF مخزني');
  await f.receipt(f.ids.main, [[stocked, 10, 5]]);
  const empty = await f.product('NWF بلا رصيد');
  // A lending item's stock unit takes whole numbers only (INV3 D15): a KPROOF piece unit, made once and reused.
  const piece = sql1(`select "Id" from inv."UnitsOfMeasure" where not "AllowsFractions" and "IsActive" order by "Code" limit 1`)
    ?? (await api('POST', '/api/inventory/uoms', admin, { nameAr: `KPROOF-قطعة ${tag}`, symbol: null, allowsFractions: false })).id;
  const lendable = (await api('POST', '/api/inventory/items', admin, {
    code: null, nameAr: `KPROOF-NWF للإعارة ${tag}`, itemGroupId: f.ids.category, stockUomId: piece, isTemplate: false, attributeIds: null, description: null,
  })).id;
  await api('PUT', `/api/inventory/items/${lendable}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);

  const main = await makeFamily('أساسية', [['ابن', 'Son', 'Male']]);
  const ids = {};

  await s.proof('1', 'create the three kinds: Issue (default warehouse = free stock; none → «بيانات ناقصة»), Lending (receiver = head), Finance', async () => {
    const issue = await issueNeed(main.id, stocked, { description: 'KPROOF ثلاجة' });
    ok(/^NED-\d{4}-\d{6}$/.test(issue.number), `number ${issue.number} is NED-yyyy-nnnnnn`);
    let n = (await read(issue.id)).need;
    log(`nwf 1: issue ${n.number} kind ${n.kind} warehouse ${n.warehouseId} missing [${n.missing}] tags [${n.tags}]`);
    eq(n.kind, 'Issue', 'a non-lendable item is an Issue');
    eq(n.warehouseId, f.ids.main, 'the warehouse with free stock was picked');
    eq(n.missing.length, 0, 'nothing missing');
    ids.issue = issue.id;

    const bare = await issueNeed(main.id, empty);
    n = (await read(bare.id)).need;
    log(`nwf 1: no stock -> warehouse ${n.warehouseId} missing [${n.missing}] tags [${n.tags}]`);
    eq(n.warehouseId, null, 'no warehouse when nothing is in stock');
    ok(n.missing.length > 0 && n.tags.includes('Incomplete'), '«بيانات ناقصة»');
    ids.bare = bare.id;

    const lend = await create(main.id, { categoryId: leaf.appliances, itemId: lendable, quantity: 1 });
    n = (await read(lend.id)).need;
    log(`nwf 1: lending receiver ${n.receiverName} / ${n.receiverNationalId} period ${n.periodType}`);
    eq(n.kind, 'Lending', 'a lendable item is a Lending');
    eq(n.receiverName, main.head.fullNameAr, 'receiver defaults to the family head');
    ids.lending = lend.id;

    const money = await financeNeed(main.id, 750);
    n = (await read(money.id)).need;
    eq(`${n.kind} ${n.amount} ${n.accountId} ${n.missing.length}`, `Finance 750 ${account} 0`, 'finance need complete');
    ids.money = money.id;
    eq((await read(money.id, im)).need.amount, null, 'amount null (never 0) without Finance.Transactions.View');

    await expectError('POST', `/api/families/${main.id}/needs`, im, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 10, accountId: account }), 404, 'Need.AccountNotFound');
    const noAccount = await create(main.id, { categoryId: leaf.appliances, kind: 'Finance', amount: 10 }, im);
    n = (await read(noAccount.id)).need;
    ok(n.accountId === null && n.missing.length > 0, 'saved without an account, «بيانات ناقصة»');
    await expectError('POST', `/api/families/${main.id}/needs`, admin, input({ categoryId: leaf.appliances, kind: 'Finance' }), 400, null);
    await expectError('POST', `/api/families/${main.id}/needs`, admin, input({ categoryId: leaf.appliances, itemId: stocked, quantity: 1, warehouseId: sql1('select gen_random_uuid()') }), 404, 'Need.WarehouseNotFound');
  });

  await s.proof('2', 'root rules refuse (target, selectable); a sensitive need is 404 and absent without Members.Health, and needs it to be created', async () => {
    await expectError('POST', `/api/families/${main.id}/needs`, admin, input({ categoryId: leaf.appliances, beneficiaryId: main.head.id, itemId: stocked, quantity: 1 }), 400, 'Need.TargetFamilyOnly');
    await expectError('POST', `/api/families/${main.id}/needs`, admin, input({ categoryId: leaf.medical, kind: 'Finance', amount: 100 }), 400, 'Need.TargetBeneficiaryOnly');
    await expectError('POST', `/api/families/${main.id}/needs`, admin, input({ categoryId: ROOT.appliances, itemId: stocked, quantity: 1 }), 400, 'Need.CategoryNotSelectable');
    const med = await create(main.id, { categoryId: leaf.medical, beneficiaryId: main.head.id, kind: 'Finance', amount: 300, accountId: account, expenseCategoryId: expense, description: 'KPROOF علاج' });
    ids.medical = med.id;
    await expectError('GET', `/api/needs/${med.id}`, sk, undefined, 404, 'Need.NotFound');
    const list = await api('GET', `/api/families/${main.id}/needs`, sk);
    ok(!list.some((n) => n.id === med.id), 'the family list drops it without Health');
    ok((await api('GET', `/api/families/${main.id}/needs`, admin)).some((n) => n.id === med.id), 'listed with Health');
    const nohealth = await newUser(admin, 'famhealth', ['Storekeeper']);
    await grantPermission(admin, nohealth, 'Inventory.Beneficiaries.Update');
    const t = await userToken(admin, nohealth);
    await expectError('POST', `/api/families/${main.id}/needs`, t, input({ categoryId: leaf.medical, beneficiaryId: main.head.id, kind: 'Finance', amount: 1 }), 400, 'Need.RootRequired');
    await expectError('PUT', `/api/needs/${med.id}`, t, input({ categoryId: leaf.medical, beneficiaryId: main.head.id, kind: 'Finance', amount: 1 }), 404, 'Need.NotFound');
    await expectError('POST', `/api/needs/${med.id}/cancel`, t, { reason: 'KPROOF' }, 404, 'Need.NotFound');
  });

  await s.proof('3', 'edit: a Draft changes every field (the kind too, D4); a final need changes its notes only', async () => {
    const e = await issueNeed(main.id, stocked);
    await api('PUT', `/api/needs/${e.id}`, admin, input({ categoryId: leaf.appliances, itemId: stocked, quantity: 5, priority: 'Urgent', description: 'KPROOF معدّل' }), [204]);
    let n = (await read(e.id)).need;
    eq(`${n.quantity} ${n.priority} ${n.number}`, `5 Urgent ${e.number}`, 'quantity and priority changed, number kept');
    await api('PUT', `/api/needs/${e.id}`, admin, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 90, accountId: account, expenseCategoryId: expense }), [204]);
    n = (await read(e.id)).need;
    eq(`${n.kind} ${n.amount} ${n.itemId}`, 'Finance 90 null', 'the kind changed to Finance');

    const ev = inject('NeedDocumentCompleted', docEvent([e.id], 'Expense', `KPROOF-EXP-${tag}`));
    log(`nwf 3: completed ${await handled(ev, 'complete')}`);
    eq(status(e.id).split(' | ')[0], '2', 'Completed');
    await api('PUT', `/api/needs/${e.id}`, admin, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 90, accountId: account, expenseCategoryId: expense, notes: 'KPROOF ملاحظة بعد الإكمال' }), [204]);
    eq((await read(e.id)).need.notes, 'KPROOF ملاحظة بعد الإكمال', 'notes changed on a final need');
    await expectError('PUT', `/api/needs/${e.id}`, admin, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 91, accountId: account, expenseCategoryId: expense }), 409, 'Need.NotDraft');
  });

  await s.proof('4', 'cancel needs a reason; a cancelled need is final', async () => {
    const c = await issueNeed(main.id, stocked);
    await expectError('POST', `/api/needs/${c.id}/cancel`, admin, { reason: '' }, 400, null);
    await api('POST', `/api/needs/${c.id}/cancel`, admin, { reason: 'KPROOF لم يعد مطلوبًا' }, [204]);
    eq(status(c.id), '3 | ∅ | KPROOF لم يعد مطلوبًا', 'Cancelled with its reason');
    await expectError('POST', `/api/needs/${c.id}/cancel`, admin, { reason: 'مرة أخرى' }, 409, 'Need.NotDraft');
    await expectError('PUT', `/api/needs/${c.id}`, admin, input({ categoryId: leaf.appliances, itemId: stocked, quantity: 9 }), 409, 'Need.NotDraft');
  });

  await s.proof('5', 'delete: 403 without Needs.Delete, 204 with it, then 404; one audit row (the linked → Need.InUse half is N2)', async () => {
    const d = await issueNeed(main.id, stocked);
    await expectError('DELETE', `/api/needs/${d.id}`, im, undefined, 403, null);
    await api('DELETE', `/api/needs/${d.id}`, admin, undefined, [204]);
    await expectError('GET', `/api/needs/${d.id}`, admin, undefined, 404, 'Need.NotFound');
    eq(sql1(`select count(*) from shared.audit_logs where entity_name='Need' and entity_id='${d.id}' and action=3`), '1', 'a Delete audit row');
  });

  await s.proof('6', 'the migration end state: NeedLines gone, legacy health ids kept, lending links cleared, one audit row per family', async () => {
    eq(sql1(`select to_regclass('ben."NeedLines"') is null`), 't', 'ben.NeedLines dropped');
    eq(sql1(`select count(*) from "__EFMigrationsHistory" where "MigrationId" like '%NwfN1%'`), '2', 'both migrations applied');
    eq(sql1(`select count(*) from inv."Lendings" where "NeedLineId" is not null`), '0', 'no lending names a need line');
    eq(sql1(`select count(*) from spn."Needs" where "NeedLineId" is not null`), '0', 'no sponsorship need names a line (Q2)');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name in ('FamilyIncomes','FamilyExpenses') and column_name='NeedLineId'`), '0', 'money lines have no need column (D26)');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name in ('FamilyIncomes','FamilyExpenses') and column_name='NeedId'`), '0', 'and no NeedId either');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name='Needs' and column_name in ('SourceExpenseLineId','CompletesSourceExpense')`), '2', 'the need carries its expense source (D27)');
    eq(sql1(`select count(*) from pg_indexes where schemaname='ben' and indexname='UX_FamilyExpenses_Line'`), '0', 'expense lines are not unique (D29)');
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name='Families' and column_name in ('WaitingLinesCount','OpenNeedsMonthlyCost')`), '0', 'old family figures dropped');
    log(`nwf 6: legacy sensitive ids ${sql1('select count(*) from ben."LegacySensitiveIds"')}; migration audit rows ${sql1(`select count(*) from shared.audit_logs where request_path='migration:NwfN1Needs'`)}; sensitive lendings ${sql1('select count(*) from inv."Lendings" where "PurposeIsSensitive"')}`);
    eq(sql1(`select count(*) from shared.audit_logs where request_path='migration:NwfN1Needs' and (new_values::text ilike '%طبي%' or new_values::text ~ '[0-9]')`), '0', 'the audit rows name no category and no count');
  });

  await s.proof('7', 'a death cancels the person\'s Draft needs («وفاة»); a merge moves Draft needs only', async () => {
    const a = await makeFamily('دمج أ');
    const b = await makeFamily('دمج ب', [['ابن', 'Son', 'Male'], ['زوجة', 'Wife', 'Female']]);
    const son = b.by('Son');
    const sonDraft = await create(b.id, { categoryId: leaf.medical, beneficiaryId: son.id, kind: 'Finance', amount: 50, accountId: account, expenseCategoryId: expense });
    await api('POST', `/api/families/${b.id}/beneficiaries/${son.id}/status`, admin, { status: 'Deceased', date: null, reason: 'KPROOF وفاة' }, [204]);
    eq(status(sonDraft.id), '3 | ∅ | وفاة', 'the dead person\'s Draft need is Cancelled «وفاة»');

    const draft = await issueNeed(b.id, stocked);
    const final = await financeNeed(b.id, 40);
    const ev = inject('NeedDocumentCompleted', docEvent([final.id], 'Expense', `KPROOF-EXP-M-${tag}`));
    await handled(ev, 'final before merge');
    await api('POST', `/api/families/${b.id}/merge`, admin, {
      intoFamilyId: a.id, relations: [{ beneficiaryId: b.head.id, relation: 'Brother' }, { beneficiaryId: b.by('Wife').id, relation: 'Other', relationOther: 'زوجة أخ' }],
      reasonKind: 'Other', reasonText: 'KPROOF-NWF دمج',
    }, [204]);
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${draft.id}'`), a.id, 'the Draft need moved to the target');
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${final.id}'`), b.id, 'the final need stays with the family it was finished for');
  });

  await s.proof('8', 'the waiting list need kind: Draft inventory needs that are «غير متاح» (N2: INeedSupplyReader), health-filtered', async () => {
    const waiting = (token) => api('GET', `/api/waiting-list?kind=need&searchText=${encodeURIComponent(`KPROOF-NWF أساسية ${tag}`)}`, token);
    const rows = await waiting(admin);
    log(`nwf 8: ${rows.length} rows [${rows.map((r) => r.needNumber).join(', ')}]`);
    ok(rows.some((r) => r.needId === ids.bare), 'the need with no stock anywhere is listed («غير متاح»)');
    ok(!rows.some((r) => r.needId === ids.issue), 'a need whose item is in stock is not');
    ok(Array.isArray(await waiting(sk)), 'the need kind answers without Health too');
    const counts = await api('GET', '/api/waiting-list/counts', admin);
    log(`nwf 8: counts ${JSON.stringify(counts)}`);
    eq(`${typeof counts.needs} ${counts.needs >= 1} ${counts.total === counts.families + counts.beneficiaries + counts.needs}`, 'number true true', 'counts carry the need kind in the total');
  });

  await s.proof('9', 'case figures (Q3): open count and open finance amount; null without Finance.Transactions.View', async () => {
    const c = await makeFamily('أرقام');
    await financeNeed(c.id, 100);
    await financeNeed(c.id, 250);
    await issueNeed(c.id, stocked);
    const x = await issueNeed(c.id, stocked);
    await api('POST', `/api/needs/${x.id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    const totals = (await api('GET', `/api/families/${c.id}`, admin)).totals;
    log(`nwf 9: totals ${JSON.stringify(totals)}`);
    eq(`${totals.totalNeedsCount} ${totals.openNeedsCount} ${totals.openFinanceAmount}`, '3 3 350', 'three open needs, 350 open finance');
    eq((await api('GET', `/api/families/${c.id}`, im)).totals.openFinanceAmount, null, 'null without Finance.Transactions.View');
    eq(sql1(`select "OpenNeedsCount" || ' ' || "OpenFinanceAmount"::numeric(12,0) from ben."Families" where "Id"='${c.id}'`), '3 350', 'stored figures');
  });

  await s.proof('10', 'the dossier prints the needs; the medical need is absent without Members.Health', async () => {
    const get = async (token, file) => {
      const r = await download(token, `/api/families/${main.id}/export?template=dossier&format=pdf`);
      eq(r.status, 200, `export ${file}`);
      writeFileSync(`${OUT}/${file}`, r.body);
      return pdfText(`${OUT}/${file}`);
    };
    const issueNumber = (await read(ids.issue)).need.number;
    const medNumber = (await read(ids.medical)).need.number;
    const full = await get(admin, 'dossier-admin.pdf');
    ok(full.includes(issueNumber) && full.includes(medNumber), 'both needs printed with Health');
    const exporter = await newUser(admin, 'nwfexport', ['Storekeeper']); // no Members.Health
    await grantPermission(admin, exporter, 'Inventory.Beneficiaries.Export');
    const plain = await get(await userToken(admin, exporter), 'dossier-nohealth.pdf');
    ok(plain.includes(issueNumber) && !plain.includes(medNumber), 'the medical need is absent without Health');
  });

  await s.proof('11', 'NeedDocumentCompleted is idempotent: replayed (processed reset, inbox rows deleted) - no second change', async () => {
    const n = await issueNeed(main.id, stocked);
    const ev = inject('NeedDocumentCompleted', docEvent([n.id], 'StockIssue', `KPROOF-ISS-${tag}`));
    log(`nwf 11: first ${await handled(ev, 'first')}`);
    const before = `${status(n.id)} / ${sql1(`select count(*) from shared.audit_logs where entity_id='${n.id}'`)} / ${sql1(`select "UpdatedAtUtc" from ben."Needs" where "Id"='${n.id}'`)}`;
    eq(status(n.id), `2 | KPROOF-ISS-${tag} | ∅`, 'Completed by the issue');
    sql(`update shared.outbox_messages set processed_utc = null where id = '${ev}'`);
    await handled(ev, 'replay 1');
    sql(`delete from shared.inbox_messages where event_id = '${ev}'`);
    sql(`update shared.outbox_messages set processed_utc = null where id = '${ev}'`);
    log(`nwf 11: replay 2 ${await handled(ev, 'replay 2')}`);
    eq(`${status(n.id)} / ${sql1(`select count(*) from shared.audit_logs where entity_id='${n.id}'`)} / ${sql1(`select "UpdatedAtUtc" from ben."Needs" where "Id"='${n.id}'`)}`, before, 'no second change');
    const unknown = inject('NeedDocumentCompleted', docEvent([sql1('select gen_random_uuid()')], 'StockIssue', `KPROOF-ISS-X-${tag}`));
    const r = await handled(unknown, 'unknown need');
    eq((r.split(' | ')[2] ?? '').trim(), '', 'an unknown need is logged and skipped, never an error');
  });

  await s.proof('12', 'Reversed before Completed ends as «معكوس»; the late Completed is skipped', async () => {
    const n = await financeNeed(main.id, 60);
    const doc = docEvent([n.id], 'Expense', `KPROOF-EXP-R-${tag}`);
    const rev = inject('NeedDocumentReversed', { ...doc, reversalNumber: `KPROOF-REV-${tag}`, reason: 'عكس' });
    log(`nwf 12: reversed ${await handled(rev, 'reversed')}`);
    eq(status(n.id), `4 | KPROOF-EXP-R-${tag} | KPROOF-REV-${tag} — عكس`, 'straight to Reversed, the document recorded');
    const late = inject('NeedDocumentCompleted', doc);
    const r = await handled(late, 'late completed');
    eq((r.split(' | ')[2] ?? '').trim(), '', 'the late Completed is handled without an error');
    eq(status(n.id).split(' | ')[0], '4', 'still Reversed');
    eq((await read(n.id)).need.status, 'Reversed', 'the API reads Reversed');
  });

  // A reader without Members.Health: sponsorship view, the family view (Storekeeper) and the audit log.
  const noHealth = async () => {
    if (ids.reader) return ids.reader;
    const u = await newUser(admin, 'nwfnohealth', ['Storekeeper']);
    await grantPermission(admin, u, 'Beneficiaries.Sponsorships.View');
    await grantPermission(admin, u, 'Identity.Audit.View');
    ids.reader = await userToken(admin, u);
    return ids.reader;
  };
  const auditRows = async (token, entityName, entityId) => {
    const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
    const page = await api('GET', `/api/audit?entityName=${entityName}&from=${today}&pageSize=200`, token);
    return (page.items ?? page).filter((r) => r.entityId === entityId);
  };

  await s.proof('13', 'SPN: a sponsorship need the migration marked sensitive shows «احتياج مخفي», no notes, no title match without Members.Health', async () => {
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`);
    const title = `KPROOF-NWF علاج كفالة ${tag}`;
    const created = await api('POST', `/api/spn/families/${main.id}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: title, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: sql1(`select (now() at time zone 'Africa/Cairo')::date`),
        endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: 'KPROOF ملاحظة طبية' },
      cost: { quantity: null, unitPrice: null, amount: 100 }, cashAlternative: null }, [201]);
    // Stands in for the migration's row (a sponsorship need tied to a medical line); proof 6 checks the migration itself.
    sql(`insert into ben."LegacySensitiveIds" ("Id") values ('${created.id}') on conflict do nothing`);
    const reader = await noHealth();
    const d = await api('GET', `/api/spn/needs/${created.id}`, reader);
    log(`nwf 13: reader sees «${d.need.titleAr}» notes ${d.notes}`);
    eq(`${d.need.titleAr} | ${d.notes}`, 'احتياج مخفي | null', 'detail: hidden title, notes null');
    const listed = (await api('GET', `/api/spn/needs?familyId=${main.id}`, reader)).find((n) => n.id === created.id);
    eq(listed?.titleAr, 'احتياج مخفي', 'list: hidden title');
    eq((await api('GET', `/api/spn/needs?search=${encodeURIComponent(title)}`, reader)).length, 0, 'search by the title finds nothing');
    eq((await api('GET', `/api/spn/needs?search=${encodeURIComponent(title)}`, admin)).length, 1, 'Admin (Health) finds it');
    const full = await api('GET', `/api/spn/needs/${created.id}`, admin);
    eq(`${full.need.titleAr} | ${full.notes}`, `${title} | KPROOF ملاحظة طبية`, 'Admin reads the real title and notes');
  });

  // ---------- N1b: expense lines → needs (D26-D29) ----------
  const expType = sql1(`select "Id" from ben."ExpenseTypes" where "IsActive" order by "SortOrder", "Id" limit 1`);
  const incType = sql1(`select "Id" from ben."IncomeTypes" where "IsActive" order by "SortOrder", "Id" limit 1`);
  const expenses = (fam, token = admin) => api('GET', `/api/families/${fam}/expenses`, token);
  const saveExpenses = (fam, lines, token = admin, expected = [200]) => api('PUT', `/api/families/${fam}/expenses`, token,
    { lines: lines.map((l) => ({ id: null, beneficiaryId: null, typeId: expType, note: null, ...l })) }, expected);
  const lineIds = async (fam) => (await expenses(fam)).lines.map((l) => l.id);
  const toNeeds = (fam, rows, token = admin, expected = [200]) => api('POST', `/api/families/${fam}/expenses/to-needs`, token, { lines: rows }, expected);
  const financeRow = (lineId, amount, afterConvert = 'Keep', o = {}) =>
    ({ expenseLineId: lineId, afterConvert, need: input({ categoryId: leaf.appliances, kind: 'Finance', amount, accountId: account, expenseCategoryId: expense, ...o }) });
  const source = (needId) => sql1(`select coalesce("SourceExpenseLineId"::text, 'null') || ' ' || "CompletesSourceExpense" from ben."Needs" where "Id"='${needId}'`);
  const lineStatus = (lineId) => sql1(`select "Status" || ' ' || coalesce("StatusDate"::text, 'null') from ben."FamilyExpenses" where "Id"='${lineId}'`);
  const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const totalExpenses = async (fam) => (await api('GET', `/api/families/${fam}`, admin)).totals.totalExpenses;

  await s.proof('14', 'deleting a medical need keeps its audit rows hidden; a legacy medical money line keeps its note hidden after a re-save', async () => {
    const med = await create(main.id, { categoryId: leaf.medical, beneficiaryId: main.head.id, kind: 'Finance', amount: 200, accountId: account,
      expenseCategoryId: expense, description: 'KPROOF علاج يحذف' });
    await api('DELETE', `/api/needs/${med.id}`, admin, undefined, [204]);
    eq(sql1(`select count(*) from ben."LegacySensitiveIds" where "Id" = '${med.id}'`), '1', 'the deleted medical need is kept as sensitive');
    const reader = await noHealth();
    const needAudit = await auditRows(reader, 'Need', med.id);
    ok(needAudit.length > 0 && needAudit.every((r) => r.redacted), `the deleted need's ${needAudit.length} audit rows are redacted`);

    // A pre-NWF line tied to a medical need line: the migration recorded its id (proof 6 checks the migration itself).
    const fam = await makeFamily('قديم');
    await api('PUT', `/api/families/${fam.id}/expenses`, admin,
      { lines: [{ id: null, beneficiaryId: fam.head.id, typeId: expType, amount: 200, note: 'KPROOF مرض مزمن' }] }, [200]);
    const line = sql1(`select "Id" from ben."FamilyExpenses" where "FamilyId"='${fam.id}'`);
    sql(`insert into ben."LegacySensitiveIds" ("Id") values ('${line}') on conflict do nothing`);
    let row = (await api('GET', `/api/families/${fam.id}/expenses`, reader)).lines.find((l) => l.id === line);
    eq(`${row?.note} ${row?.isRestricted}`, 'null true', 'the note is hidden without Health');
    eq((await api('GET', `/api/families/${fam.id}/expenses`, admin)).lines.find((l) => l.id === line)?.note, 'KPROOF مرض مزمن', 'Admin reads the note');
    await api('PUT', `/api/families/${fam.id}/expenses`, admin,
      { lines: [{ id: line, beneficiaryId: fam.head.id, typeId: expType, amount: 250, note: 'KPROOF مرض مزمن' }] }, [200]);
    row = (await api('GET', `/api/families/${fam.id}/expenses`, reader)).lines.find((l) => l.id === line);
    eq(`${row?.amount} ${row?.note} ${row?.isRestricted}`, '250 null true', 'same id after a Health user saves: the note stays hidden');
  });

  await s.proof('15', 'income has no need link and keeps its (person, type) uniqueness', async () => {
    eq(sql1(`select count(*) from information_schema.columns where table_schema='ben' and table_name='FamilyIncomes' and column_name in ('NeedId','NeedLineId')`), '0', 'no need column on income');
    const fam = await makeFamily('دخل');
    const line = { id: null, beneficiaryId: fam.head.id, typeId: incType, amount: 100, note: null };
    await api('PUT', `/api/families/${fam.id}/incomes`, admin, { lines: [line] }, [200]);
    const read1 = (await api('GET', `/api/families/${fam.id}/incomes`, admin)).lines[0];
    ok(!('needs' in read1) && !('status' in read1) && !('needId' in read1), 'an income line carries no need, status or needId');
    await expectError('PUT', `/api/families/${fam.id}/incomes`, admin, { lines: [line, { ...line, amount: 50 }] }, 400, 'FamilyMoney.LineDuplicate');
  });

  await s.proof('16', 'convert 3 expense lines in one call: three Draft needs, each with its source, listed under its line', async () => {
    const fam = await makeFamily('تحويل');
    ids.conv = fam;
    await saveExpenses(fam.id, [{ amount: 100, note: 'KPROOF إيجار' }, { amount: 200, note: 'KPROOF كهرباء' }, { amount: 300, note: 'KPROOF دواء' }]);
    const [a, b, c] = await lineIds(fam.id);
    const created = await toNeeds(fam.id, [financeRow(a, 100), financeRow(b, 200), financeRow(c, 300)]);
    eq(created.length, 3, 'three needs created');
    ok(created.every((n) => /^NED-\d{4}-\d{6}$/.test(n.number)), 'each has its own number');
    eq([a, b, c].map((l, i) => source(created[i].id)).join(','), `${a} false,${b} false,${c} false`, 'each need names its line (Keep: no completion)');
    const lines = (await expenses(fam.id)).lines;
    const under = lines.find((l) => l.id === a).needs;
    log(`nwf 16: under line ${JSON.stringify(under)}`);
    ok(!('hidden' in under[0]), 'no hidden flag on a visible need');
    eq(`${under.length} ${under[0].id} ${under[0].status} ${under[0].amount}`, `1 ${created[0].id} Draft 100`, 'the need is listed under its line');
    eq(lines.find((l) => l.id === a).status, 'Open', 'Keep leaves the line Open');
    const imUnder = (await expenses(fam.id, im)).lines.find((l) => l.id === a).needs[0];
    eq(`${imUnder.number} ${imUnder.amount}`, `${created[0].number} null`, 'the finance amount is null (never 0) without Finance.Transactions.View');
    eq((await read(created[0].id)).need.sourceExpenseLine?.id, a, 'the need read names its source line');
    ids.converted = { lines: [a, b, c], needs: created };
  });

  await s.proof('17', 'one invalid row creates nothing and names that row', async () => {
    const fam = ids.conv;
    await saveExpenses(fam.id, [...(await expenses(fam.id)).lines.map((l) => ({ id: l.id, amount: l.amount, note: l.note })), { amount: 40, note: 'KPROOF مواصلات' }]);
    const fresh = (await lineIds(fam.id)).find((l) => !ids.converted.lines.includes(l));
    const before = sql1(`select count(*) from ben."Needs" where "FamilyId"='${fam.id}'`);
    const bad = await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin,
      { lines: [financeRow(fresh, 40), financeRow(sql1('select gen_random_uuid()'), 10)] }, 404, 'FamilyMoney.LineNotFound');
    log(`nwf 17: rows ${JSON.stringify(bad.rows)}`);
    eq(JSON.stringify(bad.rows), '[{"index":1,"code":"FamilyMoney.LineNotFound"}]', 'the refused row is named');
    const other = await makeFamily('أخرى');
    await saveExpenses(other.id, [{ amount: 10 }]);
    const foreign = (await lineIds(other.id))[0];
    await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: [financeRow(foreign, 10)] }, 404, 'FamilyMoney.LineNotFound');
    await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: [financeRow(fresh, 40, 'Keep', { categoryId: ROOT.appliances })] }, 400, 'Need.CategoryNotSelectable');
    eq(sql1(`select count(*) from ben."Needs" where "FamilyId"='${fam.id}'`), before, 'nothing created');
    await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: Array.from({ length: 51 }, () => financeRow(sql1('select gen_random_uuid()'), 1)) }, 400, null);
    ids.fresh = fresh;
  });

  await s.proof('18', 'a line with a Draft need is refused (Expense.HasOpenNeed); allowed again after the need is cancelled', async () => {
    const fam = ids.conv;
    const [a] = ids.converted.lines;
    const first = ids.converted.needs[0];
    const r = await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: [financeRow(a, 100)] }, 409, 'Expense.HasOpenNeed');
    ok(r.detail.includes(first.number), 'the refusal names the Draft need');
    await api('POST', `/api/needs/${first.id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    const again = await toNeeds(fam.id, [financeRow(a, 100)]);
    eq(source(again[0].id), `${a} false`, 'converted again after the cancel');
    eq((await expenses(fam.id)).lines.find((l) => l.id === a).needs.length, 2, 'both needs listed under the line');
  });

  await s.proof('19', '«يُعلَّم مكتملًا الآن» completes the line and the expense total drops; reopen puts it back', async () => {
    const fam = ids.conv;
    const before = await totalExpenses(fam.id);
    const created = await toNeeds(fam.id, [financeRow(ids.fresh, 40, 'CompleteNow')]);
    eq(lineStatus(ids.fresh), `2 ${today()}`, 'the line is Completed today');
    eq(source(created[0].id), `${ids.fresh} false`, 'the need names its line, no completion pending');
    const after = await totalExpenses(fam.id);
    log(`nwf 19: total expenses ${before} -> ${after}`);
    eq(Number(before) - Number(after), 40, 'the family expense total dropped by the line');
    eq((await expenses(fam.id)).total, Number(after), 'the list total agrees');
    await api('POST', `/api/needs/${created[0].id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: [financeRow(ids.fresh, 40)] }, 409, 'Expense.LineNotOpen');
    await expectError('POST', `/api/families/${fam.id}/expenses/${ids.fresh}/complete`, admin, undefined, 409, 'Expense.LineNotOpen');
    const reopened = await api('POST', `/api/families/${fam.id}/expenses/${ids.fresh}/reopen`, admin, undefined, [200]);
    eq(`${reopened.totalExpenses} ${lineStatus(ids.fresh)}`, `${before} 1 null`, 'reopened: Open again, back in the total');
    await expectError('POST', `/api/families/${fam.id}/expenses/${ids.fresh}/reopen`, admin, undefined, 409, 'Expense.LineNotCompleted');
    await expectError('POST', `/api/families/${fam.id}/expenses/${ids.fresh}/complete`, sk, undefined, 403, null);
    const other = await makeFamily('أخرى 2');
    await expectError('POST', `/api/families/${other.id}/expenses/${ids.fresh}/complete`, admin, undefined, 404, 'FamilyMoney.LineNotFound');
    const done = await api('POST', `/api/families/${fam.id}/expenses/${ids.fresh}/complete`, admin, undefined, [200]);
    eq(`${Number(before) - Number(done.totalExpenses)} ${lineStatus(ids.fresh)}`, `40 2 ${today()}`, '«تعليم كمكتمل» from the line');
  });

  await s.proof('20', '«يكتمل عند اكتمال الاحتياج» completes the line when NeedDocumentCompleted is handled', async () => {
    const fam = ids.conv;
    const [, b] = ids.converted.lines;
    await api('POST', `/api/needs/${ids.converted.needs[1].id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    const [n] = await toNeeds(fam.id, [financeRow(b, 200, 'CompleteWithNeed')]);
    eq(`${source(n.id)} ${lineStatus(b)}`, `${b} true 1 null`, 'the line waits for the need');
    const ev = inject('NeedDocumentCompleted', docEvent([n.id], 'Expense', `KPROOF-EXP-L-${tag}`));
    log(`nwf 20: ${await handled(ev, 'complete with need')}`);
    eq(`${status(n.id).split(' | ')[0]} ${lineStatus(b)}`, `2 2 ${today()}`, 'need Completed and its line Completed');
    sql(`update shared.outbox_messages set processed_utc = null where id = '${ev}'`);
    const r = await handled(ev, 'replay');
    eq((r.split(' | ')[2] ?? '').trim(), '', 'a replay is no error');
    eq(lineStatus(b), `2 ${today()}`, 'and changes nothing');
  });

  await s.proof('21', 'two equal expense lines are allowed (D29)', async () => {
    const fam = await makeFamily('مكرر');
    const line = { beneficiaryId: fam.head.id, amount: 75, note: 'KPROOF' };
    await saveExpenses(fam.id, [line, line]);
    eq((await expenses(fam.id)).lines.length, 2, 'both lines saved');
    eq((await api('GET', `/api/families/${fam.id}`, admin)).totals.totalExpenses, 150, 'both count in the total');
  });

  await s.proof('22', 'deleting the line leaves the need with no source', async () => {
    const fam = await makeFamily('حذف بند');
    await saveExpenses(fam.id, [{ amount: 60 }, { amount: 70 }]);
    const [a, b] = await lineIds(fam.id);
    const [n] = await toNeeds(fam.id, [financeRow(a, 60)]);
    await saveExpenses(fam.id, [{ id: b, amount: 70 }]);
    eq(`${source(n.id)} ${status(n.id).split(' | ')[0]}`, 'null false 1', 'the need stays, Draft, with no source');
    eq((await read(n.id)).need.sourceExpenseLine, null, 'the read names no source');
  });

  await s.proof('23', 'the list save keeps a line\'s id and status; an id that is not this family\'s line is 404', async () => {
    const fam = await makeFamily('حفظ');
    await saveExpenses(fam.id, [{ amount: 90 }, { amount: 10 }]);
    const [a, b] = await lineIds(fam.id);
    await api('POST', `/api/families/${fam.id}/expenses/${a}/complete`, admin, undefined, [200]);
    await saveExpenses(fam.id, [{ id: a, amount: 95, note: 'KPROOF معدّل' }, { id: b, amount: 10 }]);
    const row = (await expenses(fam.id)).lines.find((l) => l.id === a);
    eq(`${row?.amount} ${row?.status} ${lineStatus(a)}`, `95 Completed 2 ${today()}`, 'same id, still Completed');
    eq((await api('GET', `/api/families/${fam.id}`, admin)).totals.totalExpenses, 10, 'a completed line stays out of the total');
    // Security review: a write's totals hide the open finance amount without Finance.Transactions.View, like the reads.
    await toNeeds(fam.id, [financeRow(b, 10)]);
    const imSave = await api('PUT', `/api/families/${fam.id}/expenses`, im, { lines: [{ id: a, beneficiaryId: null, typeId: expType, amount: 95, note: 'KPROOF معدّل' }, { id: b, beneficiaryId: null, typeId: expType, amount: 10, note: null }] }, [200]);
    const imReopen = await api('POST', `/api/families/${fam.id}/expenses/${a}/reopen`, im, undefined, [200]);
    const adminDone = await api('POST', `/api/families/${fam.id}/expenses/${a}/complete`, admin, undefined, [200]);
    eq(`${imSave.openFinanceAmount} ${imReopen.openFinanceAmount} ${adminDone.openFinanceAmount}`, 'null null 10', 'write totals: null without Finance.Transactions.View');
    const other = await makeFamily('أخرى 3');
    await saveExpenses(other.id, [{ amount: 5 }]);
    const foreign = (await lineIds(other.id))[0];
    await expectError('PUT', `/api/families/${fam.id}/expenses`, admin, { lines: [{ id: foreign, beneficiaryId: null, typeId: expType, amount: 1, note: null }] }, 404, 'FamilyMoney.LineNotFound');
    const income = sql1(`select gen_random_uuid()`);
    await expectError('PUT', `/api/families/${fam.id}/expenses`, admin, { lines: [{ id: income, beneficiaryId: null, typeId: expType, amount: 1, note: null }] }, 404, 'FamilyMoney.LineNotFound');
    eq(sql1(`select "Amount"::numeric(12,0) from ben."FamilyExpenses" where "Id"='${foreign}'`), '5', 'the other family\'s line is untouched');
  });

  await s.proof('24', 'a medical need is left out under its line without Members.Health; converting again names no need', async () => {
    const fam = await makeFamily('مخفي');
    await saveExpenses(fam.id, [{ beneficiaryId: fam.head.id, amount: 120 }]);
    const [line] = await lineIds(fam.id);
    const [med] = await toNeeds(fam.id, [financeRow(line, 120, 'Keep', { categoryId: leaf.medical, beneficiaryId: fam.head.id, description: 'KPROOF علاج' })]);
    const reader = await noHealth();
    const under = (await expenses(fam.id, reader)).lines.find((l) => l.id === line).needs;
    log(`nwf 24: reader sees ${JSON.stringify(under)}`);
    eq(JSON.stringify(under ?? []), '[]', 'nothing under the line, not even a hidden marker');
    eq((await expenses(fam.id, admin)).lines.find((l) => l.id === line).needs[0].number, med.number, 'Admin (Health) sees the need');
    const u = await newUser(admin, 'nwfupdnohealth', ['Storekeeper']);
    await grantPermission(admin, u, 'Inventory.Beneficiaries.Update');
    const updater = await userToken(admin, u);
    const r = await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, updater, { lines: [financeRow(line, 120)] }, 409, 'Expense.CannotConvert');
    ok(!r.detail.includes(med.number) && !r.detail.includes('احتياج'), 'the refusal names no need');
    await expectError('POST', `/api/families/${fam.id}/expenses/to-needs`, admin, { lines: [financeRow(line, 120)] }, 409, 'Expense.HasOpenNeed');
  });


  // Review fix 2: a psql session takes the family's advisory key (FamilyLinkLock.KeyFor: tag 0x424C, then the Guid's last
  // 6 bytes), moves the need to another family by a raw UPDATE (KPROOF data, dev database), and commits only once someone
  // waits on that key - so the waiter read the old family before the move and wakes up after it.
  const familyKey = (id) => (0x424Cn << 48n) | BigInt(`0x${id.replace(/-/g, '').slice(20)}`);
  const waiters = (key) => `select count(*) from pg_locks where locktype='advisory' and ((classid::bigint << 32) | objid::bigint) = ${key}`;
  const moveUnderKey = async (needId, fromFamily, toFamily) => {
    const key = familyKey(fromFamily);
    const q = `begin; select pg_advisory_xact_lock(${key}); update ben."Needs" set "FamilyId"='${toFamily}' where "Id"='${needId}';
      do $w$ declare i int := 0; begin
        while i < 900 and not exists (${waiters(key)} and not granted having count(*) > 0) loop perform pg_sleep(0.2); i := i + 1; end loop;
      end $w$; commit;`;
    const args = ['-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-Atc', q];
    const holder = psqlSpawn(args);
    const done = new Promise((resolve) => holder.on('exit', resolve));
    await waitFor(() => sql1(`${waiters(key)} and granted`) !== '0', 'the holder has the family key', 20000);
    return { done }; // wrapped: an async function returning the promise itself would wait for the holder to exit
  };

  await s.proof('25', 'a need moved with its person is edited under the new family; one moved while the edit waited is 409 Need.Moved', async () => {
    const fam = await makeFamily('نقل', [['ابن', 'Son', 'Male']]);
    const son = fam.by('Son');
    // A person's need (appliances are family-level only, Need.TargetFamilyOnly): a medical finance need, as in 7.
    const personNeed = (amount) => ({ categoryId: leaf.medical, beneficiaryId: son.id, kind: 'Finance', amount, accountId: account, expenseCategoryId: expense });
    const n = await create(fam.id, personNeed(50));
    const move = await api('POST', `/api/families/${fam.id}/members/move`, admin, {
      beneficiaryIds: [son.id], target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-NWF منقولة ${tag}`, caseTypeIds: [caseType], headMemberId: son.id } },
      relations: [], sourceNewHeadId: null, sourceRelations: null, reasonKind: 'Marriage', reasonText: 'KPROOF-NWF نقل' }, [200]);
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${n.id}'`), move.targetFamilyId, 'the Draft need moved with its person');
    await api('PUT', `/api/needs/${n.id}`, admin, input(personNeed(70)), [204]);
    eq(sql1(`select "Amount"::int || ' | ' || "FamilyId" from ben."Needs" where "Id"='${n.id}'`), `70 | ${move.targetFamilyId}`, 'edited under the new family');

    const other = await makeFamily('نقل أثناء الانتظار');
    const m = await issueNeed(fam.id, stocked);
    const held = await moveUnderKey(m.id, fam.id, other.id);
    const started = Date.now();
    const r = await expectError('PUT', `/api/needs/${m.id}`, admin, input({ categoryId: leaf.appliances, itemId: stocked, quantity: 4 }), 409, 'Need.Moved');
    log(`nwf 25: holder exit ${await held.done}; edit waited ${Date.now() - started} ms -> 409 ${r.code ?? r.title}: ${r.detail}`);
    ok(r.detail.includes('نُقل هذا الاحتياج'), 'the Arabic text');
    eq(sql1(`select "Quantity"::int || ' | ' || "FamilyId" from ben."Needs" where "Id"='${m.id}'`), `2 | ${other.id}`, 'nothing changed');
  });

  await s.proof('26', 'a need event whose need moved under a held family key is retried, then completes the need under its new family', async () => {
    const from = await makeFamily('حدث قبل');
    const to = await makeFamily('حدث بعد');
    const n = await issueNeed(from.id, stocked);
    const held = await moveUnderKey(n.id, from.id, to.id);
    const ev = inject('NeedDocumentCompleted', docEvent([n.id], 'StockIssue', `KPROOF-ISS-MV-${tag}`));
    log(`nwf 26: holder exit ${await held.done} (it commits once the handler waits on the old family's key)`);
    const r = await waitFor(() => {
      const row = sql1(`select coalesce(processed_utc::text, 'null') || ' | ' || attempts || ' | ' || coalesce(error, '') from shared.outbox_messages where id='${ev}'`);
      return row && !row.startsWith('null') ? row : null;
    }, 'the retried event processed', 300000);
    log(`nwf 26: outbox ${r}`);
    eq(r.split(' | ')[1], '1', 'one failed delivery first (rolled back), then the retry');
    ok((r.split(' | ')[2] ?? '').includes('moved to another family'), 'the first delivery failed as NeedMovedRetryException');
    eq(`${status(n.id)} | ${sql1(`select "FamilyId" from ben."Needs" where "Id"='${n.id}'`)}`, `2 | KPROOF-ISS-MV-${tag} | ∅ | ${to.id}`, 'Completed under its new family');
  });
  await fresh();
  // ======================= N2: Inventory makes documents from needs (07 N2, renumbered 27-40) =======================
  const ROUTE = { issue: 'stock-issues', lend: 'lendings', buy: 'purchase-orders' };
  const timings = [];
  const press = async (kind, needIds, token = admin, expected = [200]) => {
    const started = Date.now();
    const r = await api('POST', `/api/inventory/${ROUTE[kind]}/from-needs`, token, { needIds }, expected);
    const ms = Date.now() - started;
    if (r?.made) timings.push({ kind, ms, docs: r.made.length });
    log(`nwf press ${kind} [${needIds.length}] ${ms} ms -> made ${JSON.stringify(r?.made?.map((d) => `${d.docType} ${d.number} ${d.status} x${d.needIds.length}`) ?? [])} refused ${JSON.stringify(r?.refused?.map((x) => `${x.number ?? '∅'} ${x.code}`) ?? [])}`);
    return r;
  };
  const needStatus = (id) => sql1(`select "Status" from ben."Needs" where "Id"='${id}'`);
  const becomes = (id, want, label) => waitFor(() => (needStatus(id) === String(want) ? want : null), label);
  const free = (item, wh) => sql1(`select coalesce(sum("ActualQty"), 0)::numeric(18,3) from inv."StockBalances" where "ItemId"='${item}'${wh ? ` and "WarehouseId"='${wh}'` : ''}`);
  const tagsOf = async (id, token = admin) => (await read(id, token)).need.tags;
  const setSetting = (key, value) => api('PUT', `/api/inventory/settings/${key}`, admin, { value }, [204]);
  const lendingDetail = (id) => api('GET', `/api/inventory/lendings/${id}`, admin);
  const returnItems = (lending, items) => api('POST', `/api/inventory/lendings/${lending}/returns`, admin, {
    returnedOn: sql1(`select (now() at time zone 'Africa/Cairo')::date`), returnedByName: 'KPROOF-NWF مستلم', warehouseId: f.ids.main, notes: null,
    lines: items.map((i) => ({ lendingItemId: i.id, conditionIn: 'Good', outcome: 'ToStock', note: null })),
  }, [201]);
  const registerUnits = (item, count) => api('POST', '/api/inventory/lendable-units/register', admin, {
    productId: item, warehouseId: f.ids.main, count, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 100,
  });
  // A caller with exactly these grants (no role): the press permission and Inventory.Beneficiaries.View unless told not to.
  const caller = async (label, perms) => {
    const u = await newUser(admin, label, []);
    for (const p of perms) await grantPermission(admin, u, p);
    return userToken(admin, u);
  };
  const n2 = await makeFamily('تنفيذ', [['ابن', 'Son', 'Male']]);

  await s.proof('27', '«تنفيذ» issue: one call creates and submits the issue, stock moves, the need is Completed, no Draft is left', async () => {
    const item = await f.product('NWF27');
    await f.receipt(f.ids.main, [[item, 6, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 4 });
    const before = free(item, f.ids.main);
    const r = await press('issue', [need.id]);
    eq(`${r.made.length} ${r.refused.length}`, '1 0', 'one document, nothing refused');
    const doc = r.made[0];
    eq(`${doc.docType} ${doc.status} ${doc.needIds.join()}`, `StockIssue Submitted ${need.id}`, 'a submitted stock issue for the need');
    eq(sql1(`select l."NeedId" || ' ' || l."Qty"::numeric(18,0) from inv."StockDocumentItems" l where l."DocumentId"='${doc.id}'`), `${need.id} 4`, 'its line names the need');
    eq(`${before} -> ${free(item, f.ids.main)}`, '6.000 -> 2.000', 'stock left the warehouse');
    await becomes(need.id, 2, 'the need Completed by NeedDocumentCompleted');
    eq(status(need.id), `2 | ${doc.number} | ∅`, 'Completed by the issue');
    eq(sql1(`select count(*) from inv."StockDocuments" d join inv."StockDocumentItems" l on l."DocumentId"=d."Id" where l."NeedId"='${need.id}' and d."Status"=1`), '0', 'no Draft is left behind');
    eq(sql1(`select count(*) from shared.audit_logs where entity_name='StockDocument' and entity_id='${doc.id}'`) !== '0', true, 'the document has its audit row');
  });

  await s.proof('28', 'one issue per (family, warehouse) for many needs; a need short in its own warehouse splits over the others, fullest first', async () => {
    const item = await f.product('NWF28');
    await f.receipt(f.ids.main, [[item, 5, 10]]);
    await f.receipt(f.ids.store, [[item, 7, 10]]);
    const fam2 = await makeFamily('تنفيذ ثانية');
    const a = await issueNeed(n2.id, item, { quantity: 1, warehouseId: f.ids.main });
    const b = await issueNeed(n2.id, item, { quantity: 2, warehouseId: f.ids.main });
    const c = await issueNeed(fam2.id, item, { quantity: 1, warehouseId: f.ids.main });
    const r = await press('issue', [a.id, b.id, c.id]);
    eq(r.made.length, 2, 'two issues: one per family');
    const own = r.made.find((d) => d.needIds.includes(a.id));
    eq(`${own.needIds.length} ${own.needIds.includes(b.id)}`, '2 true', 'the two needs of one family share an issue');
    const big = await issueNeed(n2.id, item, { quantity: 6, warehouseId: f.ids.main }); // main has 1 left, the store 7
    const split = await press('issue', [big.id]);
    eq(split.made.length, 2, 'split into two issues (one per warehouse)');
    const lines = sql(`select d."SourceWarehouseId" || ' ' || l."Qty"::numeric(18,0) from inv."StockDocumentItems" l join inv."StockDocuments" d on d."Id"=l."DocumentId" where l."NeedId"='${big.id}' order by l."Qty"`).split('\n');
    eq(lines.join(' | '), `${f.ids.main} 1 | ${f.ids.store} 5`, 'its own warehouse first, the rest from the other');
    await becomes(big.id, 2, 'the split need Completed');
  });

  await s.proof('29', '«غير متاح» and «بيانات ناقصة» are refused per need (extensions.free, the missing fields); a valid need in the same call still runs', async () => {
    const item = await f.product('NWF29');
    await f.receipt(f.ids.main, [[item, 3, 10]]);
    const short = await issueNeed(n2.id, item, { quantity: 9 });
    const incomplete = await issueNeed(n2.id, empty); // no warehouse: «بيانات ناقصة»
    const fine = await issueNeed(n2.id, item, { quantity: 1 });
    const r = await press('issue', [short.id, incomplete.id, fine.id]);
    const by = (id) => r.refused.find((x) => x.needId === id);
    eq(`${by(short.id)?.code} ${by(short.id)?.extensions?.free}`, 'Need.NotAvailable 3', 'not enough: Need.NotAvailable, free = 3');
    ok(by(short.id).detail.includes('(3)'), `Arabic detail names the free quantity: ${by(short.id).detail}`);
    eq(by(incomplete.id)?.code, 'Need.Incomplete', 'incomplete: Need.Incomplete');
    ok(by(incomplete.id).detail.includes(sql1(`select "Number" from ben."Needs" where "Id"='${incomplete.id}'`)), 'the detail names the need');
    eq(`${r.made.length} ${r.made[0]?.needIds.join()}`, `1 ${fine.id}`, 'the valid need made its issue');
    eq(`${needStatus(short.id)} ${needStatus(incomplete.id)}`, '1 1', 'the refused needs stay Draft');
    ok((await tagsOf(short.id)).includes('Unavailable'), 'the short need reads «غير متاح»');
  });

  await s.proof('68', 'the default warehouse and account: set in the settings, they fill every new need; without Finance.Transactions.View the account is shown but not changeable; neither can be switched off', async () => {
    const [WH, ACC] = ['/api/inventory/settings/Inventory.DefaultWarehouseId', '/api/finance/settings/Finance.Needs.DefaultAccountId'];
    const set = (path, value) => api('PUT', path, admin, { value }, [204]);
    const field = (id, name) => sql1(`select "${name}" from ben."Needs" where "Id"='${id}'`);
    const money = (o, token, expected) => create(n2.id, { categoryId: leaf.appliances, kind: 'Finance', amount: 40, expenseCategoryId: expense, ...o }, token, expected);
    const other = (await api('POST', '/api/finance/accounts', admin, {
      nameAr: `KPROOF-NWF حساب ثان ${tag}`, type: 'Cash', fundId: sql1(`select "FundId" from fin."FinancialAccounts" where "Id"='${account}'`),
      bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance: 0, openingDate: today(), notes: null,
    }, [201])).id;
    try {
      await expectError('PUT', WH, admin, { value: sql1('select gen_random_uuid()') }, 400, 'Setting.InvalidValue');
      await expectError('PUT', WH, admin, { value: 'x' }, 400, 'Setting.InvalidValue');
      await expectError('PUT', ACC, admin, { value: sql1('select gen_random_uuid()') }, 400, null);
      await set(WH, f.ids.store);
      await set(ACC, account);
      const d = await api('GET', '/api/needs/defaults', im);
      eq(`${d.warehouseId} ${d.accountId}`, `${f.ids.store} ${account}`, 'the form reads both without Finance.Transactions.View');
      ok(d.warehouseNameAr && d.accountNameAr && d.expenseCategoryNameAr && Object.keys(d).length === 6, 'names only, no balance');

      eq(field((await issueNeed(n2.id, empty)).id, 'WarehouseId'), f.ids.store, 'an item with no stock still gets the default warehouse');
      const item = await f.product('NWF68');
      await f.receipt(f.ids.main, [[item, 3, 10]]);
      const need = await issueNeed(n2.id, item, { quantity: 2 });
      eq(field(need.id, 'WarehouseId'), f.ids.store, 'the default wins over the warehouse that holds the stock');
      eq((await press('issue', [need.id])).made.length, 1, 'the press takes it from the warehouse that has it');
      await becomes(need.id, 2, 'Completed');
      eq(field((await issueNeed(n2.id, item, { warehouseId: f.ids.main })).id, 'WarehouseId'), f.ids.main, 'a chosen warehouse is kept');

      const plain = await money({ expenseCategoryId: null }, im);
      eq(field(plain.id, 'ExpenseCategoryId'), d.expenseCategoryId, 'the seeded expense category is filled too');
      eq(`${field(plain.id, 'AccountId')} ${(await read(plain.id)).need.missing.length}`, `${account} 0`, 'recorded without the Finance permission: default account, nothing missing');
      eq(field((await money({ accountId: account }, im)).id, 'AccountId'), account, 'the shown default may be sent back');
      await expectError('POST', `/api/families/${n2.id}/needs`, im, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 40, accountId: other }), 404, 'Need.AccountNotFound');
      const chosen = await money({ accountId: other });
      eq(field(chosen.id, 'AccountId'), other, 'an account chosen with the permission is kept');
      const edit = (accountId, token, expected) => api('PUT', `/api/needs/${chosen.id}`, token, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 40, expenseCategoryId: expense, accountId }), expected);
      await edit(null, im, [204]);
      eq(field(chosen.id, 'AccountId'), other, 'an edit without the permission never changes the account');
      await expectError('PUT', `/api/needs/${chosen.id}`, im, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 40, expenseCategoryId: expense, accountId: account }), 404, 'Need.AccountNotFound');

      await expectError('PUT', `/api/inventory/warehouses/${f.ids.store}/active`, admin, { isActive: false }, 409, 'Warehouse.NeedsDefault');
      await expectError('POST', `/api/finance/accounts/${account}/status`, admin, { isActive: false }, 409, 'Finance.AccountNeedsDefault');

      await set(ACC, '(none)');
      await edit(null, admin, [204]);
      ok(!field(chosen.id, 'AccountId'), 'with no default, a caller who may choose can empty the account');
    } finally {
      await set(WH, '(none)');
      await set(ACC, '(none)');
    }
  });

  await s.proof('30', 'stock taken by another Draft issue first: nothing is created and the need stays Draft', async () => {
    const item = await f.product('NWF30');
    await f.receipt(f.ids.main, [[item, 3, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 3 });
    ok((await tagsOf(need.id)).includes('Available'), 'available before');
    await f.familyIssue(n2.id, [[item, 1]], { submit: false }); // a hand-made Draft issue holds 1 (free = actual − Draft issues)
    const r = await press('issue', [need.id]);
    eq(`${r.made.length} ${r.refused[0]?.code} ${r.refused[0]?.extensions?.free}`, '0 Need.NotAvailable 2', 'refused with free = 2');
    eq(sql1(`select count(*) from inv."StockDocumentItems" where "NeedId"='${need.id}'`), '0', 'no document line was created');
    eq(needStatus(need.id), '1', 'still Draft');
  });

  await s.proof('31', 'without StockEntries.Submit the press makes a Draft («بانتظار الإكمال»); a Submit user finishes it in Inventory → Completed (D16, D24)', async () => {
    const item = await f.product('NWF31');
    await f.receipt(f.ids.main, [[item, 4, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 2 });
    const creator = await caller('nwfcreate', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    const r = await press('issue', [need.id], creator);
    eq(`${r.made[0]?.status}`, 'Draft', 'a Draft issue');
    const tags = await tagsOf(need.id);
    ok(tags.includes('AwaitingCompletion') && !tags.includes('Available'), `«بانتظار الإكمال», not «متاح» [${tags}]`);
    const again = await press('issue', [need.id]);
    eq(again.refused[0]?.code, 'Need.HasLiveDocument', 'a second press is refused while the Draft waits');
    ok(again.refused[0].detail.includes(r.made[0].number), 'naming the Draft');
    await api('POST', `/api/inventory/stock-issues/${r.made[0].id}/submit`, admin, {});
    await becomes(need.id, 2, 'Completed once Inventory submits the Draft');
    eq(status(need.id), `2 | ${r.made[0].number} | ∅`, 'by that issue');

    const noView = await caller('nwfnoview', ['Inventory.StockEntries.Create']);
    await expectError('POST', '/api/inventory/stock-issues/from-needs', noView, { needIds: [need.id] }, 403, 'Need.ViewRequired');
    await expectError('POST', '/api/inventory/stock-issues/from-needs', f.tokens.hr, { needIds: [need.id] }, 403, null);
  });

  await s.proof('32', 'with Inventory.RequireDistributionProof on, the press makes a Draft (O2)', async () => {
    const item = await f.product('NWF32');
    await f.receipt(f.ids.main, [[item, 2, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 1 });
    const was = sql1(`select coalesce((select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'), 'false')`);
    await setSetting('Inventory.RequireDistributionProof', 'true');
    try {
      const r = await press('issue', [need.id]);
      eq(r.made[0]?.status, 'Draft', 'Draft, awaiting the proof');
      ok((await tagsOf(need.id)).includes('AwaitingCompletion'), '«بانتظار الإكمال»');
    } finally {
      await setSetting('Inventory.RequireDistributionProof', was);
    }
  });

  await s.proof('33', 'cancelling the submitted issue reverses the need («معكوس»)', async () => {
    const item = await f.product('NWF33');
    await f.receipt(f.ids.main, [[item, 2, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 2 });
    const r = await press('issue', [need.id]);
    await becomes(need.id, 2, 'Completed');
    await f.cancelEntry(r.made[0].id);
    await becomes(need.id, 4, 'Reversed by NeedDocumentReversed');
    eq(free(item, f.ids.main), '2.000', 'the stock came back');
  });

  await s.proof('34', 'two identical presses at once: one makes the issue, the other is refused; one document, zero 40P01', async () => {
    const item = await f.product('NWF34');
    await f.receipt(f.ids.main, [[item, 10, 10]]);
    const needs = [await issueNeed(n2.id, item, { quantity: 1 }), await issueNeed(n2.id, item, { quantity: 1 })].map((n) => n.id);
    const deadlocks = () => Number(sql1(`select deadlocks from pg_stat_database where datname = current_database()`));
    const d0 = deadlocks();
    const both = await Promise.all([1, 2, 3].map(() => attempt('POST', '/api/inventory/stock-issues/from-needs', admin, { needIds: needs })));
    log(`nwf 34: ${both.map((b) => `${b.status} made ${b.data?.made?.length} refused ${b.data?.refused?.map((x) => x.code)}`).join(' / ')}`);
    ok(both.every((b) => b.status === 200), 'every press answers 200');
    eq(both.filter((b) => b.data.made.length === 1).length, 1, 'exactly one press made a document');
    ok(both.filter((b) => b.data.made.length === 0).every((b) => b.data.refused.length === 2
      && b.data.refused.every((x) => ['Need.HasLiveDocument', 'Need.NotDraft'].includes(x.code))), 'the others refused both needs');
    eq(sql1(`select count(distinct "DocumentId") from inv."StockDocumentItems" where "NeedId" in ('${needs.join("','")}')`), '1', 'one document in the database');
    eq(deadlocks() - d0, 0, 'zero deadlocks (40P01)');
  });

  await s.proof('35', '«تنفيذ» lending: handed over in the press → Completed; a partial return reads «مرتجع جزئيًا»; the full return → «مُعاد»', async () => {
    await registerUnits(lendable, 3);
    const one = await create(n2.id, { categoryId: leaf.appliances, itemId: lendable, quantity: 1 });
    const r = await press('lend', [one.id]);
    eq(`${r.made[0]?.docType} ${r.made[0]?.status}`, 'Lending Active', 'an active lending');
    eq(sql1(`select "NeedId" from inv."Lendings" where "Id"='${r.made[0].id}'`), one.id, 'the lending names the need');
    await becomes(one.id, 2, 'Completed by LendingHandedOver');
    const two = await create(n2.id, { categoryId: leaf.appliances, itemId: lendable, quantity: 2 });
    const r2 = await press('lend', [two.id]);
    await becomes(two.id, 2, 'the two-unit need Completed');
    const items = (await lendingDetail(r2.made[0].id)).items;
    eq(items.length, 2, 'two units handed over');
    await returnItems(r2.made[0].id, [items[0]]);
    ok((await tagsOf(two.id)).includes('PartlyReturned'), '«مرتجع جزئيًا» after one of two');
    eq(needStatus(two.id), '2', 'still Completed');
    await returnItems(r2.made[0].id, [items[1]]);
    await becomes(two.id, 5, 'Returned once every unit is back');
    const again = await press('lend', [one.id]);
    eq(again.refused[0]?.code, 'Need.NotDraft', 'a Completed need is not lent twice');
  });

  await s.proof('36', '«شراء»: one Draft PO per warehouse for the summed missing quantity (O1 default main warehouse), need rows written; after the receipt the need reads «متاح»', async () => {
    const item = await f.product('NWF36');
    await f.receipt(f.ids.main, [[item, 2, 10]]);
    const x = await issueNeed(n2.id, item, { quantity: 3, warehouseId: f.ids.main });
    const y = await issueNeed(n2.id, item, { quantity: 4, warehouseId: f.ids.main });
    const noWh = await issueNeed(n2.id, empty, { quantity: 2 }); // no stock anywhere: warehouse empty → O1
    const r = await press('buy', [x.id, y.id, noWh.id]);
    const o1Default = sql1(`select "Id" from inv."Warehouses" where "IsActive" and not "IsKitchenStore" and "WarehouseType"=1 order by "Code", "Id" limit 1`);
    eq(r.made.length, o1Default === f.ids.main ? 1 : 2, 'one PO per warehouse');
    const po = r.made.find((d) => d.needIds.includes(x.id));
    eq(`${po.docType} ${po.status}`, 'PurchaseOrder Draft', 'a Draft PO');
    eq(sql1(`select "Source" || ' ' || "SupplierId" from inv."PurchaseOrders" where "Id"='${po.id}'`), '7 019ad5c0-0000-7000-8000-00000000a551', 'source Needs, supplier «الجمعية»');
    // missing = 3 + 4 − 2 free = 5, given out by need number: x (older) gets 3 − 2 = 1, y gets 4
    eq(sql(`select pn."NeedId" || ' ' || pn."Quantity"::numeric(18,0) from inv."PurchaseOrderNeeds" pn join inv."PurchaseOrderLines" l on l."Id"=pn."PurchaseOrderLineId" where l."PurchaseOrderId"='${po.id}' and l."ItemId"='${item}' order by pn."Quantity"`).split('\n').join(' | '),
      `${x.id} 1 | ${y.id} 4`, 'need rows: the missing quantity per need');
    eq(sql1(`select "Quantity"::numeric(18,0) from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po.id}' and "ItemId"='${item}'`), '5', 'one line for the summed missing quantity');
    const o1 = r.made.find((d) => d.needIds.includes(noWh.id));
    eq(sql1(`select "WarehouseId" from inv."PurchaseOrders" where "Id"='${o1.id}'`), o1Default, 'the need with no warehouse is bought into the default main warehouse (O1: active, not a kitchen store, first by code)');
    eq(sql1(`select "WarehouseId" is null from ben."Needs" where "Id"='${noWh.id}'`), 't', 'its own warehouse stays empty');
    ok((await tagsOf(x.id)).includes('Buying'), '«قيد الشراء»');
    const twice = await press('buy', [x.id]);
    eq(twice.refused[0]?.code, 'Need.OnOpenOrder', 'a need already on an open PO is refused');
    const line = sql1(`select "Id" from inv."PurchaseOrderLines" where "PurchaseOrderId"='${po.id}' and "ItemId"='${item}'`);
    await expectError('DELETE', `/api/inventory/purchase-orders/lines/${line}`, admin, undefined, 409, 'PurchaseOrder.LineHasNeeds');
    await api('PUT', `/api/inventory/purchase-orders/${po.id}/send`, admin, undefined, [204]);
    await f.receipt(f.ids.main, [[item, 5, 10]], { purchaseOrderId: po.id, supplierId: '019ad5c0-0000-7000-8000-00000000a551' });
    const tags = await tagsOf(x.id);
    ok(tags.includes('Available') && !tags.includes('Buying'), `«متاح» after the receipt [${tags}]`);
  });

  await s.proof('37', 'delete of a linked need → Need.InUse naming the document (N1 proof 5, other half)', async () => {
    const item = await f.product('NWF37');
    await f.receipt(f.ids.main, [[item, 1, 10]]);
    const need = await issueNeed(n2.id, item, { quantity: 1 });
    const r = await press('issue', [need.id]);
    const e = await expectError('DELETE', `/api/needs/${need.id}`, admin, undefined, 409, 'Need.InUse');
    ok(e.detail.includes(r.made[0].number), `names ${r.made[0].number}: ${e.detail}`);
  });

  await s.proof('38', 'a health-hidden need is refused as Need.NotFound with no number on every press; the caller learns nothing', async () => {
    const item = await f.product('NWF38');
    await f.receipt(f.ids.main, [[item, 2, 10]]);
    const med = await create(n2.id, { categoryId: leaf.medical, beneficiaryId: n2.head.id, itemId: item, quantity: 1 });
    const random = sql1('select gen_random_uuid()');
    for (const kind of ['issue', 'lend', 'buy']) {
      const r = await press(kind, [med.id, random], sk);
      eq(r.made.length, 0, `${kind}: nothing made`);
      const hidden = r.refused.find((x) => x.needId === med.id);
      const unknown = r.refused.find((x) => x.needId === random);
      eq(`${hidden?.code} ${hidden?.number} | ${unknown?.code} ${unknown?.number}`, 'Need.NotFound null | Need.NotFound null', `${kind}: hidden = unknown`);
      eq(hidden.detail, unknown.detail, `${kind}: the same text`);
    }
    eq(needStatus(med.id), '1', 'untouched');
    const r = await press('issue', [med.id]); // with Health
    eq(r.made.length, 1, 'with Members.Health the press runs');
    const notes = sql1(`select coalesce("Notes", '∅') from inv."StockDocuments" where "Id"='${r.made[0].id}'`);
    ok(!notes.includes(sql1(`select "Number" from ben."Needs" where "Id"='${med.id}'`)), `the issue's notes never name the medical need (${notes})`);
  });

  await s.proof('39', 'input bars: 201 needIds → 400 (Arabic), duplicates → 400; a kitchen store or an inactive warehouse is never used (O3)', async () => {
    const many = Array.from({ length: 201 }, () => sql1('select gen_random_uuid()'));
    const e = await expectError('POST', '/api/inventory/stock-issues/from-needs', admin, { needIds: many }, 400, null);
    ok(JSON.stringify(e).includes('مئتا احتياج'), 'the Arabic message');
    await expectError('POST', '/api/inventory/lendings/from-needs', admin, { needIds: [many[0], many[0]] }, 400, null);
    await expectError('POST', '/api/inventory/purchase-orders/from-needs', admin, { needIds: [] }, 400, null);
    const item = await f.product('NWF39');
    const kitchenStore = sql1(`select "Id" from inv."Warehouses" where "IsActive" and "IsKitchenStore" order by "Code" limit 1`);
    if (kitchenStore) await f.receipt(kitchenStore, [[item, 9, 10]]).catch((e) => log(`nwf 39: no kitchen-store receipt (${e.message})`));
    const inactive = (await api('POST', '/api/inventory/warehouses', admin, { code: `KPR-NWF-OFF-${tag}`, nameAr: `KPROOF-NWF موقوف ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF' })).id;
    await f.receipt(inactive, [[item, 9, 10]]);
    sql(`update inv."Warehouses" set "IsActive" = false where "Id"='${inactive}'`);
    const need = await issueNeed(n2.id, item, { quantity: 1, warehouseId: f.ids.main });
    const r = await press('issue', [need.id]);
    eq(`${r.made.length} ${r.refused[0]?.code} ${r.refused[0]?.extensions?.free}`, '0 Need.NotAvailable 0', `stock only in ${kitchenStore ? 'a kitchen store and ' : ''}an inactive warehouse counts as none`);
    const supply = await api('GET', `/api/inventory/needs/supply?itemIds=${item}`, admin);
    eq(`${supply[0].freeQty} ${supply[0].warehouses.length}`, '0 0', 'the supply read agrees (D7: family warehouses only)');
  });

  await s.proof('40', 'a death keeps a need with a live Draft document; a move is refused (Family.HasOpenNeedDocuments), a merge too; /needs/supply agrees with psql', async () => {
    const item = await f.product('NWF40');
    await f.receipt(f.ids.main, [[item, 5, 10]]);
    await f.receipt(f.ids.store, [[item, 2, 10]]);
    const fam = await makeFamily('وفاة ودمج', [['ابن', 'Son', 'Male']]);
    const son = fam.by('Son');
    const personal = await create(fam.id, { categoryId: leaf.medical, beneficiaryId: son.id, itemId: item, quantity: 1 });
    const creator = await caller('nwfdraft', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Members.Health']);
    const r = await press('issue', [personal.id], creator);
    eq(r.made[0]?.status, 'Draft', 'a Draft issue for the son\'s need');
    await api('POST', `/api/families/${fam.id}/beneficiaries/${son.id}/status`, admin, { status: 'Deceased', date: null, reason: 'KPROOF وفاة' }, [204]);
    eq(needStatus(personal.id), '1', 'the death kept the need with a live Draft (not cancelled «وفاة»)');
    // A merge: the older blocker (Family.MergePendingDocuments) already refuses any Draft Inventory document of the family,
    // and it runs first; the need check stands behind it.
    const into = await makeFamily('هدف الدمج');
    const merge = await attempt('POST', `/api/families/${fam.id}/merge`, admin, {
      intoFamilyId: into.id, relations: [{ beneficiaryId: fam.head.id, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF-NWF دمج',
    });
    log(`nwf 40: merge ${merge.status} ${merge.code}: ${merge.data?.detail}`);
    ok(merge.status === 409 && ['Family.MergePendingDocuments', 'Family.HasOpenNeedDocuments'].includes(merge.code), 'the merge is refused');
    // A move of a person whose need has a live Draft: Family.HasOpenNeedDocuments names the person.
    const mover = await makeFamily('نقل بمسودة', [['ابن', 'Son', 'Male']]);
    const moving = mover.by('Son');
    const held = await create(mover.id, { categoryId: leaf.medical, beneficiaryId: moving.id, itemId: item, quantity: 1 });
    eq((await press('issue', [held.id], creator)).made[0]?.status, 'Draft', 'a Draft issue for the moving son\'s need');
    const move = await attempt('POST', `/api/families/${mover.id}/members/move`, admin, {
      beneficiaryIds: [moving.id], target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-NWF بمسودة ${tag}`, caseTypeIds: [caseType], headMemberId: moving.id } },
      relations: [], sourceNewHeadId: null, sourceRelations: null, reasonKind: 'Marriage', reasonText: 'KPROOF-NWF نقل' });
    log(`nwf 40: move ${move.status} ${move.code}: ${move.data?.detail}`);
    eq(`${move.status} ${move.code}`, '409 Family.HasOpenNeedDocuments', 'the move is refused for the open need document');
    ok(move.data.detail.includes(moving.fullNameAr), 'naming the person');
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${held.id}'`), mover.id, 'the need did not move');

    const supply = await api('GET', `/api/inventory/needs/supply?itemIds=${item}&itemIds=${stocked}`, admin);
    const row = supply.find((x) => x.itemId === item);
    const psqlFree = sql1(`select (coalesce(sum(b."ActualQty"), 0) - coalesce((select sum(l."Qty") from inv."StockDocumentItems" l join inv."StockDocuments" d on d."Id"=l."DocumentId" where l."ItemId"='${item}' and d."Status"=1 and d."DocType"=3), 0))::numeric(18,3)
      from inv."StockBalances" b join inv."Warehouses" w on w."Id"=b."WarehouseId" where b."ItemId"='${item}' and w."IsActive" and not w."IsKitchenStore"`);
    log(`nwf 40: supply ${JSON.stringify(row)}; psql free ${psqlFree}`);
    eq(Number(row.freeQty).toFixed(3), psqlFree, '/needs/supply free = psql (actual − Draft issues, family warehouses)');
    eq(row.warehouses.length, 2, 'per warehouse');
    await expectError('GET', `/api/inventory/needs/supply?itemIds=${item}`, f.tokens.hr, undefined, 403, null);
    const t = timings.filter((x) => x.docs > 0).map((x) => x.ms / x.docs);
    log(`nwf timings: ${timings.length} presses, per document max ${Math.max(...t).toFixed(0)} ms, median ${t.sort((p, q) => p - q)[Math.floor(t.length / 2)].toFixed(0)} ms`);
  });

  await fresh();
  // ======================= N3: Finance makes expenses from needs (07 N3, renumbered 41-52) =======================
  const ftimings = [];
  const spend = async (needIds, token = admin, expected = [200]) => {
    const started = Date.now();
    const r = await api('POST', '/api/finance/expenses/from-needs', token, { needIds }, expected);
    const ms = Date.now() - started;
    if (r?.made) ftimings.push({ ms, docs: r.made.length });
    log(`nwf spend [${needIds.length}] ${ms} ms -> made ${JSON.stringify(r?.made?.map((d) => `${d.number} ${d.status} x${d.needIds.length}`) ?? [])} refused ${JSON.stringify(r?.refused?.map((x) => `${x.number ?? '∅'} ${x.code}`) ?? [])}`);
    return r;
  };
  const needAid = categoryId('NEED-AID');
  const otherExpense = categoryId('GENERAL-EXP');
  ok(needAid && otherExpense, 'NEED-AID is seeded («مساعدات احتياجات الأسر»)');
  eq(sql1(`select "NameAr" || ' | ' || "Kind" || ' | ' || "AppliesTo" from fin."TransactionCategories" where "Id"='${needAid}'`), 'مساعدات احتياجات الأسر | 0 | 0', 'a Normal, any-fund expense category');
  const cash = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق ${tag}`, fundId: FUND.general(), opening: 5000 });
  const poor = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق فارغ ${tag}`, fundId: FUND.general(), opening: 10 });
  await feedNeeds(admin, 10000); // a need is paid from the fund that serves the needs, and it opens empty
  const moneyNeed = (fam, amount, o = {}) => create(fam, { categoryId: leaf.appliances, kind: 'Finance', amount, accountId: cash, expenseCategoryId: needAid, ...o });
  const n3 = await makeFamily('صرف', [['ابنة', 'Daughter', 'Female']]);
  const number = (id) => sql1(`select "Number" from ben."Needs" where "Id"='${id}'`);
  const txOf = (needId) => sql(`select t."Number" || ' ' || t."Status" from fin."TransactionNeeds" n join fin."FinancialTransactions" t on t."Id"=n."TransactionId" where n."NeedId"='${needId}' order by t."Number"`);

  await s.proof('41', '«تنفيذ» money need: one call creates and posts the expense (payee the family, today, the need number); the need is Completed; the family statement shows it', async () => {
    const need = await moneyNeed(n3.id, 120);
    const before = balanceOf(cash);
    const r = await spend([need.id]);
    eq(`${r.made.length} ${r.refused.length}`, '1 0', 'one expense, nothing refused');
    const doc = r.made[0];
    eq(`${doc.docType} ${doc.status} ${doc.needIds.join()}`, `Expense Approved ${need.id}`, 'a posted expense for the need');
    const t = await txn(admin, doc.id);
    eq(`${t.type} ${t.amount} ${t.payeeFamilyId} ${t.categoryId} ${t.date}`, `Expense 120 ${n3.id} ${needAid} ${sql1(`select (now() at time zone 'Africa/Cairo')::date`)}`, 'payee the family, today, NEED-AID');
    eq(t.reference, number(need.id), 'the reference is the need number');
    eq(`${t.needs?.length} ${t.needs?.[0]?.number} ${t.needs?.[0]?.hidden}`, `1 ${number(need.id)} false`, 'the expense read carries the need chip');
    eq(balanceOf(cash), before - 120, 'the money left the account');
    eq(sql1(`select "NeedId" || ' ' || "Amount"::int from fin."TransactionNeeds" where "TransactionId"='${doc.id}'`), `${need.id} 120`, 'one TransactionNeeds row');
    await becomes(need.id, 2, 'the need Completed by NeedDocumentCompleted');
    eq(status(need.id), `2 | ${doc.number} | ∅`, 'Completed by the expense');
    const given = (await api('GET', `/api/finance/families/${n3.id}/payments`, admin)).items.find((i) => i.transactionId === doc.id);
    eq(`${given?.source} ${given?.amount} ${given?.counted}`, 'Need 120 true', 'the family\'s page: received 120');
    ok(sql1(`select count(*) from shared.audit_logs where entity_name='TransactionNeed'`) !== '0', 'TransactionNeeds rows are audited');
    assertBalanced('nwf 41');
  });

  await s.proof('42', 'one expense per (family, account, category): two needs share one, another category gets its own', async () => {
    const a = await moneyNeed(n3.id, 10);
    const b = await moneyNeed(n3.id, 15);
    const c = await moneyNeed(n3.id, 20, { expenseCategoryId: otherExpense });
    const r = await spend([a.id, b.id, c.id]);
    eq(r.made.length, 2, 'two expenses');
    const shared = r.made.find((d) => d.needIds.includes(a.id));
    eq(`${shared.needIds.length} ${shared.needIds.includes(b.id)}`, '2 true', 'a and b share one expense');
    eq(sql1(`select "Amount"::int from fin."FinancialTransactions" where "Id"='${shared.id}'`), '25', 'its amount is the sum');
    eq(sql1(`select "Reference" from fin."FinancialTransactions" where "Id"='${shared.id}'`), [number(a.id), number(b.id)].sort().join('، '), 'the reference lists both needs');
    assertBalanced('nwf 42');
  });

  await s.proof('43', 'the account short of money: Finance.InsufficientBalance, nothing is created, the needs stay Draft', async () => {
    const need = await moneyNeed(n3.id, 50, { accountId: poor });
    const r = await spend([need.id]);
    eq(`${r.made.length} ${r.refused[0]?.code} ${r.refused[0]?.number}`, `0 Finance.InsufficientBalance ${number(need.id)}`, 'refused, naming the need');
    eq(sql1(`select count(*) from fin."TransactionNeeds" where "NeedId"='${need.id}'`), '0', 'no link row (the unit rolled back)');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "AccountId"='${poor}' and "Type"=2`), '0', 'no expense on the account');
    eq(`${needStatus(need.id)} ${balanceOf(poor)}`, '1 10', 'still Draft, the money untouched');
    assertBalanced('nwf 43');
  });

  await s.proof('44', 'without Finance.Transactions.Submit: a Draft («بانتظار الإكمال»), a second press refused, a Submit user posts it → Completed', async () => {
    const need = await moneyNeed(n3.id, 30);
    const clerk = await caller('nwffin', ['Finance.Transactions.Create', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Inventory.Beneficiaries.View']);
    const r = await spend([need.id], clerk);
    eq(r.made[0]?.status, 'Draft', 'a Draft expense');
    const again = await spend([need.id]);
    eq(again.refused[0]?.code, 'Need.HasLiveDocument', 'a second press is refused while the Draft waits');
    ok(again.refused[0].detail.includes(r.made[0].number), 'naming the Draft');
    await submit(admin, r.made[0].id);
    await becomes(need.id, 2, 'Completed once the Draft is posted («ترحيل»)');
    eq(status(need.id), `2 | ${r.made[0].number} | ∅`, 'by that expense');
    const noView = await caller('nwffinnoview', ['Finance.Transactions.Create', 'Finance.Funds.AllFunds']);
    await expectError('POST', '/api/finance/expenses/from-needs', noView, { needIds: [need.id] }, 403, 'Need.ViewRequired');
    await expectError('POST', '/api/finance/expenses/from-needs', sk, { needIds: [need.id] }, 403, null);
    assertBalanced('nwf 44');
  });

  await s.proof('45', 'an account outside the caller\'s funds: Finance.AccountNotFound, nothing created', async () => {
    const need = await moneyNeed(n3.id, 5);
    const outsider = await caller('nwffinscope', ['Finance.Transactions.Create', 'Finance.Transactions.Submit', 'Inventory.Beneficiaries.View']);
    const r = await spend([need.id], outsider);
    eq(`${r.made.length} ${r.refused[0]?.code}`, '0 Finance.AccountNotFound', 'refused as not found (scope 404)');
    eq(sql1(`select count(*) from fin."TransactionNeeds" where "NeedId"='${need.id}'`), '0', 'nothing created');
    eq(needStatus(need.id), '1', 'still Draft');
  });

  await s.proof('46', 'reverse the expense and post the reversal → «معكوس», the money back', async () => {
    const need = await moneyNeed(n3.id, 40);
    const r = await spend([need.id]);
    await becomes(need.id, 2, 'Completed');
    const before = balanceOf(cash);
    const rev = await reverse(admin, r.made[0].id, 'KPROOF-NWF عكس');
    eq(needStatus(need.id), '2', 'a Draft reversal changes nothing yet');
    await submit(admin, rev);
    await becomes(need.id, 4, 'Reversed by NeedDocumentReversed');
    eq(status(need.id).split(' | ')[0], '4', '«معكوس»');
    eq(balanceOf(cash), before + 40, 'the money came back');
    assertBalanced('nwf 46');
  });

  await s.proof('47', 'cancelling a Draft expense frees the need: a new press works', async () => {
    const need = await moneyNeed(n3.id, 8);
    const clerk = await caller('nwffin', ['Finance.Transactions.Create', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Inventory.Beneficiaries.View']);
    const r = await spend([need.id], clerk);
    await api('POST', `/api/finance/transactions/${r.made[0].id}/cancel`, admin, { reason: 'KPROOF-NWF إلغاء' }, [204]);
    const again = await spend([need.id]);
    eq(`${again.made.length} ${again.made[0]?.status}`, '1 Approved', 'a new expense is made and posted');
    await becomes(need.id, 2, 'Completed by the second expense');
    eq(txOf(need.id).split('\n').length, 2, 'both expenses keep their link (insert-only)');
    assertBalanced('nwf 47');
  });

  await s.proof('48', 'three identical presses at once: one expense, the others refused, zero 40P01', async () => {
    const needs = [await moneyNeed(n3.id, 3), await moneyNeed(n3.id, 4)].map((n) => n.id);
    const deadlocks = () => Number(sql1(`select deadlocks from pg_stat_database where datname = current_database()`));
    const d0 = deadlocks();
    const all = await Promise.all([1, 2, 3].map(() => attempt('POST', '/api/finance/expenses/from-needs', admin, { needIds: needs })));
    log(`nwf 48: ${all.map((b) => `${b.status} made ${b.data?.made?.length} refused ${b.data?.refused?.map((x) => x.code)}`).join(' / ')}`);
    ok(all.every((b) => b.status === 200), 'every press answers 200');
    eq(all.filter((b) => b.data.made.length === 1).length, 1, 'exactly one press made an expense');
    ok(all.filter((b) => b.data.made.length === 0).every((b) => b.data.refused.length === 2
      && b.data.refused.every((x) => ['Need.HasLiveDocument', 'Need.NotDraft'].includes(x.code))), 'the others refused both needs');
    eq(sql1(`select count(distinct "TransactionId") from fin."TransactionNeeds" where "NeedId" in ('${needs.join("','")}')`), '1', 'one expense in the database');
    eq(deadlocks() - d0, 0, 'zero deadlocks (40P01)');
    assertBalanced('nwf 48');
  });

  await s.proof('49', 'a health-hidden need is Need.NotFound with no number, like an unknown id; with Health the notes skip its number', async () => {
    const daughter = n3.by('Daughter');
    const med = await moneyNeed(n3.id, 6, { categoryId: leaf.medical, beneficiaryId: daughter.id });
    const plain = await moneyNeed(n3.id, 7);
    const random = sql1('select gen_random_uuid()');
    const blind = await caller('nwffinblind', ['Finance.Transactions.Create', 'Finance.Transactions.Submit', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Inventory.Beneficiaries.View']);
    const r = await spend([med.id, random], blind);
    const hidden = r.refused.find((x) => x.needId === med.id);
    const unknown = r.refused.find((x) => x.needId === random);
    eq(`${r.made.length} ${hidden?.code} ${hidden?.number} | ${unknown?.code} ${unknown?.number}`, '0 Need.NotFound null | Need.NotFound null', 'hidden = unknown');
    eq(hidden.detail, unknown.detail, 'the same text');
    const both = await spend([med.id, plain.id]); // admin holds Health
    eq(both.made.length, 1, 'with Members.Health the press runs (one expense for both)');
    const t = sql1(`select coalesce("Reference", '∅') || ' # ' || coalesce("Notes", '∅') from fin."FinancialTransactions" where "Id"='${both.made[0].id}'`);
    ok(!t.includes(number(med.id)) && t.includes(number(plain.id)), `reference and notes name the plain need only (${t})`);
    const chips = (await txn(blind, both.made[0].id)).needs;
    eq(chips.map((c) => `${c.number ?? '∅'}:${c.hidden}`).sort().join(' '), [`${number(plain.id)}:false`, '∅:true'].sort().join(' '), 'without Health: one hidden chip («احتياج محجوب»), no number');
    assertBalanced('nwf 49');
  });

  await s.proof('69', 'Finance staff: the Accountant reads and executes money needs only - no stock need, no medical need, no attachment, no family file', async () => {
    const fin = (await financeFixture(f)).tokens;
    const acc = fin.accountant;
    const claims = (role) => sql1(`select count(*) from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId" where r."Name"='${role}' and c."ClaimValue"='Beneficiaries.Needs.ViewMoney'`);
    eq(`${claims('Accountant')} ${claims('FinanceManager')} ${claims('Storekeeper')} ${claims('InventoryManager')}`, '1 1 0 0', 'seeded to the two finance roles only');
    eq(sql1(`select count(*) from hr.settings where "Key"='Seed.FinanceRolesV8'`), '1', 'the one-time marker');

    const fam = await makeFamily('مالية فقط', [['ابنة', 'Daughter', 'Female']]);
    const cashNeed = await moneyNeed(fam.id, 35);
    const stock = await issueNeed(fam.id, await f.product('NWF69'));
    const med = await moneyNeed(fam.id, 6, { categoryId: leaf.medical, beneficiaryId: fam.by('Daughter').id });
    const form = new FormData();
    form.append('file', new Blob([Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n')], { type: 'application/pdf' }), 'KPROOF-nwf69.pdf');
    form.append('documentTypeId', sql1('select "Id" from ben."DocumentTypes" where "IsActive" limit 1'));
    form.append('title', 'KPROOF NWF69');
    const up = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/needs/${cashNeed.id}/documents`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    ok(up.ok, `the upload answers ${up.status}`);
    eq((await read(cashNeed.id)).documents.length, 1, 'the attachment is there for the admin');

    const list = await api('GET', `/api/needs?familyId=${fam.id}`, acc);
    eq(list.map((n) => n.id).join(), cashNeed.id, 'the list holds the money need alone');
    eq(`${list[0].amount} ${list[0].accountId === cash}`, '35 true', 'with its amount and account');
    const facets = await api('GET', `/api/needs/facets?familyId=${fam.id}`, acc);
    eq(`${facets.total} ${facets.available} ${facets.unavailable}`, '1 0 0', 'the counts leak no other need');
    eq((await api('GET', '/api/needs?kind=Inventory', acc)).length, 0, 'no stock need of any family');
    const detail = await read(cashNeed.id, acc);
    eq(`${detail.need.number} ${detail.documents.length}`, `${number(cashNeed.id)} 0`, 'the need opens, without its attachment');
    for (const id of [stock.id, med.id]) await expectError('GET', `/api/needs/${id}`, acc, undefined, 404, null);

    const closed = [['GET', `/api/families/${fam.id}`], ['GET', `/api/families/${fam.id}/needs`], ['GET', '/api/needs/defaults'], ['GET', '/api/needs/became-available'],
      ['GET', '/api/waiting-list'], ['PUT', `/api/needs/${cashNeed.id}`, input({ categoryId: leaf.appliances, kind: 'Finance', amount: 1 })], ['POST', `/api/needs/${cashNeed.id}/cancel`, { reason: 'KPROOF' }]];
    for (const [method, path, body] of closed) await expectError(method, path, acc, body, 403, null);

    const r = await spend([cashNeed.id, stock.id, med.id], acc);
    eq(`${r.made.length} ${r.made[0].status}`, '1 Approved', 'one call makes the posted expense');
    eq(r.refused.map((x) => `${x.code} ${x.number}`).join(' | '), 'Need.NotFound null | Need.NotFound null', 'the other two read as unknown ids');
    await becomes(cashNeed.id, 2, 'Completed');
    eq(`${needStatus(stock.id)} ${needStatus(med.id)}`, '1 1', 'the other two untouched');
    eq((await txn(acc, r.made[0].id)).needs.map((c) => `${c.number}:${c.hidden}`).join(), `${number(cashNeed.id)}:false`, 'the expense names its need');
    eq((await api('GET', `/api/needs?familyId=${fam.id}`, fin.financemanager)).length, 1, 'the FinanceManager reads it too');
    assertBalanced('nwf 69');
  });

  await s.proof('50', 'input bars: 201 ids → 400 (Arabic); no account / category → Need.Incomplete; an Inventory need → Need.KindMismatch', async () => {
    const many = Array.from({ length: 201 }, () => sql1('select gen_random_uuid()'));
    const e = await expectError('POST', '/api/finance/expenses/from-needs', admin, { needIds: many }, 400, null);
    ok(JSON.stringify(e).includes('مئتا احتياج'), 'the Arabic message');
    await expectError('POST', '/api/finance/expenses/from-needs', admin, { needIds: [many[0], many[0]] }, 400, null);
    const bare = await create(n3.id, { categoryId: leaf.appliances, kind: 'Finance', amount: 9 });
    const stock = await issueNeed(n3.id, stocked, { quantity: 1 });
    const r = await spend([bare.id, stock.id]);
    const by = (id) => r.refused.find((x) => x.needId === id);
    eq(`${r.made.length} ${by(bare.id)?.code} ${by(stock.id)?.code}`, '0 Need.Incomplete Need.KindMismatch', 'refused per need');
    ok(by(bare.id).detail.includes('الحساب'), `names the missing field: ${by(bare.id).detail}`);
  });

  await s.proof('51', 'deleting a need with an expense → Need.InUse naming it («المالية»)', async () => {
    const need = await moneyNeed(n3.id, 2);
    const r = await spend([need.id]);
    const e = await expectError('DELETE', `/api/needs/${need.id}`, admin, undefined, 409, 'Need.InUse');
    ok(e.detail.includes(r.made[0].number) && e.detail.includes('المالية'), `names ${r.made[0].number} under المالية: ${e.detail}`);
    const t = ftimings.filter((x) => x.docs > 0).map((x) => x.ms / x.docs);
    log(`nwf finance timings: ${ftimings.length} presses, per expense max ${Math.max(...t).toFixed(0)} ms, median ${t.sort((p, q) => p - q)[Math.floor(t.length / 2)].toFixed(0)} ms`);
    ok(t[Math.floor(t.length / 2)] <= 500, 'median ≤ 500 ms per expense');
  });

  await s.proof('52', 'the generic move refusal: without Members.Health and only hidden blocking needs the 409 names «الأسرة»; with Health the person', async () => {
    const item = await f.product('NWF52');
    await f.receipt(f.ids.main, [[item, 2, 10]]);
    const fam = await makeFamily('نقل محجوب', [['ابن', 'Son', 'Male']]);
    const son = fam.by('Son');
    const med = await create(fam.id, { categoryId: leaf.medical, beneficiaryId: son.id, itemId: item, quantity: 1 });
    const creator = await caller('nwfdraft', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Members.Health']);
    eq((await press('issue', [med.id], creator)).made[0]?.status, 'Draft', 'a Draft issue for the son\'s medical need');
    const body = { beneficiaryIds: [son.id], target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-NWF محجوب ${tag}`, caseTypeIds: [caseType], headMemberId: son.id } },
      relations: [], sourceNewHeadId: null, sourceRelations: null, reasonKind: 'Marriage', reasonText: 'KPROOF-NWF نقل' };
    const mover = await caller('nwfmover', ['Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Update', 'Inventory.Beneficiaries.Restructure']);
    const blind = await attempt('POST', `/api/families/${fam.id}/members/move`, mover, body);
    log(`nwf 52: without Health ${blind.status} ${blind.code}: ${blind.data?.detail}`);
    eq(`${blind.status} ${blind.code}`, '409 Family.HasOpenNeedDocuments', 'refused');
    ok(blind.data.detail.includes('الأسرة') && !blind.data.detail.includes(son.fullNameAr), 'the generic «الأسرة» text, no name');
    const seen = await attempt('POST', `/api/families/${fam.id}/members/move`, admin, body);
    ok(seen.status === 409 && seen.data.detail.includes(son.fullNameAr), `with Health the person is named: ${seen.data?.detail}`);
  });

  await fresh();
  // ======================= N4: the dashboard reads (07 N4, renumbered 53-66) =======================
  // fetch directly: the board answers X-Total-Count, which api() does not return.
  const board = async (path, token = admin) => {
    const started = Date.now();
    const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${path}`, { headers: { Authorization: `Bearer ${token}`, Accept: 'application/json' } });
    const text = await r.text();
    return { status: r.status, total: r.headers.get('x-total-count') === null ? null : Number(r.headers.get('x-total-count')), data: text ? JSON.parse(text) : null, ms: Date.now() - started };
  };
  const list = async (query, token = admin) => {
    const r = await board(`/api/needs?${query}`, token);
    eq(r.status, 200, `GET /api/needs?${query}`);
    return r;
  };
  const facets = async (query = '', token = admin) => {
    const r = await board(`/api/needs/facets?${query}`, token);
    eq(r.status, 200, `GET /api/needs/facets?${query}`);
    return r.data;
  };
  const ids4 = (rows) => rows.map((n) => n.id).join(',');
  const psqlIds = (where, order = '"Priority", "CreatedAtUtc", "Id"') => sql(`select "Id" from ben."Needs" where ${where} order by ${order}`).split('\n').filter(Boolean).join(',');
  const TAGS = ['Available', 'Unavailable', 'Buying', 'Incomplete', 'AwaitingCompletion', 'PartlyReturned'];
  const STATUSES = ['Draft', 'Completed', 'Cancelled', 'Reversed', 'Returned'];
  const n4 = await makeFamily('لوحة', [['ابن', 'Son', 'Male']]);
  const b4 = {};
  const s4 = await f.product('NWF4 مخزني');
  await f.receipt(f.ids.main, [[s4, 20, 10]]);
  const e4 = await f.product('NWF4 بلا رصيد');

  await s.proof('53', 'GET /api/needs: the board order Priority → CreatedAtUtc → Id, the same as psql', async () => {
    b4.normal = await issueNeed(n4.id, s4, { quantity: 1, priority: 'Normal' });
    b4.urgent = await issueNeed(n4.id, s4, { quantity: 1, priority: 'Urgent' });
    b4.money = await moneyNeed(n4.id, 12);
    const r = await list(`familyId=${n4.id}`);
    eq(ids4(r.data), psqlIds(`"FamilyId"='${n4.id}'`), 'the family rows in the board order');
    eq(r.data[0].id, b4.urgent.id, 'the urgent need first, though made later');
    const page = await list('page=0&pageSize=50');
    eq(ids4(page.data), sql(`select "Id" from ben."Needs" order by "Priority", "CreatedAtUtc", "Id" limit 50`).split('\n').filter(Boolean).join(','), 'the first page of the whole board = psql (admin sees every need)');
    eq(page.total, Number(sql1('select count(*) from ben."Needs"')), 'X-Total-Count = every need');
  });

  await s.proof('54', 'each tag filter: the ids equal the rows carrying that tag, and psql for «بيانات ناقصة», «قيد الشراء», «بانتظار الإكمال»', async () => {
    b4.unavailable = await issueNeed(n4.id, e4, { quantity: 3 });
    b4.buying = await issueNeed(n4.id, e4, { quantity: 2 });
    await press('buy', [b4.buying.id]);
    const drafter = await caller('nwfdraft', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    b4.awaiting = await issueNeed(n4.id, s4, { quantity: 1 });
    eq((await press('issue', [b4.awaiting.id], drafter)).made[0]?.status, 'Draft', 'a Draft issue waits');
    b4.moneyDraft = await moneyNeed(n4.id, 7);
    const clerk = await caller('nwffin', ['Finance.Transactions.Create', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Inventory.Beneficiaries.View']);
    eq((await spend([b4.moneyDraft.id], clerk)).made[0]?.status, 'Draft', 'a Draft expense waits');
    b4.incomplete = await create(n4.id, { categoryId: leaf.appliances, kind: 'Finance', amount: 5 }, im);
    const all = (await list(`familyId=${n4.id}`)).data;
    const carrying = (t) => all.filter((n) => n.tags.includes(t)).map((n) => n.id).sort().join(',');
    for (const t of TAGS) {
      const r = await list(`familyId=${n4.id}&tag=${t}`);
      log(`nwf 54: tag ${t} -> ${r.total} (${r.ms} ms)`);
      eq(r.data.map((n) => n.id).sort().join(','), carrying(t), `tag=${t} = the rows carrying ${t}`);
      eq(r.total, r.data.length, `tag=${t}: X-Total-Count`);
    }
    const tagged = (t) => (all.find((n) => n.id === t.id) ?? fail('row missing')).tags;
    ok(tagged(b4.normal).includes('Available'), '«متاح» for the stocked need');
    ok(tagged(b4.unavailable).includes('Unavailable'), '«غير متاح» for the empty item');
    ok(tagged(b4.buying).includes('Buying'), '«قيد الشراء» after «شراء»');
    ok(tagged(b4.awaiting).includes('AwaitingCompletion'), '«بانتظار الإكمال» for the Draft issue');
    ok(tagged(b4.moneyDraft).includes('AwaitingCompletion'), '«بانتظار الإكمال» for the Draft expense (Finance, N3)');
    ok(tagged(b4.incomplete).includes('Incomplete'), '«بيانات ناقصة» for the finance need without an account');
    const fam = `n."FamilyId"='${n4.id}' and n."Status"=1`;
    const sorted = (q) => sql(q).split('\n').filter(Boolean).sort().join(',');
    eq(carrying('Incomplete'), sorted(`select n."Id" from ben."Needs" n where ${fam} and ((n."Kind" in (1,2) and n."WarehouseId" is null) or (n."Kind"=2 and coalesce(trim(n."ReceiverName"),'')='') or (n."Kind"=3 and (n."AccountId" is null or n."ExpenseCategoryId" is null)))`), '«بيانات ناقصة» = psql');
    eq(carrying('Buying'), sorted(`select distinct n."Id" from ben."Needs" n join inv."PurchaseOrderNeeds" pn on pn."NeedId"=n."Id" join inv."PurchaseOrderLines" l on l."Id"=pn."PurchaseOrderLineId" join inv."PurchaseOrders" p on p."Id"=l."PurchaseOrderId" where ${fam} and p."Status" in (1,2,3)`), '«قيد الشراء» = psql');
    eq(carrying('AwaitingCompletion'), sorted(`select n."Id" from ben."Needs" n where ${fam} and (exists (select 1 from inv."StockDocumentItems" i join inv."StockDocuments" d on d."Id"=i."DocumentId" where i."NeedId"=n."Id" and d."Status"=1 and d."IsActive")
      or exists (select 1 from fin."TransactionNeeds" t join fin."FinancialTransactions" x on x."Id"=t."TransactionId" where t."NeedId"=n."Id" and x."Status" in (1,2)))`), '«بانتظار الإكمال» = psql (Inventory + Finance)');
    const drafts = (await list('status=Draft')).data;
    for (const t of TAGS) {
      const r = await list(`status=Draft&tag=${t}&page=0&pageSize=1`);
      eq(r.total, drafts.filter((n) => n.tags.includes(t)).length, `whole board: status=Draft&tag=${t} total = the Draft rows carrying it`);
    }
  });

  await s.proof('55', 'facets = the list: each status count, each Draft tag count, the total and completedThisMonth (psql)', async () => {
    for (const q of [`familyId=${n4.id}`, '']) {
      const fc = await facets(q);
      log(`nwf 55: facets(${q || 'all'}) ${JSON.stringify(fc)}`);
      for (const st of STATUSES) eq(fc.byStatus[st], (await list(`${q}&status=${st}&page=0&pageSize=1`)).total, `${q || 'all'}: byStatus.${st} = the list`);
      eq(fc.total, (await list(`${q}&page=0&pageSize=1`)).total, `${q || 'all'}: total = the list`);
      for (const [key, t] of [['available', 'Available'], ['unavailable', 'Unavailable'], ['buying', 'Buying'], ['incomplete', 'Incomplete'], ['awaitingCompletion', 'AwaitingCompletion']]) {
        eq(fc[key], (await list(`${q}&status=Draft&tag=${t}&page=0&pageSize=1`)).total, `${q || 'all'}: ${key} = the list's status=Draft&tag=${t}`);
      }
      const month = `date_trunc('month', (now() at time zone 'Africa/Cairo'))::date`;
      eq(String(fc.completedThisMonth), sql1(`select count(*) from ben."Needs" where "Status"=2 and "StatusDate" >= ${month} and "StatusDate" < (${month} + interval '1 month')${q ? ` and "FamilyId"='${n4.id}'` : ''}`), `${q || 'all'}: completedThisMonth = psql`);
    }
    const sts = await facets(`familyId=${n4.id}&status=Completed&tag=Buying`);
    eq(JSON.stringify(sts), JSON.stringify(await facets(`familyId=${n4.id}`)), 'the facets ignore status and tag (their own dimensions)');
  });

  await s.proof('56', '«أصبح متاحًا»: Draft inventory needs tagged «متاح», no document; its X-Total-Count (the badge) = facets.available; a press takes the need out', async () => {
    const band = await board('/api/needs/became-available?page=0&pageSize=500');
    eq(band.status, 200, 'the band answers');
    eq(band.total, (await facets()).available, 'the badge = facets.available');
    // The band holds every family's needs (the perf seed alone gives thousands): read it whole, 500 a page.
    const all = [...band.data];
    for (let p = 1; p * 500 < band.total; p++) all.push(...(await board(`/api/needs/became-available?page=${p}&pageSize=500`)).data);
    eq(all.length, band.total, 'the pages hold the whole band');
    ok(all.every((n) => n.status === 'Draft' && n.kind !== 'Finance' && n.tags.includes('Available')), 'every row is a Draft inventory need tagged «متاح»');
    ok(all.some((n) => n.id === b4.normal.id), 'the stocked need is in the band');
    ok(!all.some((n) => n.id === b4.awaiting.id), 'a need with a Draft document is not');
    eq(ids4(band.data), psqlIds(`"Id" in (${band.data.map((n) => `'${n.id}'`).join(',') || 'null'})`), 'in the board order');
    await press('issue', [b4.normal.id]);
    const after = await board('/api/needs/became-available');
    ok(!after.data.some((n) => n.id === b4.normal.id), 'gone once the issue is made');
    eq(after.total, band.total - 1, 'the badge drops by one');
  });

  await s.proof('57', 'money: a finance amount is null (never 0) on the board without Finance.Transactions.View', async () => {
    const seen = (await list(`familyId=${n4.id}&kind=Finance`)).data;
    const blind = (await list(`familyId=${n4.id}&kind=Finance`, im)).data;
    ok(seen.length >= 2 && seen.every((n) => n.amount > 0), 'amounts with the permission');
    eq(ids4(blind), ids4(seen), 'the same rows without it');
    ok(blind.every((n) => n.amount === null), 'null, never 0');
  });

  await s.proof('58', 'paging: none = the whole list; 0-based pages with X-Total-Count; size 1..500; bad bounds are 400', async () => {
    const whole = await list(`familyId=${n4.id}`);
    eq(whole.data.length, whole.total, 'no page: every row, the total in the header');
    const p0 = await list(`familyId=${n4.id}&page=0&pageSize=2`);
    const p1 = await list(`familyId=${n4.id}&page=1&pageSize=2`);
    eq(`${p0.data.length} ${p1.data.length} ${p0.total}`, `2 2 ${whole.total}`, 'two pages of two');
    eq(ids4([...p0.data, ...p1.data]), ids4(whole.data.slice(0, 4)), 'the pages follow the order');
    eq((await list(`familyId=${n4.id}&page=99&pageSize=20`)).data.length, 0, 'past the end: empty');
    eq((await list('page=0&pageSize=500')).status, 200, 'pageSize 500 is allowed');
    for (const q of ['page=0&pageSize=501', 'page=-1', 'page=0&pageSize=0']) {
      for (const path of ['/api/needs', '/api/needs/became-available']) {
        const r = await board(`${path}?${q}`);
        eq(r.status, 400, `${path}?${q} → 400`);
        ok(/[\u0600-\u06FF]/.test(JSON.stringify(r.data)), 'an Arabic message');
      }
    }
  });

  await s.proof('59', 'health: a medical need is absent from the list, the search, by-id, the facets, the band, «منتظرون على الصنف» and the issue chip without Members.Health', async () => {
    const son = n4.by('Son');
    const med = await create(n4.id, { categoryId: leaf.medical, beneficiaryId: son.id, itemId: s4, quantity: 1 });
    const num = number(med.id);
    ok(!(await list(`familyId=${n4.id}`, sk)).data.some((n) => n.id === med.id), 'not in the list');
    eq((await list(`search=${num}`, sk)).total, 0, 'no search hit on its number');
    eq((await list(`search=${num}`)).total, 1, 'admin finds it');
    eq((await board(`/api/needs/${med.id}`, sk)).status, 404, 'by id: 404');
    const [fa, fs] = [await facets(`familyId=${n4.id}`), await facets(`familyId=${n4.id}`, sk)];
    eq(`${fa.total - fs.total} ${fa.byStatus.Draft - fs.byStatus.Draft} ${fa.available - fs.available}`, '1 1 1', 'the facets count it only with Health');
    ok((await board('/api/needs/became-available', admin)).data.some((n) => n.id === med.id), 'admin: in the band');
    const blindBand = await board('/api/needs/became-available', sk);
    ok(!blindBand.data.some((n) => n.id === med.id), 'not in the band');
    eq(blindBand.total, (await facets('', sk)).available, 'the blind badge = the blind facets');
    const peer = await issueNeed(n4.id, s4, { quantity: 1 });
    const wa = (await list(`familyId=${n4.id}&itemId=${s4}&status=Draft`)).data.find((n) => n.id === peer.id).waitingOnItem;
    const ws = (await list(`familyId=${n4.id}&itemId=${s4}&status=Draft`, sk)).data.find((n) => n.id === peer.id).waitingOnItem;
    eq(wa - ws, 1, `«منتظرون على الصنف» counts the medical need only with Health (${wa} vs ${ws})`);
    const r = await press('issue', [med.id, peer.id]);
    eq(r.made.length, 1, 'one issue for both');
    const chips = (await api('GET', `/api/inventory/stock-issues/${r.made[0].id}`, sk)).needs;
    log(`nwf 59: chips without Health ${JSON.stringify(chips)}`);
    ok(chips.some((c) => c.hidden && c.id === null && c.number === null) && chips.some((c) => c.id === peer.id && !c.hidden), '«احتياج محجوب» for the medical need, the number for the other');
    ok(!JSON.stringify(chips).includes(num), 'its number never appears');
  });

  await s.proof('60', 'filters: familyId, beneficiaryId, kind, itemId, priority, from/to and search agree with psql', async () => {
    const son = n4.by('Son');
    const fam = `"FamilyId"='${n4.id}'`;
    const checks = [
      ['kind=Finance', `${fam} and "Kind"=3`], ['kind=Inventory', `${fam} and "Kind" in (1,2)`], ['kind=Issue', `${fam} and "Kind"=1`],
      ['priority=Urgent', `${fam} and "Priority"=1`], [`itemId=${s4}`, `${fam} and "ItemId"='${s4}'`],
      [`beneficiaryId=${son.id}`, `${fam} and "BeneficiaryId"='${son.id}'`], ['status=Completed', `${fam} and "Status"=2`],
    ];
    for (const [q, where] of checks) eq(ids4((await list(`familyId=${n4.id}&${q}`)).data), psqlIds(where), `${q} = psql`);
    const day = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
    const next = sql1(`select ((now() at time zone 'Africa/Cairo')::date + 1)`);
    eq(ids4((await list(`familyId=${n4.id}&from=${day}&to=${day}`)).data), psqlIds(`${fam} and ("CreatedAtUtc" at time zone 'Africa/Cairo')::date = '${day}'`), 'from/to today = psql (Cairo day)');
    eq((await list(`familyId=${n4.id}&from=${next}`)).total, 0, 'from tomorrow: nothing');
    eq(ids4((await list(`search=${encodeURIComponent(`لوحة ${tag}`)}`)).data), psqlIds(fam), 'search by the family name');
    eq((await list(`search=${number(b4.money.id)}`)).data.map((n) => n.id).join(), b4.money.id, 'search by the need number');
    eq((await list(`search=${encodeURIComponent('%')}&familyId=${n4.id}`)).total, 0, 'a % is matched literally (escaped)');
  });

  await s.proof('61', 'by id: the stock card agrees with /needs/supply; «المستندات» lists every document made (Inventory and Finance) with its state', async () => {
    const card = (await read(b4.urgent.id)).stock;
    const supply = (await api('GET', `/api/inventory/needs/supply?itemIds=${s4}`, admin))[0];
    log(`nwf 61: card ${JSON.stringify(card)}`);
    eq(JSON.stringify({ q: card.freeQty, w: card.warehouses.map((w) => `${w.warehouseId} ${w.freeQty}`) }),
      JSON.stringify({ q: supply.freeQty, w: supply.warehouses.map((w) => `${w.warehouseId} ${w.freeQty}`) }), 'the card = /needs/supply');
    eq((await read(b4.money.id)).stock, null, 'no stock card for a finance need');
    const made = (id) => read(id).then((d) => d.madeDocuments.map((m) => `${m.module} ${m.docType} ${m.number} ${m.status}`).join(' ; '));
    const po = sql1(`select p."Number" || ' ' || (array['Draft','InProgress','PartiallyReceived','Received','Cancelled','ClosedShort'])[p."Status"] from inv."PurchaseOrderNeeds" pn join inv."PurchaseOrderLines" l on l."Id"=pn."PurchaseOrderLineId" join inv."PurchaseOrders" p on p."Id"=l."PurchaseOrderId" where pn."NeedId"='${b4.buying.id}'`);
    eq(await made(b4.buying.id), `Inventory PurchaseOrder ${po}`, 'the purchase order');
    const issued = sql1(`select d."Number" from inv."StockDocumentItems" i join inv."StockDocuments" d on d."Id"=i."DocumentId" where i."NeedId"='${b4.normal.id}'`);
    eq(await made(b4.normal.id), `Inventory StockIssue ${issued} Submitted`, 'the submitted issue');
    const exp = sql1(`select x."Number" from fin."TransactionNeeds" t join fin."FinancialTransactions" x on x."Id"=t."TransactionId" where t."NeedId"='${b4.moneyDraft.id}'`);
    eq(await made(b4.moneyDraft.id), `Finance Expense ${exp} Draft`, 'the Draft expense');
    eq(await made(b4.unavailable.id), '', 'none yet');
  });

  await s.proof('62', '«المتاح» (freeQty) and «منتظرون على الصنف» (waitingOnItem) on the rows agree with the card and psql', async () => {
    const rows = (await list(`familyId=${n4.id}&status=Draft&kind=Inventory`)).data;
    for (const n of rows) {
      eq(n.waitingOnItem, Number(sql1(`select count(*) from ben."Needs" where "Status"=1 and "Kind" in (1,2) and "ItemId"='${n.itemId}'`)), `${n.number}: waitingOnItem = psql (admin sees all)`);
      eq(n.freeQty, (await read(n.id)).stock.freeQty, `${n.number}: freeQty = its stock card`);
    }
    ok((await list(`familyId=${n4.id}&kind=Finance`)).data.every((n) => n.freeQty === null && n.waitingOnItem === null), 'null on finance needs');
  });

  await s.proof('63', 'input bars: an unknown kind / status / tag / priority, from after to and a long search are 400 with Arabic messages, on the list and the facets', async () => {
    for (const q of ['kind=Bogus', 'status=Open', 'tag=Ready', 'priority=High', 'turn=Mine', 'from=2026-12-22&to=2026-12-01', `search=${'ا'.repeat(101)}`, 'familyId=not-a-guid']) {
      for (const path of ['/api/needs', '/api/needs/facets']) {
        const r = await board(`${path}?${encodeURI(q)}`);
        eq(r.status, 400, `${path}?${q.slice(0, 30)} → 400`);
        if (!q.startsWith('familyId')) ok(/[\u0600-\u06FF]/.test(JSON.stringify(r.data.errors ?? {})), `${q.slice(0, 20)}: an Arabic message`);
      }
    }
  });

  await s.proof('64', 'scale: 5,000 KPROOF Draft needs; list and facets ≤ 300 ms, by-id ≤ 150 ms; the tag filter timing reported', async () => {
    const PERF = 'KPROOF-NWF-PERF';
    const have = Number(sql1(`select count(*) from ben."Needs" where "Description"='${PERF}'`));
    log(`nwf 64: ${have} perf needs already seeded`);
    if (have < 5000) {
      let fams = sql(`select "Id" from ben."Families" where "NameAr" like 'KPROOF-NWF-PERF أسرة %' order by "NameAr"`).split('\n').filter(Boolean);
      for (let k = fams.length; k < 50; k++) {
        fams.push((await api('POST', '/api/families', admin, familyBody({
          fullNameAr: `KPROOF-NWF-PERF أسرة ${String(k).padStart(2, '0')}`, caseTypeIds: [caseType], head: familyHead(`KPROOF-NWF-PERF رب ${String(k).padStart(2, '0')}`), members: [],
        }), [201])).id);
      }
      const items = sql(`select "Id" from inv."Items" where "NameAr" like 'KPROOF-مكوّن NWF-PERF%' order by "NameAr"`).split('\n').filter(Boolean);
      for (let k = items.length; k < 20; k++) {
        const item = await f.product(`NWF-PERF ${String(k).padStart(2, '0')}`);
        if (k % 2 === 0) await f.receipt(f.ids.main, [[item, 300, 5]]);
        items.push(item);
      }
      let next = have;
      const worker = async () => {
        for (let i = next++; i < 5000; i = next++) {
          const fam = fams[i % fams.length];
          const o = i % 7 === 0
            ? { categoryId: leaf.appliances, kind: 'Finance', amount: (i % 90) + 10, accountId: cash, expenseCategoryId: needAid }
            : { categoryId: leaf.appliances, itemId: items[i % items.length], quantity: (i % 5) + 1 };
          await create(fam, { ...o, description: PERF, priority: i % 11 === 0 ? 'Urgent' : 'Normal' });
        }
      };
      const started = Date.now();
      await Promise.all(Array.from({ length: 8 }, worker));
      log(`nwf 64: seeded ${5000 - have} needs in ${((Date.now() - started) / 1000).toFixed(0)} s`);
    }
    eq(Number(sql1(`select count(*) from ben."Needs" where "Description"='${PERF}' and "Status"=1`)) >= 4990, true, '5,000 perf needs, Draft');
    const median = async (path, n = 5) => {
      await board(path); // warm
      const t = [];
      for (let i = 0; i < n; i++) t.push((await board(path)).ms);
      return t.sort((p, q) => p - q)[Math.floor(n / 2)];
    };
    const one = sql1(`select "Id" from ben."Needs" where "Description"='${PERF}' and "Kind"=1 order by "Id" limit 1`);
    const m = {
      list: await median('/api/needs?page=0&pageSize=20'),
      list500: await median('/api/needs?page=0&pageSize=500'),
      facets: await median('/api/needs/facets'),
      tagAvailable: await median('/api/needs?status=Draft&tag=Available&page=0&pageSize=20'),
      tagUnavailable: await median('/api/needs?status=Draft&tag=Unavailable&page=0&pageSize=20'),
      band: await median('/api/needs/became-available?page=0&pageSize=20'),
      byId: await median(`/api/needs/${one}`),
    };
    const drafts = sql1('select count(*) from ben."Needs" where "Status"=1');
    log(`nwf 64 timings (median of 5, ${drafts} Draft needs): ${JSON.stringify(m)}`);
    for (const k of ['tagAvailable', 'tagUnavailable', 'band']) if (m[k] > 300) log(`nwf 64: REPORT - ${k} took ${m[k]} ms (> 300 ms); no cache added (owner)`);
    ok(m.list <= 300 && m.facets <= 300, `list ${m.list} ms and facets ${m.facets} ms ≤ 300 ms`);
    ok(m.byId <= 150, `by id ${m.byId} ms ≤ 150 ms`);
    const plan = sql(`explain select "Id" from ben."Needs" where "Status"=1 order by "Priority", "CreatedAtUtc", "Id" limit 20`);
    log(`nwf 64: plan ${plan.split('\n')[0]}`);
  });

  await s.proof('65', 'a page of 20 and a page of 500 run the same number of SQL statements (list and band)', async () => {
    const LOGF = process.env.AMS_API_LOG ?? `${process.env.HOME}/ams-api.log`;
    if (!existsSync(LOGF)) {
      log(`nwf 65: SKIP - no API log at ${LOGF} (the count reads EF's Executed DbCommand lines)`);
      return;
    }
    // Each command is logged as "[hh:mm:ss INF] Executed DbCommand (..ms)" followed by its SQL; the outbox poller's
    // commands are left out (background, not the request). A test stack (scripts/kproof/stack) has no such Serilog line, only
    // the console provider's "<time>info: <category>[id]" and the command below it; where both are written, only Serilog's count.
    const SERILOG = { command: /\[\d\d:\d\d:\d\d INF\] Executed DbCommand \(/, next: /\[\d\d:\d\d:\d\d / };
    const CONSOLE = { command: /^(?:[\dT:.-]+Z)?info: Microsoft\.EntityFrameworkCore\.Database\.Command\[\d+\]\r?\n\s+Executed DbCommand \(/m, next: /^(?:[\dT:.-]+Z)?[a-z]{4}: /m };
    const statements = async (path) => {
      let best = Infinity;
      for (let i = 0; i < 3; i++) {
        const start = statSync(LOGF).size;
        eq((await board(path)).status, 200, path);
        await new Promise((res) => setTimeout(res, 400));
        const chunk = readFileSync(LOGF).subarray(start).toString('utf8');
        const form = SERILOG.command.test(chunk) ? SERILOG : CONSOLE;
        const n = chunk.split(form.command).slice(1).filter((c) => !/outbox_messages|inbox_messages/.test(c.split(form.next)[0])).length;
        best = Math.min(best, n);
      }
      return best;
    };
    // The perf rows (seeded by 64) give both pages the same mix - issues with items and finance needs - so an optional
    // batched read (Finance states, source lines) runs for both or for neither.
    const perf = `search=${encodeURIComponent('KPROOF-NWF-PERF')}&`;
    for (const base of [`/api/needs?${perf}`, '/api/needs/became-available?', `/api/needs?${perf}status=Draft&tag=Unavailable&`]) {
      const [a, b] = [await statements(`${base}page=0&pageSize=20`), await statements(`${base}page=0&pageSize=500`)];
      log(`nwf 65: ${base} 20 → ${a} statements, 500 → ${b}`);
      ok(a > 0, 'the log shows the commands');
      eq(a, b, `${base}: the same statement count for 20 and 500 rows`);
    }
  });

  await s.proof('66', 'every board route is 403 without Inventory.Beneficiaries.View', async () => {
    const none = await caller('nwfnoboard', ['Inventory.StockEntries.View']);
    for (const path of ['/api/needs', '/api/needs/facets', '/api/needs/became-available', `/api/needs/${sql1(`select "Id" from ben."Needs" order by "Id" limit 1`)}`]) {
      eq((await board(path, none)).status, 403, `${path} → 403`);
    }
  });

  await s.proof('67', 'a Draft made from needs: item, quantity, amount and family are locked (409); warehouse or account, date and notes change; the need stays linked and completes once', async () => {
    const LOCK = 'Need.DocumentLocked';
    const [a, b] = [await f.product('NWF67A'), await f.product('NWF67B')];
    await f.receipt(f.ids.main, [[a, 20, 10], [b, 20, 10]]);
    await f.receipt(f.ids.store, [[a, 20, 10], [b, 20, 10]]);
    const five = await issueNeed(n2.id, a, { quantity: 5, warehouseId: f.ids.main });
    const three = await issueNeed(n2.id, a, { quantity: 3, warehouseId: f.ids.main });
    const other = await issueNeed(n2.id, b, { quantity: 2, warehouseId: f.ids.main });
    const creator = await caller('nwfkeep', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    const r = await press('issue', [five.id, three.id, other.id], creator);
    eq(`${r.made.length} ${r.made[0]?.status}`, '1 Draft', 'one Draft issue for the three needs');
    const path = `/api/inventory/stock-issues/${r.made[0].id}`;
    const linesOf = (lines) => ({ lines: lines.map(([itemId, qty]) => ({ itemId, qty, autoNumber: false })) });
    const linked = () => sql(`select "Qty"::int, "NeedId" from inv."StockDocumentItems" where "DocumentId"='${r.made[0].id}' and "NeedId" is not null order by "Qty" desc, "LineNo"`).split(/\r?\n/).map((row) => row.replace(' | ', '|')).join(' ');
    const all = `5|${five.id} 3|${three.id} 2|${other.id}`;

    for (const [what, lines] of Object.entries({
      'a changed quantity': [[a, 4], [a, 3], [b, 2]], 'the same total split otherwise': [[a, 6], [a, 2], [b, 2]], 'a removed line': [[a, 5], [a, 3]],
      'another item': [[a, 5], [a, 3], [a, 2]], 'an added line': [[a, 5], [a, 3], [b, 2], [b, 1]],
    })) {
      await expectError('PUT', `${path}/lines`, admin, linesOf(lines), 409, LOCK);
      eq(linked(), all, `${what} is refused, nothing changed`);
    }
    await api('PUT', `${path}/lines`, admin, linesOf([[a, 3], [b, 2], [a, 5]]), [204]);
    eq(linked(), all, 'the same lines in another order keep each need');

    const { header: h, beneficiaryId } = await api('GET', `/api/inventory/documents/${r.made[0].id}`, admin);
    const head = (o) => ({ postingDate: h.postingDate, sourceWarehouseId: h.sourceWarehouseId, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: 'Family', familyId: n2.id, beneficiaryId, purchaseOrderId: null, reason: null, referenceNumber: null, notes: null, ...o });
    const stranger = await makeFamily('قفل', [['ابن', 'Son', 'Male']]);
    await expectError('PUT', path, admin, head({ familyId: stranger.id, beneficiaryId: null }), 409, LOCK);
    await expectError('PUT', path, admin, head({ issueTo: 'Internal', familyId: null, beneficiaryId: null, reason: 'KPROOF' }), 409, LOCK);
    await api('PUT', path, admin, head({ sourceWarehouseId: f.ids.store, notes: 'KPROOF ملاحظة' }), [204]);
    const again = await press('issue', [five.id, three.id, other.id]);
    eq(`${again.made.length} ${again.refused.map((x) => x.code).join(' ')}`, '0 Need.HasLiveDocument Need.HasLiveDocument Need.HasLiveDocument', 'no second issue while the Draft waits');
    await api('POST', `${path}/submit`, admin, {});
    for (const need of [five, three, other]) await becomes(need.id, 2, 'Completed');
    eq(`${free(a, f.ids.main)} ${free(a, f.ids.store)} ${free(b, f.ids.store)}`, '20.000 12.000 18.000', 'the changed warehouse gave the need\'s own quantities, once');

    // The way out: delete the Draft, and the need can be executed again.
    const redo = await issueNeed(n2.id, a, { quantity: 1, warehouseId: f.ids.main });
    const waiting = await press('issue', [redo.id], creator);
    await api('DELETE', `/api/inventory/stock-issues/${waiting.made[0].id}`, admin, undefined, [204]);
    eq((await press('issue', [redo.id])).made[0]?.status, 'Submitted', 'a deleted Draft frees its need');

    // Money: amount and payee locked, account and texts free.
    const need = await moneyNeed(n3.id, 45);
    const clerk = await caller('nwflockfin', ['Finance.Transactions.Create', 'Finance.Transactions.View', 'Finance.Funds.AllFunds', 'Beneficiaries.Needs.ViewMoney']);
    const exp = (await spend([need.id], clerk)).made[0];
    eq(exp?.status, 'Draft', 'a waiting expense');
    const t = await txn(clerk, exp.id);
    const second = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق بديل ${tag}`, fundId: FUND.general(), opening: 500 });
    const edit = (o) => ({ date: t.date, amount: 45, accountId: cash, categoryId: needAid, paymentMethod: null, payeeFamilyId: n3.id, reference: t.reference, notes: null, ...o });
    for (const o of [{ amount: 44 }, { payeeFamilyId: stranger.id }, { payeeFamilyId: null, payeeText: 'KPROOF' }]) {
      await expectError('PUT', `/api/finance/transactions/${exp.id}`, clerk, edit(o), 409, LOCK);
    }
    await api('PUT', `/api/finance/transactions/${exp.id}`, clerk, edit({ accountId: second, notes: 'KPROOF بيان' }), [204]);
    await submit(admin, exp.id);
    await becomes(need.id, 2, 'Completed by the edited expense');
    eq(balanceOf(second), 455, 'paid from the account chosen on the Draft');

    // A lending that waits for its pledge: its units and person are locked.
    await registerUnits(lendable, 2);
    const loan = await create(n2.id, { categoryId: leaf.appliances, itemId: lendable, quantity: 1 });
    const was = sql1(`select coalesce((select "Value" from inv."Settings" where "Key"='Lending.PledgeRequired'), 'false')`);
    await setSetting('Lending.PledgeRequired', 'true');
    try {
      const made = (await press('lend', [loan.id])).made[0];
      eq(made?.status, 'Draft', 'a waiting lending');
      const item = sql1(`select "Id" from inv."LendingItems" where "LendingId"='${made.id}'`);
      const spare = sql1(`select "Id" from inv."LendableUnits" where "ItemId"='${lendable}' and "Status"=1 and "Id" not in (select "UnitId" from inv."LendingItems" where "LendingId"='${made.id}') limit 1`);
      ok(spare, 'a spare unit to try');
      await expectError('DELETE', `/api/inventory/lendings/items/${item}`, admin, undefined, 409, LOCK);
      await expectError('POST', `/api/inventory/lendings/${made.id}/items`, admin, { unitId: spare, notes: null }, 409, LOCK);
    } finally {
      await setSetting('Lending.PledgeRequired', was);
    }
  });

  await s.proof('70', 'the preview of a press: the same plan the press then makes, nothing written, reasons for the needs left out; a chosen warehouse or account is used', async () => {
    const [A, B] = [await f.product('NWF70A'), await f.product('NWF70B')];
    await f.receipt(f.ids.main, [[A, 10, 10]]);
    await f.receipt(f.ids.store, [[A, 4, 10]]);
    const fam2 = await makeFamily('معاينة ثانية');
    const first = await issueNeed(n2.id, A, { quantity: 6, warehouseId: f.ids.main });
    const second = await issueNeed(fam2.id, A, { quantity: 6, warehouseId: f.ids.main });
    const third = await issueNeed(fam2.id, A, { quantity: 6, warehouseId: f.ids.main });
    const none = await issueNeed(n2.id, B, { quantity: 3, warehouseId: f.ids.main });
    const stock = [first.id, second.id, third.id, none.id];
    const rows = () => sql1(`select (select count(*) from inv."StockDocuments") || ' ' || (select count(*) from inv."Lendings") || ' ' || (select count(*) from inv."PurchaseOrders")
      || ' ' || (select count(*) from fin."FinancialTransactions") || ' ' || (select sum("ActualQty") from inv."StockBalances") || ' ' || (select sum("Balance") from fin."FinancialAccounts")`);
    const ask = (route, needIds, more = {}, token = admin, expected = [200]) => api('POST', `${route}/from-needs/preview`, token, { needIds, ...more }, expected);
    const [ISSUE, LEND, BUY, SPEND] = ['/api/inventory/stock-issues', '/api/inventory/lendings', '/api/inventory/purchase-orders', '/api/finance/expenses'];

    // Issue: 14 in stock, 6 + 6 fit (the second over two warehouses), the third does not.
    const before = rows();
    const plan = await ask(ISSUE, stock);
    eq(rows(), before, 'the preview wrote nothing');
    eq(plan.made.length, 0, 'nothing made');
    eq(plan.planned.flatMap((d) => d.lines).reduce((n, l) => n + l.qty, 0), 12, 'two needs planned');
    eq(plan.planned.every((d) => d.finishes && d.requiredFile === null), true, 'each would be finished');
    ok(plan.planned.flatMap((d) => d.lines).every((l) => l.before - l.qty === l.after && l.after >= 0), 'before - quantity = after, never below zero');
    eq(plan.refused.map((x) => x.code).join(' '), 'Need.NotAvailable Need.NotAvailable', 'the two that do not fit, with the reason');
    ok(plan.warehouses.some((w) => w.id === f.ids.store && w.nameAr), 'the warehouses to choose from');
    const shape = (d, needs) => `${d}:${[...needs].sort().join()}`;
    const done = await press('issue', stock);
    const real = done.made.map((d) => shape(sql1(`select "SourceWarehouseId" from inv."StockDocuments" where "Id"='${d.id}'`), d.needIds)).sort().join(' ');
    eq(real, plan.planned.map((d) => shape(d.warehouseId, new Set(d.lines.map((l) => l.needId)))).sort().join(' '), 'the press makes what the preview said');
    eq(done.refused.map((x) => x.needId).join(), plan.refused.map((x) => x.needId).join(), 'and leaves out the same needs');

    // A chosen warehouse is used; one the caller can't issue from is refused, never replaced.
    await f.receipt(f.ids.store, [[B, 5, 10]]);
    await f.receipt(f.ids.main, [[B, 5, 10]]);
    const pick = { warehouses: [{ needId: none.id, warehouseId: f.ids.store }] };
    eq((await ask(ISSUE, [none.id], pick)).planned[0]?.warehouseId, f.ids.store, 'the preview takes the chosen warehouse');
    const bad = { warehouses: [{ needId: none.id, warehouseId: sql1('select gen_random_uuid()') }] };
    eq((await ask(ISSUE, [none.id], bad)).refused[0]?.code, 'Warehouse.NotFound', 'an unknown warehouse is refused');
    const chosen = await api('POST', `${ISSUE}/from-needs`, admin, { needIds: [none.id], ...pick }, [200]);
    eq(sql1(`select "SourceWarehouseId" from inv."StockDocuments" where "Id"='${chosen.made[0].id}'`), f.ids.store, 'the press takes it too');
    eq(sql1(`select "WarehouseId" from ben."Needs" where "Id"='${none.id}'`), f.ids.main, 'the need keeps its own warehouse');

    // The proof setting: only the file is missing. Without Submit it is a Draft and no file is asked for.
    const waits = await issueNeed(n2.id, B, { quantity: 1, warehouseId: f.ids.main });
    const keeper = await caller('nwfprevkeep', ['Inventory.StockEntries.Create', 'Inventory.Beneficiaries.View']);
    const wasProof = sql1(`select coalesce((select "Value" from inv."Settings" where "Key"='Inventory.RequireDistributionProof'), 'false')`);
    await setSetting('Inventory.RequireDistributionProof', 'true');
    try {
      const d = (await ask(ISSUE, [waits.id])).planned[0];
      eq(`${d.finishes} ${d.requiredFile}`, 'false DistributionProof', 'the proof is asked for');
      const k = await ask(ISSUE, [waits.id], {}, keeper);
      eq(`${k.planned.length} ${k.planned[0]?.finishes} ${k.planned[0]?.requiredFile}`, '1 false null', 'no file asked of someone who could not finish it');
    } finally {
      await setSetting('Inventory.RequireDistributionProof', wasProof);
    }

    // Lending: two needs never plan the same unit; the pledge.
    const units = (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: `KPROOF-NWF للإعارة معاينة ${tag}`, itemGroupId: f.ids.category, stockUomId: piece, isTemplate: false, attributeIds: null, description: null,
    })).id;
    await api('PUT', `/api/inventory/items/${units}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);
    await registerUnits(units, 1);
    const l1 = await create(n2.id, { categoryId: leaf.appliances, itemId: units, quantity: 1 });
    const l2 = await create(fam2.id, { categoryId: leaf.appliances, itemId: units, quantity: 1, receiverName: 'KPROOF-NWF مستلم' });
    const quiet = rows();
    const loans = await ask(LEND, [l1.id, l2.id]);
    eq(`${loans.planned.length} ${loans.planned[0]?.finishes} ${loans.refused.map((x) => x.code).join()}`, '1 true Need.NotAvailable', 'one unit, one lending');
    const wasPledge = sql1(`select coalesce((select "Value" from inv."Settings" where "Key"='Lending.PledgeRequired'), 'false')`);
    await setSetting('Lending.PledgeRequired', 'true');
    try {
      eq((await ask(LEND, [l1.id])).planned[0]?.requiredFile, 'Pledge', 'the pledge is asked for');
    } finally {
      await setSetting('Lending.PledgeRequired', wasPledge);
    }
    const order = await ask(BUY, [third.id]);
    eq(`${order.planned.length} ${order.planned[0]?.lines[0]?.qty}`, '1 4', 'a purchase of the missing quantity (6 needed, 2 left)');

    // Money: the balance runs down over the preview's own expenses.
    const purse = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق معاينة ${tag}`, fundId: FUND.general(), opening: 100 });
    const m1 = await moneyNeed(n3.id, 70, { accountId: purse });
    const m2 = await moneyNeed(fam2.id, 20, { accountId: purse });
    const m3 = await moneyNeed(n2.id, 60, { accountId: purse });
    const pay = await ask(SPEND, [m1.id, m2.id, m3.id]);
    eq(rows(), quiet.replace(/\S+$/, sql1('select sum("Balance") from fin."FinancialAccounts"')), 'no document, no stock and no money moved');
    ok(pay.planned.every((d) => d.accountNameAr && d.categoryNameAr && d.finishes && d.before - d.amount === d.after && d.after >= 0), 'account, category, before and after');
    ok(pay.refused.length >= 1 && pay.refused.every((x) => x.code === 'Finance.InsufficientBalance'), 'what the balance does not cover is left out');
    const paid = await spend([m1.id, m2.id, m3.id]);
    eq(paid.made.flatMap((d) => d.needIds).sort().join(), pay.planned.flatMap((d) => d.needIds).sort().join(), 'the press pays what the preview said');
    const left = pay.refused[0].needId;
    const choose = { accounts: [{ needId: left, accountId: cash }] };
    const clerk = await caller('nwfprevclerk', ['Finance.Transactions.Create', 'Finance.Funds.AllFunds', 'Beneficiaries.Needs.ViewMoney']);
    const m4 = await moneyNeed(n3.id, 5);
    eq((await ask(SPEND, [m4.id], {}, clerk)).planned[0]?.finishes, false, 'without Submit it would stay a Draft');
    eq((await ask(SPEND, [left], choose)).planned[0]?.accountId, cash, 'the chosen account in the preview');
    const other = await api('POST', `${SPEND}/from-needs`, admin, { needIds: [left], ...choose }, [200]);
    eq(sql1(`select "AccountId" from fin."FinancialTransactions" where "Id"='${other.made[0].id}'`), cash, 'and in the expense');
    await becomes(left, 2, 'Completed from the chosen account');

    // One family, one account: what the balance covers is paid in one expense, only the rest is left out.
    const thin = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق محدود ${tag}`, fundId: FUND.general(), opening: 50 });
    const [s1, s2, s3] = [await moneyNeed(n3.id, 30, { accountId: thin }), await moneyNeed(n3.id, 900, { accountId: thin }), await moneyNeed(n3.id, 20, { accountId: thin })];
    const split = await ask(SPEND, [s1.id, s2.id, s3.id]);
    eq(`${split.planned.length} ${split.planned[0]?.amount} ${split.planned[0]?.after} ${split.refused.map((x) => x.needId === s2.id).join()}`, '1 50 0 true', 'the preview leaves out only the need the balance can not cover');
    const kept = await spend([s1.id, s2.id, s3.id]);
    eq(`${kept.made.length} ${kept.made[0]?.needIds.length} ${kept.refused.map((x) => `${x.needId === s2.id} ${x.code}`).join()}`, '1 2 true Finance.InsufficientBalance', 'and so does the press');
    eq(balanceOf(thin), 0, 'the two needs were paid');

    // A need with no account at all: refused, then executed with the account chosen in the confirmation.
    const bare = await moneyNeed(n3.id, 7);
    sql(`update ben."Needs" set "AccountId"=null, "FundId"=null where "Id"='${bare.id}'`);
    eq((await ask(SPEND, [bare.id])).refused[0]?.code, 'Need.Incomplete', 'no account: left out');
    eq((await api('POST', `${SPEND}/from-needs`, admin, { needIds: [bare.id], accounts: [{ needId: bare.id, accountId: cash }] }, [200])).made.length, 1, 'the chosen account completes it');
    await assertBalanced('70');
  });

  await s.proof('71', 'the work list: whose turn each need is, for the admin, the store, Finance and who only registers; the tabs, their counts and the rows agree', async () => {
    const fam = await makeFamily('قائمة عمل');
    const [full, empty] = [await f.product('NWF71 متاح'), await f.product('NWF71 بلا رصيد')];
    await f.receipt(f.ids.main, [[full, 20, 10]]);
    const ready = await issueNeed(fam.id, full, { quantity: 1 });
    const short = await issueNeed(fam.id, empty, { quantity: 2 });
    const bought = await issueNeed(fam.id, empty, { quantity: 1 });
    await press('buy', [bought.id]);
    const money = await moneyNeed(fam.id, 11);
    const bare = await moneyNeed(fam.id, 12);
    const noItem = await moneyNeed(fam.id, 13);
    sql(`update ben."Needs" set "AccountId"=null, "FundId"=null where "Id"='${bare.id}'; update ben."Needs" set "ExpenseCategoryId"=null where "Id"='${noItem.id}'`);
    const drafter = await caller('nwfdraft', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    const waiting = await issueNeed(fam.id, full, { quantity: 1 });
    eq((await press('issue', [waiting.id], drafter)).made[0]?.status, 'Draft', 'a Draft issue waits');
    const [old, last] = [await issueNeed(fam.id, full, { quantity: 1 }), await issueNeed(fam.id, full, { quantity: 1 })];
    for (const n of [old, last]) {
      await press('issue', [n.id]);
      await becomes(n.id, 2, 'finished');
    }
    const store = await caller('nwfturnstore', ['Inventory.Beneficiaries.View', 'Inventory.StockEntries.Create', 'Inventory.StockEntries.Submit']);
    const purse = await caller('nwfturnmoney', ['Beneficiaries.Needs.ViewMoney', 'Finance.Transactions.Create', 'Finance.Funds.AllFunds']);
    const rec = await caller('nwfturnrec', ['Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Update']);
    const named = { ready, short, bought, money, bare, noItem, waiting, old, last };
    const expected = [
      [admin, 'admin', { ready: 'Now', short: 'Step', bought: 'Step', money: 'Now', bare: 'Now', noItem: 'Step', waiting: 'Step', old: 'Done', last: 'Done' }],
      [store, 'store', { ready: 'Now', short: 'Other Stock', bought: 'Other Stock', money: 'Other Finance', bare: 'Other Finance', noItem: 'Other Data', waiting: 'Step', old: 'Done', last: 'Done' }],
      [drafter, 'drafter', { ready: 'Now', short: 'Other Stock', bought: 'Other Stock', money: 'Other Finance', bare: 'Other Finance', noItem: 'Other Data', waiting: 'Other Stock', old: 'Done', last: 'Done' }],
      [purse, 'Finance', { money: 'Now', bare: 'Now', noItem: 'Other Data' }],
      [rec, 'registers only', { ready: 'Other Stock', short: 'Other Stock', bought: 'Other Stock', money: 'Other Finance', bare: 'Other Finance', noItem: 'Step', waiting: 'Other Stock', old: 'Done', last: 'Done' }],
    ];
    for (const [token, who, want] of expected) {
      const rows = (await list(`familyId=${fam.id}`, token)).data;
      const got = Object.fromEntries(Object.entries(named).flatMap(([k, n]) => rows.filter((r) => r.id === n.id).map((r) => [k, [r.turn, r.waitsFor].filter(Boolean).join(' ')])));
      eq(JSON.stringify(got), JSON.stringify(want), `${who}: whose turn`);
      const counts = (await facets(`familyId=${fam.id}`, token)).byTurn;
      for (const t of ['Now', 'Step', 'Other', 'Done']) {
        const tab = await list(`familyId=${fam.id}&turn=${t}`, token);
        eq(tab.data.map((r) => r.id).sort().join(), rows.filter((r) => r.turn === t).map((r) => r.id).sort().join(), `${who}: the tab ${t} = its rows`);
        eq(`${tab.total} ${counts[t]}`, `${tab.data.length} ${tab.data.length}`, `${who}: the count of ${t}`);
      }
      eq((await api('GET', `/api/needs/${money.id}`, token)).need.turn, want.money.split(' ')[0], `${who}: the same turn on the need itself`);
    }
    eq((await list(`familyId=${fam.id}&turn=Done`)).data.map((r) => r.id).join(), `${last.id},${old.id}`, 'the finished needs, the newest first');
    eq((await list(`familyId=${fam.id}&turn=Step&tag=Buying`)).data.map((r) => r.id).join(), bought.id, 'a tab and a tag together');
    // What the tab promises, the press does.
    const now = (await list(`familyId=${fam.id}&turn=Now`)).data;
    eq((await press('issue', now.filter((n) => n.kind === 'Issue').map((n) => n.id))).refused.length, 0, 'every stock need of «الآن» is issued');
  });

  await s.proof('72', 'an expense type suggests its need category; expenses become needs that stay saved when the money is short', async () => {
    const name = `KPROOF-NWF نوع ${tag}`;
    const body = (o = {}) => ({ nameAr: name, sortOrder: 900, isActive: true, needCategoryId: leaf.appliances, ...o });
    const type = (await api('POST', '/api/expense-types', admin, body(), [201])).id;
    const picker = async () => (await api('GET', '/api/families/lookups/case/expense-types', admin)).find((t) => t.id === type);
    eq((await picker()).needCategoryId, leaf.appliances, 'the picker carries the suggestion');
    await expectError('PUT', `/api/expense-types/${type}`, admin, body({ needCategoryId: ROOT.appliances }), 400, 'Need.CategoryNotSelectable');
    await expectError('PUT', `/api/expense-types/${type}`, admin, body({ needCategoryId: sql1('select gen_random_uuid()') }), 404, 'NeedCategory.NotFound');
    eq((await picker()).needCategoryId, leaf.appliances, 'a refused change keeps it');
    sql(`update ben."NeedCategories" set "IsActive"=false where "Id"='${leaf.appliances}'`);
    try {
      await api('PUT', `/api/expense-types/${type}`, admin, body({ nameAr: `${name} ب` }), [204]);
      await expectError('POST', '/api/expense-types', admin, body({ nameAr: `${name} ج` }), 409, 'Need.CategoryInactive');
    } finally {
      sql(`update ben."NeedCategories" set "IsActive"=true where "Id"='${leaf.appliances}'`);
    }
    await api('PUT', `/api/expense-types/${type}`, admin, body({ needCategoryId: null }), [204]);
    eq((await picker()).needCategoryId, null, 'the suggestion can be removed');

    // «حفظ وتنفيذ»: the needs are saved first, so a short account loses nothing and the expense stays open.
    const fam = await makeFamily('مصروفات');
    await saveExpenses(fam.id, [{ amount: 30, note: 'KPROOF إيجار' }, { amount: 45, note: 'KPROOF كبير' }]);
    const lines = (await expenses(fam.id)).lines;
    const [small, big] = [lines.find((l) => l.amount === 30), lines.find((l) => l.amount === 45)];
    const made = await toNeeds(fam.id, [financeRow(small.id, 30, 'Keep', { accountId: cash, expenseCategoryId: needAid }), financeRow(big.id, 900000000, 'Keep', { accountId: cash, expenseCategoryId: needAid })]);
    const pressed = await spend(made.map((n) => n.id));
    eq(`${pressed.made.length} ${pressed.refused.map((r) => `${r.needId === made[1].id} ${r.code}`).join()}`, '1 true Finance.InsufficientBalance', 'the small one is paid, the big one refused');
    await becomes(made[0].id, 2, 'paid');
    eq((await read(made[1].id)).need.status, 'Draft', 'the refused need stays saved');
    ok((await expenses(fam.id)).lines.every((l) => l.status === 'Open'), 'both monthly expenses stay open');
    eq((await toNeeds(fam.id, [financeRow(small.id, 30)])).length, 1, 'a paid expense can be converted again');
  });

  await s.proof('73', '«عكس» from a need: every connected issue and need, all or nothing; an expense reversed and posted in one call', async () => {
    const STOCK = '/api/inventory/stock-issues/undo-need';
    const MONEY = '/api/finance/expenses/undo-need';
    const undo = (route, needId, reason = 'KPROOF-NWF عكس', token = admin) => api('POST', route, token, { needId, reason });
    const look = (route, needId) => api('POST', `${route}/preview`, admin, { needId });
    const item = await f.product('NWF73');
    await f.receipt(f.ids.main, [[item, 3, 10]]);
    await f.receipt(f.ids.store, [[item, 7, 10]]);
    const fam = await makeFamily('عكس');
    const small = await issueNeed(fam.id, item, { quantity: 2, warehouseId: f.ids.main });
    const big = await issueNeed(fam.id, item, { quantity: 6, warehouseId: f.ids.main });
    const made = (await press('issue', [small.id, big.id])).made;
    eq(made.length, 2, 'two issues: the big need is split, the small one shares an issue with it');
    await becomes(small.id, 2, 'the small need Completed');
    await becomes(big.id, 2, 'the split need Completed');
    const seen = await look(STOCK, small.id);
    eq(`${seen.documents.map((d) => d.id).sort()} ${seen.needs.map((n) => n.id).sort()} ${seen.finishes}`, `${made.map((d) => d.id).sort()} ${[small.id, big.id].sort()} true`, 'the preview names both issues and both needs');
    eq(needStatus(small.id), '2', 'the preview changes nothing');
    await expectError('POST', STOCK, admin, { needId: small.id, reason: ' ' }, 400, null);

    // One issue has a return: its cancel is refused, so neither is cancelled.
    const back = await api('POST', `/api/inventory/stock-issues/${made[1].id}/return`, admin, undefined, [201]);
    await api('POST', `/api/inventory/stock-issues/${back.id}/submit`, admin, {});
    await expectError('POST', STOCK, admin, { needId: big.id, reason: 'KPROOF' }, 409, 'Doc.HasReturns');
    eq(sql(`select "Status" from inv."StockDocuments" where "Id" in ('${made[0].id}','${made[1].id}')`), '2\n2', 'both issues still stand');
    await f.cancelEntry(back.id);
    const done = await undo(STOCK, big.id);
    eq(done.documents.length, 2, 'both issues cancelled in one call');
    await becomes(small.id, 4, 'the small need is reversed');
    await becomes(big.id, 4, 'the split need is reversed');
    eq(`${free(item, f.ids.main)} ${free(item, f.ids.store)}`, '3.000 7.000', 'all the stock came back');
    await expectError('POST', STOCK, admin, { needId: big.id, reason: 'KPROOF' }, 409, 'Doc.NotSubmitted');

    const [m1, m2] = [await moneyNeed(fam.id, 20), await moneyNeed(fam.id, 30)];
    await spend([m1.id, m2.id]);
    await becomes(m1.id, 2, 'paid');
    const paid = balanceOf(cash);
    eq((await look(MONEY, m1.id)).needs.map((n) => n.amount).sort().join(), '20,30', 'the preview names both needs of the expense');
    eq((await undo(MONEY, m1.id)).finishes, true, 'reversed and posted');
    await becomes(m1.id, 4, 'the need is reversed');
    await becomes(m2.id, 4, 'and the other need of the expense');
    eq(balanceOf(cash), paid + 50, 'the money came back');
    await expectError('POST', MONEY, admin, { needId: m1.id, reason: 'KPROOF' }, 409, 'Finance.InvalidTransition');

    const m3 = await moneyNeed(fam.id, 15);
    const expense3 = (await spend([m3.id])).made[0].id;
    await becomes(m3.id, 2, 'paid');
    await reverse(admin, expense3, 'KPROOF-NWF مسودة');
    const waiting = await look(MONEY, m3.id);
    ok(waiting.waitingNumber, 'a Draft reversal already waits');
    eq((await undo(MONEY, m3.id)).waitingNumber, waiting.waitingNumber, 'the waiting reversal is the one finished');
    await becomes(m3.id, 4, 'reversed by it');

    // The account was closed after the payment: the posting is refused, and no Draft reversal is left to block the next try.
    const purse = await createAccount(admin, { nameAr: `KPROOF-NWF صندوق مغلق ${tag}`, fundId: FUND.general(), opening: 40 });
    const m4 = await moneyNeed(fam.id, 40, { accountId: purse });
    const expense4 = (await spend([m4.id])).made[0].id;
    await becomes(m4.id, 2, 'paid');
    const reversals = () => sql1(`select count(*) from fin."FinancialTransactions" where "ReversesTransactionId"='${expense4}'`);
    await api('POST', `/api/finance/accounts/${purse}/status`, admin, { isActive: false });
    await expectError('POST', MONEY, admin, { needId: m4.id, reason: 'KPROOF' }, 409, 'Finance.AccountInactive');
    eq(`${reversals()} ${needStatus(m4.id)}`, '0 2', 'no Draft reversal left behind, the need still Completed');
    await api('POST', `/api/finance/accounts/${purse}/status`, admin, { isActive: true });

    // Someone who may reverse but not post: a Draft reversal waits, said so before and after; a second try is refused.
    const half = await caller('nwfundohalf', ['Beneficiaries.Needs.ViewMoney', 'Finance.Transactions.View', 'Finance.Transactions.Reverse', 'Finance.Funds.AllFunds']);
    eq((await api('POST', `${MONEY}/preview`, half, { needId: m4.id })).finishes, false, 'the preview says the reversal will wait');
    const left = await undo(MONEY, m4.id, 'KPROOF-NWF ينتظر', half);
    eq(`${left.finishes} ${reversals()} ${needStatus(m4.id)}`, 'false 1 2', 'one Draft reversal, the need not reversed yet');
    await expectError('POST', MONEY, half, { needId: m4.id, reason: 'KPROOF' }, 409, 'Finance.AlreadyReversed');
    eq((await undo(MONEY, m4.id)).waitingNumber, left.waitingNumber, 'finished by someone who may post');
    await becomes(m4.id, 4, 'reversed');

    const keeper = f.tokens.hr;
    await expectError('POST', STOCK, keeper, { needId: big.id, reason: 'KPROOF' }, 403, null);
    await expectError('POST', MONEY, keeper, { needId: m1.id, reason: 'KPROOF' }, 403, null);
    await expectError('POST', MONEY, admin, { needId: big.id, reason: 'KPROOF' }, 404, 'Need.NotFound');
  });

  await s.proof('74', 'the families list: what each family waits for now and when it last got something, for the admin, who only reads and who has no health; follow-up and its count agree', async () => {
    const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
    const row = async (id, token = admin) => {
      const number = sql1(`select "FamilyNumber" from ben."Families" where "Id"='${id}'`);
      const inList = (await api('GET', `/api/families?withNow=true&searchText=${number}`, token)).find((x) => x.id === id);
      const alone = await api('GET', `/api/families/${id}`, token);
      eq(JSON.stringify([inList.nextNeed ?? null, inList.lastAidOn ?? null]), JSON.stringify([alone.nextNeed ?? null, alone.lastAidOn ?? null]), 'the list row = the family read');
      return inList;
    };
    const now = async (id, token = admin) => { const x = (await row(id, token)).nextNeed; return x ? [x.number, x.turn, x.waitsFor].filter(Boolean).join(' ') : 'nothing'; };
    const followed = async (id, token = admin) => {
      const rows = await api('GET', '/api/families?followUp=true', token);
      eq((await api('GET', '/api/families/facets', token)).facets.followUp.yes, rows.length, 'the count of follow-up = its list');
      return rows.some((x) => x.id === id);
    };
    const reader = await caller('nwfnowread', ['Inventory.Beneficiaries.View']);
    const fam = await makeFamily('الآن');
    eq(`${await now(fam.id)} ${(await row(fam.id)).lastAidOn ?? '-'} ${await followed(fam.id)}`, 'nothing - false', 'a new family');
    const plain = (await api('GET', `/api/families?searchText=${encodeURIComponent(sql1(`select "FamilyNumber" from ben."Families" where "Id"='${fam.id}'`))}`, admin))[0];
    ok(plain.nextNeed == null && plain.lastAidOn == null, 'not asked for, not sent');

    const [full, empty] = [await f.product('NWF74 متاح'), await f.product('NWF74 بلا رصيد')];
    await f.receipt(f.ids.main, [[full, 10, 10]]);
    const short = await issueNeed(fam.id, empty, { priority: 'Urgent' });
    eq(await now(fam.id), `${short.number} Step`, 'short of stock: the buyer\'s step');
    const ready = await issueNeed(fam.id, full, { quantity: 1 });
    const urgent = await issueNeed(fam.id, full, { quantity: 1, priority: 'Urgent' });
    eq(await now(fam.id), `${urgent.number} Now`, 'what can be done now first, the urgent before the older');
    eq((await row(fam.id)).nextNeed.titleAr, sql1(`select "NameAr" from inv."Items" where "Id"='${full}'`), 'named by its item');
    eq(`${(await now(fam.id, reader)).split(' ').slice(1).join(' ')} ${await followed(fam.id, reader)} ${await followed(fam.id)}`, 'Other Stock false true', 'who only reads: another\'s turn, no follow-up');

    // Aid: an issue counts from its submit, and stops counting once undone.
    await press('issue', [ready.id, urgent.id]);
    await becomes(ready.id, 2, 'issued');
    await becomes(urgent.id, 2, 'issued');
    eq((await row(fam.id)).lastAidOn, today, 'the issue is the last aid');
    await api('POST', '/api/inventory/stock-issues/undo-need', admin, { needId: ready.id, reason: 'KPROOF-NWF عكس' });
    await becomes(ready.id, 4, 'reversed');
    eq((await row(fam.id)).lastAidOn ?? null, null, 'an undone issue is no aid');

    const paid = await moneyNeed(fam.id, 9);
    await spend([paid.id]);
    await becomes(paid.id, 2, 'paid');
    eq((await row(fam.id, reader)).lastAidOn, today, 'a paid need counts, for who sees no money too');
    await api('POST', '/api/finance/expenses/undo-need', admin, { needId: paid.id, reason: 'KPROOF-NWF عكس' });
    await becomes(paid.id, 4, 'reversed');
    eq((await row(fam.id)).lastAidOn ?? null, null, 'a reversed payment is no aid');

    // The other modules' own rows, straight from the tables: the list's date is the latest of them all.
    const rows = (await api('GET', '/api/families?withNow=true&includeInactive=true', admin)).filter((x) => x.lastAidOn);
    const want = new Map(sql(`
      with own as (
        select "FamilyId" fid, max("PostingDate") d from inv."StockDocuments" where "DocType"=3 and "Status"=2 and "IsActive" and not "IsReturn" and "FamilyId" is not null group by 1
        union all select "FamilyId", max("LentOn") from inv."Lendings" where "Status" in (2,3,4) group by 1
        union all select l."FamilyId", max(coalesce(d."ActualDate", d."PlannedDate")) from kit."MealDistributionLines" l join kit."MealDistributions" d on d."Id"=l."DistributionId" where d."Status"=4 and l."FamilyId" is not null and coalesce(l."DeliveredQty",1)>0 group by 1
        union all select "PayeeFamilyId", max("Date") from fin."FinancialTransactions" where "Type"=2 and "Status"=3 and "ReversedByTransactionId" is null and "PayeeFamilyId" is not null group by 1
        union all select "FamilyId", max(("ConfirmedAtUtc" at time zone 'Africa/Cairo')::date) from spn."OrderLines" where "Delivery"=2 and "ConfirmedAtUtc" is not null and "FamilyId" is not null group by 1
        union all select "FamilyId", max("StatusDate") from ben."Needs" where "Kind"=3 and "Status"=2 group by 1),
      shown as (select fid, d from own union all select b."MergedIntoId", o.d from own o join ben."Families" b on b."Id"=o.fid where b."MergedIntoId" is not null)
      select fid || '|' || max(d) from shown group by fid`).split('\n').filter(Boolean).map((x) => x.split('|')));
    eq(rows.map((x) => `${x.id} ${x.lastAidOn}`).sort().join(), [...want].map(([id, d]) => `${id} ${d}`).sort().join(), `${want.size} families: the same dates as the tables`);
    log(`nwf 74: ${want.size} families with aid compared with the tables`);

    // A medical need stays hidden: neither what the family waits for, nor a reason to follow it up.
    const ill = await makeFamily('طبي الآن');
    await create(ill.id, { beneficiaryId: ill.head.id, categoryId: leaf.medical, itemId: full, quantity: 1 });
    const store = await caller('nwfnowstore', ['Inventory.Beneficiaries.View', 'Inventory.StockEntries.Create', 'Inventory.StockEntries.Submit']);
    eq(`${(await now(ill.id)).split(' ')[1]} ${await now(ill.id, store)} ${await followed(ill.id, store)}`, 'Now nothing false', 'the medical need, with and without health');

    const study = await makeFamily('بحث');
    await api('PUT', `/api/families/${study.id}/research`, admin, { researcherName: 'KPROOF باحث', researchDate: null, researcherOpinion: 'NeedsCompletion', aidInKind: false, aidCash: false }, [204]);
    eq(`${await followed(study.id, reader)}`, 'true', 'a research to complete is a follow-up');

    // «قائمة الانتظار»: the family itself, or one of its people.
    const waits = async (id) => {
      const rows = await api('GET', '/api/families?onWaitingList=true', reader);
      eq((await api('GET', '/api/families/facets', reader)).facets.onWaitingList.yes, rows.length, 'the count of the waiting = their list');
      return rows.some((x) => x.id === id);
    };
    eq(`${await waits(study.id)} ${await waits(ill.id)}`, 'false false', 'nobody waits');
    await api('POST', `/api/families/${study.id}/status`, admin, { status: 'Waiting', reason: 'KPROOF' }, [204]);
    await api('POST', `/api/families/${ill.id}/beneficiaries/${ill.head.id}/waiting`, admin, { isWaiting: true, reason: 'KPROOF' }, [204]);
    eq(`${await waits(study.id)} ${await waits(ill.id)}`, 'true true', 'a waiting family, and a family with a waiting person');

    // A phone finds its family, however it was typed; four digits are no phone.
    sql(`update ben."Families" set "Phone"='0109 974-0001' where "Id"='${study.id}'`);
    sql(`update ben."Beneficiaries" set "Phone"='01099740002' where "Id"='${ill.head.id}'`);
    const find = async (text) => (await api('GET', `/api/families?searchText=${encodeURIComponent(text)}`, reader)).filter((x) => [study.id, ill.id].includes(x.id));
    eq((await find('01099740001')).map((x) => `${x.id} ${x.matchedBeneficiary?.id ?? '-'}`).join(), `${study.id} -`, 'by the family phone');
    eq((await find('٠١٠٩٩ ٧٤٠ ٠٠٢')).map((x) => `${x.id} ${x.matchedBeneficiary?.id ?? '-'}`).join(), `${ill.id} ${ill.head.id}`, 'by a person phone, naming the person');
    eq((await find('9974')).length, 0, 'too short for a phone');

    await api('POST', `/api/families/${study.id}/status`, admin, { status: 'Suspended', reason: 'KPROOF' }, [204]);
    eq(`${await followed(study.id, reader)}`, 'false', 'a stopped family is not followed up');
  });

  await s.proof('75', 'the family file\'s aid: every kind in one list, newest first, one gift one row; the medical need and its documents hidden without health', async () => {
    const aid = (id, token = admin, q = '') => api('GET', `/api/families/${id}/aid${q}`, token);
    const say = (rows) => rows.map((x) => `${x.kind}:${x.id}:${x.state}`).sort().join('\n');
    const total = async (id, token = admin) => (await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/families/${id}/aid?page=0&pageSize=2`, { headers: { Authorization: `Bearer ${token}` } })).headers.get('x-total-count');
    const [bed, box, drug] = [await f.product('NWF75 سرير'), await f.product('NWF75 كرتونة'), await f.product('NWF75 دواء')];
    await f.receipt(f.ids.main, [[bed, 10, 10], [box, 10, 10], [drug, 10, 10]]);
    const fam = await makeFamily('المساعدات');
    eq((await aid(fam.id)).length, 0, 'a new family got nothing');

    const open = await issueNeed(fam.id, bed, { quantity: 1 });
    const given = await issueNeed(fam.id, bed, { quantity: 1 });
    await press('issue', [given.id]);
    await becomes(given.id, 2, 'issued');
    await registerUnits(lendable, 1);
    const loan = await create(fam.id, { categoryId: leaf.appliances, itemId: lendable, quantity: 1 });
    const lending = (await press('lend', [loan.id])).made[0].id;
    await becomes(loan.id, 2, 'lent');
    const unit = (await lendingDetail(lending)).items[0];
    const direct = await f.familyIssue(fam.id, [[box, 2]]);
    const ill = await create(fam.id, { beneficiaryId: fam.head.id, categoryId: leaf.medical, itemId: drug, quantity: 2 });
    const illIssue = (await press('issue', [ill.id])).made[0].id;
    await becomes(ill.id, 2, 'the medicine issued');
    const back = await api('POST', `/api/inventory/stock-issues/${illIssue}/return`, admin, undefined, [201]);
    await api('POST', `/api/inventory/stock-issues/${back.id}/submit`, admin, {});

    const common = [`Need:${open.id}:Draft`, `Need:${given.id}:Completed`, `Lending:${unit.id}:Open`];
    const box2 = `Distribution:${direct.id}:Submitted`;
    const all = await aid(fam.id);
    eq(say(all), [...common, box2, `Need:${ill.id}:Completed`].sort().join('\n'), 'the admin: five gifts, five rows');
    ok(all.find((x) => x.id === direct.id).titleAr.includes('NWF75 كرتونة'), 'a distribution is named by its items');
    eq(all.find((x) => x.id === open.id).need.turn, 'Now', 'a need carries its live state');

    const reader = await caller('nwfaidread', ['Inventory.Beneficiaries.View']);
    eq(say(await aid(fam.id, reader)), [...common].sort().join('\n'), 'who reads families only: no distribution, no medical need');
    const store = await caller('nwfaidstore', ['Inventory.Beneficiaries.View', 'Inventory.StockEntries.View']);
    const seen = await aid(fam.id, store);
    eq(say(seen), [...common, box2].sort().join('\n'), 'who reads the stock documents too: the box');
    ok(!JSON.stringify(seen).includes('NWF75 دواء'), 'no document or return names the medicine');

    // Newest first, and the pages are the list.
    sql(`update ben."Needs" set "StatusDate"="StatusDate" - 40 where "Id"='${given.id}'`);
    const dated = await aid(fam.id);
    eq(dated.at(-1).id, given.id, 'the oldest last');
    eq(dated.map((x) => x.on).join(), dated.map((x) => x.on).sort().reverse().join(), 'newest first');
    const pages = [...await aid(fam.id, admin, '?page=0&pageSize=2'), ...await aid(fam.id, admin, '?page=1&pageSize=2'), ...await aid(fam.id, admin, '?page=2&pageSize=2')];
    eq(pages.map((x) => x.id).join(), dated.map((x) => x.id).join(), 'the pages, one after the other, are the list');
    eq(await total(fam.id), '5', 'the total');
    await expectError('GET', `/api/families/${fam.id}/aid?page=0&pageSize=501`, admin, undefined, 400, null);

    await returnItems(lending, [unit]);
    await becomes(loan.id, 5, 'the device is back');
    const after = (await aid(fam.id)).filter((x) => x.openId === lending || x.id === loan.id);
    eq(after.map((x) => `${x.kind} ${x.state} ${!!x.outcomeAr}`).join(), 'Lending Closed true', 'a returned device is still one row');
    await f.cancelEntry(direct.id);
    eq((await aid(fam.id)).find((x) => x.id === direct.id).state, 'Cancelled', 'a cancelled issue says so');

    // A medicine's issue cancelled, amended and submitted: amending copies no need, so the row must find it through the original.
    const sick = await makeFamily('إذن معدل');
    const sickBox = await f.familyIssue(sick.id, [[box, 1]]);
    const dose = await create(sick.id, { beneficiaryId: sick.head.id, categoryId: leaf.medical, itemId: drug, quantity: 2 });
    const doseIssue = (await press('issue', [dose.id])).made[0].id;
    await becomes(dose.id, 2, 'the dose issued');
    const plain = `Distribution:${sickBox.id}:Submitted`;
    const hidden = async (label) => {
      const rows = await aid(sick.id, store);
      eq(`${say(rows)} ${await total(sick.id, store)}`, `${plain} 1`, `without health, ${label}: the box only, and a total of one`);
      ok(!JSON.stringify(rows).includes('NWF75 دواء'), `without health, ${label}: the medicine is not named`);
    };
    await hidden('issued');
    await f.cancelEntry(doseIssue);
    await becomes(dose.id, 4, 'the dose reversed');
    const amended = await api('POST', `/api/inventory/stock-issues/${doseIssue}/amend`, admin, {}, [201]);
    await api('POST', `/api/inventory/stock-issues/${amended.id}/submit`, admin, {});
    await hidden('amended');
    const amendedRows = [plain, `Need:${dose.id}:Reversed`, `Distribution:${amended.id}:Submitted`];
    eq(say(await aid(sick.id)), [...amendedRows].sort().join('\n'), 'with health: the amended issue shows, its need stays reversed');
    const doseBack = await api('POST', `/api/inventory/stock-issues/${amended.id}/return`, admin, undefined, [201]);
    await api('POST', `/api/inventory/stock-issues/${doseBack.id}/submit`, admin, {});
    await hidden('returned');
    eq(say(await aid(sick.id)), [...amendedRows, `Distribution:${doseBack.id}:Returned`].sort().join('\n'), 'with health: its return shows');
    await f.cancelEntry(doseBack.id);
    eq(say(await aid(sick.id)), [...amendedRows].sort().join('\n'), 'a cancelled return is left out');

    // A device lent for a medical need: one row from the moment it is lent, and none without health.
    await registerUnits(lendable, 1);
    const device = await makeFamily('جهاز طبي');
    const breath = await create(device.id, { beneficiaryId: device.head.id, categoryId: leaf.medical, itemId: lendable, quantity: 1 });
    const deviceLoan = (await press('lend', [breath.id])).made[0].id;
    const deviceUnit = (await lendingDetail(deviceLoan)).items[0];
    const lentRows = await aid(device.id);
    eq(`${say(lentRows)} ${lentRows[0].warehouseId}`, `Lending:${deviceUnit.id}:Open ${f.ids.main}`, 'just lent: one row, with its warehouse');
    await becomes(breath.id, 2, 'the device lent');
    eq(say(await aid(device.id)), `Lending:${deviceUnit.id}:Open`, 'and still one once the need is completed');
    eq(`${(await aid(device.id, store)).length} ${await total(device.id, store)}`, '0 0', 'without health: no row, no count');
    ok(!JSON.stringify(await api('GET', `/api/families/${device.id}/lendings`, store)).includes(breath.id), 'the lendings tab does not send the need');

    // A lending from before needs had their own documents: no need id, only the migration's flag says its purpose is health data.
    // Historical, so it needs no signed pledge.
    await registerUnits(lendable, 1);
    const past = await makeFamily('إعارة قديمة');
    const pastUnit = sql1(`select "Id" from inv."LendableUnits" where "ItemId"='${lendable}' and "WarehouseId"='${f.ids.main}' and "Status"=1 order by "UnitNumber" limit 1`);
    const pastLoan = await api('POST', '/api/inventory/lendings', admin, {
      familyId: past.id, beneficiaryId: null, warehouseId: f.ids.main, purpose: 'KPROOF-NWF إعارة قديمة', periodType: 'Open', lentOn: null, expectedReturnDate: null,
      receiverName: 'KPROOF-NWF مستلم', receiverNationalId: null, receiverPhone: null, isHistorical: true, notes: null, unitIds: [pastUnit],
    }, [201]);
    await api('PUT', `/api/inventory/lendings/${pastLoan.id}/handover`, admin, { lentOn: null }, [204]);
    const pastRow = `Lending:${(await lendingDetail(pastLoan.id)).items[0].id}:Open`;
    eq(say(await aid(past.id, store)), pastRow, 'an old lending with an ordinary purpose shows without health');
    sql(`update inv."Lendings" set "PurposeIsSensitive"=true where "Id"='${pastLoan.id}'`);
    eq(sql1(`select "PurposeIsSensitive" and "NeedId" is null from inv."Lendings" where "Id"='${pastLoan.id}'`), 't', 'flagged, and no need on it');
    eq(`${(await aid(past.id, store)).length} ${await total(past.id, store)}`, '0 0', 'flagged as health data: absent without health, and not counted');
    eq(say(await aid(past.id)), pastRow, 'and present with it');
    eq((await api('GET', `/api/families/${past.id}/lendings`, store)).length, 0, 'the lendings tab leaves it out too');

    // A family merged into another: its finished records stay on it, and the other family's file lists them.
    const [into, gone] = [await makeFamily('المدموج فيها'), await makeFamily('المدموجة')];
    const goneNeed = await issueNeed(gone.id, bed, { quantity: 1 });
    await press('issue', [goneNeed.id]);
    await becomes(goneNeed.id, 2, 'issued before the merge');
    const goneBox = await f.familyIssue(gone.id, [[box, 1]]);
    const intoBox = await f.familyIssue(into.id, [[box, 1]]);
    await api('POST', `/api/families/${gone.id}/merge`, admin, {
      intoFamilyId: into.id, relations: [{ beneficiaryId: gone.head.id, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF-NWF دمج',
    }, [204]);
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${goneNeed.id}'`), gone.id, 'the finished need stays on the merged family');
    eq(say(await aid(into.id)), [`Need:${goneNeed.id}:Completed`, `Distribution:${goneBox.id}:Submitted`, `Distribution:${intoBox.id}:Submitted`].sort().join('\n'),
      'the aid of both families');

    await expectError('GET', `/api/families/${sql1('select gen_random_uuid()')}/aid`, admin, undefined, 404, 'Beneficiary.NotFound');
    await expectError('GET', `/api/families/${fam.id}/aid`, await caller('nwfaidnone', []), undefined, 403, null);
  });

  await s.proof('76', 'the family\'s lending routes without Members.Health: a device lent for a medical need is nowhere, an ordinary one everywhere', async () => {
    const name = `KPROOF-NWF عهد صحية ${tag}`; // makeFamily's name: finds this family alone in the families list
    const fam = await makeFamily('عهد صحية');
    const secretName = `KPROOF-NWF76 جهاز تنفس ${tag}`;
    const secret = (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: secretName, itemGroupId: f.ids.category, stockUomId: piece, isTemplate: false, attributeIds: null, description: null,
    })).id;
    await api('PUT', `/api/inventory/items/${secret}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);
    await registerUnits(secret, 1);
    await registerUnits(lendable, 1);

    // An ordinary device, lent to the head without a need (a need for a person is a medical one).
    const plainUnit = sql1(`select "Id" from inv."LendableUnits" where "ItemId"='${lendable}' and "WarehouseId"='${f.ids.main}' and "Status"=1 order by "UnitNumber" limit 1`);
    const plain = (await api('POST', '/api/inventory/lendings', admin, {
      familyId: fam.id, beneficiaryId: fam.head.id, warehouseId: f.ids.main, purpose: 'KPROOF-NWF عهدة عادية', periodType: 'Open', lentOn: null, expectedReturnDate: null,
      receiverName: 'KPROOF-NWF مستلم', receiverNationalId: null, receiverPhone: null, isHistorical: true, notes: null, unitIds: [plainUnit],
    }, [201])).id;
    await api('PUT', `/api/inventory/lendings/${plain}/handover`, admin, { lentOn: null }, [204]);

    // Two loans of the medical device: the first came back, the second is still out.
    const lendSecret = async (label) => {
      const need = await create(fam.id, { beneficiaryId: fam.head.id, categoryId: leaf.medical, itemId: secret, quantity: 1 });
      const lending = (await press('lend', [need.id])).made[0].id;
      await becomes(need.id, 2, label);
      return { need: need.id, lending };
    };
    const first = await lendSecret('the medical device lent');
    await returnItems(first.lending, (await lendingDetail(first.lending)).items);
    await becomes(first.need, 5, 'the medical device back');
    const second = await lendSecret('the medical device lent again');

    const upload = async (lending) => {
      const form = new FormData();
      const png = Uint8Array.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]);
      form.append('file', new Blob([png], { type: 'image/png' }), 'kproof-pledge.png');
      const r = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/inventory/lendings/${lending}/attachments?kind=Pledge`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
      eq(r.status, 200, 'a signed pledge uploaded');
    };
    await upload(plain);
    await upload(second.lending);

    const numberOf = (lending) => sql1(`select "Number" from inv."Lendings" where "Id"='${lending}'`);
    const plainNumber = numberOf(plain);
    const secretNumber = numberOf(second.lending);
    const returnNumber = sql1(`select "Number" from inv."LendingReturns" where "LendingId"='${first.lending}'`);
    const secretUnit = sql1(`select "UnitNumber" from inv."LendableUnits" where "ItemId"='${secret}'`);
    const secrets = () => [secretName, secretUnit, secretNumber, numberOf(first.lending), returnNumber, first.need, second.need, first.lending, second.lending,
      ...sql(`select "Number" from inv."RetirementRequests" where "SourceReturnId" in (select "Id" from inv."LendingReturns" where "LendingId" in ('${first.lending}', '${second.lending}'))`).split('\n').map((x) => x.trim()).filter(Boolean)];
    const names = (text, label) => { const found = secrets().filter((x) => text.includes(x)); ok(found.length === 0, `without health, ${label} names nothing of it (${found.join('، ') || 'nothing'})`); };

    const reader = await caller('nwflendread', ['Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Export']);
    const get = async (token, path) => {
      const r = await download(token, `/api/families/${fam.id}${path}`);
      eq(r.status, 200, `GET ${path || 'the family'}`);
      return r;
    };
    const json = async (token, path) => { const r = await get(token, path); return { data: JSON.parse(r.body.toString('utf8')), total: r.headers.get('x-total-count') }; };
    // Every route's figures on one line, and what the routes say as text.
    const look = async (token) => {
      const all = await json(token, '/lendings');
      const page = await json(token, '/lendings?page=0&pageSize=1');
      const member = await json(token, `/beneficiaries/${fam.head.id}/lendings`);
      const sum = (await json(token, '/lendings/summary')).data;
      const events = await json(token, '/lendings/events');
      const eventPage = await json(token, '/lendings/events?page=0&pageSize=1');
      const members = (await json(token, '/lendings/member-counts')).data;
      const pledges = (await json(token, '/lendings/attachments')).data;
      const head = (await json(token, '')).data;
      return {
        figures: `list ${all.data.length}/${all.total} page ${page.data.length}/${page.total} member ${member.data.length}/${member.total} `
          + `summary ${sum.openUnits} open ${sum.returnedOnTime + sum.returnedLate} back ${sum.totalUnitsEverLent} ever events ${events.data.length}/${events.total} page ${eventPage.data.length}/${eventPage.total} `
          + `head ${members[fam.head.id] ?? 0} family ${head.openLendingUnits} pledges ${pledges.length}`,
        text: JSON.stringify([all.data, member.data, events.data, pledges]),
        pledges,
      };
    };
    const csv = async (token) => (await get(token, '/lendings/export.csv')).body.toString('utf8');
    const statement = async (token, file) => {
      writeFileSync(`${OUT}/${file}`, (await get(token, '/lendings/statement')).body);
      return pdfText(`${OUT}/${file}`);
    };

    const full = await look(admin);
    eq(full.figures, 'list 3/3 page 1/3 member 3/3 summary 2 open 1 back 3 ever events 4/4 page 1/4 head 2 family 2 pledges 2', 'with health: the ordinary device and both loans of the medical one');
    ok([secretName, secretUnit, secretNumber, returnNumber].every((x) => full.text.includes(x)), 'with health: named');
    const fullCsv = await csv(admin);
    ok([secretName, secretNumber, returnNumber, plainNumber].every((x) => fullCsv.includes(x)), 'with health: the CSV has them all');
    const fullPdf = await statement(admin, 'lendings-admin.pdf');
    ok([secretNumber, plainNumber].every((x) => fullPdf.includes(x)), 'with health: the statement has them all');
    const secretPledge = full.pledges.find((x) => x.lendingId === second.lending).attachmentId;
    const plainPledge = full.pledges.find((x) => x.lendingId === plain).attachmentId;
    await get(admin, `/lendings/attachments/${secretPledge}`);

    const hidden = async (label) => {
      const seen = await look(reader);
      eq(seen.figures, 'list 1/1 page 1/1 member 1/1 summary 1 open 0 back 1 ever events 1/1 page 1/1 head 1 family 1 pledges 1', `without health, ${label}: the ordinary device only, in every count`);
      ok(seen.text.includes(plainNumber), `without health, ${label}: the ordinary device is named`);
      names(seen.text, `${label}: the tabs`);
      const text = await csv(reader);
      ok(text.includes(plainNumber), `without health, ${label}: the CSV has the ordinary device`);
      names(text, `${label}: the CSV`);
      const pdf = await statement(reader, 'lendings-nohealth.pdf');
      ok(pdf.includes(plainNumber), `without health, ${label}: the statement has the ordinary device`);
      names(pdf, `${label}: the statement`);
      await get(reader, `/lendings/attachments/${plainPledge}`);
      await expectError('GET', `/api/families/${fam.id}/lendings/attachments/${secretPledge}`, reader, undefined, 404, 'Beneficiary.NotFound');
    };
    await hidden('just lent');

    // The stored flag says no while the need is a health need (its category became sensitive after the loan): the need decides.
    sql(`update inv."Lendings" set "PurposeIsSensitive"=false where "Id" in ('${first.lending}', '${second.lending}')`);
    eq(sql1(`select count(*) from inv."Lendings" where "Id" in ('${first.lending}', '${second.lending}') and not "PurposeIsSensitive" and "NeedId" is not null`), '2', 'both loans: not flagged, only their needs say so');
    await hidden('not flagged');
    eq((await look(admin)).figures, full.figures, 'with health nothing changed');

    // Sent to retirement: a return's event and its retirement request's event each lead to their lending.
    const retire = async (lending) => api('POST', `/api/inventory/lendings/${lending}/returns`, admin, {
      returnedOn: sql1(`select (now() at time zone 'Africa/Cairo')::date`), returnedByName: 'KPROOF-NWF مستلم', warehouseId: f.ids.main, notes: null,
      lines: (await lendingDetail(lending)).items.map((i) => ({ lendingItemId: i.id, conditionIn: 'Good', outcome: 'ToRetirement', note: null })),
    }, [201]);
    await retire(plain);
    // The medical device is now the family's only one: the families list's filter and count agree with the file.
    const holds = async (token) => (await api('GET', `/api/families?lending=has&searchText=${encodeURIComponent(name)}`, token)).some((x) => x.id === fam.id);
    const facet = async (token) => (await api('GET', `/api/families/facets?searchText=${encodeURIComponent(name)}`, token)).facets.lending.has ?? 0;
    eq(`${await holds(admin)} ${await facet(admin)}`, 'true 1', 'with health: the family holds a device');
    eq(`${await holds(reader)} ${await facet(reader)}`, 'false 0', 'without health: it holds none');
    await retire(second.lending);
    const types = async (token) => { const r = await json(token, '/lendings/events'); return { said: `${r.data.map((x) => x.documentType).sort().join()} ${r.total}`, text: JSON.stringify(r.data) }; };
    const seen = await types(reader);
    eq(seen.said, 'Lending,LendingReturn,RetirementRequest 3', 'without health: the ordinary device\'s handover, return and retirement request');
    names(seen.text, 'the events');
    eq((await types(admin)).said, 'Lending,Lending,Lending,LendingReturn,LendingReturn,LendingReturn,RetirementRequest,RetirementRequest 8', 'with health: every event');

    // A family that holds a medical device is merged in: the open loan moves, its old event stays on the merged family.
    await registerUnits(secret, 1);
    const gone = await makeFamily('عهد مدموجة');
    const goneNeed = await create(gone.id, { beneficiaryId: gone.head.id, categoryId: leaf.medical, itemId: secret, quantity: 1 });
    const goneLoan = (await press('lend', [goneNeed.id])).made[0].id;
    await becomes(goneNeed.id, 2, 'lent before the merge');
    const lists = async (token) => `${(await json(token, '/lendings')).total} ${(await types(token)).said.split(' ').at(-1)}`;
    const before = [await lists(admin), await lists(reader)];
    await api('POST', `/api/families/${gone.id}/merge`, admin, {
      intoFamilyId: fam.id, relations: [{ beneficiaryId: gone.head.id, relation: 'Brother' }], reasonKind: 'Other', reasonText: 'KPROOF-NWF دمج',
    }, [204]);
    eq(`${before.join(' / ')} -> ${await lists(admin)} / ${await lists(reader)}`, '3 8 / 1 3 -> 4 9 / 1 3', 'a merged-in medical device: with health one more lending and event, without it none');
    ok(!(await types(reader)).text.includes(numberOf(goneLoan)), 'without health, its old event names nothing');
  });

  await s.proof('77', 'the families list says why a need waits at the reader\'s own step: tags and missing equal the need\'s own read; nothing of a medical need without health', async () => {
    const row = async (fam, token = admin) => {
      const familyNumber = sql1(`select "FamilyNumber" from ben."Families" where "Id"='${fam.id}'`);
      return (await api('GET', `/api/families?withNow=true&searchText=${familyNumber}`, token)).find((x) => x.id === fam.id);
    };
    const says = async (fam, need, tags, missing, label, token = admin) => {
      const next = (await row(fam, token)).nextNeed;
      eq(`${next?.id} ${next?.turn}`, `${need.id} Step`, `${label}: the family's next need, at the reader's own step`);
      const own = (await read(need.id, token)).need;
      eq(JSON.stringify([own.tags, own.missing]), JSON.stringify([tags, missing]), `${label}: the need's own read`);
      eq(JSON.stringify([next.tags, next.missing]), JSON.stringify([tags, missing]), `${label}: the list says the same`);
    };
    const [full, none, drug] = [await f.product('NWF77 متاح'), await f.product('NWF77 بلا رصيد'), await f.product('NWF77 دواء')];
    await f.receipt(f.ids.main, [[full, 5, 10]]);
    const at = { quantity: 1, warehouseId: f.ids.main };
    const noCategory = async (fam) => {
      const need = await moneyNeed(fam.id, 14);
      sql(`update ben."Needs" set "ExpenseCategoryId"=null where "Id"='${need.id}'`);
      return need;
    };

    const stock = await makeFamily('خطوتي شراء');
    const short = await issueNeed(stock.id, none, at);
    await says(stock, short, ['Unavailable'], [], '«غير متاح»');
    await press('buy', [short.id]);
    await says(stock, short, ['Unavailable', 'Buying'], [], '«قيد الشراء»');

    const draft = await makeFamily('خطوتي إكمال');
    const waiting = await issueNeed(draft.id, full, at);
    const drafter = await caller('nwfstepdraft', ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    eq((await press('issue', [waiting.id], drafter)).made[0]?.status, 'Draft', 'a Draft issue waits');
    await says(draft, waiting, ['AwaitingCompletion'], [], '«المستند ينتظر الإكمال»');

    const data = await makeFamily('خطوتي بيانات');
    await says(data, await noCategory(data), ['Incomplete'], ['بند المصروف'], '«ينقصه: بند المصروف»');

    // The medical need is the urgent one: with health it comes first; without, the list says nothing of it, then only the ordinary one.
    const ill = await makeFamily('خطوتي طبي');
    const hidden = await create(ill.id, { beneficiaryId: ill.head.id, categoryId: leaf.medical, itemId: drug, priority: 'Urgent', ...at });
    const reader = await caller('nwfstepread', ['Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Update']);
    const silent = async (label) => {
      const text = JSON.stringify(await row(ill, reader));
      ok([hidden.id, hidden.number, 'NWF77 دواء', 'Unavailable'].every((x) => !text.includes(x)), `without health, ${label}: the row tells nothing of the medical need`);
    };
    await says(ill, hidden, ['Unavailable'], [], 'with health, the medical need');
    eq((await row(ill, reader)).nextNeed ?? null, null, 'without health: no next need, so no tags and no missing');
    await silent('alone');
    const ordinary = await noCategory(ill);
    await says(ill, hidden, ['Unavailable'], [], 'with health, still the urgent medical need');
    await says(ill, ordinary, ['Incomplete'], ['بند المصروف'], 'without health, the ordinary need', reader);
    await silent('beside an ordinary need');
  });
  return s.results;
}
