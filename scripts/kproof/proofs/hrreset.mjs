// Resetting a person's password (association_docs#178, choice 6): typed by the user (POST .../password-reset) or chosen by the system
// (POST .../password-reset-with-generated-password, which answers { password } once). Proofs:
//   1  both resets, by the Admin and HR: the open session ends (its token and its refresh cookie answer 401), the old password stops
//      working, the new one signs in and must be changed at once
//   2  the chosen password: exactly { password }, as the grant answers; it keeps the saved rules; the next reset replaces it
//   3  both are refused for a more-privileged person (403) and for one who never had sign-in (409), and change nothing
//   4  a sign-in that was turned off: both are accepted, and it stays off
//   5  a department manager: 403; given the permission, their own people only (404 for the rest)
//   6  no password of either reset or either grant is in «سجل التغييرات» (GET /api/audit and the table), the outbox, the person's
//      row or the API's log
// Fresh KPROOF-RV people per run (rvlib.mjs). No password is printed: they are compared with ok(), never eq().
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, log, ok, request, sql, sql1, suite, tempPassword, userToken, waitFor } from './lib.mjs';
import { apiLogCount, expectError } from './finlib.mjs';
import { newDepartment, newEmployee, newUser, setManager } from './rvlib.mjs';

const MORE_PRIVILEGED = 'Employee.CannotManageMorePrivileged';
const NEVER = 'Employee.AccessNotGranted';
const NOBODY = '00000000-0000-7000-8000-000000000001';
const typedPath = (id) => `/api/employees/${id}/password-reset`;
const chosenPath = (id) => `/api/employees/${id}/password-reset-with-generated-password`;

/** Each returns the new password. */
const RESETS = {
  typed: async (token, id) => {
    const newPassword = tempPassword();
    await api('POST', typedPath(id), token, { newPassword }, [204]);
    return newPassword;
  },
  chosen: async (token, id) => (await api('POST', chosenPath(id), token, undefined, [200])).password,
};
const GRANTS = {
  typed: async (token, id) => {
    const initialPassword = tempPassword();
    await api('POST', `/api/employees/${id}/access/grant`, token, { initialPassword }, [204]);
    return initialPassword;
  },
  chosen: async (token, id) => (await api('POST', `/api/employees/${id}/access/grant-with-generated-password`, token, undefined, [200])).password,
};

// Sign-ins from addresses of their own, as in sec3: they never use up the suite's 10 a minute.
let ipSeq = 0;
const testIp = () => `198.51.100.${130 + (ipSeq++ % 100)}`;
async function post(path, { body, cookie } = {}) {
  const headers = { Accept: 'application/json', 'X-Forwarded-For': testIp() };
  if (body) headers['Content-Type'] = 'application/json; charset=utf-8';
  if (cookie) headers.Cookie = cookie;
  return fetch(API_URL + path, { method: 'POST', headers, body: body && JSON.stringify(body) });
}

/** { status, token, mustChange, cookie } of a sign-in. */
async function signIn(person, password) {
  const res = await post('/api/auth/login', { body: { userNameOrEmail: person.userName, password } });
  const data = await res.json().catch(() => null);
  const cookie = res.headers.getSetCookie().find((c) => c.startsWith('ams_rt='))?.split(';')[0];
  return { status: res.status, token: data?.accessToken, mustChange: data?.mustChangePassword, cookie };
}

/** What a refused reset may not change. */
const stateOf = (id) => sql(`select md5(coalesce("PasswordHash", '-')), coalesce("SecurityStamp", '-'), "MustChangePassword", "PasswordChangedAt", "HasSystemAccess",
  (select count(*) from hr.refresh_tokens t where t."EmployeeId" = u."Id" and t."RevokedAt" is null) from hr."AspNetUsers" u where "Id" = '${id}'`);

export default async function hrreset(f) {
  const s = suite('hrreset');
  const { admin, hr } = f.tokens;

  await s.proof(1, 'Both resets end the open session, and the new password must be changed at the first sign-in', async () => {
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      for (const [kind, reset] of Object.entries(RESETS)) {
        const label = `${who}, ${kind}`;
        const person = await newEmployee(admin, 'target');
        const first = await GRANTS.typed(admin, person.id);
        const own = tempPassword();
        await api('POST', '/api/auth/change-password', (await signIn(person, first)).token, { currentPassword: first, newPassword: own }, [204]);
        const open = await signIn(person, own);
        eq(`${open.status} ${open.mustChange}`, '200 false', `${label}: signed in before`);
        eq((await request('GET', '/api/me', { token: open.token })).status, 200, `${label}: the session works`);

        const password = await reset(token, person.id);
        eq((await request('GET', '/api/me', { token: open.token })).status, 401, `${label}: the open session`);
        ok(open.cookie, `${label}: the sign-in gave a refresh cookie`);
        eq((await post('/api/auth/refresh', { cookie: open.cookie })).status, 401, `${label}: its refresh cookie`);
        eq((await signIn(person, own)).status, 401, `${label}: the old password`);

        const next = await signIn(person, password);
        eq(`${next.status} ${next.mustChange}`, '200 true', `${label}: the new password signs in, to be changed`);
        const refused = await request('GET', '/api/me', { token: next.token });
        eq(`${refused.status} ${refused.data?.detail}`, '401 must_change_password', `${label}: nothing opens before the change`);
        const last = tempPassword();
        await api('POST', '/api/auth/change-password', next.token, { currentPassword: password, newPassword: last }, [204]);
        const after = await signIn(person, last);
        eq(`${after.status} ${after.mustChange}`, '200 false', `${label}: after the change`);
        eq((await request('GET', '/api/me', { token: after.token })).status, 200, `${label}: and everything opens`);
        eq((await signIn(person, password)).status, 401, `${label}: the temporary password is spent`);
      }
    }
  });

  await s.proof(2, 'The chosen password: the answer of the grant, inside the saved rules, replaced by the next one', async () => {
    const person = await newEmployee(admin, 'colleague');
    const granted = await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, admin, undefined, [200]);
    const answer = await api('POST', chosenPath(person.id), hr, undefined, [200]);
    eq(Object.keys(answer).join(), 'password', 'the fields');
    eq(Object.keys(answer).join(), Object.keys(granted).join(), 'the same as the grant');
    const rules = await api('GET', '/api/settings/password-policy', admin);
    const p = answer.password;
    ok(typeof p === 'string' && p.length >= Math.max(12, rules.minLength), 'its length');
    for (const [needed, pattern, what] of [
      [rules.requireUppercase, /[A-Z]/, 'an uppercase letter'], [rules.requireLowercase, /[a-z]/, 'a lowercase letter'],
      [rules.requireDigit, /\d/, 'a digit'], [rules.requireSymbol, /[^A-Za-z0-9]/, 'a symbol'],
    ]) ok(!needed || pattern.test(p), `the rules ask for ${what}`);
    ok(p !== granted.password, 'not the password of the grant');
    const again = await RESETS.chosen(hr, person.id);
    ok(again !== p, 'another one each time');
    eq((await signIn(person, p)).status, 401, 'the one before is replaced');
    eq((await signIn(person, again)).status, 200, 'the last one signs in');
  });

  await s.proof(3, 'Both are refused for a more-privileged person and for one who never had sign-in, and change nothing', async () => {
    const boss = await newUser(admin, 'owner', ['Admin']);
    const store = await newUser(admin, 'sk', ['Storekeeper']);
    const never = await newEmployee(admin, 'colleague');
    const refused = async (token, id, status, code, what) => {
      const before = stateOf(id);
      await expectError('POST', typedPath(id), token, { newPassword: tempPassword() }, status, code);
      const answer = await expectError('POST', chosenPath(id), token, undefined, status, code);
      ok(!('password' in answer), `${what}: no password in the refusal`);
      eq(stateOf(id), before, `${what}: nothing changed`);
    };
    await refused(hr, boss.id, 403, MORE_PRIVILEGED, 'HR on an Admin');
    await refused(hr, store.id, 403, MORE_PRIVILEGED, 'HR on a Storekeeper');
    eq((await request('GET', '/api/me', { token: boss.token })).status, 200, 'the Admin is still signed in');
    await refused(hr, never.id, 409, NEVER, 'HR on a person who never had sign-in');
    await refused(admin, never.id, 409, NEVER, 'the Admin on the same person');
    eq((await api('GET', `/api/employees/${never.id}`, hr)).canHoldRoles, false, 'they may still hold no role');
    await expectError('POST', chosenPath(NOBODY), admin, undefined, 404, 'Employee.NotFound');
  });

  await s.proof(4, 'A sign-in that was turned off: both are accepted, and it stays off', async () => {
    for (const [kind, reset] of Object.entries(RESETS)) {
      const person = await newEmployee(admin, 'stamp');
      await GRANTS.chosen(admin, person.id);
      await api('POST', `/api/employees/${person.id}/access/revoke`, admin, undefined, [200, 204]);
      const password = await reset(hr, person.id);
      eq((await api('GET', `/api/employees/${person.id}`, hr)).hasSystemAccess, false, `${kind}: still off`);
      eq((await signIn(person, password)).status, 401, `${kind}: the new password opens nothing`);
    }
  });

  await s.proof(5, 'A department manager: 403; with the permission, their own people only', async () => {
    const [mine, other] = [await newDepartment(admin, 'الفريق'), await newDepartment(admin, 'آخر')];
    const inside = await newEmployee(admin, 'colleague', { departmentId: mine });
    const outside = await newEmployee(admin, 'owner', { departmentId: other });
    for (const { id } of [inside, outside]) await GRANTS.chosen(admin, id);
    const boss = await newUser(admin, 'manager', ['Manager'], { departmentId: mine });
    await setManager(admin, mine, boss.id);
    const plain = await userToken(admin, boss); // becoming the manager ends the earlier sign-in
    await expectError('POST', chosenPath(inside.id), plain, undefined, 403);
    await api('POST', `/api/employees/${boss.id}/permissions/grant`, admin, { permission: 'HR.Employees.ResetPassword', reason: 'KPROOF #178', expiresAt: null }, [204]);
    const allowed = await userToken(admin, boss); // the permissions are read at sign-in
    await expectError('POST', chosenPath(outside.id), allowed, undefined, 404, 'Employee.NotFound');
    eq((await signIn(inside, await RESETS.chosen(allowed, inside.id))).status, 200, 'inside: the password signs in');
  });

  await s.proof(6, 'No password of a reset or a grant is in «سجل التغييرات», the outbox, the person\'s row or the API\'s log', async () => {
    const started = Date.now() - 60_000; // the API's clock may differ a little
    const secrets = []; // [what, password, person]
    const paths = [];
    for (const [kind, grant] of Object.entries(GRANTS)) {
      const { id } = await newEmployee(admin, 'colleague');
      secrets.push([`${kind} grant`, await grant(hr, id), id]);
      paths.push(`/api/employees/${id}/access/${kind === 'typed' ? 'grant' : 'grant-with-generated-password'}`);
      for (const [resetKind, reset] of Object.entries(RESETS)) {
        secrets.push([`${resetKind} reset after the ${kind} grant`, await reset(hr, id), id]);
        paths.push(resetKind === 'typed' ? typedPath(id) : chosenPath(id));
      }
    }

    // GET /api/audit, newest first, back to the start of this proof.
    const rows = [];
    for (let page = 0; ; page++) {
      const got = await api('GET', `/api/audit?from=${dayOffset(-1)}&page=${page}&pageSize=200`, admin);
      rows.push(...got);
      if (got.length < 200 || Date.parse(got.at(-1).atUtc) < started) break;
    }
    log(`hrreset 6: ${rows.length} rows of GET /api/audit read`);
    for (const path of paths) ok(rows.some((r) => r.requestPath === path), `«سجل التغييرات» has the change itself: ${path}`);
    const read = JSON.stringify(rows);
    for (const [what, password] of secrets) ok(!read.includes(password), `GET /api/audit shows the password of the ${what}`);

    // Every row there is, as text. The password goes as hex: it needs no quoting, and no statement shows it.
    const holding = (table, password, where = 'true') => {
      const hex = Buffer.from(password, 'utf8').toString('hex');
      return Number(sql1(`select count(*) from ${table} t where ${where} and position(convert_from(decode('${hex}', 'hex'), 'UTF8') in t::text) > 0`));
    };
    for (const [what, password, id] of secrets) {
      eq(holding('shared.audit_logs', password), 0, `audit rows with the password of the ${what}`);
      eq(holding('shared.outbox_messages', password), 0, `outbox rows with the password of the ${what}`);
      eq(holding('hr."AspNetUsers"', password, `"Id" = '${id}'`), 0, `the person's row, the ${what}`);
    }

    // The API's log is read once the commands themselves are in it.
    await waitFor(() => apiLogCount('ResetEmployeePasswordWithGeneratedPasswordCommand') > 0, 'the reset in the API\'s log', 15_000);
    for (const [what, password] of secrets) eq(apiLogCount(password), 0, `the API's log, the ${what}`);
  });

  return s.results;
}
