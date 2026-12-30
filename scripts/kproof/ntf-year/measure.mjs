// Measures the notification check, and the calls a page makes, on a test stack that fill.mjs filled (association_docs#304).
// Run it with `stack.sh year measure --name <n>`. It prints three tables:
//
//   1. The check: the first morning (every open matter is news to everyone), and an ordinary one (nothing changed). For each part, and
//      for each source, the time and the SQL commands, from the lines the check writes to the API's log ("Notification check: … took …").
//      Under it the processor time of one check, of the API and of the database: other work on the machine hardly changes it.
//   2. The calls of a page, with no check running, and while one runs after another without a pause. In production a check starts at most
//      once a minute, so the second is far worse than a busy day.
//   3. What the database did for the slowest commands of an ordinary check.
//
// The machine's other work is in every time: compare two versions on the same machine, one after the other, and look at the medians.
import { execFileSync } from 'node:child_process';
import { loadavg } from 'node:os';
import { DB, api, adminToken, log, request, sleep, sql, sql1, userToken, waitFor } from '../proofs/lib.mjs';
import { PG_CONTAINER, psqlSpawn } from '../../lib/psql.mjs';

const MORNINGS = 3, ORDINARY = 25, CALLS = 60;
const median = (a) => [...a].sort((x, y) => x - y)[Math.floor(a.length / 2)];
const p95 = (a) => [...a].sort((x, y) => x - y)[Math.floor(a.length * 0.95)];
const CHECK_LOCK = 0x4e5446;

/** The checks that ended since `since`, in order: { parts: Map(name → { ms, commands }), commands: [{ ms, text }] }. */
function checks(since) {
  const text = execFileSync('docker', ['logs', '--since', since, process.env.AMS_STACK_API], { encoding: 'utf8', maxBuffer: 1 << 30, stdio: ['ignore', 'pipe', 'ignore'] });
  const all = [];
  let parts = new Map(), commands = [], counted = 0;
  const lines = text.split('\n');
  for (const [i, line] of lines.entries()) {
    const command = /Executed DbCommand \("?([\d,]+)"?ms\)/.exec(line);
    if (command) {
      counted++;
      commands.push({ ms: Number(command[1].replace(',', '')), text: (lines[i + 1] ?? '').trim().slice(0, 40) + ' … ' + (lines.slice(i + 1, i + 12).find((l) => /^\s*FROM /.test(l)) ?? '').trim().slice(0, 70) });
      continue;
    }
    const took = /Notification check: "(.+)" took (\d+) ms/.exec(line);
    if (!took) continue;
    const [, name, ms] = took; // the sources in turn, then the parts, then the whole
    if (name === 'the whole check') {
      parts.set(name, { ms: Number(ms), commands: commands.length });
      all.push({ parts, commands });
      [parts, commands, counted] = [new Map(), [], 0];
      continue;
    }
    const [source, records] = name.split(' with ');
    parts.set(source, { ms: Number(ms), commands: counted, records: records ? Number(records.split(' ')[0]) : undefined });
    counted = 0;
  }
  return all;
}

const now = () => new Date().toISOString();
const lastRun = () => sql1('select "LastRunAtUtc" from ntf."CheckState"');
async function aCheck(from) {
  await waitFor(() => lastRun() !== from, 'a check', 60000);
}

function print(title, rows) {
  console.log(`\n${title}`);
  const heads = Object.keys(rows[0]);
  const width = heads.map((h) => Math.max(h.length, ...rows.map((r) => String(r[h]).length)));
  const line = (cells) => cells.map((c, i) => (i === 0 ? String(c).padEnd(width[i]) : String(c).padStart(width[i]))).join('  ');
  console.log(line(heads));
  for (const r of rows) console.log(line(heads.map((h) => r[h])));
}

/** The processor time a container has used, in ms. */
function processor(container) {
  const read = 'cat /sys/fs/cgroup/cpuacct/cpuacct.usage 2>/dev/null || sed -n "s/^usage_usec \\(.*\\)/\\1000/p" /sys/fs/cgroup/cpu.stat';
  return Number(execFileSync('docker', ['exec', container, 'sh', '-c', read], { encoding: 'utf8' }).trim()) / 1e6;
}
const used = () => [process.env.AMS_STACK_API, PG_CONTAINER].map(processor);
/** The processor time of the API and of the database while `work` runs. */
async function costOf(work) {
  const from = used();
  await work();
  return used().map((ms, i) => ms - from[i]);
}

const admin = await adminToken();
/** A save that starts a check, and changes nothing. */
const settings = await api('GET', '/api/kitchen/settings', admin);
const save = () => api('PUT', '/api/kitchen/settings', admin, settings);
log(`load of the machine: ${loadavg().map((l) => l.toFixed(1)).join(' ')}`);
for (let i = 0; i < 5; i++) { const from = lastRun(); await save(); await aCheck(from); } // the code is warm

// ─── 1. the check ───
/** What is open was told more than a day ago and is over: the next check has all of it as news, on a new morning. */
const newMorning = () => sql(`begin; select pg_advisory_xact_lock(${CHECK_LOCK}); update ntf."Matters" set "SolvedAtUtc" = now() - interval '25 hours' where "SolvedAtUtc" is null;
  update ntf."Mornings" set "ToldOn" = "ToldOn" - 1; commit;`);
const mornings = [];
let told = 0;
for (let i = 0; i < MORNINGS; i++) {
  const [since, count, from] = [now(), Number(sql1('select count(*) from ntf."Notifications"')), (newMorning(), lastRun())];
  await aCheck(from);
  await sleep(500);
  told = Number(sql1('select count(*) from ntf."Notifications"')) - count;
  // The one that wrote the most is the one that told.
  mornings.push(checks(since).sort((a, b) => b.parts.get('writing').ms - a.parts.get('writing').ms)[0]);
}
const since = now();
const total = await costOf(async () => {
  for (let i = 0; i < ORDINARY; i++) { const from = lastRun(); await save(); await aCheck(from); await sleep(300); }
});
const ordinary = checks(since).slice(1);
const names = [...new Set([...mornings, ...ordinary].flatMap((c) => [...c.parts.keys()]))];
const of = (list, name, what) => list.map((c) => c.parts.get(name)?.[what] ?? 0);
print(`The check: ${mornings.length} first mornings (${told} notifications to ${sql1('select count(distinct "EmployeeId") from ntf."Notifications"')} people, ${sql1('select count(*) from ntf."Matters" where "SolvedAtUtc" is null')} matters open), and ${ordinary.length} with nothing new`,
  names.map((name) => ({
    part: name, records: ordinary.at(-1).parts.get(name)?.records ?? '', 'morning ms': median(of(mornings, name, 'ms')), 'morning SQL': median(of(mornings, name, 'commands')),
    'ordinary ms': median(of(ordinary, name, 'ms')), 'p95 ms': p95(of(ordinary, name, 'ms')), 'ordinary SQL': median(of(ordinary, name, 'commands')),
  })));

console.log(`processor time for each ordinary check, with the save that starts it: API ${Math.round(total[0] / (ordinary.length + 1))} ms, database ${Math.round(total[1] / (ordinary.length + 1))} ms`);

// ─── 2. the calls of a page ───
const people = { admin };
for (const who of ['storekeeper', 'accountant', 'sponsorshipofficer']) {
  people[who] = await userToken(admin, { id: sql1(`select "Id" from hr."AspNetUsers" where "UserName" = 'kproof.${who}'`), userName: `kproof.${who}` });
}
const calls = [];
for (const [who, token] of Object.entries(people)) {
  calls.push([`${who}: unread-count`, token, '/api/notifications/unread-count'], [`${who}: list`, token, '/api/notifications?page=0&pageSize=20'],
    [`${who}: list, waiting`, token, '/api/notifications?waiting=true&page=0&pageSize=20']);
}
calls.push(['a page of the store: documents', admin, '/api/inventory/documents?page=0&pageSize=20'], ['a page of the accounts: documents', admin, '/api/finance/transactions?page=1&pageSize=20'],
  ['a page of the families: needs to do now', admin, '/api/needs?turn=Now&page=0&pageSize=20']);
const costs = calls.map(() => [0, 0]);
async function timeCalls() {
  const times = calls.map(() => []);
  for (let round = 0; round < CALLS; round++) {
    for (const [i, [, token, path]] of calls.entries()) {
      const started = performance.now();
      const r = await request('GET', path, { token });
      if (r.status !== 200) throw new Error(`${path} -> ${r.status}`);
      times[i].push(performance.now() - started);
    }
  }
  return times;
}
const hold = psqlSpawn(['-U', 'postgres', '-d', DB, '-c', `/* ntf-year hold */ select pg_advisory_lock(${CHECK_LOCK}); select pg_sleep(1200);`], { stdio: 'ignore' });
const holder = `select pid from pg_stat_activity where query like '/* ntf-year hold */%'`;
let quiet;
try {
  await waitFor(() => sql1(`select count(*) from pg_locks where locktype = 'advisory' and granted and objid = ${CHECK_LOCK} and pid in (${holder})`) === '1', 'the hold on the check', 30000);
  await sleep(2000);
  quiet = await timeCalls();
  for (const [i, [, token, path]] of calls.entries()) costs[i] = await costOf(async () => { for (let n = 0; n < CALLS; n++) await request('GET', path, { token }); });
} finally {
  sql(`select pg_terminate_backend(pid) from (${holder}) h`);
  hold.kill();
}
let busy = true;
const during = now();
const saves = (async () => { while (busy) { await save(); await sleep(200); } })();
const loud = await timeCalls();
busy = false;
await saves;
const ran = checks(during);
print(`The calls of a page, ${CALLS} times each: with no check, and while ${ran.length} checks ran one after another`, calls.map(([name], i) => ({
  call: name, 'median ms': median(quiet[i]).toFixed(0), 'p95 ms': p95(quiet[i]).toFixed(0), 'median ms with checks': median(loud[i]).toFixed(0), 'p95 ms with checks': p95(loud[i]).toFixed(0),
  'processor ms, API': (costs[i][0] / CALLS).toFixed(1), 'database': (costs[i][1] / CALLS).toFixed(1),
})));

// ─── 3. the slowest commands ───
const byText = new Map();
for (const { commands } of ordinary) for (const c of commands) byText.set(c.text, [...(byText.get(c.text) ?? []), c.ms]);
print('The commands of an ordinary check that took the longest', [...byText].map(([text, ms]) => ({ command: text, 'times a check': (ms.length / ordinary.length).toFixed(1), 'median ms': median(ms) }))
  .sort((a, b) => b['median ms'] * b['times a check'] - a['median ms'] * a['times a check']).slice(0, 12));
log(`load of the machine: ${loadavg().map((l) => l.toFixed(1)).join(' ')}`);
