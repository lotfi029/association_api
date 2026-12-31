// EXP-B (association_docs#332): the records of «الأسر والكفالات» chosen in a list, in one file: POST /api/families/export,
// /api/needs/export and /api/spn/{sponsorships,orders,payments,needs}/export { ids, format }. Needs pdftotext (poppler-utils).
//
//   0  setup: two families with needs (money, medical, cancelled), a running sponsorship and a draft one, payments, orders, sponsored needs
//   1  needs: each from a new page, in the order asked; a draft is stamped «مسودة», a cancelled one «ملغى»; a row each in the sheet
//   2  a need as its reader reads it: no amount without Finance.Transactions.View, a medical one is 404 without Members.Health, and
//      finance staff open money needs only
//   3  a sponsorship: its sponsors with what each paid, and its needs; a draft is stamped; a row each in the sheet
//   4  orders, payments and sponsored needs: the lines, the money's state in Finance, the stamps; a row each
//   5  families: the whole file of each from a new page, an export number and an audit row each; the medical section only with Members.Health
//   6  who may not: 403 without the page's permission or, for a sheet, the module's Export; 404 for no such record; 400 for a bad request
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, fail, familyBody, familyHead, ok, sql, sql1, suite, today, userToken, waitFor } from './lib.mjs';
import { createAccount, financeFixture, FUND, grantPermission, postSpnPayment } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { exportReader } from './exportlib.mjs';

const NOWHERE = '0193a000-0000-7000-8000-0000000fffff';
const MEDICAL = '0f1c0205-0000-7000-8000-000001000000';
const APPLIANCES = '0f1c0205-0000-7000-8000-000003000000';

export default async function exb1(f) {
  const s = suite('exb1');
  const { admin, im, sk } = f.tokens;
  const { tag } = f;
  const fin = await financeFixture(f);
  const { financemanager: fm, accountant: acc } = fin.tokens;
  const { ask, refused, pages, has, hasNot, count, sheet, rowOf } = exportReader('/api', tag, admin);
  const says = (rows, number, ...words) => words.forEach((w) => ok(rowOf(rows, number).includes(w), `«${w}» in ${rowOf(rows, number)}`));
  const inOrder = (rows, ...numbers) => {
    const at = numbers.map((n) => rows.indexOf(rowOf(rows, n)));
    ok(at.every((x, i) => i === 0 || at[i - 1] < x), `the order: ${at}`);
  };
  const d = {};
  let officer;

  await s.proof(0, 'Setup: families with needs, a sponsorship with its money, orders and payments', async () => {
    const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
    const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`);
    const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
    const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
    const leaf = (root) => sql1(`select c."Id" from ben."NeedCategories" c join ben."NeedCategories" p on p."Id" = c."ParentId"
      where c."IsSelectable" and c."IsActive" and (p."Id" = '${root}' or p."ParentId" = '${root}') order by c."Id" limit 1`);
    const expense = sql1(`select "Id" from fin."TransactionCategories" where "IsActive" and "Direction" = 2 and "Kind" = 0 and "Code" not like 'SPONSOR%' order by "Code" limit 1`);
    const cash = await createAccount(fm, { nameAr: `KPROOF-خزينة كفالات ${tag}`, fundId: FUND.general(), opening: 0 });

    const family = async (word) => {
      const name = `KPROOF-${word} ${tag}`;
      const { id } = await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201]);
      const read = await api('GET', `/api/families/${id}`, admin);
      return { id, name, number: read.familyNumber, head: read.head.beneficiaryId };
    };
    d.family = await family('أسرة أولى');
    d.second = await family('أسرة ثانية');
    const need = async (fam, o) => {
      const { id, number } = await api('POST', `/api/families/${fam}/needs`, admin, {
        beneficiaryId: null, itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null, receiverPhone: null, periodType: null,
        amount: null, accountId: cash, expenseCategoryId: expense, priority: 'Urgent', neededBy: null, notes: null, kind: 'Finance', ...o }, [201]);
      return { id, number };
    };
    d.money = await need(d.family.id, { categoryId: leaf(APPLIANCES), amount: 1234.5, description: `KPROOF-وصف ${tag}` });
    d.gone = await need(d.family.id, { categoryId: leaf(APPLIANCES), amount: 77 });
    await api('POST', `/api/needs/${d.gone.id}/cancel`, admin, { reason: `KPROOF-سبب ${tag}` }, [200, 204]);
    d.medical = await need(d.family.id, { categoryId: leaf(MEDICAL), beneficiaryId: d.family.head, amount: 888, description: `KPROOF-دواء ${tag}` });
    const item = sql1('select "Id" from inv."Items" where "IsActive" order by "CreatedAtUtc" limit 1') || fail('no item');
    d.goods = await need(d.second.id, { categoryId: leaf(APPLIANCES), kind: 'Inventory', itemId: item, quantity: 2, accountId: null, expenseCategoryId: null });

    const supplierId = (await api('POST', '/api/suppliers', admin, {
      nameAr: `KPROOF-كافل ${tag}`, supplierType: 'DonorIndividual', phone: `0104${String(Math.floor(Math.random() * 9e6) + 1e6)}`,
      email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF exb1' }, [201])).id;
    const sponsorship = async (word) => {
      const { id } = await api('POST', '/api/spn/sponsorships', admin, {
        type: 'Direct', sponsorship: { nameAr: `KPROOF-${word} ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: `KPROOF-ملاحظة ${tag}` },
        sponsor: { supplierId, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null } }, [201]);
      const detail = await api('GET', `/api/spn/sponsorships/${id}`, admin);
      return { id, name: `KPROOF-${word} ${tag}`, number: detail.sponsorship.number, fund: detail.sponsorship.fundId, member: detail.members[0].id };
    };
    d.sp = await sponsorship('كفالة');
    d.draft = await sponsorship('برنامج');
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${d.sp.fund}' and "IsActive"`), 'the program’s pocket');
    const sponsored = async (word) => {
      const { id } = await api('POST', `/api/spn/families/${d.family.id}/needs`, admin, {
        need: { beneficiaryId: null, titleAr: `KPROOF-${word} ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly, dueDate: start, endDate: null,
          itemId: null, warehouseId: null, priceSource: 'Manual', notes: null }, cost: { quantity: null, unitPrice: null, amount: 300 }, cashAlternative: null }, [201]);
      return { id, title: `KPROOF-${word} ${tag}`, number: (await api('GET', `/api/spn/needs/${id}`, admin)).need.number };
    };
    d.sponsored = await sponsored('مصروف');
    d.draftNeed = await sponsored('تعليم');
    await api('POST', `/api/spn/needs/${d.sponsored.id}/submit`, admin, undefined, [200]);
    await api('POST', `/api/spn/sponsorships/${d.sp.id}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${d.sp.id}/assignments`, admin, { needId: d.sponsored.id, memberId: null, fromDate: start }, [201]);

    const pay = async (amount) => {
      const { id } = await api('POST', `/api/spn/sponsorships/${d.sp.id}/payments`, admin, { memberId: d.sp.member, amount, paidOn: today(), reference: `REF${tag}`, notes: null }, [201]);
      return { id, number: sql1(`select "Number" from spn."Payments" where "Id"='${id}'`) };
    };
    d.paid = await pay(450);
    await api('POST', `/api/spn/payments/${d.paid.id}/confirm`, admin, undefined, [204]);
    await postSpnPayment(fm, d.paid.id, cash);
    d.waiting = await pay(41);
    d.noPay = await pay(42);
    await api('POST', `/api/spn/payments/${d.noPay.id}/cancel`, admin, { reason: 'KPROOF' }, [204]);
    const { rows } = await api('GET', `/api/spn/due?sponsorshipId=${d.sp.id}`, admin);
    const order = async (row) => {
      const { id } = await api('POST', '/api/spn/orders', admin, { sponsorshipId: d.sp.id, kind: 'Cash', rows: [{ assignmentId: row.assignmentId, day: row.day }], notes: null }, [201]);
      return { id, number: (await api('GET', `/api/spn/orders/${id}`, admin)).order.number };
    };
    d.order = await order(rows[0]);
    d.noOrder = await order(rows[1]);
    await api('POST', `/api/spn/orders/${d.noOrder.id}/cancel`, admin, { reason: `KPROOF-سبب ${tag}` }, [204]);
    await api('POST', `/api/spn/orders/${d.order.id}/execute`, admin, undefined, [204]);
    officer = (await newUser(admin, 'exbkeeper', ['Storekeeper'])).token;
  });

  await s.proof(1, 'Needs: each from a new page in the order asked; the stamps; a row each in the sheet', async () => {
    const [gone, money, goods] = await pages('needs', [d.gone.id, d.money.id, d.goods.id]);
    has(money, 'احتياج', d.money.number, d.family.name, d.family.number, '1,234.50', `KPROOF-وصف ${tag}`, 'عاجل', `KPROOF-خزينة كفالات ${tag}`, 'رواد للأعمال الخيرية', 'صفحة 1 من 1');
    eq(count(money, 'مسودة'), 2, 'a draft: its status and the stamp');
    has(gone, d.gone.number, 'ملغى', `KPROOF-سبب ${tag}`);
    hasNot(gone, 'مسودة');
    has(goods, d.goods.number, d.second.name);
    const rows = await sheet('needs', [d.goods.id, d.money.id, d.gone.id]);
    inOrder(rows, d.goods.number, d.money.number, d.gone.number);
    says(rows, d.money.number, d.family.name, d.family.number, '1234.5', 'مالي', 'مسودة', 'عاجل');
    says(rows, d.goods.number, d.second.name, '2');
    says(rows, d.gone.number, 'ملغى');
  });

  await s.proof(2, 'A need as its reader reads it: the amount, the medical one, money needs only', async () => {
    const [seen] = await pages('needs', [d.money.id], im);
    has(seen, d.money.number);
    hasNot(seen, '1,234', `KPROOF-خزينة كفالات`);
    has((await pages('needs', [d.medical.id]))[0], d.medical.number, `KPROOF-دواء ${tag}`);
    await refused('a medical need without Members.Health', 404, null, 'needs', [d.money.id, d.medical.id], 'pdf', sk);
    has((await pages('needs', [d.money.id], acc))[0], '1,234.50');
    await refused('finance staff and a stock need', 404, null, 'needs', [d.goods.id], 'pdf', acc);
  });

  await s.proof(3, 'A sponsorship: its sponsors with what each paid, and its needs; the stamp; a row each', async () => {
    const list = await pages('spn/sponsorships', [d.sp.id, d.draft.id]);
    const [sp, draft] = [list[0], list.at(-1)];
    has(sp, 'كفالة', d.sp.number, d.sp.name, `KPROOF-كافل ${tag}`, '900', '450', d.sponsored.number, d.sponsored.title, d.family.name, d.paid.number, `KPROOF-ملاحظة ${tag}`);
    hasNot(sp, 'مسودة');
    has(draft, d.draft.number, d.draft.name);
    eq(count(draft, 'مسودة'), 2, 'a draft: its status and the stamp');
    const rows = await sheet('spn/sponsorships', [d.draft.id, d.sp.id]);
    inOrder(rows, d.draft.number, d.sp.number);
    says(rows, d.sp.number, d.sp.name, 'نشطة', 'مباشرة', '900', '450');
  });

  await s.proof(4, 'Orders, payments and sponsored needs: the lines, the state in Finance, the stamps; a row each', async () => {
    const [order, noOrder] = await pages('spn/orders', [d.order.id, d.noOrder.id]);
    has(order, 'أمر صرف', d.order.number, d.sp.number, d.sponsored.number, d.family.number, '300', 'منفذ', 'يؤكد'); // the text of a PDF drops the marks over a letter
    hasNot(order, 'ملغى');
    has(noOrder, d.noOrder.number, `KPROOF-سبب ${tag}`);
    eq(count(noOrder, 'ملغى'), 2, 'a cancelled order: its status and the stamp');
    const orders = await sheet('spn/orders', [d.noOrder.id, d.order.id]);
    inOrder(orders, d.noOrder.number, d.order.number);
    says(orders, d.order.number, '300', 'منفّذ', d.sp.number, 'نقدي', 'بانتظار الترحيل');

    const [paid, waiting, noPay] = await pages('spn/payments', [d.paid.id, d.waiting.id, d.noPay.id]);
    has(paid, 'دفعة كفالة', d.paid.number, `KPROOF-كافل ${tag}`, d.sp.number, '450', `REF${tag}`, 'معتمد');
    has(waiting, d.waiting.number, 'معلق');
    eq(count(noPay, 'ملغى'), 2, 'a cancelled payment: its status and the stamp');
    const payments = await sheet('spn/payments', [d.waiting.id, d.paid.id]);
    inOrder(payments, d.waiting.number, d.paid.number);
    says(payments, d.paid.number, '450', `REF${tag}`, 'معتمد', 'مُرحّل', `KPROOF-كافل ${tag}`);

    const [need, draft] = await pages('spn/needs', [d.sponsored.id, d.draftNeed.id]);
    has(need, 'احتياج مكفول', d.sponsored.number, d.sponsored.title, d.family.name, 'متكرر', '300', d.sp.number);
    hasNot(need, 'مسودة');
    eq(count(draft, 'مسودة'), 2, 'a draft need: its status and the stamp');
    const needs = await sheet('spn/needs', [d.draftNeed.id, d.sponsored.id]);
    inOrder(needs, d.draftNeed.number, d.sponsored.number);
    says(needs, d.sponsored.number, d.sponsored.title, '300', d.sp.number, d.family.number);
  });

  await s.proof(5, 'Families: the whole file of each from a new page, a number and an audit row each; the medical section', async () => {
    const exports = () => sql(`select "ExportNumber" || '|' || "Template" || '|' || "Format" || '|' || "IncludeHealth" from ben."FamilyExports"
      where "FamilyId" in ('${d.family.id}', '${d.second.id}') order by "ExportNumber"`).split('\n').filter(Boolean);
    const p = await pages('families', [d.second.id, d.family.id]);
    const first = p.findIndex((page) => page.includes(d.family.number.replace(/\s/g, '')));
    ok(first > 0 && p.slice(0, first).every((page) => page.includes(d.second.number)), 'the second family first, then the first from a new page');
    const whole = p.slice(first).join('');
    has(whole, 'ملف المستفيد', d.family.name, d.money.number, 'الاحتياجات الطبية', d.medical.number, 'سجل المستفيد');
    const rows = exports();
    eq(rows.length, 2, 'an audit row each');
    rows.forEach((r) => ok(/^EXP-\d{4}-\d{6}\|dossier\|pdf\|true$/.test(r), r));
    [d.second, d.family].forEach((_, i) => has(p.join(''), rows[i].split('|')[0]));

    const cells = await sheet('families', [d.second.id, d.family.id]);
    inOrder(cells, d.second.number, d.family.number);
    says(cells, d.family.number, d.family.name, 'نشط');
    eq(exports().length, 4, 'the sheet is audited too');

    const keeper = await newUser(admin, 'exbexport', ['Storekeeper']);
    await grantPermission(admin, keeper, 'Inventory.Beneficiaries.Export');
    const kept = (await pages('families', [d.family.id], await userToken(admin, keeper))).join('');
    has(kept, d.family.name, d.money.number);
    hasNot(kept, 'الاحتياجات الطبية', d.medical.number, 'KPROOF-دواء', '1,234');
  });

  await s.proof(6, 'Who may not: no page, no Export for a sheet, no such record, a bad request', async () => {
    await refused('a storekeeper has no sponsorships', 403, null, 'spn/orders', [d.order.id], 'pdf', officer);
    await refused('nor the files of the families', 403, null, 'families', [d.family.id], 'pdf', officer);
    await refused('a sheet of needs without Export', 403, 'Report.ExportNotPermitted', 'needs', [d.money.id], 'xlsx', officer);
    for (const list of ['families', 'needs', 'spn/sponsorships', 'spn/orders', 'spn/payments', 'spn/needs']) {
      await refused(`${list}: no such record`, 404, null, list, [NOWHERE], 'pdf');
      await refused(`${list}: no ids`, 400, null, list, [], 'pdf');
      await refused(`${list}: a CSV`, 400, null, list, [NOWHERE], 'csv');
      eq((await fetch(`${API_URL}/api/${list}/export`, { method: 'POST' })).status, 401, `${list}: no token`);
    }
    eq((await ask('families', [d.family.id, NOWHERE], 'pdf')).status, 404, 'one of them is not there');
  });

  return s.results;
}
