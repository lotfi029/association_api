// Giving and removing a person's roles (association_docs#179): what the windows know before anything is sent must equal what the
// API then does. Proofs:
//   1  mayGive of every role in GET /api/roles = whether POST /api/employees/{id}/roles/{roleId} is accepted (204 / 403), for the
//      Admin, HR and a department manager who was given the right to assign roles; a plain department manager may give none
//   2  mayGive on GET /api/employees/{id}/roles = the same role in the list, and = whether removing it is accepted, for HR and
//      a department manager who may assign roles; false for the Auditor, who reads the roles and gives none
//   3  .../roles/{roleId}/effect = the difference between the person's permission map before and after the role is given, and
//      between after and before when it is removed: with implied permissions, another role, an exception, a denial and a denial that
//      has ended
//   4  the effect needs only the right to assign roles: 200 for who can't read the map; 403 without it, 404 outside a manager's
//      departments and for an unknown role
//   5  canHoldRoles = whether a role is accepted: false before sign-in was ever granted, true after, and after it is turned off
//   6-9  (association_docs#262) a person who never had sign-in stays so, and is refused every role, after: an exception of theirs
//      ends (6), their status changes (7), they become a department manager and are replaced (8), their password is reset, which is
//      itself refused (9)
//   10 a person with sign-in is still signed out by a status change and by becoming or no longer being a manager; one whose sign-in
//      was turned off still gets a new password. (An exception that ends signs out: 6)
//   11 a role the association added, even with no permissions, is given and removed only by who holds
//      Identity.Roles.AssignPermissions: HR and a department manager who may assign roles are refused, the Admin is not
// Fresh KPROOF-RV people per run (rvlib.mjs); one lasting added role.
import { api, eq, log, ok, request, sql, sql1, suite, tempPassword, userToken, waitFor } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, giveRole, newDepartment, newEmployee, newUser, roleId, setManager } from './rvlib.mjs';

const BEYOND = 'Role.CannotGrantBeyondOwnPermissions';
const ADDED = 'Role.AddedRoleNeedsAssignPermissions';
const ADDED_ROLE = 'KPROOF-HRROLES-ADDED';
const NOBODY = '00000000-0000-7000-8000-000000000001';
const rolePath = (person, role) => `/api/employees/${person}/roles/${role}`;
const effect = (token, person, role) => api('GET', `${rolePath(person, role)}/effect`, token);
const names = (list) => list.toSorted().join();

export default async function hrroles(f) {
  const s = suite('hrroles');
  const { admin, hr } = f.tokens;
  // An added role with no permissions, made before the lists are read: nothing in it is beyond anyone.
  const addedId = (await api('GET', '/api/roles', admin)).find((r) => r.name === ADDED_ROLE)?.id
    ?? (await api('POST', '/api/roles', admin, { name: ADDED_ROLE, nameAr: 'KPROOF-دور مضاف', description: 'KPROOF HR' }, [201])).id;
  await api('PUT', `/api/roles/${addedId}/permissions`, admin, { permissions: [] });
  const roles = await api('GET', '/api/roles', admin);
  const idOf = (name) => roles.find((r) => r.name === name).id;
  const [mine, other] = [await newDepartment(admin, 'الفريق'), await newDepartment(admin, 'آخر')];

  // A manager stays limited to their departments: the two permissions come as exceptions, not from a wider role.
  const boss = await newUser(admin, 'manager', ['Manager'], { departmentId: mine });
  await setManager(admin, mine, boss.id);
  const plainManager = await userToken(admin, boss);
  const giver = await newUser(admin, 'othermgr', ['Manager'], { departmentId: other });
  await setManager(admin, other, giver.id);
  const exception = (id, kind, permission) => api('POST', `/api/employees/${id}/permissions/${kind}`, admin, { permission, reason: 'KPROOF #179', expiresAt: null }, [204]);
  for (const permission of ['HR.Employees.AssignRoles', 'Identity.Roles.View']) await exception(giver.id, 'grant', permission);
  const givingManager = await userToken(admin, giver);

  /** Someone who may be given a role: the sign-in was granted once. */
  const newTarget = async (departmentId) => {
    const person = await newEmployee(admin, 'target', { departmentId });
    await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, admin);
    return person;
  };
  const target = await newTarget(mine);
  const inOther = await newTarget(other);

  await s.proof(1, 'mayGive of each role = whether giving it is accepted, for the Admin, HR and department managers', async () => {
    const readers = [['Admin', admin, target, null], ['HR', hr, target, 'Employee,HR,Manager'], ['a manager who gives roles', givingManager, inOther, 'Employee,Manager']];
    for (const [who, token, person, want] of readers) {
      const list = await api('GET', '/api/roles', token);
      eq(names(list.map((r) => r.id)), names(roles.map((r) => r.id)), `${who}: every role is listed`);
      const wrong = [];
      for (const r of list) {
        const did = await attempt('POST', rolePath(person.id, r.id), token);
        if (did.status === 204) await api('DELETE', rolePath(person.id, r.id), admin, undefined, [204]);
        if (r.mayGive ? did.status !== 204 : did.status !== 403 || did.code !== (r.isDefault ? BEYOND : ADDED)) wrong.push(`${r.name}: says ${r.mayGive}, the API ${did.status} ${did.code ?? ''}`);
      }
      const may = list.filter((r) => r.mayGive).map((r) => r.name);
      log(`hrroles 1: ${who} may give ${names(may)}; wrong ${wrong.length}`);
      eq(wrong.join('; '), '', `${who}: roles that differ`);
      eq(names(may), want ?? names(list.map((r) => r.name)), `${who}: exactly these roles, added ones included`);
    }
    await expectError('GET', '/api/roles', plainManager, undefined, 403);
    for (const r of roles) eq((await attempt('POST', rolePath(target.id, r.id), plainManager)).status, 403, `a plain manager gives ${r.name}`);
  });

  await s.proof(2, 'mayGive on a person\'s roles = the list, and = whether removing the role is accepted', async () => {
    const person = await newTarget(mine);
    for (const [who, token, holder] of [['HR', hr, person], ['a manager who gives roles', givingManager, await newTarget(other)]]) {
      const listed = Object.fromEntries((await api('GET', '/api/roles', token)).map((r) => [r.id, r.mayGive]));
      for (const name of ['Employee', 'Manager', 'Cook']) await giveRole(admin, holder.id, name);
      const held = await api('GET', `/api/employees/${holder.id}/roles`, token);
      eq(names(held.map((r) => r.name)), 'Cook,Employee,Manager', `${who}: the person's roles`);
      for (const r of held) {
        eq(r.mayGive, listed[r.id], `${who}: ${r.name}: both reads`);
        eq(r.mayGive, r.name !== 'Cook', `${who}: ${r.name}`);
      }
      await expectError('DELETE', rolePath(holder.id, idOf('Cook')), token, undefined, 403, BEYOND);
      await api('DELETE', rolePath(holder.id, idOf('Cook')), admin, undefined, [204]);
      for (const name of ['Employee', 'Manager']) await api('DELETE', rolePath(holder.id, idOf(name)), token, undefined, [204]);
    }
    const auditor = await newUser(admin, 'colleague', ['Auditor']);
    const seen = await api('GET', '/api/roles', auditor.token);
    eq(names(seen.filter((r) => r.mayGive).map((r) => r.name)), '', 'the Auditor gives none');
    eq((await attempt('POST', rolePath(person.id, idOf('Employee')), auditor.token)).status, 403, 'and is refused');
  });

  await s.proof(3, 'The effect of a role = what the person\'s permission map gains and loses', async () => {
    const person = await newTarget(mine);
    const map = async () => (await api('GET', `/api/employees/${person.id}/permissions/map`, admin)).permissions.filter((p) => p.isGranted).map((p) => p.permission);
    const labels = Object.fromEntries((await api('GET', '/api/permissions/catalog', admin)).map((p) => [p.permission, p]));
    const minus = (a, b) => a.filter((p) => !b.includes(p));
    const check = async (label, name) => {
      const id = idOf(name);
      const before = await map();
      const adds = await effect(admin, person.id, id);
      eq(names(await map()), names(before), `${label}: asking changes nothing`);
      await api('POST', rolePath(person.id, id), admin, undefined, [204]);
      const after = await map();
      const loses = await effect(admin, person.id, id);
      await api('DELETE', rolePath(person.id, id), admin, undefined, [204]);
      const end = await map();
      eq(`${adds.isHeld} ${loses.isHeld}`, 'false true', `${label}: isHeld`);
      eq(names(adds.permissions.map((p) => p.permission)), names(minus(after, before)), `${label}: what giving adds`);
      eq(names(loses.permissions.map((p) => p.permission)), names(minus(after, end)), `${label}: what removing takes away`);
      for (const p of adds.permissions) eq(`${p.module} ${p.labelAr}`, `${labels[p.permission].module} ${labels[p.permission].labelAr}`, `${label}: the name of ${p.permission}`);
      log(`hrroles 3: ${label}: ${adds.permissions.length}`);
      return adds.permissions.map((p) => p.permission);
    };

    const alone = await check('InventoryManager alone', 'InventoryManager');
    eq(alone.length, roles.find((r) => r.name === 'InventoryManager').permissionCount, 'alone, the count of the role itself');
    eq((await check('Employee', 'Employee')).length, 0, '«Employee» adds nothing');

    await giveRole(admin, person.id, 'Storekeeper');
    const beside = await check('InventoryManager beside Storekeeper', 'InventoryManager');
    ok(beside.length > 0 && beside.length < alone.length, 'what the other role gives is left out');
    ok(!beside.includes('Inventory.Stock.View'), 'one that both hold');

    // Submitting a count implies seeing the counts, so that exception leaves neither for the role to add.
    await exception(person.id, 'grant', 'Inventory.StockCounts.Submit');
    const withGrant = await check('with an exception that gives', 'InventoryManager');
    ok(beside.includes('Inventory.StockCounts.View'), 'added before the exception');
    ok(!withGrant.includes('Inventory.StockCounts.Submit') && !withGrant.includes('Inventory.StockCounts.View'), 'the exception and what it implies are left out');

    // Denying the view denies whatever needs it.
    await exception(person.id, 'deny', 'Inventory.Reports.View');
    const withDenial = await check('with a denial', 'InventoryManager');
    ok(withGrant.includes('Inventory.Reports.View') && !withDenial.some((p) => p.startsWith('Inventory.Reports.')), 'the denied one and what needs it are left out');

    // The denial ends. Moved into the past in the database: the API never accepts an end that has passed.
    sql(`update hr.user_permission_overrides set "ExpiresAt"=now() - interval '1 day' where "UserId"='${person.id}' and "Permission"='Inventory.Reports.View'`);
    const withEnded = await check('with a denial that has ended', 'InventoryManager');
    eq(names(withEnded), names(withGrant), 'an ended denial hides nothing: the same as before it was made');
  });

  await s.proof(4, 'Who may read the effect: the right to assign roles, inside one\'s own scope', async () => {
    const cook = idOf('Cook');
    await expectError('GET', `/api/employees/${inOther.id}/permissions/map`, givingManager, undefined, 403);
    const read = async (token) => JSON.stringify(await effect(token, inOther.id, cook));
    const want = await read(admin);
    eq(await read(givingManager), want, 'a manager who can\'t read the map gets the Admin\'s answer');
    eq(await read(hr), want, 'HR too');
    await expectError('GET', `${rolePath(target.id, cook)}/effect`, givingManager, undefined, 404, 'Employee.NotFound');
    await expectError('GET', `${rolePath(target.id, cook)}/effect`, plainManager, undefined, 403);
    await expectError('GET', `${rolePath(target.id, NOBODY)}/effect`, admin, undefined, 404, 'Role.NotFound');
    await expectError('GET', `${rolePath(NOBODY, cook)}/effect`, admin, undefined, 404, 'Employee.NotFound');
  });

  await s.proof(5, 'canHoldRoles = whether a role is accepted, before sign-in, with it and after it is turned off', async () => {
    const employee = await roleId(admin, 'Employee');
    const person = await newEmployee(admin, 'colleague');
    const says = async () => (await api('GET', `/api/employees/${person.id}`, hr)).canHoldRoles;
    eq(await says(), false, 'never had sign-in');
    await expectError('POST', rolePath(person.id, employee), hr, undefined, 409, 'Employee.AccessNotGranted');
    await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, hr);
    eq(await says(), true, 'with sign-in');
    await api('POST', `/api/employees/${person.id}/access/revoke`, hr, undefined, [200, 204]);
    eq(await says(), true, 'turned off');
    await api('POST', rolePath(person.id, employee), hr, undefined, [204]);
  });

  // ---- association_docs#262: nothing but granting sign-in makes a person one who may hold a role ----
  const setStatus = (id, newStatus) => api('PUT', `/api/employees/${id}/status`, admin, { newStatus, terminationDate: null }, [204]);
  /** Fails unless the file says that they may hold no role, and the API refuses one. */
  const mayHoldNone = async (person, when) => {
    eq((await api('GET', `/api/employees/${person.id}`, hr)).canHoldRoles, false, `canHoldRoles ${when}`);
    await expectError('POST', rolePath(person.id, idOf('Employee')), hr, undefined, 409, 'Employee.AccessNotGranted');
  };

  await s.proof(6, 'Never had sign-in: no role after an exception of theirs ends', async () => {
    const person = await newEmployee(admin, 'colleague');
    const signedIn = await newUser(admin, 'stamp');
    for (const { id } of [person, signedIn]) await exception(id, 'grant', 'Identity.Roles.View');
    await mayHoldNone(person, 'with an exception');
    eq((await request('GET', '/api/me', { token: signedIn.token })).status, 200, 'the other person is signed in');
    // Moved into the past in the database: the API never accepts an end that has passed. The job runs every minute.
    // One run takes both people, the earlier end first: once the one with sign-in is signed out, the other has been dealt with.
    sql(`update hr.user_permission_overrides set "ExpiresAt"=now() - (case "UserId" when '${person.id}' then 2 else 1 end) * interval '1 minute'
      where "UserId" in ('${person.id}','${signedIn.id}')`);
    const token = signedIn.token;
    await waitFor(async () => (await request('GET', '/api/me', { token })).status === 401, 'the person with sign-in is signed out', 100_000);
    eq(sql1(`select "ExpirySwept" from hr.user_permission_overrides where "UserId"='${person.id}'`), 't', 'the exception is marked as ended');
    await mayHoldNone(person, 'after the exception ended');
  });

  await s.proof(7, 'Never had sign-in: no role after a suspension and the return to work', async () => {
    const person = await newEmployee(admin, 'colleague');
    await setStatus(person.id, 'Suspended');
    await mayHoldNone(person, 'suspended');
    await setStatus(person.id, 'Active');
    await mayHoldNone(person, 'active again');
  });

  await s.proof(8, 'Never had sign-in: no role as a department manager, nor after being replaced', async () => {
    const [person, next] = [await newEmployee(admin, 'manager'), await newEmployee(admin, 'othermgr')];
    const department = await newDepartment(admin, 'مدير بلا دخول');
    await setManager(admin, department, person.id);
    await mayHoldNone(person, 'as the manager');
    await setManager(admin, department, next.id);
    await mayHoldNone(person, 'replaced');
    await mayHoldNone(next, 'as the next manager');
  });

  await s.proof(9, 'Never had sign-in: a password reset is refused, and leaves no role possible', async () => {
    const person = await newEmployee(admin, 'colleague');
    const did = await attempt('POST', `/api/employees/${person.id}/password-reset`, hr, { newPassword: tempPassword() });
    await mayHoldNone(person, 'after a reset was asked for');
    eq(`${did.status} ${did.code}`, '409 Employee.AccessNotGranted', 'the reset');
  });

  await s.proof(10, 'With sign-in: still signed out by a status change and by managing a department; a reset still works after it is turned off', async () => {
    const works = async (token) => (await request('GET', '/api/me', { token })).status;
    const person = await newUser(admin, 'stamp');
    eq(await works(person.token), 200, 'signed in');
    const department = await newDepartment(admin, 'مدير له دخول');
    await setManager(admin, department, person.id);
    eq(await works(person.token), 401, 'after becoming the manager');
    const asManager = await userToken(admin, person);
    await setManager(admin, department, null);
    eq(await works(asManager), 401, 'after no longer being the manager');
    const again = await userToken(admin, person);
    await setStatus(person.id, 'Suspended');
    eq(await works(again), 401, 'after the suspension');
    // The suspension turned the sign-in off; it was granted once, so nothing is refused.
    eq((await api('GET', `/api/employees/${person.id}`, hr)).canHoldRoles, true, 'canHoldRoles');
    await api('POST', `/api/employees/${person.id}/password-reset`, hr, { newPassword: tempPassword() }, [204]);
  });

  await s.proof(11, 'An added role with no permissions: only who may assign permissions gives and removes it', async () => {
    const added = async (path, token) => (await api('GET', path, token)).find((r) => r.id === addedId);
    const listed = await added('/api/roles', admin);
    eq(`${listed.isDefault} ${listed.permissionCount} ${listed.mayGive}`, 'false 0 true', 'added, empty, and the Admin may give it');
    for (const [who, token, person] of [['HR', hr, await newTarget(mine)], ['a manager who gives roles', givingManager, await newTarget(other)]]) {
      const held = () => added(`/api/employees/${person.id}/roles`, token);
      eq((await added('/api/roles', token)).mayGive, false, `${who}: the list`);
      await expectError('POST', rolePath(person.id, addedId), token, undefined, 403, ADDED);
      ok(!(await held()), `${who}: the refused call gave nothing`);
      await api('POST', rolePath(person.id, addedId), admin, undefined, [204]);
      eq((await held()).mayGive, false, `${who}: the person's roles`);
      await expectError('DELETE', rolePath(person.id, addedId), token, undefined, 403, ADDED);
      ok(await held(), `${who}: the refused call removed nothing`);
      await api('DELETE', rolePath(person.id, addedId), admin, undefined, [204]);
      ok(!(await held()), `${who}: the Admin removed it`);
    }
  });

  return s.results;
}
