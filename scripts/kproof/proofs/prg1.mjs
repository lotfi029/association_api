// SE-1 (sponsor engine, phase 1): programs, items, commitments, enrollments, shares, the waiting list, exit, history, and
// the monthly sponsorship that lands in its fund's default program. Each proof makes its own KPROOF data in a fresh fund.
//
//   1  a program goes Draft -> Planned -> Active, is listed for its fund, and its history records each step
//   2  commitments: Fixed + PerBeneficiary; a duplicate live sponsor 409 Program.SponsorDuplicate
//   3  enrollments: shares > 100 % 400 Program.SharesOverHundred; the target fills, the next family waits and can't be
//      activated (409 Program.TargetReached);
//      MonthlyCommitted = Fixed + PerBeneficiary × Σ live shares ÷ 100 (checked against psql)
//   4  exit ReduceSponsor: the shares retire, the Fixed sponsor owes less by its part, a waiting family can now be activated
//   5  a monthly sponsorship lands in the fund's default program (commitment + enrollment + 100 % share); a linked commitment
//      can't be amended (409 Program.CommitmentLinked); suspending the sponsorship pauses both; cancelling it ends both
//   6  close: a reason is required, then writes are refused (409 Program.Closed)
//   7  gates: the Storekeeper gets 403 on the list and on create
import { api, eq, fail, familyBody, familyHead, log, request, sql1, suite } from './lib.mjs';
import { expectError } from './finlib.mjs';

const pad = (n) => String(n).padStart(2, '0');
const num = (v) => Number(v ?? 0);

export default async function prg1(f) {
  const s = suite('prg1');
  const admin = f.tokens.admin;
  const tag = `PRG${Date.now().toString(36).toUpperCase()}`;
  const today = sql1(`select (now() at time zone 'Africa/Cairo')::date`);
  const cur = `${today.slice(0, 7)}-01`;

  const fundId = (await api('POST', '/api/finance/funds', admin, { code: `PG${Date.now().toString(36).slice(-6).toUpperCase()}`, nameAr: `KPROOF-صندوق برامج ${tag}`, notes: 'KPROOF prg1' }, [201])).id;
  const sponsor = async (label, type = 'DonorIndividual') => (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF-كافل ${label} ${tag}`, supplierType: type, phone: '01000000' + String(Math.floor(Math.random() * 900) + 100),
    email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF prg1' }, [201])).id;
  const social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  const caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  const families = [];
  for (let i = 1; i <= 5; i += 1) {
    const name = `KPROOF-PRG مستفيد ${tag}-${i}`;
    families.push((await api('POST', '/api/families', admin, familyBody({ fullNameAr: name, head: familyHead(name), socialStatusId: social, caseTypeIds: [caseType] }), [201])).id);
  }
  if (sql1(`select count(*) from ben."Families" where "Id" in (${families.map((x) => `'${x}'`).join(',')}) and "Status" = 1`) !== '5') fail('new households are not Active');

  const program = async (name, extra = {}) => (await api('POST', '/api/finance/programs', admin, {
    nameAr: `KPROOF-برنامج ${name} ${tag}`, description: null, fundId, startDate: cur, endDate: null, supportsCash: true, supportsGoods: false,
    allowsCashSubstitution: false, leadTimeDays: null, targetFamilies: null, monthlyBudget: null, eligibleCaseTypeIds: [], eligiblePriorityIds: [],
    maxMonthlyIncome: null, notes: 'KPROOF prg1', ...extra }, [201])).id;
  const base = (id) => `/api/finance/programs/${id}`;
  const addSponsor = (pid, sup, kind, amount, extra = {}) => request('POST', `${base(pid)}/sponsors`, { token: admin, body: {
    sponsorSupplierId: sup, kind, monthlyAmount: amount, startMonth: cur, endMonth: null, isEarmarked: false, notes: null, ...extra } });
  const enroll = (pid, family, shares = [], waiting = false) => request('POST', `${base(pid)}/enrollments`, { token: admin, body: {
    familyId: family, beneficiaryId: null, needLineId: null, waiting, notes: null, shares } });
  const created = (r, what) => { if (r.status !== 201) fail(`${what} -> ${r.status} ${r.data?.title ?? ''} ${r.data?.detail ?? ''}`); return r.data.id; };

  const P = await program('رئيسي', { targetFamilies: 2 });
  let fixedId; let perId; const enr = {};

  await s.proof('1', 'Draft -> Planned -> Active, listed for its fund, history records each step', async () => {
    eq((await api('GET', base(P), admin)).status, 'Draft', 'new program is Draft');
    await api('POST', `${base(P)}/plan`, admin, {}, [204]);
    await api('POST', `${base(P)}/activate`, admin, {}, [204]);
    const d = await api('GET', base(P), admin);
    eq(d.status, 'Active', 'activated'); eq(d.isDefault, false, 'not the default program');
    const list = await api('GET', `/api/finance/programs?fundId=${fundId}`, admin);
    if (!list.some((p) => p.id === P)) fail('program missing from its fund list');
    const kinds = (await api('GET', `${base(P)}/history`, admin)).map((e) => e.kind);
    eq(kinds.filter((k) => k === 'StatusChanged').length, 2, 'two status changes'); for (const k of ['Created']) if (!kinds.includes(k)) fail(`history lacks ${k}: ${kinds.join(',')}`);
  });

  await s.proof('2', 'Fixed + PerBeneficiary commitments; a duplicate live sponsor 409 Program.SponsorDuplicate', async () => {
    const A = await sponsor('ثابت'); const B = await sponsor('لكل مستفيد');
    fixedId = created(await addSponsor(P, A, 'Fixed', 1000), 'fixed sponsor');
    perId = created(await addSponsor(P, B, 'PerBeneficiary', 500), 'per-beneficiary sponsor');
    await expectError('POST', `${base(P)}/sponsors`, admin, { sponsorSupplierId: A, kind: 'Fixed', monthlyAmount: 10, startMonth: cur, endMonth: null, isEarmarked: false, notes: null }, 409, 'Program.SponsorDuplicate');
    const rows = await api('GET', `${base(P)}/sponsors`, admin);
    eq(rows.length, 2, 'two commitments');
    eq(num(rows.find((r) => r.id === fixedId).requiredThisMonth), 1000, 'Fixed owes its amount');
    eq(num(rows.find((r) => r.id === perId).requiredThisMonth), 0, 'PerBeneficiary owes nothing with no share');
  });

  await s.proof('3', 'shares > 100 % refused; the target fills and the next family waits; MonthlyCommitted = psql', async () => {
    const over = await enroll(P, families[0], [{ programSponsorId: fixedId, percent: 60 }, { programSponsorId: perId, percent: 50 }]);
    eq(over.status, 400, 'over 100 %'); eq(over.data?.title, 'Program.SharesOverHundred', 'code');
    enr.a = created(await enroll(P, families[0], [{ programSponsorId: fixedId, percent: 50 }, { programSponsorId: perId, percent: 50 }]), 'enroll A');
    enr.b = created(await enroll(P, families[1], [{ programSponsorId: perId, percent: 100 }]), 'enroll B');
    enr.c = created(await enroll(P, families[2]), 'enroll C (over target)');
    const list = await api('GET', `${base(P)}/enrollments`, admin);
    eq(list.find((e) => e.id === enr.c).status, 'Waiting', 'third family waits (target 2)');
    eq(num(list.find((e) => e.id === enr.a).poolPercent), 0, 'A fully shared');
    eq(num(list.find((e) => e.id === enr.c).poolPercent), 100, 'C on the pool');
    await expectError('POST', `${base(P)}/enrollments/${enr.c}/activate`, admin, undefined, 409, 'Program.TargetReached');
    const d = await api('GET', base(P), admin);
    eq(num(d.monthlyCommitted), 1000 + 500 * 1.5, 'committed = 1000 + 500 × 150 %');
    const sqlPer = num(sql1(`select coalesce(sum(sh."Percent"), 0) from fin."EnrollmentShares" sh join fin."ProgramEnrollments" e on e."Id" = sh."EnrollmentId"
      where sh."ProgramSponsorId" = '${perId}' and sh."IsActive" and e."Status" not in (1, 4)`));
    eq(sqlPer, 150, 'psql: live shares of the PerBeneficiary sponsor');
    eq(d.activeEnrollments, 2, 'two active'); eq(d.waitingEnrollments, 1, 'one waiting');
  });

  await s.proof('4', 'exit ReduceSponsor: shares retire, Fixed owes less by its part, the waiting family can be activated', async () => {
    await expectError('POST', `${base(P)}/enrollments/${enr.a}/exit`, admin, { reason: '', settlement: 'ReduceSponsor' }, 400, null);
    await api('POST', `${base(P)}/enrollments/${enr.a}/exit`, admin, { reason: 'KPROOF خروج', settlement: 'ReduceSponsor' }, [204]);
    eq(num(sql1(`select count(*) from fin."EnrollmentShares" where "EnrollmentId" = '${enr.a}' and "IsActive"`)), 0, 'no live share left');
    const rows = await api('GET', `${base(P)}/sponsors`, admin);
    eq(num(rows.find((r) => r.id === fixedId).monthlyAmount), 500, 'Fixed reduced by 1000 × 50 %');
    eq(num(rows.find((r) => r.id === perId).requiredThisMonth), 500, 'PerBeneficiary follows its live shares (B 100 %)');
    await api('POST', `${base(P)}/enrollments/${enr.c}/activate`, admin, undefined, [204]);
    const list = await api('GET', `${base(P)}/enrollments`, admin);
    eq(list.find((e) => e.id === enr.a).status, 'Exited', 'A exited');
    eq(list.find((e) => e.id === enr.a).exitSettlement, 'ReduceSponsor', 'settlement recorded');
    eq(list.find((e) => e.id === enr.c).status, 'Active', 'C activated');
  });

  await s.proof('5', 'a monthly sponsorship lands in the default program; linked rows follow suspend and cancel', async () => {
    const D = await sponsor('شهري');
    const sp = await api('POST', '/api/finance/sponsorships', admin, {
      model: 2, sponsorSupplierId: D, familyId: families[3], beneficiaryId: null, fundId, categoryId: null, monthlyAmount: 700,
      startMonth: cur, endMonth: null, needLineId: null, markNeedSponsored: false, notes: 'KPROOF prg1' }, [201]);
    const def = (await api('GET', `/api/finance/programs?fundId=${fundId}`, admin)).find((p) => p.isDefault);
    if (!def) fail('no default program for the fund');
    const ps = (await api('GET', `${base(def.id)}/sponsors`, admin)).find((r) => r.sponsorshipId === sp.id);
    if (!ps) fail('no linked commitment');
    eq(ps.kind, 'PerBeneficiary', 'commitment kind'); eq(num(ps.monthlyAmount), 700, 'amount'); eq(ps.status, 'Active', 'active');
    const en = (await api('GET', `${base(def.id)}/enrollments`, admin)).find((e) => e.sponsorshipId === sp.id);
    if (!en) fail('no linked enrollment');
    eq(en.familyId, families[3], 'family'); eq(en.status, 'Active', 'enrollment active'); eq(num(en.poolPercent), 0, '100 % shared');
    eq(num(ps.requiredThisMonth), 700, 'owes 700 this month');
    await expectError('PUT', `${base(def.id)}/sponsors/${ps.id}`, admin, { monthlyAmount: 1, startMonth: cur, endMonth: null, isEarmarked: true, notes: null }, 409, 'Program.CommitmentLinked');
    await api('POST', `/api/finance/sponsorships/${sp.id}/suspend`, admin, { fromDate: cur }, [204]);
    eq(sql1(`select "Status" from fin."ProgramSponsors" where "Id" = '${ps.id}'`), '2', 'commitment Paused');
    eq(sql1(`select "Status" from fin."ProgramEnrollments" where "Id" = '${en.id}'`), '3', 'enrollment Paused');
    await api('POST', `/api/finance/sponsorships/${sp.id}/cancel?lastMonth=${cur}`, admin, { reason: 'KPROOF إلغاء' }, [204]);
    eq(sql1(`select "Status" from fin."ProgramSponsors" where "Id" = '${ps.id}'`), '3', 'commitment Ended');
    eq(sql1(`select "Status" from fin."ProgramEnrollments" where "Id" = '${en.id}'`), '4', 'enrollment Exited');
    eq(num(sql1(`select count(*) from fin."EnrollmentShares" where "EnrollmentId" = '${en.id}' and "IsActive"`)), 0, 'share retired');
  });

  await s.proof('6', 'close needs a reason, then writes are refused (409 Program.Closed)', async () => {
    const Q = await program('للإغلاق');
    await expectError('POST', `${base(Q)}/close`, admin, { reason: '' }, 400, null);
    await api('POST', `${base(Q)}/close`, admin, { reason: 'KPROOF إغلاق' }, [204]);
    const E = await sponsor('بعد الإغلاق');
    const r = await addSponsor(Q, E, 'Fixed', 100);
    eq(r.status, 409, 'closed program refuses a commitment'); eq(r.data?.title, 'Program.Closed', 'code');
  });

  await s.proof('7', 'gates: the Storekeeper gets 403 on the list and on create', async () => {
    const sk = f.tokens.sk;
    eq((await request('GET', '/api/finance/programs', { token: sk })).status, 403, 'list');
    eq((await request('POST', '/api/finance/programs', { token: sk, body: { nameAr: 'x', fundId, startDate: cur, supportsCash: true, supportsGoods: false } })).status, 403, 'create');
  });

  await s.proof('8', 'goods pickers: items by search and by ids, main warehouses only; Storekeeper 403', async () => {
    const items = await api('GET', '/api/finance/programs/lookups/items?search=a', admin);
    eq(Array.isArray(items), true, 'items list');
    const whs = await api('GET', '/api/finance/programs/lookups/warehouses', admin);
    const kitchenStores = num(sql1(`select count(*) from inv."Warehouses" where "KitchenId" is not null`));
    const mains = num(sql1(`select count(*) from inv."Warehouses" where "KitchenId" is null`));
    eq(whs.length, mains, `main warehouses only (${kitchenStores} kitchen stores left out)`);
    if (items.length > 0) {
      const byId = await api('GET', `/api/finance/programs/lookups/items?ids=${items[0].id}`, admin);
      eq(byId.length, 1, 'ids mode'); eq(byId[0].id, items[0].id, 'same item');
    }
    eq((await request('GET', '/api/finance/programs/lookups/warehouses', { token: f.tokens.sk })).status, 403, 'storekeeper');
  });

  log(`prg1 data tag ${tag} (fund ${fundId}, ${pad(1)} program + default)`);
  return s.results;
}
