// SPN-R (a sponsor as a recipient): a need for a sponsor, the supplier checks, no self-sponsorship, the goods issue to a
// sponsor, the sponsors-list count and the vendor-change refusal. Each run makes its own KPROOF data. Standalone: `node spn7.mjs`.
//
//   1  a need for a sponsor: created, approved, listed under ?supplierId, recipient Kind "Sponsor"; a person on it is 400
//   2  a vendor or an unknown supplier can't receive a need (409 Spn.RecipientSupplierVendor, 404/409 not found)
//   3  a deactivated sponsor: a new need is refused (409 Spn.RecipientSupplierInactive); his approved need keeps running
//   4  self-sponsorship: assign to the recipient's own sponsorship, add him as a member, and assign his need where he is
//      already a member → 409 Spn.SelfSponsorship (the reassign check sits under the same sponsorship lock, defensive)
//   5  goods order: executing it makes one Draft SI with IssueTo Sponsor and the sponsor's SupplierId
//   6  the sponsors list counts his live needs; ?recipientSupplierId finds the sponsorship
//   7  a sponsor with a live need of his own can't become a vendor (409 Supplier.HasSponsorships)
//   8  a draft sponsor need refuses a person on edit (400); a user can't create an issue to a sponsor (400 Issue.SponsorNotAvailable)
//   9  the sponsor statement labels his line with his name («جهة n» when names are hidden); issues-by-family leaves sponsor issues out
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, log, ok, sql1, suite, userToken, waitFor } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { secondApprover } from './spn1.mjs';
import { group, plainItem, unit } from '../inv3/inv3lib.mjs';

export default async function spn7(f) {
  const s = suite('spn7');
  const admin = f.tokens.admin;
  const tag = `SP7${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');
  const other = await userToken(admin, await secondApprover(admin, tag));
  const supplierBody = (label, type = 'DonorIndividual') => ({
    nameAr: `KPROOF-${label} ${tag}`, supplierType: type, phone: '0106' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn7' });
  const supplier = async (label, type) => (await api('POST', '/api/suppliers', admin, supplierBody(label, type), [201])).id;
  const needBody = (title, extra = {}, cost = { quantity: null, unitPrice: null, amount: 150 }) => ({
    need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF ${title} ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
      dueDate: today, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null, ...extra },
    cost, cashAlternative: null });
  const sponsorNeed = async (supplierId, title, extra, cost) => {
    const id = (await api('POST', `/api/spn/sponsors/${supplierId}/needs`, admin, needBody(title, extra, cost), [201])).id;
    await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200]);
    if (sql1(`select "Status" from spn."Needs" where "Id"='${id}'`) !== '3') {
      await api('POST', `/api/spn/needs/${id}/approve`, other, { approve: true, note: null }, [204]);
    }
    return id;
  };
  const direct = async (supplierId, label, paysIn = 'Cash') => {
    const id = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Direct',
      sponsorship: { nameAr: `KPROOF-كفالة ${label} ${tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: today, endDate: null, notes: null },
      sponsor: { supplierId, share: 'Full', paysIn, durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
    }, [201])).id;
    const d = await api('GET', `/api/spn/sponsorships/${id}`, admin);
    const fund = d.sponsorship?.fundId ?? d.fundId ?? fail('no fund');
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${fund}' and "IsActive"`), 'the new fund');
    await api('POST', `/api/spn/sponsorships/${id}/activate`, admin, undefined, [204]);
    return { id, memberId: d.members[0].id };
  };

  const recipient = await supplier('جمعية مستفيدة');
  const giver = await supplier('كافل');
  log(`  fixture: recipient ${recipient}, giver ${giver}`);
  let cashNeed;

  await s.proof('1', 'a need for a sponsor: created, approved, listed, Kind Sponsor; a person is 400', async () => {
    cashNeed = await sponsorNeed(recipient, 'مصروف جمعية');
    eq(sql1(`select coalesce("FamilyId"::text,'-')||'|'||"RecipientSupplierId" from spn."Needs" where "Id"='${cashNeed}'`), `-|${recipient}`, 'stored on the sponsor');
    const list = await api('GET', `/api/spn/needs?supplierId=${recipient}`, admin);
    const row = list.find((n) => n.id === cashNeed) ?? fail('not listed');
    eq(row.recipient.kind, 'Sponsor', 'recipient kind'); eq(row.recipient.id, recipient, 'recipient id');
    const head = '01a23ac0-0000-7000-8000-00000000be01'; // refused before any lookup
    await expectError('POST', `/api/spn/sponsors/${recipient}/needs`, admin, needBody('بشخص', { beneficiaryId: head }), 400, 'Spn.SponsorRecipientNoPerson');
  });

  await s.proof('2', 'a vendor or an unknown supplier receives no need', async () => {
    const vendor = await supplier('مورد', 'Vendor');
    await expectError('POST', `/api/spn/sponsors/${vendor}/needs`, admin, needBody('لمورد'), 409, 'Spn.RecipientSupplierVendor');
    const r = await fetchError(admin, '00000000-0000-7000-8000-0000000000e1');
    ok(r.title === 'Spn.RecipientSupplierNotFound', `unknown → ${r.status} ${r.title}`);
  });

  await s.proof('3', 'a deactivated sponsor: no new need, the approved one keeps running', async () => {
    const quiet = await supplier('جمعية موقوفة');
    const kept = await sponsorNeed(quiet, 'قائم');
    await api('PUT', `/api/suppliers/${quiet}/active`, admin, { isActive: false }, [204]);
    await expectError('POST', `/api/spn/sponsors/${quiet}/needs`, admin, needBody('جديد'), 409, 'Spn.RecipientSupplierInactive');
    eq(sql1(`select "Status" from spn."Needs" where "Id"='${kept}'`), '3', 'still Approved');
    const g = await supplier('كافل الموقوفة');
    const sp = await direct(g, 'للموقوفة');
    await api('POST', `/api/spn/sponsorships/${sp.id}/assignments`, admin, { needId: kept, memberId: null, fromDate: today }, [201]);
  });

  await s.proof('4', 'self-sponsorship: assign, add member, assign where he is a member → 409', async () => {
    const self = await direct(recipient, 'ذاتية');
    await expectError('POST', `/api/spn/sponsorships/${self.id}/assignments`, admin, { needId: cashNeed, memberId: null, fromDate: today }, 409, 'Spn.SelfSponsorship');

    const r1 = await supplier('مسؤول');
    const b = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Batch',
      sponsorship: { nameAr: `KPROOF-دفعة ${tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: today, endDate: null, notes: null },
      sponsor: { supplierId: r1, share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
    }, [201])).id;
    const detail = await api('GET', `/api/spn/sponsorships/${b}`, admin);
    const fund = detail.sponsorship?.fundId ?? detail.fundId;
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${fund}' and "IsActive"`), 'the batch fund');
    const m1 = detail.members[0].id;
    await api('POST', `/api/spn/sponsorships/${b}/activate`, admin, undefined, [204]);
    const n2 = await sponsorNeed(recipient, 'مسؤولية');
    const asg = (await api('POST', `/api/spn/sponsorships/${b}/assignments`, admin, { needId: n2, memberId: m1, fromDate: today }, [201])).id;
    const member = { supplierId: recipient, share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null };
    await expectError('POST', `/api/spn/sponsorships/${b}/members`, admin, member, 409, 'Spn.SelfSponsorship');

    // a second batch where the recipient is already a member before the need is assigned: reassign to him is refused
    const c = (await api('POST', '/api/spn/sponsorships', admin, {
      type: 'Batch',
      sponsorship: { nameAr: `KPROOF-دفعة 2 ${tag}`, fundId: null, createFund: true, targetFamilies: null, startDate: today, endDate: null, notes: null },
      sponsor: { supplierId: await supplier('مسؤول 2'), share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
    }, [201])).id;
    const cd = await api('GET', `/api/spn/sponsorships/${c}`, admin);
    await waitFor(() => sql1(`select 1 from fin."Funds" where "Id"='${cd.sponsorship?.fundId ?? cd.fundId}' and "IsActive"`), 'fund 2');
    const self2 = (await api('POST', `/api/spn/sponsorships/${c}/members`, admin, member, [201])).id;
    await api('POST', `/api/spn/sponsorships/${c}/activate`, admin, undefined, [204]);
    const n3 = await sponsorNeed(recipient, 'إعادة إسناد');
    await expectError('POST', `/api/spn/sponsorships/${c}/assignments`, admin, { needId: n3, memberId: cd.members[0].id, fromDate: today }, 409, 'Spn.SelfSponsorship');
    ok(asg, 'the first batch assignment exists');
    eq(sql1(`select count(*) from spn."Assignments" where "NeedId"='${n3}'`), '0', 'nothing assigned');
    ok(self2, 'the recipient joined the second batch');
  });

  await s.proof('5', 'goods order → one Draft SI to the sponsor', async () => {
    const piece = await unit(admin, 'قطعة', 'pc', false);
    const food = await group(admin, 'مواد غذائية');
    const item = await plainItem(admin, `KPROOF سكر كفالة ${tag}`, food, piece, `KP-SP7-${tag}`);
    const wh = (await api('POST', '/api/inventory/warehouses', admin, { code: null, nameAr: `KPROOF مخزن ${tag}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF spn7' })).id;
    const ob = await api('POST', '/api/inventory/opening-balances', admin, { header: { postingDate: today, sourceWarehouseId: null, targetWarehouseId: wh,
      receiptKind: null, supplierId: null, issueTo: null, familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF spn7' },
    lines: [{ itemId: item, uomId: null, qty: 10, rate: 5, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null, serialNumbers: null,
      autoNumber: false, unitIds: null, notes: null }] });
    await api('POST', `/api/inventory/opening-balances/${ob.id}/submit`, admin, {});
    const gNeed = await sponsorNeed(recipient, 'سكر', { nature: 'Goods', itemId: item, warehouseId: wh }, { quantity: 3, unitPrice: 5, amount: 15 });
    const sp = await direct(await supplier('كافل عيني'), 'عينية', 'Goods');
    await api('POST', `/api/spn/sponsorships/${sp.id}/assignments`, admin, { needId: gNeed, memberId: null, fromDate: today }, [201]);
    const list = await api('GET', `/api/spn/due?sponsorshipId=${sp.id}&kind=Goods`, admin);
    eq(list.rows.length, 1, 'one goods row');
    eq(list.rows[0].recipient.kind, 'Sponsor', 'due row recipient');
    const g = (await api('POST', '/api/spn/orders', admin, { sponsorshipId: sp.id, kind: 'Goods',
      rows: list.rows.map((r) => ({ assignmentId: r.assignmentId, day: r.day })), notes: `KPROOF ${tag}` }, [201])).id;
    await api('POST', `/api/spn/orders/${g}/approve`, other, undefined, [204]);
    await api('POST', `/api/spn/orders/${g}/execute`, other, undefined, [204]);
    const si = await waitFor(() => sql1(`select "IssueTo"||'|'||"SupplierId"||'|'||"Status"||'|'||coalesce("FamilyId"::text,'-') from inv."StockDocuments" where "ExternalRefType"='SponsorOrder' and "SupplierId"='${recipient}'`), 'the sponsor issue');
    eq(si, `4|${recipient}|1|-`, 'IssueTo Sponsor, Draft, no family');
    const line = (await api('GET', `/api/spn/orders/${g}`, admin)).lines[0];
    ok(line.issueNumber?.startsWith('SI-'), `issue ${line.issueNumber}`);
  });

  await s.proof('6', 'the sponsors list counts his live needs; the sponsorship filter finds him', async () => {
    const one = await api('GET', `/api/spn/sponsors/${recipient}`, admin);
    ok(one.liveNeedsForSponsor >= 4, `live needs for him: ${one.liveNeedsForSponsor}`);
    const sps = await api('GET', `/api/spn/sponsorships?recipientSupplierId=${recipient}`, admin);
    ok(sps.length >= 2, `${sps.length} sponsorships carry his needs`);
  });

  await s.proof('8', 'a draft sponsor need refuses a person; no user issue to a sponsor', async () => {
    const draft = (await api('POST', `/api/spn/sponsors/${recipient}/needs`, admin, needBody('مسودة'), [201])).id;
    const head = '01a23ac0-0000-7000-8000-00000000be01';
    await expectError('PUT', `/api/spn/needs/${draft}`, admin, needBody('مسودة', { beneficiaryId: head }), 400, 'Spn.SponsorRecipientNoPerson');
    const wh = sql1(`select "Id" from inv."Warehouses" where "IsActive" and "KitchenId" is null limit 1`) || fail('no warehouse');
    await expectError('POST', '/api/inventory/stock-issues', admin, { header: { postingDate: today, sourceWarehouseId: wh, targetWarehouseId: null,
      receiptKind: null, supplierId: recipient, issueTo: 'Sponsor', familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null,
      referenceNumber: null, notes: 'KPROOF spn7' }, lines: [] }, 400, 'Issue.SponsorNotAvailable');
  });

  await s.proof('9', 'the statement names the sponsor recipient; issues-by-family leaves him out', async () => {
    const n = await sponsorNeed(recipient, 'كشف');
    const sp = await direct(giver, 'كشف');
    await api('POST', `/api/spn/sponsorships/${sp.id}/assignments`, admin, { needId: n, memberId: null, fromDate: today }, [201]);
    const name = sql1(`select "NameAr" from sup."Suppliers" where "Id"='${recipient}'`);
    const lines = (await api('GET', `/api/spn/sponsor-statement?sponsorshipId=${sp.id}`, admin)).members.flatMap((m) => m.lines);
    ok(lines.some((l) => l.familyLabel.includes(name)), `labels: ${lines.map((l) => l.familyLabel).join(' / ')}`);
    const hidden = (await api('GET', `/api/spn/sponsor-statement?sponsorshipId=${sp.id}&hideNames=true`, admin)).members.flatMap((m) => m.lines);
    ok(hidden.length && hidden.every((l) => !l.familyLabel.includes(name) && l.familyLabel.startsWith('جهة')), `hidden: ${hidden.map((l) => l.familyLabel).join(' / ')}`);
    const rep = await api('GET', `/api/inventory/reports/issues-by-family?pageSize=500`, admin);
    const rows = Array.isArray(rep) ? rep : (rep.rows ?? rep.items ?? []);
    ok(rows.every((r) => r.familyId && r.familyId !== '00000000-0000-0000-0000-000000000000'), 'every row is a family');
  });

  await s.proof('7', 'a sponsor with a live need of his own can not become a vendor', async () => {
    const body = { ...supplierBody('جمعية مستفيدة'), supplierType: 'Vendor' };
    await expectError('PUT', `/api/suppliers/${recipient}`, admin, body, 409, 'Supplier.HasSponsorships');
  });

  return s.results;
}

async function fetchError(token, supplierId) {
  const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
  const r = await fetch(`${BASE}/api/spn/sponsors/${supplierId}/needs`, { method: 'POST',
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({ need: { beneficiaryId: null, needLineId: null, titleAr: 'KPROOF', kind: 'OneTime', nature: 'Cash', durationTypeId: null,
      dueDate: new Date().toISOString().slice(0, 10), endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null },
    cost: { quantity: null, unitPrice: null, amount: 10 }, cashAlternative: null }) });
  return { status: r.status, title: (await r.json().catch(() => ({}))).title };
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn7({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn7: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
