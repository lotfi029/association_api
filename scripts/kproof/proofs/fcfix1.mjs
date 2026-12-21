// FC-FIX-1 (the families-run review): one proof per finding, each first run against the unfixed API (PROGRESS ## FC-FIX-1).
//
// 1  H1  merges into family B while need lines are added to B and to the source, in parallel, three rounds: no 5xx and
//        zero 40P01 in the API log (AMS_API_LOG). Before the fix the restructure took the family rows FOR UPDATE before the
//        family key, the line writers the key before updating the same row (deadlock).
// 2  H2  a medical line marked Waiting with markBeneficiaryWaiting + markFamilyWaiting: the person's and the family's
//        waiting reason is «انتظار بند احتياج», never the line's note - on the waiting list, read without Health.
// 3  H3  a medical need's document: the family history read without Health carries neither its title nor its file name.
// 4  H4  a family whose name and notes carry an emoji and a CJK character exports a PDF (200, %PDF) and a DOCX (200, PK).
// 5  M1  a declared household size of 60 is refused (400) on create and on edit; the FamilyCaseDataV1 pre-check raises its
//        named message on a size of 60 (run on dev inside a rolled-back transaction).
// 6  M2  (amended by FC-FIX-2 R-M1, the prototype) Cancelled / Fulfilled on add → 400 NeedLine.MustStartOpen; Waiting is allowed.
// 7  M4  a person whose income line is tied to a FULFILLED need line moves out: the line follows without the link, and the
//        target family's money saves back unchanged (no 400 FamilyMoney.NeedLineNotInFamily).
// 8  lows: a line cancelled by its person's death is not reopened (409 NeedLine.BeneficiaryNotActive); a sensitive need
//        filter without Health answers an empty list; ?sections=5 without Health audits the sections actually printed;
//        need notes too long → 400 Need.NotesTooLong.
import { execFileSync } from 'node:child_process';
import { api, eq, familyHead, freshNationalId, log, ok, request, sql, sql1, suite, userToken, MODE, DB } from './lib.mjs';
import { apiLogCount, expectError, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { download } from './ex1.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;
const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');
const SECRET = 'KPROOF-FCFIX سر غسيل كلوي';

export default async function fcfix1(f) {
  const s = suite('fcfix1');
  const { admin } = f.tokens;
  const gov = sql1(`select "Id" from ben."Governorates" where "Code"='01'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const register = async (name, people = [], extra = {}) => (await api('POST', '/api/families', admin, {
    family: { nameAr: name, caseTypeIds: [caseType], governorateId: gov, ...extra }, head: familyHead(`${name} رب`), beneficiaries: people }, [201])).id;
  const headOf = async (fam) => (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => p.isHead).id;
  const reason = { reasonKind: 'Other', reasonText: 'KPROOF-FCFIX إعادة هيكلة' };

  const noHealth = await newUser(admin, 'FCFIX-NOHEALTH', ['Storekeeper']);
  await grantPermission(admin, noHealth, 'Inventory.Beneficiaries.Attachments.View');
  noHealth.token = await userToken(admin, noHealth);
  const nh = noHealth.token;

  // NWF: one need = one item with a type (POST /api/families/{id}/needs); a finance need with no account is enough here.
  const needBody = (categoryId) => ({ beneficiaryId: null, categoryId, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null,
    receiverNationalId: null, receiverPhone: null, periodType: null, amount: 100, accountId: null, expenseCategoryId: null, description: null,
    priority: null, neededBy: null, notes: null });

  await s.proof('1', 'H1: merge ∥ need adds (NWF: one need per add) on the target and the source - no 5xx, zero 40P01', async () => {
    const before = apiLogCount('40P01');
    const statuses = [];
    for (let round = 0; round < 3; round++) {
      const target = await register(`KPROOF-FCFIX هدف ${f.tag} ${round}`);
      const source = await register(`KPROOF-FCFIX مصدر ${f.tag} ${round}`);
      const srcHead = await headOf(source);
      const calls = [
        request('POST', `/api/families/${source}/merge`, { token: admin, body: { intoFamilyId: target, relations: [{ beneficiaryId: srcHead, relation: 'Brother' }], ...reason } }),
        ...Array.from({ length: 6 }, (_, i) => request('POST', `/api/families/${target}/needs`, { token: admin, body: needBody(node(3, 1 + (i % 3))) })),
        ...Array.from({ length: 3 }, () => request('POST', `/api/families/${source}/needs`, { token: admin, body: needBody(node(3, 2)) })),
      ];
      const res = await Promise.all(calls);
      statuses.push(...res.map((r) => r.status));
      eq(sql1(`select "OpenNeedsCount" = (select count(*) from ben."Needs" n where n."FamilyId"=f."Id" and n."Status" = 1) from ben."Families" f where f."Id"='${target}'`), 't', 'target totals = a fresh count of Draft needs (NWF)');
    }
    log(`fcfix1 1: statuses ${statuses.join(',')}`);
    ok(statuses.every((x) => x < 500), 'no 5xx');
    eq(apiLogCount('40P01') - before, 0, '40P01 in the API log during the races');
  });

  await s.proof('2', 'H2: a medical line\'s waiting note never reaches the person / family reason', async () => {
    const fam = await register(`KPROOF-FCFIX طبي ${f.tag}`);
    const head = await headOf(fam);
    const line = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 2) }, [201]);
    await api('POST', `/api/need-lines/${line.lineId}/status`, admin, { status: 'Waiting', note: SECRET, markBeneficiaryWaiting: true, markFamilyWaiting: true }, [204]);
    const stored = sql1(`select coalesce(b."WaitingReason",'∅') || ' | ' || coalesce(f."StatusReason",'∅') from ben."Beneficiaries" b join ben."Families" f on f."Id"=b."FamilyId" where b."Id"='${head}'`);
    log(`fcfix1 2: person | family reason = ${stored}`);
    eq(stored, 'انتظار بند احتياج | انتظار بند احتياج', 'the fixed text on both');
    eq(sql1(`select "StatusNote" from ben."NeedLines" where "Id"='${line.lineId}'`), SECRET, 'the note stays on the line');
    // Only this family's rows: an earlier run against the unfixed API leaves its own copied note on ITS test family.
    const mine = async (kind) => (await api('GET', `/api/waiting-list?kind=${kind}&pageSize=500`, nh)).filter((w) => w.familyId === fam);
    const waiting = [...await mine('beneficiary'), ...await mine('family')];
    eq(waiting.length, 2, 'the person and the family are on the waiting list');
    const lists = JSON.stringify([waiting,
      await api('GET', `/api/families/${fam}/beneficiaries/${head}`, nh), await api('GET', `/api/families/${fam}/history`, nh)]);
    ok(!lists.includes(SECRET), 'no medical note in the waiting lists, the person read or the history (without Health)');
    // An ordinary line still copies its note.
    const plain = await register(`KPROOF-FCFIX عادي ${f.tag}`);
    const pl = await api('POST', `/api/families/${plain}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1) }, [201]);
    await api('POST', `/api/need-lines/${pl.lineId}/status`, admin, { status: 'Waiting', note: 'KPROOF-FCFIX لا يوجد تمويل', markFamilyWaiting: true }, [204]);
    eq(sql1(`select "StatusReason" from ben."Families" where "Id"='${plain}'`), 'KPROOF-FCFIX لا يوجد تمويل', 'an ordinary line keeps copying its note');
    f.fcfix = { medFam: fam, medHead: head, medLine: line };
  });

  await s.proof('3', 'H3: a medical document\'s attachment row is redacted in the history (title, file name)', async () => {
    // NWF: the medical need is made here (proof 2, the need line's waiting note, is retired with the lines).
    const medFam = await register(`KPROOF-FCFIX طبي مستند ${f.tag}`);
    const medNeed = (await api('POST', `/api/families/${medFam}/needs`, admin, { ...needBody(node(1, 1, 2)), beneficiaryId: await headOf(medFam) }, [201])).id;
    const form = new FormData();
    form.append('file', new Blob([PDF], { type: 'application/pdf' }), 'KPROOF-FCFIX-oncology.pdf');
    form.append('documentTypeId', sql1(`select "Id" from ben."DocumentTypes" where "NameAr"='تقرير طبي'`));
    form.append('title', 'KPROOF-FCFIX تقرير أورام');
    const res = await fetch(`${API}/api/needs/${medNeed}/documents`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
    eq(res.status, 200, 'admin uploads the report');
    const hist = JSON.stringify(await api('GET', `/api/families/${medFam}/history`, nh));
    ok(!hist.includes('KPROOF-FCFIX-oncology') && !hist.includes('أورام'), 'neither the file name nor the title in the history without Health');
    const adminHist = JSON.stringify(await api('GET', `/api/families/${medFam}/history`, admin));
    ok(adminHist.includes('KPROOF-FCFIX-oncology'), 'admin still sees it');
  });

  await s.proof('4', 'H4: an emoji / CJK family exports PDF and DOCX', async () => {
    const fam = await register(`KPROOF-FCFIX 😀 أسرة 漢 ${f.tag}`, [], { notes: 'ملاحظة 👍🏽 من واتساب ✅' });
    const pdf = await download(admin, `/api/families/${fam}/export?format=pdf&template=dossier`);
    eq(`${pdf.status}|${pdf.body.subarray(0, 4).toString()}`, '200|%PDF', 'the PDF dossier');
    const form = await download(admin, `/api/families/${fam}/export?format=pdf&template=form`);
    eq(`${form.status}|${form.body.subarray(0, 4).toString()}`, '200|%PDF', 'the PDF form');
    const docx = await download(admin, `/api/families/${fam}/export?format=docx&template=dossier`);
    eq(`${docx.status}|${docx.body.subarray(0, 2).toString()}`, '200|PK', 'the DOCX dossier');
  });

  await s.proof('5', 'M1: household size 60 refused on create and edit; the migration pre-check names the problem', async () => {
    await expectError('POST', '/api/families', admin, {
      family: { nameAr: `KPROOF-FCFIX حجم ${f.tag}`, caseTypeIds: [caseType], governorateId: gov, declaredHouseholdSize: 60 }, head: familyHead('KPROOF-FCFIX رب حجم'), beneficiaries: [] }, 400);
    const fam = await register(`KPROOF-FCFIX حجم ${f.tag}`, [], { declaredHouseholdSize: 4 });
    const g = await api('GET', `/api/families/${fam}`, admin);
    const put = await request('PUT', `/api/families/${fam}`, { token: admin, body: { nameAr: g.nameAr, phone: g.phone, declaredHouseholdSize: 60, address: g.address, notes: g.notes, caseTypeIds: g.caseTypes.map((c) => c.id), priorityId: null } });
    eq(put.status, 400, 'edit to 60 refused');
    const block = `BEGIN; ALTER TABLE ben."Families" DROP CONSTRAINT "CK_Families_HouseholdSize"; UPDATE ben."Families" SET "DeclaredHouseholdSize"=60 WHERE "Id"='${fam}';
      DO $$ BEGIN IF EXISTS (SELECT 1 FROM ben."Families" WHERE "DeclaredHouseholdSize" IS NOT NULL AND "DeclaredHouseholdSize" NOT BETWEEN 1 AND 50) THEN
        RAISE EXCEPTION 'FamilyCaseDataV1: % families have a declared household size outside 1..50 - correct them before the migration (pre-release-2-checks.sql)',
          (SELECT count(*) FROM ben."Families" WHERE "DeclaredHouseholdSize" IS NOT NULL AND "DeclaredHouseholdSize" NOT BETWEEN 1 AND 50); END IF; END $$; ROLLBACK;`;
    const migration = execFileSync('grep', ['-c', 'pre-release-2-checks.sql', 'src/Modules/Beneficiaries/Beneficiaries.Infrastructure/Persistence/Migrations/20261101180347_FamilyCaseDataV1.cs'], { encoding: 'utf8' }).trim();
    eq(migration, '2', 'the migration carries the same pre-check');
    let message = '';
    try { sql(block); } catch (e) { message = String(e.stderr ?? e.message); }
    log(`fcfix1 5: ${message.split('\n').find((l) => l.includes('ERROR')) ?? message}`);
    ok(message.includes('families have a declared household size outside 1..50'), 'the pre-check raises its named message');
    eq(sql1(`select count(*) from pg_constraint where conname='CK_Families_HouseholdSize'`), '1', 'rolled back: the constraint is still there');
  });

  await s.proof('6', 'M2 (amended by FC-FIX-2 R-M1): a line is added Open or Waiting, never Cancelled / Fulfilled', async () => {
    const fam = await register(`KPROOF-FCFIX إضافة ${f.tag}`);
    for (const status of ['Cancelled', 'Fulfilled']) {
      await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1), status }, 400, 'NeedLine.MustStartOpen');
    }
    await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1), status: 'Open' }, [201]);
  });

  await s.proof('7', 'M4: a moved person\'s money line tied to a closed need drops the link; the target saves back', async () => {
    const fam = await register(`KPROOF-FCFIX نقل ${f.tag}`, [{ fullNameAr: 'KPROOF-FCFIX الابن', relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }]);
    const son = (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => !p.isHead).id;
    const line = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(3, 1) }, [201]);
    await api('POST', `/api/need-lines/${line.lineId}/status`, admin, { status: 'Fulfilled', note: null }, [204]);
    const work = sql1(`select "Id" from ben."IncomeTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
    await api('PUT', `/api/families/${fam}/incomes`, admin, { lines: [{ beneficiaryId: son, typeId: work, needLineId: line.lineId, amount: 250 }] }, [200]);
    const move = await api('POST', `/api/families/${fam}/members/move`, admin, {
      beneficiaryIds: [son], target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-FCFIX جديدة ${f.tag}`, caseTypeIds: [caseType], headMemberId: son } },
      relations: [], sourceNewHeadId: null, sourceRelations: null, reasonKind: 'Marriage', reasonText: 'KPROOF-FCFIX نقل' }, [200]);
    const moved = sql1(`select coalesce("NeedLineId"::text,'∅') || ' | ' || "FamilyId" from ben."FamilyIncomes" where "BeneficiaryId"='${son}'`);
    eq(moved, `∅ | ${move.targetFamilyId}`, 'the line moved without its link');
    const read = await api('GET', `/api/families/${move.targetFamilyId}/incomes`, admin);
    await api('PUT', `/api/families/${move.targetFamilyId}/incomes`, admin, { lines: read.lines.map((l) => ({ beneficiaryId: l.beneficiaryId, typeId: l.typeId, needLineId: l.needLineId, amount: l.amount, note: l.note })) }, [200]);
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${line.needId}'`), fam, 'the closed need stayed on the old family');
  });

  await s.proof('8', 'Lows: no reopen after death; sensitive filter → empty; sections audit; need notes 400', async () => {
    const fam = await register(`KPROOF-FCFIX وفاة ${f.tag}`, [{ fullNameAr: 'KPROOF-FCFIX الأب', relation: 'Father', gender: 'Male', nationalId: freshNationalId('Male') }]);
    const father = (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => !p.isHead).id;
    const line = await api('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: father, categoryId: node(1, 1, 2) }, [201]);
    await api('POST', `/api/families/${fam}/beneficiaries/${father}/status`, admin, { status: 'Deceased', reason: 'KPROOF-FCFIX وفاة' }, [204]);
    eq(sql1(`select "Status" from ben."NeedLines" where "Id"='${line.lineId}'`), '5', 'death cancelled the line');
    await expectError('POST', `/api/need-lines/${line.lineId}/status`, admin, { status: 'Open', note: null }, 409, 'NeedLine.BeneficiaryNotActive');
    const filtered = await request('GET', `/api/families?needRootId=${ROOT.medical}&page=0&pageSize=5`, { token: nh });
    eq(`${filtered.status}|${filtered.data?.length}`, '200|0', 'a sensitive filter without Health: an empty list');
    const sk = await newUser(admin, 'FCFIX-EXPORT', ['Storekeeper']);
    await grantPermission(admin, sk, 'Inventory.Beneficiaries.Export');
    const skToken = await userToken(admin, sk);
    const r = await download(skToken, `/api/families/${fam}/export?sections=1,5`);
    eq(r.status, 200, 'export without Health');
    eq(sql1(`select "Sections" || '|' || "IncludeHealth" from ben."FamilyExports" where "ExportNumber"='${r.headers.get('x-export-number')}'`), '1|false', 'the audit row names the printed sections only');
    const need = sql1(`select "Id" from ben."Needs" where "FamilyId"='${fam}' limit 1`);
    await expectError('PUT', `/api/needs/${need}`, admin, { priority: 'Normal', notes: 'x'.repeat(1200) }, 400, 'Need.NotesTooLong');
  });

  log(`fcfix1 mode ${MODE} db ${DB}`);
  return s.results;
}
