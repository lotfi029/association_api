// SPN phases 2/3 (the sponsorship engine, schema spn): needs and their costs, sponsorships, sponsors and assignments.
// Each run makes its own KPROOF data (donors, families, a second approver). Standalone: `node spn1.mjs` (admin only).
//
//   1  a cash need: Draft -> submit -> PendingApproval; the creator can't approve it (409 Spn.SelfApproval); another approves
//   2  the approval limit: a need at or under it is approved on submit
//   3  a price change: from a date after the last approved one, the proposer can't decide it, another approves it
//   4  a direct sponsorship with its Full sponsor: activate, assign an approved need; the need becomes Sponsored; a second
//      assignment of the same need 409 Spn.NeedAlreadyAssigned
//   5  a batch: Fixed + Responsible sponsors, a fixed amount history, assign to the responsible one, reassign to the pool and
//      back; ending the responsible sponsor sends his needs to the pool
//   6  ending an assignment puts its need back to Approved; ending a need ends its live assignment
//   7  close: ends every live member and assignment the same day; writes are refused afterwards (409 Spn.SponsorshipClosed)
import { pathToFileURL } from 'node:url';
import { adminToken, api, eq, fail, familyBody, familyHead, freshNationalId, log, ok, request, sql1, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';

export default async function spn1(f) {
  const s = suite('spn1');
  const admin = f.tokens.admin;
  const tag = `SPN${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const tomorrow = sql1(`select (now() at time zone 'Africa/Cairo')::date + 1`);
  const fundId = sql1(`select "Id" from fin."Funds" where "Kind" = 1`);
  const monthly = sql1(`select "Id" from spn."DurationTypes" where "Unit" = 3 and "Every" = 1 and "IsActive" limit 1`) || fail('no monthly duration type');

  // A second approver (Admin role) - the creator never approves his own need or price change.
  const approver = await secondApprover(admin, tag);
  const other = await userToken(admin, approver);

  const sponsor = async (label) => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: 'DonorIndividual', phone: '0100' + String(Math.floor(Math.random() * 9e6) + 1e6),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF spn1' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const family = async (i) => {
    const name = `KPROOF-SPN أسرة ${tag}-${i}`;
    return (await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id;
  };
  const fam = [await family(1), await family(2), await family(3)];

  const needBody = (title, amount, extra = {}) => ({
    need: { beneficiaryId: null, needLineId: null, titleAr: `KPROOF ${title} ${tag}`, kind: 'Repeating', nature: 'Cash', durationTypeId: monthly,
      dueDate: today, endDate: null, itemId: null, warehouseId: null, priceSource: 'Manual', notes: null, ...extra },
    cost: { quantity: null, unitPrice: null, amount }, cashAlternative: null });
  const newNeed = async (familyId, title, amount) => (await api('POST', `/api/spn/families/${familyId}/needs`, admin, needBody(title, amount), [201])).id;
  const need = (id) => api('GET', `/api/spn/needs/${id}`, admin);
  const approved = async (familyId, title, amount) => {
    const id = await newNeed(familyId, title, amount);
    eq((await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200])).status, 'PendingApproval', 'submitted');
    await api('POST', `/api/spn/needs/${id}/approve`, other, { approve: true, note: null }, [204]);
    return id;
  };
  const settings = await api('GET', '/api/spn/settings', admin);
  const setLimit = (limit) => api('PUT', '/api/spn/settings', admin, { monthSwitchDay: settings.monthSwitchDay, graceDays: settings.graceDays, approvalLimit: limit }, [204]);

  let cashNeed;
  try {
    await setLimit(0);

    await s.proof('1', 'cash need: Draft -> PendingApproval; the creator cannot approve; another does', async () => {
      cashNeed = await newNeed(fam[0], 'مصروف شهري', 500);
      eq((await need(cashNeed)).need.status, 'Draft', 'new need is Draft');
      eq((await api('POST', `/api/spn/needs/${cashNeed}/submit`, admin, undefined, [200])).status, 'PendingApproval', 'submit answers PendingApproval');
      const pending = await api('GET', '/api/spn/needs/pending', admin);
      ok(pending.some((p) => p.needId === cashNeed && p.costId === null && p.canDecide === false), 'listed as pending, creator cannot decide');
      await expectError('POST', `/api/spn/needs/${cashNeed}/approve`, admin, { approve: true, note: null }, 409, 'Spn.SelfApproval');
      await api('POST', `/api/spn/needs/${cashNeed}/approve`, other, { approve: true, note: 'KPROOF' }, [204]);
      const d = await need(cashNeed);
      eq(d.need.status, 'Approved', 'approved'); eq(Number(d.need.currentAmount), 500, 'current amount');
      ok(d.costs.every((c) => c.status === 'Approved'), 'the proposed cost is approved with the need');
      ok(d.events.some((e) => e.kind === 'approved'), 'history records the approval');
    });

    await s.proof('2', 'approval limit: a need under it is approved on submit', async () => {
      await setLimit(1000);
      const id = await newNeed(fam[1], 'ضمن الحد', 300);
      eq((await api('POST', `/api/spn/needs/${id}/submit`, admin, undefined, [200])).status, 'Approved', 'auto-approved');
      const over = await newNeed(fam[1], 'فوق الحد', 1500);
      eq((await api('POST', `/api/spn/needs/${over}/submit`, admin, undefined, [200])).status, 'PendingApproval', 'over the limit waits');
      await setLimit(0);
    });

    await s.proof('3', 'price change: proposed from a later date, decided by another, in force from that date', async () => {
      const costId = (await api('POST', `/api/spn/needs/${cashNeed}/costs`, admin, {
        kind: 'Cost', cost: { quantity: null, unitPrice: null, amount: 650 }, effectiveFrom: tomorrow, reason: 'KPROOF غلاء' }, [201])).id;
      ok((await need(cashNeed)).need.hasPendingCost, 'need shows a pending change');
      await expectError('POST', `/api/spn/needs/${cashNeed}/costs`, admin, {
        kind: 'Cost', cost: { quantity: null, unitPrice: null, amount: 700 }, effectiveFrom: tomorrow, reason: 'KPROOF ثانٍ' }, 409, 'Spn.CostPending');
      await expectError('POST', `/api/spn/costs/${costId}/decide`, admin, { approve: true, note: null }, 409, 'Spn.SelfApproval');
      await api('POST', `/api/spn/costs/${costId}/decide`, other, { approve: true, note: null }, [204]);
      await expectError('POST', `/api/spn/needs/${cashNeed}/costs`, admin, {
        kind: 'Cost', cost: { quantity: null, unitPrice: null, amount: 640 }, effectiveFrom: today, reason: 'KPROOF قبل الأخير' }, 409, 'Spn.CostBeforeLast');
      const d = await need(cashNeed);
      eq(Number(d.need.currentAmount), 500, 'today the old price is still in force');
      const row = d.costs.find((c) => c.id === costId);
      eq(row.status, 'Approved', 'the change is approved'); eq(Number(row.amount), 650, 'new price'); eq(row.effectiveFrom, tomorrow, 'from tomorrow');
      eq(d.need.hasPendingCost, false, 'nothing pending');
    });

    let direct; let directSponsor;
    await s.proof('4', 'direct sponsorship: Full sponsor, activate, assign; the need is Sponsored; no double assignment', async () => {
      directSponsor = await sponsor('مباشر');
      direct = (await api('POST', '/api/spn/sponsorships', admin, {
        type: 'Direct',
        sponsorship: { nameAr: `KPROOF-كفالة مباشرة ${tag}`, fundId, createFund: false, targetFamilies: null, startDate: today, endDate: null, notes: null },
        sponsor: { supplierId: directSponsor, share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null },
      }, [201])).id;
      let d = await api('GET', `/api/spn/sponsorships/${direct}`, admin);
      eq(d.sponsorship.status, 'Draft', 'new sponsorship is Draft'); eq(d.members.length, 1, 'one sponsor'); eq(d.members[0].share, 'Full', 'Full share');
      ok(/^SPS_\d{6}$/.test(d.sponsorship.number), `number ${d.sponsorship.number}`);
      await api('POST', `/api/spn/sponsorships/${direct}/activate`, admin, undefined, [204]);
      await api('POST', `/api/spn/sponsorships/${direct}/assignments`, admin, { needId: cashNeed, memberId: null, fromDate: today }, [201]);
      eq((await need(cashNeed)).need.status, 'Sponsored', 'need is Sponsored');
      await expectError('POST', `/api/spn/sponsorships/${direct}/assignments`, admin, { needId: cashNeed, memberId: null, fromDate: today }, 409, 'Spn.NeedAlreadyAssigned');
      d = await api('GET', `/api/spn/sponsorships/${direct}`, admin);
      eq(d.sponsorship.status, 'Active', 'active'); eq(d.sponsorship.activeNeeds, 1, 'one active need'); eq(d.sponsorship.activeFamilies, 1, 'one family');
      const list = await api('GET', `/api/spn/sponsorships?supplierId=${directSponsor}`, admin);
      eq(list.length, 1, 'listed by its sponsor');
      eq((await api('GET', `/api/spn/needs?sponsorshipId=${direct}`, admin)).length, 1, 'needs filtered by sponsorship');
    });

    let batch; let fixedM; let respM; let batchNeed; let assignment;
    await s.proof('5', 'batch: Fixed + Responsible, amount history, assign, reassign to the pool and back, a leaving sponsor sends his needs to the pool', async () => {
      batch = (await api('POST', '/api/spn/sponsorships', admin, {
        type: 'Batch',
        sponsorship: { nameAr: `KPROOF-دفعة ${tag}`, fundId, createFund: false, targetFamilies: 5, startDate: today, endDate: null, notes: null },
        sponsor: null,
      }, [201])).id;
      await expectError('POST', `/api/spn/sponsorships/${batch}/activate`, admin, undefined, 409, 'Spn.BatchNeedsSponsor');
      fixedM = (await api('POST', `/api/spn/sponsorships/${batch}/members`, admin, {
        supplierId: await sponsor('ثابت'), share: 'Fixed', paysIn: 'Cash', durationTypeId: monthly, amount: 1000, startDate: today, endDate: null, notes: null }, [201])).id;
      respM = (await api('POST', `/api/spn/sponsorships/${batch}/members`, admin, {
        supplierId: await sponsor('مسؤول'), share: 'Responsible', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null }, [201])).id;
      await api('POST', `/api/spn/members/${fixedM}/amounts`, admin, { amount: 1200, effectiveFrom: tomorrow, reason: 'KPROOF زيادة' }, [204]);
      await expectError('POST', `/api/spn/members/${respM}/amounts`, admin, { amount: 1, effectiveFrom: tomorrow, reason: null }, 409, 'Spn.MemberNotFixed');
      await api('POST', `/api/spn/sponsorships/${batch}/activate`, admin, undefined, [204]);
      batchNeed = await approved(fam[2], 'دفعة', 400);
      await expectError('POST', `/api/spn/sponsorships/${batch}/assignments`, admin, { needId: batchNeed, memberId: fixedM, fromDate: today }, 409, 'Spn.MemberNotResponsible');
      assignment = (await api('POST', `/api/spn/sponsorships/${batch}/assignments`, admin, { needId: batchNeed, memberId: respM, fromDate: today }, [201])).id;
      await api('PUT', `/api/spn/assignments/${assignment}`, admin, { memberId: null }, [204]);
      let d = await api('GET', `/api/spn/sponsorships/${batch}`, admin);
      eq(d.assignments.find((a) => a.id === assignment).memberId, null, 'in the pool');
      await api('PUT', `/api/spn/assignments/${assignment}`, admin, { memberId: respM }, [204]);
      const fixed = d.members.find((m) => m.id === fixedM);
      eq(fixed.amounts.length, 2, 'amount history keeps both'); eq(Number(fixed.currentAmount), 1000, 'tomorrow\'s amount not in force yet');
      await api('POST', `/api/spn/members/${respM}/end`, admin, { on: today, reason: 'KPROOF خروج' }, [204]);
      d = await api('GET', `/api/spn/sponsorships/${batch}`, admin);
      const a = d.assignments.find((x) => x.id === assignment);
      eq(a.status, 'Active', 'assignment stays live'); eq(a.memberId, respM, 'still names him - his dues after the end go to the pool through the dues rule (review fix)');
      eq(d.members.find((m) => m.id === respM).status, 'Ended', 'sponsor ended');
      await expectError('PUT', `/api/spn/assignments/${assignment}`, admin, { memberId: respM }, 409, 'Spn.MemberEnded');
    });

    await s.proof('6', 'ending an assignment puts the need back to Approved; ending a need ends its assignment', async () => {
      await api('POST', `/api/spn/assignments/${assignment}/end`, admin, { on: today, reason: 'KPROOF إنهاء تخصيص' }, [204]);
      eq((await need(batchNeed)).need.status, 'Approved', 'need back to Approved');
      eq((await api('GET', `/api/spn/needs?unassigned=true&familyId=${fam[2]}`, admin)).length, 1, 'listed as unassigned');
      const again = (await api('POST', `/api/spn/sponsorships/${batch}/assignments`, admin, { needId: batchNeed, memberId: null, fromDate: today }, [201])).id;
      await api('POST', `/api/spn/needs/${batchNeed}/end`, admin, { on: today, reason: 'KPROOF انتهى الاحتياج' }, [204]);
      eq((await need(batchNeed)).need.status, 'Ended', 'need ended');
      eq(sql1(`select "Status" from spn."Assignments" where "Id" = '${again}'`), '2', 'its assignment ended');
    });

    await s.proof('7', 'close: every live member and assignment ends; writes are refused afterwards', async () => {
      await expectError('POST', `/api/spn/sponsorships/${direct}/close`, admin, { on: today, reason: '' }, 400);
      await api('POST', `/api/spn/sponsorships/${direct}/close`, admin, { on: today, reason: 'KPROOF إغلاق' }, [204]);
      const d = await api('GET', `/api/spn/sponsorships/${direct}`, admin);
      eq(d.sponsorship.status, 'Closed', 'closed');
      ok(d.members.every((m) => m.status === 'Ended'), 'every member ended');
      ok(d.assignments.every((a) => a.status === 'Ended'), 'every assignment ended');
      eq((await need(cashNeed)).need.status, 'Approved', 'its need is Approved again');
      await expectError('POST', `/api/spn/sponsorships/${direct}/members`, admin, {
        supplierId: await sponsor('متأخر'), share: 'Full', paysIn: 'Cash', durationTypeId: null, amount: null, startDate: today, endDate: null, notes: null }, 409, 'Spn.SponsorshipClosed');
    });
  } finally {
    await setLimit(settings.approvalLimit);
  }
  return s.results;
}

/** A KPROOF employee holding the Admin role: { id, userName }. */
export async function secondApprover(admin, tag) {
  const email = 'kproof.spnapprover@local';
  let row = sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = '${email}' limit 1`);
  if (!row) {
    const department = (await api('GET', '/api/departments', admin)).find((d) => d.isActive) ?? fail('no active department');
    await api('POST', '/api/employees', admin, {
      firstNameAr: 'KPROOF', lastNameAr: `معتمد كفالات ${tag}`, nationalId: freshNationalId(), departmentId: department.id,
      hireDate: '2026-01-01', notes: 'KPROOF spn approver', email }, [201]);
    row = sql1(`select "Id", "UserName" from hr."AspNetUsers" where lower("Email") = '${email}' limit 1`);
  }
  const [id, userName] = row.split(' | ');
  if (!(await api('GET', `/api/employees/${id}`, admin)).hasSystemAccess) await userToken(admin, { id, userName });
  const role = (await api('GET', '/api/roles', admin)).find((r) => r.name === 'Admin') ?? fail('no Admin role');
  if (!(await api('GET', `/api/employees/${id}/roles`, admin)).some((r) => r.id === role.id)) {
    await api('POST', `/api/employees/${id}/roles/${role.id}`, admin, undefined, [200, 201, 204]);
    log(`granted Admin to ${userName}`);
  }
  return { id, userName };
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const admin = await adminToken();
  const results = await spn1({ tokens: { admin } });
  const failed = results.filter((r) => !r.pass);
  console.log(`spn1: ${results.length - failed.length}/${results.length} passed`);
  for (const r of failed) console.log(`  FAIL ${r.id} ${r.title}: ${r.error}`);
  process.exit(failed.length ? 1 : 0);
}
