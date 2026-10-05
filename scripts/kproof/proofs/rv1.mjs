// RV1 (API review): HR privilege and scope - HR-H1, H2, H3, M1, M2, M3, M4. One case per finding; each shows the exploit
// failing with its status and code, and the legitimate path still working. Fresh KPROOF-RV employees per run (rvlib.mjs).

import { adminToken, api, dayOffset, eq, log, ok, request, roleUser, sql, sql1, suite, tempPassword, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, giveRole, newDepartment, newUser, roleId, setManager } from './rvlib.mjs';

const ASSIGN = 'Identity.Roles.AssignPermissions';

/** The org's real Admin (AMS_ADMIN_USER locally; admin@local in the cloud). */
const realAdminId = () => {
  const name = process.env.AMS_ADMIN_USER ?? 'admin@local';
  return sql1(`select "Id" from hr."AspNetUsers" where lower("UserName") = lower('${name}') or lower("Email") = lower('${name}') limit 1`);
};

/** An unpaid leave (no entitlement cap) created by HR for `employeeId`; approved when `approve` is set. */
async function leaveFor(hr, employeeId, offset, approve = false) {
  const date = dayOffset(offset);
  const id = (await api('POST', '/api/leaves/requests/for-employee', hr, {
    employeeId, kind: 'UnpaidVacation', startDate: date, endDate: date, startTime: null, endTime: null, reason: 'KPROOF RV1',
  }, [201])).id;
  if (approve) await api('POST', `/api/leaves/requests/${id}/approve`, hr, undefined, [204]);
  return id;
}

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

  await s.proof(3, 'HR-H3 an Employee cancelling a colleague\'s approved leave gets 404; the department manager can cancel in scope', async () => {
    const dept = await newDepartment(admin, 'H3');
    const owner = await newUser(admin, 'owner', ['Employee'], { departmentId: dept });
    const colleague = await newUser(admin, 'colleague', ['Employee'], { departmentId: dept });
    const manager = await newUser(admin, 'manager', ['Manager', 'Employee']);
    await setManager(admin, dept, manager.id);
    const managerToken = await userToken(admin, manager); // the manager assignment bumped the stamp
    const leave1 = await leaveFor(hr, owner.id, 40, true);
    const leave2 = await leaveFor(hr, owner.id, 41, true);
    await expectError('POST', `/api/leaves/requests/${leave1}/cancel`, colleague.token, { reason: 'RV1 exploit' }, 404, 'Leave.NotFound');
    eq(sql1(`select "Status" from hr.leave_requests where "Id"='${leave1}'`), 2, 'still Approved');
    // A manager of ANOTHER department (Manager + Employee = {Manager, Employee}, was org-wide before N7) gets 404 too.
    const otherManager = await newUser(admin, 'othermgr', ['Manager', 'Employee'], { departmentId: await newDepartment(admin, 'H3b') });
    await setManager(admin, sql1(`select "DepartmentId" from hr."AspNetUsers" where "Id"='${otherManager.id}'`), otherManager.id);
    await expectError('POST', `/api/leaves/requests/${leave1}/cancel`, await userToken(admin, otherManager), { reason: 'RV1 exploit' }, 404, 'Leave.NotFound');
    // Legitimate: the owner's manager; HR (org-wide) too.
    await api('POST', `/api/leaves/requests/${leave1}/cancel`, managerToken, { reason: 'RV1 manager' }, [204]);
    await api('POST', `/api/leaves/requests/${leave2}/cancel`, hr, { reason: 'RV1 HR' }, [204]);
    eq(sql(`select "Status" from hr.leave_requests where "Id" in ('${leave1}','${leave2}') order by "Status"`), '4\n4', 'both Cancelled');
  });

  await s.proof(4, 'HR-M2 an implied deny on the last AssignPermissions holder gets 409; a deny that leaves a holder still works', async () => {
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
    const denied = [];
    try {
      for (const id of others) {
        await api('POST', `/api/employees/${id}/permissions/deny`, admin, { permission: ASSIGN, reason: 'KPROOF RV1 M2 setup', expiresAt: null }, [204]);
        denied.push(id);
      }
      // HR holds HR.Employees.AssignPermissions (route) but not Identity.Roles.AssignPermissions: denying Identity.Roles.View
      // on the last holder used to pass the exact-string G1 and strip AssignPermissions through deny expansion.
      await expectError('POST', `/api/employees/${realAdmin}/permissions/deny`, hr, { permission: 'Identity.Roles.View', reason: 'RV1 exploit', expiresAt: null }, 409, 'Permission.LastAssignPermissionsHolder');
      eq(sql1(`select count(*) from hr.user_permission_overrides where "UserId"='${realAdmin}' and "Permission"='Identity.Roles.View'`), 0, 'no deny row on the real admin');
      // Batch path, same rule.
      await expectError('POST', `/api/employees/${realAdmin}/permissions/batch`, hr, { reason: 'RV1 exploit', items: [{ permission: 'Identity.Roles.View', state: 'Denied', expiresAt: null }] }, 409, 'Permission.LastAssignPermissionsHolder');
    } finally {
      // Safety net: if a deny ever slipped through on the real admin, remove it first.
      if (sql1(`select 1 from hr.user_permission_overrides where "UserId"='${realAdmin}' and "Permission"='Identity.Roles.View'`)) {
        await api('DELETE', `/api/employees/${realAdmin}/permissions/Identity.Roles.View`, admin, undefined, [204]);
      }
      for (const id of denied) await api('DELETE', `/api/employees/${id}/permissions/${ASSIGN}`, admin, undefined, [204]);
    }
    // Legitimate: with the other holders back, an implied deny on one of them passes (a holder remains), then is reset.
    const victim = await newUser(admin, 'm2victim', ['Employee']);
    await api('POST', `/api/employees/${victim.id}/permissions/deny`, hr, { permission: 'HR.Leaves.Request', reason: 'RV1 legit', expiresAt: null }, [204]);
    await api('DELETE', `/api/employees/${victim.id}/permissions/HR.Leaves.Request`, hr, undefined, [204]);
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
    await api('POST', `/api/employees/${u.id}/permissions/deny`, admin, { permission: 'HR.Leaves.Approve', reason: 'RV1 M3', expiresAt: null }, [204]);
    eq((await request('GET', '/api/employees/me', { token: t2 })).status, 401, 'token after a deny');
  });

  await s.proof(6, 'HR-M4 kind "99" gets 400 (request and create-for-employee); the DB CHECK backs it', async () => {
    const date = dayOffset(60);
    await expectError('POST', '/api/leaves/requests/for-employee', hr, { employeeId: target.id, kind: '99', startDate: date, endDate: date, startTime: null, endTime: null, reason: 'RV1' }, 400);
    const self = await newUser(admin, 'kind', ['Employee']);
    await expectError('POST', '/api/leaves/requests', self.token, { employeeId: self.id, kind: '99', startDate: date, endDate: date, startTime: null, endTime: null, reason: 'RV1' }, 400);
    const check = sql1(`select count(*) from pg_constraint where conname in ('ck_leave_requests_kind','ck_leave_requests_status')`);
    eq(check, 2, 'CHECK constraints present');
    await api('POST', '/api/leaves/requests', self.token, { employeeId: self.id, kind: 'UnpaidVacation', startDate: date, endDate: date, startTime: null, endTime: null, reason: 'RV1' }, [201]);
  });

  await s.proof(7, 'HR-M1 a parallel approve and reject: exactly one wins, one event', async () => {
    const owner = await newUser(admin, 'race', ['Employee']);
    const leave = await leaveFor(hr, owner.id, 70);
    const second = admin; // a second approver session: the real Admin (holds Approve/Reject)
    const [a, b] = await Promise.all([
      attempt('POST', `/api/leaves/requests/${leave}/approve`, hr),
      attempt('POST', `/api/leaves/requests/${leave}/reject`, second, { reason: 'RV1 race' }),
    ]);
    const wins = [a, b].filter((r) => r.status === 204).length;
    eq(wins, 1, 'exactly one decision committed');
    const loser = [a, b].find((r) => r.status !== 204);
    ok(loser.status === 409, `loser status ${loser.status}`);
    const status = sql1(`select "Status" from hr.leave_requests where "Id"='${leave}'`);
    ok(status === '2' || status === '3', `final status ${status}`);
    const events = sql1(`select count(*) from shared.outbox_messages where content::text like '%${leave}%' and (type like '%LeaveApproved%' or type like '%LeaveRejected%')`);
    eq(events, 1, 'one decision event on the outbox');
  });

  return s.results;
}
