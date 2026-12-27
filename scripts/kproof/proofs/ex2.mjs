// FC A5 (plan §6, prompt A5 proofs): DOCX, the case-study form (filled and blank), sections, the health matrix.
//
// 1  The dossier as DOCX: the OpenXML validator reports 0 errors; it holds the same strings as the PDF (family, people,
//    organisation, NED_, money); the header carries the Rowad mark image; the section is right to left (w:bidi), the
//    tables bidiVisual with a repeating header row; Arial.
// 2  LibreOffice renders a DOCX dossier it exports itself (pages 1-2 to PNG); the page count is reported.
// 3  The form, filled: PDF and DOCX - the seven sections in the paper order, the members, the type-by-type budget, the
//    «[×]» boxes from the data (housing, the household needs from open lines, the case types).
// 4  The blank form (Inventory.Beneficiaries.View only - a Storekeeper): PDF and DOCX, no family data, dotted lines.
// 5  Health matrix on the form: with Health the medical table names «متابعة قلب»; without, only the notice - in both formats.
// 6  sections= on the DOCX dossier; a filled DOCX form it exports itself is audited (FamilyExports row, template form).
//
// Proofs 1, 3, 4 and 5 are retired (lib.mjs RETIRED_PROOFS) and never run: 2 and 6 use nothing that they make.
import { execFileSync } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { api, eq, log, ok, sql1, suite, userToken, REPO } from './lib.mjs';
import { grantPermission } from './finlib.mjs';
import { newUser } from './rvlib.mjs';
import { compact, download, pdfForm, pdfText } from './ex1.mjs';
import { ensureMoney, ensureNeeds, ensurePeople } from '../../fc/seed-sample-family.mjs';

const OUT = '/tmp/kproof-ex';

/** The visible text of a DOCX part (document, header or footer), tags removed. */
export function docxText(file, part = 'word/document.xml') {
  const xml = execFileSync('python3', ['-c', `import zipfile,sys; z=zipfile.ZipFile(sys.argv[1]); print(z.read(sys.argv[2]).decode('utf-8'))`, file, part], { encoding: 'utf8' });
  return { xml, text: xml.replace(/<w:br\/>/g, '\n').replace(/<[^>]+>/g, '').replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/[\u200e\u200f\u2066-\u2069]/g, '') };
}

const zipNames = (file) => execFileSync('python3', ['-c', `import zipfile,sys; print('\\n'.join(zipfile.ZipFile(sys.argv[1]).namelist()))`, file], { encoding: 'utf8' }).split('\n');

function validate(files) {
  try {
    const out = execFileSync('dotnet', ['run', '--project', `${REPO}/tools/DocxValidate`, '--', ...files], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
    log(`ex2 validator: ${out.trim().split('\n').filter((l) => l.includes('error(s)')).join(' | ')}`);
    return out;
  } catch (e) {
    return `${e.stdout ?? ''}${e.stderr ?? ''}FAILED`;
  }
}

function libreOffice(file, pngPrefix) {
  const dir = `${OUT}/lo`;
  mkdirSync(dir, { recursive: true });
  execFileSync('soffice', ['--headless', '--convert-to', 'pdf', '--outdir', dir, file], { stdio: 'ignore', timeout: 180000 });
  const pdf = `${dir}/${file.split('/').pop().replace(/\.docx$/, '.pdf')}`;
  const pages = Number(execFileSync('pdfinfo', [pdf], { encoding: 'utf8' }).match(/Pages:\s+(\d+)/)[1]);
  execFileSync('pdftoppm', ['-r', '70', '-png', '-f', '1', '-l', '2', pdf, pngPrefix]);
  return { pdf, pages };
}

export default async function ex2(f) {
  const s = suite('ex2');
  const { admin } = f.tokens;
  mkdirSync(OUT, { recursive: true });
  const sample = await ensurePeople(admin);
  await ensureMoney(admin, sample);
  await ensureNeeds(admin, sample);
  const fam = await api('GET', `/api/families/${sample}`, admin);
  const people = (await api('GET', `/api/families/${sample}/beneficiaries`, admin)).filter((p) => p.status === 'Active');
  const needs = await api('GET', `/api/families/${sample}/needs`, admin);
  const get = async (token, path, name) => {
    const r = await download(token, path);
    if (r.status === 200) writeFileSync(`${OUT}/${name}`, r.body);
    return r;
  };

  await s.proof('1', 'DOCX dossier: validator 0 errors, the PDF\'s strings, the header image, w:bidi, bidiVisual + tblHeader, Arial', async () => {
    const r = await get(admin, `/api/families/${sample}/export?format=docx`, 'dossier.docx');
    eq(r.status, 200, 'status');
    eq(r.headers.get('content-type'), 'application/vnd.openxmlformats-officedocument.wordprocessingml.document', 'content type');
    ok(decodeURIComponent((r.headers.get('content-disposition') ?? '').split(`filename*=UTF-8''`)[1] ?? '') === `ملف-مستفيد-${fam.familyNumber}.docx`, 'file name');
    const v = validate([`${OUT}/dossier.docx`]);
    ok(v.includes('dossier.docx: 0 error(s)'), `validator: ${v.slice(0, 400)}`);
    await get(admin, `/api/families/${sample}/export?format=pdf`, 'dossier-for-docx.pdf');
    const pdf = compact(pdfText(`${OUT}/dossier-for-docx.pdf`));
    const { xml, text } = docxText(`${OUT}/dossier.docx`);
    const header = docxText(`${OUT}/dossier.docx`, zipNames(`${OUT}/dossier.docx`).find((n) => /word\/header\d*\.xml/.test(n))).text;
    const want = [fam.nameAr, ...people.map((p) => p.fullNameAr), ...needs.map((n) => n.number), '3,000 ج.م', '-500 ج.م', 'الاحتياجات الطبية', 'سجل المستفيد'];
    eq(want.filter((w) => !text.includes(w)).join(' | '), '', 'the DOCX holds the strings');
    eq(want.filter((w) => !pdf.includes(compact(pdfForm(w)))).join(' | '), '', '… and so does the PDF (one model)');
    ok(header.includes('رواد للأعمال الخيرية') && header.includes('ملف المستفيد') && header.includes(fam.familyNumber), 'header text');
    const rels = docxText(`${OUT}/dossier.docx`, 'word/_rels/header1.xml.rels').xml;
    ok(/Type="[^"]*\/image"/.test(rels) && zipNames(`${OUT}/dossier.docx`).some((n) => n.endsWith('.png')), 'the header references the mark image (a PNG part)');
    ok(/<w:sectPr>[\s\S]*<w:bidi\s*\/>[\s\S]*<\/w:sectPr>/.test(xml), 'w:bidi on the section');
    ok(xml.includes('<w:bidiVisual />') || xml.includes('<w:bidiVisual/>'), 'w:bidiVisual');
    ok(xml.includes('<w:tblHeader') && xml.includes('<w:cantSplit'), 'tblHeader + cantSplit');
    ok(xml.includes('w:ascii="Arial"') && xml.includes('<w:rtl'), 'Arial + rtl runs');
  });

  await s.proof('2', 'LibreOffice renders the DOCX dossier (pages 1-2 → PNG)', async () => {
    eq((await get(admin, `/api/families/${sample}/export?format=docx`, 'dossier-lo.docx')).status, 200, 'status');
    const { pages } = libreOffice(`${OUT}/dossier-lo.docx`, `${OUT}/lo-dossier`);
    log(`ex2 2: LibreOffice → ${pages} pages`);
    ok(pages >= 3, `${pages} pages`);
  });

  await s.proof('3', 'The filled form, PDF and DOCX: seven sections, members, the budget by type, [×] from the data', async () => {
    eq((await get(admin, `/api/families/${sample}/export?template=form&format=pdf`, 'form.pdf')).status, 200, 'pdf');
    eq((await get(admin, `/api/families/${sample}/export?template=form&format=docx`, 'form.docx')).status, 200, 'docx');
    const pdf = compact(pdfText(`${OUT}/form.pdf`));
    const { text } = docxText(`${OUT}/form.docx`);
    const sections = ['البيانات الأولية للحالة والمستفيد', 'بيانات أفراد الأسرة', 'بيانات الدخل والمصروفات الشهرية', 'الاحتياج الطبي وحالات الزواج بالأسرة', 'وصف السكن والبيئة المحيطة', 'احتياجات الحالة والتصنيف الموصى به', 'توصية المراجع ورأي الباحث الاجتماعي'];
    const order = sections.map((x) => text.indexOf(x));
    ok(order.every((i, k) => i >= 0 && (k === 0 || i > order[k - 1])), `DOCX: the seven sections in order ${order.join(',')}`);
    eq(sections.filter((x) => !pdf.includes(compact(pdfForm(x)))).join(' | '), '', 'PDF: the seven sections');
    eq(people.map((p) => p.fullNameAr).filter((n) => !text.includes(n)).join(' | '), '', 'every active member');
    ok(text.includes('[×] منزل') && text.includes('[×] إيجار') && text.includes('[×] ثلاجة') && text.includes('[×] كفالات أسر') && text.includes('[×] تستحق'), 'boxes from the data');
    ok(text.includes('عمل الأب (الزوج)') && text.includes('2,000 ج.م') && text.includes('3,000 ج.م'), 'budget by type + totals');
    const v = validate([`${OUT}/form.docx`]);
    ok(v.includes('form.docx: 0 error(s)'), `validator: ${v.slice(0, 300)}`);
    execFileSync('pdftoppm', ['-r', '70', '-png', '-f', '1', '-l', '1', `${OUT}/form.pdf`, `${OUT}/form-pdf`]);
    libreOffice(`${OUT}/form.docx`, `${OUT}/lo-form`);
  });

  let sk;
  await s.proof('4', 'The blank form with View only (Storekeeper): PDF and DOCX, no family data, dotted lines', async () => {
    sk = await newUser(admin, 'FC1-NOHEALTH', ['Storekeeper']);
    sk.token = await userToken(admin, sk);
    eq((await get(sk.token, '/api/families/export/blank-form?format=pdf', 'blank.pdf')).status, 200, 'blank pdf');
    const r = await get(sk.token, '/api/families/export/blank-form?format=docx', 'blank.docx');
    eq(r.status, 200, 'blank docx');
    ok(decodeURIComponent((r.headers.get('content-disposition') ?? '').split(`filename*=UTF-8''`)[1] ?? '') === 'استمارة-بحث-حالة-فارغة.docx', 'blank file name');
    const { text } = docxText(`${OUT}/blank.docx`);
    ok(text.includes('رقم المستفيد: ............') && !text.includes(fam.nameAr) && !text.includes('[×]'), 'no family data, nothing ticked');
    ok(compact(pdfText(`${OUT}/blank.pdf`)).includes(compact(pdfForm('استمارة بحث حالة'))), 'the blank PDF');
    const v = validate([`${OUT}/blank.docx`]);
    ok(v.includes('blank.docx: 0 error(s)'), `validator: ${v.slice(0, 300)}`);
    eq(sql1(`select count(*) from ben."FamilyExports" where "ExportNumber"='${r.headers.get('x-export-number')}' and "FamilyId" is null and "Template"='form' and "Format"='docx'`), '1', 'audited (family null)');
    execFileSync('pdftoppm', ['-r', '70', '-png', '-f', '1', '-l', '1', `${OUT}/blank.pdf`, `${OUT}/blank-pdf`]);
  });

  await s.proof('5', 'Health matrix on the form: with Health «متابعة قلب»; without, only the notice - PDF and DOCX', async () => {
    const admPdf = compact(pdfText(`${OUT}/form.pdf`));
    ok(admPdf.includes(compact(pdfForm('متابعة قلب'))) && docxText(`${OUT}/form.docx`).text.includes('متابعة قلب'), 'admin: the medical row in both');
    await grantPermission(admin, sk, 'Inventory.Beneficiaries.Export');
    sk.token = await userToken(admin, sk);
    eq((await get(sk.token, `/api/families/${sample}/export?template=form&format=pdf`, 'form-nohealth.pdf')).status, 200, 'pdf');
    eq((await get(sk.token, `/api/families/${sample}/export?template=form&format=docx`, 'form-nohealth.docx')).status, 200, 'docx');
    const pdf = compact(pdfText(`${OUT}/form-nohealth.pdf`));
    const { text } = docxText(`${OUT}/form-nohealth.docx`);
    for (const [label, t] of [['pdf', pdf], ['docx', compact(text)]]) {
      ok(!t.includes(compact(pdfForm('متابعة قلب'))) && !t.includes(compact('متابعة قلب')) && (t.includes(compact(pdfForm('(الجدول الطبي يتطلب صلاحية البيانات الصحية)'))) || t.includes(compact('(الجدول الطبي يتطلب صلاحية البيانات الصحية)'))), `${label}: no medical row, the notice`);
    }
  });

  await s.proof('6', 'sections= on the DOCX dossier; template form audited', async () => {
    const r = await get(admin, `/api/families/${sample}/export?format=docx&sections=2,6`, 'dossier-2-6.docx');
    eq(r.status, 200, 'status');
    const { text } = docxText(`${OUT}/dossier-2-6.docx`);
    ok(text.includes('أفراد الأسرة') && text.includes('وصف السكن') && !text.includes('سجل المستفيد') && !text.includes('الدخل والمصروفات الشهرية'), 'only sections 2 and 6');
    eq(sql1(`select "Sections" from ben."FamilyExports" where "ExportNumber"='${r.headers.get('x-export-number')}'`), '2,6', 'sections audited');
    const form = await get(admin, `/api/families/${sample}/export?template=form&format=docx`, 'form-audited.docx');
    eq(form.status, 200, 'form status');
    eq(sql1(`select "FamilyId" || '|' || "Template" || '|' || "Format" from ben."FamilyExports" where "ExportNumber"='${form.headers.get('x-export-number')}'`),
      `${sample}|form|docx`, 'the form export audited');
  });

  return s.results;
}
