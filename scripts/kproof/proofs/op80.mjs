// OP-80 (the pages outside the modules): the sign-in panel's text.
//   GET /api/organization/sign-in        public: the name, the two lines, the address, the phone, the registration number
//   PUT /api/organization/sign-in-text   Settings.Update: saves the two lines only
//   GET /api/organization/letterhead     also answers signInLine1 / signInLine2; its PUT leaves them alone
// Also the refusals of a new password: Auth.PasswordTooShort and Auth.PasswordRejected have a text in both languages.
// The association's saved values are put back at the end (a database with nothing saved keeps the defaults as saved values).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, kproofPassword, ok, REPO, request, sql1, suite } from './lib.mjs';

const PUBLIC = '/api/organization/sign-in';
const TEXT = '/api/organization/sign-in-text';
const LETTERHEAD = '/api/organization/letterhead';
const KEYS = ['name', 'line1', 'line2', 'address', 'phone', 'registrationNo'];
const VALUES = ['nameAr', 'nameLatin', 'ministryAr', 'ministryLatin', 'registrationNo', 'registrationYear', 'address', 'phone'];
const ARABIC = /[\u0600-\u06FF]/;
const same = (actual, expected, what) => eq(JSON.stringify(actual), JSON.stringify(expected), what);

export default async function op80(f) {
  const s = suite('op80');
  const { admin, sk } = f.tokens;
  const letterhead = () => api('GET', LETTERHEAD, admin);
  const valuesOf = (l) => Object.fromEntries(VALUES.map((k) => [k, l[k]]));
  const saveLetterhead = (values) => api('PUT', LETTERHEAD, admin, values, [204]);
  const saveText = (line1, line2) => api('PUT', TEXT, admin, { line1, line2 }, [204]);
  const panel = () => api('GET', PUBLIC, undefined, undefined, [200]);
  /** A refused call: 400 with this code; answers its text in the asked language. */
  const refused = async (method, path, token, body, code, lang) => {
    const res = await fetch(API_URL + path, {
      method,
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json; charset=utf-8', 'Accept-Language': lang },
      body: JSON.stringify(body),
    });
    const data = await res.json();
    eq(res.status, 400, `${code} (${lang}) status`);
    eq(data.title, code, `${code} (${lang}) code`);
    eq(ARABIC.test(data.detail), lang === 'ar', `${code} (${lang}) is Arabic: ${data.detail}`);
    return data.detail;
  };

  const original = await letterhead();
  const values = {
    nameAr: `KPROOF جمعية ${f.tag}`, nameLatin: 'KPROOF', ministryAr: 'وزارة', ministryLatin: 'Ministry',
    registrationNo: '4321', registrationYear: '2015', address: 'KPROOF عنوان', phone: '0100',
  };

  try {
    await s.proof(1, 'before anything is saved the public read gives the default name and nothing else', async () => {
      if (original.isSaved) return; // nothing is deleted (BR-007): only a fresh database can show it
      same(await panel(), { name: original.nameAr, line1: null, line2: null, address: null, phone: null, registrationNo: null }, 'panel');
    });

    await s.proof(2, 'the first save of the lines keeps the letterhead as it prints', async () => {
      await saveText('سطر أول', 'سطر ثان');
      same(valuesOf(await letterhead()), valuesOf(original), 'letterhead values');
    });

    await s.proof(3, 'the public read needs no token and answers exactly six keys, as saved', async () => {
      await saveLetterhead(values);
      const res = await fetch(API_URL + PUBLIC);
      eq(res.status, 200, 'status');
      const body = await res.json();
      same(Object.keys(body), KEYS, 'keys');
      same(body, {
        name: values.nameAr, line1: 'سطر أول', line2: 'سطر ثان', address: values.address, phone: values.phone, registrationNo: '4321',
      }, 'body');
      // A browser holding a dead session still sees the panel.
      eq((await fetch(API_URL + PUBLIC, { headers: { Authorization: 'Bearer dead' } })).status, 200, 'with a bad token');
    });

    await s.proof(4, 'what is empty is null, and a blank line is saved as null', async () => {
      await saveLetterhead({ ...values, address: null, phone: ' ', registrationNo: null, registrationYear: null });
      await saveText('  وحده  ', '   ');
      same(await panel(), { name: values.nameAr, line1: 'وحده', line2: null, address: null, phone: null, registrationNo: null }, 'panel');
      await saveText('', null);
      const { line1, line2 } = await panel();
      same([line1, line2], [null, null], 'both cleared');
    });

    await s.proof(5, 'the letterhead read answers the lines, and its save leaves them untouched', async () => {
      await saveText('باق 1', 'باق 2');
      await saveLetterhead(values);
      const l = await letterhead();
      same([l.signInLine1, l.signInLine2], ['باق 1', 'باق 2'], 'the lines after a letterhead save');
      await saveText('جديد', null);
      const after = await letterhead();
      same(valuesOf(after), values, 'the letterhead after a save of the lines');
      same([after.signInLine1, after.signInLine2], ['جديد', null], 'the lines');
    });

    await s.proof(6, 'the save needs Settings.Update: no token is 401, a storekeeper is 403', async () => {
      const before = await panel();
      eq((await request('PUT', TEXT, { body: { line1: 'x', line2: 'x' } })).status, 401, 'no token');
      eq((await request('PUT', TEXT, { token: sk, body: { line1: 'x', line2: 'x' } })).status, 403, 'storekeeper');
      same(await panel(), before, 'nothing changed');
    });

    await s.proof(7, 'a line over 150 characters or with a control character is 400 in both languages; 150 fits', async () => {
      const long = 'س'.repeat(151);
      const before = await panel();
      for (const lang of ['ar', 'en']) {
        for (const body of [{ line1: long, line2: null }, { line1: null, line2: long }]) {
          ok((await refused('PUT', TEXT, admin, body, 'Organization.SignInLineTooLong', lang)).includes('150'), 'names the limit');
        }
        await refused('PUT', TEXT, admin, { line1: 'a\u0000b', line2: null }, 'Domain.ValueInvalid', lang);
      }
      same(await panel(), before, 'nothing changed');
      await saveText('س'.repeat(150), null);
      eq((await panel()).line1.length, 150, '150 characters');
    });

    await s.proof(8, 'the lines are in the change log like the rest of the profile', async () => {
      await saveText(`KPROOF ${f.tag}`, null);
      eq(sql1(`select count(*) from shared.audit_logs where entity_name='OrganizationProfile' and new_values::text like '%KPROOF ${f.tag}%' and new_values::text like '%SignInLine1%'`), '1', 'change-log rows');
    });

    await s.proof(9, 'opening the sign-in page does not use up sign-in attempts', async () => {
      // One address of its own (a loopback proxy is trusted), so the fixture's own sign-ins don't count here. Plain fetch:
      // `request` waits out a 429 and would hide it.
      const from = { 'X-Forwarded-For': `203.0.113.${1 + Math.floor(Math.random() * 250)}` };
      const statuses = await Promise.all(Array.from({ length: 25 }, async () => (await fetch(API_URL + PUBLIC, { headers: from })).status));
      ok(statuses.every((x) => x === 200), `25 reads: ${[...new Set(statuses)]}`);
      const res = await fetch(`${API_URL}/api/auth/login`, {
        method: 'POST',
        headers: { ...from, 'Content-Type': 'application/json' },
        body: JSON.stringify({ userNameOrEmail: `kproof.none.${f.tag}`, password: 'x' }),
      });
      eq((await res.json()).title, 'Auth.InvalidCredentials', `sign-in after the reads (${res.status})`);
    });

    await s.proof(10, 'a refused new password reads in both languages, the short one with its number', async () => {
      const min = String((await api('GET', '/api/settings/password-policy', admin)).minLength);
      for (const lang of ['ar', 'en']) {
        const body = { currentPassword: kproofPassword(), newPassword: 'a' };
        const text = await refused('POST', '/api/auth/change-password', sk, body, 'Auth.PasswordTooShort', lang);
        ok(text.includes(min) && !text.includes('{'), `the number ${min} in: ${text}`);
      }
      // Auth.PasswordRejected is Identity's own refusal: no request reaches it on purpose, so its texts are read from the files.
      for (const [file, arabic] of [['ErrorMessages.resx', true], ['ErrorMessages.en.resx', false]]) {
        const xml = readFileSync(join(REPO, 'src', 'BuildingBlocks.Web', 'Localization', file), 'utf8');
        const text = /<data name="Auth\.PasswordRejected"[^>]*>\s*<value>([^<]+)</.exec(xml)?.[1];
        ok(text && ARABIC.test(text) === arabic, `Auth.PasswordRejected in ${file}: ${text}`);
      }
    });
  } finally {
    await saveLetterhead(valuesOf(original));
    await saveText(original.signInLine1, original.signInLine2);
  }

  await s.proof(11, 'the saved values are back', async () => {
    const l = await letterhead();
    same(valuesOf(l), valuesOf(original), 'letterhead');
    same([l.signInLine1, l.signInLine2], [original.signInLine1, original.signInLine2], 'lines');
  });

  return s.results;
}
