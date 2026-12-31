// Web push (association_docs#306): what a device receives. The proof plays the device, and the stack's false push server the one of the
// browser's maker, so it needs a stack. Shared helpers: pushlib.mjs, ntflib.mjs.
//   1  the web learns the key with the preferences
//   2  a device is off until its person turns it on; then the trial push comes at once
//   3  a new notification is one push on each device its employee turned on, and on no other; it holds the title only
//   4  a kind that only informs, and a kind the person turned off, are no push
//   5  only the push servers of the four companies are accepted; the log names the host of any other, and no address or key
//   6  a redirect is not followed
//   7  a push server that is slow holds up neither the bell nor another device's push
//   8  from 22:00 to 8:00 nothing is sent, and the bell has it at once
//   9  at 8:00 one push for each person: how many, or the one notification itself; none without what is read or solved
//   10 the morning's number in the right Arabic form
//   11 a server that was down at 8:00 sends it when it is back, once, and never after 22:00
//   12 the text of every kind that is pushed; 33 to 37 say less than in the bell
//   13 with no key on the server nothing about push shows, every call is refused, and the bell works
// 8 to 11 start the stack's API again with other hours (`stack.sh hours`), because a proof runs at any time of the day: it is night when the
// hours say so. The day begins when the last check is moved a day back in the database (`dayBegins`). 13 starts it with no key and then
// with it. So this runner comes last in a prove: the proofs that count lines of the API's log cannot run after it.
import { randomBytes, randomUUID } from 'node:crypto';
import { apiLogCount } from './finlib.mjs';
import { api, eq, ok, secondsOfToday, sleep, sql, suite, userToken, waitFor } from './lib.mjs';
import { LIST, check, dayBegins, list, mine, morning, restart } from './ntflib.mjs';
import { DEVICES, answers, deviceOf, getEach, gets, newDevice, received, register, titles, turn, turnAllOff } from './pushlib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

employeeNames({
  ntfpushkey: 'طاه له مفتاح', ntfpushtrial: 'طاه يجرب الإشعار',
  ntfpushtwo: 'أمين له جهازان', ntfpushone: 'أمين له جهاز', ntfpushoff: 'أمين لم يفعل', ntfpushcook: 'طاه لا يشتري',
  ntfpushinform: 'أمين طلب الشراء', ntfpushkindoff: 'أمين أوقف نوعًا',
  ntfpushhost: 'طاه بعنوان غريب', ntfpushredirect: 'طاه يحال جهازه',
  ntfpushslow: 'أمين جهازه بطيء', ntfpushquick: 'أمين جهازه سريع', ntfpushnight: 'أمين في الليل', ntfpushmorning: 'أمين يصبح', ntfpushsingle: 'أمين له واحد', ntfpushread: 'أمين قرأ ليلًا',
  ntfpushinformed: 'طاه ينتهي استثناؤه', ntfpushmany: 'أمين كثير الإشعارات', ntfpushsource: 'أمين النصوص', ntfpushtexts: 'أمين يقرأ النصوص', ntfpushdown: 'أمين عند التوقف', ntfpushnokey: 'أمين بلا مفتاح',
});

const [LOW_STOCK, RECEIVED, EXCEPTION, OWN_EXCEPTION] = [11, 16, 37, 40];

/** The text of every kind that is pushed, for one record: the kind, the text (association_docs#292, #306), the stage (1 before, 2 on the day,
 *  3 late) and the days. 33 to 37 say less on a locked screen than in the bell. No other number stands in a text than the days, and how many. */
const TEXTS = [
  [1, 'موعد دفع كفيل خلال 3 أيام', 1, 3],
  [1, 'تأخر دفع كفيل', 3],
  [2, 'كفالة بانتظار الصرف'],
  [3, 'قرب انتهاء كفالة', 1],
  [3, 'انتهاء كفالة اليوم', 2],
  [4, 'مبلغ من كفيل بانتظار التأكيد'],
  [5, 'أمر صرف بانتظار الإكمال'],
  [6, 'احتياج بلا كفالة'],
  [7, 'احتياج متاح للتسليم'],
  [8, 'احتياج مالي بانتظار الصرف'],
  [9, 'اقتراب موعد احتياج', 1],
  [9, 'تأخر تلبية احتياج', 3],
  [10, 'بحث اجتماعي بانتظار الإكمال'],
  [11, 'صنف تحت حد الطلب'],
  [12, 'تحويل في الطريق بانتظار الاستلام'],
  [13, 'موعد إرجاع إعارة خلال 7 أيام', 1, 7],
  [13, 'تأخر إرجاع إعارة', 3],
  [14, 'إعارة مفتوحة بانتظار المتابعة'],
  [15, 'موعد توريد أمر شراء اليوم', 2],
  [15, 'تأخر توريد أمر شراء', 3],
  [17, 'طلب تكهين بانتظار التنفيذ'],
  [19, 'قرب انتهاء صلاحية دفعة وجبات'],
  [21, 'بند إنتاج بلا مواد كافية'],
  [22, 'بند إنتاج بانتظار بدء الإنتاج'],
  [23, 'بند إنتاج بانتظار إنهاء الإنتاج'],
  [24, 'مواد متبقية من بند إنتاج لم تُرجع'],
  [25, 'أمر شراء للمطبخ بانتظار التأكيد'],
  [26, 'أمر شراء للمطبخ بانتظار الاستلام'],
  [27, 'إذن صرف وجبات بانتظار الصرف'],
  [28, 'إلغاء أو نقص في شراء مواد بند إنتاج'],
  [29, 'استحقاق قسط خلال 3 أيام', 1, 3],
  [29, 'تأخر سداد قسط', 3],
  [30, 'موعد متابعة مستفيد اليوم'],
  [31, 'حركة تلقائية بانتظار الترحيل أو المراجعة'],
  [32, 'حساب بلا مراجعة منذ 30 يومًا', 0, 30],
  [38, 'كلمة مرورك تنتهي خلال 7 أيام', 0, 7],
  [39, 'مسودة لك بانتظار الإكمال'],
];
const [FUND, ACCOUNTS] = ['صندوق يحتاج مراجعة', 'حسابات موظفين تحتاج متابعة'];
/** The kind, its text on a locked screen, and in the bell for one record and for two. */
const GENERAL_TEXTS = [
  [33, FUND, 'صندوق برصيد سالب', 'صندوقان برصيد سالب'],
  [34, ACCOUNTS, 'حساب موظف بانتظار فك القفل', 'حسابا موظفين بانتظار فك القفل'],
  [35, ACCOUNTS, 'حساب دخول بلا دور', 'حسابا دخول بلا دور'],
  [36, ACCOUNTS, 'حساب دخول بكلمة مرور مؤقتة', 'حسابا دخول بكلمة مرور مؤقتة'],
  [37, ACCOUNTS, 'قرب انتهاء استثناء صلاحية', 'قرب انتهاء استثناءي صلاحية'],
];
/** The kinds that only inform, which are never pushed. */
const ONLY_INFORM = [16, 18, 20, 40];

/** The stack's hours as they are after `stack.sh up`: always day. */
const DAY = ['0', '24'];
/** Hours that make it night now: after the evening, and before the morning. The last hour of the day can't be before a morning. */
const nights = () => {
  const hour = 23 - Math.floor(secondsOfToday() / 3600);
  return [['after 22:00', ['0', String(hour)]], ...(hour < 23 ? [['before 8:00', ['23', '24']]] : [])];
};

/** `fn` at night, and then it is day again. */
async function night(fn, hours = nights().at(-1)[1]) {
  try {
    restart('hours', ...hours);
    return await fn();
  } finally {
    restart('hours', ...DAY);
  }
}

/** The notification `times` more, to the same person at the same time and about the same records; `as` changes columns of the copies. */
const copies = (id, times, as = {}) => sql(`
  with made as (
    insert into ntf."Notifications" ("Id", "EmployeeId", "Kind", "Stage", "Days", "Text", "SentAtUtc")
    select gen_random_uuid(), ${as.EmployeeId ? `'${as.EmployeeId}'` : '"EmployeeId"'}, ${as.Kind ?? '"Kind"'}, ${as.Stage ?? '"Stage"'}, ${as.Days ?? '"Days"'}, "Text", "SentAtUtc"
    from ntf."Notifications", generate_series(1, ${times}) where "Id" = '${id}' returning "Id")
  insert into ntf."NotificationMatters" ("NotificationId", "MatterId")
  select made."Id", l."MatterId" from made, ntf."NotificationMatters" l where l."NotificationId" = '${id}'`);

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
    // Every storekeeper's device gets what the next runs make low too, and eight slow ones at once would hold up all of them.
    for (const device of [held, second]) await answers(device, { status: 201 });
  });

  await s.proof(8, 'From 22:00 to 8:00 nothing is sent, and the bell has it at once', async () => {
    const keeper = await newUser(admin, 'ntfpushnight', ['Storekeeper']);
    const device = await deviceOf(keeper);
    for (const [when, hours] of nights()) {
      await night(async () => {
        const [item] = await low('هيل');
        await waitFor(async () => (await mine(keeper.token, LOW_STOCK))[0]?.lineAr === item.nameAr, `${when}: the bell`, 10000);
        await check();
        await gets(device, 1, `${when}: the trial of the day, and nothing more`);
        await gets(await deviceOf(keeper), 1, `${when}: the trial comes at any hour, for the person has just asked for it`);
      }, hours);
    }
  });

  await s.proof(9, 'At 8:00 each person gets one push for the whole morning, without what is read or solved', async () => {
    const keepers = ['ntfpushmorning', 'ntfpushsingle', 'ntfpushread', 'ntfpushinformed'];
    const [both, single, read, informed] = [
      await newUser(admin, keepers[0], ['Storekeeper', 'HR']), await newUser(admin, keepers[1], ['Storekeeper']),
      await newUser(admin, keepers[2], ['Storekeeper']), await newUser(admin, keepers[3], ['Cook']),
    ];
    const ofBoth = [await deviceOf(both), await deviceOf(both)];
    const [ofSingle, ofRead, ofInformed] = [await deviceOf(single), await deviceOf(read), await deviceOf(informed)];
    const [stays] = await night(async () => {
      const [solved] = await low('كركم');
      await waitFor(async () => (await mine(single.token, LOW_STOCK)).length === 1, 'the first', 30000);
      await f.receipt(f.ids.main, [[solved.id, 20, 1]]);
      await waitFor(async () => (await mine(single.token, LOW_STOCK))[0].isDone, '«تم» before the morning', 30000);
      const left = await low('زعفران');
      await waitFor(async () => (await mine(read.token, LOW_STOCK)).length === 2, 'the second', 30000);
      const inThreeDays = new Date(Date.now() + 3 * 86400_000).toISOString();
      await api('POST', `/api/employees/${informed.id}/permissions/grant`, admin, { permission: 'Finance.Loans.View', reason: 'KPROOF', expiresAt: inThreeDays }, [204]);
      informed.token = await userToken(admin, informed);
      return left;
    });
    await api('PUT', `${LIST}/${(await mine(read.token, LOW_STOCK))[0].id}/read`, read.token, undefined, [204]);
    await dayBegins(EXCEPTION, OWN_EXCEPTION);

    for (const device of ofBoth) {
      const { payload } = (await gets(device, 2, 'the trial and the morning')).at(-1);
      eq(`${payload.title} ${payload.notificationId}`, 'لديك إشعاران جديدان null', 'one that came at night and one of the morning: their number, and it opens the list');
      eq(Object.keys(payload).sort().join(), 'notificationId,tag,title', 'and nothing beside it');
    }
    const [row] = await mine(single.token, LOW_STOCK);
    eq(row.lineAr, stays.nameAr, 'the one that is left');
    eq(JSON.stringify((await gets(ofSingle, 2, 'with one')).at(-1).payload), JSON.stringify({ title: 'صنف تحت حد الطلب', tag: row.id, notificationId: row.id }), 'it is that notification');
    await gets(ofRead, 1, 'who read it, and whose other is solved: nothing');
    eq((await mine(informed.token, OWN_EXCEPTION)).length, 1, 'their own exception, in the bell');
    await gets(ofInformed, 1, 'who has only what informs: nothing');

    await low('حلبة');
    eq((await gets(ofSingle, 3, 'the day goes on')).at(-1).payload.title, 'صنف تحت حد الطلب', 'one push for each again');
  });

  await s.proof(10, 'The morning says how many in the right form', async () => {
    const forms = [
      [3, 'لديك 3 إشعارات جديدة'], [5, 'لديك 5 إشعارات جديدة'], [10, 'لديك 10 إشعارات جديدة'], [11, 'لديك 11 إشعارًا جديدًا'],
      [99, 'لديك 99 إشعارًا جديدًا'], [100, 'لديك 100 إشعار جديد'], [103, 'لديك 103 إشعارات جديدة'], [111, 'لديك 111 إشعارًا جديدًا'],
    ];
    const people = [];
    for (const form of forms) {
      const person = await newUser(admin, 'ntfpushmany', ['Storekeeper']);
      people.push([person, await deviceOf(person), ...form]);
    }
    await low('ينسون');
    await getEach(people.map(([, device]) => [device, 2]), 'the first, by day');
    for (const [person, , count] of people) {
      // As if they had been told so often: the same notification again, about the same item, which waits still.
      const [{ id }] = await mine(person.token, LOW_STOCK);
      copies(id, count - 1);
      eq((await mine(person.token, LOW_STOCK)).length, count, 'in the bell');
    }
    await dayBegins();
    const mornings = await getEach(people.map(([, device]) => [device, 3]), 'the morning');
    people.forEach(([, , count, text], i) => eq(mornings[i].at(-1).payload.title, text, `${count}`));
  });

  await s.proof(11, 'When the server was down at 8:00 the push goes when it is back, once, and never after 22:00', async () => {
    const keeper = await newUser(admin, 'ntfpushdown', ['Storekeeper']);
    const [device, held] = [await deviceOf(keeper), await deviceOf(keeper)];
    await answers(held, { status: 201, delayMs: 9000 });
    await low('قرفة');
    await gets(device, 2, 'by day');
    await waitFor(async () => (await received(held)).length === 2, 'a push that the server holds', 30000);
    const stopped = Date.now();
    await night(async () => {
      // The server went down while it sent this one, and it is evening when it is back.
      sql(`update ntf."Pushes" set "UntilUtc" = now() where "EmployeeId" = '${keeper.id}' and "EndedAtUtc" is null`);
      await answers(held, { status: 201 });
      await dayBegins();
      await sleep(Math.max(0, stopped + 35_000 - Date.now())); // a push that was not finished is taken again after 30 seconds
      await gets(await deviceOf(keeper), 1, 'a trial, so that the loop looks');
      await gets(device, 2, 'back after 22:00: no morning push');
      await gets(held, 2, 'nor what the day had left over');
    }, nights()[0][1]);
    await dayBegins();
    const [row] = await mine(keeper.token, LOW_STOCK);
    for (const d of [device, held]) eq((await gets(d, 3, 'back by day')).at(-1).payload.notificationId, row.id, 'the push of the morning');
    await check();
    restart('hours', ...DAY);
    await check();
    for (const d of [device, held]) await gets(d, 3, 'once, also when the server starts again');
  });

  await s.proof(12, 'The text of every kind that is pushed: no name, number or amount, and less of a fund and of accounts than in the bell', async () => {
    const offered = (await api('GET', `${LIST}/kinds`, admin)).map((k) => k.kind);
    const known = new Set([...TEXTS, ...GENERAL_TEXTS].map(([kind]) => kind));
    eq(offered.filter((kind) => !known.has(kind) && !ONLY_INFORM.includes(kind)).join(), '', 'kinds with no text here');
    eq(known.size, 36, 'every kind that waits for an action');

    // A notification takes its text from its kind and stage, so copies of two real ones, about one record and about two, stand in for each kind.
    const source = await newUser(admin, 'ntfpushsource', ['Storekeeper']);
    const base = {};
    for (const [count, names] of [[1, ['نعناع']], [2, ['شمر', 'كراوية']]]) {
      await low(...names);
      await waitFor(async () => (base[count] = (await mine(source.token, LOW_STOCK)).find((n) => n.total === count)?.id), `one about ${count}`, 30000);
    }
    const cases = [
      ...TEXTS.map(([kind, text, stage = 0, days = 'null']) => ({ kind, stage, days, count: 1, pushed: text, bell: text })),
      ...GENERAL_TEXTS.flatMap(([kind, pushed, ...bell]) => bell.map((text, i) => ({ kind, stage: 0, days: 'null', count: i + 1, pushed, bell: text }))),
    ];
    const people = [];
    for (let i = 0; i < 10; i += 1) {
      const person = await newUser(admin, 'ntfpushtexts', ['Storekeeper']);
      people.push({ person, device: await deviceOf(person) });
    }
    const wrong = [];
    for (let had = 1; cases.length > 0; had += 1) {
      const round = cases.splice(0, people.length).map((c, i) => ({ ...c, ...people[i] }));
      for (const c of round) copies(base[c.count], 1, { EmployeeId: c.person.id, Kind: c.kind, Stage: c.stage, Days: c.days });
      await dayBegins();
      const got = await getEach(round.map((c) => [c.device, had + 1]), `the kinds ${round.map((c) => c.kind)}`);
      for (const [i, c] of round.entries()) {
        const { payload } = got[i].at(-1);
        const [row] = await list(c.person.token, '?unread=true').then((l) => l.items);
        if (payload.title !== c.pushed) wrong.push(`${c.kind} pushed: ${payload.title}`);
        if (row.titleAr !== c.bell) wrong.push(`${c.kind} in the bell: ${row.titleAr}`);
        eq(JSON.stringify([payload.tag, payload.notificationId, Object.keys(payload).length]), JSON.stringify([row.id, row.id, 3]), `kind ${c.kind}: nothing beside the title`);
        await api('PUT', `${LIST}/${row.id}/read`, c.person.token, undefined, [204]);
      }
    }
    eq(wrong.join(' / '), '', 'texts that differ');
  });

  await s.proof(13, 'With no key on the server nothing about push shows, every call is refused, and the bell works', async () => {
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

  await turnAllOff();
  return s.results;
}
