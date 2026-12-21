// NWF N1 (the needs workflow, Beneficiaries side): one need = one item, typed at creation. Each proof makes its own
// KPROOF data through the API and checks the API against psql. Plan: association_docs modules/beneficiaries/needs-workflow
// 07-implementation-plan.md (N1 proofs 1-12).
//
//   1  create the three kinds (Issue / Lending / Finance); default warehouse = most free stock, none → «بيانات ناقصة»;
//      the lending receiver defaults to the family head; accountId without Finance.Transactions.View is 404
//   2  root rules (target, selectable) refuse; a sensitive need is 404 / absent without Members.Health, and can't be created
//   3  edit: a Draft changes every field (the kind too, D4); a final need changes its notes only (409 Need.NotDraft)
//   4  cancel needs a reason; a cancelled need is final
//   5  delete: 403 without Needs.Delete, 204 with it, then 404; an audit row (the linked → Need.InUse half is N2)
//   6  the migration's end state on this database (no NeedLines, legacy ids kept, lendings cleared, audit rows)
//   7  a death cancels the person's Draft needs («وفاة»); a merge moves Draft needs only, final ones stay
//   8  the waiting list's need kind: shape and health filter (whether a need is «غير متاح» is proven in N2)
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
// 07's "reopen refused on a duplicate open line" is not a step: D29 removed expense uniqueness, so there is nothing to refuse.
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { api, DB, eq, familyBody, familyHead, freshNationalId, log, MODE, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { expectError, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { download, pdfText } from './ex1.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', marriage: '0f1c0205-0000-7000-8000-000002000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const OUT = '/tmp/kproof-nwf';
const EVENT = (name) => `Beneficiaries.Contracts.Events.${name}, Beneficiaries.Contracts, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null`;

export default async function nwf(f) {
  const s = suite('nwf');
  const admin = f.tokens.admin;
  const im = f.tokens.im; // Beneficiaries View/Update/Health, no Finance.Transactions.View, no Needs.Delete
  const sk = f.tokens.sk; // Beneficiaries View only, no Health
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

  await s.proof('8', 'the waiting list need kind: Draft inventory needs, health-filtered (shape only in N1; «غير متاح» is N2)', async () => {
    // N1: availability (INeedSupplyReader) lands in N2, so no need is «غير متاح» yet and the kind lists nothing; N2 proves
    // the listing, the health filter on it and the count.
    const waiting = (token) => api('GET', `/api/waiting-list?kind=need&searchText=${encodeURIComponent(`KPROOF-NWF أساسية ${tag}`)}`, token);
    const rows = await waiting(admin);
    ok(Array.isArray(rows) && rows.length === 0, `the need kind answers a list (${rows.length} rows in N1)`);
    ok(Array.isArray(await waiting(sk)), 'the need kind answers without Health too');
    const counts = await api('GET', '/api/waiting-list/counts', admin);
    log(`nwf 8: counts ${JSON.stringify(counts)}`);
    eq(`${typeof counts.needs} ${counts.total === counts.families + counts.beneficiaries + counts.needs}`, 'number true', 'counts carry the need kind in the total');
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
    const holder = MODE === 'LOCAL'
      ? spawn('docker', ['exec', 'ams-modular-postgres', 'psql', ...args])
      : spawn('psql', ['-h', 'localhost', '-p', '5544', ...args], { env: process.env });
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
  return s.results;
}
