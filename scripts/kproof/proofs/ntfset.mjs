// The notification center (association_docs#292), ticket 296: turning a kind off, and the days for everyone.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  each person's kinds: the ones their permissions of this moment can bring them, all on at first
//   2  a kind turned off brings nothing new to that person and changes nothing for others; on again, it does from then on
//   3  a kind that is not the person's, an unknown one and a request that says nothing are refused
//   4  the days the center keeps: today's defaults, a change that counts from then on, its limits, and «مدير النظام» alone
//   5  the numbers that are settings of a module: each person's list says the setting itself, and the exceptions' notice follows it
import { api, eq, sql1, suite, userToken, waitFor } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { LIST, check, mine, one } from './ntflib.mjs';
import { employeeNames, newEmployee, newUser } from './rvlib.mjs';

employeeNames({
  ntfsetkeeper: 'أمين إعدادات الإشعارات', ntfsetother: 'أمين لم يوقف شيئًا', ntfsetcook: 'طاه بلا أنواع', ntfsetdenied: 'أمين بلا إعارات', ntfsetstop: 'أمين أوقف نوعًا',
  ntfsetrefused: 'أمين رُدّ طلبه', ntfsetends: 'صاحب استثناء ينتهي',
});

const [LOW_STOCK, RETURN, FOLLOW_UP, BORROWER] = [11, 13, 14, 30];
const KINDS = `${LIST}/kinds`;
const DAYS = `${LIST}/days`;
const NOTICE = '/api/settings/exception-notice';
const MANAGE = 'Notifications.Settings.Manage';
const LEND = 'Inventory.Lending.Manage';

export default async function ntfset(f) {
  const s = suite('ntfset', { sameDay: true });
  const { admin, hr } = f.tokens;
  let made = 0;

  const stocked = async (name) => {
    made += 1;
    const nameAr = `KPROOF-${name} ${f.tag}-${made}`;
    const { id } = await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
    });
    await f.receipt(f.ids.main, [[id, 20, 1]]);
    await api('PUT', `/api/inventory/items/${id}/reorder-levels`, admin, { warehouseId: f.ids.main, minQty: 10 });
    return { id, nameAr };
  };
  /** 20 - 15 = 5: below «حد الطلب». */
  const fall = (item) => f.familyIssue(f.ids.beneficiary, [[item.id, 15]]);
  const lines = async (person) => (await mine(person.token, LOW_STOCK)).map((n) => n.lineAr);
  const turn = (person, kind, isOn) => api('PUT', `${KINDS}/${kind}`, person.token, { isOn }, [204]);
  /** What a person's list says of these kinds. */
  const kinds = async (token, ...wanted) => (await api('GET', KINDS, token)).filter((k) => wanted.includes(k.kind)).map((k) => `${k.kind} ${k.module} ${k.isOn} ${k.number}`).join(', ');
  const shown = (token) => kinds(token, LOW_STOCK, RETURN, FOLLOW_UP);

  await s.proof(1, 'Each person sees only the kinds they can receive, all on at first', async () => {
    const keeper = await newUser(admin, 'ntfsetkeeper', ['Storekeeper']);
    eq(await shown(keeper.token), '11 inventory true null, 13 inventory true 7, 14 inventory true 180', 'the storekeeper, with today\'s numbers');
    const cook = await newUser(admin, 'ntfsetcook', ['Cook']);
    eq(await shown(cook.token), '', 'a cook has none of them');
    eq(await kinds(cook.token, BORROWER), '', 'nor the day to call a borrower: only who follows the loans can set one');
    eq(await kinds(admin, BORROWER), `${BORROWER} finance true null`, 'who may, has it');
    eq(await shown(admin), '11 inventory true null, 13 inventory true 7, 14 inventory true 180', 'مدير النظام');

    await api('POST', `/api/employees/${keeper.id}/permissions/deny`, admin, { permission: LEND, reason: 'KPROOF', expiresAt: null }, [204]);
    keeper.token = await userToken(admin, keeper);
    eq(await shown(keeper.token), '11 inventory true null', 'without lending');
  });

  await s.proof(2, 'A kind turned off brings nothing new to that person alone; on again, it does from then on', async () => {
    const [stop, other] = [await newUser(admin, 'ntfsetstop', ['Storekeeper']), await newUser(admin, 'ntfsetother', ['Storekeeper'])];
    const [before, during, after] = [await stocked('أرز'), await stocked('سكر'), await stocked('زيت')];
    await fall(before);
    await waitFor(async () => (await lines(stop)).length === 1 && (await lines(other)).length === 1, 'the first, to both', 30000);

    await turn(stop, LOW_STOCK, false);
    await turn(stop, LOW_STOCK, false); // twice changes nothing
    eq(await shown(stop.token), '11 inventory false null, 13 inventory true 7, 14 inventory true 180', 'off, and the others on');
    eq(await shown(other.token), '11 inventory true null, 13 inventory true 7, 14 inventory true 180', 'nobody else\'s');
    const [kept] = await mine(stop.token, LOW_STOCK);
    eq(`${kept.lineAr} ${kept.isUnread} ${kept.isDone}`, `${before.nameAr} true false`, 'what they have stays');
    eq((await one(stop.token, kept.id)).records[0].recordId, before.id, 'and opens');

    await fall(during);
    await waitFor(async () => (await lines(other)).length === 2, 'the second, to the other', 30000);
    eq((await lines(stop)).join(), before.nameAr, 'nothing new');

    await turn(stop, LOW_STOCK, true);
    await check();
    eq((await lines(stop)).join(), before.nameAr, 'on again: not what came meanwhile');
    await fall(after);
    await waitFor(async () => (await lines(stop)).length === 2, 'the third', 30000);
    eq((await lines(stop)).join(), `${after.nameAr},${before.nameAr}`, 'what comes from then on');
    eq((await lines(other)).join(), `${after.nameAr},${during.nameAr},${before.nameAr}`, 'the other has all three');

    await turn(stop, LOW_STOCK, false);
    await f.receipt(f.ids.main, [[before.id, 15, 1]]);
    await waitFor(async () => (await mine(stop.token, LOW_STOCK)).find((n) => n.lineAr === before.nameAr).isDone, '«تم», also while it is off', 30000);
  });

  await s.proof(3, 'A kind that is not the person\'s, an unknown one and a request that says nothing are refused', async () => {
    const keeper = await newUser(admin, 'ntfsetrefused', ['Storekeeper']);
    await api('POST', `/api/employees/${keeper.id}/permissions/deny`, admin, { permission: LEND, reason: 'KPROOF', expiresAt: null }, [204]);
    keeper.token = await userToken(admin, keeper);
    for (const kind of [RETURN, 99]) await expectError('PUT', `${KINDS}/${kind}`, keeper.token, { isOn: false }, 404, 'Notification.KindNotFound');
    await expectError('PUT', `${KINDS}/${LOW_STOCK}`, keeper.token, {}, 400);
    eq(await shown(keeper.token), '11 inventory true null', 'nothing changed');
  });

  await s.proof(4, 'The days the center keeps: the defaults, a change, its limits, and «مدير النظام» alone', async () => {
    const all = async () => (await api('GET', DAYS, admin)).map((d) => `${d.kind}:${d.days}`).join(' ');
    const defaults = '1:3 3:30 4:1 5:3 6:3 9:3 10:7 29:3 35:1 36:3 38:7 39:3';
    eq(await all(), defaults, 'today\'s defaults');
    try {
      await api('PUT', `${DAYS}/6`, admin, { days: 11 }, [204]);
      await api('PUT', `${DAYS}/6`, admin, { days: 5 }, [204]);
      eq(await all(), defaults.replace('6:3', '6:5'), 'the one that was set');
      for (const days of [0, 366, null]) await expectError('PUT', `${DAYS}/6`, admin, { days }, 400);
      for (const kind of [RETURN, 99]) await expectError('PUT', `${DAYS}/${kind}`, admin, { days: 5 }, 404, 'Notification.KindNotFound');
      eq(await all(), defaults.replace('6:3', '6:5'), 'a refusal changes nothing');
    } finally {
      await api('PUT', `${DAYS}/6`, admin, { days: 3 }, [204]);
    }

    const holders = [];
    for (const { id, name } of await api('GET', '/api/roles', admin)) {
      if ((await api('GET', `/api/roles/${id}`, admin)).permissions.includes(MANAGE)) holders.push(name);
    }
    eq(holders.join(), 'Admin', 'the roles that hold the new permission');
    for (const [method, path, body] of [['GET', DAYS], ['PUT', `${DAYS}/6`, { days: 5 }], ['GET', NOTICE], ['PUT', NOTICE, { days: 5 }]]) {
      await expectError(method, path, hr, body, 403);
    }
  });

  await s.proof(5, 'The numbers that are settings of a module are one with it', async () => {
    const lending = (key, value) => api('PUT', `/api/inventory/settings/${key}`, admin, { value }, [204]);
    const ends = await newEmployee(admin, 'ntfsetends');
    await api('POST', `/api/employees/${ends.id}/permissions/grant`, admin, {
      permission: LEND, reason: 'KPROOF', expiresAt: sql1(`select to_char(now() + interval '9 days', 'YYYY-MM-DD"T"HH24:MI:SSOF')`).replace(/\+00$/, 'Z'),
    }, [204]);
    const noticed = async () => (await api('GET', '/api/permissions/expiring', hr)).some((o) => JSON.stringify(o).includes(ends.id));
    try {
      await lending('Lending.DueSoonDays', '10');
      await lending('Lending.OpenFollowUpDays', '90');
      eq(await shown(admin), '11 inventory true null, 13 inventory true 10, 14 inventory true 90', 'the two of lending');

      eq(JSON.stringify(await api('GET', NOTICE, admin)), '{"days":7}', 'the notice of exceptions');
      eq(await noticed(), false, 'one that ends in 9 days is not noticed yet');
      await api('PUT', NOTICE, admin, { days: 10 }, [204]);
      eq(JSON.stringify(await api('GET', NOTICE, admin)), '{"days":10}', 'as it was set');
      eq(await noticed(), true, 'and the page follows it');
      for (const days of [0, 366]) await expectError('PUT', NOTICE, admin, { days }, 400);
    } finally {
      await lending('Lending.DueSoonDays', '7');
      await lending('Lending.OpenFollowUpDays', '180');
      await api('PUT', NOTICE, admin, { days: 7 }, [204]);
    }
  });

  return s.results;
}
