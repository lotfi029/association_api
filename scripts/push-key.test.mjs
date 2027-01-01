// deploy/push-key.sh, run as on the server: beside its own `lib.sh`, on an `.env` of its own. The keys it makes are thrown away with the folder.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createPrivateKey, createPublicKey, sign, verify } from 'node:crypto';
import { chmodSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const SCRIPT = fileURLToPath(new URL('../deploy/push-key.sh', import.meta.url));
const root = mkdtempSync(join(tmpdir(), 'push-key-'));
after(() => rmSync(root, { recursive: true, force: true }));
// Windows keeps no modes, and the script refuses a file that others may read.
const options = { skip: process.platform === 'win32' && 'needs file modes' };

const REST = 'DOMAIN=ams.example.test\nJWT_KEY=abc\nORGANIZATION_NAME=\'a $b\'';
let servers = 0;
/** A server with this `.env`. */
function server(env, mode = 0o600) {
  const dir = mkdtempSync(join(root, `${++servers}-`));
  const file = join(dir, '.env');
  writeFileSync(file, env);
  chmodSync(file, mode);
  return {
    dir,
    file,
    text: () => readFileSync(file, 'utf8'),
    run: (...args) => {
      const { status, stdout, stderr } = spawnSync('bash', [SCRIPT, ...args], { env: { ...process.env, AMS_ENV_FILE: file }, encoding: 'utf8' });
      return { status, said: stdout + stderr };
    },
  };
}
const keys = (text) => ['PUSH_PUBLIC_KEY', 'PUSH_PRIVATE_KEY'].map((name) => {
  const lines = text.split('\n').filter((line) => line.startsWith(`${name}=`));
  assert.equal(lines.length, 1, `${name} stands once`);
  return lines[0].slice(name.length + 1);
});

test('it writes a pair as browsers and the API write one, and the two belong together', options, () => {
  const { run, text, file, dir } = server(`${REST}\nPUSH_PUBLIC_KEY=\nPUSH_PRIVATE_KEY=\n`);
  const { status, said } = run();
  assert.equal(status, 0, said);
  const [publicKey, privateKey] = keys(text());
  const point = Buffer.from(publicKey, 'base64url');
  const d = Buffer.from(privateKey, 'base64url');
  assert.match(publicKey + privateKey, /^[\w-]+$/);
  assert.deepEqual([point.length, point[0], d.length], [65, 4, 32]);

  const jwk = { kty: 'EC', crv: 'P-256', x: point.subarray(1, 33).toString('base64url'), y: point.subarray(33).toString('base64url') };
  const words = Buffer.from('words');
  const signed = sign('sha256', words, createPrivateKey({ key: { ...jwk, d: privateKey }, format: 'jwk' }));
  assert.ok(verify('sha256', words, createPublicKey({ key: jwk, format: 'jwk' }), signed));

  assert.ok(!said.includes(privateKey), 'the private key is not shown');
  assert.equal(statSync(file).mode & 0o777, 0o600);
  assert.deepEqual(readdirSync(dir), ['.env'], 'nothing is left beside it');
});

test('the other lines stay as they are, also in a file with no key lines and no end to its last line', options, () => {
  const { run, text } = server(REST);
  assert.equal(run().status, 0);
  assert.ok(text().startsWith(`${REST}\n`));
  keys(text());
});

test('a key that is there stays, unless it is to be replaced', options, () => {
  const { run, text } = server(`${REST}\n`);
  assert.equal(run().status, 0);
  const first = text();
  const again = run();
  assert.notEqual(again.status, 0);
  assert.match(again.said, /--replace/);
  assert.equal(text(), first);

  assert.equal(run('--replace').status, 0);
  const [before, now] = [keys(first), keys(text())];
  assert.notEqual(now[0], before[0]);
  assert.notEqual(now[1], before[1]);
});

test('half a key counts as a key', options, () => {
  const { run, text } = server(`${REST}\nPUSH_PRIVATE_KEY=abc\n`);
  assert.notEqual(run().status, 0);
  assert.match(text(), /PUSH_PRIVATE_KEY=abc/);
});

// The address is given to the push servers as https://<DOMAIN>, and the API does not start with a wrong one.
for (const domain of ['187.7.69.243', 'a.example.test, www.a.example.test', 'https://a.example.test', ''])
  test(`no key for the address "${domain}"`, options, () => {
    const env = `DOMAIN=${domain}\n`;
    const { run, text } = server(env);
    const { status, said } = run();
    assert.notEqual(status, 0);
    assert.match(said, /DOMAIN/);
    assert.equal(text(), env);
  });

test('an unknown word, and a file that others may read, are refused', options, () => {
  const good = server(`${REST}\n`);
  assert.notEqual(good.run('--help-me').status, 0);
  assert.equal(good.text(), `${REST}\n`);
  const open = server(`${REST}\n`, 0o644);
  assert.match(open.run().said, /chmod 600/);
  assert.equal(open.text(), `${REST}\n`);
});
