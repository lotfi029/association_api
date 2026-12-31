// The notification center (association_docs#292), ticket 304: it is opened for everyone. Before that only «مدير النظام» has it.
//   1  while it is closed everyone else has no bell, no list, no number, and no notification by its address; «مدير النظام» has them
//   2  opened, what was open already waits for the first morning; what is new is told at once
//   3  the first morning tells everyone else what is open, one for each kind and stage, and nobody what they have already
//   4  it happens once: neither the next morning nor a permission gained later brings what is old
// The runner starts the stack's API again with the setting off, and then on (`stack.sh bell`), so it needs a stack, and it comes last in a
// prove: the proofs that count lines of the API's log cannot run after it. Shared helpers: ntflib.mjs.
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { api, dayOffset, eq, familyBody, familyHead, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { PG_CONTAINER } from '../../lib/psql.mjs';
import { LIST, check, list, mine, morning, one, said, unread } from './ntflib.mjs';
import { attempt, employeeNames, newUser } from './rvlib.mjs';

const [LOW_STOCK, RECEIVED, RETURN] = [11, 16, 13];
const ORDER = 'Inventory.PurchaseOrders.Manage';

employeeNames({
  ntfopenkeeper: 'أمين ينتظر الفتح', ntfopenstop: 'أمين أوقف نوعًا قبل الصباح', ntfopencook: 'طاه عند الفتح', ntfopenlate: 'طاه صار يطلب الشراء',
});

/** The center for 'all', or for 'admins' alone. */
function bell(to) {
  const stack = execFileSync('docker', ['inspect', '--format', '{{index .Config.Labels "ams.stack"}}', PG_CONTAINER], { encoding: 'utf8' }).trim();
  if (!stack) throw new Error('ntfopen starts the API again: it runs on a test stack only (scripts/kproof/stack/stack.sh)');
  execFileSync('bash', [fileURLToPath(new URL('../stack/stack.sh', import.meta.url)), 'bell', to, '--name', stack], { encoding: 'utf8' });
}

export default async function ntfopen(f) {
  const s = suite('ntfopen', { sameDay: true });
  const { admin } = f.tokens;
  const ctx = {};
  let made = 0;
  let bed;
  let closed = false;
  const open = () => { bell('all'); closed = false; };

  const name = (what) => `KPROOF-${what} ${f.tag}-${(made += 1)}`;
  const item = async (what) => {
    const nameAr = name(what);
    const { id } = await api('POST', '/api/inventory/items', admin, {
      code: null, nameAr, itemGroupId: f.ids.category, stockUomId: f.ids.unit, isTemplate: false, attributeIds: null, description: null,
    });
    return { id, nameAr };
  };
  /** An item that has fallen below «حد الطلب»: 20 - 15 = 5, below 10. */
  const low = async (what) => {
    const it = await item(what);
    await f.receipt(f.ids.main, [[it.id, 20, 1]]);
    await api('PUT', `/api/inventory/items/${it.id}/reorder-levels`, admin, { warehouseId: f.ids.main, minQty: 10 });
    await f.familyIssue(f.ids.beneficiary, [[it.id, 15]]);
    return it;
  };
  /** A device that a family is to return `due` days from today. */
  const lend = async (what, due) => {
    bed ??= await (async () => {
      const { id } = await api('POST', '/api/inventory/items', admin, {
        code: null, nameAr: name('سرير'), itemGroupId: f.ids.category, stockUomId: sql1('select "Id" from inv."UnitsOfMeasure" where "IsActive" and not "AllowsFractions" order by "CreatedAtUtc" limit 1'),
        isTemplate: false, attributeIds: null, description: null,
      });
      await api('PUT', `/api/inventory/items/${id}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [200, 204]);
      ctx.social = (await api('POST', '/api/social-statuses', admin, { nameAr: name('حالة الفتح') })).id;
      ctx.caseType = (await api('POST', '/api/case-types', admin, { nameAr: name('نوع الفتح') })).id;
      return id;
    })();
    const nameAr = name(what);
    const { id: familyId } = await api('POST', '/api/families', admin, familyBody({
      fullNameAr: nameAr, socialStatusId: ctx.social, caseTypeIds: [ctx.caseType], head: familyHead(nameAr),
    }));
    const { id } = await api('POST', '/api/inventory/lendings/opening', admin, {
      familyId, beneficiaryId: null, warehouseId: f.ids.main, productId: bed, supplierId: null, count: 1, serialNumbers: null, condition: 'Good',
      unitValue: null, purpose: 'KPROOF مرض', periodType: 'Fixed', lentOn: dayOffset(-60), expectedReturnDate: dayOffset(due), receiverName: 'KPROOF',
      receiverNationalId: null, receiverPhone: null, notes: null,
    });
    return { id, nameAr };
  };
  /** The notifications of a person that hold this record, among what waits in them still. */
  const holding = async (token, kind, record) => {
    const found = [];
    for (const n of await mine(token, kind)) if ((await one(token, n.id)).records.some((r) => r.recordId === record.id)) found.push(n);
    return found;
  };
  const isTold = (token, kind, record) => waitFor(async () => (await holding(token, kind, record)).length === 1, record.nameAr, 30000);
  /** What a person has now; the function it gives says what came after it. */
  const from = async (token) => {
    const had = new Set((await list(token)).items.map((n) => n.id));
    return async () => (await list(token)).items.filter((n) => !had.has(n.id));
  };
  const toCatchUp = () => sql1('select cardinality("CatchUpKinds") from ntf."CheckState"');
  /** A morning of every kind, whatever it brings: the day they were told on moves one day back (a number
   *  below 0 is no kind: ntf 25 leaves it), and with `opening` that of the opening too. */
  const everyMorning = async ({ opening }) => {
    sql(`update ntf."Mornings" set "ToldOn" = "ToldOn" - 1;${opening ? ' update ntf."CheckState" set "CatchUpAfter" = "CatchUpAfter" - 1' : ''}`);
    await waitFor(() => sql1(`select count(*) from ntf."Mornings" where "Kind" > 0 and "ToldOn" < date '${dayOffset(0)}'`) === '0', 'the morning', 30000);
  };

  try {
    await s.proof(1, 'While it is closed only «مدير النظام» has the bell, a list, a number and a notification by its address', async () => {
      ctx.keeper = await newUser(admin, 'ntfopenkeeper', ['Storekeeper']);
      ctx.stop = await newUser(admin, 'ntfopenstop', ['Storekeeper']);
      ctx.cook = await newUser(admin, 'ntfopencook', ['Cook']);
      ctx.had = await low('أرز قبل الإغلاق');
      await isTold(ctx.keeper.token, LOW_STOCK, ctx.had);
      const [{ id }] = await holding(ctx.keeper.token, LOW_STOCK, ctx.had);
      const [{ id: adminsId }] = await holding(admin, LOW_STOCK, ctx.had);

      closed = true;
      bell('admins');
      await check();
      const flag = async (token) => (await api('GET', '/api/employees/me/preferences', token)).notificationsBell;
      for (const [who, person] of [['a storekeeper', ctx.keeper], ['a cook', ctx.cook]]) {
        eq(await flag(person.token), false, `${who}: not the new bell`);
        const all = await list(person.token);
        eq(`${all.items.length} ${all.modules.length} ${await unread(person.token)}`, '0 0 0', `${who}: no row, no module, no number`);
      }
      for (const [method, path] of [['GET', ''], ['PUT', '/read']]) {
        const r = await attempt(method, `${LIST}/${id}${path}`, ctx.keeper.token);
        eq(`${r.status} ${r.code}`, '404 Notification.NotFound', 'their own one, by its address');
      }
      eq(await flag(admin), true, 'مدير النظام: the flag');
      eq((await one(admin, adminsId)).records.some((r) => r.recordId === ctx.had.id), true, 'and theirs by its address');
    });

    await s.proof(2, 'Opened, what is open already waits for the first morning, and what is new is told at once', async () => {
      ctx.open = [await low('سكر'), await low('زيت')];
      ctx.refilled = await low('عدس');
      ctx.near = await lend('أسرة قريبة', 3);
      ctx.late = await lend('أسرة متأخرة', -2);
      for (const it of [...ctx.open, ctx.refilled]) await isTold(admin, LOW_STOCK, it);
      await morning(RETURN);
      for (const loan of [ctx.near, ctx.late]) await isTold(admin, RETURN, loan);
      await f.receipt(f.ids.main, [[ctx.refilled.id, 50, 1]]); // «تم» before anyone else could hear of it
      const order = (await api('POST', '/api/inventory/purchase-orders', ctx.keeper.token, { warehouseId: f.ids.main, supplierId: f.ids.vendor, notes: 'KPROOF' })).id;
      await api('POST', `/api/inventory/purchase-orders/${order}/lines`, ctx.keeper.token, { productId: ctx.refilled.id, quantity: 5, notes: null });
      await api('PUT', `/api/inventory/purchase-orders/${order}/send`, ctx.keeper.token, undefined, [204]);
      ctx.receipt = await f.receipt(f.ids.main, [[ctx.refilled.id, 5, 1]], { purchaseOrderId: order });
      await waitFor(() => sql1(`select count(*) from ntf."Matters" where "RecordId" = '${ctx.receipt}'`) === '1', 'the receipt is seen', 30000);
      eq((await list(ctx.keeper.token)).items.length, 0, 'closed: nothing');

      open();
      await check();
      await check();
      eq((await api('GET', '/api/employees/me/preferences', ctx.keeper.token)).notificationsBell, true, 'the flag');
      ok(Number(toCatchUp()) > 0, 'the first morning is still to come');
      eq((await list(ctx.keeper.token)).items.map((n) => n.lineAr).join(), ctx.had.nameAr, 'only what they were told before it was closed');
      eq((await list(ctx.stop.token)).items.map((n) => n.lineAr).join(), ctx.had.nameAr, 'and another storekeeper');

      ctx.fresh = await low('شاي');
      await isTold(ctx.keeper.token, LOW_STOCK, ctx.fresh);
      eq((await mine(ctx.keeper.token, LOW_STOCK)).map((n) => n.lineAr).join(), `${ctx.fresh.nameAr},${ctx.had.nameAr}`, 'the new one, alone');
    });

    await s.proof(3, 'The first morning tells everyone else what is open, one for each kind and stage, and nobody what they have', async () => {
      await api('PUT', `${LIST}/kinds/${LOW_STOCK}`, ctx.stop.token, { isOn: false }, [204]);
      const stopHad = said(await mine(ctx.stop.token, LOW_STOCK));
      await everyMorning({ opening: false }); // what other proofs left for a morning is told before, so that what comes next is the opening's
      eq((await holding(ctx.keeper.token, RETURN, ctx.near)).length, 0, 'a morning before it does not catch up');
      const [cameToAdmin, cameToKeeper] = [await from(admin), await from(ctx.keeper.token)];
      await everyMorning({ opening: true });
      await waitFor(() => toCatchUp() === '0', 'the first morning', 30000);

      const came = await cameToKeeper();
      const lows = came.filter((n) => n.kind === LOW_STOCK);
      eq(lows.length, 1, 'one for the low items');
      ok(lows[0].titleAr.endsWith('تحت حد الطلب') && lows[0].isUnread, `its text, unread: ${lows[0].titleAr}`);
      const inIt = (await one(ctx.keeper.token, lows[0].id)).records.map((r) => r.recordId);
      eq(ctx.open.map((it) => inIt.includes(it.id)).join(), 'true,true', 'the two that fell while it was closed');
      eq([ctx.had, ctx.fresh, ctx.refilled].map((it) => inIt.includes(it.id)).join(), 'false,false,false', 'neither what they have nor what is solved');

      const loans = came.filter((n) => n.kind === RETURN);
      eq(loans.map((n) => n.isLate).sort().join(), 'false,true', 'one for the loans that are near and one for the late');
      eq((await holding(ctx.keeper.token, RETURN, ctx.near)).map((n) => n.isLate).join(), 'false', 'the near one');
      eq((await holding(ctx.keeper.token, RETURN, ctx.late)).map((n) => n.isLate).join(), 'true', 'the late one');
      const of = (n) => `${n.kind} ${n.isLate}`;
      eq(new Set(came.map(of)).size, came.length, 'never two of one kind and stage');
      eq((await mine(ctx.keeper.token, RECEIVED)).length, 0, 'a kind that only informs says nothing of what is past');
      eq(await unread(ctx.keeper.token), (await list(ctx.keeper.token, '?unread=true')).items.length, 'the number');

      eq(said(await cameToAdmin()), '', '«مدير النظام» is told nothing again');
      eq(said(await mine(ctx.stop.token, LOW_STOCK)), stopHad, 'who turned the kind off is not told of it');
      eq((await holding(ctx.stop.token, RETURN, ctx.near)).length, 1, 'but of the others');
      eq((await list(ctx.cook.token)).items.filter((n) => [LOW_STOCK, RETURN].includes(n.kind)).length, 0, 'who may not act is not told');
    });

    await s.proof(4, 'It happens once: the next morning says nothing old again, and a permission gained later brings only what is new', async () => {
      const late = await newUser(admin, 'ntfopenlate', ['Cook']);
      await api('POST', `/api/employees/${late.id}/permissions/grant`, admin, { permission: ORDER, reason: 'KPROOF', expiresAt: null }, [204]);
      late.token = await userToken(admin, late);
      const came = await from(ctx.keeper.token);
      await everyMorning({ opening: true });
      await check();
      eq(said(await came()), '', 'the storekeeper is told nothing');
      eq((await mine(late.token, LOW_STOCK)).length, 0, 'the new holder: nothing old');

      const next = await low('بن');
      await isTold(late.token, LOW_STOCK, next);
      eq((await mine(late.token, LOW_STOCK)).map((n) => n.lineAr).join(), next.nameAr, 'what is new, alone');
    });
  } finally {
    if (closed) open(); // a proof failed between the two
  }

  return s.results;
}
