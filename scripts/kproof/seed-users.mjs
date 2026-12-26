// Linux cloud container only. Not for local Windows.
//
// CLOUD-0A: creates, if missing, one KPROOF employee + login per role (users.json) and gives each
// its role. Password for every kproof.<role> login: AMS_TEST_PASSWORD. All tokens live in this
// one process. Prints usernames only. Idempotent: an employee is keyed by national id AND
// username (login by username must succeed), a role is assigned only if not already held.

import {
  call, ensureUserLogin, fail, findEmployee, log, loginAdmin, readKproof, run,
} from '../lib/ams-client.mjs';

run(async () => {
  const cfg = readKproof('users.json');
  const admin = await loginAdmin();

  const departments = await call('GET', '/api/departments', { token: admin });
  const department = departments.find((d) => d.code === cfg.departmentCode && d.isActive);
  if (!department) fail(`department ${cfg.departmentCode} not found`);

  const roles = await call('GET', '/api/roles', { token: admin });

  for (const user of cfg.users) {
    // RR: the older proofs use kproof.inventorymanager for the beneficiary and sponsorship work too, as its holders got on release.
    const wanted = [user.role, ...(user.alsoRoles ?? [])].map((name) => roles.find((r) => r.name === name) ?? fail(`role ${name} not found`));

    let employee = await findEmployee(admin, user);
    if (employee) {
      log(`exists  employee ${user.userName} (${employee.employeeNumber})`);
    } else {
      const created = await call('POST', '/api/employees', {
        token: admin,
        body: {
          firstNameAr: user.firstNameAr,
          lastNameAr: user.lastNameAr,
          nationalId: user.nationalId,
          departmentId: department.id,
          hireDate: cfg.hireDate,
          notes: 'CLOUD-0A test login',
          email: user.email,
        },
      });
      employee = await call('GET', `/api/employees/${created.id}`, { token: admin });
      log(`created employee ${user.userName} (${employee.employeeNumber})`);
    }

    await ensureUserLogin(admin, employee.id, user.userName, { grant: !employee.hasSystemAccess });

    const held = await call('GET', `/api/employees/${employee.id}/roles`, { token: admin });
    for (const role of wanted) {
      if (held.some((r) => r.id === role.id)) {
        log(`exists  role ${role.name} on ${user.userName}`);
      } else {
        await call('POST', `/api/employees/${employee.id}/roles/${role.id}`, { token: admin });
        log(`granted role ${role.name} to ${user.userName}`);
      }
    }
  }

  log(`users ready: ${cfg.users.map((u) => u.userName).join(', ')}`);
});
