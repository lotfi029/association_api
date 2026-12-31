// Web push (association_docs#306): what a device receives. The proof plays the device, and the stack's false push server the one of the
// browser's maker, so it needs a stack. Shared helpers: pushlib.mjs, ntflib.mjs.
//   1  the web learns the key with the preferences
//   2  a device is off until its person turns it on; then the trial push comes at once
//   3  a new notification is one push on each device its employee turned on, and on no other; it holds the title only
//   4  a kind that only informs, and a kind the person turned off, are no push
//   5  only the push servers of the four companies are accepted; the log names the host of any other, and no address or key
//   6  a redirect is not followed
//   7  a push server that is slow holds up neither the bell nor another device's push
//   8  with no key on the server nothing about push shows, every call is refused, and the bell works
// The last one starts the stack's API again, with no key and then with it (`stack.sh push`), so this runner comes last in a prove: the
// proofs that count lines of the API's log cannot run after it.
import { randomBytes, randomUUID } from 'node:crypto';
import { apiLogCount } from './finlib.mjs';
import { api, eq, ok, suite, userToken, waitFor } from './lib.mjs';
import { LIST, check, mine, morning, restart } from './ntflib.mjs';
import { DEVICES, answers, deviceOf, gets, newDevice, received, register, titles, turn } from './pushlib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

employeeNames({
  ntfpushkey: 'طاه له مفتاح', ntfpushtrial: 'طاه يجرب الإشعار',
  ntfpushtwo: 'أمين له جهازان', ntfpushone: 'أمين له جهاز', ntfpushoff: 'أمين لم يفعل', ntfpushcook: 'طاه لا يشتري',
  ntfpushinform: 'أمين طلب الشراء', ntfpushkindoff: 'أمين أوقف نوعًا',
  ntfpushhost: 'طاه بعنوان غريب', ntfpushredirect: 'طاه يحال جهازه',
  ntfpushslow: 'أمين جهازه بطيء', ntfpushquick: 'أمين جهازه سريع', ntfpushnokey: 'أمين بلا مفتاح',
});

const [LOW_STOCK, RECEIVED, EXCEPTION, OWN_EXCEPTION] = [11, 16, 37, 40];

export default async function ntfpush(f) {
  const s = suite('ntfpush', { sameDay: true });
  const { admin } = f.tokens;
  const keyOf = async (token) => (await api('GET', '/api/employees/me/preferences', token)).pushKey;

  let made = 0;
  /** Items that fall below «حد الطلب» in one save: 20 - 15 = 5, below 10. That is kind 11, for whoever may order. */
  const low = async (...names) => {
    const items = [];
    for (const what of names) {
      const nameAr = `KPROOF-${what} ${f.tag}-${(made += 1)}`;
      const { id } = await api('POST', '/api/inventory/items', admin, {
        code: null, nameAr, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
      });
      items.push({ id, nameAr });
    }
    await f.receipt(f.ids.main, items.map((i) => [i.id, 20, 1]));
    for (const i of items) await api('PUT', `/api/inventory/items/${i.id}/reorder-levels`, admin, { warehouseId: f.ids.main, minQty: 10 });
    await f.familyIssue(f.ids.beneficiary, items.map((i) => [i.id, 15]));
    return items;
  };

  await s.proof(1, 'The web learns the key with the preferences', async () => {
    const cook = await newUser(admin, 'ntfpushkey', ['Cook']);
    const key = await keyOf(cook.token);
    ok(typeof key === 'string', 'there is a key');
    const point = Buffer.from(key, 'base64url');
    eq(`${point.length} ${point[0]}`, '65 4', 'a public key as a browser asks for it');
    eq(await keyOf(admin), key, 'the same for everyone');
  });

  await s.proof(2, 'Turned on, the device gets the trial push at once, and only then', async () => {
    const cook = await newUser(admin, 'ntfpushtrial', ['Cook']);
    const device = newDevice();
    eq((await register(cook.token, device)).isOn, false, 'a new device is off');
    eq((await received(device)).length, 0, 'and gets nothing');

    const pressed = Date.now();
    await turn(cook.token, device, true);
    const [trial] = await gets(device, 1, 'the trial push');
    ok(Date.now() - pressed < 5000, 'at once');
    eq(trial.payload.title, 'الإشعارات تعمل على هذا الجهاز.', 'its text');
    eq(Object.keys(trial.payload).sort().join(), 'notificationId,tag,title', 'and nothing beside it');
    eq(trial.payload.notificationId, null, 'it opens no notification');
    eq(`${trial.headers['content-encoding']} ${trial.headers.authorization.split('k=')[1]}`, `aes128gcm ${await keyOf(cook.token)}`, 'sealed, and sent with our key');

    eq((await register(cook.token, device)).isOn, true, 'the page learns at its next start that it is on');
    await turn(cook.token, device, true);
    await gets(device, 1, 'on already: no second trial');
    await turn(cook.token, device, false);
    eq((await register(cook.token, device)).isOn, false, 'and off again');
  });

  await s.proof(3, 'A new notification is one push on each device its employee turned on, and on no other', async () => {
    const [two, one, off] = [
      await newUser(admin, 'ntfpushtwo', ['Storekeeper']), await newUser(admin, 'ntfpushone', ['Storekeeper']), await newUser(admin, 'ntfpushoff', ['Storekeeper']),
    ];
    const cook = await newUser(admin, 'ntfpushcook', ['Cook']);
    const on = [[two, await deviceOf(two)], [two, await deviceOf(two)], [one, await deviceOf(one)]];
    const [thirdOfTwo, ofOff, ofCook] = [newDevice(), newDevice(), await deviceOf(cook)];
    await register(two.token, thirdOfTwo);
    await register(off.token, ofOff);

    for (const [names, title] of [[['أرز'], 'صنف تحت حد الطلب'], [['سكر', 'زيت'], 'صنفان تحت حد الطلب']]) {
      const had = (await received(on[0][1])).length;
      await low(...names);
      for (const [person, device] of on) {
        const push = (await gets(device, had + 1, title)).at(-1);
        const [row] = await mine(person.token, LOW_STOCK);
        eq(row.titleAr, title, 'the notification in the list');
        // The whole message: no name, number, amount or health data can be beside these three.
        eq(JSON.stringify(push.payload), JSON.stringify({ title, tag: row.id, notificationId: row.id }), 'the message');
      }
    }
    await check();
    eq((await received(thirdOfTwo)).length, 0, 'a device they did not turn on');
    eq((await received(ofOff)).length, 0, 'a colleague who turned nothing on');
    eq((await mine(off.token, LOW_STOCK)).length, 2, 'who has it in the bell all the same');
    await gets(ofCook, 1, 'who may not order: the trial, and nothing more');
  });

  await s.proof(4, 'A kind that only informs, and a kind the person turned off, are no push', async () => {
    const [buyer, stopped] = [await newUser(admin, 'ntfpushinform', ['Storekeeper']), await newUser(admin, 'ntfpushkindoff', ['Storekeeper'])];
    const inThreeDays = new Date(Date.now() + 3 * 86400_000).toISOString();
    await api('POST', `/api/employees/${buyer.id}/permissions/grant`, admin, { permission: 'Finance.Loans.View', reason: 'KPROOF', expiresAt: inThreeDays }, [204]);
    buyer.token = await userToken(admin, buyer);
    const [ofBuyer, ofStopped] = [await deviceOf(buyer), await deviceOf(stopped)];

    // 16: their own order is received. 40: their own exception ends soon.
    const [item] = await low('عدس');
    await gets(ofBuyer, 2, 'the low item, which waits for an action');
    await gets(ofStopped, 2, 'and the colleague\'s');
    const order = (await api('POST', '/api/inventory/purchase-orders', buyer.token, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF' })).id;
    await api('POST', `/api/inventory/purchase-orders/${order}/lines`, buyer.token, { productId: item.id, quantity: 5, notes: null });
    await api('PUT', `/api/inventory/purchase-orders/${order}/send`, buyer.token, undefined, [204]);
    await f.receipt(f.ids.main, [[item.id, 5, 1]], { purchaseOrderId: order });
    await morning(EXCEPTION, OWN_EXCEPTION);
    await waitFor(async () => (await mine(buyer.token, RECEIVED, OWN_EXCEPTION)).length === 2, 'both are in the bell', 30000);

    await api('PUT', `${LIST}/kinds/${LOW_STOCK}`, stopped.token, { isOn: false }, [204]);
    await low('بن');
    await gets(ofBuyer, 3, 'only the second low item came after the first');
    eq((await titles(ofBuyer)).join(' / '), 'الإشعارات تعمل على هذا الجهاز. / صنف تحت حد الطلب / صنف تحت حد الطلب', 'what the device showed');
    await gets(ofStopped, 2, 'and nothing of the kind they turned off');
  });

  await s.proof(5, 'Only the push servers of the four companies are accepted, by https; any other is refused, and its host logged', async () => {
    const cook = await newUser(admin, 'ntfpushhost', ['Cook']);
    const asks = (endpoint, keys = {}) => {
      const device = newDevice();
      return attempt('PUT', `${DEVICES}/${device.number}`, cook.token, { ...device.subscription(), endpoint, ...keys });
    };
    const path = randomUUID();
    for (const host of ['fcm.googleapis.com', 'web.push.apple.com', 'updates.push.services.mozilla.com', 'wns2-par02p.notify.windows.com']) {
      eq((await asks(`https://${host}/${path}`)).status, 200, host);
    }
    const foreign = `kproof-${randomUUID()}.example`;
    for (const endpoint of [
      `https://${foreign}/${path}`, `https://fcm.googleapis.com.${foreign}/${path}`, `https://fcm.googleapis.com@${foreign}/${path}`,
      `http://fcm.googleapis.com/${path}`, `https://fcm.googleapis.com:8443/${path}`, `https://notfcm.googleapis.com/${path}`,
      `https://127.0.0.1/${path}`, `http://backend:8080/${path}`, `http://push:8081/${path}`, `file:///${path}`, path,
    ]) {
      const r = await asks(endpoint);
      eq(`${r.status} ${r.code}`, '400 Push.AddressRefused', endpoint);
    }
    const secret = randomBytes(12).toString('hex');
    eq((await asks(`https://fcm.googleapis.com/${path}`, { auth: secret })).status, 400, 'a key that is none');
    eq((await asks(null)).status, 400, 'no address');

    await waitFor(() => apiLogCount(foreign) >= 1, 'the host in the log', 10000);
    eq(apiLogCount(path), 0, 'the rest of an address');
    eq(apiLogCount(secret), 0, 'a key');
  });

  await s.proof(6, 'A redirect is not followed', async () => {
    const cook = await newUser(admin, 'ntfpushredirect', ['Cook']);
    const [device, target] = [newDevice(), newDevice()];
    await register(cook.token, device);
    await answers(device, { status: 302, headers: { location: target.endpoint } });
    await turn(cook.token, device, true);
    await gets(device, 1, 'asked once');
    eq((await received(target)).length, 0, 'where it points to');
  });

  await s.proof(7, 'A push server that is slow holds up neither the bell nor another device\'s push', async () => {
    const [slow, quick] = [await newUser(admin, 'ntfpushslow', ['Storekeeper']), await newUser(admin, 'ntfpushquick', ['Storekeeper'])];
    const [held, second, free] = [await deviceOf(slow), await deviceOf(slow), await deviceOf(quick)];
    for (const device of [held, second]) await answers(device, { status: 201, delayMs: 9000 });
    const [item] = await low('ملح');
    await waitFor(async () => (await received(held)).length + (await received(second)).length > 2, 'a push that the server holds', 30000);
    const since = Date.now();
    await gets(free, 2, 'the colleague\'s push');
    ok(Date.now() - since < 4000, `the colleague's push did not wait: ${Date.now() - since} ms`);
    eq((await mine(quick.token, LOW_STOCK))[0].lineAr, item.nameAr, 'the bell');
    const [next] = await low('كمون');
    await waitFor(async () => (await mine(quick.token, LOW_STOCK))[0].lineAr === next.nameAr, 'the next check', 8000);
    ok(Date.now() - since < 9000, 'while the server still holds the first');
  });

  await s.proof(8, 'With no key on the server nothing about push shows, every call is refused, and the bell works', async () => {
    const keeper = await newUser(admin, 'ntfpushnokey', ['Storekeeper']);
    const device = await deviceOf(keeper);
    try {
      restart('push', 'off');
      const seen = await api('GET', '/api/employees/me/preferences', keeper.token);
      eq(`${'pushKey' in seen} ${seen.notificationsBell}`, 'false true', 'no key for the web, and the bell');
      const calls = [['', device.subscription()], ['', {}], ['/on', { isOn: true }], ['/on', { isOn: false }]];
      for (const [path, body] of calls) {
        const r = await attempt('PUT', `${DEVICES}/${device.number}${path}`, keeper.token, body);
        eq(`${r.status} ${r.code}`, '404 Push.Off', `${path} ${Object.keys(body)}`);
      }
      const [item] = await low('فلفل');
      await waitFor(async () => (await mine(keeper.token, LOW_STOCK)).some((n) => n.lineAr === item.nameAr), 'the bell', 30000);
    } finally {
      restart('push', 'on');
    }
    eq(typeof await keyOf(keeper.token), 'string', 'the key is back');
    eq((await register(keeper.token, device)).isOn, true, 'and what the person chose');
    await low('شاي');
    await gets(device, 2, 'only what is new since then');
  });

  return s.results;
}
