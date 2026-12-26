// Editing an employee (association_docs#175): the facts, the two numbers and the status, as the windows of the web use them.
// Proofs:
//   1  the e-mail of a person who can sign in is refused empty (null, "" and spaces) with its own reason and nothing is saved;
//      another address is accepted; without sign-in an empty one is accepted
//   2  the numbers: a used one is refused; the birth date follows a corrected national number, unless it was typed by hand;
//      a department manager, who may not change them, gets 403
//   3  the statuses: only those that can follow the present one are accepted; leaving «Active» turns the sign-in off and keeps
//      the roles; coming back does not turn it on
//   4  «Terminated» needs a date and is final
//   5  one's own status is refused; the last person who can give permissions keeps their status and their sign-in
// Fresh KPROOF-RV people per run (rvlib.mjs).
import { adminToken, api, eq, log, ok, suite } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, freshNationalId, newEmployee, newUser, sql, sql1 } from './rvlib.mjs';

const ASSIGN = 'Identity.Roles.AssignPermissions';
const get = (token, id) => api('GET', `/api/employees/${id}`, token);
const status = (id, newStatus, terminationDate = null) => [`/api/employees/${id}/status`, { newStatus, terminationDate }];

export default async function hredit(f) {
  const s = suite('hredit');
  const { admin, hr } = f.tokens;
  const save = async (id, over) => {
    const e = await get(admin, id);
    const body = { firstNameAr: e.firstNameAr, lastNameAr: e.lastNameAr, departmentId: e.departmentId, hireDate: e.hireDate, notes: e.notes, email: e.email, phoneNumber: e.phoneNumber, dateOfBirth: e.dateOfBirth, address: e.address };
    return attempt('PUT', `/api/employees/${id}`, hr, { ...body, ...over });
  };

  await s.proof(1, 'The e-mail of a person who can sign in is never emptied; for anyone else it is accepted', async () => {
    const user = await newUser(admin, 'colleague', ['Employee']);
    for (const email of [null, '', '  ']) {
      const did = await save(user.id, { email, address: 'KPROOF' });
      eq(did.status, 400, `«${email}»`);
      eq(did.code, 'Employee.EmailNeededForSignIn', 'the reason');
      ok(/[ء-ي]/.test(did.data.detail), did.data.detail);
    }
    eq((await get(admin, user.id)).email, user.email, 'the e-mail stays');
    eq((await get(admin, user.id)).address, null, 'and nothing else was saved');
    eq((await save(user.id, { email: `new.${user.email}` })).status, 204, 'another address');
    const never = await newEmployee(admin, 'colleague');
    eq((await save(never.id, { email: null })).status, 204, 'a person without sign-in');
    eq((await get(admin, never.id)).email, null, 'is left without one');
  });

  await s.proof(2, 'The numbers: a used one is refused; the birth date follows; only for those who may change them', async () => {
    const [a, b] = [await newEmployee(admin, 'colleague'), await newEmployee(admin, 'owner')];
    const [ea, eb] = [await get(hr, a.id), await get(hr, b.id)];
    const path = `/api/employees/${a.id}/identity`;
    await expectError('PUT', path, hr, { employeeNumber: eb.employeeNumber, nationalId: ea.nationalId }, 409, 'Employee.EmployeeNumberTaken');
    await expectError('PUT', path, hr, { employeeNumber: ea.employeeNumber, nationalId: eb.nationalId }, 409, 'Employee.NationalIdTaken');
    await expectError('PUT', path, hr, { employeeNumber: ea.employeeNumber, nationalId: '29013320101231' }, 400, 'Employee.NationalIdInvalidFormat');
    const corrected = freshNationalId().replace(/^2900101/, '2850715');
    await api('PUT', path, hr, { employeeNumber: ea.employeeNumber, nationalId: corrected }, [204]);
    eq((await get(hr, a.id)).dateOfBirth, '1985-07-15', 'the birth date follows');
    eq((await save(a.id, { dateOfBirth: '1984-02-03' })).status, 204, 'a birth date typed by hand');
    await api('PUT', path, hr, { employeeNumber: ea.employeeNumber, nationalId: corrected.replace(/^2850715/, '2850716') }, [204]);
    eq((await get(hr, a.id)).dateOfBirth, '1984-02-03', 'stays');
    const manager = await newUser(admin, 'manager', ['Manager']);
    eq((await attempt('PUT', path, manager.token, { employeeNumber: ea.employeeNumber, nationalId: corrected })).status, 403, 'a department manager');
  });

  await s.proof(3, 'The statuses that can follow, and what leaving «Active» and coming back do', async () => {
    const user = await newUser(admin, 'colleague', ['Employee']);
    const roles = async () => (await api('GET', `/api/employees/${user.id}/roles`, hr)).map((r) => r.name);
    await api('PUT', status(user.id, 'Suspended')[0], hr, status(user.id, 'Suspended')[1], [204]);
    let e = await get(hr, user.id);
    eq(`${e.employmentStatus} ${e.hasSystemAccess}`, 'Suspended false', 'suspended, the sign-in is off');
    eq((await roles()).join(), 'Employee', 'the roles stay');
    eq((await attempt('GET', '/api/employees/me', user.token)).status, 401, 'the open session is closed');
    await expectError('PUT', status(user.id, 'Inactive')[0], hr, status(user.id, 'Inactive')[1], 409, 'Employee.IllegalStatusTransition');
    await api('PUT', status(user.id, 'Active')[0], hr, status(user.id, 'Active')[1], [204]);
    e = await get(hr, user.id);
    eq(`${e.employmentStatus} ${e.hasSystemAccess}`, 'Active false', 'back, and the sign-in did not return');
    await api('PUT', status(user.id, 'Inactive')[0], hr, status(user.id, 'Inactive')[1], [204]);
    await expectError('PUT', status(user.id, 'Suspended')[0], hr, status(user.id, 'Suspended')[1], 409, 'Employee.IllegalStatusTransition');
  });

  await s.proof(4, '«Terminated» needs a date and is final', async () => {
    const one = await newEmployee(admin, 'colleague');
    await expectError('PUT', status(one.id, 'Terminated')[0], hr, status(one.id, 'Terminated')[1], 400, 'Employee.TerminationDateRequired');
    const [path, body] = status(one.id, 'Terminated', '2026-12-20');
    await api('PUT', path, hr, body, [204]);
    const e = await get(hr, one.id);
    eq(`${e.employmentStatus} ${e.terminationDate}`, 'Terminated 2026-12-20', 'ended');
    for (const to of ['Active', 'Inactive', 'Suspended']) await expectError('PUT', path, hr, status(one.id, to)[1], 409, 'Employee.AlreadyTerminated');
  });

  await s.proof(5, 'One\'s own status is refused; the last person who can give permissions is protected', async () => {
    const boss = await newUser(admin, 'owner', ['Admin']);
    await expectError('PUT', status(boss.id, 'Inactive')[0], boss.token, status(boss.id, 'Inactive')[1], 403, 'Employee.CannotChangeOwnStatus');
    // Everybody else who holds it is denied it for a moment (as rv1 4 does), then HR, who may change a status, tries
    // `boss`.
    const others = sql(`select distinct u."Id" from hr."AspNetUsers" u
      left join hr."AspNetUserRoles" ur on ur."UserId"=u."Id" left join hr."AspNetRoleClaims" rc on rc."RoleId"=ur."RoleId" and rc."ClaimType"='permissions' and rc."ClaimValue"='${ASSIGN}'
      left join hr.user_permission_overrides o on o."UserId"=u."Id" and o."Permission"='${ASSIGN}' and o."IsGranted" and o."ExpiresAt" is null
      where u."HasSystemAccess" and u."EmploymentStatus"=1 and (rc."Id" is not null or o."Id" is not null) and u."Id" <> '${boss.id}'`).split('\n').filter(Boolean);
    const clash = others.filter((id) => sql1(`select 1 from hr.user_permission_overrides where "UserId"='${id}' and "Permission"='${ASSIGN}'`));
    if (clash.length) throw new Error(`setup: ${clash.length} holder(s) already carry an override on ${ASSIGN} - refusing to touch them`);
    log(`  other enabled holders: ${others.length}`);
    const denied = [];
    try {
      for (const id of others) {
        await api('POST', `/api/employees/${id}/permissions/deny`, boss.token, { permission: ASSIGN, reason: 'KPROOF #175', expiresAt: null }, [204]);
        denied.push(id);
      }
      const did = await attempt('PUT', status(boss.id, 'Inactive')[0], hr, status(boss.id, 'Inactive')[1]);
      // The guard on a more-privileged person (association_docs#172) answers first once it is merged: refused either way.
      ok(did.status === 403 && ['Employee.LastAssignPermissionsHolder', 'Employee.CannotManageMorePrivileged'].includes(did.code), `${did.status} ${did.code}`);
      const e = await get(boss.token, boss.id);
      eq(`${e.employmentStatus} ${e.hasSystemAccess}`, 'Active true', 'nothing changed');
    } finally {
      for (const id of denied) await api('DELETE', `/api/employees/${id}/permissions/${ASSIGN}`, boss.token, undefined, [204]);
      f.tokens.admin = await adminToken(); // the denial ended the admin's session
    }
  });

  return s.results;
}
