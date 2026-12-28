// RV1 (API review): HR privilege and scope - HR-H1, H2, M2, M3. HR-REDESIGN (2026-11): the leave proofs (H3, M1, M4)
// were removed with the leave feature. One case per finding; each shows the exploit
// failing with its status and code, and the legitimate path still working. Proofs 6-9 (2026-12): the same rule on status,
// sign-in, unlocking and exceptions. Proof 10: a denial of what the actor lacks is not theirs to lift. Fresh KPROOF-RV employees per run (rvlib.mjs).

import { adminToken, api, eq, log, login, ok, request, roleUser, sql, sql1, suite, tempPassword, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { giveRole, newDepartment, newEmployee, newUser, roleId, setManager } from './rvlib.mjs';

const ASSIGN = 'Identity.Roles.AssignPermissions';
const MORE_PRIVILEGED = 'Employee.CannotManageMorePrivileged';
const DENIAL = 'Permission.CannotLiftDenialYouLack';

/** Everything the refused actions could touch on one employee: the row, their exceptions, live sessions, change log and events. */
const stateOf = (id) => sql(`
  select 'employee', "EmploymentStatus", "HasSystemAccess", "LockoutEnd", "AccessFailedCount", "SecurityStamp", "TerminationDate" from hr."AspNetUsers" where "Id"='${id}';
  select "Permission", "IsGranted", "ExpiresAt", "Reason", "UpdatedAtUtc" from hr.user_permission_overrides where "UserId"='${id}' order by "Permission";
  select 'live sessions', count(*) from hr.refresh_tokens where "EmployeeId"='${id}' and "RevokedAt" is null;
  select 'log rows', count(*) from shared.audit_logs where entity_id='${id}' or new_values::text like '%${id}%' or old_values::text like '%${id}%';
  select 'events', count(*) from shared.outbox_messages where content::text like '%${id}%'`);

/** Every way of changing a person's status, sign-in, lock and exceptions: [what, method, path, body]. The target already has
 * a granted HR.Departments.View and a denied HR.Departments.Create (withExceptions). HR holds every permission named here. */
const REASON = 'KPROOF RV1 guard';
const statusAction = (id, newStatus) => [`status ${newStatus}`, 'PUT', `/api/employees/${id}/status`, { newStatus, terminationDate: null }];
const revokeAction = (id) => ['turn sign-in off', 'POST', `/api/employees/${id}/access/revoke`, undefined];
const unlockAction = (id) => ['unlock', 'POST', `/api/employees/${id}/unlock`, undefined];
const exceptionActions = (id) => [
  ['give an exception', 'POST', `/api/employees/${id}/permissions/grant`, { permission: 'HR.Employees.View', reason: REASON, expiresAt: null }],
  ['deny an exception', 'POST', `/api/employees/${id}/permissions/deny`, { permission: 'HR.Employees.Create', reason: REASON, expiresAt: null }],
  ['cancel a given exception', 'DELETE', `/api/employees/${id}/permissions/HR.Departments.View`, undefined],
  ['cancel a denied exception', 'DELETE', `/api/employees/${id}/permissions/HR.Departments.Create`, undefined],
  ['several exceptions at once', 'POST', `/api/employees/${id}/permissions/batch`, { reason: REASON, items: [
    { permission: 'HR.Employees.Update', state: 'Granted', expiresAt: null },
    { permission: 'HR.Departments.Update', state: 'Denied', expiresAt: null },
    { permission: 'HR.Departments.View', state: 'Reset', expiresAt: null },
  ] }],
];

/** A fresh employee who may sign in with a known password, holding `roles` - without the sign-ins newUser spends (10 a minute). */
async function signInEmployee(admin, label, roles) {
  const emp = await newEmployee(admin, label);
  const password = tempPassword();
  await api('POST', `/api/employees/${emp.id}/access/grant`, admin, { initialPassword: password }, [204]);
  for (const role of roles) await giveRole(admin, emp.id, role);
  return { ...emp, password };
}

async function withExceptions(admin, id) {
  await api('POST', `/api/employees/${id}/permissions/grant`, admin, { permission: 'HR.Departments.View', reason: REASON, expiresAt: null }, [204]);
  await api('POST', `/api/employees/${id}/permissions/deny`, admin, { permission: 'HR.Departments.Create', reason: REASON, expiresAt: null }, [204]);
}

/** Locks the account the way it really happens: the fifth wrong password in a row (the first four are set in the database,
 * so the proof spends one sign-in, not five). */
async function lockOut(emp) {
  sql(`update hr."AspNetUsers" set "AccessFailedCount"=4 where "Id"='${emp.id}'`);
  eq((await login(emp.userName, tempPassword())).status, 401, 'the fifth wrong password');
  const minutes = Number(sql1(`select extract(epoch from "LockoutEnd" - now()) / 60 from hr."AspNetUsers" where "Id"='${emp.id}'`));
  ok(minutes > 29 && minutes <= 30, `locked for half an hour (${minutes})`);
}

/** The org's real Admin (AMS_ADMIN_USER locally; admin@local in the cloud). */
const realAdminId = () => {
  const name = process.env.AMS_ADMIN_USER ?? 'admin@local';
  return sql1(`select "Id" from hr."AspNetUsers" where lower("UserName") = lower('${name}') or lower("Email") = lower('${name}') limit 1`);
};

export default async function rv1(f) {
  const s = suite('rv1');
  // The fixture's admin token is ~15 min old by the time the later runners start - refresh it (the fixture helpers
  // read f.tokens.admin too).
  f.tokens.admin = await adminToken();
  const admin = f.tokens.admin;
  const hrUser = roleUser('HR');
  const hr = await userToken(admin, hrUser);

  // A target with access and the Employee role, for H1/H2.
  const target = await newUser(admin, 'target', ['Employee']);

  await s.proof(1, 'HR-H1 an HR user cannot assign Admin (403); HR can still assign Manager', async () => {
    await expectError('POST', `/api/employees/${target.id}/roles/${await roleId(admin, 'Admin')}`, hr, undefined, 403, 'Role.CannotGrantBeyondOwnPermissions');
    eq(sql1(`select count(*) from hr."AspNetUserRoles" ur join hr."AspNetRoles" r on r."Id"=ur."RoleId" where ur."UserId"='${target.id}' and r."Name"='Admin'`), 0, 'target holds Admin');
    await api('POST', `/api/employees/${target.id}/roles/${await roleId(admin, 'Manager')}`, hr, undefined, [204]);
    eq(sql1(`select count(*) from hr."AspNetUserRoles" ur join hr."AspNetRoles" r on r."Id"=ur."RoleId" where ur."UserId"='${target.id}' and r."Name"='Manager'`), 1, 'target holds Manager');
  });

  await s.proof(2, 'HR-H2 HR cannot reset Admin\'s password (403) nor re-grant it (409); HR can reset a plain employee', async () => {
    const adminUser = { id: realAdminId() };
    const hashBefore = sql1(`select "PasswordHash" from hr."AspNetUsers" where "Id"='${adminUser.id}'`);
    await expectError('POST', `/api/employees/${adminUser.id}/password-reset`, hr, { newPassword: tempPassword() }, 403, 'Employee.CannotManageMorePrivileged');
    await expectError('POST', `/api/employees/${adminUser.id}/access/grant`, hr, { initialPassword: tempPassword() }, 409, 'Employee.AlreadyHasAccess');
    await expectError('POST', `/api/employees/${adminUser.id}/access/grant-with-generated-password`, hr, undefined, 409, 'Employee.AlreadyHasAccess');
    eq(sql1(`select "PasswordHash" from hr."AspNetUsers" where "Id"='${adminUser.id}'`), hashBefore, 'Admin password hash unchanged');
    // A more-privileged target that is not Admin (N8): a Storekeeper holds inventory permissions HR lacks.
    const sk = await newUser(admin, 'sk', ['Storekeeper']);
    await expectError('POST', `/api/employees/${sk.id}/password-reset`, hr, { newPassword: tempPassword() }, 403, 'Employee.CannotManageMorePrivileged');
    // Legitimate: a plain employee (Employee + Manager, both within HR's own permissions).
    await api('POST', `/api/employees/${target.id}/password-reset`, hr, { newPassword: tempPassword() }, [204]);
    eq(sql1(`select "MustChangePassword" from hr."AspNetUsers" where "Id"='${target.id}'`), 't', 'reset forces a change');
  });

  await s.proof(4, 'HR-M2 the last AssignPermissions holder keeps it: an implied deny, a status change and turning sign-in off are refused; HR is refused earlier; a deny that leaves a holder still works', async () => {
    // The org's real Admin (AMS_ADMIN_USER) stays the only enabled holder for the duration: every OTHER enabled holder gets a
    // temporary direct deny (admin), which is reset in finally. The implied deny on the real Admin must then be refused -
    // so the real Admin is never changed on the success path.
    const realAdmin = realAdminId();
    ok(realAdmin, 'real admin row');
    const others = sql(`select distinct u."Id" from hr."AspNetUsers" u
      left join hr."AspNetUserRoles" ur on ur."UserId"=u."Id" left join hr."AspNetRoleClaims" rc on rc."RoleId"=ur."RoleId" and rc."ClaimType"='permissions' and rc."ClaimValue"='${ASSIGN}'
      left join hr.user_permission_overrides o on o."UserId"=u."Id" and o."Permission"='${ASSIGN}' and o."IsGranted" and o."ExpiresAt" is null
      where u."HasSystemAccess" and u."EmploymentStatus"=1 and (rc."Id" is not null or o."Id" is not null) and u."Id" <> '${realAdmin}'`).split('\n').filter(Boolean);
    const clash = others.filter((id) => sql1(`select 1 from hr.user_permission_overrides where "UserId"='${id}' and "Permission" in ('${ASSIGN}','Identity.Roles.View')`));
    if (clash.length) throw new Error(`setup: ${clash.length} holder(s) already carry an override on these permissions - refusing to touch them`);
    log(`  other enabled holders: ${others.length}`);
    // HR itself is refused earlier, by the privilege rule. Whoever passes that rule on a holder holds AssignPermissions too, so
    // the last-holder check is reached by a TEMPORARY holder: a grant with an end date never counts as a remaining holder (G8).
    const temporary = await newUser(admin, 'rv1temp', ['HR']);
    await api('POST', `/api/employees/${temporary.id}/permissions/grant`, admin, { permission: ASSIGN, reason: 'KPROOF RV1 M2 temporary holder', expiresAt: new Date(Date.now() + 3600_000).toISOString() }, [204]);
    const holder = await userToken(admin, temporary);
    const denied = [];
    try {
      for (const id of others) {
        await api('POST', `/api/employees/${id}/permissions/deny`, admin, { permission: ASSIGN, reason: 'KPROOF RV1 M2 setup', expiresAt: null }, [204]);
        denied.push(id);
      }
      const deny = { permission: 'Identity.Roles.View', reason: 'RV1 exploit', expiresAt: null };
      const batch = { reason: 'RV1 exploit', items: [{ permission: 'Identity.Roles.View', state: 'Denied', expiresAt: null }] };
      // Denying Identity.Roles.View on the last holder used to pass the exact-string G1 and strip AssignPermissions through
      // deny expansion.
      await expectError('POST', `/api/employees/${realAdmin}/permissions/deny`, holder, deny, 409, 'Permission.LastAssignPermissionsHolder');
      eq(sql1(`select count(*) from hr.user_permission_overrides where "UserId"='${realAdmin}' and "Permission"='Identity.Roles.View'`), 0, 'no deny row on the real admin');
      // Batch path, status and sign-in: same rule.
      await expectError('POST', `/api/employees/${realAdmin}/permissions/batch`, holder, batch, 409, 'Permission.LastAssignPermissionsHolder');
      await expectError('PUT', `/api/employees/${realAdmin}/status`, holder, { newStatus: 'Suspended', terminationDate: null }, 403, 'Employee.LastAssignPermissionsHolder');
      await expectError('POST', `/api/employees/${realAdmin}/access/revoke`, holder, undefined, 403, 'Employee.LastAssignPermissionsHolder');
      // HR holds HR.Employees.AssignPermissions (the route) but not Identity.Roles.AssignPermissions.
      await expectError('POST', `/api/employees/${realAdmin}/permissions/deny`, hr, deny, 403, MORE_PRIVILEGED);
      await expectError('POST', `/api/employees/${realAdmin}/permissions/batch`, hr, batch, 403, MORE_PRIVILEGED);
    } finally {
      // Safety net: if a deny ever slipped through on the real admin, remove it first.
      if (sql1(`select 1 from hr.user_permission_overrides where "UserId"='${realAdmin}' and "Permission"='Identity.Roles.View'`)) {
        await api('DELETE', `/api/employees/${realAdmin}/permissions/Identity.Roles.View`, admin, undefined, [204]);
      }
      for (const id of denied) await api('DELETE', `/api/employees/${id}/permissions/${ASSIGN}`, admin, undefined, [204]);
    }
    // Legitimate: with the other holders back, an implied deny on one of them passes (a holder remains), then is reset.
    const victim = await newUser(admin, 'm2victim', ['Employee']);
    await api('POST', `/api/employees/${victim.id}/permissions/deny`, hr, { permission: 'HR.Employees.View', reason: 'RV1 legit', expiresAt: null }, [204]);
    await api('DELETE', `/api/employees/${victim.id}/permissions/HR.Employees.View`, hr, undefined, [204]);
  });

  await s.proof(5, 'HR-M3 removing a role kills the live token on the next request (401); adding one does not', async () => {
    const u = await newUser(admin, 'stamp', ['Employee', 'Manager']);
    eq((await request('GET', '/api/employees/me', { token: u.token })).status, 200, 'token works');
    await giveRole(admin, u.id, 'HR'); // an addition: no bump
    eq((await request('GET', '/api/employees/me', { token: u.token })).status, 200, 'token survives an addition');
    await api('DELETE', `/api/employees/${u.id}/roles/${await roleId(admin, 'HR')}`, admin, undefined, [204]);
    eq((await request('GET', '/api/employees/me', { token: u.token })).status, 401, 'token after a role removal');
    // Deny kills the fresh token too.
    const t2 = await userToken(admin, u);
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'HR.Employees.View', reason: 'RV1 M3', expiresAt: null }, [204]);
    eq((await request('GET', '/api/employees/me', { token: t2 })).status, 401, 'token after a deny');
  });

  await s.proof(6, 'HR cannot change the status, sign-in, lock or exceptions of a more-privileged person (403), and nothing is changed or logged; reading their permissions still works', async () => {
    for (const [label, role] of [['rv1admin', 'Admin'], ['sk', 'Storekeeper']]) {
      const person = await signInEmployee(admin, label, [role]);
      await withExceptions(admin, person.id);
      const refused = async (actions) => {
        const before = stateOf(person.id);
        for (const [what, method, path, body] of actions) {
          log(`  ${role}: ${what}`);
          const problem = await expectError(method, path, hr, body, 403, MORE_PRIVILEGED);
          ok(problem.detail.includes('يملك صلاحيات لا تملكها'), `${what}: the reason is in Arabic`);
          eq(stateOf(person.id), before, `${role}, ${what}: nothing changed`);
        }
      };
      eq((await login(person.userName, person.password)).status, 200, 'signs in'); // a live session, which turning sign-in off would end
      await lockOut(person);
      await refused([statusAction(person.id, 'Suspended'), revokeAction(person.id), unlockAction(person.id), ...exceptionActions(person.id)]);
      eq((await request('GET', `/api/employees/${person.id}/permissions/map`, { token: hr })).status, 200, 'HR reads the permission map');
      eq((await request('GET', `/api/employees/${person.id}/permissions/HR.Employees.View/explain`, { token: hr })).status, 200, 'HR reads one permission');
      // Neither suspended nor without sign-in makes the person less privileged: HR cannot bring them back either.
      await api('PUT', `/api/employees/${person.id}/status`, admin, { newStatus: 'Suspended', terminationDate: null }, [204]);
      await api('POST', `/api/employees/${person.id}/access/revoke`, admin, undefined, [204]);
      await refused([statusAction(person.id, 'Active'), unlockAction(person.id), ...exceptionActions(person.id)]);
    }
  });

  await s.proof(7, 'HR manages an ordinary employee, and the Admin manages anyone (an Admin too), through the same actions', async () => {
    for (const [who, token, label, roles] of [['HR', hr, 'rv1plain', ['Employee']], ['Admin', admin, 'rv1admin', ['Admin']]]) {
      const person = await signInEmployee(admin, label, roles);
      await withExceptions(admin, person.id);
      await lockOut(person);
      const actions = [unlockAction(person.id), ...exceptionActions(person.id).slice(0, 4), exceptionActions(person.id)[4],
        statusAction(person.id, 'Suspended'), statusAction(person.id, 'Active'), revokeAction(person.id)];
      for (const [what, method, path, body] of actions) {
        log(`  ${who}: ${what}`);
        await api(method, path, token, body, [204]);
      }
      eq(sql1(`select "EmploymentStatus" || ' ' || "HasSystemAccess" || ' ' || ("LockoutEnd" is null) from hr."AspNetUsers" where "Id"='${person.id}'`), '1 false true', `${who}: the row`);
      eq(sql(`select "Permission" || ' ' || "IsGranted" from hr.user_permission_overrides where "UserId"='${person.id}' order by "Permission"`).replace(/\r?\n/g, ', '),
        'HR.Departments.Update false, HR.Employees.Create false, HR.Employees.Update true, HR.Employees.View true', `${who}: the exceptions`);
    }
  });

  await s.proof(8, 'A locked Admin whom HR cannot unlock opens by itself after half an hour', async () => {
    const person = await signInEmployee(admin, 'rv1admin', ['Admin']);
    await lockOut(person);
    await expectError('POST', `/api/employees/${person.id}/unlock`, hr, undefined, 403, MORE_PRIVILEGED);
    eq((await login(person.userName, person.password)).status, 401, 'locked: the right password is refused');
    sql(`update hr."AspNetUsers" set "LockoutEnd"="LockoutEnd" - interval '30 minutes' where "Id"='${person.id}'`); // half an hour later
    eq((await login(person.userName, person.password)).status, 200, 'half an hour later the right password works');
    await api('POST', `/api/employees/${person.id}/access/revoke`, admin, undefined, [204]); // leave no spare Admin behind
  });

  await s.proof(9, 'Before the privilege rule: one\'s own file keeps its own answers, and a person outside the scope is not found', async () => {
    const [ownStatus, ownRevoke, ownUnlock] = [statusAction(hrUser.id, 'Suspended'), revokeAction(hrUser.id), unlockAction(hrUser.id)];
    await expectError(...ownStatus.slice(1, 3), hr, ownStatus[3], 403, 'Employee.CannotChangeOwnStatus');
    await expectError(...ownRevoke.slice(1, 3), hr, undefined, 403, 'Employee.CannotRevokeOwnAccess');
    await api(...ownUnlock.slice(1, 3), hr, undefined, [204]);
    for (const [, method, path, body] of exceptionActions(hrUser.id)) await expectError(method, path, hr, body, 409, 'Permission.CannotModifyOwnOverrides');
    // A department manager given these actions directly: everyone outside the department is not found, the Admin included.
    const manager = await newUser(admin, 'manager', ['Manager']);
    await setManager(admin, await newDepartment(admin, 'نطاق'), manager.id);
    for (const permission of ['HR.Employees.ChangeStatus', 'HR.Employees.RevokeAccess', 'HR.Employees.Unlock', 'HR.Employees.AssignPermissions']) {
      await api('POST', `/api/employees/${manager.id}/permissions/grant`, admin, { permission, reason: REASON, expiresAt: null }, [204]);
    }
    const scoped = await userToken(admin, manager);
    const outside = roleUser('Admin').id;
    for (const [, method, path, body] of [statusAction(outside, 'Suspended'), revokeAction(outside), unlockAction(outside), ...exceptionActions(outside)]) {
      await expectError(method, path, scoped, body, 404, 'Employee.NotFound');
    }
  });

  await s.proof(10, 'HR cannot lift a denial of a permission it lacks (409): not by cancelling, not in a batch, not with an earlier end, not through what the denial blocks; the Admin can', async () => {
    const soon = new Date(Date.now() + 60_000).toISOString();
    const url = (id, rest) => `/api/employees/${id}/permissions/${rest}`;
    const refused = async (id, token, method, rest, body) => {
      const before = stateOf(id);
      const problem = await expectError(method, url(id, rest), token, body, 409, DENIAL);
      ok(problem.detail.includes('إلغاء منع صلاحية'), 'the reason is in Arabic');
      eq(stateOf(id), before, 'nothing changed');
    };
    // The Admin denied a loans officer everything the role gives, so nothing is left that HR lacks and HR may manage the person.
    const person = await signInEmployee(admin, 'rv1denied', ['LoansOfficer']);
    const role = sql(`select c."ClaimValue" from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id"=c."RoleId" where r."Name"='LoansOfficer' and c."ClaimType"='permissions' order by 1`).split(/\r?\n/);
    for (const permission of role) await api('POST', url(person.id, 'deny'), admin, { permission, reason: REASON, expiresAt: null }, [204]);
    const [denied] = role;
    await refused(person.id, hr, 'DELETE', denied);
    await refused(person.id, hr, 'POST', 'batch', { reason: REASON, items: [{ permission: 'HR.Employees.View', state: 'Granted', expiresAt: null }, { permission: denied, state: 'Reset', expiresAt: null }] });
    await refused(person.id, hr, 'POST', 'deny', { permission: denied, reason: REASON, expiresAt: soon });
    await refused(person.id, hr, 'POST', 'batch', { reason: REASON, items: [{ permission: denied, state: 'Denied', expiresAt: soon }] });
    // Denying still takes nothing the actor must hold, and a denial that ends no sooner lifts nothing.
    await api('POST', url(person.id, 'deny'), hr, { permission: denied, reason: `${REASON} again`, expiresAt: null }, [204]);
    // The Admin lifts it. A denial that has already ended gives nothing back, so HR may clear it.
    await api('DELETE', url(person.id, denied), admin, undefined, [204]);
    await api('POST', url(person.id, 'deny'), admin, { permission: denied, reason: REASON, expiresAt: null }, [204]);
    const plain = await signInEmployee(admin, 'rv1plain', ['Employee']);
    await api('POST', url(plain.id, 'deny'), admin, { permission: denied, reason: REASON, expiresAt: soon }, [204]);
    await refused(plain.id, hr, 'DELETE', denied);
    sql(`update hr.user_permission_overrides set "ExpiresAt"=now() - interval '1 minute' where "UserId"='${plain.id}' and "Permission"='${denied}'`); // two minutes later
    await api('DELETE', url(plain.id, denied), hr, undefined, [204]);
    // Denying «عرض الأدوار» also blocks «تعديل دور», which needs it. An actor who holds the first only cannot give back the second.
    const viewer = await newUser(admin, 'rv1viewer', ['HR']);
    await api('POST', url(viewer.id, 'grant'), admin, { permission: 'Identity.Roles.View', reason: REASON, expiresAt: null }, [204]);
    const viewerToken = await userToken(admin, viewer);
    await api('POST', url(plain.id, 'grant'), admin, { permission: 'Identity.Roles.Update', reason: REASON, expiresAt: null }, [204]);
    await api('POST', url(plain.id, 'deny'), admin, { permission: 'Identity.Roles.View', reason: REASON, expiresAt: null }, [204]);
    await refused(plain.id, viewerToken, 'DELETE', 'Identity.Roles.View');
    await refused(plain.id, viewerToken, 'POST', 'grant', { permission: 'Identity.Roles.View', reason: REASON, expiresAt: null });
    await refused(plain.id, viewerToken, 'POST', 'batch', { reason: REASON, items: [{ permission: 'Identity.Roles.View', state: 'Granted', expiresAt: null }] });
  });

  return s.results;
}
