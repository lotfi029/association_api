// OP-71 (the pages outside the modules): each employee's own pins.
//   GET /api/employees/me/preferences          the three lists, empty when nothing is saved
//   PUT /api/employees/me/preferences/{key}    replaces one list (menuPins | createPins | reportPins), answers all three
// Any signed-in employee, own data only: two employees with different roles never see or change each other's lists.
import { API_URL } from '../../lib/ams-client.mjs';
import { api, eq, freshNationalId, ok, request, sql1, suite, userToken } from './lib.mjs';

const PATH = '/api/employees/me/preferences';
const same = (actual, expected, what) => eq(JSON.stringify(actual), JSON.stringify(expected), what);

export default async function op71(f) {
  const s = suite('op71');
  const { sk, hr } = f.tokens;
  const put = (key, ids, token = sk) => api('PUT', `${PATH}/${key}`, token, { ids }, [200]);
  /** The three lists. The read also says whether the person has the new bell (association_docs#293): its own proof is ntf 7. */
  const get = async (token = sk) => {
    const { menuPins, createPins, reportPins } = await api('GET', PATH, token);
    return { menuPins, createPins, reportPins };
  };
  const row = (user) => sql1(`select count(*) from hr.employee_preferences where "EmployeeId"='${user.id}'`);
  /** A refused PUT: 400 with this code, and its text in the asked language. */
  const refused = async (key, body, code, lang) => {
    const res = await fetch(`${API_URL}${PATH}/${key}`, {
      method: 'PUT',
      headers: { Authorization: `Bearer ${sk}`, 'Content-Type': 'application/json; charset=utf-8', 'Accept-Language': lang },
      body: JSON.stringify(body),
    });
    const data = await res.json();
    eq(res.status, 400, `${code} (${lang}) status`);
    eq(data.title, code, `${code} (${lang}) code`);
    eq(/[\u0600-\u06FF]/.test(data.detail), lang === 'ar', `${code} (${lang}) is Arabic: ${data.detail}`);
  };

  await s.proof(1, 'no token is 401 on the read and on the write', async () => {
    eq((await request('GET', PATH)).status, 401, 'GET');
    eq((await request('PUT', `${PATH}/menuPins`, { body: { ids: ['x'] } })).status, 401, 'PUT');
  });

  await s.proof(2, 'an employee with nothing saved reads three empty lists, and reading saves nothing', async () => {
    // Runs may share a database and nothing is deleted (BR-007), so the first read uses a fresh employee.
    const department = sql1(`select "DepartmentId" from hr."AspNetUsers" where "Id"='${f.users.sk.id}'`);
    const { id } = await api('POST', '/api/employees', f.tokens.admin, {
      firstNameAr: 'KPROOF', lastNameAr: `تفضيلات ${f.tag}`, nationalId: freshNationalId(), departmentId: department, hireDate: '2026-01-01',
      notes: 'KPROOF op71', email: `kproof.op71.${f.tag.toLowerCase()}@local`,
    });
    const fresh = { id, userName: `kproof.op71.${f.tag.toLowerCase()}@local` };
    const token = await userToken(f.tokens.admin, fresh);
    same(await get(token), { menuPins: [], createPins: [], reportPins: [] }, 'first read');
    eq(row(fresh), '0', 'rows after a read');
    // Two first saves at once: both must land in the one row.
    await Promise.all([put('menuPins', ['a'], token), put('createPins', ['b'], token), put('reportPins', ['c'], token)]);
    same(await get(token), { menuPins: ['a'], createPins: ['b'], reportPins: ['c'] }, 'three first saves at once');
    eq(row(fresh), '1', 'rows');
  });

  await s.proof(3, 'a save replaces its own list only, keeps the order, drops repeats and answers all three lists', async () => {
    for (const key of ['menuPins', 'createPins', 'reportPins']) await put(key, []);
    await put('createPins', ['c1']);
    await put('reportPins', ['r1']);
    const expected = { menuPins: ['b', 'a', 'c'], createPins: ['c1'], reportPins: ['r1'] };
    same(await put('menuPins', ['b', 'a', 'b', 'c', 'a']), expected, 'the answer');
    same(await get(), expected, 'the read');
    same(await put('menuPins', []), { ...expected, menuPins: [] }, 'an empty list clears');
  });

  await s.proof(4, 'two employees each read and write only their own lists', async () => {
    await put('menuPins', ['sk-1', 'sk-2']);
    const before = await get();
    await put('menuPins', ['hr-1'], hr);
    same((await get(hr)).menuPins, ['hr-1'], 'the HR user reads their own');
    same(await get(), before, 'the storekeeper is unchanged');
    // An employee id in the request is not part of the contract and changes nothing.
    await api('PUT', `${PATH}/menuPins?employeeId=${f.users.sk.id}`, hr, { ids: ['hr-2'], employeeId: f.users.sk.id }, [200]);
    same((await get(hr)).menuPins, ['hr-2'], 'still the caller\'s own list');
    same(await get(), before, 'the storekeeper is still unchanged');
  });

  await s.proof(5, 'an unknown key, too many ids and a bad id are 400 in Arabic and in English, and change nothing', async () => {
    const before = await get();
    const ids = (n) => Array.from({ length: n }, (_, i) => `id-${i}`);
    for (const lang of ['ar', 'en']) {
      await refused('other', { ids: ['a'] }, 'Preference.UnknownKey', lang);
      await refused('menuPins', { ids: ids(51) }, 'Preference.TooManyIds', lang);
      for (const bad of ['', ' ', null, 'x'.repeat(65), 'a\u0000b']) await refused('menuPins', { ids: ['ok', bad] }, 'Preference.InvalidId', lang);
      await refused('menuPins', {}, 'Domain.ValueRequired', lang);
    }
    same(await get(), before, 'the lists after the refusals');
    eq((await put('reportPins', [...ids(49), 'x'.repeat(64)])).reportPins.length, 50, '50 ids, one of 64 characters');
  });

  await s.proof(6, 'a saved list survives a second sign-in, and no pin writes a change-log row', async () => {
    await put('createPins', ['type-2', 'type-1']);
    const again = await userToken(f.tokens.admin, f.users.sk);
    ok(again !== sk, 'a new token');
    same((await get(again)).createPins, ['type-2', 'type-1'], 'after the second sign-in');
    eq(sql1(`select count(*) from shared.audit_logs where entity_name ilike '%preferences%'`), '0', 'change-log rows');
  });

  return s.results;
}
