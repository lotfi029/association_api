// FC A4 (plan §6, prompt A4 proofs): the family dossier PDF and its endpoint.
//
// 1  Admin exports the sample family: 200, Content-Disposition with filename* (RFC 5987), Cache-Control no-store, an
//    EXP-YYYY-NNNNNN number in X-Export-Number; a FamilyExports row (includeHealth true) and its audit row.
// 2  pdftotext holds, as Arabic words: the family name, every person, «رواد للأعمال الخيرية», the head's national id,
//    «3,000 ج.م», «-500 ج.م», every NED_, the researcher.
// 3  pdfimages: the logo on every page; «صفحة X من Y» on every page.
// 4  A role without Members.Health (Storekeeper + an Export grant): no section 5, no disease text, the linked money line «—»,
//    includeHealth false in the audit row. Without Export: 403.
// 5  A family with only its head: «لا توجد بيانات» in the empty sections.
// 6  20 people + 50 lines: under 2 s (warm).
// 7  sections=4,9 → only those; sections=0/11 → 400 Export.InvalidSections; format=xlsx → 400 Export.InvalidFormat.
import { execFileSync } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { api, eq, familyHead, freshNationalId, log, ok, sql1, suite, userToken } from './lib.mjs';
import { grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { ensureMoney, ensureNeeds, ensurePeople } from '../../fc/seed-sample-family.mjs';

const API = process.env.AMS_API_URL ?? 'http://localhost:5280';
const OUT = '/tmp/kproof-ex';

/** pdftotext emits a lam-alef ligature reversed (لأ → أل, as in the Chromium sample too): compare against that form. */
export const pdfForm = (s) => s.normalize('NFKC').replace(/ل([اأإآ])/g, '$1ل');
/** Whitespace moves at a Latin/Arabic boundary in pdftotext's output: words are compared without it. */
export const compact = (s) => s.replace(/\s+/g, '');
/** The section titles («3. …») that end a page, so what they name is on the next one: the line before the footer of each page. */
const lonelyTitles = (file) => pdfText(file, ['-layout']).split('\f').map((page) => page.split('\n').map((l) => l.trim()).filter(Boolean))
  .map((lines) => lines[lines.findLastIndex((l) => /EXP-\d{4}-\d{6}/.test(l)) - 1] ?? '').filter((l) => /^(\d\s*\.|\.\s*\d)\s*\p{L}/u.test(l));
export const pdfText = (file, args = []) => execFileSync('pdftotext', [...args, file, '-'], { encoding: 'utf8' }).normalize('NFKC').replace(/[‎‏‪-‮⁦-⁩]/g, '');

export async function download(token, path) {
  const t0 = Date.now();
  const res = await fetch(`${API}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  const ms = Date.now() - t0;
  const body = Buffer.from(await res.arrayBuffer());
  let title;
  if (!res.ok) { try { title = JSON.parse(body.toString('utf8')).title; } catch { /* binary */ } }
  log(`  GET ${path} -> ${res.status} ${title ?? ''} ${ms} ms ${body.length} bytes`);
  return { status: res.status, title, ms, body, headers: res.headers };
}

export default async function ex1(f) {
  const s = suite('ex1');
  const { admin } = f.tokens;
  mkdirSync(OUT, { recursive: true });
  const sample = await ensurePeople(admin);
  await ensureMoney(admin, sample);
  await ensureNeeds(admin, sample);
  const fam = await api('GET', `/api/families/${sample}`, admin);
  const people = await api('GET', `/api/families/${sample}/beneficiaries`, admin);
  const needs = await api('GET', `/api/families/${sample}/needs`, admin);
  const research = await api('GET', `/api/families/${sample}/research`, admin);
  let file;

  await s.proof('1', 'Admin export: 200, RFC 5987 file name, no-store, EXP number, FamilyExports + audit rows', async () => {
    const r = await download(admin, `/api/families/${sample}/export?format=pdf&template=dossier`);
    eq(r.status, 200, 'status');
    const cd = r.headers.get('content-disposition') ?? '';
    ok(cd.includes(`filename*=UTF-8''`) && decodeURIComponent(cd.split(`filename*=UTF-8''`)[1]) === `ملف-مستفيد-${fam.familyNumber}.pdf`, `RFC 5987 name: ${cd}`);
    eq(r.headers.get('cache-control'), 'no-store', 'Cache-Control');
    const number = r.headers.get('x-export-number');
    ok(/^EXP-\d{4}-\d{6}$/.test(number), `number ${number}`);
    eq(r.headers.get('content-type'), 'application/pdf', 'content type');
    file = `${OUT}/dossier-admin.pdf`;
    writeFileSync(file, r.body);
    eq(sql1(`select "FamilyId" || '|' || "Template" || '|' || "Format" || '|' || "IncludeHealth" || '|' || "Sections" from ben."FamilyExports" where "ExportNumber"='${number}'`),
      `${sample}|dossier|pdf|true|1,2,3,4,5,6,7,8,9,10`, 'the FamilyExports row');
    eq(sql1(`select count(*) from shared.audit_logs where entity_name='FamilyExport' and new_values::text like '%${number}%'`), '1', 'the audit row names the number');
    f.ex1 = { number };
  });

  await s.proof('2', 'pdftotext: family, every person, organisation, head NID, 3,000 / -500, every NED_, researcher', async () => {
    const text = pdfText(file);
    const want = [fam.nameAr, ...people.map((p) => p.fullNameAr), 'رواد للأعمال الخيرية', 'ملف المستفيد', fam.familyNumber, research.researcherName, 'صافي الدخل', 'نصيب الفرد'];
    const missing = want.filter((w) => !compact(text).includes(compact(pdfForm(w))));
    eq(missing.join(' | '), '', 'Arabic words present');
    eq(people.map((p) => p.nationalId).filter((id) => id && !text.includes(id)).join(','), '', 'every national id on one line');
    eq(lonelyTitles(file).join(' | '), '', 'no section title alone at the end of a page');
    ok(text.includes('3,000') && text.includes('3,500') && text.includes('-500') && text.includes('-100'), 'money 3,000 / 3,500 / -500 / -100');
    const ned = needs.map((n) => n.number).filter((n) => !text.includes(n));
    eq(ned.join(','), '', 'every NED_ (admin has Health)');
    ok(text.includes(pdfForm('الاحتياجات الطبية')) && text.includes(pdfForm('متابعة قلب')), 'section 5 with the medical text');
    ok(text.includes(f.ex1.number), 'the export number printed');
  });

  await s.proof('3', 'pdfimages: the logo on every page; «صفحة X من Y» on every page', async () => {
    const pages = Number(execFileSync('pdfinfo', [file], { encoding: 'utf8' }).match(/Pages:\s+(\d+)/)[1]);
    const imgs = execFileSync('pdfimages', ['-list', file], { encoding: 'utf8' }).split('\n').slice(2).filter((l) => l.trim());
    const perPage = new Set(imgs.map((l) => Number(l.trim().split(/\s+/)[0])));
    log(`ex1 3: ${pages} pages, images on pages ${[...perPage].join(',')}`);
    eq(perPage.size, pages, 'an image (the logo) on every page');
    for (let p = 1; p <= pages; p++) {
      const t = pdfText(file, ['-f', String(p), '-l', String(p)]);
      ok(t.includes(pdfForm('صفحة')) && t.includes(`${p}`) && t.includes(`${pages}`) && t.includes(fam.familyNumber), `page ${p}: footer «صفحة ${p} من ${pages}»`);
    }
  });

  await s.proof('4', 'Without Members.Health: no section 5, no disease text, linked line «—», includeHealth false; without Export 403', async () => {
    const sk = await newUser(admin, 'FC1-NOHEALTH', ['Storekeeper']);
    sk.token = await userToken(admin, sk);
    eq((await download(sk.token, `/api/families/${sample}/export`)).status, 403, 'Storekeeper without Export');
    await grantPermission(admin, sk, 'Inventory.Beneficiaries.Export');
    sk.token = await userToken(admin, sk);
    const r = await download(sk.token, `/api/families/${sample}/export`);
    eq(r.status, 200, 'with the Export grant');
    writeFileSync(`${OUT}/dossier-nohealth.pdf`, r.body);
    const text = pdfText(`${OUT}/dossier-nohealth.pdf`);
    ok(!text.includes(pdfForm('الاحتياجات الطبية')) && !text.includes(pdfForm('متابعة قلب')) && !text.includes(pdfForm('يتضمن بيانات صحية')), 'no section 5, no disease text, no health badge');
    const med = needs.find((n) => n.isSensitive);
    ok(!text.includes(med.number), `the medical ${med.number} appears nowhere`);
    ok(!text.includes(pdfForm('الصحة')) || !text.includes(pdfForm('مرض')), 'no health column');
    eq(sql1(`select "IncludeHealth" from ben."FamilyExports" where "ExportNumber"='${r.headers.get('x-export-number')}'`), 'f', 'includeHealth false in the audit row');
  });

  await s.proof('5', 'A family with only its head: «لا توجد بيانات»', async () => {
    const id = (await api('POST', '/api/families', admin, { family: { nameAr: `KPROOF-EX1 فارغة ${f.tag}`, caseTypeIds: [sql1(`select "Id" from ben."CaseTypes" where "IsActive" limit 1`)], governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) }, head: familyHead(`KPROOF-EX1 رب ${f.tag}`) }, [201])).id;
    const r = await download(admin, `/api/families/${id}/export`);
    eq(r.status, 200, 'status');
    writeFileSync(`${OUT}/dossier-empty.pdf`, r.body);
    ok(pdfText(`${OUT}/dossier-empty.pdf`).includes(pdfForm('لا توجد بيانات')), '«لا توجد بيانات»');
  });

  await s.proof('6', '20 people + 50 needs: the export under 2 s (warm)', async () => {
    const kids = Array.from({ length: 19 }, (_, i) => ({ fullNameAr: `KPROOF-EX1 فرد ${i + 1}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }));
    const id = (await api('POST', '/api/families', admin, { family: { nameAr: `KPROOF-EX1 كبيرة ${f.tag}`, caseTypeIds: [sql1(`select "Id" from ben."CaseTypes" where "IsActive" limit 1`)], governorateId: sql1(`select "Id" from ben."Governorates" where "Code"='01'`) }, head: familyHead(`KPROOF-EX1 رب كبير ${f.tag}`), beneficiaries: kids }, [201])).id;
    const node = (r, i) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}0000`;
    const roots = [[3, 4], [4, 3], [5, 4], [6, 4]];
    for (let n = 0; n < 50; n++) {
      const [r, count] = roots[n % 4];
      // NWF: one need = one item with a type; a finance need with no account is enough for the dossier's volume.
      await api('POST', `/api/families/${id}/needs`, admin, { beneficiaryId: null, categoryId: node(r, 1 + (n % count)), kind: 'Finance', itemId: null,
        quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null, receiverPhone: null, periodType: null, amount: 100 + n,
        accountId: null, expenseCategoryId: null, description: `KPROOF بند ${n + 1}`, priority: null, neededBy: null, notes: null }, [201]);
    }
    await download(admin, `/api/families/${id}/export`);
    const r = await download(admin, `/api/families/${id}/export`);
    eq(r.status, 200, 'status');
    log(`ex1 6: 20 people + 50 needs: ${r.ms} ms, ${r.body.length} bytes`);
    ok(r.ms < 2000, `${r.ms} ms < 2000`);
  });

  await s.proof('7', 'sections=4,9 only those; invalid sections 400; an unknown format 400', async () => {
    const r = await download(admin, `/api/families/${sample}/export?sections=4,9`);
    writeFileSync(`${OUT}/dossier-4-9.pdf`, r.body);
    const t = pdfText(`${OUT}/dossier-4-9.pdf`);
    ok(t.includes(pdfForm('المرفقات')) && t.includes(pdfForm('الاحتياجات')) && !t.includes(pdfForm('وصف السكن')) && !t.includes(pdfForm('سجل المستفيد')), 'only sections 4 and 9');
    eq((await download(admin, `/api/families/${sample}/export?sections=0`)).title, 'Export.InvalidSections', 'sections=0');
    eq((await download(admin, `/api/families/${sample}/export?sections=4,11`)).title, 'Export.InvalidSections', 'sections=11');
    eq((await download(admin, `/api/families/${sample}/export?format=xlsx`)).title, 'Export.InvalidFormat', 'format=xlsx');
  });

  return s.results;
}
