// SPN phase 5 (the sponsorship engine): the due list, disbursement orders, execution against the fund, delivery.
// Each run makes its own KPROOF data; every program has its own pocket. Standalone: `node spn3.mjs`.
//
//   1  the due list decides funding per program in due order: Member (the sponsor's payments), Advance (a late sponsor - the
//      pocket advances it), Pool (no responsible sponsor), Held (the pocket can't cover it)
//   2  an order: a held row may be ordered (the rest is offered from the general fund when it is paid), mixed kinds 400, a row of
//      another sponsorship 404 Spn.DueNotFound; a taken row leaves the due list and can't be picked again (409 Spn.DueTaken)
//   3  executing with an account pays at once from the program's pocket: with 300 posted a 900 order is 409 Finance.FundShort and
//      stays Prepared; once 900 is posted it is paid and the pocket is empty
//   4  an order without an account waits in Finance («بانتظار الترحيل»): not paid, its delivery can't be confirmed (409
//      Spn.OrderNotPosted), its rows aren't offered again; cancelled there, it is cancelled here and the rows are back
//   5  delivery: delivered needs a proof file (400 Spn.ProofRequired), not received needs a note; the order completes when
//      every line is confirmed; the proof can be downloaded
//   6  goods: executing asks Inventory for one stock issue; delivery waits for it (409 Spn.IssueNotSubmitted); after the
//      issue is submitted the line is confirmed and the order completes
//   7  the family file's aid: one row per payment with its delivery; the goods' stock issue, and a return of it, are not a second
//      row; who may not read sponsorships sees them, unless the sponsorship need is a hidden medical one: then nobody without
//      health sees the payment or the goods; goods amended to another family are its distribution, for who holds health only
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, log, ok, sql, sql1, suite, userToken, waitFor } from './lib.mjs';
import { createAccount, expectError, financeFixture, FUND, grantPermission, pocketOf, postSpnPayment } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { secondApprover } from './spn1.mjs';
import { group, plainItem, unit } from '../inv3/inv3lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const PNG = Buffer.from('89504E470D0A1A0A0000000D49484452000000010000000108060000001F15C4890000000D4944415478DA63F8FFFF3F0005FE02FEA7D2A0D60000000049454E44AE426082', 'hex');

export default async function spn3(f) {
  f.tag ??= `SPO${Date.now().toString(36)}`;
  const s = suite('spn3');
  const admin = f.tokens.admin;
  const tag = `SPO${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const start = sql1(`select ((now() at time zone 'Africa/Cairo')::date - interval '2 month')::date`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));
  const fm = (await financeFixture(f)).tokens.financemanager;
  let cash = null;

  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '0102' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn3' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-SPO أسرة ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  const need = async (familyId, title, amount, from, goods = null) => {
    const id = (await api('POST', `/api/spn/families/${familyId}/needs`, admin, {
      need: { beneficiaryId: null, titleAr: `KPROOF ${title} ${tag}`, kind: 'Repeating', nature: goods ? 'Goods' : 'Cash',
        durationTypeId: monthly, dueDate: from, endDate: null, itemId: goods?.itemId ?? null, warehouseId: goods?.warehouseId ?? null,
        priceSource: 'Manual', notes: null },
      cost: goods ? { quantity: goods.qty, unitPrice: 10, amount: goods.qty * 10 } : { quantity: null, unitPrice: null, amount },
      cashAlternative: null }, [201])).id;
    await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
    /* NOAPP: submit already activated need ${id} */
    return id;
  };
  const member = (sps, label, share, extra = {}) => sponsor(label).then((supplierId) => api('POST', `/api/spn/sponsorships/${sps}/members`, admin, {
    supplierId, share, paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null, ...extra }, [201]))
    .then((r) => r.id);
  const pay = async (sps, memberId, amount) => {
    const id = (await api('POST', `/api/spn/sponsorships/${sps}/payments`, admin, { memberId, amount, paidOn: today, reference: `KPROOF ${tag}`, notes: null }, [201])).id;
    await api('POST', `/api/spn/payments/${id}/confirm`, other, undefined, [204]);
    await postSpnPayment(fm, id, cash);
  };
  const due = (q) => api('GET', `/api/spn/due?${q}`, admin);
  const order = (sponsorshipId, kind, rows, token = admin, codes = [201]) =>
    api('POST', '/api/spn/orders', token, { sponsorshipId, kind, rows: rows.map((r) => ({ assignmentId: r.assignmentId, day: r.day })), notes: `KPROOF ${tag}` }, codes);
  const detail = (id) => api('GET', `/api/spn/orders/${id}`, admin);
  const confirm = async (orderId, lineId, delivered, note, file, token = admin) => {
    const form = new FormData();
    form.set('delivered', String(delivered));
    if (note) form.set('note', note);
    if (file) form.set('file', new Blob([file.bytes]), file.name);
    const r = await fetch(`${BASE}/api/spn/orders/${orderId}/lines/${lineId}/confirm`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
    const text = await r.text();
    return { status: r.status, data: text ? JSON.parse(text) : null };
  };

  // Fixture: sponsorship A (Direct), started two months ago, a cash need of 300 a month; its sponsor pays 300.
  // Sponsorship B (Batch): a Fixed sponsor paying 400, a responsible sponsor who pays nothing (need 200 - Advance), a pool need 150
  // (Pool) and a pool need 100 (Held: the pocket is left with 50).
  const famA = await family(1); const famB = await family(2);
  const a = (await api('POST', '/api/spn/sponsorships', admin, {
    type: 'Direct',
    sponsorship: { nameAr: `KPROOF-كفالة صرف ${tag}`, targetFamilies: null, startDate: start, endDate: null, notes: null },
    sponsor: { supplierId: await sponsor('مباشر'), share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: start, endDate: null, notes: null },
  }, [201])).id;
  const aDetail = await api('GET', `/api/spn/sponsorships/${a}`, admin);
  const fund = await pocketOf(a);
  cash = await createAccount(fm, { nameAr: `KPROOF-SPO خزينة ${tag}`, fundId: FUND.general(), opening: 5000 });
  const aMember = aDetail.members[0].id;
  const aNeed = await need(famA, 'مصروف أ', 300, start);
  await api('POST', `/api/spn/sponsorships/${a}/activate`, admin, undefined, [204]);
  await api('POST', `/api/spn/sponsorships/${a}/assignments`, admin, { needId: aNeed, memberId: null, fromDate: start }, [201]);
  await pay(a, aMember, 300);

  const b = (await api('POST', '/api/spn/sponsorships', admin, {
    type: 'Batch',
    sponsorship: { nameAr: `KPROOF-دفعة صرف ${tag}`, targetFamilies: 5, startDate: today, endDate: null, notes: null },
    sponsor: null,
  }, [201])).id;
  const fixedM = await member(b, 'ثابت', 'Fixed', { durationTypeId: monthly, amount: 400 });
  const respM = await member(b, 'مسؤول', 'Responsible');
  await api('POST', `/api/spn/sponsorships/${b}/activate`, admin, undefined, [204]);
  const bResp = await need(famB, 'مسؤول ب', 200, today);
  const bPool = await need(famB, 'صندوق ب', 150, today);
  const bHeld = await need(famB, 'محجوز ب', 100, today);
  await api('POST', `/api/spn/sponsorships/${b}/assignments`, admin, { needId: bResp, memberId: respM, fromDate: today }, [201]);
  await api('POST', `/api/spn/sponsorships/${b}/assignments`, admin, { needId: bPool, memberId: null, fromDate: today }, [201]);
  await api('POST', `/api/spn/sponsorships/${b}/assignments`, admin, { needId: bHeld, memberId: null, fromDate: today }, [201]);
  await pay(b, fixedM, 400);
  const fundB = await pocketOf(b);
  log(`  fixture: A ${a}, B ${b}`);

  const rowOf = (list, needId, day = null) => list.rows.find((r) => r.needId === needId && (!day || r.day === day));
  let x; let y; let goods;

  await s.proof('1', 'the due list: Member, Advance, Pool and Held, decided per program in due order', async () => {
    const list = await due(`fundId=${fundB}`);
    const own = await due(`fundId=${fund}`);
    const funding = list.rows.map((r) => `${r.titleAr.split(' ')[1]}:${r.funding}:${r.amount}:${r.day}`).join(', ');
    log(`  ${funding}`);
    eq(list.rows.length, 3, 'three rows, none of the other program'); eq(list.to, today, 'up to today');
    eq(own.rows.map((r) => r.funding).join(','), 'Member,Held,Held', 'A: paid, and then its own pocket has nothing left');
    eq(rowOf(list, bResp).funding, 'Advance', 'a late responsible sponsor is advanced');
    eq(rowOf(list, bPool).funding, 'Pool', 'the pool need is paid from the pocket');
    eq(rowOf(list, bHeld).funding, 'Held', 'the pocket has 50 left, so 100 is held');
    eq(Number(list.heldTotal), 100, 'held total'); eq(Number(list.cashTotal), 350, 'cash total (held rows left out)');
    eq(`${list.total} ${Number(list.dueTotal)}`, '3 450', 'total counts the rows; dueTotal is their money');
    eq((await due(`sponsorshipId=${b}`)).rows.length, 3, 'filtered to one sponsorship');
  });

  await s.proof('2', 'an order: mixed and foreign rows are refused, a held one is not; a taken row leaves the list', async () => {
    const list = await due(`fundId=${fundB}`);
    const own = await due(`fundId=${fund}`);
    await expectError('POST', '/api/spn/orders', admin, { sponsorshipId: b, kind: 'Goods', rows: [{ assignmentId: rowOf(list, bPool).assignmentId, day: today }], notes: null }, 400, 'Spn.OrderMixedKinds');
    await expectError('POST', '/api/spn/orders', admin, { sponsorshipId: b, kind: 'Cash', rows: [{ assignmentId: rowOf(own, aNeed).assignmentId, day: start }], notes: null }, 404, 'Spn.DueNotFound');
    await expectError('POST', '/api/spn/orders', admin, { sponsorshipId: b, kind: 'Cash', rows: [], notes: null }, 400);
    x = (await order(a, 'Cash', own.rows)).id;
    const d = await detail(x);
    ok(/^SPO_\d{6}$/.test(d.order.number), `number ${d.order.number}`);
    eq(d.order.status, 'Prepared', 'Prepared'); eq(Number(d.order.total), 900, 'total 900'); eq(d.lines.length, 3, 'three lines');
    eq(d.lines.map((l) => l.fundedBy).join(','), 'Member,Advance,Advance', 'funding frozen on the lines, the held ones as what they are once paid');
    eq((await due(`fundId=${fund}`)).rows.length, 0, 'taken rows leave the due list');
    await expectError('POST', '/api/spn/orders', admin, { sponsorshipId: a, kind: 'Cash', rows: [{ assignmentId: rowOf(own, aNeed).assignmentId, day: start }], notes: null }, 409, 'Spn.DueTaken');
    y = (await order(b, 'Cash', [rowOf(list, bHeld)])).id;
  });

  await s.proof('3', 'execute pays from the program\'s pocket', async () => {
    ok((await api('GET', `/api/spn/orders?sponsorshipId=${a}`, other))[0].canExecute, 'another can execute');
    const short = await expectError('POST', `/api/spn/orders/${x}/execute`, other, { accountId: cash, consent: null }, 409, 'Finance.FundShort');
    eq(`${short.missing} ${short.canGoBelowZero}`, '600 false', 'what is missing; a pocket never goes below zero');
    eq((await detail(x)).order.status, 'Prepared', 'still Prepared');
    await pay(a, aMember, 600);
    const before = await api('GET', `/api/spn/funds/${fund}/money`, admin);
    await api('POST', `/api/spn/orders/${x}/execute`, other, { accountId: cash, consent: null }, [204]);
    const fundAfter = await api('GET', `/api/spn/funds/${fund}/money`, admin);
    eq(Number(before.balance) - Number(fundAfter.balance), 900, 'the fund spent 900');
    const d = await detail(x);
    eq(d.order.status, 'Executed', 'Executed'); eq(d.order.financeState, 'Posted', 'and paid');
    eq(sql1(`select count(*) from spn."OrderCharges" where "OrderId"='${x}'`), '0', 'the program pays, no sponsor is charged');
  });

  await s.proof('4', 'without an account the order waits in Finance: not paid, not offered again; cancelled there, cancelled here', async () => {
    const open = await due(`fundId=${fundB}`);
    const z = (await order(b, 'Cash', [rowOf(open, bResp), rowOf(open, bPool)])).id;
    await expectError('POST', `/api/spn/orders/${z}/cancel`, admin, { reason: '' }, 400);
    await expectError('POST', `/api/spn/orders/${x}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Spn.OrderCannotCancel');
    const before = await api('GET', `/api/spn/funds/${fundB}/money`, admin);
    await api('POST', `/api/spn/orders/${z}/execute`, other, undefined, [204]);
    const expense = await waitFor(() => sql1(`select "Id" from fin."FinancialTransactions" where "SourceSponsorshipDocumentId"='${z}' and "Status"=1`), 'the Draft expense');
    const waiting = await detail(z);
    eq(`${waiting.order.status} ${waiting.order.financeState}`, 'Executed Waiting', 'waits for posting');
    const money = await api('GET', `/api/spn/funds/${fundB}/money`, admin);
    eq(`${Number(before.balance) - Number(money.balance)} ${Number(money.waiting)}`, '0 350', 'nothing spent yet, 350 waits');
    const early = await confirm(z, waiting.lines[0].id, true, null, { bytes: PNG, name: 'early.png' });
    eq(`${early.status} ${early.data?.title}`, '409 Spn.OrderNotPosted', 'no delivery before the money');
    eq((await due(`fundId=${fundB}`)).rows.length, 0, 'its families are not offered again');
    await expectError('POST', `/api/spn/orders/${z}/cancel`, admin, { reason: 'KPROOF' }, 409, 'Spn.OrderCannotCancel');
    await api('POST', `/api/finance/transactions/${expense}/cancel`, fm, { reason: 'KPROOF لم يُصرف' }, [204]);
    await api('POST', `/api/spn/orders/${z}/cancel`, admin, { reason: 'KPROOF أُلغي في المالية' }, [204]);
    eq((await detail(z)).order.status, 'Cancelled', 'Cancelled');
    const list = await due(`fundId=${fundB}`);
    ok(rowOf(list, bResp) && rowOf(list, bPool), 'the released rows are back');
    await api('POST', `/api/spn/orders/${y}/execute`, other, { accountId: cash, consent: null }, [204]);
    eq((await detail(y)).order.financeState, 'Posted', 'the held row is paid: the pocket has the money now');
  });

  await s.proof('5', 'delivery: a proof or a note per line; the order completes; the proof downloads', async () => {
    const d = await detail(x);
    const [l1, l2, l3] = d.lines;
    let r = await confirm(x, l1.id, true, null, null);
    eq(r.status, 400, 'delivered with no file'); eq(r.data?.title, 'Spn.ProofRequired', 'code');
    r = await confirm(x, l1.id, true, null, { bytes: Buffer.from('not an image'), name: 'x.png' });
    eq(r.status, 400, 'a file that is not what it says');
    r = await confirm(x, l2.id, false, null, null);
    eq(r.status, 400, 'not received needs a note');
    eq((await confirm(x, l1.id, true, null, { bytes: PNG, name: 'proof.png' })).status, 204, 'delivered with a proof');
    eq((await confirm(x, l1.id, true, null, { bytes: PNG, name: 'proof.png' })).data?.title, 'Spn.LineConfirmed', 'once only');
    eq((await confirm(x, l2.id, false, 'KPROOF لم يحضر', null)).status, 204, 'not received with a note');
    eq((await detail(x)).order.status, 'Executed', 'not complete with a line pending');
    eq((await confirm(x, l3.id, true, null, { bytes: PNG, name: 'proof3.png' })).status, 204, 'last line');
    const done = await detail(x);
    eq(done.order.status, 'Completed', 'Completed'); eq(done.order.confirmedCount, 3, 'three confirmed');
    eq(done.lines.find((l) => l.id === l2.id).delivery, 'NotReceived', 'NotReceived kept');
    const file = await fetch(`${BASE}/api/spn/orders/${x}/lines/${l1.id}/proof`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(file.status, 200, 'proof download'); eq(Buffer.from(await file.arrayBuffer()).equals(PNG), true, 'same bytes');
  });

  await s.proof('6', 'goods: one stock issue per family; delivery waits for it to be submitted', async () => {
    const piece = await unit(admin, 'قطعة', 'pc', false);
    const food = await group(admin, 'مواد غذائية');
    const item = await plainItem(admin, `KPROOF أرز كفالة ${tag}`, food, piece, `KP-SPO-${tag}`);
    const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr: `KPROOF مخزن كفالات ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF spn3' })).id;
    const ob = await api('POST', '/api/inventory/opening-balances', admin, { header: { postingDate: today, sourceWarehouseId: null, targetWarehouseId: wh,
      receiptKind: null, supplierId: null, issueTo: null, familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF spn3' },
    lines: [{ itemId: item, uomId: null, qty: 20, rate: 10, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null, serialNumbers: null,
      autoNumber: false, unitIds: null, notes: null }] });
    await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
    const famC = await family(3);
    const c = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة عينية ${tag}`, targetFamilies: null, startDate: today, endDate: null, notes: null },
      sponsor: { supplierId: await sponsor('عيني'), share: 'Full', paysIn: 'Goods', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
    }, [201])).id;
    const gNeed = await need(famC, 'أرز', null, today, { itemId: item, warehouseId: wh, qty: 4 });
    await api('POST', `/api/spn/sponsorships/${c}/activate`, admin, undefined, [204]);
    await api('POST', `/api/spn/sponsorships/${c}/assignments`, admin, { needId: gNeed, memberId: null, fromDate: today }, [201]);
    const list = await due(`sponsorshipId=${c}&kind=Goods`);
    eq(list.rows.length, 1, 'one goods row'); eq(list.rows[0].kind, 'Goods', 'Goods'); eq(Number(list.rows[0].quantity), 4, 'quantity 4');
    ok(list.rows[0].funding !== 'Held', 'goods are never held');
    const g = (await order(c, 'Goods', list.rows)).id;
    /* NOAPP: an order is executed straight from Prepared */
    await api('POST', `/api/spn/orders/${g}/execute`, other, undefined, [204]);
    const issueId = await waitFor(() => sql1(`select "Id" from inv."StockDocuments" where "ExternalRefType"='SponsorOrder' and "FamilyId"='${famC}'`), 'the stock issue');
    const line = (await detail(g)).lines[0];
    ok(line.issueNumber?.startsWith('SI-'), `issue ${line.issueNumber}`); eq(line.issueStatus, 'Draft', 'issue is a Draft');
    const r = await confirm(g, line.id, true, null, { bytes: PNG, name: 'g.png' });
    eq(r.status, 409, 'not before the issue'); eq(r.data?.title, 'Spn.IssueNotSubmitted', 'code');
    await api('POST', `/api/inventory/stock-issues/${issueId}/submit`, admin, {});
    eq(sql1(`select "ActualQty"::numeric(18,3) from inv."StockBalances" where "ItemId"='${item}' and "WarehouseId"='${wh}'`), '16.000', 'stock 20 - 4');
    eq((await confirm(g, line.id, true, null, { bytes: PNG, name: 'g.png' })).status, 204, 'delivered after the issue');
    eq((await detail(g)).order.status, 'Completed', 'Completed');
    goods = { family: famC, issue: issueId, line: line.id, need: gNeed };
  });

  await s.proof('7', 'the family file\'s aid: a row per payment; its goods issue is no second row; a hidden need stays hidden', async () => {
    const aid = async (id, token) => (await api('GET', `/api/families/${id}/aid`, token)).map((r) => ({ ...r, said: `${r.kind} ${r.state}` }));
    const reads = async (label, perms) => {
      const u = await newUser(admin, label, []);
      for (const p of ['Inventory.Beneficiaries.View', ...perms]) await grantPermission(admin, u, p);
      return userToken(admin, u);
    };
    const paid = await aid(famA, admin);
    eq(paid.map((r) => r.said).sort().join(), 'Sponsorship Delivered,Sponsorship Delivered,Sponsorship NotReceived', 'three months, three rows');
    eq(new Set(paid.map((r) => r.dueDate)).size, 3, 'each says its month');
    ok(paid.every((r) => r.openId === a && r.on === today), 'dated by its confirmation; opens its sponsorship');

    eq((await aid(goods.family, admin)).map((r) => `${r.said} ${r.id}`).join(), `Sponsorship Delivered ${goods.line}`, 'the goods: one row');
    const store = await reads('spnaidstore', ['Inventory.StockEntries.View']);
    eq((await aid(goods.family, store)).map((r) => `${r.said} ${r.id}`).join(), `Distribution Submitted ${goods.issue}`, 'without sponsorships: the stock issue');
    eq((await aid(famA, store)).length, 0, 'and no payment');

    // The goods come back: a return carries no reference of its own, the issue it returns says whose it is.
    const back = await api('POST', `/api/inventory/stock-issues/${goods.issue}/return`, admin, undefined, [201]);
    await api('POST', `/api/inventory/stock-issues/${back.id}/submit`, admin, {});
    const sponsors = await reads('spnaidsps', ['Beneficiaries.Sponsorships.View', 'Inventory.StockEntries.View']);
    for (const [who, token] of [['the admin', admin], ['who reads sponsorships', sponsors]])
      eq((await aid(goods.family, token)).map((r) => `${r.said} ${r.id}`).join(), `Sponsorship Delivered ${goods.line}`, `returned goods, ${who}: still one row`);
    eq((await aid(goods.family, store)).map((r) => `${r.said} ${r.id}`).sort().join(), `Distribution Returned ${back.id},Distribution Submitted ${goods.issue}`,
      'returned goods, without sponsorships: the issue and its return');

    sql(`insert into ben."LegacySensitiveIds" ("Id") values ('${goods.need}')`);
    eq((await aid(goods.family, store)).length, 0, 'a hidden need: its issue and return are absent');
    eq((await aid(goods.family, sponsors)).length, 0, 'and so is its payment, for who reads sponsorships');
    eq((await aid(goods.family, admin)).map((r) => `${r.said} ${r.id}`).join(), `Sponsorship Delivered ${goods.line}`, 'with health the payment is there');

    // The issue cancelled (its return first), amended and re-addressed: the payment is not on the second family, so the goods are its
    // distribution; whether the need is a health one can't be told there, so who has no health sees nothing.
    await api('POST', `/api/inventory/stock-issues/${back.id}/cancel`, admin, { reason: 'KPROOF' });
    await api('POST', `/api/inventory/stock-issues/${goods.issue}/cancel`, admin, { reason: 'KPROOF' });
    const moved = await api('POST', `/api/inventory/stock-issues/${goods.issue}/amend`, admin, {}, [201]);
    const famD = await family(4);
    await api('PUT', `/api/inventory/stock-issues/${moved.id}`, admin, {
      postingDate: today, sourceWarehouseId: sql1(`select "SourceWarehouseId" from inv."StockDocuments" where "Id"='${moved.id}'`), targetWarehouseId: null,
      receiptKind: null, supplierId: null, issueTo: 'Family', familyId: famD, beneficiaryId: null, purchaseOrderId: null, reason: null,
      referenceNumber: null, notes: `KPROOF ${tag}` }, [204]);
    await api('POST', `/api/inventory/stock-issues/${moved.id}/submit`, admin, {});
    eq((await aid(famD, admin)).map((r) => `${r.said} ${r.id}`).join(), `Distribution Submitted ${moved.id}`, 'amended to another family: its distribution, for the admin who reads sponsorships');
    eq(`${(await aid(famD, store)).length} ${(await aid(famD, sponsors)).length}`, '0 0', 'and absent without health, with or without sponsorships');
    eq((await aid(goods.family, admin)).map((r) => `${r.said} ${r.id}`).join(), `Sponsorship Delivered ${goods.line}`, 'the first family keeps its one row, the payment');
  });

  return s.results;
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn3({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn3: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
