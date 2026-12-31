// What the runners of the notification center share (association_docs#292). Each ticket's kinds have a runner of their own beside
// `ntf` (the center itself, kind 11, mornings by lending, and what happens after «تم»), so that one is run alone while it is built.
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { PG_CONTAINER } from '../../lib/psql.mjs';
import { api, dayOffset, sql, sql1, waitFor } from './lib.mjs';

export const LIST = '/api/notifications';

/** A person's list, newest first. `query` is as in the address: '?unread=true'. */
export const list = (token, query = '') => api('GET', `${LIST}${query}`, token);
/** A person's notifications of these kinds, newest first. */
export const mine = async (token, ...kinds) => (await list(token)).items.filter((n) => kinds.includes(n.kind));
/** The number on a person's bell. */
export const unread = async (token) => (await api('GET', `${LIST}/unread-count`, token)).unread;
/** One notification with the records that remain. */
export const one = (token, id) => api('GET', `${LIST}/${id}`, token);
/** What a person reads: `title | line` of each, sorted. */
export const said = (rows) => rows.map((n) => `${n.titleAr} | ${n.lineAr}`).sort().join(' / ');

/** Changes rows of ntf while no check runs: one that began before would work with some rows as they were and some as they are. */
export const betweenChecks = (statements) => sql(`begin; select pg_advisory_xact_lock(${CHECK_LOCK}); ${statements}; commit`);
const CHECK_LOCK = 0x4e5446; // NotificationCheck

/** A whole check that began after now: what was saved before this call has been seen when it returns. */
export async function check() {
  const since = sql1('select now()');
  await waitFor(() => sql1(`select count(*) from ntf."CheckState" where "LastRunAtUtc" > timestamptz '${since}'`) === '1', 'a check', 30000);
}

/**
 * It is the morning of these kinds again, and it is told: the day they were last told on moves one day back in the database, and the
 * next check tells what reached its day. The test stack's morning hour is 0, so it is morning at any time of the day. A kind has its
 * first morning by itself, at the first check after its source exists.
 */
export async function morning(...kinds) {
  await check();
  sql(`update ntf."Mornings" set "ToldOn" = "ToldOn" - 1 where "Kind" in (${kinds.join(', ')})`);
  await waitFor(
    () => sql1(`select count(*) from ntf."Mornings" where "Kind" in (${kinds.join(', ')}) and "ToldOn" = date '${dayOffset(0)}'`) === String(kinds.length),
    'the morning', 30000);
}

/**
 * The day begins, for a stack whose hours are those of a day: the last check was yesterday, and these kinds were told yesterday. The next
 * check is so the first of the day, as after a night. What was saved shortly before and is not told yet is told with it.
 */
export async function dayBegins(...kinds) {
  betweenChecks(`update ntf."CheckState" set "LastRunAtUtc" = "LastRunAtUtc" - interval '1 day';
    update ntf."Mornings" set "ToldOn" = "ToldOn" - 1 where "Kind" in (${[0, ...kinds].join(', ')})`);
  await check();
}

/** Starts the stack's API again in another state: `restart('bell', 'admins')`, `restart('push', 'off')`, `restart('hours', '0', '24')`. The proofs that count lines of its
 *  log cannot run after it in the same prove. */
export function restart(command, ...state) {
  const r = stack(command, ...state);
  if (r.status !== 0) throw new Error(`stack.sh ${command}: ${r.stderr}`);
}

const STACK = fileURLToPath(new URL('../stack/stack.sh', import.meta.url));
const stackName = () => execFileSync('docker', ['inspect', '--format', '{{index .Config.Labels "ams.stack"}}', PG_CONTAINER], { encoding: 'utf8' }).trim();
/** Runs a command of stack.sh for the stack that is proved: `{ status, stdout, stderr }`. */
export function stack(command, ...args) {
  const name = stackName();
  if (!name) throw new Error('this needs a test stack (scripts/kproof/stack/stack.sh)');
  return spawnSync('bash', [STACK, command, ...args, '--name', name], { encoding: 'utf8' });
}

const backend = () => execFileSync('docker', ['ps', '-q', '--filter', `label=ams.stack=${stackName()}`, '--filter', 'label=com.docker.compose.service=backend'], { encoding: 'utf8' }).trim();
/** The secret half of the stack's web push key, to look for it where it must not be. */
export const pushPrivateKey = () => execFileSync('docker', ['exec', backend(), 'printenv', 'Notifications__Push__PrivateKey'], { encoding: 'utf8' }).trim();

/** The whole log of the stack's API in this prove, also what came before `restart`: AMS_API_LOG follows only the container it began with. */
export function apiLog() {
  const earlier = join(dirname(process.env.AMS_API_LOG), 'api-earlier.log');
  const now = spawnSync('docker', ['logs', backend()], { maxBuffer: 2 ** 30 });
  if (now.status !== 0) throw new Error('the log of the API cannot be read');
  return Buffer.concat([existsSync(earlier) ? readFileSync(earlier) : Buffer.alloc(0), now.stdout, now.stderr]);
}
