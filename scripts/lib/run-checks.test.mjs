// The runner behind `node scripts/check.mjs`, seen from outside: small lists of fake checks, what it prints and how it ends.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, test } from 'node:test';

const RUNNER = new URL('./run-checks.mjs', import.meta.url).href;
const work = mkdtempSync(join(tmpdir(), 'run-checks-'));
after(() => rmSync(work, { recursive: true, force: true }));

/** A fake check: a Node one-liner. */
const fake = (name, code, more = {}) => ({ name, run: ['node', '-e', code], ...more });
const ok = (name, more) => fake(name, `console.log('${name} ran')`, more);
const bad = (name, more) => fake(name, `console.log('${name} ran'); process.exit(3)`, more);

function run(checks) {
  const file = join(work, 'list.mjs');
  writeFileSync(file, `import { runChecks } from ${JSON.stringify(RUNNER)};\nawait runChecks(${JSON.stringify(checks)});\n`);
  const { status, stdout, stderr } = spawnSync(process.execPath, [file], { encoding: 'utf8' });
  return { status, out: stdout + stderr, last: stdout.trim().split('\n').at(-1) };
}

test('every check passes: it says so and ends well', () => {
  const { status, out, last } = run({ light: [ok('a')], heavy: [ok('b')] });
  assert.equal(status, 0, out);
  assert.match(out, /a ran[^]*b ran/);
  assert.equal(last, 'All 2 checks passed.');
});

test('after a failure the others still run, and the end names every one that failed', () => {
  const { status, out, last } = run({ light: [bad('a'), ok('b')], heavy: [bad('c'), ok('d')] });
  assert.equal(status, 1);
  for (const name of ['a', 'b', 'c', 'd']) assert.match(out, new RegExp(`${name} ran`));
  assert.equal(last, '2 of 4 checks failed: a, c');
});

test('the light checks run side by side, the heavy ones one after another', () => {
  const log = join(work, 'log.txt');
  const stamp = (name) => fake(name, `const fs = require('fs'); const log = ${JSON.stringify(log)}; fs.appendFileSync(log, '+${name} '); setTimeout(() => fs.appendFileSync(log, '-${name} '), 1500)`);
  const { status, out } = run({ light: [stamp('a'), stamp('b')], heavy: [stamp('c'), stamp('d')] });
  assert.equal(status, 0, out);
  const events = readFileSync(log, 'utf8').trim().split(' ');
  assert.deepEqual(events.slice(0, 2).sort(), ['+a', '+b']);
  assert.deepEqual(events.slice(4), ['+c', '-c', '+d', '-d']);
});

test('a check that needs a failed one does not run, and counts as failed', () => {
  const { status, out, last } = run({ light: [], heavy: [bad('build'), ok('tests', { needs: 'build' }), ok('format')] });
  assert.equal(status, 1);
  assert.doesNotMatch(out, /tests ran/);
  assert.match(out, /not run[^\n]*tests[^\n]*build/);
  assert.match(out, /format ran/);
  assert.equal(last, '2 of 3 checks failed: build, tests');
});

test('a command that does not exist is a failure, at the side and in order', () => {
  const ghost = (name) => ({ name, run: ['no-such-command-here'] });
  const { status, last } = run({ light: [ghost('a')], heavy: [ghost('b'), ok('c')] });
  assert.equal(status, 1);
  assert.equal(last, '2 of 3 checks failed: a, b');
});

test('it says what only CI runs', () => {
  assert.match(run({ light: [ok('a')], heavy: [], ciOnly: ['the image'] }).out, /Only CI runs: the image/);
});
