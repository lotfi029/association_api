// The kitchen proofs of every night (association_docs#167; .github/workflows/nightly.yml runs them): what runs, and what is left
// out with its reason. This is the one place for both; nightly.test.mjs fails when a kv2 runner is in neither list, and the night
// itself fails for a k*.mjs of the web that is in neither.
//
//   node scripts/kproof/nightly.mjs run <group> <results.json> [web checkout]   the proofs of one group, one after another, on the
//                                                                               stack $STACK_NAME (default "nightly"), through $STACK
//   node scripts/kproof/nightly.mjs plan [proof to break]                       the groups, one job each, for the workflow
//   node scripts/kproof/nightly.mjs break <proof> <api checkout> [web checkout] makes that one proof fail, in these checkouts only
//   node scripts/kproof/nightly.mjs report <results folder> <summary.md> <issue.md>
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const PNK = 'retired in kv2/run.mjs: kitchens, seasons and production requests were removed (410); pnk proves the stand-alone line';
const KPW = 'retired in kv2/run.mjs: plans and production runs were removed (410)';
const KXW = 'retired in its own file (Kitchen V2): it only says to run kmenu, kwin and the proof of the page';
const DEV_DB = 'goes to the dev database by its port (5544), so it cannot run on a stack until it reads AMS_PG_PORT';

/** API proofs (scripts/kproof/kv2). Each group of `run` is one job with a stack of its own; inside it the order of kv2/run.mjs. */
export const API = {
  run: {
    'api-1': ['pnk', 'kl', 'kla6', 'mcs', 'klf'],
    'api-2': ['int', 'krp', 'rvw', 'kro'],
  },
  leftOut: {
    k3: PNK, k4: PNK, k5: KPW, k6: PNK, k7: KPW, k8: KPW, k9: KPW, k10: KPW, kfix: KPW,
    kz: PNK, rv: PNK, kw: PNK, kr: PNK, kd: PNK, kn: PNK, koc: PNK, kpw: PNK, kh: PNK, msp: PNK,
    'kh-perf': 'measures a response time and proves nothing; it makes its data through the removed kitchens and production requests (410)',
  },
};

/** Browser proofs (association_web, e2e/cloud): one job, one stack, one after another, because some change shared settings.
 *  "name argument…" gives a proof its own arguments; without any it gets a folder for its pictures, as with `stack.sh walk`. */
export const WEB = {
  run: [
    'kbuy', 'kh', 'kline', 'klist', 'kmb', 'kmd', 'kmenu', 'knew', 'kout', 'kpo', 'kr4', 'krc', 'krep', 'kset', 'kstore', 'kwin',
  ],
  leftOut: {
    kxw: KXW, kxw0: KXW, kxw1: KXW, kxw2: KXW, kxw3: KXW, kxw4: KXW,
    kv2rv: 'needs AMS_KV2RV_ITEM, an item with a Draft document that somebody prepared; no night has one',
    kw2: DEV_DB,
    'kd-review': DEV_DB,
    'pnk-review': DEV_DB,
    klib: 'a library of the other proofs, not a proof',
    'koc-check': 'opens `/kitchen/requests/<id>`, a page that was removed with production requests, and needs a request id',
    'scope-kitchen-accountant': 'a setup step of the cloud container (it scopes the kitchen accountant through the API), not a proof',
  },
};

const BROWSER = 'browser';
const nameOf = (proof) => proof.split(' ')[0];
const lastMatch = (text, pattern) => [...text.matchAll(pattern)].at(-1);

/** The result of a proof that never started: it has failed, and there is no log to open. */
const didNotRun = (kind, name, why) => ({ kind, name, ok: false, why: `did not run: ${why}`, steps: 0, seconds: 0, skipped: [], log: null });

/** What a proof's own output says it did: an exit code of 0 is no pass for a proof that ran 0 steps, or does not say how many. */
function verdict(kind, name, code, output) {
  const refused = lastMatch(output, /^\[stack\] ERROR: (?!a runner failed|a browser proof failed)(.+)$/gm);
  // kv2/run.mjs: "KV2 runners: pnk: 12/12". Proof.finish of the web: "kpo: 12 steps, 0 failures"; a file may hold more than one.
  const counts =
    kind === 'api'
      ? [...output.matchAll(/KV2 runners: (\w+): \d+\/(\d+)/g)].filter((m) => m[1] === name).map((m) => Number(m[2]))
      : [
          ...[...output.matchAll(/: (\d+) steps, \d+ failures/g)].map((m) => Number(m[1])),
          // An older proof (kr4) ends on "kr4: all checks passed" and counts nothing: one step, so that it is not taken for none.
          ...[...output.matchAll(/^\[[\d:]+\] (\w+): all checks passed$/gm)].filter((m) => m[1] === name).map(() => 1),
        ];
  const steps = counts.reduce((a, b) => a + b, 0);
  let why = null;
  if (refused) why = refused[1];
  else if (code !== 0) why = code === 124 ? 'stopped: it took too long' : 'it failed';
  else if (counts.length === 0) why = 'it does not say how many steps it ran, so it proves nothing';
  else if (counts.includes(0)) why = 'it ran 0 steps, so it proves nothing';
  return { ok: why === null, why, steps };
}

/** Runs a command, shows its output as it comes, and gives it back with the exit code. */
function shown(command, args) {
  return new Promise((resolve) => {
    const output = [];
    const child = spawn(command, args, { stdio: ['ignore', 'pipe', 'pipe'] });
    for (const [from, to] of [[child.stdout, process.stdout], [child.stderr, process.stderr]]) {
      from.on('data', (part) => { output.push(part); to.write(part); });
    }
    child.on('error', (error) => resolve({ code: 1, output: `[stack] ERROR: could not start: ${error.message}` }));
    child.on('close', (code) => resolve({ code: code ?? 1, output: Buffer.concat(output).toString('utf8') }));
  });
}

async function run(group, file, web) {
  const kind = group === BROWSER ? BROWSER : 'api';
  const proofs = kind === BROWSER ? WEB.run : API.run[group];
  if (!proofs || !file || (kind === BROWSER && !web)) throw new Error('run <group> <results.json> [web checkout]');
  const stackName = process.env.STACK_NAME || 'nightly';
  const results = [];
  // Written after each proof: a job that is stopped still tells what it had done.
  const add = (result) => {
    results.push(result);
    writeFileSync(file, JSON.stringify({ group, url: process.env.JOB_URL || null, results }, null, 2));
  };
  if (kind === BROWSER) {
    const listed = [...WEB.run.map(nameOf), ...Object.keys(WEB.leftOut)];
    for (const f of readdirSync(join(web, 'e2e', 'cloud')).filter((n) => /^k.*\.mjs$/.test(n) && !listed.includes(n.slice(0, -4)))) {
      add(didNotRun(kind, f.slice(0, -4), 'it is in neither list of scripts/kproof/nightly.mjs'));
    }
  }
  for (const proof of proofs) {
    const name = nameOf(proof);
    let args = ['prove', '--name', stackName, `kv2:${name}`];
    if (kind === BROWSER) {
      const shots = join(homedir(), '.ams-stacks', stackName, 'out', 'shots', name);
      mkdirSync(shots, { recursive: true });
      args = ['walk', '--name', stackName, web, proof === name ? `${name} ${shots}` : proof];
    }
    console.log(`::group::${name}`);
    const began = Date.now();
    // stack.sh stops a browser proof after 15 minutes, and an API proof never.
    const { code, output } = await shown('timeout', ['1800', 'bash', process.env.STACK, ...args]);
    console.log('::endgroup::');
    const seconds = Math.round((Date.now() - began) / 1000);
    const skipped = [...output.matchAll(/^(?:\[[\d:]+\] )?(.*\bskipped\b.*)$/gim)].map((m) => m[1]);
    const result = { kind, name, ...verdict(kind, name, code, output), seconds, skipped, log: kind === BROWSER ? `walk-${name}.txt` : `prove-kv2-${name}.txt` };
    add(result);
    console.log(`${result.ok ? 'ok    ' : 'FAILED'} ${name}: ${result.why ?? `${result.steps} steps`}, ${seconds}s`);
  }
  const failed = results.filter((r) => !r.ok).map((r) => r.name);
  console.log(failed.length ? `${failed.length} of ${results.length} failed: ${failed.join(', ')}` : `All ${results.length} passed.`);
  process.exitCode = failed.length ? 1 : 0;
}

const apiProofs = Object.values(API.run).flat();
const webProofs = WEB.run.map(nameOf);

function plan(broken) {
  if (broken && !apiProofs.includes(broken) && !webProofs.includes(broken)) {
    throw new Error(`the proof to break, ${JSON.stringify(broken)}, does not run at night; these do: ${[...apiProofs, ...webProofs].join(' ')}`);
  }
  console.log(`groups=${JSON.stringify([...Object.keys(API.run), BROWSER])}`);
}

/** To show that a failure is reported: changes a checkout on a machine that is thrown away, and nothing that is pushed. */
function breakProof(name, api, web) {
  plan(name);
  if (apiProofs.includes(name)) {
    const file = join(api, 'scripts', 'kproof', 'kv2', 'run.mjs');
    const source = readFileSync(file, 'utf8');
    const call = 'await RUNNERS[n](admin)';
    if (source.split(call).length !== 2) throw new Error(`${file}: no single "${call}" to break`);
    writeFileSync(file, source.replace(call, `n === '${name}' ? [{ id: 'BREAK', pass: false, error: 'broken on purpose' }] : ${call}`));
  } else {
    if (!web) return console.log(`${name} is a browser proof: nothing to break in this job`);
    const file = join(web, 'e2e', 'cloud', `${name}.mjs`);
    // It does its work first, so there are pictures to open. Only when it is the one started: another proof may import it.
    const line = `if (process.argv[1]?.endsWith('/${name}.mjs')) process.on('exit', () => { console.log('broken on purpose'); process.exitCode = 1; });\n`;
    writeFileSync(file, line + readFileSync(file, 'utf8'));
  }
  console.log(`${name} is broken on purpose, in this checkout only`);
}

/** Text of a proof's output, harmless in Markdown: no mention, no HTML, no table or code mark, one short line. */
const plain = (text) => String(text).replace(/[`|<>@[\]\\]|\p{Cc}/gu, ' ').slice(0, 200).trim();
const duration = (s) => (s >= 3600 ? `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min` : `${Math.floor(s / 60)} min ${s % 60} s`);

function report(folder, summaryFile, issueFile) {
  const { RUN_URL, STARTED, API_SHA, WEB_SHA, BREAK } = process.env;
  const files = existsSync(folder) ? readdirSync(folder).filter((f) => f.endsWith('.json')) : [];
  const groups = files.map((f) => JSON.parse(readFileSync(join(folder, f), 'utf8')));
  const all = groups.flatMap((g) => g.results.map((r) => ({ ...r, group: g.group, url: g.url || RUN_URL })));
  // A job that stopped early, or never started, says nothing about the proofs it did not reach.
  for (const [group, names] of [...Object.entries(API.run), [BROWSER, webProofs]]) {
    for (const name of names.filter((n) => !all.some((r) => r.group === group && r.name === n))) {
      const url = groups.find((g) => g.group === group)?.url || RUN_URL;
      all.push({ ...didNotRun(group === BROWSER ? BROWSER : 'api', name, `the job ${group} ended before it`), group, url });
    }
  }
  const failed = all.filter((r) => !r.ok);
  const failures = failed.map((r) => {
    const where = r.log ? `, in it \`${r.log}\` of the artifact \`proof-logs-${r.group}\`` : '';
    return `- \`${r.name}\` (${r.kind}): ${plain(r.why)} ([log](${r.url})${where})`;
  });
  const facts = [
    `[The run](${RUN_URL}), [its logs and pictures](${RUN_URL}#artifacts): ${STARTED ? duration(Math.floor(Date.now() / 1000) - Number(STARTED)) : 'an unknown time'} from start to report.`,
    `association_api \`${API_SHA || '?'}\`, association_web \`${WEB_SHA || '?'}\`.`,
    ...(BREAK ? [`The proof \`${plain(BREAK)}\` was broken on purpose (input \`break\`).`] : []),
  ];
  const skipped = all.flatMap((r) => r.skipped.slice(0, 10).map((line) => `- \`${r.name}\`: ${plain(line)}`));
  writeFileSync(issueFile, [failed.length ? `${failed.length} of ${all.length} kitchen proofs failed:` : `All ${all.length} kitchen proofs passed.`, '', ...failures, '', ...facts, ''].join('\n'));
  writeFileSync(summaryFile, [
    `## Kitchen proofs: ${failed.length ? `${failed.length} of ${all.length} failed` : `all ${all.length} passed`}`, '', ...failures, '', ...facts, '',
    '### What ran', '', '| Proof | Kind | Result | Steps | Time |', '|---|---|---|---|---|',
    ...all.map((r) => `| \`${r.name}\` | ${r.kind} | ${r.ok ? 'passed' : '**failed**'} | ${r.steps} | ${duration(r.seconds)} |`), '',
    '### What was left out', '', ...[['api', API], [BROWSER, WEB]].flatMap(([kind, list]) => Object.entries(list.leftOut).map(([name, why]) => `- \`${name}\` (${kind}): ${why}`)), '',
    ...(skipped.length ? ['### Left out inside a proof that ran', '', ...skipped, ''] : []),
  ].join('\n'));
  console.log(`failed=${failed.length}`);
}

const COMMANDS = { plan, run, break: breakProof, report };
if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [command, ...args] = process.argv.slice(2);
  if (!Object.hasOwn(COMMANDS, command ?? '')) throw new Error(`nightly.mjs ${Object.keys(COMMANDS).join(' | ')}`);
  await COMMANDS[command](...args);
}
