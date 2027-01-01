// The nightly proofs (association_docs#167, #290), seen from outside: the lists of nightly.mjs, and its commands run on fakes.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { API, WEB } from './nightly.mjs';

const NIGHTLY = fileURLToPath(new URL('./nightly.mjs', import.meta.url));
const work = mkdtempSync(join(tmpdir(), 'nightly-'));
after(() => rmSync(work, { recursive: true, force: true }));

/** Runs a command of nightly.mjs; the home folder is a throwaway one, where the stack's output would be. */
function nightly(args, env = {}) {
  const { status, stdout, stderr } = spawnSync(process.execPath, [NIGHTLY, ...args], { encoding: 'utf8', env: { PATH: process.env.PATH, HOME: work, ...env } });
  return { status, out: stdout + stderr };
}

/** A stack.sh that proves nothing: `answers` gives a proof's output and exit code; any other proof passes with 7 steps. */
function fakeStack(answers) {
  const file = join(work, 'stack.sh');
  const cases = Object.entries(answers).map(([name, [text, code]]) => `  ${name}) printf '%b\\n' ${JSON.stringify(text)}; exit ${code} ;;`);
  writeFileSync(file, [
    'for last; do :; done',
    'name="${last%% *}"; name="${name#kv2:}"',
    'echo "asked: $*"',
    'case "$name" in', ...cases, 'esac',
    'if [ "$1" = prove ]; then echo "[10:00:00] KV2 runners: $name: 7/7"; else echo "[10:00:00] $name: 7 steps, 0 failures"; fi', '',
  ].join('\n'));
  return file;
}
/** A web checkout with an empty file for every proof the lists know, and for `more`. */
function fakeWeb(folder, more = []) {
  const web = join(work, folder);
  mkdirSync(join(web, 'e2e', 'cloud'), { recursive: true });
  for (const name of [...WEB.run, ...Object.keys(WEB.leftOut), ...more]) writeFileSync(join(web, 'e2e', 'cloud', `${name.split(' ')[0]}.mjs`), '');
  return web;
}
/** The night of association_docs#273: the API proofs in the order of kv2/run.mjs, then the kitchen's browser proofs, which read what those made. */
const API_FIRST = ['pnk', 'kl', 'kla6', 'mcs', 'klf', 'int', 'krp', 'rvw', 'kro'];
const THEN_BROWSER = ['kbuy', 'kh', 'kline', 'klist', 'kmb', 'kmd', 'kmenu', 'knew', 'kout', 'kpo', 'kr4', 'krc', 'krep', 'kset', 'kstore', 'kwin', 'kit-export',
  // association_docs#290: the loan proofs, after all the kitchen ones.
  'r2w2', 'r2w1', 'r2w3', 'r2w4', 'r2w5', 'r2wfu4', 'loans-now', 'loanwin'];
const read = (file) => JSON.parse(readFileSync(file, 'utf8')).results;
const byName = (results) => Object.fromEntries(results.map((r) => [r.name, r]));

test('every kv2 runner is in the run list or in the left-out list, and only in one', () => {
  const files = readdirSync(new URL('./kv2/', import.meta.url))
    .filter((f) => f.endsWith('.mjs') && f !== 'run.mjs' && f !== 'kv2lib.mjs')
    .map((f) => f.slice(0, -4));
  assert.ok(files.length > 20, 'the kv2 folder was read');
  const { run } = API;
  const leftOut = Object.keys(API.leftOut);
  assert.deepEqual(files.filter((n) => !run.includes(n) && !leftOut.includes(n)), [], 'kv2 runners in neither list of nightly.mjs');
  assert.deepEqual(run.filter((n) => leftOut.includes(n)), [], 'in both lists');
  assert.deepEqual([...run, ...leftOut].filter((n) => !files.includes(n)), [], 'listed, but there is no such file');
});

test('a runner that kv2/run.mjs retires is left out, and every other one it registers runs, in its order', () => {
  const source = readFileSync(new URL('./kv2/run.mjs', import.meta.url), 'utf8');
  const registered = /^const RUNNERS = \{(.+)\};$/m.exec(source)[1].split(',').map((n) => n.trim());
  const retired = [.../^const RETIRED = \{$([^]*?)^\};$/m.exec(source)[1].matchAll(/^ {2}(\w+):/gm)].map((m) => m[1]);
  assert.ok(retired.length > 0 && registered.length > retired.length, 'both lists were read');
  assert.deepEqual(API.run, registered.filter((n) => !retired.includes(n)));
});

test('every left-out proof has its reason, and one name means one proof', () => {
  for (const [name, reason] of Object.entries({ ...API.leftOut, ...WEB.leftOut })) assert.ok(reason.length > 20, `${name}: ${reason}`);
  const run = [...API.run, ...WEB.run.map((p) => p.split(' ')[0])];
  assert.equal(new Set(run).size, run.length);
  assert.deepEqual(WEB.run.filter((p) => p.split(' ')[0] in WEB.leftOut), []);
});

test('the night on one stack: the API proofs, then the browser proofs, all of them whatever fails, and one that proved nothing has failed', () => {
  const STACK = fakeStack({
    pnk: ['[10:00:00] KV2 runners: pnk: 3/4', 1],
    kl: ['[10:00:00] KV2 runners: kl: 0/0', 0],
    kla6: ['[10:00:00] KV2 runners: ', 0],
    mcs: ['[10:00:00] SKIPPED kv2-mcs MCS.9 - needs a Development API\n[10:00:01] KV2 runners: mcs: 5/5', 0],
  });
  const file = join(work, 'night.json');
  const { status, out } = nightly(['run', file, fakeWeb('night-web')], { STACK });
  assert.equal(status, 1, out);
  const got = byName(read(file));
  assert.deepEqual(read(file).map((r) => `${r.kind} ${r.name}`), [...API_FIRST.map((n) => `api ${n}`), ...THEN_BROWSER.map((n) => `browser ${n}`)]);
  assert.deepEqual(Object.values(got).filter((r) => !r.ok).map((r) => r.name), ['pnk', 'kl', 'kla6']);
  // One stack for all of them, and it is asked in that order.
  const asked = [...out.matchAll(/^asked: (prove|walk) --name nightly (?:kv2:|\S+night-web )([\w-]+)/gm)].map((m) => `${m[1]} ${m[2]}`);
  assert.deepEqual(asked, [...API_FIRST.map((n) => `prove ${n}`), ...THEN_BROWSER.map((n) => `walk ${n}`)]);
  assert.match(got.kl.why, /0 steps/);
  assert.match(got.kla6.why, /how many steps/);
  assert.equal(got.mcs.steps, 5);
  assert.deepEqual(got.mcs.skipped, ['SKIPPED kv2-mcs MCS.9 - needs a Development API']);
});

test('the browser proofs: 0 steps is no pass, a refusal says why, and of the proofs in neither list only a kitchen one is a failure', () => {
  const web = fakeWeb('web', ['knever', 'r2w6']);
  const STACK = fakeStack({
    kbuy: ['[10:00:00] kbuy: 0 steps, 0 failures', 0],
    kh: ['all is well', 0],
    kline: ['[stack] ERROR: kline goes to the dev database by its port or container', 1],
  });
  const file = join(work, 'web.json');
  const { status, out } = nightly(['run', file, web], { STACK });
  assert.equal(status, 1, out);
  const got = byName(read(file));
  assert.deepEqual(Object.values(got).filter((r) => !r.ok).map((r) => r.name), ['knever', 'kbuy', 'kh', 'kline']);
  assert.match(got.kbuy.why, /0 steps/);
  assert.match(got.kh.why, /how many steps/);
  assert.match(got.kline.why, /goes to the dev database/);
  assert.match(got.knever.why, /neither list/);
  assert.equal(got.klist.steps, 7);
  assert.equal(Object.keys(got).length, API_FIRST.length + WEB.run.length + 1);
  // One proof at a time, each with a folder of its own for its pictures.
  assert.match(out, /asked: walk --name nightly \S+web klist \S+shots\/klist\n/);
});

test('the plan is one job, the API proofs and then the browser proofs, and refuses to break a proof that does not run', () => {
  const plan = nightly(['plan']);
  assert.equal(plan.status, 0, plan.out);
  assert.equal(/^One job, in this order: (.+)$/m.exec(plan.out)?.[1], [...API_FIRST, ...THEN_BROWSER].join(' '));
  assert.doesNotMatch(plan.out, /groups=/);
  assert.equal(nightly(['plan', 'kpo']).status, 0);
  for (const name of ['nope', 'k5', 'kw2', 'constructor']) {
    const { status, out } = nightly(['plan', name]);
    assert.notEqual(status, 0, name);
    assert.match(out, /does not run/);
  }
});

test('breaking a browser proof on purpose: it does its work and still fails, and a proof that imports it does not', () => {
  const web = join(work, 'broken-web');
  mkdirSync(join(web, 'e2e', 'cloud'), { recursive: true });
  const at = (name) => join(web, 'e2e', 'cloud', `${name}.mjs`);
  writeFileSync(at('kpo'), "import { log } from 'node:console';\nexport const one = 1;\nlog('kpo: 3 steps, 0 failures');\nif (process.argv[1].endsWith('kpo.mjs')) process.exit(0);\n");
  writeFileSync(at('kout'), "import { one } from './kpo.mjs';\nconsole.log(`kout: ${one} steps, 0 failures`);\n");
  const { status, out } = nightly(['break', 'kpo', work, web]);
  assert.equal(status, 0, out);
  const node = (name) => spawnSync(process.execPath, [at(name)], { encoding: 'utf8' });
  const kpo = node('kpo');
  assert.equal(kpo.status, 1);
  assert.match(kpo.stdout, /3 steps[^]*broken on purpose/);
  assert.equal(node('kout').status, 0);
});

test('breaking an API proof on purpose: that runner fails, and the others run', () => {
  const kv2 = join(work, 'broken-api', 'scripts', 'kproof', 'kv2');
  mkdirSync(kv2, { recursive: true });
  const file = join(kv2, 'run.mjs');
  copyFileSync(new URL('./kv2/run.mjs', import.meta.url), file);
  // What run.mjs imports is faked: every runner passes with one proof, and there is no API and no database.
  const fake = 'export default async () => [{ id: 1, pass: true }];\n';
  for (const [, name] of readFileSync(file, 'utf8').matchAll(/from '\.\/(\w+)\.mjs'/g)) writeFileSync(join(kv2, `${name}.mjs`), fake);
  mkdirSync(join(kv2, '..', 'proofs'));
  writeFileSync(join(kv2, '..', 'proofs', 'lib.mjs'), 'export const adminToken = async () => null;\nexport const log = console.log;\n');
  writeFileSync(join(kv2, '..', 'check-readiness-lock.mjs'), '');
  const runner = (name) => spawnSync(process.execPath, [file, name], { encoding: 'utf8' });
  assert.equal(runner('kro').status, 0, runner('kro').stderr);
  const { status, out } = nightly(['break', 'kro', join(work, 'broken-api')]);
  assert.equal(status, 0, out);
  assert.equal(runner('kro').status, 1);
  assert.match(runner('kro').stdout, /FAILED kro[^]*broken on purpose/);
  assert.equal(runner('krp').status, 0);
});

test('the report names every failed proof with a link to its log, and one that never ran has failed too', () => {
  const dir = join(work, 'results');
  mkdirSync(dir);
  const env = { RUN_URL: 'https://example.test/run/1', STARTED: String(Math.floor(Date.now() / 1000) - 3720), API_SHA: 'a1', WEB_SHA: 'b2' };
  const passed = (kind, name) => ({ kind, name, ok: true, why: null, steps: 4, seconds: 9, skipped: [], log: `${name}.txt` });
  const write = (results) => writeFileSync(join(dir, 'nightly-result.json'), JSON.stringify({ url: 'https://example.test/job/7', results }));
  const night = [...API_FIRST.map((n) => passed('api', n)), ...THEN_BROWSER.map((n) => passed('browser', n))];
  write(night);
  const report = () => {
    const { status, out } = nightly(['report', dir, join(work, 'summary.md'), join(work, 'issue.md')], env);
    assert.equal(status, 0, out);
    return { failed: /^failed=(\d+)$/m.exec(out)[1], summary: readFileSync(join(work, 'summary.md'), 'utf8'), issue: readFileSync(join(work, 'issue.md'), 'utf8') };
  };

  const good = report();
  assert.equal(good.failed, '0');
  assert.match(good.summary, /1 h 2 min/);
  assert.match(good.issue, /^All 34 nightly proofs passed\.$/m);
  assert.match(good.summary, /^## Nightly proofs: all 34 passed$/m);
  for (const [name, reason] of Object.entries({ ...API.leftOut, ...WEB.leftOut })) assert.ok(good.summary.includes(`\`${name}\``) && good.summary.includes(reason), name);

  write(night.slice(0, -1).map((r) => (r.name === 'kpo' ? { ...r, ok: false, why: 'it failed @someone <b>' } : r)));
  const bad = report();
  assert.equal(bad.failed, '2');
  assert.match(bad.issue, /^2 of 34 nightly proofs failed:$/m);
  assert.match(bad.summary, /^## Nightly proofs: 2 of 34 failed$/m);
  assert.match(bad.issue, /`kpo`[^\n]*https:\/\/example\.test\/job\/7\)[^\n]*`kpo\.txt` of the artifact `proof-logs`/);
  assert.match(bad.issue, /`loanwin` \(browser\): did not run[^\n]*https:\/\/example\.test\/job\/7/);
  assert.match(bad.issue, /https:\/\/example\.test\/run\/1/);
  assert.doesNotMatch(bad.issue, /@someone|<b>|`klist`/);

  // The job never started, so there is no file: every proof of the night is named, the API ones first.
  rmSync(join(dir, 'nightly-result.json'));
  const none = report();
  assert.equal(none.failed, '34');
  assert.deepEqual([...none.issue.matchAll(/^- `([\w-]+)` \((\w+)\): did not run/gm)].map((m) => `${m[2]} ${m[1]}`), [...API_FIRST.map((n) => `api ${n}`), ...THEN_BROWSER.map((n) => `browser ${n}`)]);
});
