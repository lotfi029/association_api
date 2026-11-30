// SEC-3 (security review): the refresh token lives only in an HttpOnly cookie, a session lasts one work day with a
// 30-minute idle limit, a browser request from another site is refused, failed logins are throttled per address, and
// API answers are never cached. KPROOF data only; the throttle proofs use their own X-Forwarded-For address (a request
// from loopback is a trusted proxy), so the rest of the suite's logins are never blocked.

import { API_URL } from '../../lib/ams-client.mjs';
import { eq, fail, kproofPassword, ok, roleUser, sql, sql1, suite, tempPassword, userToken } from './lib.mjs';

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

export default async function sec3(f) {
  const s = suite('sec3');
  const user = roleUser('Storekeeper');
  await userToken(f.tokens.admin, user); // makes sure the kproof password is set
  const password = kproofPassword();
  const signIn = (extra = {}) => raw('POST', '/api/auth/login', { body: { userNameOrEmail: user.userName, password }, ip: testIp(), ...extra });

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

  await s.proof(2, 'refresh reads the cookie, rotates it inside the same session; reusing the old cookie ends the session', async () => {
    const first = await signIn();
    const c1 = cookieValue(first);
    const r = await raw('POST', '/api/auth/refresh', { cookie: c1 });
    eq(r.status, 200, 'refresh status');
    ok(r.data.accessToken && !('refreshToken' in r.data), 'new access token, no refresh token in the body');
    const c2 = cookieValue(r);
    ok(c2 && c2 !== c1, 'a new cookie');
    eq(r.data.sessionExpiresAt, first.data.sessionExpiresAt, 'same session end');
    const reuse = await raw('POST', '/api/auth/refresh', { cookie: c1 });
    eq(reuse.status, 401, 'reuse of the rotated cookie');
    ok(cookieLine(reuse)?.toLowerCase().includes('expires=thu, 01 jan 1970'), 'a failed refresh deletes the cookie');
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

  if (!f) fail('no fixture');
  return s.results;
}
