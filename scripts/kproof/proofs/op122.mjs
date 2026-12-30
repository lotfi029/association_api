// OP-122 (the fixed logo): every file the server makes prints the built-in logo, and the logo upload is retired.
//
// A KPROOF logo row is written by SQL (no route makes one any more) and the profile points at it, as an old upload would have.
// 1  GET / PUT / DELETE /api/organization/letterhead/logo answer 410 Organization.RouteGone in both languages to any signed-in
//    caller, with no replacing route, and change nothing; no token is 401.
// 2  The letterhead read no longer answers hasCustomLogo / logoId.
// 3  Saving the details and the sign-in lines works and leaves LogoId alone.
// 4  A Word export: both page headers carry the built-in logo, and every picture (the faded watermark too) is the one printed
//    before the KPROOF logo was set.
// 5  An Excel export: the printed page and the sheet each have one picture, the faded logo, unchanged by the KPROOF logo.
// LogoId and the association's saved values are put back at the end; the KPROOF logo row stays (BR-007).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, ok, REPO, request, sleep, sql, sql1, suite } from './lib.mjs';
import { pictures, sha256, zipParts } from './ziplib.mjs';

const LETTERHEAD = '/api/organization/letterhead';
const LOGO = `${LETTERHEAD}/logo`;
const TEXT = '/api/organization/sign-in-text';
const VALUES = ['nameAr', 'nameLatin', 'ministryAr', 'ministryLatin', 'registrationNo', 'registrationYear', 'address', 'phone'];
const KEYS = [...VALUES, 'isSaved', 'updatedAtUtc', 'signInLine1', 'signInLine2'];
const PROFILE_ID = '0f6a1e0c-6e11-4b7f-9b2a-1e7d5c0a2157'; // the one row (OrganizationProfile.SingletonId)
const ARABIC = /[\u0600-\u06FF]/;
/** A valid 1 × 1 PNG: nothing like the built-in logo, in the header or faded. */
const PIXEL = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==';
const WORD_HEADERS = /^word\/_rels\/header\d*\.xml\.rels$/;
const EXCEL_HEADER = /vmldrawing[^/]*\.rels$/i;
const EXCEL_SHEET = /^xl\/worksheets\/_rels\/[^/]+\.rels$/;
const same = (actual, expected, what) => eq(JSON.stringify(actual), JSON.stringify(expected), what);

export default async function op122(f) {
  const s = suite('op122');
  const { admin, sk } = f.tokens;
  const builtIn = sha256(readFileSync(join(REPO, 'src', 'BuildingBlocks.Documents', 'Assets', 'brand', 'rowad-lettering.png')));
  const uploaded = sha256(Buffer.from(PIXEL, 'base64'));
  const letterhead = () => api('GET', LETTERHEAD, admin);
  const valuesOf = (l) => Object.fromEntries(VALUES.map((k) => [k, l[k]]));
  const saveLetterhead = (values) => api('PUT', LETTERHEAD, admin, values, [204]);
  const saveText = (line1, line2) => api('PUT', TEXT, admin, { line1, line2 }, [204]);
  const logoId = () => sql1(`select coalesce("LogoId"::text, '') from hr.organization_profile where "Id"='${PROFILE_ID}'`);
  const logoRows = () => sql1('select count(*) from hr.organization_logos');
  const point = (id) => sql(`update hr.organization_profile set "LogoId"=${id ? `'${id}'` : 'null'} where "Id"='${PROFILE_ID}'`);

  /** A file the server makes, as its zip parts. */
  const download = async (method, path, body) => {
    const send = () => fetch(API_URL + path, {
      method,
      headers: { Authorization: `Bearer ${admin}`, ...(body ? { 'Content-Type': 'application/json; charset=utf-8' } : {}) },
      body: body && JSON.stringify(body),
    });
    let res = await send();
    if (res.status === 429) { // the exports are limited per minute, and other runners export too
      await sleep(61_000);
      res = await send();
    }
    eq(res.status, 200, `${method} ${path}`);
    return zipParts(Buffer.from(await res.arrayBuffer()));
  };
  const word = () => download('GET', `/api/families/${f.ids.beneficiary}/export?format=docx`);
  const excel = () => download('POST', '/api/exports/xlsx', { title: `KPROOF ${f.tag}`, fileName: 'KPROOF', meta: [], csv: 'KPROOF,عدد\r\nصنف,1\r\n' });

  const original = await letterhead();
  const values = { ...valuesOf(original), nameAr: `KPROOF جمعية ${f.tag}` };
  let originalLogo = null; // null = no row yet, so nothing to put back
  try {
    // The row must exist before SQL can point it at a logo; on a fresh database this first save stores the defaults.
    await saveLetterhead(valuesOf(original));
    originalLogo = logoId();
    point(null);
    await saveLetterhead(valuesOf(original));
    const wordBefore = await word();
    const excelBefore = await excel();

    const kproofLogo = sql1(`insert into hr.organization_logos ("Id", "Content", "ContentType", "FileName", "UploadedBy", "UploadedAtUtc")
      values (gen_random_uuid(), decode('${PIXEL}', 'base64'), 'image/png', 'KPROOF-${f.tag}.png', '00000000-0000-0000-0000-000000000000', now()) returning "Id"`);
    point(kproofLogo);
    eq(logoId(), kproofLogo, 'setup: the profile points at the KPROOF logo');

    await s.proof(1, 'the three logo routes answer 410 in both languages and change nothing; no token is 401', async () => {
      const rows = logoRows();
      for (const method of ['GET', 'PUT', 'DELETE']) {
        eq((await request(method, LOGO)).status, 401, `${method} with no token`);
        for (const [who, token] of [['admin', admin], ['storekeeper', sk]]) {
          for (const lang of ['ar', 'en']) {
            const what = `${method} as ${who} (${lang})`;
            let body;
            if (method === 'PUT') { // as the old upload sent it
              body = new FormData();
              body.append('file', new Blob([Buffer.from(PIXEL, 'base64')], { type: 'image/png' }), 'KPROOF.png');
            }
            const res = await fetch(API_URL + LOGO, { method, headers: { Authorization: `Bearer ${token}`, 'Accept-Language': lang }, body });
            const data = await res.json();
            eq(res.status, 410, `${what} status`);
            eq(data.title, 'Organization.RouteGone', `${what} code`);
            eq(data.status, 410, `${what} status in the body`);
            eq(ARABIC.test(data.detail), lang === 'ar', `${what} is Arabic: ${data.detail}`);
            ok(!('replacedBy' in data), `${what}: no replacing route`);
          }
        }
      }
      eq(logoId(), kproofLogo, 'LogoId');
      eq(logoRows(), rows, 'logo rows');
    });

    await s.proof(2, 'the letterhead read answers exactly its values, with no logo field', async () => {
      same(Object.keys(await letterhead()), KEYS, 'keys');
    });

    await s.proof(3, 'saving the details and the sign-in lines works and leaves LogoId alone', async () => {
      await saveLetterhead(values);
      eq(logoId(), kproofLogo, 'LogoId after the details');
      await saveText(`KPROOF ${f.tag}`, 'سطر ثان');
      eq(logoId(), kproofLogo, 'LogoId after the lines');
      const l = await letterhead();
      same(valuesOf(l), values, 'the details');
      same([l.signInLine1, l.signInLine2], [`KPROOF ${f.tag}`, 'سطر ثان'], 'the lines');
    });

    /** The files are made after a save, which clears the branding cache: a logo that is still read would show. */
    const fresh = async (make) => {
      await saveLetterhead(values);
      eq(logoId(), kproofLogo, 'LogoId while the file is made');
      return make();
    };
    const noUpload = (parts) => ok(![...parts.values()].some((bytes) => sha256(bytes) === uploaded), 'the KPROOF logo is in the file');

    await s.proof(4, 'Word: both headers carry the built-in logo, and the watermark is unchanged', async () => {
      const parts = await fresh(word);
      const headers = pictures(parts, WORD_HEADERS);
      eq(headers.length, 2, 'headers (the first page, the later pages)');
      for (const [name, hashes] of headers) {
        eq(hashes.length, 2, `${name}: the logo and the watermark`);
        ok(hashes.includes(builtIn), `${name}: no picture is the built-in logo (${hashes})`);
      }
      noUpload(parts);
      const all = (p) => pictures(p, WORD_HEADERS).flatMap(([, hashes]) => hashes).sort();
      same(all(parts), all(wordBefore), 'the pictures before and after the KPROOF logo');
    });

    await s.proof(5, 'Excel: the faded logo is behind the printed page and behind the sheet, and both are unchanged', async () => {
      const parts = await fresh(excel);
      const header = (p) => pictures(p, EXCEL_HEADER).map(([, hashes]) => hashes);
      const background = (p) => pictures(p, EXCEL_SHEET).map(([, hashes]) => hashes);
      eq(header(parts).flat().length, 1, 'one picture behind the printed page');
      same(header(parts), header(excelBefore), 'the picture of the printed page before and after the KPROOF logo');
      noUpload(parts);
      eq(background(parts).flat().length, 1, 'one sheet background');
      same(background(parts), background(excelBefore), 'the sheet background before and after the KPROOF logo');
    });
  } finally {
    if (originalLogo !== null) point(originalLogo);
    await saveLetterhead(valuesOf(original));
    await saveText(original.signInLine1, original.signInLine2);
  }

  await s.proof(6, 'LogoId and the saved values are back', async () => {
    eq(logoId(), originalLogo, 'LogoId');
    const l = await letterhead();
    same(valuesOf(l), valuesOf(original), 'the details');
    same([l.signInLine1, l.signInLine2], [original.signInLine1, original.signInLine2], 'the lines');
  });

  return s.results;
}
