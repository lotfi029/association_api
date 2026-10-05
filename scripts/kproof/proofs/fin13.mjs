// FINANCE rev. 2 L6 (docs/FINANCE-R2-PLAN.md §3.5; review R5, R6): fixed assets and their depreciation. Every asset lives
// in a tagged Other fund made here, so the register filter is this run's own. The run itself is org-wide (FinanceManager
// holds AllFunds), so the month figures are always asserted per asset id of this run. Ends with fin_balance_check.sql and
// fin_loan_check.sql, and the proof that no asset action writes MoneyLedger.
import { api, eq, log, ok, sql1, suite, today } from './lib.mjs';
import { approve, assertLoanConsistent, categoryId, createAccount, expectError, expense, financeFixture, income, reverse, submit } from './finlib.mjs';

const ledgerCount = () => Number(sql1(`select count(*) from fin."MoneyLedger"`));

export default async function fin13(f) {
  const s = suite('fin13');
  const { admin } = f.tokens;
  const fin = await financeFixture(f);
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const day = today();
  const [ty, tm] = day.split('-').map(Number);
  const prev = (n) => { const d = new Date(Date.UTC(ty, tm - 1 - n, 1)); return { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1 }; };
  const ctx = {};
  const A = '/api/finance/assets';

  const asset = (o) => ({
    source: o.source, nameAr: `KPROOF-${o.name} ${f.tag}`, categoryId: o.categoryId ?? ctx.category, fundId: o.fundId ?? ctx.fund,
    acquiredOn: o.acquiredOn ?? null, cost: o.cost ?? null, openingDepreciation: o.opening ?? null, lifeYears: o.life ?? null,
    purchaseTransactionId: o.purchase ?? null, donorSupplierId: null, location: o.location ?? null, custodianEmployeeId: null, notes: 'KPROOF',
  });
  const create = async (o, expected = [201]) => (await api('POST', A, acc, asset(o), expected))?.id;
  const accum = (id) => Number(sql1(`select coalesce(sum("Amount"), 0) from fin."AssetDepreciation" where "AssetId" = '${id}'`));
  const purchase = async (amount, date, category = 'ASSET-PURCH') => {
    const id = await expense(acc, { accountId: ctx.cash, amount, date, category });
    await submit(acc, id);
    await approve(fm, id);
    return id;
  };
  const run = (year, month, expected = [200]) => api('POST', `${A}/depreciation`, fm, { year, month }, expected);

  await s.proof(0, 'Setup: a tagged Other fund, a cash account (500,000 opening on 2024-01-01), a category with life 3', async () => {
    ctx.fund = (await api('POST', '/api/finance/funds', fm, { code: `F13${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق الأصول ${f.tag}`, nameEn: null, notes: null })).id;
    ctx.cash = await createAccount(fm, { nameAr: `KPROOF-خزينة الأصول ${f.tag}`, fundId: ctx.fund, opening: 500000, date: '2024-01-01' });
    ctx.category = (await api('POST', `${A}/categories`, fm, { nameAr: `KPROOF-أجهزة ${f.tag}`, defaultLifeYears: 3 })).id;
    ctx.ledgerBefore = ledgerCount();
  });

  await s.proof(1, 'A purchase of a non-asset category → 409 Asset.NotAssetPurchase', async () => {
    const p = await purchase(6000, '2024-06-01', 'GENERAL-EXP');
    await expectError('POST', A, acc, asset({ source: 'Purchase', name: 'غير أصل', purchase: p }), 409, 'Asset.NotAssetPurchase');
  });

  await s.proof(2, 'FA2 from an asset purchase (45,000, 2024-06-01, life 5): cost, date and fund from the purchase; the same purchase again → 409 Asset.PurchaseAlreadyLinked', async () => {
    ctx.p2 = await purchase(45000, '2024-06-01');
    ctx.fa2 = await create({ source: 'Purchase', name: 'سيارة', purchase: ctx.p2, life: 5 });
    const d = await api('GET', `${A}/${ctx.fa2}`, fm);
    log(`fin13 2: ${d.asset.number} cost ${d.asset.cost} acquired ${d.asset.acquiredOn} fund ${d.asset.fundNameAr} monthly ${d.asset.monthly} purchase ${d.asset.purchaseNumber}`);
    ok(/^FA_[0-9]{6}$/.test(d.asset.number), 'number FA_NNNNNN');
    eq(d.asset.cost, 45000, 'cost from the purchase');
    eq(d.asset.acquiredOn, '2024-06-01', 'date from the purchase');
    eq(d.asset.monthly, 750, 'monthly 45,000 ÷ 60');
    await expectError('POST', A, acc, asset({ source: 'Purchase', name: 'سيارة مكررة', purchase: ctx.p2 }), 409, 'Asset.PurchaseAlreadyLinked');
  });

  await s.proof(3, 'R5: below Finance.Assets.MinValue (5,000) → 409 Asset.BelowMinValue for all three sources', async () => {
    const small = await purchase(3000, '2024-06-02');
    await expectError('POST', A, acc, asset({ source: 'Purchase', name: 'صغير', purchase: small }), 409, 'Asset.BelowMinValue');
    await expectError('POST', A, acc, asset({ source: 'InKind', name: 'صغير', acquiredOn: '2025-01-01', cost: 4000 }), 409, 'Asset.BelowMinValue');
    await expectError('POST', A, acc, asset({ source: 'Opening', name: 'صغير', acquiredOn: '2023-01-01', cost: 4999.99, opening: 0 }), 409, 'Asset.BelowMinValue');
  });

  await s.proof(4, 'The prototype assets, run to 2026-08 → accumulated FA1 5,000 / FA2 19,500 / FA3 8,600 / FA4 0', async () => {
    ctx.fa1 = await create({ source: 'InKind', name: 'أجهزة حاسب', acquiredOn: '2025-10-15', cost: 18000, life: 3 });
    ctx.fa3 = await create({ source: 'Opening', name: 'أثاث', acquiredOn: '2023-01-10', cost: 12000, opening: 0, life: 5 });
    ctx.fa4 = await create({ source: 'Opening', name: 'أرض', acquiredOn: '2023-01-10', cost: 350000, opening: 0, life: 0 });
    // Dispose test asset (proof 9): 1-year asset disposed on 2026-06-20, before the run.
    ctx.fa6 = await create({ source: 'InKind', name: 'طابعة', acquiredOn: '2026-01-10', cost: 6000, life: 1 });
    const disposal = await api('POST', `${A}/${ctx.fa6}/dispose`, fm, { date: '2026-06-20', type: 'Scrapped', saleTransactionId: null, reason: 'KPROOF تلف' });
    log(`fin13 4: FA6 disposed 2026-06-20 → book ${disposal.bookValue}`);
    const r = await run(2026, 8);
    const mine = r.assets.filter((a) => [ctx.fa1, ctx.fa2, ctx.fa3, ctx.fa4, ctx.fa6].includes(a.assetId));
    log(`fin13 4: run 2026-08 → ${r.rows} rows total ${r.total}; this run's assets ${JSON.stringify(mine.map((a) => [a.number, a.months, a.amount, a.accumulatedAfter]))}`);
    eq(accum(ctx.fa1), 5000, 'FA1 18,000/3y from 2025-10-15: 10 × 500');
    eq(accum(ctx.fa2), 19500, 'FA2 45,000/5y from 2024-06-01: 26 × 750');
    eq(accum(ctx.fa3), 8600, 'FA3 12,000/5y from 2023-01-10: 43 × 200');
    eq(accum(ctx.fa4), 0, 'FA4 land: no depreciation');
    eq(Number(sql1(`select count(*) from fin."AssetDepreciation" where "AssetId"='${ctx.fa6}' and ("Year", "Month") > (2026, 6)`)), 0, 'FA6: no month after its disposal month');
    eq(accum(ctx.fa6), 2500, 'FA6 6,000/1y: Feb-Jun = 5 × 500');
  });

  await s.proof(5, `R6: the current month → 409 Asset.MonthNotClosed; the previous month (${prev(1).year}-${prev(1).month}) adds FA1 500 + FA2 750 + FA3 200 = 1,450`, async () => {
    await expectError('POST', `${A}/depreciation`, fm, { year: ty, month: tm }, 409, 'Asset.MonthNotClosed');
    const before = accum(ctx.fa1) + accum(ctx.fa2) + accum(ctx.fa3);
    const r = await run(prev(1).year, prev(1).month);
    const after = accum(ctx.fa1) + accum(ctx.fa2) + accum(ctx.fa3);
    log(`fin13 5: run ${prev(1).year}-${prev(1).month} → ${r.rows} rows; FA1+FA2+FA3 ${before} → ${after}`);
    if (prev(1).year === 2026 && prev(1).month === 9) eq(after - before, 1450, '+1,450.00 for 2026-09');
    else ok(after > before, 'the previous month adds depreciation');
    ctx.lastRun = prev(1);
  });

  await s.proof(6, 'A re-run of the same month writes 0 rows for this run\'s assets', async () => {
    const before = Number(sql1(`select count(*) from fin."AssetDepreciation" where "AssetId" in ('${ctx.fa1}','${ctx.fa2}','${ctx.fa3}')`));
    const r = await run(ctx.lastRun.year, ctx.lastRun.month);
    const after = Number(sql1(`select count(*) from fin."AssetDepreciation" where "AssetId" in ('${ctx.fa1}','${ctx.fa2}','${ctx.fa3}')`));
    log(`fin13 6: re-run → ${r.rows} rows overall; this run's rows ${before} → ${after}`);
    eq(after, before, 'no new rows');
    ok(!r.assets.some((a) => [ctx.fa1, ctx.fa2, ctx.fa3].includes(a.assetId)), 'none of this run\'s assets in the result');
  });

  await s.proof(7, 'Undo 2026-08 while a later month exists → 409 Asset.NotLatestRun; undo the latest month → OK, then re-run it', async () => {
    await expectError('DELETE', `${A}/depreciation/2026/8`, fm, undefined, 409, 'Asset.NotLatestRun');
    const before = accum(ctx.fa2);
    const undone = await api('DELETE', `${A}/depreciation/${ctx.lastRun.year}/${ctx.lastRun.month}`, fm);
    const mid = accum(ctx.fa2);
    await run(ctx.lastRun.year, ctx.lastRun.month);
    log(`fin13 7: undo ${ctx.lastRun.year}-${ctx.lastRun.month} deleted ${undone.deleted} rows; FA2 ${before} → ${mid} → re-run ${accum(ctx.fa2)}`);
    eq(before - mid, 750, 'FA2 lost exactly its last month');
    eq(accum(ctx.fa2), before, 're-run restores it');
  });

  await s.proof(8, 'A 3-year asset walked to its end: 36 months, accumulated = cost exactly (10,000 → 35 × 277.78 + 277.70)', async () => {
    ctx.fa5 = await create({ source: 'InKind', name: 'مكيف', acquiredOn: '2023-01-15', cost: 10000, life: 3 });
    await run(ctx.lastRun.year, ctx.lastRun.month);
    const rows = sql1(`select count(*) || ' | ' || sum("Amount") || ' | ' || max("Amount") || ' | ' || min("Amount") from fin."AssetDepreciation" where "AssetId" = '${ctx.fa5}'`);
    const last = sql1(`select "Year" || '-' || "Month" || ' ' || "Amount" from fin."AssetDepreciation" where "AssetId" = '${ctx.fa5}' order by "Year" desc, "Month" desc limit 1`);
    log(`fin13 8: rows | sum | max | min = ${rows}; last ${last}`);
    eq(rows, '36 | 10000.00 | 277.78 | 277.70', '36 months summing to the cost');
    eq(last, '2026-1 277.70', 'the last month (Jan 2026) takes the remainder');
  });

  await s.proof(9, 'Dispose: no month after the disposal month (FA6); a disposal dated before a depreciated month → 409 Asset.HasDepreciation; restore after a later run → 409 Asset.LaterRunExists (D-34)', async () => {
    await expectError('POST', `${A}/${ctx.fa3}/dispose`, fm, { date: '2026-07-01', type: 'Scrapped', saleTransactionId: null, reason: 'KPROOF' }, 409, 'Asset.HasDepreciation');
    await expectError('POST', `${A}/${ctx.fa6}/restore`, fm, undefined, 409, 'Asset.LaterRunExists');
    await expectError('PUT', `${A}/${ctx.fa6}`, acc, {
      nameAr: 'KPROOF', categoryId: ctx.category, fundId: ctx.fund, acquiredOn: '2026-01-10', cost: 6000, openingDepreciation: 0, lifeYears: 1,
      location: null, custodianEmployeeId: null, notes: null }, 409, 'Asset.Disposed');
  });

  await s.proof(10, 'Sale of the land (book 350,000) for an approved income 360,000 → gain 10,000; restore today (no later run) → Active again', async () => {
    const sale = await income(acc, { accountId: ctx.cash, amount: 360000, category: 'ASSET-SALE' });
    await submit(acc, sale);
    await approve(fm, sale);
    const r = await api('POST', `${A}/${ctx.fa4}/dispose`, fm, { date: day, type: 'Sold', saleTransactionId: sale, reason: 'KPROOF بيع' });
    log(`fin13 10: ${JSON.stringify(r)}`);
    eq(r.bookValue, 350000, 'book value');
    eq(r.gainOrLoss, 10000, 'gain');
    await expectError('POST', `${A}/${ctx.fa1}/dispose`, fm, { date: day, type: 'Sold', saleTransactionId: sale, reason: 'KPROOF' }, 409, 'Asset.SaleInvalid');
    await api('POST', `${A}/${ctx.fa4}/restore`, fm, undefined, [204]);
    eq((await api('GET', `${A}/${ctx.fa4}`, fm)).asset.status, 'Active', 'restored');
  });

  await s.proof(11, 'R5: reversing FA2\'s purchase → 409 Asset.PurchaseLinked; DELETE FA2 (has depreciation) → 409 Asset.HasDepreciation; an asset with no depreciation → DELETE 204, then its purchase reverses', async () => {
    await expectError('POST', `/api/finance/transactions/${ctx.p2}/reverse`, fm, { reason: 'KPROOF' }, 409, 'Asset.PurchaseLinked');
    await expectError('DELETE', `${A}/${ctx.fa2}`, acc, undefined, 409, 'Asset.HasDepreciation');
    const p = await purchase(7000, day);
    const fa = await create({ source: 'Purchase', name: 'خطأ إدخال', purchase: p });
    await api('DELETE', `${A}/${fa}`, acc, undefined, [204]);
    eq(sql1(`select "IsActive" from fin."FixedAssets" where "Id"='${fa}'`), 'f', 'soft removed (BR-007)');
    const rev = await reverse(fm, p);
    log(`fin13 11: removed ${fa}; its purchase's reversal ${rev} created`);
    ok(rev, 'the purchase can be reversed once the asset is removed');
  });

  await s.proof(12, 'Edit: a core change on an asset with depreciation → 409 Asset.HasDepreciation; a location/custodian change is allowed and shows in the history', async () => {
    const base = { nameAr: `KPROOF-أجهزة حاسب ${f.tag}`, categoryId: ctx.category, fundId: ctx.fund, acquiredOn: '2025-10-15', cost: 18000, openingDepreciation: 0, lifeYears: 3 };
    await expectError('PUT', `${A}/${ctx.fa1}`, acc, { ...base, cost: 19000, location: null, custodianEmployeeId: null, notes: null }, 409, 'Asset.HasDepreciation');
    await api('PUT', `${A}/${ctx.fa1}`, acc, { ...base, location: 'KPROOF مكتب المدير', custodianEmployeeId: fin.users.accountant.id, notes: null }, [204]);
    const h = await api('GET', `${A}/${ctx.fa1}/history`, fm);
    const last = h[h.length - 1];
    log(`fin13 12: history ${h.length} rows; last ${last.action} [${last.changedColumns}] by ${last.employeeNameAr}`);
    ok(last.action === 'Update' && last.changedColumns.includes('Location') && last.changedColumns.includes('CustodianEmployeeId'), 'custody and location change recorded');
  });

  await s.proof(13, 'Register: this fund\'s assets with accumulated and book value, totals over the filter; CSV export; the accountant cannot run depreciation (403)', async () => {
    const reg = await api('GET', `${A}?fundId=${ctx.fund}`, fm);
    const rows = reg.items.map((a) => `${a.number} ${a.status} cost ${a.cost} acc ${a.accumulated} book ${a.bookValue}`);
    log(`fin13 13: ${rows.join(' ; ')} | totals ${reg.totalCost} / ${reg.totalAccumulated} / ${reg.totalBookValue}`);
    eq(reg.totalBookValue, reg.totalCost - reg.totalAccumulated, 'book = cost − accumulated');
    const sum = reg.items.reduce((t, a) => t + a.accumulated, 0);
    eq(Math.round(sum * 100) / 100, reg.totalAccumulated, 'totals = Σ rows (no paging)');
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}${A}?fundId=${ctx.fund}&format=csv`, { headers: { authorization: `Bearer ${fm}` } });
    const csv = await res.text();
    log(`fin13 13: CSV ${res.status}, first line «${csv.split(/\r?\n/)[0].slice(0, 60)}…»`);
    eq(res.status, 200, 'CSV');
    ok(csv.includes('تبرع عيني') && csv.includes('رصيد افتتاحي') && csv.includes('مستبعد'), 'Arabic enum labels');
    await expectError('POST', `${A}/depreciation`, acc, { year: 2026, month: 8 }, 403, '');
  });

  await s.proof(14, 'No asset action writes MoneyLedger; balance and loan checks 0 rows', async () => {
    // The only money documents of this runner: the account opening and the 6 purchases/sales/reversal it approved.
    const mine = Number(sql1(`select count(*) from fin."MoneyLedger" where "AccountId" = '${ctx.cash}'`));
    const total = ledgerCount();
    log(`fin13 14: MoneyLedger ${ctx.ledgerBefore} → ${total}; this runner's account rows ${mine}`);
    ok(total - ctx.ledgerBefore <= mine, 'every new ledger row is a money document of this runner');
    eq(sql1(`select count(*) from fin."MoneyLedger" l join fin."FixedAssets" a on a."Id" = l."TransactionId"`), '0', 'no ledger row points at an asset');
    assertLoanConsistent('fin13 14');
  });

  return s.results;
}
