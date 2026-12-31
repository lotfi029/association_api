// The notification center (association_docs#292). A proof makes the matter as a user would, waits for the check and reads the
// list as each person. Every person and item is fresh per run (KPROOF), so a notification a person has is about this proof only.
// Kind 11, «صنف تحت حد الطلب» (#293):
//   1  who receives it: the storekeeper, someone with an exception for the permission to order, «مدير النظام»; not one who was
//      denied it (or what it needs), not one without it, not one who is suspended
//   2  several items in one check are one notification, with the right text
//   3  the unread number, opening one, and marking read, for that person only
//   4  part of it finished, all of it finished, and low again soon after
//   5  filters and pages
//   6  a permission lost and given back
//   7  the flag the web shows the new bell by
// 20-39, the morning kinds: ntf-morning.mjs
// 40 on: what happens after «تم» (ntf-after.mjs)
import { api, eq, login, ok, sleep, suite, tempPassword, userToken, waitFor } from './lib.mjs';
import ntfAfter from './ntf-after.mjs';
import { ntfMorning } from './ntf-morning.mjs';
import { attempt, newUser } from './rvlib.mjs';

const ORDER = 'Inventory.PurchaseOrders.Manage';
const LIST = '/api/notifications';
const LOW_STOCK = 11;
const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';

const list = (token, query = '') => api('GET', `${LIST}${query}`, token);
const mine = async (token, kind = LOW_STOCK) => (await list(token)).items.filter((n) => n.kind === kind);

export default async function ntf(f) {
  const s = suite('ntf', { sameDay: true });
  const { admin } = f.tokens;
  let made = 0;

  /** A fresh item with 20 in the main warehouse and «حد الطلب» 10: not low yet. */
  const stocked = async (name) => {
    made += 1;
    const id = (await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr: `KPROOF-${name} ${f.tag}-${made}`, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
    })).id;
    return { id, nameAr: `KPROOF-${name} ${f.tag}-${made}` };
  };
  const stock = async (items) => {
    await f.receipt(f.ids.main, items.map((i) => [i.id, 20, 1]));
    for (const i of items) await api('PUT', `/api/inventory/items/${i.id}/reorder-levels`, admin, { warehouseId: f.ids.main, minQty: 10 });
  };
  /** One document takes 15 of each item: all of them fall to 5 in the same save. */
  const fall = (items) => f.familyIssue(f.ids.beneficiary, items.map((i) => [i.id, 15]));
  /** Gives or denies one permission. It ends the person's sessions, so they sign in again. */
  const exception = async (person, way, permission) => {
    await api('POST', `/api/employees/${person.id}/permissions/${way}`, admin, { permission, reason: 'KPROOF', expiresAt: null }, [204]);
    person.token = await userToken(admin, person);
  };
  /** A suspension takes the sign-in away: it is given again, with a password they never had. */
  const signInAgain = async (person) => {
    const [first, chosen] = [tempPassword(), tempPassword()];
    await api('POST', `/api/employees/${person.id}/access/grant`, admin, { initialPassword: first });
    await api('POST', '/api/auth/change-password', (await login(person.userName, first)).data.accessToken, { currentPassword: first, newPassword: chosen }, [204]);
    return (await login(person.userName, chosen)).data.accessToken;
  };

  await s.proof(1, 'A low item reaches everyone who may order it, and nobody else', async () => {
    const keeper = await newUser(admin, 'ntfkeeper', ['Storekeeper']);
    const given = await newUser(admin, 'ntfgiven');
    await exception(given, 'grant', ORDER);
    const denied = await newUser(admin, 'ntfdenied', ['Storekeeper']);
    await exception(denied, 'deny', ORDER);
    const deniedView = await newUser(admin, 'ntfdeniedview', ['Storekeeper']); // ordering needs seeing the orders
    await exception(deniedView, 'deny', 'Inventory.PurchaseOrders.View');
    const cook = await newUser(admin, 'ntfcook', ['Cook']);
    const suspended = await newUser(admin, 'ntfsuspended', ['Storekeeper']);
    await api('PUT', `/api/employees/${suspended.id}/status`, admin, { newStatus: 'Suspended', terminationDate: null }, [204]);

    const item = await stocked('أرز');
    await stock([item]);
    await fall([item]);
    await waitFor(async () => (await mine(keeper.token)).length > 0, 'the storekeeper\'s notification', 30000);

    const got = await mine(keeper.token);
    eq(got.length, 1, 'the storekeeper has one');
    eq(`${got[0].titleAr} | ${got[0].lineAr}`, `صنف تحت حد الطلب | ${item.nameAr}`, 'its text and the item');
    eq((await mine(given.token)).length, 1, 'someone with an exception for it');
    ok((await mine(admin)).some((n) => n.lineAr === item.nameAr), 'مدير النظام');
    for (const [who, person] of [['denied ordering', denied], ['denied what ordering needs', deniedView], ['a cook', cook]]) {
      eq((await list(person.token)).items.length, 0, `${who}: nothing`);
    }
    await api('PUT', `/api/employees/${suspended.id}/status`, admin, { newStatus: 'Active', terminationDate: null }, [204]);
    eq((await list(await signInAgain(suspended))).items.length, 0, 'suspended when it was told: nothing');
  });

  // One storekeeper reads all the texts: what the others have is proof 1's.
  await s.proof(2, 'Items that fall in one save are one notification, in the right form for 1, 2, 5 and 11', async () => {
    const reader = await newUser(admin, 'ntfreader', ['Storekeeper']);
    for (const [names, title, line] of [
      [['أرز'], 'صنف تحت حد الطلب', ([a]) => a],
      [['سكر', 'أرز'], 'صنفان تحت حد الطلب', ([sugar, rice]) => `${rice}، ${sugar}`],
      [['سكر', 'أرز', 'عدس', 'بن', 'شاي'], '5 أصناف تحت حد الطلب', (n) => `${n[1]}، ${n[3]} +3`],
      [['سكر', 'أرز', 'عدس', 'بن', 'شاي', 'ملح', 'فول', 'زيت', 'كمون', 'دقيق', 'لوبيا'], '11 صنفًا تحت حد الطلب', (n) => `${n[1]}، ${n[3]} +9`],
    ]) {
      const had = new Set((await mine(reader.token)).map((n) => n.id));
      const items = [];
      for (const name of names) items.push(await stocked(name));
      await stock(items);
      await fall(items);
      const fresh = async () => (await mine(reader.token)).filter((n) => !had.has(n.id));
      await waitFor(async () => (await fresh()).length > 0, title, 30000);
      const got = await fresh();
      eq(got.length, 1, `${names.length}: one notification`);
      eq(got[0].titleAr, title, 'its text');
      eq(got[0].lineAr, line(items.map((i) => i.nameAr)), 'the line names two');
      eq(`${got[0].remaining}/${got[0].total} ${got[0].module}`, `${names.length}/${names.length} inventory`, 'how many wait, and where');
    }
  });

  await s.proof(3, 'Reading is each person\'s own', async () => {
    const [one, other] = [await newUser(admin, 'ntfone', ['Storekeeper']), await newUser(admin, 'ntfother', ['Storekeeper'])];
    const cook = await newUser(admin, 'ntfoutsider', ['Cook']);
    const unread = async (person) => (await api('GET', `${LIST}/unread-count`, person.token)).unread;
    const low = async (name) => {
      const item = await stocked(name);
      await stock([item]);
      const before = await unread(other);
      await fall([item]);
      await waitFor(async () => (await unread(other)) > before, 'the notification', 30000);
      return item;
    };
    eq(`${await unread(one)} ${await unread(other)}`, '0 0', 'nothing before');
    const item = await low('أرز');
    eq(`${await unread(one)} ${await unread(other)} ${await unread(cook)}`, '1 1 0', 'one each');

    const [row] = await mine(one.token);
    eq(row.isUnread, true, 'unread');
    const opened = await api('GET', `${LIST}/${row.id}`, one.token);
    eq(`${opened.titleAr} ${opened.kind} ${opened.total}`, `صنف تحت حد الطلب ${LOW_STOCK} 1`, 'the one');
    eq(JSON.stringify(opened.records), JSON.stringify([{ recordId: item.id, nameAr: item.nameAr }]), 'its record, by name');
    eq(await unread(one), 1, 'asking for it does not mark it');

    await api('PUT', `${LIST}/${row.id}/read`, one.token, undefined, [204]);
    eq(`${await unread(one)} ${await unread(other)}`, '0 1', 'read by one only');
    eq((await mine(one.token))[0].isUnread, false, 'read');
    eq((await mine(one.token))[0].isDone, false, 'and still waiting');

    for (const person of [other, cook]) {
      for (const [method, path] of [['GET', ''], ['PUT', '/read']]) {
        const r = await attempt(method, `${LIST}/${row.id}${path}`, person.token);
        eq(`${r.status} ${r.code}`, '404 Notification.NotFound', 'another person\'s');
      }
    }

    await low('سكر');
    await low('زيت');
    eq(`${await unread(one)} ${await unread(other)}`, '2 3', 'two more');
    await api('PUT', `${LIST}/read`, other.token, undefined, [204]);
    eq(`${await unread(one)} ${await unread(other)}`, '2 0', 'all of one person\'s');
  });

  await s.proof(4, 'Part of it finished: «بقي 2 من 5». All of it: «تم». Ordering finishes nothing', async () => {
    const reader = await newUser(admin, 'ntfpart', ['Storekeeper']);
    const row = async () => (await mine(reader.token))[0];
    const items = [];
    for (const name of ['سكر', 'أرز', 'عدس', 'بن', 'شاي']) items.push(await stocked(name));
    const [sugar, rice, ...rest] = items;
    await stock(items);
    await fall(items);
    await waitFor(async () => (await row())?.total === 5, 'the notification of five', 30000);

    await f.receipt(f.ids.main, rest.map((i) => [i.id, 5, 1])); // 5 + 5 = 10: back at the limit
    await waitFor(async () => (await row()).remaining === 2, 'three back at the limit', 30000);
    const part = await row();
    eq(`${part.titleAr} | ${part.lineAr} | ${part.isDone} ${part.isUnread}`, '5 أصناف تحت حد الطلب | بقي 2 من 5 | false true', 'part of it');
    const left = (await api('GET', `${LIST}/${part.id}`, reader.token));
    eq(left.records.map((r) => r.nameAr).join(), `${rice.nameAr},${sugar.nameAr}`, 'the two that remain');
    eq(left.total, 5, 'of five');

    const order = (await api('POST', '/api/inventory/purchase-orders', reader.token, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF' })).id;
    for (const i of [sugar, rice]) await api('POST', `/api/inventory/purchase-orders/${order}/lines`, reader.token, { productId: i.id, quantity: 50, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${order}/send`, reader.token, undefined, [204]);
    await sleep(3000); // a check after the save, and some
    eq(`${(await row()).remaining} ${(await row()).isDone}`, '2 false', 'ordered, and still waiting');

    await f.receipt(f.ids.main, [sugar, rice].map((i) => [i.id, 50, 1]), { purchaseOrderId: order });
    await waitFor(async () => (await row()).isDone, '«تم»', 30000);
    const done = await row();
    eq(`${done.remaining}/${done.total} ${done.isUnread} | ${done.lineAr}`, `0/5 false | ${rice.nameAr}، ${items[3].nameAr} +3`, 'nothing waits, and it is not unread');
    eq((await api('GET', `${LIST}/${done.id}`, reader.token)).records.length, 0, 'no record remains');
    // The order was the reader's own, so they are told that it was received (kind 16, association_docs#297): that is the one unread.
    const unread = (await list(reader.token)).items.filter((n) => n.isUnread);
    eq(unread.map((n) => n.kind).join(), '16', 'the finished one is not unread; the receipt of their own order is');
    eq((await api('GET', `${LIST}/unread-count`, reader.token)).unread, unread.length, 'and the number says the same');

    await f.familyIssue(f.ids.beneficiary, [[rice.id, 50]]);
    await waitFor(async () => !(await row()).isDone, 'low again', 30000);
    eq((await mine(reader.token)).map((n) => `${n.id} ${n.lineAr}`).join(), `${done.id} بقي 1 من 5`, 'soon after «تم»: the same one waits again');
  });

  await s.proof(5, 'The filters, the modules and the pages', async () => {
    const reader = await newUser(admin, 'ntffilter', ['Storekeeper']);
    const ids = async (query) => (await list(reader.token, query)).items.map((n) => n.lineAr);
    const items = [];
    for (const name of ['أرز', 'سكر', 'زيت']) {
      const item = await stocked(name);
      await stock([item]);
      await fall([item]);
      items.push(item);
      await waitFor(async () => (await ids('')).length === items.length, name, 30000);
    }
    const [rice, sugar, oil] = items.map((i) => i.nameAr);
    await f.receipt(f.ids.main, [[items[0].id, 50, 1]]);
    await waitFor(async () => (await list(reader.token)).items.at(-1).isDone, 'the rice is finished', 30000);
    await api('PUT', `${LIST}/${(await list(reader.token)).items[1].id}/read`, reader.token, undefined, [204]);

    eq(await ids('').then(String), `${oil},${sugar},${rice}`, 'newest first');
    eq(await ids('?unread=true').then(String), oil, 'unread: neither the opened one nor the finished one');
    eq(await ids('?waiting=true').then(String), `${oil},${sugar}`, 'waiting for an action');
    eq(await ids('?module=inventory').then(String), `${oil},${sugar},${rice}`, 'its module');
    eq((await ids('?module=kitchen')).length, 0, 'another module');
    eq(String((await list(reader.token, '?module=kitchen')).modules), 'inventory', 'the modules they have, whatever the filter');

    const page = async (n) => {
      const res = await fetch(`${API_URL}${LIST}?page=${n}&pageSize=2`, { headers: { Authorization: `Bearer ${reader.token}` } });
      return `${(await res.json()).items.map((r) => r.lineAr)} of ${res.headers.get('x-total-count')}`;
    };
    eq(await page(0), `${oil},${sugar} of 3`, 'the first page');
    eq(await page(1), `${rice} of 3`, 'the second');
    const bad = await attempt('GET', `${LIST}?page=0&pageSize=501`, reader.token);
    eq(bad.status, 400, 'a page of 501');
  });

  await s.proof(6, 'Who loses the permission no longer sees it, and sees it again when it is back', async () => {
    const reader = await newUser(admin, 'ntflost', ['Storekeeper']);
    const item = await stocked('أرز');
    await stock([item]);
    await fall([item]);
    await waitFor(async () => (await mine(reader.token)).length === 1, 'the notification', 30000);
    const [{ id }] = await mine(reader.token);

    await exception(reader, 'deny', ORDER);
    const hidden = await list(reader.token);
    eq(`${hidden.items.length} ${hidden.modules.length} ${(await api('GET', `${LIST}/unread-count`, reader.token)).unread}`, '0 0 0', 'no row, no module, no number');
    eq((await attempt('GET', `${LIST}/${id}`, reader.token)).status, 404, 'nor by its id');

    await api('DELETE', `/api/employees/${reader.id}/permissions/${ORDER}`, admin, undefined, [204]);
    reader.token = await userToken(admin, reader);
    eq((await mine(reader.token)).map((n) => `${n.id} ${n.isUnread}`).join(), `${id} true`, 'the same one, still unread');
  });

  await s.proof(7, 'The web is told once, after the sign-in, that the new bell is open', async () => {
    const cook = await newUser(admin, 'ntfbell', ['Cook']);
    for (const [who, token] of [['مدير النظام', admin], ['a cook', cook.token]]) {
      eq((await api('GET', '/api/employees/me/preferences', token)).notificationsBell, true, who);
    }
  });

  await ntfMorning(f, s);
  await ntfAfter(f, s, { stocked, stock, fall, exception, mine });

  return s.results;
}
