// SEC-3 (security review): the refresh token lives only in an HttpOnly cookie, a session lasts one work day with a
// 30-minute idle limit, a browser request from another site is refused, failed logins are throttled per address, and
// API answers are never cached. KPROOF data only; the throttle proofs use their own X-Forwarded-For address (a request
// from loopback is a trusted proxy), so the rest of the suite's logins are never blocked.

import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { API_URL } from '../../lib/ams-client.mjs';
import { DB, eq, fail, kproofPassword, MODE, ok, roleUser, sleep, sql, sql1, suite, tempPassword, userToken, waitFor, PG_CONTAINER } from './lib.mjs';

const COOKIE = 'ams_rt';

/** A raw fetch (no 429 wait) that keeps the response headers. */
async function raw(method, path, { body, cookie, origin, ip, token } = {}) {
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json; charset=utf-8';
  if (cookie) headers.Cookie = `${COOKIE}=${cookie}`;
  if (origin) headers.Origin = origin;
  if (ip) headers['X-Forwarded-For'] = ip;
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(API_URL + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: res.status, data, setCookie: res.headers.getSetCookie?.() ?? [], headers: res.headers };
}

/** The ams_rt Set-Cookie line, or null. */
const cookieLine = (r) => r.setCookie.find((c) => c.startsWith(`${COOKIE}=`)) ?? null;
const cookieValue = (r) => {
  const line = cookieLine(r);
  return line ? decodeURIComponent(line.slice(COOKIE.length + 1).split(';')[0]) : null;
};

let ipSeq = 0;
const testIp = () => `203.0.113.${(Date.now() % 200) + (ipSeq++ % 50) + 1}`;

/** POST /refresh and /logout; `ip` keeps a proof out of the shared 60-a-minute refresh limit. */
const refresh = (cookie, ip) => raw('POST', '/api/auth/refresh', { cookie, ip });
const logout = (cookie, ip) => raw('POST', '/api/auth/logout', { cookie, ip });

/** The SQL condition of a cookie's own row (RefreshTokenIssuer.Hash): the hash is stored, never the token. */
const rowOf = (cookie) => `"TokenHash"='${createHash('sha256').update(cookie, 'utf8').digest('hex')}'`;
const updateRow = (cookie, set) => eq(sql(`update hr.refresh_tokens set ${set} where ${rowOf(cookie)}`), 'UPDATE 1', 'one token row changed');
/** Moves the token's revocation past the 30-second retry window (relative, so the API and database clocks may differ). */
const pastWindow = (cookie) => updateRow(cookie, `"RevokedAt" = "RevokedAt" - interval '31 seconds'`);

/** A psql session of its own (sql() blocks Node) that holds a row lock on the cookie's row until release(). */
async function holdRow(cookie) {
  const args = ['-U', 'postgres', '-d', DB, '-At', '-v', 'ON_ERROR_STOP=1'];
  const stdio = ['pipe', 'pipe', 'ignore'];
  const psql = MODE === 'LOCAL'
    ? spawn('docker', ['exec', '-i', PG_CONTAINER, 'psql', ...args], { stdio })
    : spawn('psql', ['-h', 'localhost', '-p', '5544', ...args], { stdio, env: process.env });
  let out = '';
  let ended = false;
  const exited = new Promise((resolve) => { psql.on('exit', resolve); psql.on('error', resolve); }).then(() => { ended = true; });
  psql.stdin.on('error', () => {}); // psql already gone: `ended` says so
  psql.stdout.on('data', (d) => { out += d; });
  const release = async () => {
    psql.stdin.end('commit;\n');
    await Promise.race([exited, sleep(5000)]);
    if (!ended) psql.kill();
  };
  try {
    // The timeout: the server ends the session by itself if this process dies.
    psql.stdin.write(`set idle_in_transaction_session_timeout = '60s';\nbegin;\nselect 'row held' from hr.refresh_tokens where ${rowOf(cookie)} for update;\n`);
    await waitFor(() => ended || out.includes('row held'), 'the psql session to hold the row', 15000);
    ok(!ended, 'the psql session ended before it held the row');
  } catch (e) {
    await release();
    throw e;
  }
  return { release };
}

/** Sends the requests in order while the cookie's row is held, each only after the ones before it wait on a lock; then
 *  releases the row and returns the answers. */
async function whileRowHeld(cookie, sends) {
  const held = await holdRow(cookie);
  const sent = [];
  try {
    for (const send of sends) {
      const answer = send();
      answer.catch(() => {}); // awaited below; a failed wait must not leave an unhandled rejection
      sent.push(answer);
      await waitFor(() => Number(sql1(`select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'`)) >= sent.length,
        `request ${sent.length} to wait on a lock`, 20000);
    }
  } finally {
    await held.release();
  }
  return Promise.all(sent);
}

export default async function sec3(f) {
  const s = suite('sec3');
  const user = roleUser('Storekeeper');
  await userToken(f.tokens.admin, user); // makes sure the kproof password is set
  const password = kproofPassword();
  const signIn = (extra = {}) => raw('POST', '/api/auth/login', { body: { userNameOrEmail: user.userName, password }, ip: testIp(), ...extra });
  const activeTokens = () => sql1(`select count(*) from hr.refresh_tokens where "EmployeeId"='${user.id}' and "RevokedAt" is null`);
  /** Signs in and returns the cookie. */
  const session = async () => {
    const r = await signIn();
    eq(r.status, 200, 'login status');
    return cookieValue(r);
  };
  /** Refreshes with 200 and returns the new cookie. */
  const rotate = async (cookie, ip, what) => {
    const r = await refresh(cookie, ip);
    eq(r.status, 200, what);
    return cookieValue(r);
  };

  await s.proof(1, 'login: the refresh token is only in an HttpOnly, SameSite=Strict cookie on /api/auth; the body has none', async () => {
    const r = await signIn();
    eq(r.status, 200, 'login status');
    ok(r.data.accessToken, 'access token in the body');
    ok(r.data.sessionExpiresAt, 'sessionExpiresAt in the body');
    ok(!('refreshToken' in r.data), 'no refreshToken in the body');
    ok(!('refreshTokenExpiresAt' in r.data), 'no refreshTokenExpiresAt in the body');
    const line = cookieLine(r);
    ok(line, 'ams_rt cookie set');
    const lower = line.toLowerCase();
    ok(lower.includes('httponly'), `HttpOnly: ${line.split(';').slice(1).join(';')}`);
    ok(lower.includes('samesite=strict'), 'SameSite=Strict');
    ok(lower.includes('path=/api/auth'), 'Path=/api/auth');
    ok(lower.includes('expires='), 'Expires set');
    const ends = new Date(r.data.sessionExpiresAt).getTime() - Date.now();
    ok(ends > 9.9 * 3600e3 && ends <= 10 * 3600e3 + 5000, `session ends in ~10 h (${Math.round(ends / 60000)} min)`);
    const api = await raw('GET', '/api/employees/me', { token: r.data.accessToken });
    eq(api.status, 200, 'the access token works');
  });

  await s.proof(2, 'refresh reads the cookie, rotates it inside the same session; reusing the old cookie after the retry window ends every session', async () => {
    const other = await session();
    const first = await signIn();
    const c1 = cookieValue(first);
    const r = await raw('POST', '/api/auth/refresh', { cookie: c1 });
    eq(r.status, 200, 'refresh status');
    ok(r.data.accessToken && !('refreshToken' in r.data), 'new access token, no refresh token in the body');
    const c2 = cookieValue(r);
    ok(c2 && c2 !== c1, 'a new cookie');
    eq(r.data.sessionExpiresAt, first.data.sessionExpiresAt, 'same session end');
    pastWindow(c1);
    const reuse = await raw('POST', '/api/auth/refresh', { cookie: c1 });
    eq(reuse.status, 401, 'reuse of the rotated cookie');
    ok(cookieLine(reuse)?.toLowerCase().includes('expires=thu, 01 jan 1970'), 'a failed refresh deletes the cookie');
    eq(activeTokens(), '0', 'active tokens of the employee after the reuse');
    eq((await raw('POST', '/api/auth/refresh', { cookie: other })).status, 401, 'a second sign-in of the same employee');
    const after = await raw('POST', '/api/auth/refresh', { cookie: c2 });
    eq(after.status, 401, 'the newer cookie is revoked too (reuse detection)');
  });

  await s.proof(3, 'refresh with no cookie is 401; a refresh token in the body is ignored', async () => {
    const r = await raw('POST', '/api/auth/refresh', {});
    eq(r.status, 401, 'no cookie');
    eq(r.data?.title, 'Auth.InvalidRefreshToken', 'code');
    const login = await signIn();
    const body = await raw('POST', '/api/auth/refresh', { body: { refreshToken: cookieValue(login) } });
    eq(body.status, 401, 'body token');
  });

  await s.proof(4, 'a browser request from another origin is refused (login, refresh, logout); the own and allowed origins pass', async () => {
    const login = await signIn();
    const c = cookieValue(login);
    const evil = 'https://evil.example';
    const a = await signIn({ origin: evil });
    eq(a.status, 403, 'login from another origin');
    eq(a.data?.title, 'Auth.OriginNotAllowed', 'code');
    eq((await raw('POST', '/api/auth/refresh', { cookie: c, origin: evil })).status, 403, 'refresh from another origin');
    eq((await raw('POST', '/api/auth/logout', { cookie: c, origin: evil })).status, 403, 'logout from another origin');
    eq((await raw('POST', '/api/auth/refresh', { cookie: c, origin: new URL(API_URL).origin })).status, 200, 'own origin');
  });

  await s.proof(5, 'logout ends the session and deletes the cookie; /revoke is gone', async () => {
    const login = await signIn();
    const c = cookieValue(login);
    const r = await raw('POST', '/api/auth/logout', { cookie: c });
    eq(r.status, 204, 'logout');
    ok(cookieLine(r), 'cookie cleared');
    eq((await raw('POST', '/api/auth/refresh', { cookie: c })).status, 401, 'refresh after logout');
    eq((await raw('POST', '/api/auth/logout', {})).status, 204, 'logout with no cookie');
    const revoke = await raw('POST', '/api/auth/revoke', { body: { refreshToken: c } });
    ok(revoke.status === 404 || revoke.status === 405, `/revoke -> ${revoke.status}`);
  });

  await s.proof(6, 'an expired refresh token is Auth.SessionExpired; a rotation never extends past the session end', async () => {
    const login = await signIn();
    const c = cookieValue(login);
    const sid = sql1(`select "SessionId" from hr.refresh_tokens where "EmployeeId"='${user.id}' and "RevokedAt" is null order by "CreatedAtUtc" desc limit 1`);
    // Started 9 h 50 min ago: the rotated token must end at start + 10 h, i.e. in ~10 min - before the 30-minute idle limit.
    sql(`update hr.refresh_tokens set "SessionStartedAt" = now() - interval '9 hours 50 minutes' where "SessionId"='${sid}'`);
    const r = await raw('POST', '/api/auth/refresh', { cookie: c });
    eq(r.status, 200, 'refresh');
    const left = new Date(r.data.sessionExpiresAt).getTime() - Date.now();
    ok(left > 8 * 60e3 && left < 11 * 60e3, `session end ~10 min away (${Math.round(left / 1000)} s)`);
    const c2 = cookieValue(r);
    sql(`update hr.refresh_tokens set "ExpiresAt" = now() - interval '1 minute' where "SessionId"='${sid}' and "RevokedAt" is null`);
    const gone = await raw('POST', '/api/auth/refresh', { cookie: c2 });
    eq(gone.status, 401, 'expired');
    eq(gone.data?.title, 'Auth.SessionExpired', 'code');
  });

  await s.proof(7, 'failed logins are throttled per address: blocked even with the right password; another address still signs in', async () => {
    const ip = '198.51.100.77';
    // 29 failures already in this window (set directly: the 10/min rate limit would otherwise take three minutes).
    sql(`insert into hr.login_throttles ("Key","Failures","WindowStartedAt","BlockedUntil") values ('ip:${ip}', 29, now(), null)
      on conflict ("Key") do update set "Failures" = 29, "WindowStartedAt" = now(), "BlockedUntil" = null`);
    const wrong = await raw('POST', '/api/auth/login', { body: { userNameOrEmail: `kproof.sec3.nobody`, password: tempPassword() }, ip });
    eq(wrong.status, 401, 'the 30th failure');
    ok(sql1(`select "BlockedUntil" is not null from hr.login_throttles where "Key"='ip:${ip}'`) === 't', 'address blocked');
    const right = await raw('POST', '/api/auth/login', { body: { userNameOrEmail: user.userName, password }, ip });
    eq(right.status, 401, 'right password from the blocked address');
    eq(right.data?.title, 'Auth.InvalidCredentials', 'same answer as a wrong password');
    eq((await signIn()).status, 200, 'another address');
    sql(`update hr.login_throttles set "BlockedUntil" = now() - interval '1 second', "WindowStartedAt" = now() - interval '1 hour' where "Key"='ip:${ip}'`);
    eq((await raw('POST', '/api/auth/login', { body: { userNameOrEmail: user.userName, password }, ip })).status, 200, 'after the block ends');
  });

  await s.proof(8, 'API answers are no-store; a route with its own Cache-Control keeps it', async () => {
    const login = await signIn();
    eq(login.headers.get('cache-control'), 'no-store', 'login');
    const me = await raw('GET', '/api/employees/me', { token: login.data.accessToken });
    eq(me.headers.get('cache-control'), 'no-store', '/api/employees/me');
    const err = await raw('GET', '/api/employees/me');
    eq(err.status, 401, 'no token');
    eq(err.headers.get('cache-control'), 'no-store', '401 answer');
  });

  await s.proof(9, 'every refresh token row carries its session; nothing active predates SEC-3 sessions', async () => {
    eq(sql1(`select count(*) from hr.refresh_tokens where "SessionId" is null or "SessionStartedAt" is null`), '0', 'rows without a session');
    eq(sql1(`select count(*) from hr.refresh_tokens where "RevokedAt" is null and "ExpiresAt" > "SessionStartedAt" + interval '10 hours 1 minute'`), '0', 'active tokens past the session end');
  });

  await s.proof(10, 'lost answer: the replaced cookie is accepted again inside the window, and the window never restarts', async () => {
    const ip = '198.51.100.110';
    const other = await session();
    const c1 = await session();
    const revokedAt = () => sql1(`select "RevokedAt" from hr.refresh_tokens where ${rowOf(c1)}`);
    const first = await refresh(c1, ip);
    eq(first.status, 200, 'refresh 1');
    const before = revokedAt();
    ok(before, 'the first refresh revoked c1');
    for (const n of [2, 3]) {
      const again = await refresh(c1, ip);
      eq(again.status, 200, `refresh ${n} with the same cookie`);
      eq(again.data.sessionExpiresAt, first.data.sessionExpiresAt, 'same session end');
      eq(revokedAt(), before, 'RevokedAt of the old cookie');
    }
    eq((await refresh(other, ip)).status, 200, 'a second sign-in still refreshes');
  });

  await s.proof(11, 'late duplicate: once one answer is used, the other one is refused and ends every session', async () => {
    const ip = '198.51.100.111';
    const c1 = await session();
    const c2 = await rotate(c1, ip, 'c1');
    const c3 = await rotate(c1, ip, 'c1 again');
    await rotate(c2, ip, 'c2');
    eq((await refresh(c3, ip)).status, 401, 'c3 after c2 was used');
    eq(activeTokens(), '0', 'active tokens of the employee');
  });

  await s.proof(12, 'a replaced cookie is refused inside the window once its replacement was used', async () => {
    const ip = '198.51.100.112';
    const c1 = await session();
    const c2 = await rotate(c1, ip, 'c1');
    await rotate(c2, ip, 'c2');
    eq((await refresh(c1, ip)).status, 401, 'c1 after c2 was used');
  });

  await s.proof(13, 'after 31 seconds a retry is refused, even when an earlier retry succeeded', async () => {
    const ip = '198.51.100.113';
    const c1 = await session();
    await rotate(c1, ip, 'c1');
    await rotate(c1, ip, 'a retry inside the window');
    pastWindow(c1);
    eq((await refresh(c1, ip)).status, 401, 'a retry after the window');
  });

  await s.proof(14, 'after a logout the replaced cookie is refused inside the window', async () => {
    const ip = '198.51.100.114';
    const c1 = await session();
    const c2 = await rotate(c1, ip, 'c1');
    eq((await logout(c2, ip)).status, 204, 'logout');
    eq((await refresh(c1, ip)).status, 401, 'c1 after the logout');
  });

  await s.proof(15, 'two refreshes with the same cookie at the same moment both succeed', async () => {
    const ip = '198.51.100.115';
    const c1 = await session();
    const [a, b] = await whileRowHeld(c1, [() => refresh(c1, ip), () => refresh(c1, ip)]);
    eq(a.status, 200, 'the first');
    eq(b.status, 200, 'the second');
    await rotate(cookieValue(b), ip, 'the browser goes on with one of the cookies');
  });

  await s.proof(16, 'reuse while another device rotates: 401, and the token that device just got is revoked too', async () => {
    const ip = '198.51.100.116';
    const d1 = await session();
    const c1 = await session();
    await rotate(c1, ip, 'c1');
    pastWindow(c1);
    const [device, reuse] = await whileRowHeld(d1, [() => refresh(d1, ip), () => refresh(c1, ip)]);
    eq(device.status, 200, 'the other device');
    eq(reuse.status, 401, 'the reuse');
    ok(cookieLine(reuse)?.toLowerCase().includes('expires=thu, 01 jan 1970'), 'the reused cookie is deleted');
    eq(activeTokens(), '0', 'active tokens of the employee');
  });

  await s.proof(17, 'a retry is judged by the expiry of the replacement, not of the old cookie', async () => {
    const ip = '198.51.100.117';
    const c1 = await session();
    await rotate(c1, ip, 'c1');
    updateRow(c1, `"ExpiresAt" = now() - interval '1 minute'`);
    await rotate(c1, ip, 'a retry with an expired old cookie');
  });

  await s.proof(18, 'a refresh that loses a race to a logout is refused, and the other device stays signed in', async () => {
    const ip = '198.51.100.118';
    const other = await session();
    const c1 = await session();
    const [out, late] = await whileRowHeld(c1, [() => logout(c1, ip), () => refresh(c1, ip)]);
    eq(out.status, 204, 'the logout');
    eq(late.status, 401, 'the refresh that waited for it');
    eq((await refresh(other, ip)).status, 200, 'the other device still refreshes');
  });

  await s.proof(19, 'two replacements used at the same moment: the first wins, the dropped one is reuse and ends every session', async () => {
    const ip = '198.51.100.119';
    const c1 = await session();
    const c2 = await rotate(c1, ip, 'c1');
    const c3 = await rotate(c1, ip, 'c1 again');
    // Using c3 revokes c2, so it waits for c2's row; c2 was still active when its own request arrived.
    const [winner, dropped] = await whileRowHeld(c2, [() => refresh(c3, ip), () => refresh(c2, ip)]);
    eq(winner.status, 200, 'c3');
    eq(dropped.status, 401, 'c2, dropped when c3 was used');
    eq(activeTokens(), '0', 'active tokens of the employee');
  });

  if (!f) fail('no fixture');
  return s.results;
}
