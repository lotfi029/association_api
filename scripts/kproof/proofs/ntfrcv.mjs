// The notification center (association_docs#292), ticket 297: who may act, more narrowly, and a kind that only informs, shown by kind 16:
// a received purchase order tells the person who made it, and nobody else.
//   1  received in full: the text, the order it opens, who is told and who is not; it asks nothing and never says «تم»
//   2  received in part, and then the rest: two notifications, each keeping its own text
//   3  a receipt that is a draft, or cancelled, and an order closed short, say nothing; nor does an order that nobody made
//   4  when its source leaves it out nothing changes for the reader, and it is deleted 90 days after it was sent
//   5  what was received before the kind was live is told to nobody
//   6  the number, which every open page asks for each minute, takes a bounded number of SQL commands (association_docs#304)
// Who may act by a fund or a department is proved by the tickets whose kinds have one (302, 303); the rule itself is one expression, in
// tests/Notifications.Domain.Tests/WhoMayActTests.cs.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
import { readFileSync } from 'node:fs';
import { api, eq, log, ok, sleep, sql, suite, waitFor } from './lib.mjs';
import { LIST, betweenChecks, check, list, mine, one, said, unread } from './ntflib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

const RECEIVED = 16;

employeeNames({ ntfmaker: 'صاحب أمر الشراء', ntfcolleague: 'زميل صاحب الأمر', ntfmakercook: 'طاه بلا أوامر' });

export default async function ntfrcv(f) {
  const s = suite('ntfrcv', { sameDay: true });
  const { admin } = f.tokens;
  const supplier = `KPROOF-مورد ${f.tag}`;
  let item;

  /** A sent order of `quantity`, made by this person: { id, number }. */
  const order = async (person, quantity = 10) => {
    item ??= (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: `KPROOF-صنف الاستلام ${f.tag}`, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
    })).id;
    const { id } = await api('POST', '/api/inventory/purchase-orders', person.token, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF' });
    await api('POST', `/api/inventory/purchase-orders/${id}/lines`, person.token, { productId: item, quantity, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${id}/send`, person.token, undefined, [204]);
    return { id, number: (await api('GET', `/api/inventory/purchase-orders/${id}`, person.token)).number };
  };
  /** «مدير النظام» receives this much of it: the receipt's id. */
  const receive = (of, quantity, opts = {}) => f.receipt(f.ids.main, [[item, quantity, 1]], { purchaseOrderId: of.id, ...opts });
  const told = (person, count) => waitFor(async () => (await mine(person.token, RECEIVED)).length === count, `${count} told`, 30000);
  const line = (of) => `${of.number} · ${supplier}`;

  await s.proof(1, 'An order received in full tells the person who made it, and nobody else', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    const others = [await newUser(admin, 'ntfcolleague', ['Storekeeper']), await newUser(admin, 'ntfmakercook', ['Cook']), { token: admin }];
    const made = await order(maker);
    const [had] = [await unread(maker.token)];
    const receipt = await receive(made, 10);
    await told(maker, 1);

    const [row] = await mine(maker.token, RECEIVED);
    eq(`${row.titleAr} | ${row.lineAr}`, `تم استلام أمر الشراء | ${line(made)}`, 'its text, the order and the supplier');
    eq(`${row.module} ${row.total} ${row.isUnread} ${row.isDone} ${row.isLate}`, 'inventory 1 true false false', 'one, unread');
    eq(await unread(maker.token), had + 1, 'the number');
    for (const person of others) eq((await mine(person.token, RECEIVED)).filter((n) => n.lineAr === line(made)).length, 0, 'not another person, nor «مدير النظام»');

    const opened = await one(maker.token, row.id);
    eq(JSON.stringify(opened.records), JSON.stringify([{ recordId: made.id, nameAr: line(made) }]), 'it opens the order, not the receipt');
    eq(sql(`select count(*) from ntf."Matters" where "RecordId" = '${receipt}'`), 1, 'the matter is the receipt');
    const ids = async (query) => (await list(maker.token, query)).items.filter((n) => n.kind === RECEIVED).length;
    eq(`${await ids('?waiting=true')} ${await ids('?unread=true')} ${await ids('?module=inventory')}`, '0 1 1', 'nothing waits in it; it is unread; its module');

    await api('PUT', `${LIST}/${row.id}/read`, maker.token, undefined, [204]);
    const [read] = await mine(maker.token, RECEIVED);
    eq(`${read.isUnread} ${read.isDone} ${await ids('?unread=true')} ${await unread(maker.token)}`, `false false 0 ${had}`, 'read, and never «تم»');
  });

  await s.proof(2, 'Received in part, then the rest: two notifications, and the first keeps its text', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    const [made, other] = [await order(maker), await order(maker, 5)];
    await receive(made, 4);
    await told(maker, 1);
    eq(said(await mine(maker.token, RECEIVED)), `تم استلام جزء من أمر الشراء | ${line(made)}`, 'a part');
    await receive(made, 6);
    await told(maker, 2);
    eq((await mine(maker.token, RECEIVED)).map((n) => n.titleAr).join(), 'تم استلام أمر الشراء,تم استلام جزء من أمر الشراء', 'the rest on top; the first as it was');

    const third = await order(maker, 5);
    await Promise.all([receive(other, 5), receive(third, 5)]);
    await told(maker, 4);
    await check();
    eq((await mine(maker.token, RECEIVED)).map((n) => n.total).join(), '1,1,1,1', 'two orders at once are one each');
  });

  await s.proof(3, 'A draft, a cancelled receipt, an order closed short and an order that nobody made say nothing', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    await receive(await order(maker), 3, { confirm: false });
    await check();
    await check();
    eq((await mine(maker.token, RECEIVED)).length, 0, 'a draft');

    const made = await order(maker);
    const part = await receive(made, 4);
    await told(maker, 1);
    const [row] = await mine(maker.token, RECEIVED);
    await api('POST', `/api/inventory/purchase-receipts/${part}/cancel`, admin, { reason: 'KPROOF' });
    await check();
    await check();
    const after = async () => (await mine(maker.token, RECEIVED)).map((n) => `${n.id} ${n.titleAr} ${n.isUnread} ${n.isDone}`).join();
    eq(await after(), `${row.id} تم استلام جزء من أمر الشراء true false`, 'the cancellation tells nothing, and what was told stays');

    await receive(made, 2);
    await told(maker, 2);
    await api('POST', `/api/inventory/purchase-orders/${made.id}/close-short`, admin, { reason: 'KPROOF' });
    await check();
    await check();
    eq((await mine(maker.token, RECEIVED)).map((n) => n.titleAr).join(), 'تم استلام جزء من أمر الشراء,تم استلام جزء من أمر الشراء', 'closed short: nothing more, and never in full');

    // As the kitchen's automatic purchase is stored: with no maker.
    const nobodys = await order(maker);
    sql(`update inv."PurchaseOrders" set "CreatedByEmployeeId" = null where "Id" = '${nobodys.id}'`);
    const receipt = await receive(nobodys, 10);
    await check();
    await check();
    eq(sql(`select count(*) from ntf."Matters" where "RecordId" = '${receipt}'`), 0, 'an order that nobody made');
  });

  await s.proof(4, 'When its source leaves it out nothing changes for the reader; it is deleted 90 days after it was sent', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    const made = await order(maker);
    const receipt = await receive(made, 10);
    await told(maker, 1);
    const state = async () => JSON.stringify([await mine(maker.token, RECEIVED), await one(maker.token, (await mine(maker.token, RECEIVED))[0].id), await unread(maker.token)]);
    const before = await state();
    const solved = () => sql(`select count(*) from ntf."Matters" where "RecordId" = '${receipt}' and "SolvedAtUtc" is not null`);

    sql(`update inv."StockDocuments" set "SubmittedAtUtc" = "SubmittedAtUtc" - interval '31 days' where "Id" = '${receipt}'`);
    await waitFor(() => solved() === '1', 'the matter ends', 30000);
    eq(await state(), before, 'the same row, still unread, with its order');

    const days = (n) => sql(`update ntf."Notifications" set "SentAtUtc" = now() - interval '${n}' where "EmployeeId" = '${maker.id}';
      update ntf."CheckState" set "LastDeletionOn" = "LastDeletionOn" - 1`);
    const deleted = () => waitFor(() => sql(`select count(*) from ntf."CheckState" where "LastDeletionOn" = (now() at time zone 'Africa/Cairo')::date`) === '1', 'the deletion', 30000);
    days('89 days 23 hours');
    await deleted();
    eq((await mine(maker.token, RECEIVED)).length, 1, 'kept until then');
    const { id } = (await mine(maker.token, RECEIVED))[0];
    sql(`update ntf."Matters" set "SolvedAtUtc" = now() - interval '90 days' where "RecordId" = '${receipt}'`);
    days('90 days');
    await waitFor(async () => (await mine(maker.token, RECEIVED)).length === 0, 'the deletion', 30000);
    eq((await attempt('GET', `${LIST}/${id}`, maker.token)).status, 404, 'nor by its address');
    eq(sql(`select count(*) from ntf."Matters" where "RecordId" = '${receipt}'`), 0, 'and its matter with it');
  });

  await s.proof(5, 'What was received before the kind was live is told to nobody', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    const [before, after] = [await order(maker), await order(maker)];
    const receipt = await receive(before, 10);
    await told(maker, 1);
    // As on the day the kind arrives: this receipt is there, and the kind was never answered. Nothing is deleted: what was told becomes the
    // past of a record that is gone, and the row of the kind's first answer gets a number that no kind has.
    betweenChecks(`update ntf."Matters" set "RecordId" = gen_random_uuid(), "SolvedAtUtc" = now() where "RecordId" = '${receipt}';
      update ntf."KindStarts" set "Kind" = (select least(min("Kind"), 0) from ntf."KindStarts") - "Kind" where "Kind" = ${RECEIVED}`);
    await waitFor(() => sql(`select count(*) from ntf."KindStarts" where "Kind" = ${RECEIVED}`) === '1', 'its first answer', 30000);
    eq((await mine(maker.token, RECEIVED)).length, 1, 'the one from before is not told: what they had is all there is');
    await receive(after, 10);
    await told(maker, 2);
    eq(said((await mine(maker.token, RECEIVED)).slice(0, 1)), `تم استلام أمر الشراء | ${line(after)}`, 'the next one alone');
  });

  await s.proof(6, 'The number, asked for by every open page each minute, takes a bounded number of SQL commands', async () => {
    const maker = await newUser(admin, 'ntfmaker', ['Storekeeper']);
    await receive(await order(maker), 10);
    await told(maker, 1);
    const sent = () => readFileSync(process.env.AMS_API_LOG, 'utf8').split('Executed DbCommand').length - 1;
    const counts = [];
    // The fewest of several: a check, or another person's page, adds commands of its own.
    for (let i = 0; i < 12; i += 1) {
      const before = sent();
      await unread(maker.token);
      await sleep(300);
      counts.push(sent() - before);
    }
    const fewest = Math.min(...counts);
    log(`  ${counts.join(' ')} commands`);
    ok(fewest > 0 && fewest <= 12, `who asks, what they hold and reach, and the number (${fewest})`);
  });

  return s.results;
}
