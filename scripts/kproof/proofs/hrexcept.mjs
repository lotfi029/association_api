// «الصلاحيات الخاصة», a person's exceptions (association_docs#180): what the permission map, the notice and the batch call give
// the tab. Proofs:
//   1  each exception in the map carries its reason and the Arabic name of who made it (= that person's own profile), for the
//      Admin and HR; a change replaces both; a permission with no exception has null in both
//   2  several at once: one reason and one last day on all of them; one bad item, an empty reason or a past day saves nothing
//   3  the last day is a full day in Cairo: today is accepted, yesterday refused; an exception that has ended says so, keeps
//      its reason and author, and no longer counts
//   4  the notice carries the person's name (= their file) and the reason (= the map); endless, ended and far ones are not in it
//   5  giving and denying change what the map says the person has, and cancelling puts it back; nobody changes their own
//   6  a department manager gets 403; given the permission, their own people are read and anyone else is 404;
//      the notice gives them their own people only, and the Admin and HR everyone
// Refusals on a more-privileged person are rv1 6 and 10. Fresh KPROOF-RV people per run (rvlib.mjs).
import { api, dayOffset, eq, ok, sql, sql1, suite, today, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { giveRole, newDepartment, newEmployee, newUser, setManager } from './rvlib.mjs';

const [VIEW, CREATE, UPDATE] = ['HR.Departments.View', 'HR.Departments.Create', 'HR.Departments.Update'];
const url = (id, rest) => `/api/employees/${id}/permissions/${rest}`;
const map = async (token, id) => new Map((await api('GET', url(id, 'map'), token)).permissions.map((p) => [p.permission, p]));
const exceptions = async (token, id) => [...(await map(token, id)).values()].filter((p) => p.overrideState !== 'Inherited');
const myName = async (token) => (await api('GET', '/api/employees/me', token)).displayName;
const item = (permission, state, expiresAt = null) => ({ permission, state, expiresAt });
/** The end of a day in Cairo as an instant, worked out by the database and not by the code under proof. */
const endOf = (day) => sql1(`select to_char(('${day} 23:59:59'::timestamp at time zone 'Africa/Cairo') at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')`);
const endedYesterday = (id, permission) => sql(`update hr.user_permission_overrides set "ExpiresAt"='${endOf(dayOffset(-1))}' where "UserId"='${id}' and "Permission"='${permission}'`);

export default async function hrexcept(f) {
  const s = suite('hrexcept');
  const { admin, hr } = f.tokens;
  const [adminName, hrName] = [await myName(admin), await myName(hr)];

  await s.proof(1, 'The map carries the reason and the author\'s Arabic name of each exception, and null where there is none', async () => {
    ok(adminName !== hrName, 'setup: the two authors have different names');
    const person = await newEmployee(admin, 'colleague');
    await api('POST', url(person.id, 'grant'), admin, { permission: VIEW, reason: 'KPROOF سبب المدير', expiresAt: null }, [204]);
    await api('POST', url(person.id, 'deny'), hr, { permission: CREATE, reason: 'KPROOF سبب الموارد', expiresAt: null }, [204]);
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      const all = await map(token, person.id);
      const [given, denied] = [all.get(VIEW), all.get(CREATE)];
      eq(`${given.overrideState} | ${given.reason} | ${given.madeByNameAr}`, `Granted | KPROOF سبب المدير | ${adminName}`, `${who}: the given one`);
      eq(`${denied.overrideState} | ${denied.reason} | ${denied.madeByNameAr}`, `Denied | KPROOF سبب الموارد | ${hrName}`, `${who}: the denied one`);
      const none = [...all.values()].filter((p) => p.overrideState === 'Inherited');
      eq(none.length, all.size - 2, `${who}: the rest have no exception`);
      ok(none.every((p) => p.reason === null && p.madeByNameAr === null), `${who}: and null in both fields`);
    }
    await api('POST', url(person.id, 'deny'), hr, { permission: VIEW, reason: 'KPROOF تغيّر', expiresAt: null }, [204]);
    const changed = (await map(admin, person.id)).get(VIEW);
    eq(`${changed.overrideState} | ${changed.reason} | ${changed.madeByNameAr}`, `Denied | KPROOF تغيّر | ${hrName}`, 'after HR changed it');
  });

  await s.proof(2, 'Several at once share one reason and one last day, and are saved all or none', async () => {
    const person = await newEmployee(admin, 'colleague');
    const end = endOf(dayOffset(3));
    const reason = 'KPROOF عدة استثناءات';
    const refused = async (body, code) => {
      const before = JSON.stringify(await exceptions(admin, person.id));
      await expectError('POST', url(person.id, 'batch'), hr, body, 400, code);
      eq(JSON.stringify(await exceptions(admin, person.id)), before, `${code ?? 'no reason'}: nothing saved`);
    };
    const bad = async () => {
      await refused({ reason, items: [item(UPDATE, 'Granted', end), item('HR.No.Such', 'Granted', end)] }, 'Permission.Unknown');
      await refused({ reason, items: [item(UPDATE, 'Granted', end), item('HR.Employees.Update', 'Granted', endOf(dayOffset(-1)))] }, 'Permission.ExpiryMustBeInFuture');
      for (const empty of ['', '   ']) await refused({ reason: empty, items: [item(UPDATE, 'Granted', end)] });
    };
    await bad();
    eq((await exceptions(admin, person.id)).length, 0, 'none yet');
    await api('POST', url(person.id, 'batch'), hr, { reason, items: [item(VIEW, 'Granted', end), item(CREATE, 'Granted', end)] }, [204]);
    const saved = await exceptions(admin, person.id);
    eq(saved.map((p) => p.permission).toSorted().join(), [CREATE, VIEW].join(), 'both');
    for (const p of saved) {
      eq(`${p.overrideState} | ${p.reason} | ${p.madeByNameAr}`, `Granted | ${reason} | ${hrName}`, p.permission);
      eq(Date.parse(p.expiresAt), Date.parse(end), `${p.permission}: the last day`);
    }
    await bad(); // and the two that are there stay as they are
  });

  await s.proof(3, 'The last day is a full day in Cairo; an exception that has ended says so and no longer counts', async () => {
    const person = await newEmployee(admin, 'colleague');
    const give = (day) => ({ reason: 'KPROOF آخر يوم', items: [item(VIEW, 'Granted', endOf(day))] });
    await expectError('POST', url(person.id, 'batch'), hr, give(dayOffset(-1)), 400, 'Permission.ExpiryMustBeInFuture');
    await api('POST', url(person.id, 'batch'), hr, give(today()), [204]);
    let given = (await map(hr, person.id)).get(VIEW);
    eq(`${given.isGranted} ${given.isLapsed}`, 'true false', 'today is the last day: it still works');
    eq(sql1(`select to_char("ExpiresAt" at time zone 'Africa/Cairo', 'YYYY-MM-DD HH24:MI:SS') from hr.user_permission_overrides where "UserId"='${person.id}'`), `${today()} 23:59:59`, 'until the end of the day in Cairo');
    endedYesterday(person.id, VIEW); // the day after: the API itself never accepts an end that has passed
    given = (await map(hr, person.id)).get(VIEW);
    eq(`${given.overrideState} ${given.isLapsed} ${given.isGranted}`, 'Granted true false', 'ended: marked, and not counted');
    eq(`${given.reason} | ${given.madeByNameAr}`, `KPROOF آخر يوم | ${hrName}`, 'it keeps its reason and author');
    await api('POST', url(person.id, 'batch'), hr, give(dayOffset(1)), [204]);
    given = (await map(hr, person.id)).get(VIEW);
    eq(`${given.isLapsed} ${given.isGranted}`, 'false true', 'given again');
  });

  await s.proof(4, 'The notice carries the name and the reason, and only what ends soon', async () => {
    const person = await newEmployee(admin, 'colleague');
    const reason = 'KPROOF ينتهي قريبًا';
    await api('POST', url(person.id, 'batch'), hr, { reason, items: [
      item(VIEW, 'Granted', endOf(dayOffset(1))), item(CREATE, 'Denied', endOf(dayOffset(1))), item(UPDATE, 'Granted'),
      item('HR.Employees.View', 'Granted', endOf(dayOffset(400))), item('HR.Employees.Create', 'Denied', endOf(dayOffset(1))),
    ] }, [204]);
    endedYesterday(person.id, 'HR.Employees.Create');
    const file = await api('GET', `/api/employees/${person.id}`, hr);
    const own = await map(hr, person.id);
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      const rows = (await api('GET', '/api/permissions/expiring', token)).filter((r) => r.employeeId === person.id);
      eq(rows.map((r) => r.permission).toSorted().join(), [CREATE, VIEW].join(), `${who}: the two that end soon`);
      for (const r of rows) {
        const p = own.get(r.permission);
        eq(r.employeeNameAr, `${file.firstNameAr} ${file.lastNameAr}`, `${who}: the name`);
        eq(r.reason, reason, `${who}: the reason`);
        eq(`${r.reason} ${r.isGranted} ${Date.parse(r.expiresAt)}`, `${p.reason} ${p.overrideState === 'Granted'} ${Date.parse(p.expiresAt)}`, `${who}: as the map says`);
      }
    }
  });

  await s.proof(5, 'Giving and denying change what the person has, cancelling puts it back; one\'s own are refused', async () => {
    const person = await newEmployee(admin, 'colleague');
    await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, admin); // a role needs sign-in granted once
    await giveRole(admin, person.id, 'Manager'); // the role gives HR.Employees.View
    const has = async (permission) => (await map(hr, person.id)).get(permission).isGranted;
    eq(`${await has('HR.Employees.View')} ${await has(VIEW)}`, 'true false', 'before');
    await api('POST', url(person.id, 'batch'), hr, { reason: 'KPROOF', items: [item('HR.Employees.View', 'Denied'), item(VIEW, 'Granted')] }, [204]);
    eq(`${await has('HR.Employees.View')} ${await has(VIEW)}`, 'false true', 'with the two exceptions');
    for (const permission of ['HR.Employees.View', VIEW]) await api('DELETE', url(person.id, permission), hr, undefined, [204]);
    eq(`${await has('HR.Employees.View')} ${await has(VIEW)}`, 'true false', 'cancelled');
    eq((await exceptions(hr, person.id)).length, 0, 'none is left');
    await expectError('POST', url(f.users.hr.id, 'batch'), hr, { reason: 'KPROOF', items: [item(VIEW, 'Granted')] }, 409, 'Permission.CannotModifyOwnOverrides');
  });

  await s.proof(6, 'A department manager: 403; with the permission, their own people only', async () => {
    const [mine, other] = [await newDepartment(admin, 'الفريق'), await newDepartment(admin, 'آخر')];
    const inside = await newEmployee(admin, 'colleague', { departmentId: mine });
    const outside = await newEmployee(admin, 'owner', { departmentId: other });
    const boss = await newUser(admin, 'manager', ['Manager'], { departmentId: mine });
    await setManager(admin, mine, boss.id);
    const plain = await userToken(admin, boss); // becoming the manager ends the earlier sign-in
    const batch = { reason: 'KPROOF', items: [item('HR.Employees.View', 'Granted')] };
    await expectError('GET', url(inside.id, 'map'), plain, undefined, 403);
    await expectError('GET', '/api/permissions/expiring', plain, undefined, 403);
    await expectError('POST', url(inside.id, 'batch'), plain, batch, 403);
    await api('POST', url(boss.id, 'grant'), admin, { permission: 'HR.Employees.AssignPermissions', reason: 'KPROOF', expiresAt: null }, [204]);
    const allowed = await userToken(admin, boss); // the permissions and the managed departments are read at sign-in
    await api('POST', url(inside.id, 'batch'), allowed, batch, [204]);
    eq((await map(allowed, inside.id)).get('HR.Employees.View').madeByNameAr, await myName(allowed), 'the manager is the author');
    await expectError('GET', url(outside.id, 'map'), allowed, undefined, 404, 'Employee.NotFound');
    await expectError('POST', url(outside.id, 'batch'), allowed, batch, 404, 'Employee.NotFound');
    const soon = { reason: 'KPROOF ينتهي قريبًا', items: [item(VIEW, 'Granted', endOf(dayOffset(1)))] };
    for (const person of [inside, outside]) await api('POST', url(person.id, 'batch'), admin, soon, [204]);
    const noticed = async (token) => (await api('GET', '/api/permissions/expiring', token)).map((r) => r.employeeId);
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      const all = await noticed(token);
      ok(all.includes(inside.id) && all.includes(outside.id), `${who}: the notice holds both people`);
    }
    eq((await noticed(allowed)).join(), inside.id, 'the manager: the notice holds only the person inside');
  });

  return s.results;
}
