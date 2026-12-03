// KOC (other costs on a production request): a «تكلفة أخرى» (name, unit amount, quantity) adds to the request's and the meal's
// cost and becomes a Draft expense on the Kitchen fund («تكاليف تشغيل المطبخ»); the kitchen edits it while the expense is a
// Draft, never while it waits or once paid; a rejected expense is sent again with a fresh draft; removing it cancels the expense.
//   node scripts/kproof/kv2/run.mjs koc
import { suite, userToken } from '../proofs/lib.mjs';
import { createAccount, FUND, approve, submit } from '../proofs/finlib.mjs';
import { roleOnlyUser } from '../inv3/inv3lib.mjs';
import { acceptanceMeals, addDays, api, eq, log, ok, sql1, world } from './kv2lib.mjs';

const line = (mealId, servings) =>
  ({ mealId, servings, plannedDate: addDays(1), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null, nameAr: null });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export default async function koc(admin) {
  const s = suite('kv2-koc');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const request = (await api('POST', '/api/kitchen/production-requests', admin, {
    kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
    notes: 'KPROOF KOC', nameAr: `KPROOF تكاليف أخرى ${w.t}`, lines: [line(m.riceChicken.id, 30), line(m.lentilSoup.id, 10)],
  })).id;
  const base = `/api/kitchen/production-requests/${request}/other-costs`;
  const lines = (await api('GET', `/api/kitchen/production-requests/${request}`, admin)).lines;
  const rice = lines.find((l) => l.mealId === m.riceChicken.id);
  const costs = () => api('GET', base, admin);
  // The expense is written by the Finance inbox after the kitchen commit (outbox) - wait until it is there.
  const settled = async (id, status) => {
    for (let i = 0; i < 60; i++) {
      const c = (await costs()).find((x) => x.id === id);
      if (c && c.paymentStatus === status) return c;
      await sleep(1000);
    }
    throw new Error(`cost ${id} never reached ${status}: ${JSON.stringify((await costs()).find((x) => x.id === id))}`);
  };
  const account = await createAccount(admin, { nameAr: `KPROOF خزينة المطبخ KOC ${w.t}`, fundId: FUND.kitchen(), opening: 50000 });
  const sendForApproval = async (expenseId) => {
    const t = await api('GET', `/api/finance/transactions/${expenseId}`, admin);
    const d = t.transaction ?? t;
    await api('PUT', `/api/finance/transactions/${expenseId}`, admin, {
      date: d.date, amount: d.amount, accountId: account, categoryId: d.categoryId, paymentMethod: 'Cash', sourceSupplierId: null, sourceText: null,
      payeeSupplierId: null, payeeFamilyId: null, payeeText: d.payeeText, reference: d.reference, notes: d.notes, kitchenId: d.kitchenId,
      seasonId: d.seasonId, fromAccountId: null, toAccountId: null,
    }, [204]);
    await submit(admin, expenseId);
  };

  let labour;
  let shared;
  await s.proof('KOC.1', 'a cost needs a line (KPW); a line cost and an older request-wide cost: each makes a Draft expense on the Kitchen fund under «تكاليف تشغيل المطبخ»', async () => {
    labour = (await api('POST', base, admin, { lineId: rice.id, nameAr: 'عمالة طبخ', unitAmount: 150, quantity: 2, note: 'KPROOF' }, [201])).id;
    // KPW: a new cost needs a line; a request-wide cost is an older one (made here on a line, then its line cleared by SQL).
    await api('POST', base, admin, { lineId: null, nameAr: 'غاز', unitAmount: 40, quantity: 2.5, note: null }, [400]);
    const soupLine = lines.find((l) => l.mealId === m.lentilSoup.id);
    shared = (await api('POST', base, admin, { lineId: soupLine.id, nameAr: 'غاز', unitAmount: 40, quantity: 2.5, note: null }, [201])).id;
    sql1(`update kit."ProductionRequestOtherCosts" set "LineId" = null where "Id" = '${shared}'`);
    const c = await settled(labour, 'Draft');
    await settled(shared, 'Draft');
    eq(c.total, 300, 'total = amount × quantity');
    eq(c.lineId, rice.id, 'on the line');
    const exp = sql1(`select t."Status" || '|' || t."Amount"::numeric(18,2) || '|' || f."Kind" || '|' || c."Code" || '|' || (t."AccountId" is null)
      from fin."FinancialTransactions" t join fin."Funds" f on f."Id" = t."FundId" join fin."TransactionCategories" c on c."Id" = t."CategoryId"
      where t."Id" = '${c.expenseId}'`);
    eq(exp, '1|300.00|2|KITCHEN-OTHER|true', 'Draft 300 on the Kitchen fund, KITCHEN-OTHER, no account yet');
    log(`  expense ${c.expenseNumber}`);
  });

  await s.proof('KOC.2', 'the cost sheet adds them: total = materials + other costs; the line cost goes to its meal, the shared one by servings', async () => {
    const sheet = await api('GET', `/api/kitchen/production-requests/${request}/cost-sheet`, admin);
    eq(sheet.otherCostsTotal, 400, 'other costs 300 + 100');
    eq(Number((sheet.totalCost - sheet.materialsCost).toFixed(2)), 400, 'total = materials + other');
    const riceMeal = sheet.meals.find((x) => x.mealId === m.riceChicken.id);
    const soup = sheet.meals.find((x) => x.mealId === m.lentilSoup.id);
    eq(riceMeal.otherCost, 375, 'rice: 300 + 30/40 of 100');
    eq(soup.otherCost, 25, 'soup: 10/40 of 100');
    eq(Number((riceMeal.cost - riceMeal.materialsCost).toFixed(2)), 375, 'meal cost includes it');
  });

  await s.proof('KOC.3', 'editing a Draft cost updates the Draft expense; a bad amount is 400; a line of another request is 400', async () => {
    await api('PUT', `${base}/${labour}`, admin, { lineId: rice.id, nameAr: 'عمالة طبخ', unitAmount: 160, quantity: 2, note: null }, [204]);
    const c = (await costs()).find((x) => x.id === labour);
    eq(c.total, 320, 'cost total');
    for (let i = 0; i < 60 && sql1(`select "Amount"::numeric(18,2) from fin."FinancialTransactions" where "Id" = '${c.expenseId}'`) !== '320.00'; i++) await sleep(1000);
    eq(sql1(`select "Amount"::numeric(18,2) from fin."FinancialTransactions" where "Id" = '${c.expenseId}'`), '320.00', 'expense follows');
    await api('POST', base, admin, { lineId: null, nameAr: 'x', unitAmount: 0, quantity: 1, note: null }, [400]);
    await api('POST', base, admin, { lineId: crypto.randomUUID(), nameAr: 'x', unitAmount: 1, quantity: 1, note: null }, [400]);
  });

  await s.proof('KOC.4', 'once Finance submits, the cost is locked (409); approved = paid, it can\'t be edited or removed', async () => {
    const c = (await costs()).find((x) => x.id === labour);
    await sendForApproval(c.expenseId);
    eq((await settled(labour, 'PendingApproval')).paymentStatus, 'PendingApproval', 'pending');
    await api('PUT', `${base}/${labour}`, admin, { lineId: rice.id, nameAr: 'عمالة طبخ', unitAmount: 1, quantity: 1, note: null }, [409]);
    await approve(admin, c.expenseId);
    await settled(labour, 'Approved');
    await api('PUT', `${base}/${labour}`, admin, { lineId: rice.id, nameAr: 'عمالة طبخ', unitAmount: 1, quantity: 1, note: null }, [409]);
    await api('DELETE', `${base}/${labour}?reason=${encodeURIComponent('KPROOF')}`, admin, undefined, [409]);
  });

  await s.proof('KOC.5', 'a rejected expense: the next edit sends a fresh Draft; removing a Draft cost cancels its expense', async () => {
    const c = (await costs()).find((x) => x.id === shared);
    await sendForApproval(c.expenseId);
    await api('POST', `/api/finance/transactions/${c.expenseId}/reject`, admin, { reason: 'KPROOF رفض' }, [204]);
    await settled(shared, 'Rejected');
    await api('PUT', `${base}/${shared}`, admin, { lineId: null, nameAr: 'غاز', unitAmount: 40, quantity: 3, note: null }, [204]);
    const again = await settled(shared, 'Draft');
    ok(again.expenseId !== c.expenseId, 'a new expense');
    eq(sql1(`select "Amount"::numeric(18,2) from fin."FinancialTransactions" where "Id" = '${again.expenseId}'`), '120.00', 'new amount');
    await api('DELETE', `${base}/${shared}?reason=${encodeURIComponent('KPROOF إزالة')}`, admin, undefined, [204]);
    ok(!(await costs()).some((x) => x.id === shared), 'gone from the list');
    for (let i = 0; i < 60 && sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${again.expenseId}'`) !== '5'; i++) await sleep(1000);
    eq(sql1(`select "Status" from fin."FinancialTransactions" where "Id" = '${again.expenseId}'`), '5', 'expense Cancelled');
    eq(sql1(`select "IsActive" from kit."ProductionRequestOtherCosts" where "Id" = '${shared}'`), 'f', 'row kept, inactive (BR-007)');
  });

  await s.proof('KOC.6', 'the names list suggests names used before; a Cook sees the costs with no money and can\'t add one', async () => {
    const names = await api('GET', `/api/kitchen/other-cost-names?kitchenId=${w.kitchenId}`, admin);
    ok(names.includes('عمالة طبخ') && names.includes('غاز'), `names ${JSON.stringify(names)}`);
    const cook = await roleOnlyUser(admin, 'Cook', 'koccook');
    await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204, 409]);
    const t = await userToken(admin, cook);
    const seen = await api('GET', base, t);
    ok(seen.length === 1 && seen[0].total == null && seen[0].unitAmount == null, 'money hidden');
    await api('POST', base, t, { lineId: null, nameAr: 'x', unitAmount: 1, quantity: 1, note: null }, [403]);
  });

  await s.proof('KOC.7', 'the meal cost includes other costs everywhere: a line of 100 servings with 700 other costs shows actual = materials + 700 and per serving +7 on the card and on its meal batch', async () => {
    const req = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: null, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null,
      notes: 'KPROOF KOC.7', nameAr: `KPROOF تكلفة الوجبة ${w.t}`, lines: [{ ...line(m.lentilSoup.id, 100), plannedDate: addDays(0) }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${req}/approve?supply=false`, admin, {});
    const soup = (await api('GET', `/api/kitchen/production-requests/${req}`, admin)).lines[0].id;
    const mr = await api('POST', '/api/kitchen/dev/line-transfer', admin, { lineId: soup, sourceWarehouseId: w.main });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    await api('POST', `/api/kitchen/production-lines/${soup}/other-costs`, admin, { nameAr: 'عمالة', unitAmount: 700, quantity: 1, note: 'KPROOF' }, [201]);
    const before = (await api('GET', `/api/kitchen/production-lines/${soup}/card`, admin)).cost;
    eq(before.estTotalCost, Number(((before.estCost ?? 0) + 700).toFixed(2)), 'estimate total = materials estimate + 700');
    await api('POST', `/api/kitchen/production-lines/${soup}/start`, admin, {});
    await api('POST', `/api/kitchen/production-lines/${soup}/finish`, admin, { servings: 100, ingredients: null, notes: 'KPROOF' });
    const c = (await api('GET', `/api/kitchen/production-lines/${soup}/card`, admin)).cost;
    ok(c.actualCost !== null && c.actualCost > 0, 'materials have a value');
    eq(c.totalCost, Number((c.actualCost + 700).toFixed(2)), 'total = materials + other');
    eq(c.actualTotalPerServing, Number(((c.actualCost + 700) / 100).toFixed(2)), 'actual per serving includes other costs');
    eq(c.totalPerServing, c.actualTotalPerServing, 'the headline per meal is the same figure');
    eq(c.variance, Number((c.actualTotalPerServing - c.estTotalPerServing).toFixed(2)), 'variance compares totals per serving');
    const [b] = await api('GET', `/api/kitchen/meal-batches?lineId=${soup}`, admin);
    eq(b.otherUnitCost, 7, 'batch: other costs 700 ÷ 100');
    eq(b.unitCost, Number((b.materialsUnitCost + 7).toFixed(4)), 'batch unit cost = materials + other per serving');
    log(`  card ${c.actualCost} + 700 = ${c.totalCost} → ${c.actualTotalPerServing}/serving; batch ${b.materialsUnitCost} + 7 = ${b.unitCost}`);
  });

  return s.results;
}
