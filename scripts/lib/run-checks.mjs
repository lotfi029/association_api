// The runner behind `node scripts/check.mjs` (association_docs#165). The same file stands in association_api and
// association_web: change both.
import { spawn } from 'node:child_process';

/** Resolves to what went wrong, or to null. */
function start([command, ...args], stdio, onOutput) {
  return new Promise((resolve) => {
    const child = spawn(command === 'node' ? process.execPath : command, args, { stdio });
    child.stdout?.on('data', onOutput);
    child.stderr?.on('data', onOutput);
    child.on('error', (error) => resolve(`could not start: ${error.message}`));
    child.on('close', (code, signal) => resolve(code === 0 ? null : `ended with ${signal ?? code}`));
  });
}

// GitHub folds each check's output under its name.
const inCi = process.env.GITHUB_ACTIONS === 'true';
const open = (name) => console.log(inCi ? `::group::${name}` : `\n=== ${name}`);
const close = (failure) => {
  if (failure) console.log(failure);
  if (inCi) console.log('::endgroup::');
};

async function timed(check, work) {
  const began = Date.now();
  const failure = await work();
  return { name: check.name, state: failure ? 'FAILED' : 'ok', time: `${((Date.now() - began) / 1000).toFixed(1)}s` };
}

/** Beside the others, so its output is kept and printed whole. */
const runLight = (check) =>
  timed(check, async () => {
    const output = [];
    const failure = await start(check.run, ['ignore', 'pipe', 'pipe'], (part) => output.push(part));
    open(check.name);
    process.stdout.write(Buffer.concat(output));
    close(failure);
    return failure;
  });

const runHeavy = (check) =>
  timed(check, async () => {
    open(check.name);
    const failure = await start(check.run, ['ignore', 'inherit', 'inherit']);
    close(failure);
    return failure;
  });

/**
 * Runs every check, whatever fails: the light ones side by side, then the heavy ones one after another, because each of
 * those fills the computer. Names the ones that failed and sets the exit code. A check is `{ name, run: [command, ...args] }`;
 * a heavy one with `needs` (a heavy check before it) does not run when that one failed, and counts as failed.
 */
export async function runChecks({ light, heavy, ciOnly = [] }) {
  if (process.platform === 'win32' && !process.env.MSYSTEM && [...light, ...heavy].some((c) => c.run[0] === 'bash')) {
    console.error('Run this from Git Bash: elsewhere on Windows `bash` is another Linux (WSL).');
    process.exitCode = 1;
    return;
  }

  // Named first: a check that hangs is one of these that never prints its own part.
  if (light.length > 0) console.log(`Side by side: ${light.map((c) => c.name).join(', ')}`);
  const results = await Promise.all(light.map(runLight));
  for (const check of heavy) {
    const missing = results.find((r) => r.name === check.needs && r.state !== 'ok');
    results.push(missing ? { name: check.name, state: 'not run', time: `needs ${missing.name}` } : await runHeavy(check));
  }

  console.log('');
  for (const r of results) console.log(`${r.state.padEnd(8)}${r.name} (${r.time})`);
  if (ciOnly.length > 0) console.log(`\nOnly CI runs: ${ciOnly.join('; ')}.`);

  const failed = results.filter((r) => r.state !== 'ok').map((r) => r.name);
  console.log(failed.length === 0 ? `\nAll ${results.length} checks passed.` : `\n${failed.length} of ${results.length} checks failed: ${failed.join(', ')}`);
  process.exitCode = failed.length === 0 ? 0 : 1;
}
