// What happens to a notification after «تم» (association_docs#295), shown by kind 11. Part of the runner `ntf`, whose helpers it is given.
//  40  low again within 24 hours: the same notification waits again, read stays read, and nobody new is told
//  41  low again after 24 hours: a new one, and the old one stays finished
//  42  a new holder gets only what comes from then on
//  43  what ended 90 days ago is deleted, once a day; what waits stays; the record is not touched
// A solved time is moved back in the database, as other proofs move dates.
import { api, eq, sql, waitFor } from './lib.mjs';
import { attempt, newUser } from './rvlib.mjs';

const ORDER = 'Inventory.PurchaseOrders.Manage';
const LIST = '/api/notifications';

export default async function ntfAfter(f, s, { stocked, stock, fall, exception, mine }) {
  const { admin } = f.tokens;
  const unread = async (person) => (await api('GET', `${LIST}/unread-count`, person.token)).unread;
  const restock = (items) => f.receipt(f.ids.main, items.map((i) => [i.id, 15, 1])); // 5 + 15 = 20: where `stock` left it
  /** An item that fell and was told to `person`. `finish` puts it back above its limit: «تم». */
  const told = async (person, name) => {
    const item = await stocked(name);
    await stock([item]);
    await fall([item]);
    const row = async () => (await mine(person.token)).find((n) => n.lineAr === item.nameAr);
    await waitFor(row, 'the notification', 30000);
    return { ...item, finish: async () => { await restock([item]); await waitFor(async () => (await row()).isDone, '«تم»', 30000); } };
  };
  const solvedAgo = (item, ago) =>
    sql(`update ntf."Matters" set "SolvedAtUtc" = now() - interval '${ago}' where "RecordId" = '${item.id}' and "SolvedAtUtc" is not null`);

  await s.proof(40, 'Low again within 24 hours: the same notification, read stays read, and nobody new is told', async () => {
    const [opened, unopened] = [await newUser(admin, 'ntfopened', ['Storekeeper']), await newUser(admin, 'ntfunopened', ['Storekeeper'])];
    const item = await told(opened, 'أرز');
    const [first] = await mine(opened.token);
    const [second] = await mine(unopened.token);
    await api('PUT', `${LIST}/${first.id}/read`, opened.token, undefined, [204]);
    await item.finish();
    const late = await newUser(admin, 'ntflate', ['Storekeeper']);

    solvedAgo(item, '23 hours 55 minutes');
    await fall([item]);
    await waitFor(async () => !(await mine(opened.token))[0].isDone, 'it waits again', 30000);

    const state = async (person) => (await mine(person.token)).map((n) => `${n.id} ${n.sentAtUtc} ${n.remaining}/${n.total} ${n.isUnread}`).join();
    eq(await state(opened), `${first.id} ${first.sentAtUtc} 1/1 false`, 'the same one, still read');
    eq(await state(unopened), `${second.id} ${second.sentAtUtc} 1/1 true`, 'the same one, still unread');
    eq(`${await unread(opened)} ${await unread(unopened)}`, '0 1', 'the number');
    eq((await mine(late.token)).length, 0, 'someone who came after it');
  });

  await s.proof(41, 'Low again after 24 hours: a new notification, unread', async () => {
    const reader = await newUser(admin, 'ntfagain', ['Storekeeper']);
    const item = await told(reader, 'سكر');
    const [old] = await mine(reader.token);
    await api('PUT', `${LIST}/${old.id}/read`, reader.token, undefined, [204]);
    await item.finish();

    solvedAgo(item, '24 hours');
    await fall([item]);
    await waitFor(async () => (await mine(reader.token)).length === 2, 'the new one', 30000);

    const [now, before] = await mine(reader.token);
    eq(`${now.titleAr} | ${now.lineAr} | ${now.isUnread} ${now.isDone}`, `صنف تحت حد الطلب | ${item.nameAr} | true false`, 'the new one');
    eq(`${before.id} ${before.isDone}`, `${old.id} true`, 'the old one stays finished');
  });

  await s.proof(42, 'A new holder gets only what comes from then on', async () => {
    const [keeper, holder] = [await newUser(admin, 'ntfwitness', ['Storekeeper']), await newUser(admin, 'ntfholder')];
    const [before, after] = [await stocked('عدس'), await stocked('زيت')];
    await stock([before, after]);
    await fall([before]);
    await waitFor(async () => (await mine(keeper.token)).length === 1, 'the first, to the storekeeper', 30000);

    await exception(holder, 'grant', ORDER);
    eq(`${(await mine(holder.token)).length} ${await unread(holder)}`, '0 0', 'nothing of what fell before');
    await fall([after]);
    await waitFor(async () => (await mine(holder.token)).length > 0, 'the next one', 30000);
    eq((await mine(holder.token)).map((n) => n.lineAr).join(), after.nameAr, 'the next one, and it alone');
  });

  await s.proof(43, 'What ended 90 days ago is deleted, once a day. What waits stays, and so do the records', async () => {
    const [reader, other] = [await newUser(admin, 'ntfkept', ['Storekeeper']), await newUser(admin, 'ntfkeptother', ['Storekeeper'])];
    const ended = await told(reader, 'أرز');
    await ended.finish();
    const lately = await told(reader, 'سكر');
    await lately.finish();
    const five = [];
    for (const name of ['عدس', 'بن', 'شاي', 'زيت', 'ملح']) five.push(await stocked(name));
    await stock(five);
    await fall(five);
    const rowOf = async (person, total) => (await mine(person.token)).find((n) => n.total === total);
    await waitFor(() => rowOf(reader, 5), 'the notification of five', 30000);
    await restock(five.slice(0, 3));
    await waitFor(async () => (await rowOf(reader, 5)).remaining === 2, 'three of the five are finished', 30000);

    const gone = (await mine(reader.token)).find((n) => n.lineAr === ended.nameAr);
    const record = async () => JSON.stringify([
      await api('GET', `/api/inventory/items/${ended.id}`, admin),
      sql(`select "WarehouseId", "ActualQty" from inv."StockBalances" where "ItemId" = '${ended.id}'`),
      sql(`select count(*) from inv."StockLedgerEntries" where "ItemId" = '${ended.id}'`),
    ]);
    const recordBefore = await record();
    solvedAgo(ended, '90 days');
    solvedAgo(lately, '89 days 23 hours');
    for (const i of five) solvedAgo(i, '200 days');
    sql(`update ntf."Notifications" set "SentAtUtc" = now() - interval '201 days' where "EmployeeId" in ('${reader.id}', '${other.id}')`);

    const runs = () => sql('select "LastRunAtUtc" from ntf."CheckState"');
    const lastRun = runs();
    await waitFor(() => runs() !== lastRun, 'a check', 30000);
    eq((await mine(reader.token)).length, 3, 'today\'s deletion is done: nothing goes before tomorrow');

    sql('update ntf."CheckState" set "LastDeletionOn" = "LastDeletionOn" - 1');
    await waitFor(async () => (await mine(reader.token)).length === 2, 'the deletion', 30000);
    for (const person of [reader, other]) {
      const left = (await mine(person.token)).map((n) => `${n.total === 5 ? 'five' : n.lineAr} ${n.isDone}`).sort().join();
      eq(left, ['five false', `${lately.nameAr} true`].sort().join(), 'the one that waits, and the one that ended lately');
      eq((await rowOf(person, 5)).lineAr, 'بقي 2 من 5', 'with every record it was sent with');
      eq(await unread(person), 1, 'the number');
    }
    eq((await attempt('GET', `${LIST}/${gone.id}`, reader.token)).status, 404, 'nor by its address');
    eq(sql(`select count(*) from ntf."Matters" where "RecordId" = '${ended.id}'`), 0, 'its matter goes with it');
    eq(await record(), recordBefore, 'the item, its stock and its movements are as they were');
  });
}
