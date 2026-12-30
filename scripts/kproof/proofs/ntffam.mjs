// The notification center (association_docs#292), ticket 298: the families' kinds: 7, 8, 9 and 10.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  7: stock arrives, and who delivers it is told, by the family and never by what it waits for; «تم» once it is delivered
//   2  7: a need that is met by a loan is told to who manages lending, any other to who finishes an issue
//   3  8: a money need is told to who pays it and may see it; both permissions are needed
//      only who reaches the fund that pays the needs is told: another fund does not pay them
//   4  7 and 8 are the needs of «جاهزة للتنفيذ» on the needs page, no more and no fewer
//   5  7 and 8: «تم» when the stock is gone, a document is being prepared, or the need is cancelled or deleted
//   6  a need under a health need: who does not hold the health permission has it nowhere, also after it is taken from them
//   7  9: 3 days before its date and again when it is late, by the need's own date; not for a stopped family
//   8  10: 7 days after the researcher said the research is not finished; another edit does not start the days again
//   9  the texts of 7, 8, 9 and 10 for one, two, a few and many
import { api, dayOffset, eq, familyBody, familyHead, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { feedNeeds, grantPermission, moduleFund, setFundAccess } from './finlib.mjs';
import { check, mine, morning, one, said, unread } from './ntflib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

employeeNames({
  ntffamkeeper: 'أمين مخزن الاحتياجات', ntffammanager: 'مدير مخزن الاحتياجات', ntffamcook: 'طاه بلا احتياجات', ntffamlender: 'مسؤول إعارة الاحتياجات',
  ntffamissuer: 'منهي صرف الاحتياجات', ntffamaccountant: 'محاسب صرف الاحتياجات', ntffamfinance: 'مدير مالي للاحتياجات', ntffampayer: 'منهي مصروفات بلا احتياجات',
  ntffamreader: 'قارئ احتياجات مالية', ntffamdrafter: 'معد إذن الاحتياجات', ntffamhealth: 'أمين مخزن بصلاحية صحية', ntffamofficer: 'باحث الاحتياجات',
  ntffaminfund: 'محاسب صندوق الاحتياجات', ntffamoutside: 'محاسب صندوق آخر',
  ntffamhead: 'مدير شؤون الاحتياجات', ntffamblind: 'محرر أسر بلا صحة',
});

const DELIVER = 7;
const PAY = 8;
const DATE = 9;
const RESEARCH = 10;
const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const HEALTH = 'Inventory.Beneficiaries.Members.Health';

export default async function ntffam(f) {
  const s = suite('ntffam', { sameDay: true });
  const { admin } = f.tokens;
  let made = 0;

  const selectable = (root) => sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
    where c."IsSelectable" and c."IsActive" and (p."Id" = '${root}' or p."ParentId" = '${root}') order by c."Id" limit 1`);
  const [ordinary, medical] = [selectable(ROOT.appliances), selectable(ROOT.medical)];
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "Id" limit 1');
  const account = sql1('select "Id" from fin."FinancialAccounts" where "IsActive" order by "Number" limit 1');
  const expense = sql1(`select "Id" from fin."TransactionCategories" where "IsActive" and "Direction" = 2 and "Kind" = 0 and "Code" not like 'SPONSOR%' order by "Code" limit 1`);

  const people = {};
  /** A person of the proofs, made once: with these roles, or with these permissions alone. */
  const person = async (label, roles, permissions = []) => {
    people[label] ??= await (async () => {
      const user = await newUser(admin, `ntffam${label}`, roles);
      for (const p of permissions) await grantPermission(admin, user, p);
      return permissions.length ? { ...user, token: await userToken(admin, user) } : user;
    })();
    return people[label];
  };
  // Who is told is decided when the news comes: the people are there before it.
  const [keeper, accountant, officer] = [await person('keeper', ['Storekeeper']), await person('accountant', ['Accountant']), await person('officer', ['BeneficiaryOfficer'])];

  const family = async (name) => {
    made += 1;
    const nameAr = `KPROOF-${name} ${f.tag}-${made}`;
    const { id } = await api('POST', '/api/families', admin, familyBody({ fullNameAr: nameAr, caseTypeIds: [caseType], head: familyHead(nameAr) }));
    return { id, nameAr };
  };
  const input = (fields) => ({
    beneficiaryId: null, categoryId: ordinary, kind: 'Inventory', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null,
    receiverPhone: null, periodType: null, amount: null, accountId: null, expenseCategoryId: null, description: null, priority: null, neededBy: null, notes: null,
    ...fields,
  });
  const need = async (household, fields) => (await api('POST', `/api/families/${household.id}/needs`, admin, input(fields))).id;
  const money = (amount, more = {}) => ({ kind: 'Finance', amount, accountId: account, expenseCategoryId: expense, ...more });
  /** The press of a need: its document, or a failure that says why. */
  const press = async (token, route, id, choice = {}) => {
    const { made: documents, refused } = await api('POST', `/api/${route}/from-needs`, token, { needIds: [id], ...choice });
    eq(documents.length, 1, `the press of ${route}: ${JSON.stringify(refused)}`);
    return documents[0];
  };
  const headOf = async (household) => (await api('GET', `/api/families/${household.id}/beneficiaries`, admin)).find((m) => m.isHead).id;
  const inStock = (item, quantity) => f.receipt(f.ids.main, [[item, quantity, 5]]);

  const told = async (who, kind, household) => (await mine(who.token, kind)).filter((n) => n.lineAr.includes(household.nameAr));
  const isTold = (who, kind, household) => waitFor(async () => (await told(who, kind, household)).length > 0, `${household.nameAr}: told`, 30000);
  const isDone = (who, kind, household) => waitFor(async () => (await told(who, kind, household)).every((n) => n.isDone), `${household.nameAr}: «تم»`, 30000);
  /** What waits now for a person: the record ids of these kinds that name the family. A line names two records at most, the window all. */
  const waits = async (who, household, ...kinds) => {
    const ids = [];
    for (const n of (await mine(who.token, ...kinds)).filter((x) => !x.isDone)) {
      ids.push(...(await one(who.token, n.id)).records.filter((r) => r.nameAr === household.nameAr).map((r) => r.recordId));
    }
    return ids.sort();
  };
  /** What waits for the system manager, who is told of everything. */
  const waiting = (household, ...kinds) => waits({ token: admin }, household, ...kinds);

  await s.proof(1, 'Stock arrives: who delivers it is told, by the family alone, and it is «تم» once delivered', async () => {
    const manager = await person('manager', ['InventoryManager']);
    const cook = await person('cook', ['Cook']);
    const item = await f.product('كرسي متحرك');
    const household = await family('أسرة أحمد');
    const id = await need(household, { itemId: item, quantity: 2, description: 'KPROOF كرسي' });
    await check();
    eq((await told(keeper, DELIVER, household)).length, 0, 'nothing in stock: nobody is told');

    await inStock(item, 2);
    await isTold(keeper, DELIVER, household);
    const [row] = await told(keeper, DELIVER, household);
    eq(`${row.titleAr} | ${row.lineAr}`, `احتياج متاح للتسليم | ${household.nameAr}`, 'the text');
    eq(`${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, 'families 1 true false', 'where, and new');
    const opened = await one(keeper.token, row.id);
    eq(JSON.stringify(opened.records), JSON.stringify([{ recordId: id, nameAr: household.nameAr }]), 'it opens the need, by the family');
    ok(!/كرسي/.test(JSON.stringify([row, opened])), 'neither the item nor what is needed is said anywhere');
    eq((await told(manager, DELIVER, household)).length, 1, 'مدير المخزون');
    eq((await told({ token: admin }, DELIVER, household)).length, 1, 'مدير النظام');
    eq((await mine(cook.token, DELIVER)).length, 0, 'not a cook');

    // The need came before its stock, so it has no warehouse of its own: it is chosen in the confirmation.
    await press(keeper.token, 'inventory/stock-issues', id, { warehouses: [{ needId: id, warehouseId: f.ids.main }] });
    await isDone(keeper, DELIVER, household);
    eq((await told(manager, DELIVER, household))[0].isDone, true, '«تم» for the other one too');
  });

  await s.proof(2, 'A need met by a loan is told to who manages lending, and any other to who finishes an issue', async () => {
    const lender = await person('lender', [], ['Inventory.Lending.Manage']);
    const issuer = await person('issuer', [], ['Inventory.StockEntries.Submit']);
    const piece = sql1('select "Id" from inv."UnitsOfMeasure" where not "AllowsFractions" and "IsActive" order by "Code" limit 1')
      || (await api('POST', '/api/inventory/uoms', admin, { nameAr: `KPROOF-قطعة ${f.tag}`, symbol: null, allowsFractions: false })).id;
    const bed = (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: `KPROOF-سرير طبي ${f.tag}`, itemGroupId: f.ids.category, stockUomId: piece, isTemplate: false, attributeIds: null, description: null,
    })).id;
    await api('PUT', `/api/inventory/items/${bed}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);
    await api('POST', '/api/inventory/lendable-units/register', admin, {
      productId: bed, warehouseId: f.ids.main, count: 1, condition: 'Good', serialNumbers: null, notes: null, acquiredOn: null, unitValue: 100,
    });
    const blanket = await f.product('بطانية');
    await inStock(blanket, 5);
    const [borrows, takes] = [await family('أسرة تستعير'), await family('أسرة تستلم')];
    await need(borrows, { itemId: bed, quantity: 1 });
    await need(takes, { itemId: blanket, quantity: 1 });
    await isTold(lender, DELIVER, borrows);
    await isTold(issuer, DELIVER, takes);
    eq(said(await told(lender, DELIVER, borrows)), `احتياج متاح للتسليم | ${borrows.nameAr}`, 'the same text');
    eq((await told(issuer, DELIVER, borrows)).length, 0, 'the loan is not told to who only finishes issues');
    eq((await told(lender, DELIVER, takes)).length, 0, 'the issue is not told to who only lends');
  });

  await s.proof(3, 'A money need is told to who pays it and may see it, and is «تم» once paid', async () => {
    const finance = await person('finance', ['FinanceManager']);
    const payer = await person('payer', [], ['Finance.Transactions.Submit']);
    const reader = await person('reader', [], ['Beneficiaries.Needs.ViewMoney']);
    // Two accountants with one fund each: the fund that pays the needs, and another.
    const elsewhere = (await api('POST', '/api/finance/funds', admin, { code: `NTFFAM${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق لا يخدم الاحتياجات ${f.tag}`, notes: null }, [201])).id;
    const withFund = async (label, fundId) => {
      const user = await newUser(admin, `ntffam${label}`, ['Accountant']);
      await api('POST', `/api/employees/${user.id}/permissions/deny`, admin, { permission: 'Finance.Funds.AllFunds', reason: 'KPROOF', expiresAt: null }, [200, 204]);
      await setFundAccess(admin, fundId, user.id);
      return { ...user, token: await userToken(admin, user) };
    };
    const [inFund, outside] = [await withFund('infund', moduleFund('Needs')), await withFund('outside', elsewhere)];
    await feedNeeds(admin, 5000);
    const household = await family('أسرة سعيد');
    const box = sql1('select "Id" from fin."FinancialAccounts" where "IsActive" order by "Balance" desc limit 1');
    const id = await need(household, money(1234, { accountId: box, description: 'KPROOF إيجار' }));
    await isTold(accountant, PAY, household);
    const [row] = await told(accountant, PAY, household);
    eq(`${row.titleAr} | ${row.lineAr}`, `احتياج مالي بانتظار الصرف | ${household.nameAr}`, 'the text');
    const opened = await one(accountant.token, row.id);
    eq(JSON.stringify(opened.records), JSON.stringify([{ recordId: id, nameAr: household.nameAr }]), 'it opens the need, by the family');
    ok(!/1234|1,234|إيجار/.test(JSON.stringify([row, opened])), 'neither the amount nor what it pays for is said anywhere');
    eq((await told(finance, PAY, household)).length, 1, 'المدير المالي');
    eq((await mine(keeper.token, PAY)).length, 0, 'not a storekeeper');
    eq((await mine(reader.token, PAY)).length, 0, 'not who only sees money needs');
    eq((await mine(payer.token, PAY)).length, 0, 'not who may pay but does not see them');

    eq((await told(inFund, PAY, household)).length, 1, 'who has the fund that pays the needs');
    eq((await mine(outside.token, PAY)).length, 0, 'not who has another fund alone');
    const { refused } = await api('POST', '/api/finance/expenses/from-needs', outside.token, { needIds: [id] });
    eq(refused.map((r) => r.needId).join(), id, 'who could not pay it');

    await press(inFund.token, 'finance/expenses', id);
    await isDone(accountant, PAY, household);
  });

  await s.proof(4, 'What is told is «جاهزة للتنفيذ» of the needs page, no more and no fewer', async () => {
    const [full, empty] = [await f.product('مرتبة'), await f.product('موقد')];
    await inStock(full, 20);
    const household = await family('أسرة كل الحالات');
    const ready = [
      await need(household, { itemId: full, quantity: 1 }),
      await need(household, money(50)),
      await need(household, money(60, { accountId: null })), // the account is Finance's to choose
    ];
    await need(household, { itemId: empty, quantity: 1 }); // short of stock
    await need(household, { itemId: full, quantity: 500 }); // more than there is
    const bare = await need(household, money(70));
    sql(`update ben."Needs" set "ExpenseCategoryId" = null where "Id" = '${bare}'`); // its data is not complete, as an old one's may be
    const dropped = await need(household, { itemId: full, quantity: 1 });
    await api('POST', `/api/needs/${dropped}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await check();
    const page = (await api('GET', `/api/needs?familyId=${household.id}&turn=Now`, admin)).map((n) => n.id).sort();
    eq(page.join(), [...ready].sort().join(), 'the page');
    eq((await waiting(household, DELIVER, PAY)).join(), page.join(), 'the notifications');
  });

  await s.proof(5, '«تم» when it can no longer be done: the stock is gone, a document is being prepared, the need is cancelled or deleted', async () => {
    const drafter = await person('drafter', [], ['Inventory.StockEntries.Create', 'Inventory.StockEntries.View', 'Inventory.Beneficiaries.View']);
    const [goes, stays] = [await f.product('مروحة'), await f.product('خزانة')];
    await inStock(goes, 1);
    await inStock(stays, 9);
    const names = ['أسرة نفد رصيدها', 'أسرة إذنها مسودة', 'أسرة ألغي احتياجها', 'أسرة حذف احتياجها', 'أسرة تنتظر'];
    const [short, prepared, cancelled, deleted, remains] = await names.reduce(async (all, name) => [...await all, await family(name)], Promise.resolve([]));
    await need(short, { itemId: goes, quantity: 1 });
    const ids = [];
    for (const household of [prepared, cancelled, deleted, remains]) ids.push(await need(household, { itemId: stays, quantity: 1 }));
    const keeps = async (household) => (await waits(keeper, household, DELIVER)).length;
    for (const household of [short, prepared, cancelled, deleted, remains]) await waitFor(async () => (await keeps(household)) === 1, `${household.nameAr}: told`, 30000);

    await f.count(f.ids.main, [[goes, 0]]);
    eq((await press(drafter.token, 'inventory/stock-issues', ids[0])).status, 'Draft', 'a document that is not finished');
    await api('POST', `/api/needs/${ids[1]}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await api('DELETE', `/api/needs/${ids[2]}`, admin, undefined, [200, 204]);
    for (const household of [short, prepared, cancelled, deleted]) await waitFor(async () => (await keeps(household)) === 0, `${household.nameAr}: nothing waits`, 30000);
    eq(await keeps(remains), 1, 'the one that can still be delivered waits');
  });

  await s.proof(6, 'A need under a health need is nowhere for who does not hold the health permission', async () => {
    const trusted = await person('health', ['Storekeeper'], [HEALTH]);
    const blind = await person('blind', [], ['Inventory.Beneficiaries.View', 'Inventory.Beneficiaries.Update']);
    const medicine = await f.product('دواء');
    await inStock(medicine, 5);
    const household = await family('أسرة مريض');
    const patient = await headOf(household);
    const ill = (fields) => need(household, { categoryId: medical, beneficiaryId: patient, ...fields });
    await ill({ itemId: medicine, quantity: 1, neededBy: dayOffset(1) });
    await ill(money(90));
    await isTold(trusted, DELIVER, household);
    await isTold({ token: admin }, PAY, household);
    await morning(DATE);
    // By the windows: a line names two records, and the needs of other runners reach their dates in the same morning.
    eq((await waits(officer, household, DATE)).length, 1, 'باحث اجتماعي holds the health permission');
    eq((await waits(keeper, household, DELIVER)).length, 0, 'the storekeeper, who does not');
    eq((await waits(accountant, household, PAY)).length, 0, 'the accountant, who does not');
    eq((await waits(blind, household, DATE)).length, 0, 'who edits families and does not');

    // What was already sent is hidden too, once the permission is taken away.
    const [row] = await told(trusted, DELIVER, household);
    const before = await unread(trusted.token);
    await api('POST', `/api/employees/${trusted.id}/permissions/deny`, admin, { permission: HEALTH, reason: 'KPROOF', expiresAt: null }, [200, 204]);
    const now = { ...trusted, token: await userToken(admin, trusted) };
    eq((await told(now, DELIVER, household)).length + (await waits(now, household, DELIVER)).length, 0, 'gone from the list');
    eq(await unread(now.token), before - 1, 'and from the number');
    eq((await attempt('GET', `/api/notifications/${row.id}`, now.token)).status, 404, 'and its window does not open');
  });

  await s.proof(7, 'A need near its date is told 3 days before and again when it is late, by its own date; not for a stopped family', async () => {
    const [far, near, today, late, stopped] = await ['أسرة بعيدة', 'أسرة قريبة', 'أسرة اليوم', 'أسرة متأخرة', 'أسرة موقوفة']
      .reduce(async (all, name) => [...await all, await family(name)], Promise.resolve([]));
    const empty = await f.product('سخان');
    const dated = (household, days) => need(household, { itemId: empty, quantity: 1, neededBy: dayOffset(days) });
    await dated(far, 4);
    const id = await dated(near, 3);
    await dated(today, 0);
    await dated(late, -1);
    await dated(stopped, -1);
    await api('POST', `/api/families/${stopped.id}/status`, admin, { status: 'Suspended', reason: 'KPROOF' }, [200, 204]);
    await morning(DATE);
    const says = async (household) => {
      const rows = await mine(officer.token, DATE);
      const has = [];
      for (const n of rows.filter((x) => !x.isDone)) {
        if ((await one(officer.token, n.id)).records.some((r) => r.nameAr === household.nameAr)) has.push(n.isLate ? 'late' : 'before');
      }
      return has.join();
    };
    eq([await says(far), await says(near), await says(today), await says(late), await says(stopped)].join(' | '), ' | before | before | late | ', 'who is told of what');
    eq((await mine(keeper.token, DATE)).length, 0, 'not a storekeeper');

    await api('PUT', `/api/needs/${id}`, admin, input({ itemId: empty, quantity: 1, neededBy: dayOffset(9) }), [204]);
    await waitFor(async () => (await says(near)) === '', 'its date moved away: nothing waits', 30000);
    await api('PUT', `/api/needs/${id}`, admin, input({ itemId: empty, quantity: 1, neededBy: dayOffset(-2) }), [204]);
    await morning(DATE);
    eq(await says(near), 'late', 'the new date is told, and it is late');
    await api('POST', `/api/needs/${id}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await waitFor(async () => (await says(near)) === '', '«تم»', 30000);
  });

  /** The researcher's opinion of a family, saved as the form does. */
  const study = (household, researcherOpinion, researcherNotes = null) => api('PUT', `/api/families/${household.id}/research`, admin, {
    researcherName: 'KPROOF باحث', researchDate: null, researcherOpinion, aidInKind: true, aidCash: false, researcherNotes, reviewerName: null, reviewDate: null, reviewerNotes: null,
  }, [204]);
  /** Days pass over what these families' research says: what was saved until now is that much older. */
  const older = (days, ...households) => {
    const ids = households.map((h) => `'${h.id}'`).join();
    sql(`update shared.audit_logs set "timestamp" = "timestamp" - interval '${days} days' where entity_name = 'FamilyResearch' and entity_id in (${ids});
         update ben."FamilyResearch" set "CreatedAtUtc" = "CreatedAtUtc" - interval '${days} days' where "FamilyId" in (${ids})`);
  };

  await s.proof(8, 'A research that is not finished is told after 7 days, and another edit does not start them again', async () => {
    const tells = [officer, await person('head', ['BeneficiariesManager'])];
    const [week, six, edited, again, stopped] = await ['أسرة أسبوع', 'أسرة ستة أيام', 'أسرة عدل بحثها', 'أسرة عاد بحثها', 'أسرة بحثها موقوف']
      .reduce(async (all, name) => [...await all, await family(name)], Promise.resolve([]));
    for (const household of [week, six, edited, again, stopped]) await study(household, 'NeedsCompletion');
    older(7, week, edited, again, stopped);
    older(6, six);
    await study(edited, 'NeedsCompletion', 'KPROOF ملاحظة لاحقة');
    await study(again, 'Deserving');
    await study(again, 'NeedsCompletion');
    await api('POST', `/api/families/${stopped.id}/status`, admin, { status: 'Suspended', reason: 'KPROOF' }, [200, 204]);
    await morning(RESEARCH);
    const records = await waiting(week, RESEARCH);
    eq(records.join(), week.id, 'it opens the family');
    eq((await waiting(edited, RESEARCH)).join(), edited.id, 'a later note changes nothing');
    eq([await waiting(six, RESEARCH), await waiting(again, RESEARCH), await waiting(stopped, RESEARCH)].join('|'), '||', 'not before 7 days, nor from an earlier time, nor a stopped family');
    for (const who of tells) eq((await mine(who.token, RESEARCH)).map((n) => `${n.isDone} ${n.isLate}`).join(), 'false false', 'the researcher and the manager are told once');
    eq((await mine(keeper.token, RESEARCH)).length, 0, 'not a storekeeper');

    await study(week, 'Deserving');
    await waitFor(async () => (await waiting(week, RESEARCH)).length === 0, '«تم»', 30000);
  });

  await s.proof(9, 'The texts for one, two, a few and many', async () => {
    /** The newest titles of a kind that hold this many records. */
    const title = async (kind, total, late = false) => (await mine(admin, kind)).find((n) => n.total === total && n.isLate === late)?.titleAr;
    const household = await family('أسرة النصوص');
    for (const [n, deliver, pay, before, late, research] of [
      [1, 'احتياج متاح للتسليم', 'احتياج مالي بانتظار الصرف', 'اقتراب موعد احتياج', 'تأخر تلبية احتياج', 'بحث اجتماعي بانتظار الإكمال'],
      [2, 'احتياجان متاحان للتسليم', 'احتياجان ماليان بانتظار الصرف', 'اقتراب موعد احتياجين', 'تأخر تلبية احتياجين', 'بحثان اجتماعيان بانتظار الإكمال'],
      [5, '5 احتياجات متاحة للتسليم', '5 احتياجات مالية بانتظار الصرف', 'اقتراب موعد 5 احتياجات', 'تأخر تلبية 5 احتياجات', '5 أبحاث اجتماعية بانتظار الإكمال'],
      [11, '11 احتياجًا متاحًا للتسليم', '11 احتياجًا ماليًا بانتظار الصرف', 'اقتراب موعد 11 احتياجًا', 'تأخر تلبية 11 احتياجًا', '11 بحثًا اجتماعيًا بانتظار الإكمال'],
    ]) {
      const each = Array.from({ length: n });
      const [item, empty] = [await f.product(`نص ${n}`), await f.product(`نص بلا رصيد ${n}`)];
      const pays = [];
      const homes = [];
      for (const _ of each) {
        await need(household, { itemId: item, quantity: 1 });
        pays.push(await need(household, { itemId: empty, quantity: 1 }));
        await need(household, { itemId: empty, quantity: 1, neededBy: dayOffset(1) });
        await need(household, { itemId: empty, quantity: 1, neededBy: dayOffset(-1) });
        const home = await family('أسرة بحث');
        await study(home, 'NeedsCompletion');
        homes.push(home);
      }
      older(8, ...homes);
      await check();
      await inStock(item, n);
      // They become money needs at one moment, so that one check finds them all.
      sql(`update ben."Needs" set "Kind" = 3, "ItemId" = null, "Quantity" = null, "WarehouseId" = null, "ReceiverName" = null, "ReceiverNationalId" = null, "ReceiverPhone" = null,
        "Amount" = 5, "ExpenseCategoryId" = '${expense}' where "Id" in (${pays.map((id) => `'${id}'`).join()})`);
      await waitFor(async () => (await title(DELIVER, n)) && (await title(PAY, n)), `${n} are told`, 30000);
      await morning(DATE, RESEARCH);
      eq(await title(DELIVER, n), deliver, `7 for ${n}`);
      eq(await title(PAY, n), pay, `8 for ${n}`);
      eq(await title(DATE, n), before, `9 before for ${n}`);
      eq(await title(DATE, n, true), late, `9 late for ${n}`);
      eq(await title(RESEARCH, n), research, `10 for ${n}`);
      const names = household.nameAr + (n > 1 ? `، ${household.nameAr}` : '') + (n > 2 ? ` +${n - 2}` : '');
      for (const kind of [DELIVER, PAY, DATE]) ok((await mine(admin, kind)).some((x) => x.total === n && x.lineAr === names), `the line of ${kind} names the family alone, for ${n}`);
    }
  });

  return s.results;
}
