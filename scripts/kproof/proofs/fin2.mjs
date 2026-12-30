// FINANCE F2 (docs/FINANCE-EXEC-PLAN.md §6): funds, accounts, categories, fund scope, settings. Every proof tries what the
// rule forbids, as a non-admin user where a role exists for it (financemanager: Accounts/Funds/Categories.Manage;
// accountant: no Manage; kitchenaccountant: Accountant minus AllFunds, Kitchen fund only; cook: no Finance permission).
// Money proofs end with fin_balance_check.sql. Accounts are KPROOF rows named after the run's fixture tag; nothing is deleted.
import { api, dayOffset, eq, log, ok, sql, sql1, suite, today } from './lib.mjs';
import { assertBalanced, createAccount, expectError, expense, financeFixture, FUND, submit } from './finlib.mjs';

export default async function fin2(f) {
  const s = suite('fin2');
  const { admin, cook } = f.tokens;
  const fin = await financeFixture(f, { scoped: true });
  const fm = fin.tokens.financemanager;
  const acc = fin.tokens.accountant;
  const kacc = fin.tokens.kitchenaccountant;
  const GEN = FUND.general();
  const KIT = FUND.kitchen();
  const tag = f.tag;

  let generalCash;
  let kitchenCash;

  await s.proof(1, 'Opening balance through the engine: one Opening ledger row, Balance equal, balance check 0 rows', async () => {
    generalCash = await createAccount(fm, { nameAr: `KPROOF-خزينة عامة ${tag}`, fundId: GEN, opening: 1500.75 });
    kitchenCash = await createAccount(fm, { nameAr: `KPROOF-خزينة المطبخ ${tag}`, fundId: KIT, opening: 800 });
    const detail = await api('GET', `/api/finance/accounts/${generalCash}`, fm);
    eq(detail.balance, 1500.75, 'balance');
    ok(/^FAC_\d{6}$/.test(detail.number), `number ${detail.number}`);
    eq(detail.hasMovements, false, 'no movements yet');
    const rows = sql(`select "EntryType" || ' ' || "Amount" || ' ' || ("TransactionId" is null) from fin."MoneyLedger" where "AccountId" = '${generalCash}'`);
    eq(rows, '1 1500.75 true', 'one Opening row, no document');
    log(`fin2 1: ${detail.number} balance ${detail.balance}; ledger: ${rows}`);
    assertBalanced('fin2 1');
  });

  await s.proof(2, 'Fund scope: the kitchen-only accountant sees every account with its full balance, the other funds\' money without their names, and no other fund', async () => {
    const seen = await api('GET', `/api/finance/accounts/${generalCash}`, kacc);
    eq(`${seen.balance} ${seen.fundNameAr} ${JSON.stringify(seen.funds)}`, '1500.75 صناديق أخرى [{"fundId":null,"nameAr":"صناديق أخرى","amount":1500.75}]', 'the whole balance, of others');
    const list = await api('GET', '/api/finance/accounts', kacc);
    ok(list.some((a) => a.id === generalCash), 'the list has it too');
    ok(!JSON.stringify(list).includes('صندوق الخير العام'), 'no other fund is named');
    ok(list.some((a) => a.id === kitchenCash), 'sees the Kitchen account');
    eq((await api('GET', `/api/finance/accounts?fundId=${GEN}`, kacc)).length, 0, 'General filter');
    const funds = await api('GET', '/api/finance/funds', kacc);
    eq(funds.map((x) => x.code).join(','), 'KIT', 'funds in scope');
    await expectError('GET', `/api/finance/funds/${GEN}`, kacc, undefined, 404, 'Finance.FundNotFound');
    const lookup = await api('GET', `/api/finance/lookups/accounts?search=${encodeURIComponent(f.tag)}`, kacc);
    ok(lookup.length > 0 && lookup.some((a) => a.id === generalCash), 'lookup: every active account');
    log(`fin2 2: kitchen accountant sees ${list.length} accounts, funds ${funds.map((x) => x.code)}`);
    // Control: the unscoped accountant (AllFunds) sees the General account.
    eq((await api('GET', `/api/finance/accounts/${generalCash}`, acc)).id, generalCash, 'AllFunds accountant sees it');
  });

  // association_docs#152 (choice 8): a fund stops at zero, whatever its accounts are; before, it stopped once they were all inactive.
  await s.proof(3, 'The general fund never stops (409 Finance.SystemFund); nor a fund that is not at zero, the kitchen\'s too; at zero it stops', async () => {
    await expectError('POST', `/api/finance/funds/${GEN}/status`, fm, { isActive: false }, 409, 'Finance.SystemFund');
    await expectError('POST', `/api/finance/funds/${KIT}/status`, fm, { isActive: false }, 409, 'Finance.FundNotEmpty');
    const zakat = (await api('POST', '/api/finance/funds', fm, { code: `Z${tag}`.slice(0, 20), nameAr: `KPROOF-زكاة ${tag}`, notes: null }, [201])).id;
    const zakatCash = await createAccount(fm, { nameAr: `KPROOF-خزينة الزكاة ${tag}`, fundId: zakat, opening: 40 });
    await expectError('POST', `/api/finance/funds/${zakat}/status`, fm, { isActive: false }, 409, 'Finance.FundNotEmpty');
    await submit(fm, await expense(fm, { accountId: zakatCash, amount: 40 }));
    await api('POST', `/api/finance/funds/${zakat}/status`, fm, { isActive: false }, [204]);
    await expectError('POST', '/api/finance/funds', fm, { code: `Z${tag}`.slice(0, 20), nameAr: 'KPROOF-مكرر', notes: null }, 409, 'Finance.FundCodeTaken');
  });

  await s.proof(4, "An account's fund cannot change once it has movements (409); an untouched one can", async () => {
    await expectError('PUT', `/api/finance/accounts/${generalCash}`, fm, accountBody(`KPROOF-خزينة عامة ${tag}`, KIT, 1500.75), 409, 'Finance.AccountFundLocked');
    const empty = await createAccount(fm, { nameAr: `KPROOF-حساب فارغ ${tag}`, fundId: GEN });
    await api('PUT', `/api/finance/accounts/${empty}`, fm, accountBody(`KPROOF-حساب فارغ ${tag}`, KIT, 0), [204]);
    eq((await api('GET', `/api/finance/accounts/${empty}`, fm)).fundId, KIT, 'moved to Kitchen');
  });

  await s.proof(5, 'Deactivating an account whose balance is not 0 → 409 Finance.AccountNotEmpty', async () => {
    await expectError('POST', `/api/finance/accounts/${generalCash}/status`, fm, { isActive: false }, 409, 'Finance.AccountNotEmpty');
    eq(sql1(`select "IsActive" from fin."FinancialAccounts" where "Id" = '${generalCash}'`), 't', 'still active');
  });

  await s.proof(6, 'Opening balance change while only Opening rows exist → a delta Opening row; a date change → 409', async () => {
    await api('PUT', `/api/finance/accounts/${generalCash}`, fm, accountBody(`KPROOF-خزينة عامة ${tag}`, GEN, 1200), [204]);
    const rows = sql(`select "Amount" from fin."MoneyLedger" where "AccountId" = '${generalCash}' order by "PostedAtUtc", "Id"`);
    eq(rows, '1500.75\n-300.75', 'Opening rows');
    eq((await api('GET', `/api/finance/accounts/${generalCash}`, fm)).balance, 1200, 'balance');
    await expectError('PUT', `/api/finance/accounts/${generalCash}`, fm, { ...accountBody(`KPROOF-خزينة عامة ${tag}`, GEN, 1200), openingDate: dayOffset(-3) }, 409, 'Finance.OpeningBalanceLocked');
    await expectError('POST', '/api/finance/accounts', fm, { ...accountBody(`KPROOF-مستقبلي ${tag}`, GEN, 10), type: 'Cash', openingDate: dayOffset(2) }, 400, 'Finance.FutureDate');
    assertBalanced('fin2 6');
  });

  await s.proof(7, 'Route permissions: the Cook gets 403 on every Finance read; the Accountant 403 on account/fund/category management', async () => {
    await expectError('GET', '/api/finance/accounts', cook, undefined, 403);
    await expectError('GET', '/api/finance/funds', cook, undefined, 403);
    await expectError('GET', '/api/finance/lookups/accounts', cook, undefined, 403);
    await expectError('POST', '/api/finance/accounts', acc, { ...accountBody('KPROOF-x', GEN, 0), type: 'Cash' }, 403);
    await expectError('POST', '/api/finance/funds', acc, { code: 'X', nameAr: 'x', notes: null }, 403);
    await expectError('POST', '/api/finance/categories', acc, { code: 'X', nameAr: 'x', direction: 'Income', appliesTo: 'AnyFund', parentId: null }, 403);
    await expectError('PUT', `/api/finance/funds/${KIT}/access`, acc, { employeeIds: [] }, 403);
  });

  await s.proof(8, 'Categories: a system category cannot be deactivated or moved; codes unique; one level of nesting; unknown filters 400', async () => {
    const sponsor = sql1(`select "Id" from fin."TransactionCategories" where "Code" = 'SPONSOR'`);
    await expectError('POST', `/api/finance/categories/${sponsor}/status`, fm, { isActive: false }, 409, 'Finance.SystemCategory');
    await expectError('PUT', `/api/finance/categories/${sponsor}`, fm, { nameAr: 'كفالات', appliesTo: 'General', parentId: null }, 409, 'Finance.SystemCategory');
    const parent = (await api('POST', '/api/finance/categories', fm, { code: `P${tag}`, nameAr: `KPROOF-رئيسي ${tag}`, direction: 'Expense', appliesTo: 'AnyFund', parentId: null }, [201])).id;
    const child = (await api('POST', '/api/finance/categories', fm, { code: `C${tag}`, nameAr: `KPROOF-فرعي ${tag}`, direction: 'Expense', appliesTo: 'AnyFund', parentId: parent }, [201])).id;
    await expectError('POST', '/api/finance/categories', fm, { code: `G${tag}`, nameAr: `KPROOF-حفيد ${tag}`, direction: 'Expense', appliesTo: 'AnyFund', parentId: child }, 409, 'Finance.CategoryParentInvalid');
    await expectError('POST', '/api/finance/categories', fm, { code: `X${tag}`, nameAr: `KPROOF-عكس ${tag}`, direction: 'Income', appliesTo: 'AnyFund', parentId: parent }, 409, 'Finance.CategoryParentInvalid');
    await expectError('POST', '/api/finance/categories', fm, { code: `P${tag}`, nameAr: `KPROOF-مكرر ${tag}`, direction: 'Expense', appliesTo: 'AnyFund', parentId: null }, 409, 'Finance.CategoryCodeTaken');
    await expectError('GET', '/api/finance/categories?direction=Sideways', fm, undefined, 400, 'Finance.CategoryDirectionInvalid');
    // Ticket 137: the purchase categories fit any fund, so the Kitchen-only one is a category the user made for that fund.
    const kitchenOnly = `K${tag}`;
    await api('POST', '/api/finance/categories', fm, { code: kitchenOnly, nameAr: `KPROOF-للمطبخ ${tag}`, direction: 'Expense', appliesTo: 'Kitchen', parentId: null }, [201]);
    const offered = async (fundId) => (await api('GET', `/api/finance/lookups/categories?direction=Expense&fundId=${fundId}`, fm)).map((c) => c.code);
    const onGeneral = await offered(GEN);
    ok(!onGeneral.includes(kitchenOnly), 'a Kitchen-only category is not offered on the General fund');
    ok((await offered(KIT)).includes(kitchenOnly), 'it is offered on the Kitchen fund');
    ok(onGeneral.includes('STORE-PURCH') && onGeneral.includes('KITCHEN-PURCH'), 'both purchase categories are offered');
  });

  await s.proof(9, 'Settings: Finance.Settings.Manage (the accountant 403); invalid values 400; a valid change round-trips', async () => {
    await expectError('GET', '/api/finance/settings', acc, undefined, 403);
    await expectError('PUT', '/api/finance/settings/Finance.SponsorshipGraceDays', admin, { value: '-1' }, 400, 'Finance.SettingInvalid');
    await expectError('PUT', '/api/finance/settings/Finance.SponsorshipOverpaymentPolicy', admin, { value: 'Reject' }, 404, 'Finance.SettingNotFound'); // BS-A5: removed
    await expectError('PUT', '/api/finance/settings/Finance.AttachmentAllowedExtensions', admin, { value: '.exe' }, 400, 'Finance.SettingInvalid');
    await expectError('PUT', '/api/finance/settings/Finance.Nope', admin, { value: '1' }, 404, 'Finance.SettingNotFound');
    await api('PUT', '/api/finance/settings/Finance.CashDenominations', admin, { value: '0.25, 200,100,50,20,10,5,1,0.5' }, [204]);
    eq(sql1(`select "Value" from fin."Settings" where "Key" = 'Finance.CashDenominations'`), '200,100,50,20,10,5,1,0.5,0.25', 'normalized, largest first');
    const all = await api('GET', '/api/finance/settings', admin);
    eq(all.length, 10, 'settings (rev. 2: +4 loan, asset and entry keys; BS-A5: −1 overpayment policy; +1 days without a check of an account)');
  });

  await s.proof(10, 'Fund access: the Kitchen fund lists the kitchen accountant; an unknown employee → 404', async () => {
    const access = await api('GET', `/api/finance/funds/${KIT}/access`, admin);
    ok(access.some((a) => a.employeeId === fin.users.kitchenaccountant.id && a.employeeNumber), 'kitchen accountant listed with a name');
    await expectError('PUT', `/api/finance/funds/${GEN}/access`, fm, { employeeIds: ['00000000-0000-0000-0000-000000000001'] }, 404, 'Finance.EmployeeNotFound');
    await expectError('GET', `/api/finance/funds/${GEN}/access`, kacc, undefined, 403);
    log(`fin2 10: Kitchen fund access ${access.map((a) => a.employeeNumber).join(', ')}`);
  });

  return s.results;
}

function accountBody(nameAr, fundId, openingBalance) {
  return { nameAr, fundId, bankName: null, bankBranch: null, accountNumber: null, iban: null, custodianEmployeeId: null, openingBalance, openingDate: today(), notes: 'KPROOF' };
}
