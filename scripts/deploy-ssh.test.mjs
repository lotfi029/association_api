// The deploy over ssh is run as the workflow runs it, with a stand-in `ssh` on PATH that plays one written answer for each try and writes down
// what it was asked. `sleep` is a stand-in too: it writes down the pause and does not wait. No test needs the network.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, join } from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const SCRIPT = fileURLToPath(new URL('deploy-ssh.sh', import.meta.url));
const SHA = '0123456789abcdef0123456789abcdef01234567';
const HOST = 'vps.example.test';
const root = mkdtempSync(join(tmpdir(), 'deploy-ssh-'));
after(() => rmSync(root, { recursive: true, force: true }));

const bin = join(root, 'bin');
mkdirSync(bin);
const command = (name, text) => {
  writeFileSync(join(bin, name), `#!/usr/bin/env bash\n${text}`);
  chmodSync(join(bin, name), 0o755);
};
command('ssh', 'n=1; while [ -e "$PLAY/asked-$n" ]; do n=$((n + 1)); done\nprintf "%s\\n" "$@" > "$PLAY/asked-$n"\nsource "$PLAY/answer-$n"\n');
command('sleep', 'echo "$*" >> "$PLAY/pauses"\n');

let plays = 0;
/** Runs the script; try 1 gets the first of `answers`, and so on. `onSaid` hears the output as it comes. */
async function deploy(answers, { env = {}, onSaid = () => {} } = {}) {
  const play = join(root, `play-${++plays}`);
  mkdirSync(play);
  answers.forEach((answer, i) => writeFileSync(join(play, `answer-${i + 1}`), answer));
  const child = spawn('bash', [SCRIPT, 'web', SHA], {
    env: { ...process.env, PATH: `${bin}${delimiter}${process.env.PATH}`, HOME: '/home/runner', PLAY: play, VPS_HOST: HOST, ...env },
  });
  let said = '';
  for (const stream of [child.stdout, child.stderr]) stream.setEncoding('utf8').on('data', (text) => onSaid((said += text), play));
  const status = await new Promise((resolve) => child.on('close', resolve));
  const lines = (file) => (existsSync(join(play, file)) ? readFileSync(join(play, file), 'utf8').trimEnd().split('\n') : []);
  const asked = [];
  while (existsSync(join(play, `asked-${asked.length + 1}`))) asked.push(lines(`asked-${asked.length + 1}`));
  return { status, said, asked, pauses: lines('pauses') };
}

/** An answer: the server's log lines, then the exit code. */
const server = (code, ...lines) => [...lines.map((line) => `echo '[10:00:00] ${line}'`), `exit ${code}`, ''].join('\n');
const LOCK = 'waiting for the deploy lock';
const DONE = server(0, LOCK, '1/6 pull', '2/6 db + pre-migration dump', '3/6 migrate', '4/6 api', '5/6 web + backup', '6/6 checks', 'deployed');

test('ssh is asked exactly what the workflow asked before, with the command as one argument', async () => {
  const { status, said, asked, pauses } = await deploy([DONE]);
  assert.equal(status, 0, said);
  assert.deepEqual(asked, [[
    '-i', '/home/runner/.ssh/deploy_key', '-o', 'IdentitiesOnly=yes', '-o', 'StrictHostKeyChecking=yes', '-o', 'ServerAliveInterval=30',
    `deploy@${HOST}`, `web ${SHA}`,
  ]]);
  assert.deepEqual(pauses, []);
});

const TIMED_OUT = `echo 'ssh: connect to host ${HOST} port 22: Connection timed out' >&2\nexit 255\n`;

test('the connection timed out: it says why, waits and tries again, and the second try deploys', async () => {
  const { status, said, asked, pauses } = await deploy([TIMED_OUT, DONE]);
  assert.equal(status, 0, said);
  assert.equal(asked.length, 2);
  assert.deepEqual(asked[1], asked[0]);
  assert.deepEqual(pauses, ['30']);
  assert.match(said, /Connection timed out\n[^]*the connection to the server was never made[^\n]*trying again in 30 s[^]*\] deployed\n/);
});

test('three timeouts: it gives up after the third, with 255, having waited 30 s and then 60 s', async () => {
  const { status, said, asked, pauses } = await deploy([TIMED_OUT, TIMED_OUT, TIMED_OUT, DONE]);
  assert.equal(status, 255, said);
  assert.equal(asked.length, 3);
  assert.deepEqual(pauses, ['30', '60']);
  assert.match(said, /not trying again[^\n]*3 tries/);
});

test('the pauses can be set from outside', async () => {
  const { pauses } = await deploy([TIMED_OUT, TIMED_OUT, DONE], { env: { DEPLOY_SSH_PAUSE_1: '1', DEPLOY_SSH_PAUSE_2: '2' } });
  assert.deepEqual(pauses, ['1', '2']);
});

const NOT_FOUND = server(1, LOCK, 'deploying api=a web=b (was api=a web=c)', '1/6 pull', 'failed to copy: httpReadSeeker: failed open: content at https://ghcr.io/v2/x not found');

test('the pull did not find the image: tried again, and the second try deploys', async () => {
  const { status, said, asked, pauses } = await deploy([NOT_FOUND, DONE]);
  assert.equal(status, 0, said);
  assert.equal(asked.length, 2);
  assert.deepEqual(pauses, ['30']);
  assert.match(said, /not found\n[^]*the server failed while pulling the images[^\n]*trying again in 30 s[^]*\] deployed\n/);
});

/** One try only, the same exit code, no pause, and the log says why. */
async function once(answer, code, why) {
  const { status, said, asked, pauses } = await deploy([answer, DONE]);
  assert.equal(status, code, said);
  assert.equal(asked.length, 1);
  assert.deepEqual(pauses, []);
  assert.match(said, new RegExp(`not trying again: [^\\n]*${why}[^\\n]*exit code ${code}`));
}

const LOST = `echo 'client_loop: send disconnect: Broken pipe' >&2\nexit 255\n`;

test('the connection was lost after the server spoke, even during the pull: tried once', () =>
  once(server(0, LOCK, '1/6 pull').replace('exit 0\n', LOST), 255, 'may still be working'));

test('the server failed at 3/6: tried once', () =>
  once(server(1, LOCK, '1/6 pull', '2/6 db + pre-migration dump', '3/6 migrate', 'ERROR: migrate failed'), 1, 'past the pull'));

test('the ssh here was stopped during the pull (143): tried once, because the server may go on', () =>
  once(server(143, LOCK, '1/6 pull'), 143, 'may still be working'));

for (const [what, answer, code, why] of [
  ['the server refused the sha', server(1, 'ERROR: bad sha'), 1, 'refused before the pull'],
  ['another deploy held the lock', server(1, LOCK, 'ERROR: another deploy has held the lock for 30 minutes'), 1, 'refused before the pull'],
  ['the host key is not the known one', `echo 'Host key verification failed.' >&2\nexit 255\n`, 255, 'ssh reached the server'],
  ['the server did not take the key', `echo 'deploy@${HOST}: Permission denied (publickey).' >&2\nexit 255\n`, 255, 'ssh reached the server'],
]) test(`${what}: tried once`, () => once(answer, code, why));

test('the output passes through while the server is still working, both streams of it', async () => {
  // The server goes on only after its first two lines were seen here; without that it gives up with 9.
  const waits = `echo 'to stdout'\necho 'to stderr' >&2\nfor i in {1..500}; do [ -e "$PLAY/seen" ] && break; command -p sleep 0.02; done\n[ -e "$PLAY/seen" ] || exit 9\necho 'the end'\nexit 0\n`;
  const { status, said } = await deploy([waits], {
    onSaid: (text, play) => {
      if (text.includes('to stdout\n') && text.includes('to stderr\n')) writeFileSync(join(play, 'seen'), '');
    },
  });
  assert.equal(status, 0, said);
  assert.equal(said, 'to stdout\nto stderr\nthe end\n');
});

test('its own lines never name the server, and without VPS_HOST ssh is not asked', async () => {
  const { said } = await deploy([TIMED_OUT, NOT_FOUND, TIMED_OUT]);
  const own = said.split('\n').filter((line) => line.startsWith('deploy-ssh: '));
  assert.equal(own.length, 3);
  assert.ok(own.every((line) => !line.includes(HOST)), said);
  const none = await deploy([DONE], { env: { VPS_HOST: '' } });
  assert.notEqual(none.status, 0);
  assert.match(none.said, /VPS_HOST: is not set/);
  assert.deepEqual(none.asked, []);
});
