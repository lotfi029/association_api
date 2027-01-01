// The command line of proofs/run.mjs, for what it refuses before it reaches an API or a database.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const RUN = fileURLToPath(new URL('./run.mjs', import.meta.url));

/** The addresses lead nowhere, so a runner that is not refused fails here too and never touches a dev database. */
function run(...names) {
  const env = {
    ...process.env,
    AMS_KPROOF_DB: 'ams_modular',
    AMS_KPROOF_CONFIRM: 'ams_modular',
    AMS_API_URL: 'http://127.0.0.1:1',
    AMS_PG_CONTAINER: 'no-such-container',
    AMS_PG_PORT: '1',
  };
  const { status, stdout, stderr } = spawnSync(process.execPath, [RUN, ...names], { encoding: 'utf8', env });
  return { status, out: stdout + stderr };
}

test('fin11 is retired whole: asking for it is refused, with the reason (association_docs#319)', () => {
  const { status, out } = run('fin11');
  assert.equal(status, 1, out);
  assert.match(out, /runner fin11 is retired[^\n]*association_docs#319/);
});

test('a run with no names, which takes every known runner, does not start fin11', () => {
  const { status, out } = run('nope');
  assert.equal(status, 1, out);
  const known = /unknown runner nope \(known: ([^)]+)\)/.exec(out)?.[1].split(', ') ?? [];
  assert.ok(known.includes('fin10') && known.includes('fin15'), out);
  assert.ok(!known.includes('fin11'), 'fin11 is still among the known runners');
});
