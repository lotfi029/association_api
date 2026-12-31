// The notification center (association_docs#292), ticket 297: the rest of the inventory kinds: 12, 15, 17 and 18.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  12: a transfer on its way reaches who may receive it, by its two warehouses; one to a kitchen also who receives for the kitchen
//   2  12: the texts for 1, 2, 5 and 11
//   3  12: «تم» when it is received, whoever did it, and when it is cancelled
//   4  15: an order is told on the day its goods are due, to who may order; never a draft, one with no date, or one of the kitchen
//   5  15: the texts for 1, 2, 5 and 11, on the day and late
//   6  15: late takes the place of the day; the page says the same; a part received changes nothing, and all of it, or closing it, is «تم»
//   7  17: a request to retire reaches who may carry it out, by its number
//   8  17: the texts for 1, 2, 5 and 11
//   9  17: «تم» when it is carried out, whoever did it, and when it is cancelled
//  10  18: who dies or leaves while holding a loan is told, one each, to who may lend, by the family; it opens the loan
//  11  18: recorded as gone and later as dead: told of both, and neither is ever «تم», for it only informs
import { api, dayOffset, eq, familyBody, familyHead, freshNationalId, ok, sql, sql1, suite, waitFor } from './lib.mjs';
import { psqlSpawn } from '../../lib/psql.mjs';
import { check, mine, morning, one, said } from './ntflib.mjs';
import { employeeNames, newUser } from './rvlib.mjs';

const TRANSFER = 12;
const DELIVERY = 15;
const RETIREMENT = 17;
const DEPARTED = 18;
const CATEGORY = '0193a000-0000-7000-8000-00000000c001';
const DB = process.env.AMS_KPROOF_DB;

employeeNames({
  ntfinvkeeper: 'أمين التحويلات', ntfinvmanager: 'مدير التحويلات', ntfinvcook: 'طاهي التحويلات', ntfinvchef: 'مدير مطبخ التحويلات', ntfinvhr: 'موارد بلا مخزون',
  ntfinvreader: 'قارئ المخزون', ntfinvother: 'أمين زميل',
});

/** Everything `make` saves is seen by one check: the check's own lock is held meanwhile, as by a check of another server. */
async function inOneCheck(make) {
  const key = 0x4e5446;
  const child = psqlSpawn(['-U', 'postgres', '-d', DB, '-c', `/* ntfinv hold */ select pg_advisory_lock(${key}); select pg_sleep(300);`], { stdio: 'ignore' });
  const gone = new Promise((resolve) => child.on('exit', resolve));
  const holder = `select a.pid from pg_stat_activity a join pg_locks l on l.pid = a.pid
    where l.locktype = 'advisory' and l.granted and l.objid = ${key} and a.query like '/* ntfinv hold */%'`;
  try {
    await waitFor(() => sql1(holder), 'the hold on the check', 20000);
    return await make();
  } finally {
    sql(`select pg_terminate_backend(h.pid) from (${holder}) h`);
    await gone;
  }
}

export default async function ntfinv(f) {
  const s = suite('ntfinv', { sameDay: true });
  const { admin } = f.tokens;
  const ctx = {};

  /** A person's notifications of one kind that came after `had`. */
  const watch = async (person, kind) => {
    const had = new Set((await mine(person.token, kind)).map((n) => n.id));
    return async () => (await mine(person.token, kind)).filter((n) => !had.has(n.id));
  };
  const warehouse = async (name) => {
    const nameAr = `KPROOF-${name} ${f.tag}`;
    const { id } = await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr, warehouseType: 'Main', categoryId: CATEGORY, address: null, notes: 'KPROOF' });
    await api('PUT', `/api/inventory/warehouses/${id}/require-receiving`, admin, { requireReceiving: true }, [204]);
    return { id, nameAr };
  };
  const send = async (to) => {
    const transfer = await f.entry({ entryType: 'Transfer', purpose: 'Transfer', sourceWarehouseId: f.ids.main, targetWarehouseId: to.id }, [[ctx.item, 1]], { submit: false });
    await api('POST', `/api/inventory/stock-transfers/${transfer.id}/dispatch`, admin, {});
    return transfer;
  };
  const receive = (id, token) => api('POST', `/api/inventory/stock-transfers/${id}/receive`, token, { lines: null, shortfallReason: null });
  /** A confirmed order of 10, needed `due` days from today (null: no date is given). */
  const order = async (due, { to = ctx.branch.id, confirm = true, supplier = f.ids.vendor } = {}) => {
    const { id } = await api('POST', '/api/inventory/purchase-orders', admin, { warehouseId: to, supplierId: supplier, notes: 'KPROOF', requestedDeliveryDate: due === null ? null : dayOffset(due) });
    await api('POST', `/api/inventory/purchase-orders/${id}/lines`, admin, { productId: ctx.item, quantity: 10, notes: null });
    if (confirm) await api('PUT', `/api/inventory/purchase-orders/${id}/send`, admin, undefined, [204]);
    return id;
  };
  const vendor = async (name) => {
    const nameAr = `KPROOF-${name} ${f.tag}`;
    return { id: (await api('POST', '/api/suppliers', admin, { nameAr, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF' })).id, nameAr };
  };
  /** A request to retire one of the item, in the main store. */
  const retire = async (token = admin) => {
    const { id } = await api('POST', '/api/inventory/retirement-requests', token, { warehouseId: f.ids.main, reason: 'Damaged', details: 'KPROOF مرض', disposalMethod: null, unitIds: null, lines: [{ productId: ctx.item, quantity: 1 }] });
    return { id, number: (await api('GET', `/api/inventory/retirement-requests/${id}`, admin)).request.number };
  };
  const family = async (name, relatives) => {
    const { social, caseType } = (ctx.lookups ??= {
      social: (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة المستعير ${f.tag}` })).id,
      caseType: (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع المستعير ${f.tag}` })).id,
    });
    const nameAr = `KPROOF-${name} ${f.tag}`;
    const { id } = await api('POST', '/api/families', admin, familyBody({ fullNameAr: nameAr, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(nameAr) }));
    const people = [];
    for (const [i, relative] of relatives.entries()) {
      const [relation, gender] = { ابن: ['Son', 'Male'], ابنة: ['Daughter', 'Female'], أخ: ['Brother', 'Male'] }[relative];
      people.push((await api('POST', `/api/families/${id}/beneficiaries`, admin, { fullNameAr: `KPROOF-${relative} ${f.tag}-${i}`, relation, gender, nationalId: freshNationalId(gender) })).id);
    }
    return { id, nameAr, people };
  };
  /** A device that is already with a person of a family, or with the family as a whole. */
  const lend = async (home, beneficiaryId) => {
    if (!ctx.bed) {
      ctx.bed = (await api('POST', '/api/inventory/items', admin, {
        code: null, nameAr: `KPROOF-سرير المستعير ${f.tag}`, itemGroupId: f.ids.category, stockUomId: sql1('select "Id" from inv."UnitsOfMeasure" where "IsActive" and not "AllowsFractions" order by "CreatedAtUtc" limit 1'),
        isTemplate: false, attributeIds: null, description: null,
      })).id;
      await api('PUT', `/api/inventory/items/${ctx.bed}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [200, 204]);
    }
    return (await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId: home.id, beneficiaryId, warehouseId: f.ids.main, productId: ctx.bed, supplierId: null, count: 1, serialNumbers: null, condition: 'Good', unitValue: null,
      purpose: 'KPROOF مرض', periodType: 'Fixed', lentOn: dayOffset(-10), expectedReturnDate: dayOffset(200), receiverName: 'KPROOF', receiverNationalId: null, receiverPhone: null, notes: null,
    })).id;
  };
  const gone = (home, person, status) =>
    api('POST', `/api/families/${home.id}/beneficiaries/${person}/status`, admin, { status, date: null, reason: 'KPROOF تغيير الحالة', reasonKind: status === 'Deceased' ? 'Death' : 'Other' }, [200, 204]);
  const FORMS = [1, 2, 5, 11];
  const fromMain = (to) => `من KPROOF-مخزن رئيسي ${f.tag} إلى ${to.nameAr}`;

  await s.proof(0, 'setup: a branch and a kitchen that receive what is sent to them', async () => {
    ctx.item = await f.product('NTFINV');
    await f.receipt(f.ids.main, [[ctx.item, 1000, 1]]);
    ctx.branch = await warehouse('مخزن الفرع');
    ctx.kitchen = await warehouse('مخزن المطبخ');
    await api('POST', '/api/kitchen/warehouses', admin, { warehouseId: ctx.kitchen.id, makeDefault: false });
  });

  await s.proof(1, 'A transfer on its way reaches who may receive it; one to a kitchen also who receives for the kitchen', async () => {
    const people = {};
    for (const [name, label, role] of [
      ['keeper', 'ntfinvkeeper', 'Storekeeper'], ['manager', 'ntfinvmanager', 'InventoryManager'], ['cook', 'ntfinvcook', 'Cook'],
      ['chef', 'ntfinvchef', 'KitchenManager'], ['hr', 'ntfinvhr', 'HR'],
    ]) people[name] = await newUser(admin, label, [role]);
    const told = async (person) => said(await mine(person.token, TRANSFER));

    const plain = await send(ctx.branch);
    const branchText = `تحويل في الطريق بانتظار الاستلام | ${fromMain(ctx.branch)}`;
    await waitFor(async () => (await told(people.keeper)) !== '', 'the storekeeper\'s notification', 30000);
    eq(await told(people.keeper), branchText, 'أمين المخزن');
    eq(await told(people.manager), branchText, 'مدير المخزون');
    ok((await mine(admin, TRANSFER)).some((n) => n.lineAr === fromMain(ctx.branch)), 'مدير النظام');
    for (const who of ['cook', 'chef', 'hr']) eq(await told(people[who]), '', `${who}: nothing of a transfer to a store`);

    const [row] = await mine(people.keeper.token, TRANSFER);
    eq(`${row.module} ${row.isLate} ${row.isUnread} ${row.isDone}`, 'inventory false true false', 'the row');
    eq(JSON.stringify((await one(people.keeper.token, row.id)).records), JSON.stringify([{ recordId: plain.id, nameAr: fromMain(ctx.branch) }]), 'its record is the transfer');

    await send(ctx.kitchen);
    const kitchenText = `تحويل في الطريق بانتظار الاستلام | ${fromMain(ctx.kitchen)}`;
    await waitFor(async () => (await told(people.cook)) !== '', 'the cook\'s notification', 30000);
    eq(await told(people.cook), kitchenText, 'طاهي');
    eq(await told(people.chef), kitchenText, 'مدير المطبخ');
    eq(await told(people.keeper), [branchText, kitchenText].sort().join(' / '), 'the storekeeper has both');
    eq(await told(people.hr), '', 'who receives neither: nothing');
  });

  await s.proof(2, 'Transfers sent before one check are one notification, in the right form for 1, 2, 5 and 11', async () => {
    const reader = await newUser(admin, 'ntfinvreader', ['Storekeeper']);
    const texts = ['تحويل في الطريق بانتظار الاستلام', 'تحويلان في الطريق بانتظار الاستلام', '5 تحويلات في الطريق بانتظار الاستلام', '11 تحويلًا في الطريق بانتظار الاستلام'];
    for (const [i, count] of FORMS.entries()) {
      const fresh = await watch(reader, TRANSFER);
      await inOneCheck(async () => { for (let n = 0; n < count; n += 1) await send(ctx.branch); });
      await waitFor(async () => (await fresh()).length > 0, texts[i], 30000);
      eq((await fresh()).map((n) => `${n.titleAr} ${n.total}`).join(), `${texts[i]} ${count}`, `${count}`);
    }
  });

  await s.proof(3, '«تم» when a transfer is received, whoever did it, or cancelled', async () => {
    const [reader, other] = [await newUser(admin, 'ntfinvreader', ['Storekeeper']), await newUser(admin, 'ntfinvother', ['Storekeeper'])];
    const cook = await newUser(admin, 'ntfinvcook', ['Cook']);
    const row = async (person) => (await mine(person.token, TRANSFER))[0];
    const first = await send(ctx.kitchen);
    await waitFor(async () => (await row(cook))?.isDone === false, 'the cook is told', 30000);
    await receive(first.id, other.token);
    await waitFor(async () => (await row(cook)).isDone, 'received by the storekeeper', 30000);
    eq(`${(await row(reader)).isDone} ${(await row(reader)).isUnread}`, 'true false', 'and for a colleague');

    const fresh = await watch(reader, TRANSFER);
    const second = await send(ctx.branch);
    await waitFor(async () => (await fresh()).length === 1, 'the second', 30000);
    await f.cancelEntry(second.id);
    await waitFor(async () => (await fresh())[0].isDone, 'cancelled', 30000);
  });

  await s.proof(4, 'An order is told in the morning of its day, by its supplier, to who may order; not a draft, not one of the kitchen', async () => {
    const people = {};
    for (const [name, label, role] of [
      ['keeper', 'ntfinvkeeper', 'Storekeeper'], ['manager', 'ntfinvmanager', 'InventoryManager'], ['chef', 'ntfinvchef', 'KitchenManager'], ['hr', 'ntfinvhr', 'HR'],
    ]) people[name] = await newUser(admin, label, [role]);
    const supplier = await vendor('مورد اليوم');
    await morning(DELIVERY); // what the runs before this one left
    const fresh = await watch(people.keeper, DELIVERY);
    const id = await order(0, { supplier: supplier.id });
    await order(1);
    await order(null);
    await order(0, { confirm: false });
    await order(0, { to: ctx.kitchen.id });
    await check();
    eq((await fresh()).length, 0, 'told today already: nothing before the next morning');

    await morning(DELIVERY);
    const [row, ...more] = await fresh();
    eq(`${row?.titleAr} | ${row?.lineAr} ${more.length}`, `موعد توريد أمر شراء اليوم | ${supplier.nameAr} 0`, 'one order alone');
    eq(`${row.module} ${row.isLate} ${row.total}`, 'inventory false 1', 'the row');
    eq(JSON.stringify((await one(people.keeper.token, row.id)).records), JSON.stringify([{ recordId: id, nameAr: supplier.nameAr }]), 'its record is the order');
    for (const [who, token] of [['مدير المخزون', people.manager.token], ['مدير النظام', admin]]) {
      ok((await mine(token, DELIVERY)).some((n) => n.lineAr === supplier.nameAr), who);
    }
    for (const who of ['chef', 'hr']) eq((await mine(people[who].token, DELIVERY)).length, 0, `${who}: nothing`);
  });

  await s.proof(5, 'The texts of the day and of late, for 1, 2, 5 and 11 orders', async () => {
    const forms = [
      [1, 'موعد توريد أمر شراء اليوم', 'تأخر توريد أمر شراء'], [2, 'موعد توريد أمري شراء اليوم', 'تأخر توريد أمري شراء'],
      [5, 'موعد توريد 5 أوامر شراء اليوم', 'تأخر توريد 5 أوامر شراء'], [11, 'موعد توريد 11 أمر شراء اليوم', 'تأخر توريد 11 أمر شراء'],
    ];
    const reader = await newUser(admin, 'ntfinvreader', ['Storekeeper']);
    await morning(DELIVERY);
    for (const [count, day, late] of forms) {
      const fresh = await watch(reader, DELIVERY);
      for (let n = 0; n < count; n += 1) {
        await order(0);
        await order(-3);
      }
      await morning(DELIVERY);
      eq((await fresh()).map((n) => `${n.titleAr} ${n.isLate}`).sort().join(' / '), [`${day} false`, `${late} true`].sort().join(' / '), `${count}`);
    }
  });

  await s.proof(6, 'Late takes the place of the day, as the page says; all of it received, or the order closed, is «تم»', async () => {
    const reader = await newUser(admin, 'ntfinvreader', ['Storekeeper']);
    const [first, second] = [await vendor('مورد يكمل'), await vendor('مورد يغلق')];
    await morning(DELIVERY);
    const rows = await watch(reader, DELIVERY);
    const orders = [await order(0, { supplier: first.id }), await order(0, { supplier: second.id })];
    await morning(DELIVERY);
    const page = async () => {
      const all = await api('GET', '/api/inventory/purchase-orders?awaitingReceipt=true&kitchen=false', reader.token);
      const inList = orders.map((id) => all.find((o) => o.id === id).isLate);
      const opened = [];
      for (const id of orders) opened.push((await api('GET', `/api/inventory/purchase-orders/${id}`, reader.token)).isLate);
      return `${inList} ${opened}`;
    };
    eq((await rows()).map((n) => `${n.titleAr} ${n.isLate}`).join(), 'موعد توريد أمري شراء اليوم false', 'the day');
    eq(await page(), 'false,false false,false', 'the page: not late on its day');

    const ids = orders.map((id) => `'${id}'`).join();
    sql(`update inv."PurchaseOrders" set "RequestedDeliveryDate" = "RequestedDeliveryDate" - 1 where "Id" in (${ids});
         update ntf."Matters" set "Date" = "Date" - 1 where "RecordId" in (${ids})`); // a day passes over both
    await morning(DELIVERY);
    eq((await rows()).map((n) => `${n.titleAr} ${n.isLate} ${n.isUnread}`).join(), 'تأخر توريد أمري شراء true true', 'late, alone');
    eq(await page(), 'true,true true,true', 'the page: late');

    for (const id of orders) await f.receipt(ctx.branch.id, [[ctx.item, 4, 1]], { supplierId: id === orders[0] ? first.id : second.id, purchaseOrderId: id });
    await check();
    eq((await rows()).map((n) => `${n.remaining} ${n.isDone}`).join(), '2 false', 'a part of each: the rest still waits');
    await f.receipt(ctx.branch.id, [[ctx.item, 6, 1]], { supplierId: first.id, purchaseOrderId: orders[0] });
    await waitFor(async () => (await rows())[0].remaining === 1, 'the first is whole', 30000);
    await api('POST', `/api/inventory/purchase-orders/${orders[1]}/close-short`, admin, { reason: 'KPROOF' }, [204]);
    await waitFor(async () => (await rows())[0].isDone, 'the second is closed', 30000);
  });

  await s.proof(7, 'A request to retire reaches who may carry it out, by its number', async () => {
    const people = {};
    for (const [name, label, role] of [
      ['keeper', 'ntfinvkeeper', 'Storekeeper'], ['manager', 'ntfinvmanager', 'InventoryManager'], ['cook', 'ntfinvcook', 'Cook'], ['hr', 'ntfinvhr', 'HR'],
    ]) people[name] = await newUser(admin, label, [role]);
    const request = await retire();
    const text = `طلب تكهين بانتظار التنفيذ | ${request.number}`;
    await waitFor(async () => (await mine(people.keeper.token, RETIREMENT)).length > 0, 'the storekeeper\'s notification', 30000);
    eq(said(await mine(people.keeper.token, RETIREMENT)), text, 'أمين المخزن');
    eq(said(await mine(people.manager.token, RETIREMENT)), text, 'مدير المخزون');
    ok((await mine(admin, RETIREMENT)).some((n) => n.lineAr === request.number), 'مدير النظام');
    for (const who of ['cook', 'hr']) eq((await mine(people[who].token, RETIREMENT)).length, 0, `${who}: nothing`);
    const [row] = await mine(people.keeper.token, RETIREMENT);
    eq(JSON.stringify((await one(people.keeper.token, row.id)).records), JSON.stringify([{ recordId: request.id, nameAr: request.number }]), 'its record is the request');
  });

  await s.proof(8, 'Requests made before one check are one notification, in the right form for 1, 2, 5 and 11', async () => {
    const reader = await newUser(admin, 'ntfinvreader', ['Storekeeper']);
    const texts = ['طلب تكهين بانتظار التنفيذ', 'طلبا تكهين بانتظار التنفيذ', '5 طلبات تكهين بانتظار التنفيذ', '11 طلب تكهين بانتظار التنفيذ'];
    for (const [i, count] of FORMS.entries()) {
      const fresh = await watch(reader, RETIREMENT);
      await inOneCheck(async () => { for (let n = 0; n < count; n += 1) await retire(); });
      await waitFor(async () => (await fresh()).length > 0, texts[i], 30000);
      eq((await fresh()).map((n) => `${n.titleAr} ${n.total}`).join(), `${texts[i]} ${count}`, `${count}`);
    }
  });

  await s.proof(9, '«تم» when a request is carried out, whoever did it, or cancelled', async () => {
    const [reader, other] = [await newUser(admin, 'ntfinvreader', ['Storekeeper']), await newUser(admin, 'ntfinvother', ['Storekeeper'])];
    const requests = await inOneCheck(async () => [await retire(), await retire()]);
    const row = async () => (await mine(reader.token, RETIREMENT))[0];
    await waitFor(async () => (await row())?.remaining === 2, 'both wait', 30000);
    await api('PUT', `/api/inventory/retirement-requests/${requests[0].id}/approve`, other.token, { note: null, disposalMethod: null });
    await waitFor(async () => (await row()).lineAr === 'بقي 1 من 2', 'one is carried out', 30000);
    await api('PUT', `/api/inventory/retirement-requests/${requests[1].id}/cancel`, admin, undefined, [204]); // only who asked for it may
    await waitFor(async () => (await row()).isDone, 'the other is cancelled', 30000);
  });

  await s.proof(10, 'A person who dies or leaves while holding a loan is told, one each, to who may lend: the family, never the person or the device', async () => {
    const people = {};
    for (const [name, label, role] of [
      ['keeper', 'ntfinvkeeper', 'Storekeeper'], ['manager', 'ntfinvmanager', 'InventoryManager'], ['cook', 'ntfinvcook', 'Cook'], ['hr', 'ntfinvhr', 'HR'],
    ]) people[name] = await newUser(admin, label, [role]);
    await check(); // the kind is live: what happens from now on is told
    const home = await family('أسرة المستعير', ['ابن', 'ابنة', 'أخ']);
    const [died, left] = [await lend(home, home.people[0]), await lend(home, home.people[1])];
    await lend(home, null); // lent to the family as a whole
    await inOneCheck(async () => {
      await gone(home, home.people[0], 'Deceased');
      await gone(home, home.people[1], 'Left');
      await gone(home, home.people[2], 'Left'); // holds nothing
    });
    const texts = [`وفاة فرد لديه عهدة | ${home.nameAr}`, `مغادرة فرد لديه عهدة | ${home.nameAr}`].sort().join(' / ');
    await waitFor(async () => (await mine(people.keeper.token, DEPARTED)).length > 0, 'the storekeeper\'s notifications', 30000);
    eq(said(await mine(people.keeper.token, DEPARTED)), texts, 'أمين المخزن');
    eq(said(await mine(people.manager.token, DEPARTED)), texts, 'مدير المخزون');
    eq((await mine(admin, DEPARTED)).filter((n) => n.lineAr === home.nameAr).length, 2, 'مدير النظام');
    for (const who of ['cook', 'hr']) eq((await mine(people[who].token, DEPARTED)).length, 0, `${who}: nothing`);
    for (const [text, loan] of [['وفاة فرد لديه عهدة', died], ['مغادرة فرد لديه عهدة', left]]) {
      const row = (await mine(people.keeper.token, DEPARTED)).find((n) => n.titleAr === text);
      eq(JSON.stringify((await one(people.keeper.token, row.id)).records.map((r) => [r.recordId, r.nameAr])), JSON.stringify([[loan, home.nameAr]]), `${text}: opens the loan`);
    }
  });

  await s.proof(11, 'One recorded as gone and later as dead is told again, on the day of its own', async () => {
    const reader = await newUser(admin, 'ntfinvreader', ['Storekeeper']);
    const home = await family('أسرة من غادر', ['ابن']);
    const loan = await lend(home, home.people[0]);
    const fresh = await watch(reader, DEPARTED);
    await gone(home, home.people[0], 'Left');
    await waitFor(async () => (await fresh()).length === 1, 'gone', 30000);
    sql(`update ntf."Matters" set "Date" = "Date" - 1 where "RecordId" = '${loan}'`); // that was told yesterday
    await gone(home, home.people[0], 'Deceased');
    await waitFor(async () => (await fresh()).length === 2, 'dead', 30000);
    eq((await fresh()).map((n) => n.titleAr).sort().join(' / '), ['مغادرة فرد لديه عهدة', 'وفاة فرد لديه عهدة'].sort().join(' / '), 'the two');
    ok((await fresh()).every((n) => !n.isDone && n.isUnread), 'the first is not «تم»: there is nothing to do in it');
  });

  return s.results;
}
