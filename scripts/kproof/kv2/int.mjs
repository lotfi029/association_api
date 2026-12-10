// INT (2026-12-10, the cross-module review): the modules hand money to Finance.   node scripts/kproof/kv2/run.mjs int
//
//   INT.1  a confirmed sponsor payment becomes ONE Draft income in Finance (category SPONSOR, the sponsorship's fund, no
//          account); its amount can't be changed in Finance (409 Finance.SponsorshipDocumentLocked)
//   INT.2  an executed cash disbursement order becomes ONE Draft expense (category SPONSOR-OUT) paid to the family
//   INT.3  a production line moved to another fund moves its other costs' Draft expenses with it
import { suite } from '../proofs/lib.mjs';
import { familyBody, familyHead } from '../proofs/lib.mjs';
import { createAccount, expectError, FUND } from '../proofs/finlib.mjs';
import { addDays, api, eq, ok, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function waitFor(query, label) {
  for (let i = 0; i < 60; i++) {
    const v = sql1(query);
    if (v) return v;
    await sleep(1000);
  }
  throw new Error(`timed out waiting for ${label}`);
}
const doc = (where) => sql1(`select t."Type" || '|' || t."Status" || '|' || t."Amount"::numeric(18,2) || '|' || t."FundId" || '|' || coalesce(c."Code", '-')
  || '|' || coalesce(t."AccountId"::text, '-') || '|' || coalesce(t."PayeeFamilyId"::text, '-') || '|' || t."IsSystemGenerated"
  from fin."FinancialTransactions" t left join fin."TransactionCategories" c on c."Id" = t."CategoryId" where ${where}`);

export default async function int(admin) {
  const s = suite('kv2-int');
  const tag = `INT${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '1 month')::date`);
  const general = FUND.general();
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`);
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');

  const supplierId = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${tag}`, supplierType: 'DonorIndividual', phone: '0101' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF INT' }, [201])).id;
  const famName = `KPROOF-INT أسرة ${tag}`;
  const familyId = (await api('POST', '/api/families', admin, familyBody({ fullNameAr: famName, head: familyHead(famName), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  const sp = (await api('POST', '/api/spn/sponsorships', admin, {
    type: 'Direct',
    sponsorship: { nameAr: `KPROOF-كفالة ${tag}`, fundId: general, createFund: false, targetFamilies: null, startDate: start, endDate: null, notes: null },
    sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
  }, [201])).id;
  const needId = (await api('POST', `/api/spn/families/${familyId}/needs`, admin, {
    need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF مصروف ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
      dueDate: start, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
    cost: { quantity: null, unitPrice: null, amount: 250 }, cashAlternative: null }, [201])).id;
  await api('POST', `/api/spn/needs/${needId}/submit`, admin, undefined, [200]);
  await api('POST', `/api/spn/sponsorships/${sp}/activate`, admin, undefined, [204]);
  await api('POST', `/api/spn/sponsorships/${sp}/assignments`, admin, { needId, memberId: null, fromDate: start }, [201]);
  const memberId = (await api('GET', `/api/spn/sponsorships/${sp}`, admin)).members[0].id;

  let incomeId;
  await s.proof('INT.1', 'a confirmed sponsor payment is one Draft income in Finance; its amount is locked there', async () => {
    const pay = (await api('POST', `/api/spn/sponsorships/${sp}/payments`, admin, { memberId, amount: 1000, paidOn: today, reference: `KPROOF ${tag}`, notes: null }, [201])).id;
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`), '0', 'nothing before confirm');
    await api('POST', `/api/spn/payments/${pay}/confirm`, admin, undefined, [204]);
    incomeId = await waitFor(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`, 'the income draft');
    eq(doc(`t."Id" = '${incomeId}'`), `1|1|1000.00|${general}|SPONSOR|-|-|true`, 'Draft income, sponsorship fund, SPONSOR, no account');
    eq(sql1(`select count(*) from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${pay}'`), '1', 'exactly one');
    const account = await createAccount(admin, { nameAr: `KPROOF خزينة INT ${tag}`, fundId: general });
    const d = await api('GET', `/api/finance/transactions/${incomeId}`, admin);
    const body = { date: d.date, amount: 999, accountId: account, categoryId: d.categoryId, paymentMethod: null, sourceSupplierId: d.sourceSupplierId,
      sourceText: null, payeeSupplierId: null, payeeFamilyId: null, payeeText: null, reference: d.reference, notes: d.notes, fromAccountId: null, toAccountId: null };
    await expectError('PUT', `/api/finance/transactions/${incomeId}`, admin, body, 409, 'Finance.SponsorshipDocumentLocked');
    eq((await api('GET', `/api/finance/transactions/${incomeId}`, admin)).lockedBy, 'Sponsorship', 'the detail says Beneficiaries owns the amount and fund');
    await api('PUT', `/api/finance/transactions/${incomeId}`, admin, { ...body, amount: 1000 }, [204]);
    eq(sql1(`select "AccountId" from fin."FinancialTransactions" where "Id" = '${incomeId}'`), account, 'the account can still be picked');
  });

  await s.proof('INT.2', 'an executed cash order is one Draft expense (SPONSOR-OUT) paid to the family', async () => {
    const due = await api('GET', `/api/spn/due?sponsorshipId=${sp}`, admin);
    const row = due.rows.find((r) => r.needId === needId && r.day <= today) ?? (() => { throw new Error('no due row'); })();
    const order = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }], notes: `KPROOF ${tag}` }, [201])).id ?? null;
    const orderId = order ?? sql1(`select "Id" from spn."Orders" where "SponsorshipId" = '${sp}' order by "CreatedAtUtc" desc limit 1`);
    await api('POST', `/api/spn/orders/${orderId}/execute`, admin, undefined, [204]);
    const total = sql1(`select "Total"::numeric(18,2) from spn."Orders" where "Id" = '${orderId}'`);
    const id = await waitFor(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId" = '${orderId}'`, 'the expense draft');
    eq(doc(`t."Id" = '${id}'`), `2|1|${total}|${general}|SPONSOR-OUT|-|${familyId}|true`, 'Draft expense to the family');
  });

  await s.proof('INT.3', 'a production line moved to another fund takes its other costs\' Draft expenses with it', async () => {
    const w = await pnkWorld(admin);
    const line = await api('POST', '/api/kitchen/production-lines', admin, {
      mealId: w.meals.riceChicken.id, servings: 20, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null,
      fundId: general, warehouseId: w.main, nameAr: null }).then((r) => r.id ?? r);
    const cost = (await api('POST', `/api/kitchen/production-lines/${line}/other-costs`, admin, { nameAr: 'غاز', unitAmount: 50, quantity: 2, note: 'KPROOF INT' }, [201]));
    const costId = cost.id ?? cost;
    const expenseId = sql1(`select "ExpenseId" from kit."LineOtherCosts" where "Id" = '${costId}'`);
    await waitFor(`select "Id" from fin."FinancialTransactions" where "Id" = '${expenseId}'`, 'the cost expense');
    eq(sql1(`select "FundId" from fin."FinancialTransactions" where "Id" = '${expenseId}'`), general, 'starts on the line fund');
    const kitchen = FUND.kitchen();
    await api('PUT', `/api/kitchen/production-lines/${line}`, admin, { servings: 20, plannedDate: addDays(1), recipeVersionId: null, fundId: kitchen, warehouseId: w.main, setSources: true }, [204]);
    await waitFor(`select "Id" from fin."FinancialTransactions" where "Id" = '${expenseId}' and "FundId" = '${kitchen}'`, 'the expense on the new fund');
    eq(sql1(`select "Status" || '|' || "Amount"::numeric(18,2) || '|' || coalesce("AccountId"::text, '-') from fin."FinancialTransactions" where "Id" = '${expenseId}'`),
      '1|100.00|-', 'still a Draft, same amount, account cleared');
    ok(true, 'moved');
  });

  return s.results;
}
