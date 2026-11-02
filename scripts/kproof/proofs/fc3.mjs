// FC A3 (ERD v4 §4 rules 7-16, H1-H6, review F4): needs - the tree, needs, lines, status and waiting, costs, documents,
// health on every path, lifecycle, the waiting list and the families list's needs filters.
//
// 3.1  Tree: the six roots; a root + child + grandchild; a 4th level 400; root rules on a child 400; a sibling name 409;
//      deactivate; the picker drops a sensitive root without Members.Health.
// 3.2  Lines: the target rule (family-only, person-only), N5 (زواج from 16, singles), a node outside the root 400; a second
//      line joins the open need (created=false); defaults from the node (unit, unit cost).
// 3.3  Status: H3 derivation (Open/InProgress → Open, else Waiting, all Cancelled → Cancelled, else Fulfilled); Waiting
//      needs a reason; W3 marks the person / family only when asked; a closed line is locked except its notes; delete only
//      an Open unlinked line, the need goes with its last line.
// 3.4  Costs: one-time, monthly + yearly ÷ 12 on the need; the family totals = a fresh SUM.
// 3.5  F4 health: without Members.Health - no sensitive need in the list, 404 by id and on writes, a sensitive filter
//      answers an empty list (FC-FIX-1; was 403), no sensitive waiting line, the medical document absent from the attachments list and its download 404, a
//      money line tied to it restricted, the history rows redacted («بيانات صحية مخفية»).
// 3.6  Documents: upload through the attachment pipeline (type, line, the person on the attachment), delete removes link +
//      row.
// 3.7  Lifecycle: death cancels the person's open lines («وفاة»), clears waiting, recomputes; a moved person's open need
//      and attachments follow them.
// 3.8  Waiting list (three kinds, counts) and the list filters (hasOpenNeeds, hasWaitingLines, hasOpenMarriageNeed,
//      needRootId).
// 3.9  6 parallel first lines for one (family, root) → one need.
import { api, eq, familyHead, freshNationalId, log, ok, request, sql1, suite, userToken } from './lib.mjs';
import { expectError, grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { ensureMoney, ensureNeeds, ensurePeople } from '../../fc/seed-sample-family.mjs';

const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', marriage: '0f1c0205-0000-7000-8000-000002000000', appliances: '0f1c0205-0000-7000-8000-000003000000', furniture: '0f1c0205-0000-7000-8000-000005000000' };
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;
const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');

async function upload(token, needId, fields) {
  const form = new FormData();
  form.append('file', new Blob([PDF], { type: 'application/pdf' }), 'kproof.pdf');
  for (const [k, v] of Object.entries(fields)) if (v != null) form.append(k, String(v));
  const res = await fetch(`${API}/api/needs/${needId}/documents`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
  const data = await res.json().catch(() => null);
  log(`  POST /api/needs/${needId}/documents -> ${res.status} ${data?.title ?? ''}`);
  return { status: res.status, data };
}

export default async function fc3(f) {
  const s = suite('fc3');
  const { admin } = f.tokens;
  const gov = sql1(`select "Id" from ben."Governorates" where "Code"='01'`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const single = sql1(`select "Id" from ben."SocialStatuses" where "NameAr"='أعزب/عزباء'`);
  const register = async (name, people = []) => (await api('POST', '/api/families', admin, {
    family: { nameAr: name, caseTypeIds: [caseType], governorateId: gov }, head: familyHead(`${name} رب`), beneficiaries: people }, [201])).id;
  const addLine = (fam, body, expected = [201]) => api('POST', `/api/families/${fam}/need-lines`, admin, body, expected);
  const needsOf = (fam, token = admin) => api('GET', `/api/families/${fam}/needs`, token);

  const sample = await ensurePeople(admin);
  await ensureMoney(admin, sample);
  await ensureNeeds(admin, sample);
  const sampleNeeds = await needsOf(sample);
  const medicalNeed = sampleNeeds.find((n) => n.rootId === ROOT.medical);
  const people = await api('GET', `/api/families/${sample}/beneficiaries`, admin);
  const who = (name) => people.find((p) => p.fullNameAr === name)?.id;

  let noHealth;
  await s.proof('3.1', 'Tree: six roots, three levels max, root rules, sibling names, deactivate, picker hides طبي without Health', async () => {
    const tree = await api('GET', '/api/need-categories/tree', admin);
    ok(['طبي', 'زواج', 'أجهزة', 'نجارة', 'أثاث', 'صيانة'].every((n) => tree.some((r) => r.nameAr === n)), 'the six seeded roots');
    const med = tree.find((r) => r.id === ROOT.medical);
    eq(`${med.children.length}/${med.children[0].children.length}/${med.isSensitive}/${med.target}`, '11/6/true/Beneficiary', 'طبي: 11 × 6, sensitive');
    const root = (await api('POST', '/api/need-categories', admin, { nameAr: `KPROOF-FC3 جذر ${f.tag}`, target: 'Either', isSensitive: false, isSelectable: false }, [201])).id;
    const child = (await api('POST', '/api/need-categories', admin, { parentId: root, nameAr: 'فرع', isSelectable: false }, [201])).id;
    const leaf = (await api('POST', '/api/need-categories', admin, { parentId: child, nameAr: 'ورقة', isSelectable: true, defaultUnit: 'قطعة', defaultUnitCost: 50 }, [201])).id;
    await expectError('POST', '/api/need-categories', admin, { parentId: leaf, nameAr: 'رابع', isSelectable: true }, 400, 'NeedCategory.TooDeep');
    await expectError('POST', '/api/need-categories', admin, { parentId: root, nameAr: 'فرع ب', target: 'Family', isSelectable: true }, 400, 'NeedCategory.RootRulesOnly');
    await expectError('POST', '/api/need-categories', admin, { parentId: root, nameAr: 'فرع', isSelectable: true }, 409, 'NeedCategory.NameTaken');
    await expectError('POST', '/api/need-categories', admin, { nameAr: `KPROOF-FC3 بلا هدف ${f.tag}`, isSelectable: false }, 400, 'NeedCategory.TargetRequired');
    await api('POST', `/api/need-categories/${leaf}/active`, admin, { isActive: false }, [204]);
    const picker = await api('GET', '/api/families/lookups/need-tree', admin);
    const mine = picker.find((r) => r.id === root);
    eq(mine.children[0].children.length, 0, 'the picker hides the inactive leaf');
    noHealth = await newUser(admin, 'FC1-NOHEALTH', ['Storekeeper']);
    await grantPermission(admin, noHealth, 'Inventory.Beneficiaries.Attachments.View');
    noHealth.token = await userToken(admin, noHealth);
    const nhTree = await api('GET', '/api/families/lookups/need-tree', noHealth.token);
    ok(!nhTree.some((r) => r.id === ROOT.medical) && nhTree.some((r) => r.id === ROOT.appliances), 'no طبي without Members.Health');
  });

  await s.proof('3.2', 'Lines: target rule, N5 (16, singles), node outside root 400, second line joins the open need, node defaults', async () => {
    const fam = await register(`KPROOF-FC3 أسرة ${f.tag}`, [
      { fullNameAr: 'KPROOF-FC3 ابنة', relation: 'Daughter', gender: 'Female', nationalId: freshNationalId('Female'), socialStatusId: single },
    ]);
    f.fc3 = { fam };
    const first = await addLine(fam, { rootId: ROOT.appliances, categoryId: node(3, 1) });
    eq(`${first.created}|${/^NED_\d{6}$/.test(first.needNumber)}`, 'true|true', 'a new need, NED_ + 6 digits');
    const second = await addLine(fam, { rootId: ROOT.appliances, categoryId: node(3, 2), quantity: 2 });
    eq(`${second.created}|${second.needId === first.needId}`, 'false|true', 'the second line joins the open need');
    const n = (await needsOf(fam)).find((x) => x.id === first.needId);
    const fridge = n.lines.find((l) => l.categoryId === node(3, 1));
    eq(`${fridge.unit}|${fridge.unitCost}|${fridge.categoryPathAr}`, 'قطعة|9000|أجهزة › ثلاجة', 'defaults from the node + the path');
    eq(n.lines.find((l) => l.categoryId === node(3, 2)).totalCost, 16000, 'total = 2 × 8000');
    const head = (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => p.isHead).id;
    await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, beneficiaryId: head, categoryId: node(3, 1) }, 400, 'Need.TargetFamilyOnly');
    await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, categoryId: node(1, 1, 1) }, 400, 'Need.TargetBeneficiaryOnly');
    await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.appliances, categoryId: node(5, 1) }, 400, 'Need.CategoryNotSelectable');
    await expectError('POST', `/api/families/${fam}/need-lines`, admin, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1) }, 400, 'Need.CategoryNotSelectable');
    // N5 on the sample family: daughter (19, single) yes; child (12) no; married son no.
    await expectError('POST', `/api/families/${sample}/need-lines`, admin, { rootId: ROOT.marriage, beneficiaryId: who('KPROOF-FC الطفل'), categoryId: node(2, 1) }, 409, 'Need.MinAge');
    await expectError('POST', `/api/families/${sample}/need-lines`, admin, { rootId: ROOT.marriage, beneficiaryId: who('KPROOF-FC الابن المتزوج'), categoryId: node(2, 1) }, 409, 'Need.SocialStatus');
    ok(sampleNeeds.some((x) => x.rootId === ROOT.marriage && x.beneficiaryId === who('KPROOF-FC الابنة')), 'the daughter has her زواج need');
  });

  await s.proof('3.3', 'Status: derivation, Waiting reason, W3 marks only when asked, closed line locked but notes, delete rules', async () => {
    const { fam } = f.fc3;
    const need = (await needsOf(fam)).find((x) => x.rootId === ROOT.appliances);
    const [a, b] = need.lines;
    await expectError('POST', `/api/need-lines/${a.id}/status`, admin, { status: 'Waiting' }, 400, 'NeedLine.NoteRequired');
    await api('POST', `/api/need-lines/${a.id}/status`, admin, { status: 'Waiting', note: 'KPROOF لا يوجد تمويل' }, [204]);
    eq(sql1(`select "Status" from ben."Families" where "Id"='${fam}'`), '1', 'the family is NOT marked waiting unless asked (W3)');
    eq((await api('GET', `/api/needs/${need.id}`, admin)).status, 'Open', 'one Open + one Waiting → Open');
    await api('POST', `/api/need-lines/${b.id}/status`, admin, { status: 'Waiting', note: 'KPROOF لا يوجد تمويل', markFamilyWaiting: true }, [204]);
    eq((await api('GET', `/api/needs/${need.id}`, admin)).status, 'Waiting', 'all Waiting → Waiting');
    eq(sql1(`select "Status" || '|' || "WaitingLinesCount" from ben."Families" where "Id"='${fam}'`), '2|2', 'family Waiting (asked), 2 waiting lines');
    await api('POST', `/api/need-lines/${a.id}/status`, admin, { status: 'Fulfilled', note: null }, [204]);
    await api('POST', `/api/need-lines/${b.id}/status`, admin, { status: 'Cancelled', note: 'KPROOF ألغي' }, [204]);
    eq((await api('GET', `/api/needs/${need.id}`, admin)).status, 'Fulfilled', 'Fulfilled + Cancelled → Fulfilled');
    await expectError('PUT', `/api/need-lines/${a.id}`, admin, { categoryId: a.categoryId, quantity: 5 }, 409, 'NeedLine.Closed');
    await api('PUT', `/api/need-lines/${a.id}`, admin, { categoryId: a.categoryId, description: a.description, quantity: a.quantity, unit: a.unit, unitCost: a.unitCost, frequency: a.frequency, priority: a.priority, notes: 'KPROOF ملاحظة بعد التنفيذ' }, [204]);
    eq(sql1(`select "Notes" from ben."NeedLines" where "Id"='${a.id}'`), 'KPROOF ملاحظة بعد التنفيذ', 'notes editable on a closed line');
    await expectError('DELETE', `/api/need-lines/${a.id}`, admin, undefined, 409, 'NeedLine.InUse');
    const lone = await addLine(fam, { rootId: ROOT.furniture, categoryId: node(5, 3) });
    await api('DELETE', `/api/need-lines/${lone.lineId}`, admin, undefined, [204]);
    eq(sql1(`select count(*) from ben."Needs" where "Id"='${lone.needId}'`), '0', 'the need goes with its last line');
    await api('POST', `/api/families/${fam}/status`, admin, { status: 'Active', reason: null }, [204]);
  });

  await s.proof('3.4', 'Costs: one-time, monthly + yearly ÷ 12; family totals = fresh SUM', async () => {
    const fam = await register(`KPROOF-FC3 تكاليف ${f.tag}`);
    const head = (await api('GET', `/api/families/${fam}/beneficiaries`, admin)).find((p) => p.isHead).id;
    await addLine(fam, { rootId: ROOT.appliances, categoryId: node(3, 3), quantity: 1, unitCost: 4500 });
    const m = await addLine(fam, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 2), quantity: 1, unitCost: 300, frequency: 'Monthly' });
    await addLine(fam, { rootId: ROOT.medical, beneficiaryId: head, categoryId: node(1, 1, 5), quantity: 1, unitCost: 1200, frequency: 'Yearly' });
    const n = await api('GET', `/api/needs/${m.needId}`, admin);
    eq(`${n.oneTimeCost}|${n.monthlyCost}`, '0|400', 'medical: 300 + 1200/12');
    eq(sql1(`select "OpenNeedsOneTimeCost" || '|' || "OpenNeedsMonthlyCost" || '|' || "OpenNeedsCount" || '|' || "TotalNeedsCount" from ben."Families" where "Id"='${fam}'`), '4500.00|400.00|2|2', 'family stored totals');
    eq(sql1(`select f."OpenNeedsOneTimeCost" = (select sum(n."OneTimeCost") from ben."Needs" n where n."FamilyId"=f."Id" and n."Status" in (1,2,3)) from ben."Families" f where f."Id"='${fam}'`), 't', '= fresh SUM');
  });

  await s.proof('3.5', 'F4 health: list, by-id, writes, filter, waiting list, attachments, download, money link, history', async () => {
    const nh = noHealth.token;
    const mother = who('KPROOF-FC الأم');
    const medLine = medicalNeed.lines[0].id;
    const doc = await upload(admin, medicalNeed.id, { documentTypeId: sql1(`select "Id" from ben."DocumentTypes" where "NameAr"='تقرير طبي'`), needLineId: medLine, note: 'KPROOF تقرير' });
    eq(doc.status, 200, 'admin uploads the medical report');
    const attachment = sql1(`select "AttachmentId" from ben."NeedDocuments" where "Id"='${doc.data.id}'`);
    ok(!(await needsOf(sample, nh)).some((x) => x.rootId === ROOT.medical), 'no medical need in the list');
    eq((await request('GET', `/api/needs/${medicalNeed.id}`, { token: nh })).status, 404, 'GET need by id 404');
    const put = (await request('PUT', `/api/need-lines/${medLine}`, { token: nh, body: { categoryId: medicalNeed.lines[0].categoryId } })).status;
    ok(put === 403 || put === 404, `PUT line refused (${put}: the route's Update claim first, else 404)`);
    const filtered = await request('GET', `/api/families?needRootId=${ROOT.medical}&page=0&pageSize=5`, { token: nh });
    eq(`${filtered.status}|${filtered.data?.length}`, '200|0', 'sensitive filter: an empty list, like an unknown id (FC-FIX-1)');
    await api('POST', `/api/need-lines/${medLine}/status`, admin, { status: 'Waiting', note: 'KPROOF انتظار علاج' }, [204]);
    const lines = await api('GET', '/api/waiting-list?kind=line', nh);
    ok(!lines.some((l) => l.needId === medicalNeed.id), 'no medical line in the waiting list');
    ok((await api('GET', '/api/waiting-list?kind=line', admin)).some((l) => l.needId === medicalNeed.id), 'admin sees it');
    const atts = await api('GET', `/api/families/${sample}/attachments`, nh);
    ok(!atts.some((a) => a.id === attachment), 'the medical document is absent from the attachments list');
    ok((await api('GET', `/api/families/${sample}/attachments`, admin)).some((a) => a.id === attachment), 'admin sees it');
    eq((await request('GET', `/api/families/${sample}/attachments/${attachment}/content`, { token: nh })).status, 404, 'download 404');
    const exp = await api('GET', `/api/families/${sample}/expenses`, admin);
    const lines2 = exp.lines.map((l) => ({ beneficiaryId: l.beneficiaryId, typeId: l.typeId, needLineId: l.typeAr.startsWith('كشف') ? medLine : l.needLineId, amount: l.amount, note: l.note }));
    await api('PUT', `/api/families/${sample}/expenses`, admin, { lines: lines2 }, [200]);
    const nhExp = await api('GET', `/api/families/${sample}/expenses`, nh);
    const restricted = nhExp.lines.find((l) => l.isRestricted);
    ok(restricted && restricted.needLineId === null && restricted.note === null && restricted.amount === 1500, 'the money line tied to the medical line is restricted');
    eq(nhExp.total, 3500, 'amounts still count (rule 13)');
    const hist = await api('GET', `/api/families/${sample}/history`, nh);
    const red = hist.filter((h) => h.entityId === medicalNeed.id || h.entityId === medLine);
    ok(red.length > 0 && red.every((h) => h.newValues?.redacted === 'بيانات صحية مخفية' && h.changedColumns.length === 0), 'history rows redacted');
    ok(!JSON.stringify(hist).includes('متابعة قلب'), 'no medical text anywhere in the history');
    ok((await api('GET', `/api/families/${sample}/history`, admin)).some((h) => h.entityId === medLine && h.newValues?.Description), 'admin sees the values');
    f.fc3.medDoc = doc.data.id;
    f.fc3.medAttachment = attachment;
  });

  await s.proof('3.6', 'Documents: link + type + line, the attachment carries the person; delete removes link and row', async () => {
    const doc = f.fc3.medDoc;
    const n = await api('GET', `/api/needs/${medicalNeed.id}`, admin);
    const d = n.documents.find((x) => x.id === doc);
    eq(`${d.documentTypeAr}|${d.needLineId === medicalNeed.lines[0].id}`, 'تقرير طبي|true', 'type and line');
    eq(sql1(`select "BeneficiaryId" from ben."Attachments" where "Id"='${f.fc3.medAttachment}'`), who('KPROOF-FC الأم'), 'the attachment is the mother\'s (rule 14)');
    const bad = await upload(admin, medicalNeed.id, { documentTypeId: '00000000-0000-0000-0000-000000000001' });
    eq(bad.status, 400, 'unknown document type 400');
    await api('DELETE', `/api/needs/${medicalNeed.id}/documents/${doc}`, admin, undefined, [204]);
    eq(sql1(`select (select count(*) from ben."NeedDocuments" where "Id"='${doc}') + (select count(*) from ben."Attachments" where "Id"='${f.fc3.medAttachment}')`), '0', 'link and attachment row removed');
  });

  await s.proof('3.7', 'Lifecycle: death cancels open lines («وفاة»), clears waiting; a moved person\'s open need follows', async () => {
    const fam = await register(`KPROOF-FC3 دورة ${f.tag}`, [
      { fullNameAr: 'KPROOF-FC3 الأب', relation: 'Father', gender: 'Male', nationalId: freshNationalId('Male') },
      { fullNameAr: 'KPROOF-FC3 الابن', relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') },
    ]);
    const ppl = await api('GET', `/api/families/${fam}/beneficiaries`, admin);
    const father = ppl.find((p) => p.fullNameAr === 'KPROOF-FC3 الأب').id;
    const son = ppl.find((p) => p.fullNameAr === 'KPROOF-FC3 الابن').id;
    const fl = await addLine(fam, { rootId: ROOT.medical, beneficiaryId: father, categoryId: node(1, 3, 1) });
    await api('POST', `/api/need-lines/${fl.lineId}/status`, admin, { status: 'Waiting', note: 'KPROOF انتظار', markBeneficiaryWaiting: true }, [204]);
    eq(sql1(`select "IsWaiting" from ben."Beneficiaries" where "Id"='${father}'`), 't', 'person marked waiting when asked');
    await api('POST', `/api/families/${fam}/beneficiaries/${father}/status`, admin, { status: 'Deceased', reason: 'KPROOF وفاة', date: null }, [204]);
    eq(sql1(`select "Status" || '|' || "StatusNote" from ben."NeedLines" where "Id"='${fl.lineId}'`), '5|وفاة', 'open line cancelled «وفاة»');
    eq(sql1(`select "IsWaiting" from ben."Beneficiaries" where "Id"='${father}'`), 'f', 'waiting cleared');
    eq(sql1(`select "Status" from ben."Needs" where "Id"='${fl.needId}'`), '5', 'need Cancelled');
    const sl = await addLine(fam, { rootId: ROOT.medical, beneficiaryId: son, categoryId: node(1, 3, 2) });
    const move = await api('POST', `/api/families/${fam}/members/move`, admin, {
      beneficiaryIds: [son], target: { existingFamilyId: null, newFamily: { nameAr: `KPROOF-FC3 جديدة ${f.tag}`, caseTypeIds: [caseType], headMemberId: son } },
      relations: [], sourceNewHeadId: null, sourceRelations: null, reasonKind: 'Marriage', reasonText: 'KPROOF نقل' }, [200]);
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${sl.needId}'`), move.targetFamilyId, 'the son\'s open need moved with him');
    eq(sql1(`select "FamilyId" from ben."Needs" where "Id"='${fl.needId}'`), fam, 'the closed need stays');
    eq(sql1(`select "OpenNeedsCount" from ben."Families" where "Id"='${move.targetFamilyId}'`), '1', 'target recomputed');
  });

  await s.proof('3.8', 'Waiting list kinds + counts; list filters hasOpenNeeds, hasWaitingLines, hasOpenMarriageNeed, needRootId', async () => {
    const counts = await api('GET', '/api/waiting-list/counts', admin);
    const fam = await api('GET', '/api/waiting-list?kind=family', admin);
    const ben = await api('GET', '/api/waiting-list?kind=beneficiary', admin);
    const line = await api('GET', '/api/waiting-list?kind=line', admin);
    eq(`${counts.families}|${counts.beneficiaries}|${counts.lines}`, `${fam.length}|${ben.length}|${line.length}`, 'counts = list lengths');
    ok(line.every((l) => l.kind === 'line' && l.needNumber && l.daysWaiting >= 0), 'line rows');
    await expectError('GET', '/api/waiting-list?kind=other', admin, undefined, 400);
    const marriage = await api('GET', '/api/families?hasOpenMarriageNeed=true&page=0&pageSize=500', admin);
    ok(marriage.some((x) => x.id === sample), 'the sample family has an open marriage need');
    const waitingL = await api('GET', '/api/families?hasWaitingLines=true&page=0&pageSize=500', admin);
    ok(waitingL.every((x) => x.totals.waitingLinesCount > 0) && waitingL.some((x) => x.id === sample), 'has waiting lines');
    const byRoot = await api('GET', `/api/families?needRootId=${ROOT.appliances}&page=0&pageSize=500`, admin);
    ok(byRoot.some((x) => x.id === sample), 'need root filter');
    const none = await api('GET', '/api/families?hasOpenNeeds=false&page=0&pageSize=50', admin);
    ok(none.every((x) => x.totals.openNeedsCount === 0), 'no open needs');
  });

  await s.proof('3.9', '6 parallel first lines for one (family, root) → exactly one need', async () => {
    const fam = await register(`KPROOF-FC3 توازي ${f.tag}`);
    const res = await Promise.all(Array.from({ length: 6 }, (_, i) => request('POST', `/api/families/${fam}/need-lines`, { token: admin, body: { rootId: ROOT.furniture, categoryId: node(5, 1 + (i % 4)) } })));
    log(`fc3 3.9: ${res.map((r) => r.status).join(',')}`);
    ok(res.every((r) => r.status === 201), 'all 201');
    eq(sql1(`select count(*) || '|' || max("LinesCount") from ben."Needs" where "FamilyId"='${fam}'`), '1|6', 'one need with 6 lines');
  });

  return s.results;
}
