// What the runners of the notification center share (association_docs#292). Each ticket's kinds have a runner of their own beside
// `ntf` (the center itself, kind 11, mornings by lending, and what happens after «تم»), so that one is run alone while it is built.
import { execFileSync } from 'node:child_process';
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
  const stack = execFileSync('docker', ['inspect', '--format', '{{index .Config.Labels "ams.stack"}}', PG_CONTAINER], { encoding: 'utf8' }).trim();
  if (!stack) throw new Error('this starts the API again: it runs on a test stack only (scripts/kproof/stack/stack.sh)');
  execFileSync('bash', [fileURLToPath(new URL('../stack/stack.sh', import.meta.url)), command, ...state, '--name', stack], { encoding: 'utf8' });
}
