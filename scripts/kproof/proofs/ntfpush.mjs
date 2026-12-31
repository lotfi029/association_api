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
//   13 when another employee signs in on the device, the earlier one gets nothing there until they are back
//   14 an address that the browser renewed is taken over at the next start, with no second push
//   15 the sign-out button pauses the device, until the same person signs in there again
//   16 checked again before sending: a push that waits reaches nobody who lost the sign-in, the permission or the device, turned it off, or is done
//   17 a changed or reset password stops every device of the person, until they sign in again on each
//   18 30 days without a sign-in stop a device
//   19 another role alone stops nothing
//   20 the morning counts nothing that the person lost since, or turned off
//   21 what ended 90 days ago is deleted, once a day: devices and pushes
//   22 the push server keeps an undelivered push until the evening of its day, and each push has a mark of its own
//   23 404 and 410 remove the address; what the person chose works again when the page starts there with a new one
//   24 400, 401, 403 and 413 end the push, keep the device and log an error
//   25 429, 5xx and no answer are tried again: after a minute, or when the push server says, never after the evening
//   26 the fifth try is the last
//   27 not tried again when it is solved or read, or the person left
//   28 a server that stops in the middle loses no push; one sent twice has the same mark
//   29 the deploy check's line: sent, refused, and for devices that are gone
//   30 the log of the whole run holds no address, key or text
//   31 an address goes from one number to another: one push, and what each person chose under either number is kept
//   32 «تفعيل» pressed many times at once is one trial push
//   33 with no key on the server nothing about push shows, every call is refused, and the bell works
// 8 to 11 start the stack's API again with other hours (`stack.sh hours`), because a proof runs at any time of the day: it is night when the
// hours say so. The day begins when the last check is moved a day back in the database (`dayBegins`). 28 stops and starts it; 33 starts it with no key and then
// with it. So this runner comes last in a prove: the proofs that count lines of the API's log cannot run after it.
import { randomBytes, randomUUID } from 'node:crypto';
import { apiLogCount } from './finlib.mjs';
import { api, eq, fail, kproofPassword, login, ok, secondsOfToday, sleep, sql, suite, tempPassword, userToken, waitFor } from './lib.mjs';
import { LIST, apiLog, betweenChecks, check, dayBegins, list, mine, morning, pushPrivateKey, restart, stack } from './ntflib.mjs';
import { DEVICES, answers, deviceOf, deviceSecrets, getEach, gets, newDevice, pause, pushLog, received, register, titles, turn, turnAllOff, turnedOn } from './pushlib.mjs';
import { attempt, employeeNames, giveRole, newUser, roleId } from './rvlib.mjs';

employeeNames({
  ntfpushkey: 'طاه له مفتاح', ntfpushtrial: 'طاه يجرب الإشعار',
  ntfpushtwo: 'أمين له جهازان', ntfpushone: 'أمين له جهاز', ntfpushoff: 'أمين لم يفعل', ntfpushcook: 'طاه لا يشتري',
  ntfpushinform: 'أمين طلب الشراء', ntfpushkindoff: 'أمين أوقف نوعًا',
  ntfpushhost: 'طاه بعنوان غريب', ntfpushredirect: 'طاه يحال جهازه',
  ntfpushslow: 'أمين جهازه بطيء', ntfpushquick: 'أمين جهازه سريع', ntfpushnight: 'أمين في الليل', ntfpushmorning: 'أمين يصبح', ntfpushsingle: 'أمين له واحد', ntfpushread: 'أمين قرأ ليلًا',
  ntfpushinformed: 'طاه ينتهي استثناؤه', ntfpushmany: 'أمين كثير الإشعارات', ntfpushsource: 'أمين النصوص', ntfpushtexts: 'أمين يقرأ النصوص', ntfpushdown: 'أمين عند التوقف', ntfpushnokey: 'أمين بلا مفتاح',
  ntfpushfirst: 'أمين يسبق', ntfpushnext: 'أمين يليه', ntfpushrenewed: 'أمين تجدد عنوانه', ntfpushchanged: 'أمين غيّر كلمته', ntfpushreset: 'أمين أعيدت كلمته', ntfpushkept: 'أمين لم يتغير', ntfpushaway: 'أمين غاب شهرًا', ntfpushrole: 'أمين زاد دوره', ntfpushlost: 'أمين فقد دوره', ntfpushold: 'أمين جهازه قديم', ntfpushwaits: 'أمين ينتظر إشعاره', ntfpushttl: 'أمين ينتهي يومه', ntfpushrefused: 'أمين رُفض جهازه', ntfpushagain: 'أمين يعاد إليه', ntfpushgivenup: 'أمين لا يصله', ntfpushdone: 'أمين أنجز', ntfpushrestart: 'أمين عند الإعادة', ntfpushcounted: 'طاه يُعد', ntfpushlooker: 'طاه يشغّل جهازه', ntfpushgone: 'أمين زال عنوانه', ntfpushpaused: 'أمين خرج بالزر', ntfpushstranger: 'أمين لم يدخل هناك', ntfpushmoved: 'أمين انتقل عنوانه', ntfpushbeside: 'أمين يجاوره', ntfpushtwice: 'طاه يضغط مرارًا',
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

/** Pushes that were sent wait again for an hour, as one does whose sending did not end. By their notifications. */
const waitAgain = (ids) => sql(`update ntf."Pushes" set "EndedAtUtc" = null, "End" = null, "NextTryAtUtc" = now() + interval '1 hour' where "NotificationId" in (${quoted(ids)})`);
/** Their hour is over, for the last of them at last. The loop looks once a minute, and at once for a new push. */
const comeDue = (ids) => sql(ids.map((id, i) => `update ntf."Pushes" set "NextTryAtUtc" = now() - interval '${ids.length - i} seconds' where "NotificationId" = '${id}' and "EndedAtUtc" is null`).join(';'));
/** For so many seconds the loop looks at once for what is due, and not once a minute: somebody turns a device on all the time. */
let busy;
async function looking(seconds) {
  for (const end = Date.now() + seconds * 1000; Date.now() < end; await sleep(1000)) {
    await turn(busy.person.token, busy.device, false);
    await turn(busy.person.token, busy.device, true);
  }
}
const quoted = (ids) => ids.map((id) => `'${id}'`).join(', ');

/** The last sign-in on the device was so long ago: everyone's there, or one person's. */
const signedInAgo = (device, ago, person) => sql(`update ntf."DeviceEmployees" set "LastSignInAtUtc" = now() - interval '${ago}'
  where "DeviceId" = (select "Id" from ntf."Devices" where "Number" = '${device.number}')${person ? ` and "EmployeeId" = '${person.id}'` : ''}`);
/** The first check of another day, which deletes. */
async function deletionDay() {
  betweenChecks('update ntf."CheckState" set "LastDeletionOn" = "LastDeletionOn" - 1');
  await waitFor(() => sql(`select count(*) from ntf."CheckState" where "LastDeletionOn" = (now() at time zone 'Africa/Cairo')::date`) === '1', 'the deletion', 30000);
}

export default async function ntfpush(f) {
  const s = suite('ntfpush', { sameDay: true });
  const { admin } = f.tokens;
  const keyOf = async (token) => (await api('GET', '/api/employees/me/preferences', token)).pushKey;

  const looker = await newUser(admin, 'ntfpushlooker', ['Cook']);
  busy = { person: looker, device: await deviceOf(looker) };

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
        const failing = newDevice();
        await register(keeper.token, failing);
        await answers(failing, { status: 503, times: 1 });
        const before = pushLog().length;
        await turn(keeper.token, failing, true);
        await gets(failing, 1, `${when}: a trial that its server does not take`);
        const said = pushLog().slice(before);
        eq(said.map((l) => `${l.level} ${/given up/.test(l.text)}`).join(), 'fail true', `${when}: it is not tried again at night`);
        await turn(keeper.token, failing, false);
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

  await s.proof(13, 'When another employee signs in on the device, the earlier one gets nothing there until they are back', async () => {
    const [first, next] = [await newUser(admin, 'ntfpushfirst', ['Storekeeper']), await newUser(admin, 'ntfpushnext', ['Storekeeper'])];
    const device = await deviceOf(first);
    eq((await register(next.token, device)).isOn, false, 'the next one: off, whatever the first chose');
    const bells = async (nameAr) => {
      for (const person of [first, next]) await waitFor(async () => (await mine(person.token, LOW_STOCK))[0]?.lineAr === nameAr, 'the bell of both', 30000);
    };
    const [one] = await low('ورد');
    await bells(one.nameAr);
    await gets(device, 1, 'the first one\'s trial, and nothing for either');

    await turn(next.token, device, true);
    turnedOn(next, device);
    await gets(device, 2, 'the next one\'s own trial');
    await low('خزامى');
    eq((await gets(device, 3, 'one push')).at(-1).payload.tag, (await mine(next.token, LOW_STOCK))[0].id, 'it is the next one\'s');

    eq((await register(first.token, device)).isOn, true, 'the first is back: on, and nothing is asked');
    await low('بابونج');
    eq((await gets(device, 4, 'one push again')).at(-1).payload.tag, (await mine(first.token, LOW_STOCK))[0].id, 'it is the first one\'s');
  });

  await s.proof(14, 'An address that the browser renewed is taken over when the page starts, with no second push', async () => {
    const keeper = await newUser(admin, 'ntfpushrenewed', ['Storekeeper']);
    const device = await deviceOf(keeper);
    const before = { ...device };
    device.renew();
    eq((await register(keeper.token, device)).isOn, true, 'still on');
    await low('زنجبيل');
    await gets(device, 1, 'the new address');
    await gets(before, 1, 'the old one: the trial of before');

    // The browser's storage was cleared: another number, and the address it had.
    const cleared = { ...device, number: randomUUID() };
    eq((await register(keeper.token, cleared)).isOn, true, 'the same browser, with another number');
    await low('قرنفل');
    await gets(device, 2, 'one push, not one for each number');
  });

  await s.proof(15, 'The sign-out button pauses the device for the person who left, until they sign in there again', async () => {
    const [keeper, stranger] = [await newUser(admin, 'ntfpushpaused', ['Storekeeper']), await newUser(admin, 'ntfpushstranger', ['Storekeeper'])];
    const [device, other] = [await deviceOf(keeper), await deviceOf(keeper)];
    const r = await attempt('PUT', `${DEVICES}/${device.number}/paused`, stranger.token);
    eq(`${r.status} ${r.code}`, '404 Push.DeviceNotFound', 'someone who never signed in there');
    for (let i = 0; i < 2; i += 1) await pause(keeper.token, device);
    await low('شطة');
    await gets(other, 2, 'their other device, where they did not leave');
    await gets(device, 1, 'the one they left: nothing');
    eq((await register(keeper.token, device)).isOn, true, 'signed in there again: on, and nothing is asked');
    await low('بهار');
    await getEach([[device, 2], [other, 3]], 'both again');
  });

  await s.proof(16, 'Checked again before it is sent: a push that waits reaches nobody it is not for any more', async () => {
    // Each loses it another way while their push waits. The last one keeps everything.
    const [first, second] = ['حبهان', 'مستكة'];
    const cases = {
      'their sign-in was taken away': (p) => api('POST', `/api/employees/${p.id}/access/revoke`, admin, undefined, [204]),
      'they were suspended': (p) => api('PUT', `/api/employees/${p.id}/status`, admin, { newStatus: 'Suspended', terminationDate: null }, [204]),
      'they are locked out': (p) => sql(`update hr."AspNetUsers" set "LockoutEnd" = now() + interval '30 minutes' where "Id" = '${p.id}'`),
      'they lost the permission': async (p) => api('DELETE', `/api/employees/${p.id}/roles/${await roleId(admin, 'Storekeeper')}`, admin, undefined, [204]),
      'they turned the kind off': (p) => api('PUT', `${LIST}/kinds/${LOW_STOCK}`, p.token, { isOn: false }, [204]),
      'they read it': async (p) => api('PUT', `${LIST}/${(await mine(p.token, LOW_STOCK))[0].id}/read`, p.token, undefined, [204]),
      'they turned the device off': (p, device) => turn(p.token, device, false),
      'they left by the button': (p, device) => pause(p.token, device),
      'a colleague signed in there': (p, device) => register(stranger.token, device),
      'it is solved': null,
      'nothing changed': null,
    };
    const stranger = await newUser(admin, 'ntfpushstranger', ['Cook']);
    const people = [];
    for (const [what, change] of Object.entries(cases)) {
      const person = await newUser(admin, 'ntfpushwaits', ['Storekeeper']);
      people.push({ what, change, person, device: await deviceOf(person) });
    }
    const [item] = await low(first);
    await getEach(people.map((p) => [p.device, 2]), 'the first item');
    const solvedOne = people.find((p) => p.what === 'it is solved');
    solvedOne.push = (await mine(solvedOne.person.token, LOW_STOCK))[0].id;
    await low(second);
    await getEach(people.map((p) => [p.device, 3]), 'the second');
    for (const p of people) p.push ??= (await mine(p.person.token, LOW_STOCK))[0].id;

    waitAgain(people.map((p) => p.push));
    for (const p of people) await p.change?.(p.person, p.device);
    await f.receipt(f.ids.main, [[item.id, 20, 1]]);
    await waitFor(async () => (await mine(solvedOne.person.token, LOW_STOCK)).find((n) => n.id === solvedOne.push).isDone, '«تم»', 30000);
    await comeDue(people.map((p) => p.push));

    const kept = people.at(-1);
    await waitFor(async () => (await received(kept.device)).length === 4, 'the push of the one who lost nothing', 90000);
    await sleep(1000);
    eq((await received(kept.device)).at(-1).payload.tag, kept.push, 'the one that waited');
    const wrong = [];
    for (const p of people.slice(0, -1)) if ((await received(p.device)).length !== 3) wrong.push(p.what);
    eq(wrong.join(' / '), '', 'who got one all the same');
  });

  await s.proof(17, 'A changed or reset password stops every device of the person, until they sign in again on each', async () => {
    const [changed, reset, kept] = [
      await newUser(admin, 'ntfpushchanged', ['Storekeeper']), await newUser(admin, 'ntfpushreset', ['Storekeeper']), await newUser(admin, 'ntfpushkept', ['Storekeeper']),
    ];
    const [one, two, ofReset, ofKept] = [await deviceOf(changed), await deviceOf(changed), await deviceOf(reset), await deviceOf(kept)];
    await low('كزبرة');
    await getEach([one, two, ofReset, ofKept].map((d) => [d, 2]), 'before');
    const pushes = [];
    for (const person of [changed, reset, kept]) pushes.push((await mine(person.token, LOW_STOCK))[0].id);
    waitAgain(pushes);
    const newPassword = tempPassword();
    await api('POST', '/api/auth/change-password', changed.token, { currentPassword: kproofPassword(), newPassword }, [204]);
    await api('POST', `/api/employees/${reset.id}/password-reset`, admin, { newPassword: tempPassword() }, [204]);
    comeDue(pushes);
    await waitFor(async () => (await received(ofKept)).length === 3, 'what waited, for the one who changed nothing', 90000);
    await low('حرمل');
    await gets(ofKept, 4, 'a new one, for the same');
    await getEach([one, two, ofReset].map((d) => [d, 2]), 'neither what waited nor a new one');

    changed.token = (await login(changed.userName, newPassword)).data.accessToken;
    eq((await register(changed.token, one)).isOn, true, 'signed in again on one: on, and nothing is asked');
    await low('سماق');
    await gets(one, 3, 'that one');
    await gets(two, 2, 'not the other');
  });

  await s.proof(18, 'A device where its person did not sign in for 30 days gets nothing, until they do', async () => {
    const keeper = await newUser(admin, 'ntfpushaway', ['Storekeeper']);
    const [lately, long] = [await deviceOf(keeper), await deviceOf(keeper)];
    // Their password is older than that, or it would be what stops both.
    sql(`update hr."AspNetUsers" set "PasswordChangedAt" = now() - interval '40 days' where "Id" = '${keeper.id}'`);
    signedInAgo(lately, '29 days 23 hours');
    signedInAgo(long, '30 days');
    await low('دارصيني');
    await gets(lately, 2, 'one day less');
    await gets(long, 1, '30 days: nothing');
    eq((await register(keeper.token, long)).isOn, true, 'back there: on, and nothing is asked');
    await low('خولنجان');
    await getEach([[lately, 3], [long, 2]], 'both');
  });

  await s.proof(19, 'Another role alone stops nothing', async () => {
    const keeper = await newUser(admin, 'ntfpushrole', ['Storekeeper']);
    const device = await deviceOf(keeper);
    await low('محلب');
    await gets(device, 2, 'before');
    const { id } = (await mine(keeper.token, LOW_STOCK))[0];
    waitAgain([id]);
    await giveRole(admin, keeper.id, 'HR');
    comeDue([id]);
    await low('نانخة');
    await gets(device, 4, 'what waited, and a new one, with no new sign-in');
  });

  await s.proof(20, 'The morning counts nothing that the person lost since, or turned off', async () => {
    const [kept, off, lost] = [
      await newUser(admin, 'ntfpushkept', ['Storekeeper']), await newUser(admin, 'ntfpushkindoff', ['Storekeeper']), await newUser(admin, 'ntfpushlost', ['Storekeeper']),
    ];
    const devices = [await deviceOf(kept), await deviceOf(off), await deviceOf(lost)];
    await low('عرقسوس');
    await getEach(devices.map((d) => [d, 2]), 'by day');
    await api('PUT', `${LIST}/kinds/${LOW_STOCK}`, off.token, { isOn: false }, [204]);
    await api('DELETE', `/api/employees/${lost.id}/roles/${await roleId(admin, 'Storekeeper')}`, admin, undefined, [204]);
    await dayBegins();
    await gets(devices[0], 3, 'the morning of the one who kept it');
    await getEach([[devices[1], 2], [devices[2], 2]], 'none for the others');
  });

  await s.proof(21, 'What ended 90 days ago is deleted, once a day: a device 90 days after it stopped, and a push that is done', async () => {
    const [keeper, colleague] = [await newUser(admin, 'ntfpushold', ['Storekeeper']), await newUser(admin, 'ntfpushnext', ['Storekeeper'])];
    const [lately, long, shared] = [await deviceOf(keeper), await deviceOf(keeper), await deviceOf(keeper)];
    await register(colleague.token, shared);
    await low('يانسون نجمي');
    await getEach([[lately, 2], [long, 2]], 'on');
    const { id } = (await mine(keeper.token, LOW_STOCK))[0];
    // It stops 30 days after the last sign-in there, whoever's it was.
    signedInAgo(lately, '119 days 23 hours');
    signedInAgo(long, '120 days');
    signedInAgo(shared, '120 days', keeper);
    // The interface shows no push that is done, so these are counted in the table.
    const left = () => sql(`select count(*) from ntf."Pushes" p join ntf."Devices" d on d."Id" = p."DeviceId" where d."Number" = '${lately.number}'`);
    eq(left(), 2, 'the trial and the notification');
    sql(`update ntf."Pushes" set "EndedAtUtc" = now() - interval '89 days 23 hours' where "NotificationId" = '${id}';
      update ntf."Pushes" set "EndedAtUtc" = now() - interval '90 days' where "What" = 2 and "EmployeeId" = '${keeper.id}'`);
    await deletionDay();
    eq(left(), 1, 'the one that ended 90 days ago is gone');
    // The interface tells a device that is kept by what its person chose there.
    const isOn = async (device) => (await register(keeper.token, device)).isOn;
    eq([await isOn(lately), await isOn(shared), await isOn(long)].join(), 'true,true,false', 'two are kept with the choice; the third is a new device');
    eq((await mine(keeper.token, LOW_STOCK))[0].id, id, 'the notification stays');
  });

  await s.proof(22, 'The push server keeps an undelivered push until the evening of its day and no longer, and knows one sent again by its mark', async () => {
    const keeper = await newUser(admin, 'ntfpushttl', ['Storekeeper']);
    const devices = [await deviceOf(keeper), await deviceOf(keeper)];
    await low('ريحان');
    // The stack's evening is midnight in Cairo.
    const left = secondsOfToday();
    const got = (await getEach(devices.map((d) => [d, 2]), 'the trial and the notification')).flat();
    const { id } = (await mine(keeper.token, LOW_STOCK))[0];
    for (const { payload, headers } of got) {
      const ttl = Number(headers.ttl);
      const until = payload.tag === 'trial' ? Math.min(3600, left) : left;
      ok(ttl <= until + 1 && ttl > until - 60, `${payload.tag}: kept for ${headers.ttl} s, with ${left} s left of the day`);
      ok(/^[A-Za-z0-9_-]{1,32}$/.test(headers.topic), `a mark that the push servers take: ${headers.topic}`);
      ok(![id, keeper.id].some((known) => headers.topic.includes(known.replaceAll('-', '').slice(-12))), 'the mark says nothing');
    }
    eq(new Set(got.map((r) => r.headers.topic)).size, 4, 'each push has a mark of its own');
  });

  await s.proof(23, 'A device whose address is gone (404, 410) gets nothing more, until its page starts again with a new one: what the person chose is kept', async () => {
    const keeper = await newUser(admin, 'ntfpushgone', ['Storekeeper']);
    const [gone, unknown, stays] = [await deviceOf(keeper), await deviceOf(keeper), await deviceOf(keeper)];
    await answers(gone, { status: 410 });
    await answers(unknown, { status: 404 });
    await low('مردقوش');
    await getEach([gone, unknown, stays].map((d) => [d, 2]), 'each is asked once');
    await low('إكليل');
    await getEach([[gone, 2], [unknown, 2], [stays, 3]], 'then only the one that is there');
    for (const device of [gone, unknown]) {
      const before = { ...device };
      device.renew();
      eq((await register(keeper.token, device)).isOn, true, 'back with a new address: on, and nothing is asked');
      await gets(device, 0, 'no second trial');
      await gets(before, 2, 'nothing at the old one');
    }
    await low('زعتر');
    await getEach([[gone, 1], [unknown, 1], [stays, 4]], 'all three');
  });

  /** Devices of `keeper` that were refused, and how many pushes each had then. */
  const refused = [];
  await s.proof(24, 'A refusal (400, 401, 403, 413) ends the push and keeps the device; the log has an error with the host and the status', async () => {
    const keeper = await newUser(admin, 'ntfpushrefused', ['Storekeeper']);
    const statuses = [400, 401, 403, 413];
    const devices = [];
    for (const status of statuses) {
      devices.push(await deviceOf(keeper));
      await answers(devices.at(-1), { status, times: 1 });
    }
    const before = pushLog().length;
    await low('لبان');
    await getEach(devices.map((d) => [d, 2]), 'each is asked once');
    const errors = pushLog().slice(before).filter((l) => l.level === 'fail').map((l) => l.text);
    for (const status of statuses) eq(errors.filter((text) => text.includes('push') && text.includes(String(status))).length, 1, `an error for ${status}`);
    await low('مريمية');
    await getEach(devices.map((d) => [d, 3]), 'the next one goes to all of them');
    refused.push(...devices.map((d) => [d, 3]));
  });

  await s.proof(25, 'Too many, a server that fails and no answer are tried again: after a minute, or when the push server says, but not after the evening', async () => {
    const keeper = await newUser(admin, 'ntfpushagain', ['Storekeeper']);
    const until = Math.ceil(Date.now() / 1000) * 1000 + 25_000;
    // The answer to the first try, and when the second comes: so many seconds after the first, or null for never.
    const cases = [
      ['a server that fails', { status: 503 }, 60],
      ['no answer in 10 seconds', { status: 201, delayMs: 11_000 }, 70],
      ['too many, in 5 seconds', { status: 429, headers: { 'retry-after': '5' } }, 5],
      ['too many, in 80 seconds', { status: 429, headers: { 'retry-after': '80' } }, 80],
      ['too many, at a time', { status: 429, headers: { 'retry-after': new Date(until).toUTCString() } }, (first) => (until - first) / 1000],
      ['a time that is over', { status: 503, headers: { 'retry-after': new Date(until - 3600_000).toUTCString() } }, 60],
      ['the evening is before the next try', { status: 503, delayMs: 5000 }, null],
      ['the server wants more than the day has', { status: 503, headers: { 'retry-after': '90000' } }, null],
    ].map(([what, answer, after]) => ({ what, answer, after }));
    for (const c of cases) {
      c.device = await deviceOf(keeper);
      await answers(c.device, { ...c.answer, times: 1 });
    }
    await low('نعناع');
    await getEach(cases.map((c) => [c.device, 2]), 'the first try');
    sql(`update ntf."Pushes" set "UntilUtc" = now() + interval '30 seconds' where "What" = 1
      and "DeviceId" = (select "Id" from ntf."Devices" where "Number" = '${cases.find((c) => c.what.startsWith('the evening')).device.number}')`);
    await looking(100);

    const wrong = [];
    for (const { what, after, device } of cases) {
      const [, first, second, ...more] = await received(device);
      if (after === null) {
        if (second) wrong.push(`${what}: tried again after ${(second.at - first.at) / 1000} s`);
        continue;
      }
      if (!second || more.length > 0) {
        wrong.push(`${what}: ${more.length + (second ? 2 : 1)} tries`);
        continue;
      }
      const [came, asked] = [(second.at - first.at) / 1000, typeof after === 'function' ? after(first.at) : after];
      if (came < asked - 0.5 || came > asked + 10) wrong.push(`${what}: after ${came} s, not ${asked}`);
      eq(`${second.text} ${second.headers.topic}`, `${first.text} ${first.headers.topic}`, `${what}: the same push with the same mark`);
      ok(Math.abs(Number(first.headers.ttl) - Number(second.headers.ttl) - came) <= 2, `${what}: kept until the same evening`);
    }
    eq(wrong.join(' / '), '', 'the second tries');
    for (const [device, count] of refused) eq((await received(device)).length - count, 1, 'who was refused was asked nothing more than the new one');
  });

  await s.proof(26, 'After the first try and four more it is given up, with an error in the log', async () => {
    const keeper = await newUser(admin, 'ntfpushgivenup', ['Storekeeper']);
    const device = await deviceOf(keeper);
    await answers(device, { status: 500 });
    const before = pushLog().length;
    await low('كراث');
    await gets(device, 2, 'the first try');
    const { id } = (await mine(keeper.token, LOW_STOCK))[0];
    // In the last hour of the day the last wait would pass the evening, and the push would be dropped before its fifth try.
    sql(`update ntf."Pushes" set "UntilUtc" = now() + interval '1 day' where "NotificationId" = '${id}' and "EndedAtUtc" is null`);
    const errors = () => pushLog().slice(before).filter((l) => l.level === 'fail' && l.text.includes('500')).length;
    for (let tries = 2; tries <= 5; tries += 1) {
      eq(errors(), 0, 'no error while it is still tried');
      comeDue([id]);
      await looking(2);
      await gets(device, tries + 1, `try ${tries}`);
    }
    eq(errors(), 1, 'an error');
    comeDue([id]);
    await looking(2);
    await gets(device, 6, 'no sixth try');
    await answers(device, { status: 201 });
    await low('كرفس');
    await gets(device, 7, 'the next one');
  });

  await s.proof(27, 'Not tried again when it is solved, read, or for nobody there any more', async () => {
    const cases = ['it is solved', 'they read it', 'they left by the button', 'nothing changed'].map((what) => ({ what }));
    for (const c of cases) {
      c.person = await newUser(admin, 'ntfpushdone', ['Storekeeper']);
      c.device = await deviceOf(c.person);
    }
    const [solved, read, left, kept] = cases;
    const fails = (c) => answers(c.device, { status: 503, times: 1 });
    const first = async (c) => { c.push = (await mine(c.person.token, LOW_STOCK))[0].id; };

    await fails(solved);
    const [item] = await low('سمسم');
    await getEach(cases.map((c) => [c.device, 2]), 'the first item');
    await first(solved);
    for (const c of [read, left, kept]) await fails(c);
    await low('حبة البركة');
    await getEach(cases.map((c) => [c.device, 3]), 'the second');
    for (const c of [read, left, kept]) await first(c);

    await f.receipt(f.ids.main, [[item.id, 20, 1]]);
    await waitFor(async () => (await mine(solved.person.token, LOW_STOCK)).find((n) => n.id === solved.push).isDone, '«تم»', 30000);
    await api('PUT', `${LIST}/${read.push}/read`, read.person.token, undefined, [204]);
    await pause(left.person.token, left.device);
    comeDue(cases.map((c) => c.push));
    await looking(3);
    eq((await gets(kept.device, 4, 'the one that still waits')).at(-1).payload.tag, kept.push, 'the same again');
    const wrong = [];
    for (const c of [solved, read, left]) if ((await received(c.device)).length !== 3) wrong.push(c.what);
    eq(wrong.join(' / '), '', 'who got it again all the same');
  });

  await s.proof(28, 'A server that stops in the middle loses no push, and one sent twice has the same mark', async () => {
    const keeper = await newUser(admin, 'ntfpushrestart', ['Storekeeper']);
    const [held, waits] = [await deviceOf(keeper), await deviceOf(keeper)];
    await answers(held, { status: 201, delayMs: 60_000, times: 1 });
    await answers(waits, { status: 503, times: 1 });
    const before = pushLog().length;
    await low('شمر');
    await getEach([[held, 2], [waits, 2]], 'the first try');
    restart('hours', ...DAY); // its hours are the same, so it only stops and starts
    eq(pushLog().slice(before).filter((l) => l.text.includes('no answer')).length, 0, 'it stopped before the answer was late');
    await looking(70);
    for (const [device, what] of [[held, 'the push it was sending'], [waits, 'the push that waited for its second try']]) {
      const [, first, second] = await gets(device, 3, `${what}, once more`);
      eq(`${second.text} ${second.headers.topic}`, `${first.text} ${first.headers.topic}`, `${what}: the same mark`);
    }
  });

  await s.proof(29, 'The deploy check says how many pushes were sent and refused in the last day', async () => {
    const cook = await newUser(admin, 'ntfpushcounted', ['Cook']);
    // As deploy/checks.sh does after a deploy: stack.sh runs the same SQL.
    const counted = () => {
      const { stdout } = stack('checks');
      const line = stdout.split('\n').find((l) => l.includes('web push')) ?? fail(`no line about push: ${stdout}`);
      const [, sent, refusals, gone] = /in the last day: (\d+) sent, (\d+) refused or given up, (\d+) for a device that is gone/.exec(line) ?? fail(line);
      return [sent, refusals, gone].map(Number);
    };
    await deviceOf(cook);
    const before = counted();
    for (const status of [201, 201, 201, 403, 413, 410]) {
      const device = newDevice();
      await register(cook.token, device);
      turnedOn(cook, device);
      await answers(device, { status, times: 1 });
      await turn(cook.token, device, true);
      await gets(device, 1, `the trial that is answered ${status}`);
    }
    eq(counted().map((n, i) => n - before[i]).join(), '3,2,1', 'more than before: sent, refused, gone');
    // A day later they are not counted: only the rows of these devices are older.
    sql(`update ntf."Pushes" set "EndedAtUtc" = "EndedAtUtc" - interval '1 day' where "EmployeeId" = '${cook.id}'`);
    eq(counted().map((n, i) => n - before[i]).join(), '-1,0,0', 'the last day only');
  });

  await s.proof(30, 'The log of the whole run holds no push address, key or text', async () => {
    const log = apiLog();
    ok(pushLog().length > 0, 'it does tell of pushes');
    ok(log.includes('push server'), 'and is searched as it is written');
    const texts = [...new Set([...TEXTS, ...GENERAL_TEXTS].map(([, text]) => text)), 'الإشعارات تعمل على هذا الجهاز.', 'لديك إشعاران', 'إشعارات جديدة', 'إشعارًا جديدًا'];
    const known = { 'an address or a key of a device': deviceSecrets(), 'our private key': [pushPrivateKey()], 'a text': texts };
    const found = Object.entries(known).flatMap(([what, all]) => all.filter((secret) => log.includes(secret)).map(() => what));
    eq([...new Set(found)].join(' / '), '', 'found in the log');
    ok(known['an address or a key of a device'].length > 0 && known['our private key'][0].length === 43, 'there was something to look for');
  });

  await s.proof(31, 'An address that goes from one number to another gets one push, and what people chose under either number is kept', async () => {
    const [keeper, beside] = [await newUser(admin, 'ntfpushmoved', ['Storekeeper']), await newUser(admin, 'ntfpushbeside', ['Storekeeper'])];
    const browser = await deviceOf(keeper);
    const other = newDevice();
    await register(beside.token, other);
    await turn(beside.token, other, true);
    turnedOn(beside, other);
    await gets(other, 1, 'the trial of the other number');

    // The same browser says another number now, one that is known already.
    const now = { ...browser, number: other.number };
    eq((await register(keeper.token, now)).isOn, true, 'they turned this browser on: it stays on, and nothing is asked');
    turnedOn(keeper, now);
    await low('حلبة');
    await gets(browser, 2, 'one push, not one for each number');
    await gets(other, 1, 'nothing at the address that the other number had');

    // The earlier number again, with an address of its own.
    const earlier = { ...newDevice(), number: browser.number };
    eq((await register(keeper.token, earlier)).isOn, true, 'what they chose under the earlier number');
    turnedOn(keeper, earlier);
    eq((await register(beside.token, now)).isOn, true, 'and what the colleague chose under the other');
    await low('ينسون');
    await getEach([[browser, 3], [earlier, 1]], 'each address: one push, for whoever is there');
  });

  await s.proof(32, 'Pressed many times at once, «تفعيل» sends one trial push', async () => {
    const cook = await newUser(admin, 'ntfpushtwice', ['Cook']);
    for (let i = 0; i < 3; i += 1) {
      const device = newDevice();
      await register(cook.token, device);
      await Promise.all(Array.from({ length: 8 }, () => turn(cook.token, device, true)));
      turnedOn(cook, device);
      await gets(device, 1, 'one trial push');
    }
  });

  await s.proof(33, 'With no key on the server nothing about push shows, every call is refused, and the bell works', async () => {
    const keeper = await newUser(admin, 'ntfpushnokey', ['Storekeeper']);
    const device = await deviceOf(keeper);
    try {
      restart('push', 'off');
      const seen = await api('GET', '/api/employees/me/preferences', keeper.token);
      eq(`${'pushKey' in seen} ${seen.notificationsBell}`, 'false true', 'no key for the web, and the bell');
      const calls = [['', device.subscription()], ['', {}], ['/on', { isOn: true }], ['/on', { isOn: false }], ['/paused', {}]];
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
