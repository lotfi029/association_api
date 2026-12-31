// The notification center (association_docs#292), ticket 301: the kitchen's meals and purchases: 19, 20, 25, 26, 27 and 28.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  a meal batch near its end (19): when its hours are reached and not in the morning, to who hands out or records waste
//   2  the hours are a setting of the kitchen, and the home, the batches and the notification follow it
//   3  «تم» for a batch: handed out, or deleted
//   4  a draft order of the kitchen (25): in the morning, after its days, to who buys materials or manages the orders
//   5  confirmed: 25 is done and 26 starts then, for who receives; received: done
//   6  the days of 25 are a setting, and the home, the notification and the report follow it
//   7  a document of meals (27): on its planned day, to who hands out; handed out, cancelled or deleted: done
//   8  an order cancelled in the inventory (28): the line it was for, until its materials are ordered again
//   9  an order that came short (28), and a line that no longer needs its materials; one that came whole tells nothing
//  10  the texts for 1, 2, 5 and 11
//  11  batches that the system recorded as waste (20): one notification for one run, which only informs; its texts
// Time passes by moving the end of a batch, or the day an order was made, in the database. The stack runs the job of expired meals every
// ten seconds.
import { api, dayOffset, eq, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { check, mine, morning, one, said } from './ntflib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

const [NEAR_END, WASTED, TO_CONFIRM, TO_RECEIVE, TO_HAND_OUT, CUT_SHORT] = [19, 20, 25, 26, 27, 28];
const DRAFT = 1; // PurchaseOrderStatus
const ORDERS = '/api/inventory/purchase-orders';
const LINES = '/api/kitchen/production-lines';
const MEALS_OUT = '/api/kitchen/meal-distributions';
const SETTINGS = '/api/kitchen/settings';

employeeNames({
  ntfkmcook: 'طاهي الوجبات', ntfkmmanager: 'مدير مطبخ الوجبات', ntfkmkeeper: 'أمين مخزن بلا وجبات', ntfkmwaste: 'مسجل الهدر', ntfkmout: 'صارف الوجبات',
  ntfkmbuyer: 'مدير مشتريات المطبخ', ntfkmask: 'طالب مواد المطبخ', ntfkmgets: 'مستلم المطبخ', ntfkmreader: 'قارئ نصوص المطبخ',
});

export default async function ntfkm(f) {
  const s = suite('ntfkm', { sameDay: true });
  const { admin } = f.tokens;
  const note = `KPROOF-NTFKM ${f.tag}`;
  let made = 0;
  let item, scarce, kitchen, waited;
  const people = {};

  /** A person who holds only these permissions. */
  const holder = async (label, ...permissions) => {
    const person = await newUser(admin, label);
    for (const permission of permissions) {
      await api('POST', `/api/employees/${person.id}/permissions/grant`, admin, { permission, reason: 'KPROOF', expiresAt: null }, [204]);
    }
    person.token = await userToken(admin, person); // an exception ends their sessions
    return person;
  };
  const row = async (person, kind, nameAr) => (await mine(person.token ?? person, kind)).find((n) => n.lineAr === nameAr);
  const texts = async (person, kind, nameAr) => said([await row(person, kind, nameAr)].filter(Boolean));
  const has = async (person, kind, nameAr) => Boolean(await row(person, kind, nameAr));
  /** Who of the people has the notification of this record, by their labels. */
  const who = async (kind, nameAr) => {
    const found = [];
    for (const [label, person] of Object.entries(people)) if (await has(person, kind, nameAr)) found.push(label);
    return found.sort().join(' ');
  };

  /** A meal that takes one of `ingredient` for a serving. */
  const meal = async (name, ingredient = item) => {
    made += 1;
    const nameAr = `KPROOF-${name} ${f.tag}-${made}`;
    const { id } = await api('POST', '/api/kitchen/meals', admin, { nameAr, categoryId: null, unitLabel: 'وجبة', shelfLife: 5, shelfLifeUnit: 'Days', description: note });
    const version = (await api('POST', `/api/kitchen/meals/${id}/recipe-versions`, admin, { nameAr: 'وصفة', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: ingredient, uomId: null, qty: 1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    return { id, nameAr };
  };
  const line = async (ofMeal, servings, nameAr = null) => {
    const { id } = await api('POST', LINES, admin, {
      mealId: ofMeal.id, servings, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: kitchen, nameAr, notes: note,
    }, [201]);
    await api('POST', `${LINES}/${id}/activate`, admin, {});
    return id;
  };
  /** Cooked meals: a batch with five days left. */
  const batch = async (name, servings = 4) => {
    const ofMeal = await meal(name);
    const lineId = await line(ofMeal, servings);
    await api('POST', `${LINES}/${lineId}/start`, admin, {});
    await api('POST', `${LINES}/${lineId}/finish`, admin, { servings, ingredients: null, notes: note });
    return { id: sql1(`select "Id" from kit."MealBatches" where "ProductionLineId" = '${lineId}'`), mealId: ofMeal.id, nameAr: ofMeal.nameAr };
  };
  /** Made long ago, so that the home, which shows 20 questions, has them before what other runners left. */
  const endsIn = (hours, ...batches) =>
    sql(`update kit."MealBatches" set "UseByUtc" = now() + interval '${hours} hours', "ProducedAtUtc" = now() - interval '400 days' where "Id" in (${batches.map((b) => `'${b.id}'`).join()})`);
  /** A draft order into the kitchen's warehouse, made some days ago. */
  const order = async (days = 0) => {
    const { id } = await api('POST', ORDERS, admin, { warehouseId: kitchen, supplierId: f.ids.vendor, notes: note }, [201]);
    await api('POST', `${ORDERS}/${id}/lines`, admin, { productId: item, quantity: 2, notes: null, uomId: null }, [201]);
    sql(`update inv."PurchaseOrders" set "CreatedAtUtc" = "CreatedAtUtc" - interval '${days} days' where "Id" = '${id}'`);
    return { id, nameAr: (await api('GET', `${ORDERS}/${id}`, admin)).number };
  };
  const confirm = (id, token = admin) => api('PUT', `${ORDERS}/${id}/send`, token, {}, [200, 204]);
  const receive = async (id, share = 1) => {
    const { lines } = await api('GET', `${ORDERS}/${id}`, admin);
    await api('POST', `/api/kitchen/purchase-orders/${id}/receive`, admin, {
      lines: lines.map((l) => ({ purchaseOrderLineId: l.id, qty: Number(l.quantity) * share, rate: 10, updatePrice: false })), notes: note,
    });
  };
  /** The materials of these lines, ordered from the lines. */
  const buy = async (...lines) => {
    const { purchaseOrderId } = await api('POST', `${LINES}/purchase-order`, admin, { lineIds: lines, notes: note }, [200, 201]);
    await waitFor(() => sql1(`select count(*) from inv."PurchaseOrderLines" where "PurchaseOrderId" = '${purchaseOrderId}'`) !== '0', 'the order of the lines');
    return purchaseOrderId;
  };
  const handOut = async (ofBatch, day, quantity = 1) => {
    const { id } = await api('POST', MEALS_OUT, admin, {
      mode: 'Bulk', recipientNote: note, plannedDate: dayOffset(day), lines: [{ mealId: ofBatch.mealId, familyId: null, quantity, overrideBatchId: null }],
    }, [201]);
    return { id, nameAr: (await api('GET', `${MEALS_OUT}/${id}`, admin)).number };
  };
  const remove = async (path) => {
    const { token } = await api('GET', `${path}/delete-preview`, admin);
    await api('DELETE', path, admin, { reason: 'KPROOF', token });
  };
  const settings = (numbers) => api('PUT', SETTINGS, admin, { defaultWarehouseId: null, ...numbers });
  /** The number that the cook's own list of kinds says for it. */
  const number = async (kind) => (await api('GET', '/api/notifications/kinds', people.cook.token)).find((k) => k.kind === kind).number;
  /** The kitchen's home asks about the record, as something that has waited or cannot wait. */
  const warned = async (kind, id) => (await api('GET', '/api/kitchen/decisions', admin)).items
    .some((d) => d.kind === kind && d.entityId === id && ['Warning', 'Danger'].includes(d.severity));

  await s.proof(0, 'setup: a kitchen warehouse with one item in it, another that is never in stock, and the people', async () => {
    item = await f.product('NTFKM');
    scarce = await f.product('NTFKM-SCARCE');
    await f.receipt(f.ids.main, [[item, 1, 10], [scarce, 1, 10]]); // prices
    kitchen = (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن مطبخ الإشعارات ${f.tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: note,
    })).id;
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: kitchen, makeDefault: false });
    await f.receipt(kitchen, [[item, 5000, 10]]);
    // The home shows the 20 most urgent questions, the oldest first, and the report the 10 oldest orders. This runner makes its batches and
    // its draft orders old, and nothing is deleted, so what it left when it ran before would hide what it makes now: those rows, known by
    // the note of this runner, and no others, are made new again.
    sql(`update kit."MealBatches" b set "UseByUtc" = now() + interval '10 days' from kit."Meals" m
           where m."Id" = b."MealId" and m."Description" like 'KPROOF-NTFKM %' and b."RemainingQty" > 0 and b."UseByUtc" between now() and now() + interval '3 days';
         update inv."PurchaseOrders" set "CreatedAtUtc" = now() where "Notes" like 'KPROOF-NTFKM %' and "Status" = ${DRAFT} and "CreatedAtUtc" < now() - interval '1 day'`);
    people.cook = await newUser(admin, 'ntfkmcook', ['Cook']);
    people.manager = await newUser(admin, 'ntfkmmanager', ['KitchenManager']);
    people.keeper = await newUser(admin, 'ntfkmkeeper', ['Storekeeper']);
    people.waste = await holder('ntfkmwaste', 'Kitchen.MealWaste.Create');
    people.out = await holder('ntfkmout', 'Kitchen.MealDistributions.Confirm');
    people.buyer = await holder('ntfkmbuyer', 'Kitchen.Purchases.Manage');
    people.ask = await holder('ntfkmask', 'Kitchen.MaterialRequests.Submit');
    people.gets = await holder('ntfkmgets', 'Kitchen.Purchases.Receive');
    people.admin = { token: admin };
  });

  await s.proof(1, 'A batch is told when 24 hours remain, not in the morning, to who hands out or records waste', async () => {
    const soon = await batch('كبسة');
    endsIn(25, soon);
    await check();
    eq(await who(NEAR_END, soon.nameAr), '', 'nobody while 25 hours remain');
    endsIn(23.5, soon);
    await check();
    eq(await who(NEAR_END, soon.nameAr), 'admin cook manager out waste', 'who is told');
    const told = await row(people.cook, NEAR_END, soon.nameAr);
    eq(`${told.titleAr} | ${told.module} ${told.total} ${told.isLate}`, 'قرب انتهاء صلاحية دفعة وجبات | kitchen 1 false', 'its text');
    eq(JSON.stringify((await one(people.cook.token, told.id)).records), JSON.stringify([{ recordId: soon.id, nameAr: soon.nameAr }]), 'it opens the batch');
    ok(await warned('MealsExpiring', soon.id), 'the home shows the same batch');
    endsIn(23.4, soon);
    await check();
    eq((await mine(people.cook.token, NEAR_END)).filter((n) => n.lineAr === soon.nameAr).length, 1, 'told once');
  });

  await s.proof(2, 'The hours are a setting of the kitchen: the home, the batches and the notification follow it', async () => {
    const later = await batch('مندي');
    endsIn(40, later);
    const read = async () => {
      await check();
      const listed = (await api('GET', '/api/kitchen/meal-batches', admin)).find((b) => b.id === later.id);
      return [await has(people.cook, NEAR_END, later.nameAr), await warned('MealsExpiring', later.id), listed.isNearExpiry, await number(NEAR_END)].join();
    };
    const before = await api('GET', SETTINGS, admin);
    eq(`${before.mealsExpiringHours} ${before.draftOrderDays}`, '24 3', 'the numbers nobody changed');
    eq(await read(), 'false,false,false,24', '40 hours are far while the setting is 24');
    try {
      const saved = await settings({ mealsExpiringHours: 48 });
      eq(`${saved.mealsExpiringHours} ${saved.draftOrderDays} ${saved.defaultWarehouseId}`, `48 3 ${before.defaultWarehouseId}`, 'only the hours changed');
      eq(await read(), 'true,true,true,48', 'and near while it is 48');
      eq((await api('GET', '/api/kitchen/home', admin)).readyMeals.expiringHours, 48, 'the home says the hours');
      for (const wrong of [{ mealsExpiringHours: 0 }, { mealsExpiringHours: 169 }, { draftOrderDays: 0 }, { draftOrderDays: 366 }]) {
        eq((await attempt('PUT', SETTINGS, admin, { defaultWarehouseId: null, ...wrong })).status, 400, JSON.stringify(wrong));
      }
      eq((await attempt('PUT', SETTINGS, people.cook.token, { defaultWarehouseId: null, mealsExpiringHours: 5 })).status, 403, 'not a cook');
    } finally {
      await settings({ mealsExpiringHours: 24 });
    }
    await check();
    eq((await row(people.cook, NEAR_END, later.nameAr)).isDone, true, 'far again');
  });

  await s.proof(3, 'A batch handed out or deleted: «تم», and it still opens', async () => {
    const [given, deleted] = [await batch('مقلوبة', 2), await batch('برياني')];
    endsIn(10, given, deleted);
    await check();
    const nameAr = [given, deleted].map((b) => b.nameAr);
    const told = (await mine(people.cook.token, NEAR_END)).find((n) => nameAr.every((x) => n.lineAr.includes(x)));
    eq(told?.titleAr, 'قرب انتهاء صلاحية دفعتي وجبات', 'both in one');
    const document = await handOut(given, 0, 2);
    await api('POST', `${MEALS_OUT}/${document.id}/dispatch`, admin, {}, [200, 204]);
    await check();
    eq((await one(people.cook.token, told.id)).records.map((r) => r.recordId).join(), deleted.id, 'the deleted one is still there');
    await remove(`/api/kitchen/meal-batches/${deleted.id}`);
    await check();
    const after = (await mine(people.cook.token, NEAR_END)).find((n) => n.id === told.id);
    eq(`${after.isDone} ${after.isUnread}`, 'true false', '«تم»');
    eq((await one(people.cook.token, told.id)).records.length, 0, 'it opens with nothing left');
  });

  await s.proof(4, 'A draft order of the kitchen is told in the morning after 3 days, to who buys materials or manages the orders', async () => {
    await morning(TO_CONFIRM);
    const [old, fresh] = [await order(4), await order(2)];
    await check();
    eq(await who(TO_CONFIRM, old.nameAr), '', 'nothing before the morning');
    await morning(TO_CONFIRM);
    eq(await who(TO_CONFIRM, old.nameAr), 'admin ask buyer cook manager', 'who is told');
    eq(await who(TO_CONFIRM, fresh.nameAr), '', 'two days are not enough');
    eq(await texts(people.cook, TO_CONFIRM, old.nameAr), `أمر شراء للمطبخ بانتظار التأكيد | ${old.nameAr}`, 'its text');
    eq(`${await warned('PoAwaitingSend', old.id)} ${await warned('PoAwaitingSend', fresh.id)}`, 'true false', 'the home warns of the same one');
    waited = old;
  });

  await s.proof(5, 'Confirmed: its notification is done, and who receives is told then; received: done', async () => {
    const old = waited; // the order of proof 4
    eq(await who(TO_RECEIVE, old.nameAr), '', 'not before it is confirmed');
    await confirm(old.id, people.buyer.token);
    await check();
    eq((await row(people.cook, TO_CONFIRM, old.nameAr)).isDone, true, '«تم»');
    eq(await who(TO_RECEIVE, old.nameAr), 'admin cook gets manager', 'who is told, without a morning');
    eq(await texts(people.gets, TO_RECEIVE, old.nameAr), `أمر شراء للمطبخ بانتظار الاستلام | ${old.nameAr}`, 'its text');
    await receive(old.id, 0.5);
    await check();
    eq((await row(people.gets, TO_RECEIVE, old.nameAr)).isDone, false, 'half of it came: it still waits');
    await receive(old.id, 0.5);
    await check();
    eq((await row(people.gets, TO_RECEIVE, old.nameAr)).isDone, true, '«تم»');
    const elsewhere = (await api('POST', ORDERS, admin, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: note }, [201])).id;
    await api('POST', `${ORDERS}/${elsewhere}/lines`, admin, { productId: item, quantity: 2, notes: null, uomId: null }, [201]);
    await confirm(elsewhere);
    await check();
    eq(await who(TO_RECEIVE, (await api('GET', `${ORDERS}/${elsewhere}`, admin)).number), '', 'an order of the store is not the kitchen\'s');
  });

  await s.proof(6, 'The days of a draft order are a setting of the kitchen: the home, the notification and the report follow it', async () => {
    const waiting = await order(5);
    const reported = async () => (await api('GET', '/api/kitchen/reports/overview', admin)).notes.find((n) => n.kind === 'DraftPurchases')?.textAr;
    try {
      await settings({ draftOrderDays: 6 });
      await morning(TO_CONFIRM);
      eq(`${await has(people.cook, TO_CONFIRM, waiting.nameAr)} ${await warned('PoAwaitingSend', waiting.id)}`, 'false false', '5 days of 6');
      eq(await reported(), undefined, 'nor in the report');
      await settings({ draftOrderDays: 5 });
      await morning(TO_CONFIRM);
      eq(`${await has(people.cook, TO_CONFIRM, waiting.nameAr)} ${await warned('PoAwaitingSend', waiting.id)}`, 'true true', '5 days of 5');
      eq(await reported(), '1 أمر شراء مسودة منذ 5 أيام أو أكثر ولم يُؤكَّد.', 'the report flags it on the same day');
      eq(await number(TO_CONFIRM), 5, 'the cook\'s own list of kinds says the days');
    } finally {
      await settings({ draftOrderDays: 3 });
    }
    await api('PUT', `${ORDERS}/${waiting.id}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await check();
    eq((await row(people.cook, TO_CONFIRM, waiting.nameAr)).isDone, true, 'cancelled: «تم»');
  });

  await s.proof(7, 'A document of meals is told on its planned day, to who hands out; handed out, cancelled or deleted: «تم»', async () => {
    const meals = await batch('شوربة', 20);
    await morning(TO_HAND_OUT);
    const [given, cancelled, deleted, tomorrow] = [await handOut(meals, 0), await handOut(meals, 0), await handOut(meals, 0), await handOut(meals, 1)];
    await check();
    eq((await mine(people.cook.token, TO_HAND_OUT)).some((n) => n.lineAr.includes(given.nameAr)), false, 'nothing before the morning');
    await morning(TO_HAND_OUT);
    const all = async (person) => (await mine(person.token, TO_HAND_OUT)).find((n) => n.total === 3 && n.titleAr === '3 أذون صرف وجبات بانتظار الصرف');
    const told = await all(people.cook);
    eq((await one(people.cook.token, told.id)).records.map((r) => r.nameAr).sort().join(), [given, cancelled, deleted].map((d) => d.nameAr).sort().join(), 'the three of today');
    const others = [];
    for (const [label, person] of Object.entries(people)) if (await all(person)) others.push(label);
    eq(others.sort().join(' '), 'admin cook manager out', 'who is told');
    await api('POST', `${MEALS_OUT}/${given.id}/dispatch`, people.out.token, {}, [200, 204]);
    await api('POST', `${MEALS_OUT}/${cancelled.id}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await check();
    eq((await one(people.cook.token, told.id)).records.map((r) => r.recordId).join(), deleted.id, 'one remains');
    await remove(`${MEALS_OUT}/${deleted.id}`);
    await check();
    eq((await mine(people.cook.token, TO_HAND_OUT)).find((n) => n.id === told.id).isDone, true, '«تم»');

    sql(`update kit."MealDistributions" set "PlannedDate" = "PlannedDate" - 1 where "Id" = '${tomorrow.id}'`);
    await morning(TO_HAND_OUT);
    eq(await texts(people.cook, TO_HAND_OUT, tomorrow.nameAr), `إذن صرف وجبات بانتظار الصرف | ${tomorrow.nameAr}`, 'its day has come');
  });

  await s.proof(8, 'An order cancelled in the inventory tells who buys materials the line, until they are ordered again', async () => {
    const ofMeal = await meal('مضغوط', scarce);
    const lineId = await line(ofMeal, 3);
    const first = await buy(lineId);
    await confirm(first);
    await check();
    eq(await who(CUT_SHORT, ofMeal.nameAr), '', 'nothing while the order is on its way');
    await api('PUT', `${ORDERS}/${first}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await waitFor(() => has(people.cook, CUT_SHORT, ofMeal.nameAr), 'the cook\'s notification', 30000);
    eq(await who(CUT_SHORT, ofMeal.nameAr), 'admin ask cook manager', 'who is told');
    const told = await row(people.cook, CUT_SHORT, ofMeal.nameAr);
    eq(told.titleAr, 'إلغاء أو نقص في شراء مواد بند إنتاج', 'its text');
    eq((await one(people.cook.token, told.id)).records[0].recordId, lineId, 'it opens the line');
    await buy(lineId);
    await check();
    eq((await row(people.cook, CUT_SHORT, ofMeal.nameAr)).isDone, true, 'ordered again: «تم»');
  });

  await s.proof(9, 'An order that came short tells the line by its own name; whole, it tells nothing; no longer needed: «تم»', async () => {
    const ofMeal = await meal('جريش', scarce);
    const named = `KPROOF-إفطار صائم ${f.tag}`;
    // The half that came for the first goes back to the warehouse when that line is cancelled: the last one needs more than it.
    const [short, whole, gone] = [await line(ofMeal, 4, named), await line(ofMeal, 2, `${named} كامل`), await line(ofMeal, 9, `${named} محذوف`)];
    const [shortOrder, wholeOrder, goneOrder] = [await buy(short), await buy(whole), await buy(gone)];
    for (const id of [shortOrder, wholeOrder, goneOrder]) await confirm(id);
    await receive(wholeOrder);
    await receive(shortOrder, 0.5);
    await waitFor(() => sql1(`select "PurchaseReceivedQty" > 0 from kit."MaterialRequestLines" l join kit."MaterialRequests" r on r."Id" = l."RequestId" where r."LineId" = '${short}'`) === 't', 'the half that came');
    await check();
    eq(await who(CUT_SHORT, named), '', 'the rest is still on its way');
    await api('POST', `${ORDERS}/${shortOrder}/close-short`, admin, { reason: 'KPROOF' }, [200, 204]);
    await waitFor(() => has(people.ask, CUT_SHORT, named), 'the notification of the short order', 30000);
    eq(await who(CUT_SHORT, `${named} كامل`), '', 'the whole one tells nothing');
    await api('POST', `${LINES}/${short}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await api('PUT', `${ORDERS}/${goneOrder}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
    await waitFor(() => has(people.ask, CUT_SHORT, `${named} محذوف`), 'the notification of the cancelled order', 30000);
    await check();
    eq((await row(people.ask, CUT_SHORT, named)).isDone, true, 'the line was cancelled: «تم»');
    for (const { id } of (await api('GET', `${LINES}/${gone}`, admin)).materialRequests) await remove(`/api/kitchen/material-requests/${id}`);
    await remove(`${LINES}/${gone}`);
    await check();
    const last = await row(people.ask, CUT_SHORT, `${named} محذوف`);
    eq(`${last.isDone} ${(await one(people.ask.token, last.id)).records.length}`, 'true 0', 'the line was deleted: «تم», and it opens');
  });

  await s.proof(10, 'The texts for 1, 2, 5 and 11', async () => {
    const forms = [
      [1, 'قرب انتهاء صلاحية دفعة وجبات', 'أمر شراء للمطبخ بانتظار التأكيد', 'أمر شراء للمطبخ بانتظار الاستلام', 'إذن صرف وجبات بانتظار الصرف', 'إلغاء أو نقص في شراء مواد بند إنتاج'],
      [2, 'قرب انتهاء صلاحية دفعتي وجبات', 'أمرا شراء للمطبخ بانتظار التأكيد', 'أمرا شراء للمطبخ بانتظار الاستلام', 'إذنا صرف وجبات بانتظار الصرف', 'إلغاء أو نقص في شراء مواد بندي إنتاج'],
      [5, 'قرب انتهاء صلاحية 5 دفعات وجبات', '5 أوامر شراء للمطبخ بانتظار التأكيد', '5 أوامر شراء للمطبخ بانتظار الاستلام', '5 أذون صرف وجبات بانتظار الصرف', 'إلغاء أو نقص في شراء مواد 5 بنود إنتاج'],
      [11, 'قرب انتهاء صلاحية 11 دفعة وجبات', '11 أمر شراء للمطبخ بانتظار التأكيد', '11 أمر شراء للمطبخ بانتظار الاستلام', '11 إذن صرف وجبات بانتظار الصرف', 'إلغاء أو نقص في شراء مواد 11 بند إنتاج'],
    ];
    const ofMeal = await meal('نصوص', scarce);
    // What a check sees at once is one notification. Orders are confirmed one by one, so the last step is one statement in the database.
    const sample = await order();
    await confirm(sample.id);
    const confirmed = sql1(`select "Status" from inv."PurchaseOrders" where "Id" = '${sample.id}'`);
    const cancelled = [];
    for (const [count, ...expected] of forms) {
      const times = Array.from({ length: count }, (_, i) => i);
      const [batches, lines, received] = [[], [], []];
      for (const i of times) {
        batches.push(await batch(`دفعة ${i}`));
        lines.push(await line(ofMeal, 3)); // more than the two that the lines before left in the warehouse
        received.push(await order());
      }
      const bought = await buy(...lines);
      await confirm(bought);
      for (const _ of times) await order(4);
      for (const b of batches) await handOut(b, 0);
      await check();
      const reader = await newUser(admin, 'ntfkmreader', ['Cook']);
      endsIn(12, ...batches);
      sql(`update inv."PurchaseOrders" set "Status" = ${confirmed}, "SentAtUtc" = now() where "Id" in (${received.map((o) => `'${o.id}'`).join()})`);
      await morning(TO_CONFIRM, TO_HAND_OUT);
      await api('PUT', `${ORDERS}/${bought}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
      await waitFor(async () => (await mine(reader.token, CUT_SHORT)).length > 0, `${count}: the lines`, 30000);
      const rows = await mine(reader.token, NEAR_END, TO_CONFIRM, TO_RECEIVE, TO_HAND_OUT, CUT_SHORT);
      eq(rows.sort((a, b) => a.kind - b.kind).map((n) => n.titleAr).join(' / '), expected.join(' / '), `${count}`);
      cancelled.push(...lines);
    }
    // Only now: a line that still waits takes what is on its way, so that the next lines have something to buy.
    for (const id of cancelled) await api('POST', `${LINES}/${id}/cancel`, admin, { reason: 'KPROOF' }, [200, 204]);
  });

  await s.proof(11, 'Meals that the system recorded as waste: one notification for one run, which only informs', async () => {
    const wasted = (...batches) => {
      const ids = batches.map((b) => `'${b.id}'`).join();
      return waitFor(() => sql1(`select count(*) from kit."MealBatches" where "Id" in (${ids}) and "RemainingQty" > 0`) === '0', 'the job of expired meals', 40000);
    };
    const [first, second, byHand] = [await batch('رز'), await batch('خبز'), await batch('شوربة')];
    endsIn(12, first);
    await check();
    eq(await has(people.cook, NEAR_END, first.nameAr), true, 'the first is near its end');
    await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: byHand.id, quantity: 4, reason: 'Expired', notes: note }, [200, 201]);
    endsIn(-1, first, second);
    await wasted(first, second);
    await check();
    const theirs = async (person) => (await mine(person.token, WASTED)).find((n) => n.lineAr.includes(first.nameAr));
    const told = [];
    for (const [label, person] of Object.entries(people)) if (await theirs(person)) told.push(label);
    eq(told.sort().join(' '), 'admin cook manager out waste', 'who is told');
    const sent = await theirs(people.cook);
    eq(`${sent.titleAr} | ${sent.module} ${sent.total} ${sent.isDone} ${sent.isUnread}`, 'تسجيل دفعتي وجبات هدرًا لانتهاء الصلاحية | kitchen 2 false true', 'both in one, and nothing is «تم»');
    const named = async () => (await one(people.cook.token, sent.id)).records.map((r) => `${r.recordId} ${r.nameAr}`).sort().join(' / ');
    const both = [first, second].map((b) => `${b.id} ${b.nameAr}`).sort().join(' / ');
    eq(await named(), both, 'it opens the batches');
    eq((await row(people.cook, NEAR_END, first.nameAr)).isDone, true, 'nothing is left to hand out: 19 is done');
    eq((await mine(people.cook.token, WASTED)).some((n) => n.lineAr.includes(byHand.nameAr)), false, 'what a person recorded is not told');
    endsIn(100, second); // without its waste its meals are there again, and the job would record them once more
    await remove(`/api/kitchen/meal-waste/${sql1(`select "Id" from kit."MealWaste" where "MealBatchId" = '${second.id}'`)}`);
    await remove(`/api/kitchen/meal-batches/${second.id}`);
    await check();
    eq(`${await named() === both} ${(await theirs(people.cook)).isDone}`, 'true false', 'a deleted batch changes nothing in it');

    for (const [count, text] of [
      [1, 'تسجيل دفعة وجبات هدرًا لانتهاء الصلاحية'],
      [5, 'تسجيل 5 دفعات وجبات هدرًا لانتهاء الصلاحية'],
      [11, 'تسجيل 11 دفعة وجبات هدرًا لانتهاء الصلاحية'],
    ]) {
      const batches = [];
      for (let i = 0; i < count; i++) batches.push(await batch(`منتهية ${i}`));
      const reader = await newUser(admin, 'ntfkmreader', ['Cook']);
      endsIn(-1, ...batches);
      await wasted(...batches);
      await check();
      eq((await mine(reader.token, WASTED)).map((n) => `${n.titleAr} (${n.total})`).join(' / '), `${text} (${count})`, `${count}`);
    }
  });

  return s.results;
}
