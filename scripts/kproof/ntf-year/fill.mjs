// Fills a throwaway test stack with a year of the association's work, for measuring the notification check (association_docs#304).
// Run it with `stack.sh year fill --name <n>` on a stack that is up and seeded; measure.mjs measures.
//
// The rows go in by SQL, with triggers off: a year through the API takes hours. They have the shape of real ones (the tables' own
// constraints hold), but the money and stock figures do not add up across tables, so `stack.sh checks` is not for a stack that was filled.
// Names and numbers start with KPROOF-YEAR. The amounts below are a guess at a busy association, not a count of a real one.
import { execFileSync } from 'node:child_process';
import { DB, log, sql1 } from '../proofs/lib.mjs';
import { PG_CONTAINER, psqlText } from '../../lib/psql.mjs';

const container = execFileSync('docker', ['inspect', '--format', '{{slice .Name 1}}', PG_CONTAINER], { encoding: 'utf8' });
if (!container.startsWith('ams-stack-')) throw new Error('fill.mjs runs on a test stack only (stack.sh year)');
if (sql1(`select count(*) from inv."Items" where "Code" like 'KPROOF-YEAR%'`) !== '0') {
  log('the year is already here');
  process.exit(0);
}

const out = [];
// k(kind, i): the id of the i-th row of a kind, so that rows of other tables can name it. at(i, n): an instant of the last year, spread evenly.
out.push(`
begin;
set session_replication_role = replica;
create function pg_temp.k(kind text, i bigint) returns uuid language sql immutable as $$ select md5('ntf-year-' || kind || '-' || i)::uuid $$;
create function pg_temp.at(i bigint, n bigint) returns timestamptz language sql stable as $$ select now() - interval '365 days' * (n - i + 1) / (n + 1) $$;
create function pg_temp.pick(ids uuid[], i bigint) returns uuid language sql immutable as $$ select ids[1 + i % array_length(ids, 1)] $$;
create function pg_temp.fill(target text, n bigint, given text[], body text) returns void language plpgsql as $f$
declare names text := array_to_string(given, ', '); rest record;
begin
  -- A column that must have a value and was given none gets the plain one of its type.
  for rest in select a.attname, t.typname from pg_attribute a join pg_type t on t.oid = a.atttypid
      where a.attrelid = target::regclass and a.attnum > 0 and not a.attisdropped and a.attnotnull and not a.atthasdef and not ('"' || a.attname || '"' = any(given)) loop
    names := names || ', ' || '"' || rest.attname || '"';
    body := body || ', ' || case rest.typname when 'bool' then case rest.attname when 'IsActive' then 'true' else 'false' end when 'timestamptz' then 'pg_temp.at(i, ' || n || ')'
      when 'date' then 'pg_temp.at(i, ' || n || ')::date' when 'uuid' then 'pg_temp.k(''' || target || rest.attname || ''', i)' when 'varchar' then '''KPROOF-YEAR''' when 'text' then ''''''
      when 'int2' then '1' else '0' end;
  end loop;
  execute format('insert into %s (%s) select %s from generate_series(1, %s) i', target, names, body, n);
end $f$;
create temp table one as select
  (select "Id" from hr."AspNetUsers" where "UserName" = 'kproof.storekeeper') as someone,
  (select array_agg("Id" order by "EmployeeNumber") from hr."AspNetUsers" where "UserName" like 'kproof%') as people,
  (select array_agg("Id") from inv."UnitsOfMeasure") as uoms, (select "Id" from inv."ItemGroups" limit 1) as grp,
  (select "Id" from inv."Warehouses" where not "IsKitchenStore" limit 1) as wh, (select "WarehouseType" from inv."Warehouses" where not "IsKitchenStore" limit 1) as whtype,
  (select "Id" from fin."Funds" where "Code" = 'SPO') as spo, (select "Id" from fin."Funds" where "Code" = 'AID') as aid,
  (select "Id" from fin."Funds" where "Code" = 'LOAN') as loan, (select "Id" from fin."Funds" where "Code" = 'GEN') as gen,
  (select array_agg("Id") from ben."NeedCategories" where "IsSelectable") as cats,
  (select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1) as monthly;
`);

const count = {};
/** `n` rows of a table: `cols` are SQL expressions of `i` (1 to n); `one.x` is a value of the seeded stack. */
function fill(table, n, cols) {
  count[table] = (count[table] ?? 0) + n;
  const q = (s) => `$q$${s.replace(/one\.(\w+)/g, '(select $1 from one)')}$q$`;
  const names = Object.keys(cols).map((c) => `'"${c}"'`);
  out.push(`select pg_temp.fill('${table}', ${n}, array[${names.join(', ')}], ${q(Object.values(cols).join(', '))});`);
}
const k = (kind, i = 'i') => `pg_temp.k('${kind}', ${i})`;
const of = (kind, n, i = 'i') => `pg_temp.k('${kind}', 1 + (${i}) % ${n})`;
const at = (n, i = 'i') => `pg_temp.at(${i}, ${n})`;
const name = (word) => `'KPROOF-YEAR ${word} ' || i`;
const no = (code) => `'KPROOF-YEAR-${code}-' || i`;
const person = `pg_temp.pick(one.people, i)`;
const nid = `lpad((29000000000000 + i)::text, 14, '0')`;

// ─── people ───
const STAFF = 40, DEPTS = 10;
fill('hr.departments', DEPTS, { Id: k('dept'), Code: no('D'), NameAr: name('قسم'), ManagerId: `pg_temp.pick(one.people, i)` });
fill('hr."AspNetUsers"', STAFF, {
  Id: k('staff'), EmployeeNumber: no('E'), FirstNameAr: `'KPROOF'`, LastNameAr: name('موظف'), NationalId: `lpad((28000000000000 + i)::text, 14, '0')`,
  DepartmentId: of('dept', DEPTS), EmploymentStatus: '1', HasSystemAccess: 'true', UserName: no('u'), NormalizedUserName: `upper(${no('u')})`,
  PasswordChangedAt: `now() - interval '1 day' * i`, SecurityStamp: `'x'`,
});
out.push(`insert into hr."AspNetUserRoles" ("UserId", "RoleId") select ${k('staff')}, (select array_agg("Id" order by "Name") from hr."AspNetRoles" where "Name" <> 'Admin')[1 + i % 14] from generate_series(1, ${STAFF}) i;`);
fill('hr.password_history', STAFF * 4, { Id: '1000000 + i', UserId: of('staff', STAFF), PasswordHash: `'x'`, CreatedAt: at(STAFF * 4) });

// ─── suppliers: 60 vendors, 400 sponsors ───
const VENDORS = 60, SPONSORS = 400;
fill('sup."Suppliers"', VENDORS, { Id: k('vendor'), NameAr: name('مورد'), SupplierTypeId: `'019ae000-0000-7000-8000-000000005701'` });
fill('sup."Suppliers"', SPONSORS, { Id: k('sponsor'), NameAr: name('كفيل'), SupplierTypeId: `'019ae000-0000-7000-8000-000000005702'` });

// ─── the store ───
const WHS = 6, ITEMS = 1500, ORDERS = 1500, DOCS = 12000, UNITS = 800, LENDINGS = 1200;
fill('inv."Warehouses"', WHS, { Id: k('wh'), Code: no('W'), NameAr: name('مخزن'), WarehouseType: 'one.whtype' });
fill('kit."KitchenWarehouses"', 1, { WarehouseId: k('wh') });
fill('inv."Items"', ITEMS, {
  Id: k('item'), Code: no('I'), NameAr: name('صنف'), ItemGroupId: 'one.grp', StockUomId: 'pg_temp.pick(one.uoms, i)', IsLendable: 'i % 50 = 0',
});
// Every item in two or three warehouses, and a reorder level in each; two of a hundred are low.
const inWh = `i % ${ITEMS} + 1`;
const stock = { ItemId: k('item', inWh), WarehouseId: of('wh', WHS, `i % ${ITEMS} + i / ${ITEMS} * 2`) };
fill('inv."StockBalances"', ITEMS * 5 / 2, { ...stock, ActualQty: `case when i % 50 = 0 then 2 else 100 + i % 900 end`, ValuationRate: '10', StockValue: '1000' });
fill('inv."ItemReorderLevels"', ITEMS * 5 / 2, { ...stock, MinQty: '10' });
// Orders: the last 60 are open, of them 15 past their day, 10 of the kitchen, 10 drafts.
const last = (n, of_) => `i > ${of_ - n}`;
fill('inv."PurchaseOrders"', ORDERS, {
  Id: k('po'), Number: no('PO'), WarehouseId: `case when i % 6 = 0 then ${k('wh', '1')} else ${of('wh', WHS)} end`, SupplierId: of('vendor', VENDORS),
  Status: `case when ${last(10, ORDERS)} then 1 when ${last(45, ORDERS)} then 2 when ${last(60, ORDERS)} then 3 else 4 end`, Source: '1',
  CreatedByEmployeeId: person, SentAtUtc: at(ORDERS), CreatedAtUtc: `case when ${last(10, ORDERS)} then now() - interval '5 days' else ${at(ORDERS)} end`, RequestedDeliveryDate: `(${at(ORDERS)} + interval '10 days')::date`,
});
fill('inv."PurchaseOrderLines"', ORDERS * 4, {
  PurchaseOrderId: of('po', ORDERS), ItemId: k('item', `(i * 7 + i / ${ORDERS}) % ${ITEMS} + 1`), Quantity: '50', ReceivedQuantity: '50', ConversionFactor: '1', UomId: 'pg_temp.pick(one.uoms, i)',
});
// Documents: a receipt, issues to families and to the kitchen, transfers, counts. 6 transfers are on their way, 15 are drafts.
fill('inv."StockDocuments"', DOCS, {
  Id: k('doc'), Number: no('SD'), DocType: `case when i % 8 = 0 then 2 when i % 12 = 1 then 4 when i % 40 = 2 then 5 else 3 end`,
  Status: `case when i % 12 = 1 and ${last(72, DOCS)} then 3 when i % 8 = 0 and ${last(120, DOCS)} then 1 else 2 end`,
  PostingDate: `${at(DOCS)}::date`, CreatedAtUtc: at(DOCS), SubmittedAtUtc: at(DOCS), CreatedByEmployeeId: person,
  SourceWarehouseId: `case when i % 8 = 0 then null when i % 12 = 1 then ${of('wh', WHS)} when i % 40 = 2 then null else ${of('wh', WHS)} end`,
  TargetWarehouseId: `case when i % 8 = 0 or i % 12 = 1 or i % 40 = 2 then ${of('wh', WHS, 'i + 1')} end`,
  ReceiptKind: 'case when i % 8 = 0 then 1 end', SupplierId: `case when i % 8 = 0 then ${of('vendor', VENDORS)} end`, PurchaseOrderId: `case when i % 8 = 0 then ${k('po', `i / 8`)} end`,
  IssueTo: 'case when i % 8 <> 0 and i % 12 <> 1 and i % 40 <> 2 then 1 end', FamilyId: `case when i % 8 <> 0 and i % 12 <> 1 and i % 40 <> 2 then ${of('family', 3000)} end`,
  Reason: `case when i % 40 = 2 then 'KPROOF' end`,
});
fill('inv."StockDocumentItems"', DOCS * 3, { DocumentId: of('doc', DOCS), LineNo: `1 + i / ${DOCS}`, ItemId: of('item', ITEMS, 'i * 11'), UomId: 'pg_temp.pick(one.uoms, i)', Qty: '5', ConversionFactor: '1', StockQty: '5' });
fill('inv."StockLedgerEntries"', DOCS * 3, { ItemId: of('item', ITEMS, 'i * 11'), WarehouseId: of('wh', WHS), VoucherType: '3', VoucherId: of('doc', DOCS), VoucherNo: no('V'), CreatedAtUtc: at(DOCS * 3) });
// 500 devices are out: 40 due soon or late, 60 without an end.
fill('inv."LendableUnits"', UNITS, { Id: k('unit'), UnitNumber: no('U'), ItemId: k('item', '50 * (1 + i % 30)'), Status: 'case when i <= 500 then 2 else 1 end', Condition: '1', WarehouseId: `case when i > 500 then ${of('wh', WHS)} end` });
fill('inv."Lendings"', LENDINGS, {
  Id: k('lending'), Number: no('L'), FamilyId: of('family', 3000), BeneficiaryId: of('member', 12000), WarehouseId: of('wh', WHS), Purpose: `'KPROOF'`, ReceiverName: `'KPROOF'`,
  PeriodType: `case when i <= 60 then 2 else 1 end`, LentOn: `current_date - 200`, HandedOverAtUtc: `now() - interval '200 days'`, CreatedByEmployeeId: person, Status: 'case when i <= 500 then 2 else 4 end',
  ExpectedReturnDate: `case when i <= 60 then null when i <= 100 then current_date - 13 + i % 20 else current_date + 30 + i % 200 end`, CreatedAtUtc: `now() - interval '200 days'`,
});
fill('inv."LendingItems"', LENDINGS, { LendingId: k('lending'), UnitId: `case when i <= 500 then ${k('unit')} else ${of('unit', UNITS)} end`, ConditionOut: '1', HandedOverAtUtc: `now() - interval '200 days'`, ClosedAtUtc: `case when i > 500 then now() - interval '30 days' end` });
fill('inv."RetirementRequests"', 60, { Id: k('retire'), Number: no('R'), WarehouseId: of('wh', WHS), Status: 'case when i > 52 then 1 else 2 end', RequestedByEmployeeId: person });

// ─── families: 3,000 of four people, 8,000 needs of them 1,200 open, 3,000 researches of them 120 to complete ───
const FAMILIES = 3000, MEMBERS = 12000, NEEDS = 8000;
fill('ben."Families"', FAMILIES, { Id: k('family'), FamilyNumber: no('F'), NameAr: name('أسرة'), Status: 'case when i % 20 = 0 then 3 else 1 end', MembersCount: '4' });
fill('ben."Beneficiaries"', MEMBERS, { Id: k('member'), FamilyId: of('family', FAMILIES), BeneficiaryNumber: no('B'), FullNameAr: name('فرد'), Relation: `case when i <= ${FAMILIES} then 1 else 2 end`, IsHead: `i <= ${FAMILIES}`, NationalId: nid, Status: '1' });
fill('ben."FamilyResearch"', FAMILIES, { FamilyId: k('family'), ResearcherOpinion: 'case when i % 25 = 0 then 3 else 1 end', CreatedAtUtc: at(FAMILIES) });
fill('ben."Needs"', NEEDS, {
  Id: k('need'), Number: no('N'), FamilyId: of('family', FAMILIES), CategoryId: 'pg_temp.pick(one.cats, i)', Kind: '1 + i % 3', Status: `case when ${last(1200, NEEDS)} then 1 else 2 end`,
  ItemId: `case when i % 3 = 0 then ${of('item', ITEMS)} when i % 3 = 1 then ${k('item', '50 * (1 + i % 30)')} end`, Quantity: 'case when i % 3 <> 2 then 1 + i % 3 end',
  Amount: 'case when i % 3 = 2 then 100 + i % 900 end', WarehouseId: `case when i % 3 <> 2 then ${of('wh', WHS)} end`,
  NeededBy: `case when ${last(1200, NEEDS)} and i % 5 = 0 then current_date - 10 + i % 90 end`, StatusDate: `${at(NEEDS)}::date`, CreatedAtUtc: at(NEEDS),
  CompletedByDocId: `case when not (${last(1200, NEEDS)}) then ${of('doc', DOCS)} end`, CompletedByDocType: `case when not (${last(1200, NEEDS)}) then 'StockIssue' end`, CreatedByEmployeeId: person,
});
fill('ben."FamilyEvents"', 10000, { FamilyId: of('family', FAMILIES), Kind: 'case when i % 100 = 0 then 12 else 8 end', ReasonKind: '1', ReasonText: `'KPROOF'`, AtUtc: at(10000),
  Payload: `case when i % 100 = 0 then jsonb_build_object('memberId', ${of('member', MEMBERS)}, 'to', 'Deceased') else '{}'::jsonb end` });

// The history of every change (shared.audit_logs): 300,000 rows, of them 12,000 of the researches.
const AUDIT = 300000;
fill('shared.audit_logs', AUDIT, {
  id: k('audit'), action: '2', module: `case when i % 25 = 0 then 'ben' else 'inv' end`, entity_name: `case when i % 25 = 0 then 'FamilyResearch' else 'StockDocument' end`,
  entity_id: `case when i % 25 = 0 then ${of('family', FAMILIES, 'i / 25')} else ${of('doc', DOCS)} end::text`, timestamp: at(AUDIT),
  new_values: `case when i % 75 = 0 then '{"ResearcherOpinion": 3, "ResearcherNotes": "KPROOF"}'::jsonb else '{"Status": 2, "Notes": "KPROOF", "UpdatedAtUtc": "2026-01-01T00:00:00Z"}'::jsonb end`,
});

// ─── sponsorships: 150 programs, each with a fund of its own, of them 120 active, with 600 sponsors; 1,500 needs, monthly; a payment each month ───
const SPN = 150, PAYERS = 600, LINKS = 1500, PAYMENTS = 7000, POUTS = 1200;
const payer = (i) => `1 + (${i}) % ${PAYERS}`;
const spnOf = (i) => of('spn', SPN, payer(i));
fill('fin."Funds"', SPN, { Id: k('fund'), Code: no('FN'), NameAr: name('صندوق'), Kind: '3', ParentFundId: 'one.spo' });
fill('spn."Sponsorships"', SPN, { Id: k('spn'), Number: no('S'), Type: '2', NameAr: name('كفالة'), FundId: k('fund'), Status: 'case when i <= 120 then 2 else 4 end', StartDate: 'current_date - 380',
  EndDate: 'case when i % 10 = 0 then current_date + i % 60 else current_date + 400 end' });
fill('spn."SponsorshipMembers"', PAYERS, { Id: k('payer'), SponsorshipId: of('spn', SPN), SupplierId: of('sponsor', SPONSORS), Share: '3', PaysIn: '1', StartDate: 'current_date - 380' });
fill('spn."Needs"', LINKS + 30, { Id: k('spnneed'), Number: no('SN'), FamilyId: of('family', FAMILIES), TitleAr: `'KPROOF'`, Kind: '2', Nature: '1', DurationTypeId: 'one.monthly', DueDate: 'current_date - 375 + i % 30',
  Status: `case when i <= ${LINKS} then 4 else 3 end`, ApprovedAtUtc: `now() - interval '100 days'` });
fill('spn."NeedCosts"', LINKS + 30, { NeedId: k('spnneed'), Kind: '1', Amount: '500', Status: '2', EffectiveFrom: 'current_date - 380' });
fill('spn."Assignments"', LINKS, { Id: k('link'), NeedId: k('spnneed'), SponsorshipId: spnOf('i'), FamilyId: of('family', FAMILIES), MemberId: k('payer', payer('i')), FromDate: 'current_date - 380' });
// One sponsor in eight pays too little.
fill('spn."Payments"', PAYMENTS, { Id: k('payment'), Number: no('PY'), SponsorshipId: spnOf('i'), MemberId: k('payer', payer('i')), SupplierId: of('sponsor', SPONSORS, payer('i')), FundId: of('fund', SPN, payer('i')),
  Amount: `case when i % ${PAYERS} % 8 = 0 then 1300 else 2000 end`, PaidOn: `${at(PAYMENTS)}::date`, Status: `case when ${last(20, PAYMENTS)} then 1 else 2 end`,
  CreatedAtUtc: `case when ${last(20, PAYMENTS)} then now() - interval '5 days' else ${at(PAYMENTS)} end` });
fill('spn."Orders"', POUTS, { Id: k('pout'), Number: no('PT'), SponsorshipId: of('spn', SPN), FundId: of('fund', SPN), Kind: '1', Status: `case when ${last(15, POUTS)} then 1 else 4 end`, Total: '6000', CreatedAtUtc: `case when ${last(15, POUTS)} then now() - interval '9 days' else ${at(POUTS)} end` });
// Every month is paid out but the last one.
const paid = `(1 + (i - 1) % ${LINKS})`;
fill('spn."OrderLines"', LINKS * 12, { OrderId: of('pout', POUTS), AssignmentId: k('link', paid), NeedId: k('spnneed', paid), SponsorshipId: spnOf(paid), FamilyId: of('family', FAMILIES, paid),
  DueDate: `(current_date - 375 + ${paid} % 30 + interval '1 month' * ((i - 1) / ${LINKS}))::date`, Amount: '500', FundedBy: '1', IsLiveLine: 'true', Delivery: '2' });
fill('spn."Events"', 6000, { Subject: '2', SubjectId: of('spn', SPN), SponsorshipId: of('spn', SPN), Kind: `case when i > 5900 and i % ${SPN} = 7 then 'suspend' else 'note' end`, AtUtc: at(6000) });

// ─── the kitchen: 1,500 lines of them 60 open, their materials, 3,000 batches, 2,500 documents ───
const MEALS = 40, LINES = 1500, BATCHES = 3000, HANDED = 2500;
fill('kit."Meals"', MEALS, { Id: k('meal'), Code: no('M'), NameAr: name('وجبة'), ShelfLifeHours: '48' });
fill('kit."RecipeVersions"', MEALS, { Id: k('recipe'), MealId: k('meal'), Code: no('RV'), Version: '1', Mode: '1', YieldServings: '1' });
fill('kit."ProductionLines"', LINES, { Id: k('line'), Number: no('PL'), MealId: of('meal', MEALS), RecipeVersionId: of('recipe', MEALS), PlannedServings: '100', PlannedDate: `case when ${last(60, LINES)} then current_date - 5 + i % 20 else ${at(LINES)}::date end`,
  Status: `case when not (${last(60, LINES)}) then 8 when i % 4 = 0 then 1 when i % 4 = 1 then 2 when i % 4 = 2 then 5 else 11 end`, WarehouseId: k('wh', '1'), CreatedAtUtc: at(LINES), FirstRunAtUtc: `case when i % 4 = 3 then now() - interval '3 days' end`,
  PurchaseCutShortAtUtc: `case when ${last(60, LINES)} and i % 12 = 1 then now() end` });
fill('kit."ProductionLineIngredients"', LINES * 8, { LineId: of('line', LINES), ItemId: k('item', `1 + (i % ${LINES} * 3 + i / ${LINES}) % ${ITEMS}`), PlannedPerServing: '0.5', PlannedTotal: '50' });
fill('kit."LineMaterialMovements"', LINES * 16, { LineId: of('line', LINES, 'i / 2'), ItemId: k('item', `1 + (i / 2 % ${LINES} * 3 + i / 2 / ${LINES}) % ${ITEMS}`), Kind: 'case when i % 2 = 0 then 1 else 4 end', Qty: 'case when i % 2 = 1 and i < 160 then 40 else 50 end', AtUtc: at(LINES * 16) });
fill('kit."ProductionLineStatusHistory"', LINES * 5, { LineId: of('line', LINES), ToStatus: `1 + i / ${LINES}`, EmployeeId: person, AtUtc: at(LINES * 5) });
fill('kit."MealBatches"', BATCHES, { Id: k('batch'), MealId: of('meal', MEALS), ProductionLineId: of('line', LINES), ProductionRunId: k('run'), Number: no('MB'), ProducedQty: '100', RemainingQty: `case when ${last(20, BATCHES)} then 10 else 0 end`,
  ProducedAtUtc: at(BATCHES), UseByUtc: `case when ${last(20, BATCHES)} then now() + interval '20 hours' else ${at(BATCHES)} + interval '2 days' end` });
fill('kit."MealTransactions"', BATCHES * 4, { MealBatchId: of('batch', BATCHES), Quantity: '25', TransactionType: 'case when i % 40 = 0 then 3 else 2 end', TransactionDate: at(BATCHES * 4), SourceDocumentType: `'KPROOF'`,
  SourceDocumentId: 'case when i % 40 = 0 then ' + k('waste', 'i / 40') + ` else ${of('handed', HANDED)} end`, EmployeeId: `case when i % 40 = 0 then null else ${person} end` });
fill('kit."MealWaste"', 300, { Id: k('waste'), Number: no('MW'), MealBatchId: of('batch', BATCHES, 'i * 10'), Quantity: '5', Reason: '1' });
fill('kit."MealDistributions"', HANDED, { Id: k('handed'), Number: no('MD'), PlannedDate: `${at(HANDED)}::date`, Mode: '1', Status: `case when ${last(15, HANDED)} then 1 else 4 end`, EmployeeId: person });

// ─── the accounts ───
const POCKETS = SPN, ACCOUNTS = 15, MONEY = 18000, LOANS = 500, MONTHS = 12;
fill('fin."FundAccess"', STAFF * 3, { FundId: of('fund', POCKETS, `i % ${STAFF} + i / ${STAFF} * 7`), EmployeeId: of('staff', STAFF) });
fill('fin."FinancialAccounts"', ACCOUNTS, { Id: k('account'), Number: no('A'), NameAr: name('حساب'), Type: '1', FundId: of('fund', POCKETS), OpeningDate: 'current_date - 365', Balance: '100000' });
fill('fin."FinancialTransactions"', MONEY, {
  Id: k('money'), Number: no('T'), Type: '1 + i % 2', Date: `${at(MONEY)}::date`, Amount: '100 + i % 5000', AccountId: of('account', ACCOUNTS), FundId: of('fund', POCKETS), FundKind: '3', CategoryId: '(select "Id" from fin."TransactionCategories" limit 1)',
  Status: `case when ${last(120, MONEY)} then 1 else 3 end`, IsSystemGenerated: 'i % 3 = 0', CreatedBy: person, CreatedAtUtc: at(MONEY),
});
fill('fin."MoneyLedger"', MONEY * 2, { AccountId: of('account', ACCOUNTS), FundId: of('fund', POCKETS, 'i / 2'), TransactionId: of('money', MONEY), Amount: `case when i % 2 = 0 then 110 when i / 2 % ${POCKETS} = 5 then -200 else -100 end`, EntryType: '2 + i % 2', PostedBy: person });
fill('fin."Reconciliations"', 300, { Number: no('RC'), AccountId: of('account', ACCOUNTS - 3), FundId: of('fund', POCKETS), Kind: '1', AsOfDate: `${at(300)}::date`, Status: '3', PreparedBy: person });
fill('fin."Borrowers"', LOANS, { Id: k('borrower'), FullName: name('مقترض'), NationalId: `lpad((27000000000000 + i)::text, 14, '0')` });
fill('fin."Loans"', LOANS, { Id: k('loan'), Number: no('LN'), BorrowerId: k('borrower'), FundId: 'one.loan', RegistrationDate: 'current_date - 200', ExecutionDate: 'current_date - 195 + i % 30', Amount: '12000', NetDue: '12000', InstallmentCount: `${MONTHS}`,
  InstallmentAmount: '1000', LastInstallmentAmount: '1000', CollectedAmount: '5000', Status: 'case when i <= 250 then 4 else 5 end', CreatedBy: person });
fill('fin."LoanInstallments"', LOANS * MONTHS, { LoanId: k('loan', `1 + (i - 1) / ${MONTHS}`), SeqNo: `1 + (i - 1) % ${MONTHS}`, DueDate: `(current_date - 195 + (1 + (i - 1) / ${MONTHS}) % 30 + interval '1 month' * (1 + (i - 1) % ${MONTHS}))::date`,
  Amount: '1000', PaidAmount: `case when (i - 1) / ${MONTHS} >= 250 or (i - 1) % ${MONTHS} < 5 then 1000 else 0 end` });
fill('fin."ContactLog"', 3000, { PartyType: '1', PartyId: of('borrower', LOANS), LoanId: of('loan', LOANS), Reason: '1', Outcome: '1', FollowUpOn: `case when i % 7 = 0 then ${at(3000)}::date + 7 end`, ContactedBy: person, ContactedAtUtc: at(3000) });

// ─── what was told in the last 90 days: 18,000 matters «تم», 45,000 notifications of the 57 people, two matters in each ───
const MATTERS = 18000, TOLD = 45000;
const back = (n) => `now() - interval '90 days' * (${n} - i + 1) / (${n} + 1) - interval '2 days'`;
fill('ntf."Matters"', MATTERS, { Id: k('matter'), Kind: '11', RecordId: k('record'), NameAr: name('صنف'), AnyOf: `array['Inventory.PurchaseOrders.Manage']`, OpenedAtUtc: back(MATTERS), SolvedAtUtc: back(MATTERS) });
fill('ntf."Notifications"', TOLD, { Id: k('told'), EmployeeId: `case when i % 57 < 17 then pg_temp.pick(one.people, i % 57) else ${k('staff', 'i % 57 - 16')} end`, Kind: '11', SentAtUtc: back(TOLD), ReadAtUtc: `case when i % 3 = 0 then ${back(TOLD)} end` });
fill('ntf."NotificationMatters"', TOLD * 2, { NotificationId: k('told', `1 + (i - 1) / 2`), MatterId: k('matter', `1 + ((i - 1) / 2 * 2 / 5 + (i - 1) % 2) % ${MATTERS}`) });
out.push('commit;', 'vacuum analyze;');

const started = Date.now();
try {
  psqlText(['-X', '-q', '-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-f', '-', '-o', '/dev/null'], out.join('\n'));
} catch (e) {
  throw new Error(String(e.stderr).slice(0, 2000));
}
log(`a year is in after ${Math.round((Date.now() - started) / 1000)}s: ${Object.entries(count).map(([t, n]) => `${t.replaceAll('"', '')} ${n}`).join(', ')}`);
