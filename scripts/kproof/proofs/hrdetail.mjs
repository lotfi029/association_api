// The employee's window (association_docs#174): GET /api/employees/{id} says `mayManage`. It must equal what the API does when
// the reader really acts on the person's sign-in and roles, so no button is shown that would be refused. Proofs:
//   1  for the Admin and HR, over people below, beside and above them: mayManage = the password reset is accepted (204 / 403)
//   2  the same for the roles: giving «Employee» is accepted or refused as mayManage says
//   3  it follows the person's effective permissions: a grant they alone hold turns it off for HR, its removal turns it on
//   4  it does not depend on the sign-in: the same answer for a person who never had access
//   5  oneself: true, and the API still refuses one's own roles; out of a department manager's scope: 404
// Fresh KPROOF-RV people per run (rvlib.mjs).
import { api, eq, log, ok, suite, tempPassword, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, giveRole, newDepartment, newEmployee, newUser, roleId, setManager } from './rvlib.mjs';

const mayManage = async (token, id) => (await api('GET', `/api/employees/${id}`, token)).mayManage;
const REFUSED = 'Employee.CannotManageMorePrivileged';

export default async function hrdetail(f) {
  const s = suite('hrdetail');
  const { admin, hr } = f.tokens;
  const plain = await newUser(admin, 'colleague', ['Employee']);
  const peer = await newUser(admin, 'owner', ['HR']);
  const store = await newUser(admin, 'sk', ['Storekeeper']);
  const boss = await newUser(admin, 'target', ['Admin']);
  const people = { plain, 'another HR': peer, Storekeeper: store, 'another Admin': boss };

  await s.proof(1, 'mayManage = whether the password reset is accepted, for the Admin and HR', async () => {
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      for (const [name, person] of Object.entries(people)) {
        const says = await mayManage(token, person.id);
        const did = await attempt('POST', `/api/employees/${person.id}/password-reset`, token, { newPassword: tempPassword() });
        log(`hrdetail 1: ${who} on ${name}: ${says}`);
        ok(says ? did.status === 204 : did.status === 403 && did.code === REFUSED, `${who} on ${name}: says ${says}, the API ${did.status} ${did.code ?? ''}`);
        eq(says, who === 'Admin' || name === 'plain' || name === 'another HR', `${who} on ${name}`);
      }
    }
  });

  await s.proof(2, 'mayManage = whether giving a role is accepted, for HR', async () => {
    const employee = await roleId(admin, 'Employee');
    for (const [name, person] of Object.entries({ 'another HR': peer, Storekeeper: store, 'another Admin': boss })) {
      const did = await attempt('POST', `/api/employees/${person.id}/roles/${employee}`, hr);
      eq(did.status === 204, await mayManage(hr, person.id), `HR gives «Employee» to ${name}: ${did.status}`);
    }
  });

  await s.proof(3, 'It follows what the person can really do: an exception turns it off, its end turns it on', async () => {
    const [path, permission] = [`/api/employees/${plain.id}/permissions`, 'Finance.Transactions.View'];
    eq(await mayManage(hr, plain.id), true, 'before');
    await api('POST', `${path}/grant`, admin, { permission, reason: 'KPROOF', expiresAt: null }, [200, 204]);
    eq(await mayManage(hr, plain.id), false, 'with a permission HR lacks');
    await expectError('POST', `/api/employees/${plain.id}/password-reset`, hr, { newPassword: tempPassword() }, 403, REFUSED);
    await api('DELETE', `${path}/${permission}`, admin, undefined, [200, 204]);
    eq(await mayManage(hr, plain.id), true, 'after');
  });

  await s.proof(4, 'The same answer for a person who cannot sign in', async () => {
    const fresh = await newEmployee(admin, 'colleague');
    eq(await mayManage(hr, fresh.id), true, 'never had access');
    await api('POST', `/api/employees/${store.id}/access/revoke`, admin, undefined, [200, 204]);
    eq(await mayManage(hr, store.id), false, 'a Storekeeper whose sign-in was turned off');
    await expectError('POST', `/api/employees/${store.id}/access/grant`, hr, { initialPassword: tempPassword() }, 403, REFUSED);
  });

  await s.proof(5, 'Oneself is true and the roles stay closed; outside a manager\'s departments is 404', async () => {
    const me = await newUser(admin, 'owner', ['HR']);
    eq(await mayManage(me.token, me.id), true, 'oneself');
    ok((await attempt('POST', `/api/employees/${me.id}/roles/${await roleId(admin, 'Manager')}`, me.token)).status >= 400, 'one\'s own roles are refused');
    const [mine, other] = [await newDepartment(admin, 'الفريق'), await newDepartment(admin, 'آخر')];
    const inside = await newEmployee(admin, 'colleague', { departmentId: mine });
    const outside = await newEmployee(admin, 'owner', { departmentId: other });
    const manager = await newUser(admin, 'manager', ['Manager'], { departmentId: mine });
    await setManager(admin, mine, manager.id);
    const scoped = await userToken(admin, manager);
    eq((await api('GET', `/api/employees/${inside.id}`, scoped)).id, inside.id, 'their own department');
    await expectError('GET', `/api/employees/${outside.id}`, scoped, undefined, 404, 'Employee.NotFound');
  });

  return s.results;
}
