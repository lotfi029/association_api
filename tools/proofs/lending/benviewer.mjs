// Linux cloud container only. LR Z (owner review R10): the Beneficiaries-only dev user `kproof.benviewer` - an employee login
// with no role and one permission override, `Inventory.Beneficiaries.View`. Idempotent (keyed by national id and user name,
// like scripts/kproof/seed-users.mjs); the password is AMS_TEST_PASSWORD, held in this process only.
//   node tools/proofs/lending/benviewer.mjs

import { call, ensureUserLogin, fail, findEmployee, log, loginAdmin, run } from '../../../scripts/lib/ams-client.mjs';

const USER = {
  userName: 'kproof.benviewer',
  email: 'kproof.benviewer@local',
  nationalId: '29001010199131',
  firstNameAr: 'KPROOF',
  lastNameAr: 'مطّلع المستفيدين',
};
const PERMISSION = 'Inventory.Beneficiaries.View';

run(async () => {
  const admin = await loginAdmin();
  let employee = await findEmployee(admin, USER);
  if (!employee) {
    const department = (await call('GET', '/api/departments', { token: admin })).find((d) => d.code === 'ADM' && d.isActive);
    const jobTitle = (await call('GET', '/api/job-titles', { token: admin })).find((j) => j.isActive);
    const contractType = (await call('GET', '/api/contract-types', { token: admin })).find((c) => c.isActive);
    if (!department || !jobTitle || !contractType) fail('department ADM / a job title / a contract type missing');
    const created = await call('POST', '/api/employees', {
      token: admin,
      body: {
        firstNameAr: USER.firstNameAr, lastNameAr: USER.lastNameAr, nationalId: USER.nationalId, jobTitleId: jobTitle.id,
        departmentId: department.id, contractTypeId: contractType.id, hireDate: '2026-01-01', notes: 'LR Z: Beneficiaries.View only', email: USER.email,
      },
    });
    employee = await call('GET', `/api/employees/${created.id}`, { token: admin });
    log(`created employee ${USER.userName} (${employee.employeeNumber})`);
  } else {
    log(`exists  employee ${USER.userName} (${employee.employeeNumber})`);
  }
  await ensureUserLogin(admin, employee.id, USER.userName, { grant: !employee.hasSystemAccess });
  const roles = await call('GET', `/api/employees/${employee.id}/roles`, { token: admin });
  if (roles.length) fail(`${USER.userName} holds roles (${roles.map((r) => r.name).join(', ')}) - expected none`);
  const map = await call('GET', `/api/employees/${employee.id}/permissions/map`, { token: admin });
  const granted = map.permissions.some((p) => p.permission === PERMISSION && p.isGranted);
  if (!granted) {
    await call('POST', `/api/employees/${employee.id}/permissions/grant`, { token: admin, body: { permission: PERMISSION, reason: 'LR Z: Beneficiaries-only viewer (R10)', expiresAt: null } });
    log(`granted ${PERMISSION}`);
  } else {
    log(`exists  ${PERMISSION}`);
  }
  log(`ready: ${USER.userName}`);
});
