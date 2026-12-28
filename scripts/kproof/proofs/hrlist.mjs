// «الموظفون» as a table (association_docs#173): what GET /api/employees and GET /api/departments/lookup add for it. Each new
// field must equal the read that already gives the same fact, for the Admin, HR and a department manager. Proofs:
//   1  roleNamesAr on each row = the names of GET /api/employees/{id}/roles (Admin and HR); a person with no role has []
//   2  a department manager gets their own departments' people only, and roleNamesAr null (they can't open that read either);
//      the Auditor, who reads roles but gives none, gets the names
//   3  employeeCount on each department = the list's own total for it; null outside a manager's departments, 0 in an empty one
//   4  the search finds by the whole name as shown, by either part, by employee number and by national number
//   5  the list stays in name order across its pages, with nobody twice and nobody missing
// Fresh KPROOF-RV people and departments per run (rvlib.mjs).
import { api, eq, log, ok, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { giveRole, newDepartment, newEmployee, newUser, setManager, sql1 } from './rvlib.mjs';

const list = (token, params = {}) => api('GET', `/api/employees?${new URLSearchParams({ page: 0, pageSize: 200, ...params })}`, token);
const lookup = (token) => api('GET', '/api/departments/lookup', token);
const sorted = (names) => names.toSorted().join('، ');

export default async function hrlist(f) {
  const s = suite('hrlist');
  const { admin, hr } = f.tokens;
  const [mine, empty, other] = [await newDepartment(admin, 'الفريق'), await newDepartment(admin, 'فارغ'), await newDepartment(admin, 'آخر')];
  const two = await newEmployee(admin, 'colleague', { departmentId: mine });
  const none = await newEmployee(admin, 'owner', { departmentId: mine });
  const outside = await newEmployee(admin, 'target', { departmentId: other });
  await api('POST', `/api/employees/${two.id}/access/grant-with-generated-password`, admin);
  for (const role of ['Cook', 'Storekeeper']) await giveRole(admin, two.id, role);
  const boss = await newUser(admin, 'manager', ['Manager'], { departmentId: mine });
  for (const d of [mine, empty]) await setManager(admin, d, boss.id);
  const manager = await userToken(admin, boss); // the managed departments are read at sign-in

  await s.proof(1, 'The roles of each row = GET /api/employees/{id}/roles, for the Admin and HR', async () => {
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      const { items } = await list(token, { pageSize: 40 });
      const rows = [...items, ...(await list(token, { departmentId: mine })).items];
      const wrong = (await Promise.all(rows.map(async (r) => {
        const held = (await api('GET', `/api/employees/${r.id}/roles`, token)).map((x) => x.nameAr ?? x.name);
        return Array.isArray(r.roleNamesAr) && sorted(r.roleNamesAr) === sorted(held) ? null : `${r.employeeNumber}: ${r.roleNamesAr} / ${held}`;
      }))).filter(Boolean);
      log(`hrlist 1: ${who} ${rows.length} rows, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: rows that differ`);
      const of = (id) => rows.find((r) => r.id === id).roleNamesAr;
      eq(of(two.id).length, 2, 'the person with two roles');
      eq(of(none.id).length, 0, 'the person with no role');
    }
  });

  await s.proof(2, 'A department manager gets their own people and no roles; the Auditor gets the roles', async () => {
    const { items, totalCount } = await list(manager);
    eq(sorted(items.map((r) => r.id)), sorted([two.id, none.id]), 'the manager sees the two people of the department, not themselves');
    eq(totalCount, 2, 'total');
    ok(items.every((r) => r.roleNamesAr === null), 'roleNamesAr is null for the manager');
    await expectError('GET', `/api/employees/${two.id}/roles`, manager, undefined, 403);
    eq((await list(manager, { departmentId: other })).totalCount, 0, 'another department');
    const auditor = await newUser(admin, 'othermgr', ['Auditor'], { departmentId: other });
    eq((await list(auditor.token, { departmentId: mine })).items.find((r) => r.id === two.id).roleNamesAr.length, 2, 'the Auditor reads the two roles');
  });

  await s.proof(3, 'The count of each department = the total of the list for it; null outside the manager\'s departments', async () => {
    for (const [who, token] of [['Admin', admin], ['HR', hr], ['manager', manager]]) {
      const departments = await lookup(token);
      const wrong = (await Promise.all(departments.map(async (d) => {
        const { totalCount } = await list(token, { departmentId: d.id, pageSize: 1 });
        const want = who === 'manager' && ![mine, empty].includes(d.id) ? null : totalCount;
        return d.employeeCount === want ? null : `${d.nameAr}: ${d.employeeCount} / ${want}`;
      }))).filter(Boolean);
      log(`hrlist 3: ${who} ${departments.length} departments, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: departments that differ`);
      const count = (id) => departments.find((d) => d.id === id).employeeCount;
      eq(`${count(mine)} ${count(empty)} ${count(other)}`, who === 'manager' ? '2 0 null' : `3 0 ${count(other)}`, `${who}: the three departments`);
      if (who !== 'manager') ok(count(other) >= 1, `${who}: the other department has its people`);
    }
  });

  await s.proof(4, 'The search finds by the whole name, either part, the employee number and the national number', async () => {
    const row = (await list(admin, { departmentId: other })).items.find((r) => r.id === outside.id);
    const [first, last, number, national] = sql1(`select "FirstNameAr" || '|' || "LastNameAr" || '|' || "EmployeeNumber" || '|' || "NationalId" from hr."AspNetUsers" where "Id" = '${outside.id}'`).split('|');
    eq(row.fullNameAr, `${first} ${last}`, 'the name on the row');
    for (const [what, text] of Object.entries({ 'whole name': row.fullNameAr, 'last name': last, 'employee number': number, 'national number': national })) {
      const found = (await list(hr, { searchText: text })).items;
      eq(found.map((r) => r.id).join(), outside.id, what);
    }
    ok((await list(hr, { searchText: first })).items.length > 1, 'the first name finds everyone who has it');
    eq((await list(manager, { searchText: national })).totalCount, 0, 'a manager finds nobody outside their departments');
  });

  await s.proof(5, 'The list keeps its name order across the pages', async () => {
    const whole = await list(admin);
    ok(whole.totalCount <= 200, `the whole list fits one read (${whole.totalCount})`);
    const paged = [];
    for (let page = 0; page * 7 < whole.totalCount; page++) paged.push(...(await list(admin, { page, pageSize: 7 })).items);
    eq(paged.map((r) => r.id).join(), whole.items.map((r) => r.id).join(), 'the pages joined = the whole list');
    eq(new Set(paged.map((r) => r.id)).size, whole.totalCount, 'nobody twice, nobody missing');
    const want = sql1(`select string_agg("Id"::text, ',' order by "FirstNameAr", "LastNameAr", "Id") from hr."AspNetUsers"`);
    eq(whole.items.map((r) => r.id).join(), want, 'by first name, last name');
  });

  return s.results;
}
