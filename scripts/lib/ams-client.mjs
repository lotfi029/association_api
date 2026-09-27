// Linux cloud container only. Not for local Windows.
//
// CLOUD-0A: tiny fetch-based client for the cloud-*.sh node scripts. Node 22 (global fetch).
// - Every request body is JSON, UTF-8 (Arabic is never passed through a shell argument).
// - /api/auth/login, /refresh and /change-password share one fixed-window rate limit
//   (10 requests/min per IP, src/Api/DI.cs). A 429 waits for Retry-After, else 61 s, then retries.
//   No app or config change.
// - Passwords and tokens stay in this process's memory. Nothing here writes a file, and error
//   messages never include a request body.

import { randomBytes } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';
export const KPROOF_DIR = join(dirname(fileURLToPath(import.meta.url)), '..', 'kproof');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
export const log = (msg) => console.log(`[${new Date().toISOString().slice(11, 19)}] ${msg}`);

export class AmsError extends Error {}

export function fail(msg) {
  throw new AmsError(msg);
}

export function requireEnv(name) {
  const v = process.env[name];
  if (!v) fail(`${name} is not set. Add it as an environment variable in the cloud environment settings.`);
  return v;
}

export function readKproof(name) {
  const text = readFileSync(join(KPROOF_DIR, name), 'utf8');
  if (text.charCodeAt(0) === 0xfeff) fail(`${name} starts with a BOM`);
  return JSON.parse(text);
}

/** A temporary password that satisfies the seeded policy (>= 8, upper, lower, digit). Memory only. */
export function tempPassword() {
  return `Kp${randomBytes(12).toString('base64url')}a7Q`;
}

function describe(res) {
  const d = res.data;
  if (d && typeof d === 'object') {
    const code = d.code ?? d.title ?? '';
    const detail = d.detail ?? (d.errors ? JSON.stringify(d.errors) : '');
    return `${res.status} ${code} ${detail}`.trim();
  }
  return `${res.status}`;
}

export async function request(method, path, { token, body } = {}) {
  for (let attempt = 1; ; attempt++) {
    const headers = { Accept: 'application/json' };
    if (token) headers.Authorization = `Bearer ${token}`;
    if (body !== undefined) headers['Content-Type'] = 'application/json; charset=utf-8';
    const res = await fetch(API_URL + path, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (res.status === 429 && attempt <= 5) {
      const retryAfter = Number.parseInt(res.headers.get('retry-after') ?? '', 10);
      const waitS = Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : 61;
      log(`rate limited on ${path}; waiting ${waitS}s`);
      await sleep(waitS * 1000);
      continue;
    }
    const text = await res.text();
    let data = null;
    if (text) {
      try {
        data = JSON.parse(text);
      } catch {
        data = text;
      }
    }
    return { status: res.status, data };
  }
}

/** Throws unless the status is one of `expected`. Never echoes the request body. */
export async function call(method, path, opts = {}, expected = [200, 201, 204]) {
  const res = await request(method, path, opts);
  if (!expected.includes(res.status)) fail(`${method} ${path} -> ${describe(res)}`);
  return res.data;
}

export async function login(userNameOrEmail, password) {
  return request('POST', '/api/auth/login', { body: { userNameOrEmail, password } });
}

async function changePassword(token, currentPassword, newPassword) {
  const res = await request('POST', '/api/auth/change-password', {
    token,
    body: { currentPassword, newPassword },
  });
  if (res.status !== 204) fail(`change-password -> ${describe(res)}`);
}

/**
 * admin@local. Tries AMS_SEED_ADMIN_PASSWORD first. If that works and the forced change is
 * pending, changes it to AMS_TEST_PASSWORD (throwaway cloud DB). Otherwise tries
 * AMS_TEST_PASSWORD (a re-run, after the change already happened).
 */
export async function loginAdmin() {
  const seed = requireEnv('AMS_SEED_ADMIN_PASSWORD');
  const test = requireEnv('AMS_TEST_PASSWORD');
  if (seed === test) fail('AMS_SEED_ADMIN_PASSWORD and AMS_TEST_PASSWORD must differ.');

  let res = await login('admin@local', seed);
  if (res.status === 200 && res.data.mustChangePassword) {
    log('admin@local: forced password change -> AMS_TEST_PASSWORD');
    await changePassword(res.data.accessToken, seed, test);
    res = await login('admin@local', test);
  } else if (res.status !== 200) {
    res = await login('admin@local', test);
  }
  if (res.status !== 200) fail(`admin@local login failed with both passwords -> ${describe(res)}`);
  if (res.data.mustChangePassword) fail('admin@local still has mustChangePassword after login');
  return res.data.accessToken;
}

/**
 * Logs `userName` in with AMS_TEST_PASSWORD, as the user themself. Returns the token.
 * If that fails or a change is pending: the admin sets a random temporary password (reset, or the
 * initial grant when `grant` is true), the user logs in with it and changes it to AMS_TEST_PASSWORD.
 */
export async function ensureUserLogin(adminToken, employeeId, userName, { grant = false } = {}) {
  const test = requireEnv('AMS_TEST_PASSWORD');
  if (!grant) {
    const res = await login(userName, test);
    if (res.status === 200 && !res.data.mustChangePassword) return res.data.accessToken;
  }
  const temp = tempPassword();
  if (grant) {
    await call('POST', `/api/employees/${employeeId}/access/grant`, {
      token: adminToken,
      body: { initialPassword: temp },
    });
  } else {
    await call('POST', `/api/employees/${employeeId}/password-reset`, {
      token: adminToken,
      body: { newPassword: temp },
    });
  }
  const first = await login(userName, temp);
  if (first.status !== 200) fail(`${userName}: login with the temporary password failed -> ${describe(first)} (username differs from the expected one?)`);
  if (first.data.mustChangePassword) await changePassword(first.data.accessToken, temp, test);
  const res = await login(userName, test);
  if (res.status !== 200 || res.data.mustChangePassword) fail(`${userName}: login with AMS_TEST_PASSWORD failed -> ${describe(res)}`);
  return res.data.accessToken;
}

/** First item of `list` matching `match`, else POST `body` to `createPath`. Returns the id. */
export async function getOrCreate(token, label, listPath, match, createPath, body) {
  const items = await call('GET', listPath, { token });
  const found = items.find(match);
  if (found) {
    log(`exists  ${label}`);
    return found.id;
  }
  const created = await call('POST', createPath, { token, body });
  log(`created ${label}`);
  return created.id;
}

/** Finds a KPROOF employee by national id, confirmed against the detail record. */
export async function findEmployee(token, user) {
  const page = await call('GET', `/api/employees?searchText=${encodeURIComponent(user.nationalId)}&pageSize=50`, { token });
  for (const item of page.items) {
    const detail = await call('GET', `/api/employees/${item.id}`, { token });
    if (detail.nationalId === user.nationalId) {
      if ((detail.email ?? '').toLowerCase() !== user.email.toLowerCase()) {
        fail(`national id ${user.nationalId} belongs to ${detail.employeeNumber} with email '${detail.email}', expected '${user.email}'`);
      }
      return detail;
    }
  }
  return null;
}

/** Runs `main`, printing a clean one-line error and exiting 1 on failure. */
export function run(main) {
  main().catch((err) => {
    console.error(`ERROR: ${err instanceof AmsError ? err.message : err.stack ?? err}`);
    process.exit(1);
  });
}
