// The notification center (association_docs#292), ticket 300: the kitchen's production lines: 21, 22, 23 and 24.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  kind 21, in the morning: a line short of materials and planned within 3 days, to who may buy for it
//   2  21 is «تم» when its materials are ordered, or the line is cancelled or deleted
//   3  kind 22, at once: a line whose materials are in, to who may start it; «تم» when it starts, or is cancelled or deleted
//   4  kind 23, in the morning: a line in production for a day; «تم» when it is finished
//   5  kind 24, at once: a finished line that still keeps materials; «تم» when they are returned, or the line is deleted
//   6  the texts for 1, 2, 5 and 11 lines of each kind
//   7  the days of 21 and 23 are the kitchen's settings: the page and the notification agree
import { api, dayOffset, eq, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { check, mine, morning, one } from './ntflib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

const SHORT = 21;
const READY = 22;
const TO_FINISH = 23;
const LEFT = 24;
const ORDERED = '2'; // «قيد التنفيذ»
const LINES = '/api/kitchen/production-lines';
const BUY = 'Kitchen.MaterialRequests.Submit';
const PRODUCE = 'Kitchen.Production.Produce';

employeeNames({
  ntfklcook: 'طاهي بنود الإنتاج', ntfklmanager: 'مدير بنود الإنتاج', ntfklnobuy: 'طاه لا يشتري', ntfklnoproduce: 'طاه لا ينتج', ntfklstore: 'أمين مخزن بلا مطبخ', ntfklreader: 'قارئ بنود الإنتاج',
});

export default async function ntfkl(f) {
  const s = suite('ntfkl', { sameDay: true });
  const { admin } = f.tokens;
  let made = 0;
  let store;
  const short = []; // every line made without its material: the kitchen's page shows 20 rows, so a run leaves none of them behind

  /** A warehouse of the kitchen that is this run's own, and two meals: one whose material is there, one whose material is not. */
  const kitchen = async () => {
    if (store) return store;
    const warehouse = (await api('POST', '/api/inventory/warehouses', admin, {
      code: null, nameAr: `KPROOF-مخزن البنود ${f.tag}`, warehouseType: 'Main', address: null, notes: null, categoryId: sql1('select "CategoryId" from inv."Warehouses" where "Id" = \'' + f.ids.main + '\''), fundId: null,
    })).id;
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: warehouse, makeDefault: false });
    const meal = async (name, item) => {
      const id = (await api('POST', '/api/kitchen/meals', admin, {
        nameAr: `KPROOF-${name} ${f.tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: null,
      })).id;
      const version = (await api('POST', `/api/kitchen/meals/${id}/recipe-versions`, admin, { nameAr: 'وصفة', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
      await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: item, uomId: null, qty: 1, notes: null });
      await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
      return id;
    };
    const item = async (name) => (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: `KPROOF-${name} ${f.tag}`, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
    })).id;
    const rice = await item('أرز البنود');
    await f.receipt(warehouse, [[rice, 1000, 1]]);
    store = { warehouse, ready: await meal('وجبة أرز', rice), newMaterial: async () => {
      store.lentils = await item(`عدس ${made}`);
      store.short = await meal(`وجبة عدس ${made}`, store.lentils);
    } };
    await store.newMaterial();
    return store;
  };
  /** A line that was activated: short of its material, or ready to start. `day` is counted from today. */
  const line = async (name, { day = 1, ready = false } = {}) => {
    made += 1;
    const { warehouse, ...meals } = await kitchen();
    const nameAr = `KPROOF-${name} ${f.tag}-${made}`;
    const { id } = await api('POST', LINES, admin, {
      mealId: ready ? meals.ready : meals.short, servings: 10, plannedDate: dayOffset(day), recipeVersionId: null, sponsorSupplierId: null, warehouseId: warehouse, nameAr, notes: 'KPROOF',
    });
    await api('POST', `${LINES}/${id}/activate`, admin, {});
    if (!ready) short.push(id);
    return { id, nameAr };
  };
  const tidy = async () => {
    for (const id of short.splice(0)) {
      if (sql1(`select 1 from kit."ProductionLines" where "Id" = '${id}' and "Status" = 2`)) await attempt('POST', `${LINES}/${id}/cancel`, admin, { reason: 'KPROOF' });
    }
  };
  /** The material of these lines is bought for them in one order, and received: they are ready to start, and what a line does not use
   * stays with it (what it takes from the shared stock never does). */
  const buy = async (lines) => {
    const { purchaseOrderId } = await api('POST', `${LINES}/purchase-order`, admin, {
      lineIds: lines.map((l) => l.id), destinationWarehouseId: null, supplierId: f.ids.vendor, purchaseOrderId: null, requestedDeliveryDate: null, notes: 'KPROOF', sendForApproval: true,
      items: lines.map((l) => ({ itemId: store.lentils, quantity: 10, uomId: null, unitPrice: 1, lineId: l.id })),
    });
    await waitFor(() => sql1(`select "Status" from inv."PurchaseOrders" where "Id" = '${purchaseOrderId}'`) === ORDERED, 'the order', 30000);
    const order = await api('GET', `/api/inventory/purchase-orders/${purchaseOrderId}`, admin);
    await api('POST', `/api/kitchen/purchase-orders/${purchaseOrderId}/receive`, admin, {
      lines: order.lines.map((x) => ({ purchaseOrderLineId: x.id, qty: x.quantity, rate: 1, updatePrice: false })), notes: 'KPROOF',
    });
    const ids = lines.map((l) => `'${l.id}'`).join();
    await waitFor(() => sql1(`select count(*) from kit."ProductionLines" where "Id" in (${ids}) and "Status" = 5`) === String(lines.length), 'the lines are ready', 30000);
  };
  const start = (l) => api('POST', `${LINES}/${l.id}/start`, admin, {});
  /** Started `hours` ago: the start moves back in the database, as if the day had passed. */
  const startedAgo = async (l, hours) => {
    await start(l);
    sql(`update kit."ProductionLines" set "FirstRunAtUtc" = "FirstRunAtUtc" - interval '${hours} hours' where "Id" = '${l.id}'`);
  };
  /** 6 of the 10 servings are made: the material of the other 4 stays with the line. */
  const finish = (l, servings = 6) => api('POST', `${LINES}/${l.id}/finish`, admin, { servings, ingredients: null, notes: 'KPROOF' });
  const giveBack = async (l) => {
    const { items } = (await api('GET', `${LINES}/leftovers`, admin)).find((x) => x.lineId === l.id);
    await api('POST', `${LINES}/${l.id}/return-leftover`, admin, { items: items.map((i) => ({ itemId: i.itemId, qty: i.qty })) });
  };
  const cancel = (l) => api('POST', `${LINES}/${l.id}/cancel`, admin, { reason: 'KPROOF' });
  const removeAt = async (address) => {
    const { token } = await api('GET', `${address}/delete-preview`, admin);
    await api('DELETE', address, admin, { reason: 'KPROOF', token });
  };
  /** Deletes the line, and before it the material requests of what was bought for it: the API asks for that order. */
  const remove = async (l) => {
    for (const r of (await api('GET', `${LINES}/${l.id}`, admin)).materialRequests) await removeAt(`/api/kitchen/material-requests/${r.id}`);
    await removeAt(`${LINES}/${l.id}`);
  };
  const deny = async (person, permission) => {
    await api('POST', `/api/employees/${person.id}/permissions/deny`, admin, { permission, reason: 'KPROOF', expiresAt: null }, [204]);
    person.token = await userToken(admin, person);
  };
  /** The person's notifications of one kind that are about this line, alone or with others. */
  const about = async (person, kind, l) => {
    const rows = [];
    for (const n of await mine(person.token, kind)) {
      if (n.lineAr === l.nameAr || (await one(person.token, n.id)).records.some((r) => r.recordId === l.id)) rows.push(n);
    }
    return rows;
  };
  const done = (person, kind, l, what) => waitFor(async () => (await about(person, kind, l))[0]?.isDone, what, 30000);

  await s.proof(1, 'A line without enough materials, planned within 3 days, is told in the morning to who may buy for it', async () => {
    const cook = await newUser(admin, 'ntfklcook', ['Cook']);
    const manager = await newUser(admin, 'ntfklmanager', ['KitchenManager']);
    const noBuy = await newUser(admin, 'ntfklnobuy', ['Cook']);
    await deny(noBuy, BUY);
    const keeper = await newUser(admin, 'ntfklstore', ['Storekeeper']);
    await morning(SHORT); // what the runs before this one left
    const near = await line('غداء قريب', { day: 3 });
    const far = await line('غداء بعيد', { day: 4 });
    await check();
    eq((await about(cook, SHORT, near)).length, 0, 'told today already: nothing before the next morning');

    await morning(SHORT);
    const [row] = await about(cook, SHORT, near);
    ok(row, 'the cook is told');
    eq(`${row.titleAr} | ${row.lineAr} | ${row.kind} ${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, `بند إنتاج بلا مواد كافية | ${near.nameAr} | 21 kitchen 1 true false`, 'the text');
    eq(JSON.stringify((await one(cook.token, row.id)).records), JSON.stringify([{ recordId: near.id, nameAr: near.nameAr }]), 'it opens the line');
    eq((await about(cook, SHORT, far)).length, 0, 'one planned in 4 days is not told');
    eq((await about(manager, SHORT, near)).length, 1, 'مدير المطبخ');
    eq((await about({ token: admin }, SHORT, near)).length, 1, 'مدير النظام');
    eq((await mine(noBuy.token, SHORT)).length, 0, 'not one who may not buy');
    eq((await mine(keeper.token, SHORT)).length, 0, 'not a storekeeper');
  });

  await s.proof(2, '21 is «تم» when the materials are ordered, or the line is cancelled or deleted', async () => {
    const cook = await newUser(admin, 'ntfklreader', ['Cook']);
    await morning(SHORT);
    for (const [end, act] of [
      ['ordered', (l) => api('POST', `${LINES}/${l.id}/purchase-order`, cook.token, {})],
      ['cancelled', cancel],
      ['deleted', remove],
    ]) {
      const l = await line(end === 'ordered' ? 'بند يُشترى له' : 'بند ينتهي');
      await morning(SHORT);
      eq((await about(cook, SHORT, l)).map((n) => n.isDone).join(), 'false', `${end}: waits`);
      await act(l);
      await done(cook, SHORT, l, end);
    }
  });

  await s.proof(3, 'A line whose materials are in is told at once to who may start it, and is «تم» when it starts or is over', async () => {
    const cook = await newUser(admin, 'ntfklcook', ['Cook']);
    const manager = await newUser(admin, 'ntfklmanager', ['KitchenManager']);
    const noProduce = await newUser(admin, 'ntfklnoproduce', ['Cook']);
    await deny(noProduce, PRODUCE);
    const keeper = await newUser(admin, 'ntfklstore', ['Storekeeper']);
    const first = await line('غداء جاهز', { ready: true });
    await waitFor(async () => (await about(cook, READY, first)).length > 0, 'the cook\'s', 30000);
    const [row] = await about(cook, READY, first);
    eq(`${row.titleAr} | ${row.lineAr} | ${row.kind} ${row.module} ${row.total}`, `بند إنتاج بانتظار بدء الإنتاج | ${first.nameAr} | 22 kitchen 1`, 'the text');
    eq(JSON.stringify((await one(cook.token, row.id)).records), JSON.stringify([{ recordId: first.id, nameAr: first.nameAr }]), 'it opens the line');
    eq((await about(manager, READY, first)).length, 1, 'مدير المطبخ');
    eq((await about({ token: admin }, READY, first)).length, 1, 'مدير النظام');
    eq((await mine(noProduce.token, READY)).length, 0, 'not one who may not produce');
    eq((await mine(keeper.token, READY)).length, 0, 'not a storekeeper');

    await start(first);
    await done(cook, READY, first, 'started');
    for (const [end, act] of [['cancelled', cancel], ['deleted', remove]]) {
      const l = await line('بند ينتهي', { ready: true });
      await waitFor(async () => (await about(cook, READY, l)).length > 0, end, 30000);
      await act(l);
      await done(cook, READY, l, end);
    }
  });

  await s.proof(4, 'A line still in production after a day is told in the morning, and is «تم» when it is finished', async () => {
    const cook = await newUser(admin, 'ntfklcook', ['Cook']);
    const noProduce = await newUser(admin, 'ntfklnoproduce', ['Cook']);
    await deny(noProduce, PRODUCE);
    await morning(TO_FINISH);
    const [old, recent] = [await line('طبخ أمس', { ready: true }), await line('طبخ اليوم', { ready: true })];
    await startedAgo(old, 25);
    await startedAgo(recent, 23);
    await check();
    eq((await about(cook, TO_FINISH, old)).length, 0, 'nothing before the next morning');
    await morning(TO_FINISH);
    const [row] = await about(cook, TO_FINISH, old);
    eq(`${row?.titleAr} | ${row?.lineAr} | ${row?.kind} ${row?.module} ${row?.total}`, `بند إنتاج بانتظار إنهاء الإنتاج | ${old.nameAr} | 23 kitchen 1`, 'the text');
    eq((await one(cook.token, row.id)).records.map((r) => r.recordId).join(), old.id, 'it opens the line');
    eq((await about(cook, TO_FINISH, recent)).length, 0, 'one that started less than a day ago is not told');
    eq((await mine(noProduce.token, TO_FINISH)).length, 0, 'not one who may not produce');
    await finish(old, 10);
    await done(cook, TO_FINISH, old, 'finished');
    await finish(recent, 10); // else it is a day old within the hour, and is one more in a later count
  });

  await s.proof(5, 'A finished line that still keeps materials is told at once, and is «تم» when they are all returned', async () => {
    const cook = await newUser(admin, 'ntfklcook', ['Cook']);
    const noProduce = await newUser(admin, 'ntfklnoproduce', ['Cook']);
    await deny(noProduce, PRODUCE);
    const [whole, left, gone] = [await line('بند بلا بقايا'), await line('بند له بقايا'), await line('بند محذوف')];
    await buy([whole, left, gone]);
    for (const l of [whole, left, gone]) await start(l);
    await finish(whole, 10);
    await finish(left);
    await waitFor(async () => (await about(cook, LEFT, left)).length > 0, 'the leftovers', 30000);
    const [row] = await about(cook, LEFT, left);
    eq(`${row.titleAr} | ${row.lineAr} | ${row.kind} ${row.module} ${row.total}`, `مواد متبقية من بند إنتاج لم تُرجع | ${left.nameAr} | 24 kitchen 1`, 'the text');
    eq((await one(cook.token, row.id)).records.map((r) => r.recordId).join(), left.id, 'it opens the line');
    eq((await about(cook, LEFT, whole)).length, 0, 'not a line that used all it had');
    eq((await mine(noProduce.token, LEFT)).length, 0, 'not one who may not produce');
    await giveBack(left);
    await done(cook, LEFT, left, 'returned');

    await finish(gone);
    await waitFor(async () => (await about(cook, LEFT, gone)).length > 0, 'the leftovers of the other', 30000);
    await remove(gone);
    await done(cook, LEFT, gone, 'deleted');
  });

  await s.proof(6, 'The texts for 1, 2, 5 and 11 lines of each kind', async () => {
    const forms = [
      [1, 'بند إنتاج بلا مواد كافية', 'بند إنتاج بانتظار بدء الإنتاج', 'بند إنتاج بانتظار إنهاء الإنتاج', 'مواد متبقية من بند إنتاج لم تُرجع'],
      [2, 'بندا إنتاج بلا مواد كافية', 'بندا إنتاج بانتظار بدء الإنتاج', 'بندا إنتاج بانتظار إنهاء الإنتاج', 'مواد متبقية من بندي إنتاج لم تُرجع'],
      [5, '5 بنود إنتاج بلا مواد كافية', '5 بنود إنتاج بانتظار بدء الإنتاج', '5 بنود إنتاج بانتظار إنهاء الإنتاج', 'مواد متبقية من 5 بنود إنتاج لم تُرجع'],
      [11, '11 بند إنتاج بلا مواد كافية', '11 بند إنتاج بانتظار بدء الإنتاج', '11 بند إنتاج بانتظار إنهاء الإنتاج', 'مواد متبقية من 11 بند إنتاج لم تُرجع'],
    ];
    /** They were finished one after the other, so they were told in several checks: they are told anew, all in one. */
    const toldInOneCheck = (lines) => {
      const ofLines = `"Kind" = ${LEFT} and "RecordId" in (${lines.map((l) => `'${l.id}'`).join()})`;
      // What was told of them becomes the past of records that are gone, so that these wait for the first time.
      sql(`update ntf."Matters" set "RecordId" = gen_random_uuid(), "SolvedAtUtc" = coalesce("SolvedAtUtc", now()) where ${ofLines}`);
    };
    for (const [count, isShort, isReady, toFinish, left] of forms) {
      await morning(SHORT, TO_FINISH);
      await (await kitchen()).newMaterial(); // what the lines before gave back is in the shared stock, and would make some of these ready
      const lines = [];
      for (let i = 0; i < count; i += 1) lines.push(await line('بند'));
      const reader = await newUser(admin, 'ntfklreader', ['Cook']);
      const told = async (kind) => (await mine(reader.token, kind)).map((n) => `${n.titleAr} ${n.total}`).join(' / ');
      await morning(SHORT);
      eq(await told(SHORT), `${isShort} ${count}`, `${count}: short`);
      await buy(lines);
      await check();
      eq(await told(READY), `${isReady} ${count}`, `${count}: ready`);
      for (const l of lines) await startedAgo(l, 25);
      await morning(TO_FINISH);
      eq(await told(TO_FINISH), `${toFinish} ${count}`, `${count}: to finish`);
      for (const l of lines) await finish(l);
      await check();
      const later = await newUser(admin, 'ntfklreader', ['Cook']);
      toldInOneCheck(lines);
      await check();
      eq((await mine(later.token, LEFT)).map((n) => `${n.titleAr} ${n.total}`).join(' / '), `${left} ${count}`, `${count}: leftovers`);
      for (const l of lines) await giveBack(l);
    }
  });

  await s.proof(7, 'The days of 21 and 23 are the kitchen\'s settings: the page and the notification agree', async () => {
    const SETTINGS = '/api/kitchen/settings';
    const { defaultWarehouseId, ...days } = await api('GET', SETTINGS, admin);
    eq(`${days.lineShortDays} ${days.lineFinishDays}`, '3 1', 'the days before anyone changes them');
    const cook = await newUser(admin, 'ntfklcook', ['Cook']);
    /** The numbers «إعدادات الإشعارات» says to the cook. */
    const inTheirList = async () => (await api('GET', '/api/notifications/kinds', cook.token)).filter((k) => [SHORT, TO_FINISH].includes(k.kind)).map((k) => `${k.kind}: ${k.number}`).join(', ');
    eq(await inTheirList(), '21: 3, 23: 1', 'each person\'s list of kinds says them');
    // The page shows 20 rows, the most severe and then the oldest first, and other runners leave theirs. So its reader may do nothing
    // with meals and has none of their rows, no draft order waits too long until the end of this proof, and the short lines below are made old.
    for (const p of ['Kitchen.MealDistributions.Confirm', 'Kitchen.MealWaste.Create']) await deny(cook, p);
    const refused = async (body, token = admin) => (await attempt('PUT', SETTINGS, token, body)).status;
    eq(`${await refused({ lineShortDays: 366 })} ${await refused({ lineShortDays: 0 })} ${await refused({ lineFinishDays: 366 })} ${await refused({ lineFinishDays: 0 })}`, '400 400 400 400', 'out of bounds');
    eq(await refused({ lineShortDays: 5 }, cook.token), 403, 'not a cook');
    await tidy();
    await morning(SHORT, TO_FINISH);
    await (await kitchen()).newMaterial();
    const [in5, in6] = [await line('بعد 5', { day: 5 }), await line('بعد 6', { day: 6 })];
    sql(`update kit."ProductionLines" set "ApprovedAtUtc" = "ApprovedAtUtc" - interval '30 days' where "Id" in ('${in5.id}', '${in6.id}')`);
    const [ago47, ago49] = [await line('منذ 47', { ready: true }), await line('منذ 49', { ready: true })];
    await startedAgo(ago47, 47);
    await startedAgo(ago49, 49);
    const onPage = async () => {
      const { items } = await api('GET', '/api/kitchen/decisions', cook.token);
      return [in5, in6, ago47, ago49].map((l) => items.some((d) => d.entityId === l.id && d.severity === 'Warning')).join();
    };
    try {
      await api('PUT', SETTINGS, admin, { draftOrderDays: 365 });
      eq(await onPage(), 'false,false,true,true', 'the page with 3 and 1');
      const saved = await api('PUT', SETTINGS, admin, { lineShortDays: 5, lineFinishDays: 2 });
      eq(`${saved.lineShortDays} ${saved.lineFinishDays} ${saved.defaultWarehouseId}`, `5 2 ${defaultWarehouseId}`, 'saved, and the warehouse stays');
      eq(await inTheirList(), '21: 5, 23: 2', 'and says the new ones');
      await api('PUT', SETTINGS, admin, { defaultWarehouseId: null });
      eq((await api('GET', SETTINGS, admin)).lineShortDays, 5, 'a save without the days leaves them');
      await morning(SHORT, TO_FINISH);
      const told = [];
      for (const [kind, l] of [[SHORT, in5], [SHORT, in6], [TO_FINISH, ago47], [TO_FINISH, ago49]]) told.push((await about(cook, kind, l)).length > 0);
      eq(told.join(), 'true,false,false,true', 'told by the days that are set');
      eq(await onPage(), told.join(), 'as the page shows it');
    } finally {
      await api('PUT', SETTINGS, admin, { lineShortDays: 3, lineFinishDays: 1, draftOrderDays: days.draftOrderDays });
      await tidy();
      for (const l of [ago47, ago49]) await finish(l, 10);
    }
  });

  await tidy();
  return s.results;
}
