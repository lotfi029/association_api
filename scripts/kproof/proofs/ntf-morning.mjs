// The morning notifications (association_docs#294), shown by lending: kind 13, the return of a loan (before its day, and once when
// late), and kind 14, an open loan that needs follow-up. Called by ntf.mjs.
//   20  a loan near its return is told in the morning, to who may lend, by its family and never by its device
//   21  the texts for 1, 2, 5 and 11 loans, near, late and open
//   22  late: a new notification takes the earlier one's place, or its share of it; never told a third time
//   23  «تمديد» ends what was told, and the new date starts again
//   24  «تم» does not wait for the morning
//   25  the first morning: everything already open, one notification for each kind
//   26  the days are the settings of lending, and the page and the notification agree
//   27  who lost the permission before the loan was late finds the late one when it is back
//
// The morning's hour of the test stack is 0 (Notifications__MorningHour in compose.yml), so it is morning at any time of the day and
// the check comes within seconds. A proof has its next morning by moving the day the kinds were told on one day back in the database
// (`morning`), and lets days pass over a loan the same way (`daysPass`).
import { api, dayOffset, eq, familyBody, familyHead, ok, sql, sql1, userToken, waitFor } from './lib.mjs';
import { betweenChecks } from './ntflib.mjs';
import { attempt, newUser } from './rvlib.mjs';

const RETURN = 13;
const FOLLOW_UP = 14;
const LIST = '/api/notifications';

export async function ntfMorning(f, s) {
  const { admin } = f.tokens;
  let made = 0;
  let bed, social, caseType;

  const all = async (person) => (await api('GET', LIST, person.token)).items.filter((n) => [RETURN, FOLLOW_UP].includes(n.kind));
  const said = (rows) => rows.map((n) => `${n.titleAr} | ${n.lineAr}`).sort().join(' / ');

  /** The kinds were told yesterday: it is their morning now. Waits until they are told. */
  const morning = async () => {
    sql(`update ntf."Mornings" set "ToldOn" = "ToldOn" - 1 where "Kind" in (${RETURN}, ${FOLLOW_UP})`);
    await waitFor(() => sql1(`select count(*) from ntf."Mornings" where "Kind" in (${RETURN}, ${FOLLOW_UP}) and "ToldOn" = date '${dayOffset(0)}'`) === '2', 'the morning', 30000);
  };
  /** A whole check that began after now. */
  const check = async () => {
    const since = sql1('select now()');
    await waitFor(() => sql1(`select count(*) from ntf."CheckState" where "LastRunAtUtc" > timestamptz '${since}'`) === '1', 'a check', 30000);
  };
  /** Time passes over a loan: its dates move back in both modules, as if today were later. */
  const daysPass = (days, loans) => {
    const ids = loans.map((l) => `'${l.id}'`).join();
    sql(`update inv."Lendings" set "LentOn" = "LentOn" - ${days}, "ExpectedReturnDate" = "ExpectedReturnDate" - ${days} where "Id" in (${ids});
         update ntf."Matters" set "Date" = "Date" - ${days} where "RecordId" in (${ids}) and "SolvedAtUtc" is null`);
  };

  const family = async (name) => {
    made += 1;
    social ??= (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-حالة الإشعارات ${f.tag}` })).id;
    caseType ??= (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-نوع الإشعارات ${f.tag}` })).id;
    const nameAr = `KPROOF-${name} ${f.tag}-${made}`;
    const { id } = await api('POST', '/api/families', admin, familyBody({
      fullNameAr: nameAr, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(nameAr),
    }));
    return { id, nameAr };
  };
  /** A device with a family since long ago, to be returned `due` days from today; null for an open loan. */
  const lend = async (name, due, lentDaysAgo = 200) => {
    bed ??= await (async () => {
      const id = (await api('POST', '/api/inventory/items', admin, {
        code: null, nameAr: `KPROOF-سرير ${f.tag}`, itemGroupId: f.ids.category, stockUomId: sql1('select "Id" from inv."UnitsOfMeasure" where "IsActive" and not "AllowsFractions" order by "CreatedAtUtc" limit 1'),
        isTemplate: false, attributeIds: null, description: null,
      })).id;
      await api('PUT', `/api/inventory/items/${id}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [200, 204]);
      return id;
    })();
    const household = await family(name);
    const loan = await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId: household.id, beneficiaryId: null, warehouseId: f.ids.main, productId: bed, supplierId: null, count: 1, serialNumbers: null,
      condition: 'Good', unitValue: null, purpose: 'KPROOF مرض', periodType: due === null ? 'Open' : 'Fixed', lentOn: dayOffset(-lentDaysAgo),
      expectedReturnDate: due === null ? null : dayOffset(due), receiverName: 'KPROOF', receiverNationalId: null, receiverPhone: null, notes: null,
    });
    return { id: loan.id, nameAr: household.nameAr };
  };

  await s.proof(20, 'A loan near its return is told in the morning, once, to who may lend, by the family', async () => {
    const keeper = await newUser(admin, 'ntflend', ['Storekeeper']);
    const manager = await newUser(admin, 'ntflendmanager', ['InventoryManager']);
    const cook = await newUser(admin, 'ntflendcook', ['Cook']);
    await morning(); // what the runs before this one left
    const had = said(await all(keeper));
    const loan = await lend('أسرة أحمد', 3);
    await lend('أسرة بعيدة', 8);
    await check();
    eq(said(await all(keeper)), had, 'told today already: nothing before the next morning');

    await morning();
    const [row] = (await all(keeper)).filter((n) => n.lineAr === loan.nameAr);
    ok(row, 'the storekeeper is told');
    eq(`${row.titleAr} | ${row.kind} ${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, 'موعد إرجاع إعارة خلال 7 أيام | 13 inventory 1 true false', 'the text');
    eq(JSON.stringify((await api('GET', `${LIST}/${row.id}`, keeper.token)).records), JSON.stringify([{ recordId: loan.id, nameAr: loan.nameAr }]), 'it opens the loan');
    ok((await all(manager)).some((n) => n.lineAr === loan.nameAr), 'مدير المخزون');
    ok((await all({ token: admin })).some((n) => n.lineAr === loan.nameAr), 'مدير النظام');
    eq((await all(cook)).length, 0, 'not a cook');

    const once = said(await all(keeper));
    await check();
    await morning();
    eq(said(await all(keeper)), once, 'neither again today nor the next morning');
  });

  await s.proof(21, 'The texts for 1, 2, 5 and 11 loans, near, late and open', async () => {
    const forms = [
      [1, 'موعد إرجاع إعارة خلال 7 أيام', 'تأخر إرجاع إعارة', 'إعارة مفتوحة بانتظار المتابعة'],
      [2, 'موعد إرجاع إعارتين خلال 7 أيام', 'تأخر إرجاع إعارتين', 'إعارتان مفتوحتان بانتظار المتابعة'],
      [5, 'موعد إرجاع 5 إعارات خلال 7 أيام', 'تأخر إرجاع 5 إعارات', '5 إعارات مفتوحة بانتظار المتابعة'],
      [11, 'موعد إرجاع 11 إعارة خلال 7 أيام', 'تأخر إرجاع 11 إعارة', '11 إعارة مفتوحة بانتظار المتابعة'],
    ];
    for (const [count, near, late, open] of forms) {
      await morning();
      const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
      for (let i = 0; i < count; i += 1) {
        await lend('قريبة', 7);
        await lend('متأخرة', -1);
        await lend('مفتوحة', null, 180);
      }
      await morning();
      const rows = await all(reader);
      eq(rows.map((n) => n.titleAr).sort().join(' / '), [near, late, open].sort().join(' / '), `${count}: one each`);
      eq(rows.map((n) => `${n.titleAr === late} ${n.isLate}`).filter((x) => !['true true', 'false false'].includes(x)).join(), '', 'only the late one is late');
    }
  });

  await s.proof(22, 'Late takes the place of the earlier one, or of its share of it, and nothing is told a third time', async () => {
    const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
    await morning();
    const had = new Set((await all(reader)).map((n) => n.id));
    const rows = async () => (await all(reader)).filter((n) => !had.has(n.id));
    const [first, second] = [await lend('أسرة أولى', 2), await lend('أسرة ثانية', 5)];
    await morning();
    const [before] = await rows();
    eq(said(await rows()), `موعد إرجاع إعارتين خلال 7 أيام | ${first.nameAr}، ${second.nameAr}`, 'both near');
    await api('PUT', `${LIST}/${before.id}/read`, reader.token, undefined, [204]);

    daysPass(3, [first, second]);
    await check();
    eq((await rows()).length, 1, 'late since midnight, and told in the morning only');
    await morning();
    eq(said(await rows()), [`تأخر إرجاع إعارة | ${first.nameAr}`, `موعد إرجاع إعارة خلال 7 أيام | ${second.nameAr}`].sort().join(' / '), 'the first moved to a new one');
    const late = (await rows()).find((n) => n.isLate);
    eq(`${(await rows())[0].id === late.id} ${late.isUnread}`, 'true true', 'on top, and not read');
    eq((await rows()).find((n) => !n.isLate).id, before.id, 'the earlier one stays for the rest');

    daysPass(3, [first, second]);
    await morning();
    eq(said(await rows()), [`تأخر إرجاع إعارة | ${first.nameAr}`, `تأخر إرجاع إعارة | ${second.nameAr}`].sort().join(' / '), 'the earlier one is gone, and the first is not told again');
    eq((await attempt('GET', `${LIST}/${before.id}`, reader.token)).status, 404, 'nor by its address');

    const told = said(await rows());
    daysPass(20, [first, second]);
    await morning();
    eq(said(await rows()), told, 'never a third time');
  });

  await s.proof(23, '«تمديد» ends what was told, and the new date starts again', async () => {
    const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
    await morning();
    const loan = await lend('أسرة ممددة', -4);
    const rows = async () => (await all(reader)).filter((n) => n.lineAr === loan.nameAr);
    await morning();
    eq((await rows()).map((n) => n.titleAr).join(), 'تأخر إرجاع إعارة', 'late');

    await api('PUT', `/api/inventory/lendings/${loan.id}/period`, admin, { changeType: 'Extend', newDate: dayOffset(5), reason: 'KPROOF تمديد' });
    await waitFor(async () => (await rows())[0].isDone, '«تم»', 30000);
    eq((await rows()).map((n) => `${n.isDone} ${n.isLate} ${n.isUnread}`).join(), 'true false false', 'finished: neither late nor unread');
    await morning();
    eq((await rows()).map((n) => `${n.titleAr} ${n.isDone}`).join(), 'موعد إرجاع إعارة خلال 7 أيام false,تأخر إرجاع إعارة true', 'the new date is near');

    daysPass(6, [loan]);
    await morning();
    eq((await rows()).map((n) => `${n.titleAr} ${n.isDone}`).join(), 'تأخر إرجاع إعارة false,تأخر إرجاع إعارة true', 'and late once more');
  });

  await s.proof(24, '«تم» does not wait for the morning: a return, and a date for an open loan', async () => {
    const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
    await morning();
    const [back, dated] = [await lend('أسرة أعادت', -1), await lend('أسرة بلا موعد', null)];
    const row = async (loan) => (await all(reader)).find((n) => n.lineAr === loan.nameAr);
    await morning();
    eq(`${(await row(back)).isDone} ${(await row(dated)).isDone}`, 'false false', 'both wait');

    const { items } = await api('GET', `/api/inventory/lendings/${back.id}`, reader.token);
    await api('POST', `/api/inventory/lendings/${back.id}/returns`, reader.token, {
      returnedOn: dayOffset(0), returnedByName: 'KPROOF', warehouseId: f.ids.main, notes: null, lines: [{ lendingItemId: items[0].id, conditionIn: 'Good', outcome: 'ToStock', note: null }],
    });
    await waitFor(async () => (await row(back)).isDone, 'the return', 30000);
    await api('PUT', `/api/inventory/lendings/${dated.id}/period`, reader.token, { changeType: 'SetEndDate', newDate: dayOffset(60), reason: 'KPROOF' });
    await waitFor(async () => (await row(dated)).isDone, 'the date', 30000);
  });

  await s.proof(25, 'The first morning covers everything already open, one notification for each kind and stage', async () => {
    const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
    await morning();
    const loans = [];
    for (const [due, count] of [[1, 2], [-30, 3], [null, 2]]) {
      for (let i = 0; i < count; i += 1) loans.push(await lend('أسرة قديمة', due, 400));
    }
    await check();
    eq((await all(reader)).length, 0, 'their morning was today: nothing yet');
    // As on the day the kinds arrive: no morning of theirs is known. Nothing is deleted: the rows get numbers that no kind has.
    betweenChecks(`update ntf."Mornings" set "Kind" = (select least(min("Kind"), 0) from ntf."Mornings") - "Kind" where "Kind" in (${RETURN}, ${FOLLOW_UP})`);
    await waitFor(async () => (await all(reader)).length > 0, 'the first morning', 30000);
    eq((await all(reader)).map((n) => n.titleAr).sort().join(' / '),
      ['إعارتان مفتوحتان بانتظار المتابعة', 'تأخر إرجاع 3 إعارات', 'موعد إرجاع إعارتين خلال 7 أيام'].sort().join(' / '), 'three, for all of them');
    const opened = [];
    for (const n of await all(reader)) opened.push(...(await api('GET', `${LIST}/${n.id}`, reader.token)).records.map((r) => r.recordId));
    eq(opened.sort().join(), loans.map((l) => l.id).sort().join(), 'every loan once');
  });

  await s.proof(26, 'The days are the settings of lending: the page and the notification agree', async () => {
    const set = (key, value) => api('PUT', `/api/inventory/settings/${key}`, admin, { value }, [200, 204]);
    const reader = await newUser(admin, 'ntflend', ['Storekeeper']);
    await morning();
    const [in9, in11, open99, open101] = [await lend('بعد 9', 9), await lend('بعد 11', 11), await lend('منذ 99', null, 99), await lend('منذ 101', null, 101)];
    const mine = [in9, in11, open99, open101];
    try {
      await set('Lending.DueSoonDays', '10');
      await set('Lending.OpenFollowUpDays', '100');
      await morning();
      const rows = await all(reader);
      // Another run's loan may reach its day by the wider settings too; these four are what is looked at.
      ok(rows.some((n) => n.titleAr.endsWith('خلال 10 أيام')), 'the text says the number that is set');
      const told = [];
      for (const n of rows) told.push(...(await api('GET', `${LIST}/${n.id}`, reader.token)).records.map((r) => r.recordId));
      const page = (await api('GET', '/api/inventory/lendings?due=now', reader.token)).map((l) => l.id);
      for (const l of mine) eq(told.includes(l.id), page.includes(l.id), `${l.nameAr}: told as the page shows it`);
      eq(mine.map((l) => told.includes(l.id)).join(), 'true,false,false,true', 'the two that reached their day');
    } finally {
      await set('Lending.DueSoonDays', '7');
      await set('Lending.OpenFollowUpDays', '180');
    }
  });

  await s.proof(27, 'Who lost the permission before the loan was late finds the late one when it is back', async () => {
    const LEND = 'Inventory.Lending.Manage';
    const reader = await newUser(admin, 'ntflendlost', ['Storekeeper']);
    await morning();
    const loan = await lend('أسرة', 1);
    const rows = async () => (await all(reader)).filter((n) => n.lineAr === loan.nameAr).map((n) => `${n.titleAr} ${n.isUnread}`).join();
    await morning();
    eq(await rows(), 'موعد إرجاع إعارة خلال 7 أيام true', 'near');
    await api('POST', `/api/employees/${reader.id}/permissions/deny`, admin, { permission: LEND, reason: 'KPROOF', expiresAt: null }, [204]);
    reader.token = await userToken(admin, reader);
    daysPass(2, [loan]);
    await morning();
    eq(await rows(), '', 'nothing without it');
    await api('DELETE', `/api/employees/${reader.id}/permissions/${LEND}`, admin, undefined, [204]);
    reader.token = await userToken(admin, reader);
    eq(await rows(), 'تأخر إرجاع إعارة true', 'the late one alone');
  });
}
