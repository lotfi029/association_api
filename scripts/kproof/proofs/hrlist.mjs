// «الموظفون» as a table (association_docs#173): what GET /api/employees and GET /api/departments/lookup add for it. Each new
// field must equal the read that already gives the same fact, for the Admin, HR and a department manager. Proofs:
//   1  roleNamesAr on each row = the names of GET /api/employees/{id}/roles (Admin and HR); a person with no role has []
//   2  a department manager gets their own departments' people only, and roleNamesAr null (they can't open that read either);
//      the Auditor, who reads roles but gives none, gets the names
//   3  employeeCount on each department = the list's own total for it; null outside a manager's departments, 0 in an empty one
//   4  the search finds by the whole name as shown, by either part, by employee number and by national number
//   5  the list stays in name order across its pages, with nobody twice and nobody missing
// What «المطلوب الآن» needs (association_docs#182):
//   6  lockoutEnd, mustChangePassword and mayManage on each row = GET /api/employees/{id}, for the Admin, HR and a manager; a lock
//      that has passed, or of a person who can't sign in, is null; unlocking empties it. For HR an exception decides mayManage
//      both ways: one that gives a permission HR lacks, and one that denies the only such permission of the person's role
//   7  exceptionEndsAt = the nearest end GET /api/permissions/expiring has for the person, and null for everyone else; it follows
//      the notice period; a manager without the permission gets null on every row and no period, with it their own people's
//   8  roleNamesAr of GET /api/employees/{id} = the row's, for the Admin, HR, an Auditor and a manager (null for the manager)
//   9  hasRole on the row = the person's file = whether the Admin sees roles for them, for the same four readers; the manager
//      gets it, true and false, while roleNamesAr stays null on both
// Who may filter by a role (association_docs#266): the readers who get roleNamesAr, and nobody else:
//  10  a department manager who sends roleId gets exactly the answer they get without it, whoever holds the role
//  11  the Admin, HR and an Auditor get only the role's holders, and nobody for a role that nobody there holds
// Fresh KPROOF-RV people and departments per run (rvlib.mjs).
import { randomUUID } from 'node:crypto';
import { api, dayOffset, eq, log, ok, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { giveRole, newDepartment, newEmployee, newUser, roleId, setManager, sql, sql1 } from './rvlib.mjs';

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

  /** The first 40 rows and those of the two departments, as the reader gets them. */
  const rowsOf = async (token) => {
    const pages = await Promise.all([{ pageSize: 40 }, { departmentId: mine }, { departmentId: other }].map((p) => list(token, p)));
    return [...new Map(pages.flatMap((p) => p.items).map((r) => [r.id, r])).values()];
  };
  const instant = (value) => (value === null ? null : Date.parse(value));

  await s.proof(6, 'The lock, the temporary password and mayManage of each row = the person\'s file', async () => {
    const lock = (id, when) => sql(`update hr."AspNetUsers" set "LockoutEnd" = now() + interval '${when}' where "Id" = '${id}'`);
    const passed = await newEmployee(admin, 'colleague', { departmentId: other });
    await api('POST', `/api/employees/${passed.id}/access/grant-with-generated-password`, admin);
    const LACKED = 'Finance.Transactions.View'; // HR does not hold it
    const exception = (id, kind) => api('POST', `/api/employees/${id}/permissions/${kind}`, admin, { permission: LACKED, reason: 'KPROOF #182', expiresAt: null }, [204]);
    const given = await newEmployee(admin, 'colleague', { departmentId: other });
    await exception(given.id, 'grant');
    const denied = await newEmployee(admin, 'colleague', { departmentId: other });
    await api('POST', `/api/employees/${denied.id}/access/grant-with-generated-password`, admin);
    const roleName = `KPROOF-HRLIST-${f.tag}`;
    const added = await api('POST', '/api/roles', admin, { name: roleName, nameAr: `KPROOF-دور القائمة ${f.tag}`, description: 'KPROOF #182' }, [201]);
    await api('PUT', `/api/roles/${added.id}/permissions`, admin, { permissions: [LACKED] });
    await giveRole(admin, denied.id, roleName);
    const before = (await list(hr, { departmentId: other })).items.find((r) => r.id === denied.id);
    eq(before.mayManage, false, 'HR: a role with a permission HR lacks, before the denial');
    await exception(denied.id, 'deny');
    lock(two.id, '30 minutes'); // Cook and Storekeeper, a temporary password
    lock(passed.id, '-1 minute');
    lock(none.id, '30 minutes'); // never had sign-in
    for (const [who, token] of [['Admin', admin], ['HR', hr], ['manager', manager]]) {
      const rows = await rowsOf(token);
      const wrong = (await Promise.all(rows.map(async (r) => {
        const file = await api('GET', `/api/employees/${r.id}`, token);
        const locked = file.hasSystemAccess && file.lockoutEnd !== null && instant(file.lockoutEnd) > Date.now();
        const want = [locked ? instant(file.lockoutEnd) : null, file.mustChangePassword, file.mayManage].join();
        const got = [instant(r.lockoutEnd), r.mustChangePassword, r.mayManage].join();
        return got === want ? null : `${r.employeeNumber}: ${got} / ${want}`;
      }))).filter(Boolean);
      log(`hrlist 6: ${who} ${rows.length} rows, ${rows.filter((r) => !r.mayManage).length} not theirs to manage, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: rows that differ`);
      const of = (id) => rows.find((r) => r.id === id);
      ok(of(two.id).lockoutEnd !== null && of(two.id).mustChangePassword, `${who}: locked, with a temporary password`);
      eq(of(two.id).mayManage, who === 'Admin', `${who}: on a Cook and Storekeeper`);
      eq(`${of(none.id).lockoutEnd} ${of(none.id).mayManage}`, 'null true', `${who}: a person who can't sign in`);
      if (who !== 'manager') {
        eq(of(passed.id).lockoutEnd, null, `${who}: a lock that has passed`);
        eq(of(given.id).mayManage, who === 'Admin', `${who}: given a permission HR lacks by exception`);
        eq(of(denied.id).mayManage, true, `${who}: the only permission HR lacks is denied by exception`);
      }
    }
    await api('POST', `/api/employees/${two.id}/unlock`, admin, undefined, [200, 204]);
    eq((await list(hr, { departmentId: mine })).items.find((r) => r.id === two.id).lockoutEnd, null, 'after unlocking');
  });

  await s.proof(7, 'The nearest exception end = GET /api/permissions/expiring; none without the permission to manage exceptions', async () => {
    const [VIEW, CREATE, UPDATE] = ['HR.Departments.View', 'HR.Departments.Create', 'HR.Departments.Update'];
    const give = (id, items) => api('POST', `/api/employees/${id}/permissions/batch`, admin, {
      reason: 'KPROOF #182', items: items.map(([permission, state, days]) => ({ permission, state, expiresAt: `${dayOffset(days)}T12:00:00Z` })),
    }, [204]);
    const far = await newEmployee(admin, 'colleague', { departmentId: mine });
    const ended = await newEmployee(admin, 'colleague', { departmentId: mine });
    await give(none.id, [[VIEW, 'Granted', 5], [CREATE, 'Denied', 3], [UPDATE, 'Granted', 400]]);
    await give(outside.id, [[VIEW, 'Granted', 4]]);
    await give(far.id, [[VIEW, 'Granted', 400]]);
    await give(ended.id, [[VIEW, 'Granted', 4]]);
    sql(`update hr.user_permission_overrides set "ExpiresAt" = now() - interval '1 hour' where "UserId" = '${ended.id}'`);
    const period = `from hr.settings where "Key" = 'Permissions.ExpiringSoonDays'`;
    const saved = sql1(`select "Value" ${period}`);
    ok(saved, 'setup: the notice period is stored');

    const same = async (who, token) => {
      const nearest = new Map();
      for (const x of await api('GET', '/api/permissions/expiring', token)) {
        nearest.set(x.employeeId, Math.min(nearest.get(x.employeeId) ?? Infinity, instant(x.expiresAt)));
      }
      const page = await list(token);
      const wrong = page.items.filter((r) => instant(r.exceptionEndsAt) !== (nearest.get(r.id) ?? null)).map((r) => `${r.employeeNumber}: ${r.exceptionEndsAt}`);
      log(`hrlist 7: ${who} ${page.items.length} rows, ${nearest.size} people in the notice, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: rows that differ`);
      eq(page.exceptionNoticeDays, Number(sql1(`select "Value" ${period}`)), `${who}: the notice period`);
      return (id) => instant(page.items.find((r) => r.id === id)?.exceptionEndsAt ?? null);
    };
    const inDays = (days) => Date.parse(`${dayOffset(days)}T12:00:00Z`);
    const setPeriod = (days) => sql(`update hr.settings set "Value" = '${days}' where "Key" = 'Permissions.ExpiringSoonDays'`);

    try {
      setPeriod(7);
      for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
        const ends = await same(who, token);
        eq(ends(none.id), inDays(3), `${who}: the nearer of two, a denial too`);
        eq(ends(outside.id), inDays(4), `${who}: the other department`);
        eq(ends(far.id), null, `${who}: one that ends after the period`);
        eq(ends(ended.id), null, `${who}: one that has ended`);
      }
      setPeriod(1);
      eq((await same('HR, one day', hr))(none.id), null, 'outside a shorter period');
      setPeriod(7);

      await expectError('GET', '/api/permissions/expiring', manager, undefined, 403);
      const plain = await list(manager);
      ok(plain.items.some((r) => r.id === none.id), 'the manager sees the person');
      ok(plain.items.every((r) => r.exceptionEndsAt === null), 'the manager: null on every row');
      eq(plain.exceptionNoticeDays, null, 'the manager: no period');

      await api('POST', `/api/employees/${boss.id}/permissions/grant`, admin, { permission: 'HR.Employees.AssignPermissions', reason: 'KPROOF #182', expiresAt: null }, [204]);
      const allowed = await userToken(admin, boss); // the permissions are read at sign-in
      const ends = await same('manager with the permission', allowed);
      eq(ends(none.id), inDays(3), 'the manager with the permission: their own person');
      ok(!(await list(allowed)).items.some((r) => r.id === outside.id), 'and nobody outside');
    } finally {
      sql(`update hr.settings set "Value" = '${saved}' where "Key" = 'Permissions.ExpiringSoonDays'`);
    }
  });

  const fourReaders = async () => {
    const auditor = await newUser(admin, 'othermgr', ['Auditor'], { departmentId: other });
    return [['Admin', admin], ['HR', hr], ['Auditor', auditor.token], ['manager', await userToken(admin, boss)]];
  };

  await s.proof(8, 'The role names in a person\'s file = those of their row', async () => {
    for (const [who, token] of await fourReaders()) {
      const rows = await rowsOf(token);
      const wrong = (await Promise.all(rows.map(async (r) => {
        const { roleNamesAr } = await api('GET', `/api/employees/${r.id}`, token);
        return JSON.stringify(roleNamesAr) === JSON.stringify(r.roleNamesAr) ? null : `${r.employeeNumber}: ${JSON.stringify(roleNamesAr)} / ${JSON.stringify(r.roleNamesAr)}`;
      }))).filter(Boolean);
      log(`hrlist 8: ${who} ${rows.length} rows, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: people that differ`);
      const count = async (id) => (await api('GET', `/api/employees/${id}`, token)).roleNamesAr?.length ?? null;
      eq(`${await count(two.id)} ${await count(none.id)}`, who === 'manager' ? 'null null' : '2 0', `${who}: two roles, and none`);
    }
  });

  await s.proof(9, 'hasRole of a row = the person\'s file = whether the Admin sees roles for them; no names for the manager', async () => {
    for (const [who, token] of await fourReaders()) {
      const rows = await rowsOf(token);
      const wrong = (await Promise.all(rows.map(async (r) => {
        const file = await api('GET', `/api/employees/${r.id}`, token);
        const held = (await api('GET', `/api/employees/${r.id}/roles`, admin)).length > 0;
        const names = [r, file].map((x) => (x.roleNamesAr === null ? null : x.roleNamesAr.length > 0));
        const wantNames = who === 'manager' ? null : held;
        return r.hasRole === held && file.hasRole === held && names.every((n) => n === wantNames)
          ? null : `${r.employeeNumber}: ${r.hasRole} ${file.hasRole} ${names.join(' ')} / ${held}`;
      }))).filter(Boolean);
      log(`hrlist 9: ${who} ${rows.length} rows, ${rows.filter((r) => !r.hasRole).length} without a role, wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: people that differ`);
      const of = (id) => rows.find((r) => r.id === id).hasRole;
      eq(`${of(two.id)} ${of(none.id)}`, 'true false', `${who}: two roles, and none`);
    }
  });

  await s.proof(10, 'A role in the filter changes nothing for a department manager, who may not read roles', async () => {
    const token = await userToken(admin, boss);
    const roles = [['held in the team', await roleId(admin, 'Cook')], ['held by nobody in the team', await roleId(admin, 'Auditor')], ['unknown', randomUUID()]];
    for (const [filters, params] of [['no other filter', {}], ['a department', { departmentId: mine }], ['the second page', { page: 1, pageSize: 1 }]]) {
      const plain = await list(token, params);
      ok(plain.totalCount >= 2 && plain.items.length > 0, `${filters}: the manager has people to see`);
      for (const [which, id] of roles) {
        const sent = await list(token, { ...params, roleId: id });
        log(`hrlist 10: ${filters}, a role ${which}: total ${sent.totalCount}, without it ${plain.totalCount}`);
        eq(JSON.stringify(sent), JSON.stringify(plain), `${filters}, a role ${which}: the whole answer`);
      }
    }
  });

  await s.proof(11, 'The Admin, HR and an Auditor, who may read roles, get only the holders of the role', async () => {
    const [held, unheld] = [await roleId(admin, 'Cook'), await roleId(admin, 'Auditor')];
    for (const [who, token] of (await fourReaders()).filter(([reader]) => reader !== 'manager')) {
      const holders = await list(token, { departmentId: mine, roleId: held });
      eq(`${holders.totalCount} ${holders.items.map((r) => r.id).join()}`, `1 ${two.id}`, `${who}: the one Cook of the department`);
      const nobody = await list(token, { departmentId: mine, roleId: unheld });
      eq(`${nobody.totalCount} ${nobody.items.length}`, '0 0', `${who}: a role nobody in the department holds`);
    }
  });

  return s.results;
}
