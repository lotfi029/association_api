// FC-FIX-2 (the final requirements review): one proof per mismatch, each first run against the API before the fix.
//
// 1  R-H1  an inactive family with a person's need, a money line, a need document, housing and research is deleted (204),
//          and none of it is left behind (ERD rule 16) - before, the person's RESTRICT foreign keys made it a 409.
// 2  R-M4  deleting a person who has their own need or money line is 409 FamilyMember.InUse naming them, never a raw FK.
// 3  R-H2  a fulfilled line in N1, a new open N2 for the same person and root: reopening the line moves it into N2, the
//          emptied N1 goes (its document follows), and the stored totals equal a fresh SUM (owner decision D-19).
// 4  R-M1  a line is added as «انتظار» (the prototype): 201, reason «غير متاح حاليًا», the family marked waiting when
//          asked; Cancelled / Fulfilled on add stay 400 NeedLine.MustStartOpen.
// 5  R-H3  MonthlyIncome = TotalIncome (D4): a family PUT with another income keeps the lines' total; removing the last
//          income line sets it to 0.
// 6  R-M2  a new person carries RegisteredOn = today (read and stored); every stored person has one.
// 7  R-M5  deleting a need's last line removes the need with its need-level document (link and attachment row).
// 8  R-M6  without Members.Health, adding a line under the medical root answers like an unknown root (400 Need.RootRequired).
// 9  lows  family notes up to 1000; a line edit that omits quantity / unit cost keeps the line's own; a used root's rules
//          are locked (409 NeedCategory.RulesLocked) while its name still changes.
import { api, eq, familyHead, freshNationalId, log, ok, request, sql1, suite, today, userToken } from './lib.mjs';
import { expectError, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;
const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');

export default async function fcfix2(f) {
  const s = suite('fcfix2');
  const { admin } = f.tokens;
  const gov = sql1(`select "Id" from ben."Governorates" where "Code"='01'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const incomeType = sql1(`select "Id" from ben."IncomeTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const docType = sql1(`select "Id" from ben."DocumentTypes" where "NameAr"='تقرير طبي'`);
  const register = async (name, people = [], extra = {}) => (await api('POST', '/api/families', admin, {
    family: { nameAr: name, caseTypeIds: [caseType], governorateId: gov, ...extra }, head: familyHead(`${name} رب`), beneficiaries: people }, [201])).id;
  const son = (name) => ({ fullNameAr: name, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') });
  const personOf = async (fam, head = false) => (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => p.isHead === head).id;
  const upload = async (needId) => {
    const form = new FormData();
    form.append('file', new Blob([PDF], { type: 'application/pdf' }), 'kproof-fcfix2.pdf');
    form.append('documentTypeId', docType);
    const res = await fetch(`${API}/api/needs/${needId}/documents`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    eq(res.status, 200, 'need document uploaded');
    return (await res.json()).id;
  };

  // NWF: one need = one item with a type (POST /api/families/{id}/needs); a finance need with no account is enough here.
  const addNeed = (fam, o) => api('POST', `/api/families/${fam}/needs`, admin, { beneficiaryId: null, kind: 'Finance', itemId: null, quantity: null,
    warehouseId: null, receiverName: null, receiverNationalId: null, receiverPhone: null, periodType: null, amount: 100, accountId: null,
    expenseCategoryId: null, description: null, priority: null, neededBy: null, notes: null, ...o }, [201]);

  await s.proof('1', 'R-H1: an inactive family with case data is deleted with all of it', async () => {
    const fam = await register(`KPROOF-FCFIX2 حذف ${f.tag}`, [son('KPROOF-FCFIX2 ابن حذف')]);
    const kid = await personOf(fam);
    const need = await addNeed(fam, { beneficiaryId: kid, categoryId: node(1, 1, 2) });
    await upload(need.id);
    await api('PUT', `/api/families/${fam}/incomes`, admin, { lines: [{ beneficiaryId: kid, typeId: incomeType, amount: 300 }] }, [200]);
    await api('PUT', `/api/families/${fam}/housing`, admin, { dwellingType: 'Apartment', tenure: 'Rented', roomsCount: 2 }, [204]);
    await api('PUT', `/api/families/${fam}/research`, admin, { researcherName: 'KPROOF', researcherOpinion: 'Deserving', aidInKind: false, aidCash: true }, [204]);
    await api('POST', `/api/families/${fam}/status`, admin, { status: 'Inactive', reason: 'KPROOF-FCFIX2 حذف' }, [204]);
    const del = await request('DELETE', `/api/families/${fam}`, { token: admin });
    log(`fcfix2 1: DELETE -> ${del.status} ${del.data?.title ?? ''} ${del.data?.detail ?? ''}`);
    eq(del.status, 204, 'the family delete');
    const left = sql1(`select (select count(*) from ben."Needs" where "FamilyId"='${fam}') + (select count(*) from ben."FamilyIncomes" where "FamilyId"='${fam}')
      + (select count(*) from ben."FamilyHousing" where "FamilyId"='${fam}') + (select count(*) from ben."FamilyResearch" where "FamilyId"='${fam}')
      + (select count(*) from ben."Beneficiaries" where "FamilyId"='${fam}') + (select count(*) from ben."Families" where "Id"='${fam}')`);
    eq(left, '0', 'nothing of the family is left');
    const snap = sql1(`select new_values is null and old_values::text like '%caseStudy%' from shared.audit_logs where entity_name='Family' and entity_id='${fam}' and action=3 order by timestamp desc limit 1`);
    eq(snap, 't', 'the Delete audit row carries the case-study snapshot');
  });

  await s.proof('2', 'R-M4: a person with their own need / money line is 409 FamilyMember.InUse, not a raw FK', async () => {
    const fam = await register(`KPROOF-FCFIX2 فرد ${f.tag}`, [son('KPROOF-FCFIX2 ابن فرد')]);
    const kid = await personOf(fam);
    await addNeed(fam, { beneficiaryId: kid, categoryId: node(1, 1, 2) });
    await api('PUT', `/api/families/${fam}/incomes`, admin, { lines: [{ beneficiaryId: kid, typeId: incomeType, amount: 50 }] }, [200]);
    const e = await expectError('DELETE', `/api/families/${fam}/beneficiaries/${kid}`, admin, undefined, 409, 'FamilyMember.InUse');
    log(`fcfix2 2: ${e.detail}`);
    ok((e.detail ?? '').includes('احتياجات') && (e.detail ?? '').includes('بنود دخل ومصروفات'), 'the refusal names the needs and the money lines');
  });

  await s.proof('3', 'R-H2: reopening a fulfilled line moves it into the open need; the emptied need goes', async () => {
    const fam = await register(`KPROOF-FCFIX2 إعادة ${f.tag}`);
    const head = await personOf(fam, true);
    const a = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 2) }, [201]);
    await upload(a.needId);
    await api('POST', `/api/need-lines/${a.lineId}/status`, admin, { status: 'Fulfilled', note: null }, [204]);
    const b = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 3) }, [201]);
    eq(`${b.created}|${b.needId !== a.needId}`, 'true|true', 'a new open need N2');
    const re = await request('POST', `/api/need-lines/${a.lineId}/status`, { token: admin, body: { status: 'Open', note: null } });
    log(`fcfix2 3: reopen -> ${re.status} ${re.data?.title ?? ''}`);
    eq(re.status, 204, 'reopen');
    eq(sql1(`select "NeedId" from ben."NeedLines" where "Id"='${a.lineId}'`), b.needId, 'the line moved into N2');
    eq(sql1(`select count(*) from ben."Needs" where "Id"='${a.needId}'`), '0', 'the emptied N1 is gone');
    eq(sql1(`select count(*) from ben."NeedDocuments" where "NeedId"='${b.needId}'`), '1', 'its document followed');
    eq(sql1(`select f."OpenNeedsCount" = (select count(*) from ben."Needs" n where n."FamilyId"=f."Id" and n."Status" in (1,2,3)) and f."TotalNeedsCount" = (select count(*) from ben."Needs" n where n."FamilyId"=f."Id" and n."Status" <> 5) from ben."Families" f where f."Id"='${fam}'`), 't', 'totals = a fresh count');
  });

  await s.proof('4', 'R-M1: a line is added as Waiting (the prototype); Cancelled / Fulfilled on add are 400', async () => {
    const fam = await register(`KPROOF-FCFIX2 انتظار ${f.tag}`);
    const r = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1), status: 'Waiting', markFamilyWaiting: true }, [201]);
    eq(sql1(`select "Status" || '|' || "StatusNote" from ben."NeedLines" where "Id"='${r.lineId}'`), '2|غير متاح حاليًا', 'the line is Waiting with the prototype reason');
    eq(sql1(`select "Status" || '|' || "StatusReason" || '|' || "WaitingLinesCount" from ben."Families" where "Id"='${fam}'`), '2|غير متاح حاليًا|1', 'the family marked waiting, one waiting line');
    for (const status of ['Cancelled', 'Fulfilled']) {
      await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 2), status }, 400, 'NeedLine.MustStartOpen');
    }
  });

  await s.proof('5', 'R-H3: MonthlyIncome = TotalIncome once income lines exist; 0 when the last one is removed', async () => {
    const fam = await register(`KPROOF-FCFIX2 دخل ${f.tag}`);
    await api('PUT', `/api/families/${fam}/incomes`, admin, { lines: [{ beneficiaryId: null, typeId: incomeType, amount: 1500 }] }, [200]);
    const g = await api('GET', `/api/families/${fam}`, admin);
    await api('PUT', `/api/families/${fam}`, admin, { nameAr: g.nameAr, phone: g.phone, declaredHouseholdSize: g.declaredHouseholdSize, address: g.address, notes: g.notes,
      caseTypeIds: g.caseTypes.map((c) => c.id), priorityId: null, incomeStatusId: g.incomeStatusId, monthlyIncome: 99, incomeSources: g.incomeSources,
      governorateId: gov, centerId: null, villageId: null, benefitsFromFoodBank: false, hasRationCard: false }, [204]);
    eq(sql1(`select "MonthlyIncome" || '|' || "TotalIncome" from ben."Families" where "Id"='${fam}'`), '1500.00|1500.00', 'a typed 99 does not win over the lines');
    await api('PUT', `/api/families/${fam}/incomes`, admin, { lines: [] }, [200]);
    eq(sql1(`select "MonthlyIncome" || '|' || "TotalIncome" from ben."Families" where "Id"='${fam}'`), '0.00|0.00', 'the last line removed → 0');
  });

  await s.proof('6', 'R-M2: a new person has RegisteredOn = today; no stored person lacks one', async () => {
    const fam = await register(`KPROOF-FCFIX2 تسجيل ${f.tag}`);
    const added = await api('POST', `/api/families/${fam}/beneficiaries`, admin, son('KPROOF-FCFIX2 ابن تسجيل'), [201]);
    const id = typeof added === 'string' ? added : added.id;
    const p = await api('GET', `/api/families/${fam}/beneficiaries/${id}`, admin);
    eq(p.registeredOn, today(), 'the person read carries today');
    eq(sql1(`select count(*) from ben."Beneficiaries" where "RegisteredOn" = DATE '0001-01-01'`), '0', 'no placeholder date left');
  });

  await s.proof('7', 'R-M5: a need goes with its last line, its document included', async () => {
    const fam = await register(`KPROOF-FCFIX2 بند ${f.tag}`);
    const head = await personOf(fam, true);
    const l = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 2) }, [201]);
    const doc = await upload(l.needId);
    const att = sql1(`select "AttachmentId" from ben."NeedDocuments" where "Id"='${doc}'`);
    await api('DELETE', `/api/need-lines/${l.lineId}`, admin, undefined, [204]);
    eq(sql1(`select (select count(*) from ben."Needs" where "Id"='${l.needId}') + (select count(*) from ben."NeedDocuments" where "Id"='${doc}') + (select count(*) from ben."Attachments" where "Id"='${att}')`), '0', 'need, link and attachment row gone');
  });

  await s.proof('8', 'R-M6: without Health the medical root answers like an unknown one', async () => {
    const fam = await register(`KPROOF-FCFIX2 صحة ${f.tag}`);
    const u = await newUser(admin, 'FCFIX2-NOHEALTH', ['Storekeeper']);
    await grantPermission(admin, u, 'Inventory.Beneficiaries.Update');
    const t = await userToken(admin, u);
    const head = await personOf(fam, true);
    await expectError('POST', `/api/families/${fam}/need-lines`, t, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 2) }, 400, 'Need.RootRequired');
  });

  await s.proof('9', 'Lows: notes 1000, a line edit keeps omitted values, a used root\'s rules are locked', async () => {
    await register(`KPROOF-FCFIX2 ملاحظات ${f.tag}`, [], { notes: 'م'.repeat(1000) });
    const fam = await register(`KPROOF-FCFIX2 تعديل ${f.tag}`);
    const l = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1), quantity: 3, unitCost: 1234 }, [201]);
    await api('PUT', `/api/need-lines/${l.lineId}`, admin, { categoryId: node(3, 1), description: 'KPROOF-FCFIX2 وصف' }, [204]);
    eq(sql1(`select "Quantity" || '|' || "UnitCost" from ben."NeedLines" where "Id"='${l.lineId}'`), '3.00|1234.00', 'quantity and unit cost kept');
    const root = (await api('POST', '/api/need-categories', admin, { nameAr: `KPROOF-FCFIX2 جذر ${f.tag}`, target: 'Either', isSensitive: false, isSelectable: true }, [201])).id;
    await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: root, categoryId: root }, [201]);
    await expectError('PUT', `/api/need-categories/${root}`, admin, { nameAr: `KPROOF-FCFIX2 جذر ${f.tag}`, target: 'Family', isSensitive: false, isSelectable: true }, 409, 'NeedCategory.RulesLocked');
    await api('PUT', `/api/need-categories/${root}`, admin, { nameAr: `KPROOF-FCFIX2 جذر معدل ${f.tag}`, target: 'Either', isSensitive: false, isSelectable: true }, [204]);
  });

  return s.results;
}
