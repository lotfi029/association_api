// EXP-K (association_docs#333): the records of the kitchen chosen in a list, in one file: POST /api/kitchen/{production-lines,
// material-requests,transfers,material-out,meal-batches,meal-distributions,meal-waste}/export { ids, format }, and the kitchen's purchase
// orders, which are the inventory's (POST /api/inventory/purchase-orders/export). Needs pdftotext (poppler-utils).
//
//   0  setup: a line cooked from materials that came short of what was sent, a draft line, a cancelled one, and what they leave behind
//   1  lines: each from a new page, in the order asked; the materials, the supply, the production and the cost; the stamps; a row each
//   2  requests and transfers: the material, what was sent, what came and why it is short; a transfer of two requests is one paper
//   3  «الصادر»: a return and a write-off in one file; a draft is stamped «مسودة», a cancelled one «ملغى»
//   4  batches, hand-outs and waste: the figures, the family by name, the reasons; a row each
//   5  as its reader reads it: no cost without Kitchen.Costing.View, no write-off without its permission, no name the screen hides
//   6  who may not: 403 without the list's permission or, for a sheet, Kitchen.Reports.Export; 404 for no such record; 400 for a bad request
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, familyBody, familyHead, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { employeeNames, newUser } from './rvlib.mjs';
import { exportReader } from './exportlib.mjs';

const NOWHERE = '0193a000-0000-7000-8000-0000000fffff';
const K = '/api/kitchen';
const LISTS = ['production-lines', 'material-requests', 'transfers', 'material-out', 'meal-batches', 'meal-distributions', 'meal-waste'];

employeeNames({ exkreader: 'قارئ المطبخ', exkwaste: 'قارئ الهدر وحده', exkreturns: 'قارئ المرتجعات وحدها' });

export default async function exk1(f) {
  const s = suite('exk1');
  const { admin } = f.tokens;
  const { tag } = f;
  const { refused, pages, has, hasNot, count, sheet, rowOf } = exportReader(K, tag, admin);
  const orders = exportReader('/api/inventory', tag, admin);
  const says = (rows, number, ...words) => words.forEach((w) => ok(rowOf(rows, number).includes(w), `«${w}» in ${rowOf(rows, number)}`));
  const inOrder = (rows, ...numbers) => {
    const at = numbers.map((n) => rows.indexOf(rowOf(rows, n)));
    ok(at.every((x, i) => i === 0 || at[i - 1] < x), `the order: ${at}`);
  };
  const d = {};
  let reader, wasteOnly, returnsOnly;

  await s.proof(0, 'Setup: a line cooked from materials that came short, a draft line and a cancelled one, and what they leave behind', async () => {
    d.rice = await f.product('EXK-RICE');
    await f.receipt(f.ids.main, [[d.rice, 1000, 7.5]]);
    d.riceName = 'EXK-RICE'; // the part of its name that no other row has: the rest moves around it in the text of a PDF
    const store = (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن التصدير ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF exk1',
    })).id;
    await api('POST', `${K}/warehouses`, admin, { warehouseId: store, makeDefault: false });
    await api('PUT', `/api/inventory/warehouses/${store}/require-receiving`, admin, { requireReceiving: true }, [204]);
    const meal = (await api('POST', `${K}/meals`, admin, {
      nameAr: `KPROOF-وجبة ${tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 5, shelfLifeUnit: 'Days', description: 'KPROOF exk1' })).id;
    const recipe = (await api('POST', `${K}/meals/${meal}/recipe-versions`, admin, { nameAr: 'وصفة', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `${K}/recipe-versions/${recipe}/ingredients`, admin, { itemId: d.rice, uomId: null, qty: 2, notes: null });
    await api('POST', `${K}/recipe-versions/${recipe}/activate`, admin, {});

    const line = async (word, servings) => {
      const nameAr = `KPROOF-${word} ${tag}`;
      const { id } = await api('POST', `${K}/production-lines`, admin, {
        mealId: meal, servings, plannedDate: dayOffset(0), recipeVersionId: null, sponsorSupplierId: f.ids.donor, warehouseId: store, nameAr, notes: `KPROOF-ملاحظة ${tag}` }, [201]);
      return { id, nameAr, number: (await api('GET', `${K}/production-lines/${id}`, admin)).line.number };
    };
    const activate = (l) => api('POST', `${K}/production-lines/${l.id}/activate`, admin, {});
    /** The line's material asked for in a purchase order, which leaves a material request. */
    const buy = async (l) => {
      const { purchaseOrderId } = await api('POST', `${K}/production-lines/purchase-order`, admin, { lineIds: [l.id], notes: 'KPROOF' }, [200, 201]);
      await waitFor(() => sql1(`select count(*) from inv."PurchaseOrderLines" where "PurchaseOrderId" = '${purchaseOrderId}'`) !== '0', 'the order of the line');
      const r = await waitFor(async () => (await api('GET', `${K}/material-requests?lineId=${l.id}`, admin))[0], 'the request of the line');
      l.request = { id: r.id, number: r.number };
      return api('GET', `/api/inventory/purchase-orders/${purchaseOrderId}`, admin);
    };
    /** A transfer from the main store for these requests, which the kitchen no longer makes by itself: older rows have it, so it is tied
     * to them in the database. */
    const transfer = async (...requests) => {
      const t = await f.entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: store }, [[d.rice, 40]], { submit: false });
      const number = sql1(`select "Number" from inv."StockDocuments" where "Id" = '${t.id}'`);
      sql(`update kit."MaterialRequests" set "TransferDocumentId" = '${t.id}', "TransferDocumentNumber" = '${number}' where "Id" in (${requests.map((r) => `'${r.id}'`).join()})`);
      sql(`update inv."StockDocuments" set "ExternalRefType" = 'KitchenMaterialRequest' where "Id" = '${t.id}'`);
      return { id: t.id, number };
    };

    d.draft = await line('بند جديد', 3);
    d.gone = await line('بند متوقف', 4);
    await activate(d.gone);
    await api('POST', `${K}/production-lines/${d.gone.id}/cancel`, admin, { reason: `KPROOF-سبب ${tag}` }, [200, 204]);
    [d.second, d.third] = [await line('بند ثان', 5), await line('بند ثالث', 6)];
    for (const l of [d.second, d.third]) {
      await activate(l);
      await buy(l);
    }

    // 20 servings of 2 at 7.5; 15 are cooked, and the 10 left of the material go back.
    d.line = await line('بند', 20);
    await activate(d.line);
    d.order = await buy(d.line);
    if (d.order.status === 'Draft') await api('PUT', `/api/inventory/purchase-orders/${d.order.id}/send`, admin, {}, [200, 204]);
    await api('POST', `${K}/purchase-orders/${d.order.id}/receive`, admin, {
      lines: d.order.lines.map((l) => ({ purchaseOrderLineId: l.id, qty: Number(l.quantity), rate: 7.5, updatePrice: false })), notes: 'KPROOF' });
    await waitFor(async () => (await api('GET', `${K}/production-lines/${d.line.id}`, admin)).line.status === 'Ready', 'the line is ready', 30000);
    await api('POST', `${K}/production-lines/${d.line.id}/other-costs`, admin, { nameAr: `KPROOF-غاز ${tag}`, unitAmount: 33, quantity: 2, note: null }, [201]);
    await api('POST', `${K}/production-lines/${d.line.id}/start`, admin, {});
    await api('POST', `${K}/production-lines/${d.line.id}/finish`, admin, { servings: 15, ingredients: null, notes: 'KPROOF' });
    const back = await api('POST', `${K}/returns`, admin, { lineId: d.line.id, targetWarehouseId: f.ids.main, reason: `KPROOF-سبب ${tag}`, lines: [{ itemId: d.rice, qty: 10 }] }, [201]);
    d.back = { id: back.id, number: back.number };

    d.sent = await transfer(d.line.request, d.second.request);
    d.waits = await transfer(d.third.request);
    await api('POST', `/api/inventory/stock-transfers/${d.sent.id}/dispatch`, admin, {});
    await api('POST', `${K}/transfers/${d.sent.id}/receive`, admin, {
      lines: (await api('GET', `${K}/transfers`, admin)).find((t) => t.documentId === d.sent.id).lines.map((l) => ({ documentLineId: l.documentLineId, receivedQty: 36 })),
      shortfallReason: `KPROOF-نقص ${tag}` });
    await f.receipt(store, [[d.rice, 50, 7.5]]);
    const writeOff = async (qty, reason) => {
      const { id } = await api('POST', `${K}/write-offs`, admin, { lineId: null, reason, notes: `KPROOF-ملاحظة ${tag}`, warehouseId: store, lines: [{ itemId: d.rice, qty }] }, [201]);
      return { id, number: (await api('GET', `${K}/write-offs/${id}`, admin)).number };
    };
    d.offDraft = await writeOff(5, 'Damaged');
    d.offGone = await writeOff(6, 'Spoiled');
    await api('POST', `${K}/write-offs/${d.offGone.id}/cancel`, admin, {}, [200, 204]);

    const batch = (await api('GET', `${K}/meal-batches?lineId=${d.line.id}`, admin))[0];
    d.batch = { id: batch.id, number: batch.number };
    const name = `KPROOF-أسرة ${tag}`;
    const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
    const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
    d.family = { name, id: (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id };
    const handOut = async (body, quantity) => {
      const { id } = await api('POST', `${K}/meal-distributions`, admin, {
        recipientNote: null, plannedDate: dayOffset(0), ...body, lines: [{ mealId: meal, familyId: null, overrideBatchId: null, quantity, ...body.line }] }, [201]);
      return { id, number: (await api('GET', `${K}/meal-distributions/${id}`, admin)).number };
    };
    d.toFamily = await handOut({ mode: 'Beneficiaries', line: { familyId: d.family.id } }, 6);
    await api('POST', `${K}/meal-distributions/${d.toFamily.id}/dispatch`, admin, {}, [204]);
    await api('POST', `${K}/meal-distributions/${d.toFamily.id}/deliver`, admin, {
      actualDate: dayOffset(0), receiverName: `KPROOF-مستلم ${tag}`, shortfallReason: `KPROOF-نقص ${tag}`,
      lines: (await api('GET', `${K}/meal-distributions/${d.toFamily.id}`, admin)).lines.map((l) => ({ lineId: l.id, delivered: 5 })) }, [204]);
    d.toAll = await handOut({ mode: 'Bulk', recipientNote: `KPROOF-مسجد ${tag}` }, 2);
    d.noHandOut = await handOut({ mode: 'Bulk', recipientNote: `KPROOF-مدرسة ${tag}` }, 1);
    await api('POST', `${K}/meal-distributions/${d.noHandOut.id}/cancel`, admin, { reason: `KPROOF-سبب ${tag}` }, [204]);
    d.waste = { id: (await api('POST', `${K}/meal-waste`, admin, { mealBatchId: d.batch.id, quantity: 2, reason: 'Spoiled', notes: `KPROOF-ملاحظة ${tag}` }, [201])).id };
    const waste = await api('GET', `${K}/meal-waste?mealBatchId=${d.batch.id}`, admin);
    d.waste.number = waste.find((w) => w.id === d.waste.id).number;
    const short = waste.find((w) => w.id !== d.waste.id);
    d.short = { id: short.id, number: short.number };

    const holder = async (label, ...permissions) => {
      const person = await newUser(admin, label);
      for (const permission of permissions) {
        await api('POST', `/api/employees/${person.id}/permissions/grant`, admin, { permission: `Kitchen.${permission}`, reason: 'KPROOF', expiresAt: null }, [204]);
      }
      return userToken(admin, person); // an exception ends their sessions
    };
    reader = await holder('exkreader', 'Production.View', 'MaterialRequests.View', 'Deliveries.View', 'MaterialReturns.View', 'MaterialWriteOffs.View', 'Stock.View',
      'MealDistributions.View', 'MealWaste.View');
    wasteOnly = await holder('exkwaste', 'MealWaste.View');
    returnsOnly = await holder('exkreturns', 'MaterialReturns.View', 'Reports.Export');
  });

  await s.proof(1, 'Lines: each from a new page in the order asked; materials, supply, production, cost; the stamps; a row each', async () => {
    const all = await pages('production-lines', [d.gone.id, d.line.id, d.draft.id]);
    const at = [d.gone, d.line, d.draft].map((l) => all.flatMap((page, i) => (page.includes(l.number) ? [i] : [])));
    eq(at.flat().join(), all.map((_, i) => i).join(), 'each page is of one line, in the order asked');
    const [gone, line, draft] = at.map((of) => of.map((i) => all[i]).join(''));
    has(line, 'بطاقة بند الإنتاج', d.line.number, d.line.nameAr, `KPROOF-وجبة ${tag}`, d.riceName, d.order.number, `KPROOF-غاز ${tag}`, '66', 'ج.م', 'رواد للأعمال الخيرية',
      'مكتمل الإنتاج', 'مدير المطبخ', `KPROOF-مخزن التصدير ${tag}`);
    hasNot(line, 'ملغى');
    eq(count(line, 'مسودة'), 1, 'only the payment of its cost is a draft: no stamp');
    has(gone, d.gone.number, `KPROOF-سبب ${tag}`);
    eq(count(gone, 'ملغى'), 2, 'a cancelled line: its status and the stamp');
    has(draft, d.draft.number);
    eq(count(draft, 'مسودة'), 2, 'a draft line: its status and the stamp');
    const rows = await sheet('production-lines', [d.draft.id, d.line.id, d.gone.id]);
    inOrder(rows, d.draft.number, d.line.number, d.gone.number);
    // 15 servings of 2 at 7.5, and 66 of gas: 291, 19.4 a meal.
    says(rows, d.line.number, d.line.nameAr, 'مكتمل الإنتاج', '20', '15', '291', '19.4');
    says(rows, d.draft.number, 'مسودة', '3');
  });

  await s.proof(2, 'Requests and transfers: what was asked, sent and received, and why it is short; a row each', async () => {
    const [request, second] = await pages('material-requests', [d.line.request.id, d.second.request.id]);
    has(request, 'طلب مواد', d.line.request.number, d.line.number, d.sent.number, d.order.number, d.riceName, '40');
    has(second, d.second.request.number, d.second.number, '10');
    const requests = await sheet('material-requests', [d.second.request.id, d.line.request.id]);
    inOrder(requests, d.second.request.number, d.line.request.number);
    says(requests, d.line.request.number, d.line.number, d.sent.number, d.order.number);

    const [came, waits] = await pages('transfers', [d.sent.id, d.waits.id]);
    has(came, 'تحويل إلى المطبخ', d.sent.number, d.line.request.number, d.second.request.number, d.line.number, d.second.number, d.riceName, '40', '36', '30', `KPROOF-نقص ${tag}`);
    eq(count(came, d.riceName), 1, 'one paper for the two requests, with its material once');
    has(waits, d.waits.number);
    eq(count(waits, 'مسودة'), 2, 'a transfer that was not sent: its status and the stamp');
    const transfers = await sheet('transfers', [d.waits.id, d.sent.id]);
    inOrder(transfers, d.waits.number, d.sent.number);
    says(transfers, d.sent.number, '30', `KPROOF-نقص ${tag}`);
  });

  await s.proof(3, '«الصادر»: a return and write-offs in one file; the stamps; a row each', async () => {
    const [draft, back, gone] = await pages('material-out', [d.offDraft.id, d.back.id, d.offGone.id]);
    has(back, 'مرتجع إلى المخزن', d.back.number, d.riceName, d.line.nameAr, '75', 'ج.م');
    hasNot(back, 'مسودة', 'ملغى');
    has(draft, 'إذن إتلاف مواد', d.offDraft.number, 'تالف', `KPROOF-ملاحظة ${tag}`);
    eq(count(draft, 'مسودة'), 2, 'a draft write-off: its status and the stamp');
    has(gone, d.offGone.number, 'فاسد');
    eq(count(gone, 'ملغى'), 2, 'a cancelled write-off: its status and the stamp');
    const rows = await sheet('material-out', [d.back.id, d.offDraft.id, d.offGone.id]);
    inOrder(rows, d.back.number, d.offDraft.number, d.offGone.number);
    says(rows, d.back.number, 'مرتجع', '75', d.line.nameAr);
    says(rows, d.offDraft.number, 'إتلاف', 'مسودة', 'تالف');
  });

  await s.proof(4, 'Batches, hand-outs and waste: the figures, the family, the reasons; the stamps; a row each', async () => {
    const [batch] = await pages('meal-batches', [d.batch.id]);
    has(batch, 'دفعة وجبات', d.batch.number, `KPROOF-وجبة ${tag}`, d.line.nameAr, '15', '19.40');
    says(await sheet('meal-batches', [d.batch.id]), d.batch.number, d.line.nameAr, '15', '19.4');

    const [family, all, none] = await pages('meal-distributions', [d.toFamily.id, d.toAll.id, d.noHandOut.id]);
    has(family, 'صرف وجبات', d.toFamily.number, d.family.name, d.batch.number, `KPROOF-مستلم ${tag}`, `KPROOF-نقص ${tag}`, 'تم التسليم');
    has(all, d.toAll.number, `KPROOF-مسجد ${tag}`);
    eq(count(all, 'مسودة'), 2, 'a draft hand-out: its status and the stamp');
    has(none, `KPROOF-سبب ${tag}`);
    eq(count(none, 'ملغى'), 2, 'a cancelled hand-out: its status and the stamp');
    const handOuts = await sheet('meal-distributions', [d.toAll.id, d.toFamily.id]);
    inOrder(handOuts, d.toAll.number, d.toFamily.number);
    says(handOuts, d.toFamily.number, d.family.name, '6', '5', 'مستفيدون');

    const [waste, short] = await pages('meal-waste', [d.waste.id, d.short.id]);
    has(waste, 'هدر وجبات', d.waste.number, d.batch.number, 'فاسد', 'يدوي', `KPROOF-ملاحظة ${tag}`, d.line.nameAr);
    has(short, d.short.number, 'نقص عند التسليم');
    const wastes = await sheet('meal-waste', [d.short.id, d.waste.id]);
    inOrder(wastes, d.short.number, d.waste.number);
    says(wastes, d.waste.number, '2', 'فاسد', 'يدوي', `KPROOF-وجبة ${tag}`);

    const [order] = await orders.pages('purchase-orders', [d.order.id]);
    has(order, d.order.number, d.riceName);
  });

  await s.proof(5, 'As its reader reads it: no cost, no write-off, no name that the screen hides', async () => {
    // Every amount says «ج.م». Its digits alone are not looked for: they may stand in a number, a time or the reader's name, which has the time in it.
    const line = (await pages('production-lines', [d.line.id], reader)).join('');
    has(line, d.line.number, d.riceName);
    hasNot(line, 'التكلفة', 'تكلفة الوجبة', 'KPROOF-غاز', 'ج.م');
    const [came] = await pages('transfers', [d.sent.id], reader);
    has(came, d.sent.number, '36');
    hasNot(came, 'السعر', 'قيمة الفاقد', 'ج.م');
    const [back] = await pages('material-out', [d.back.id], reader);
    has(back, d.back.number, d.riceName);
    hasNot(back, 'القيمة', 'ج.م');
    const [batch] = await pages('meal-batches', [d.batch.id], reader);
    has(batch, d.batch.number);
    hasNot(batch, 'تكلفة', 'ج.م');

    has((await pages('material-out', [d.back.id], returnsOnly))[0], d.back.number);
    await refused('a write-off without its permission', 404, 'MaterialOut.NotFound', 'material-out', [d.back.id, d.offDraft.id], 'pdf', returnsOnly);
    const sheetOfReturns = await sheet('material-out', [d.back.id], returnsOnly);
    says(sheetOfReturns, d.back.number, 'مرتجع');
    ok(!rowOf(sheetOfReturns, d.back.number).includes('75'), 'the sheet leaves the value empty');

    const [waste] = await pages('meal-waste', [d.waste.id], wasteOnly);
    has(waste, d.waste.number, d.batch.number);
    hasNot(waste, 'KPROOF-وجبة', 'KPROOF-بند');
  });

  await s.proof(6, 'Who may not: no list, no Export for a sheet, no such record, a bad request', async () => {
    const ids = { 'production-lines': d.line.id, 'material-requests': d.line.request.id, transfers: d.sent.id, 'material-out': d.back.id, 'meal-batches': d.batch.id,
      'meal-distributions': d.toFamily.id, 'meal-waste': d.waste.id };
    for (const list of LISTS) {
      await refused(`${list}: a sheet without Export`, 403, 'Report.ExportNotPermitted', list, [ids[list]], 'xlsx', reader);
      if (list !== 'meal-waste') await refused(`${list}: without its page`, 403, null, list, [ids[list]], 'pdf', wasteOnly);
      await refused(`${list}: one of them is not there`, 404, null, list, [ids[list], NOWHERE], 'pdf');
      await refused(`${list}: no ids`, 400, null, list, [], 'pdf');
      await refused(`${list}: a CSV`, 400, null, list, [NOWHERE], 'csv');
      eq((await fetch(`${API_URL}${K}/${list}/export`, { method: 'POST' })).status, 401, `${list}: no token`);
    }
  });

  return s.results;
}
