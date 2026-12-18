// API-POLISH (R-2): the resx coverage rule, checked by reading the source (no database, no API).
//
// Rule (CLAUDE.md B3 / LEAVE-2): every fixed-text Error.Code a module declares - Error.<factory>("Code", "fixed text") -
// has an entry in BOTH src/BuildingBlocks.Web/Localization/ErrorMessages.resx (Arabic, the neutral culture) and
// ErrorMessages.en.resx. A parameterized code - its description an interpolated $"..." string - is exempt: a fixed
// resx string would drop the real values (the LEAVE-2 convention). A code with no entry falls back to the English
// Error.Description, so an Arabic caller gets English.
//
// Usage: node scripts/kproof/check-resx.mjs [Module...]   (default: every src/Modules/* folder plus every src/BuildingBlocks*
// project; exit 1 on a missing code). Was an ad-hoc scratchpad script (Finance only) until API-POLISH; Kitchen added there;
// PTY close-out (E3): widened to every module and the building blocks (0 missing at the widening).
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const SRC = join(ROOT, 'src');
/** A name → its folder: src/Modules/<name>, else src/<name> (the BuildingBlocks* projects). */
const folderOf = (name) => (statSync(join(SRC, 'Modules', name), { throwIfNoEntry: false })?.isDirectory() ? join(SRC, 'Modules', name) : join(SRC, name));
const MODULES = process.argv.slice(2).length
  ? process.argv.slice(2)
  : [
      ...readdirSync(join(SRC, 'Modules')).filter((n) => statSync(join(SRC, 'Modules', n)).isDirectory()).sort(),
      ...readdirSync(SRC).filter((n) => n.startsWith('BuildingBlocks') && statSync(join(SRC, n)).isDirectory()).sort(),
    ];
const FACTORY = /Error\.(?:BadRequest|NotFound|Conflict|Unauthorized|Forbidden|FromException)\(\s*"([A-Za-z0-9.]+)"\s*,\s*(\$?)"/g;

function* walk(dir) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) {
      if (name !== 'bin' && name !== 'obj' && name !== 'Migrations') yield* walk(p);
    } else if (name.endsWith('.cs')) yield p;
  }
}

const resx = (file) => {
  const names = new Set();
  for (const m of readFileSync(join(ROOT, 'src', 'BuildingBlocks.Web', 'Localization', file), 'utf8').matchAll(/<data name="([^"]+)"/g)) names.add(m[1]);
  return names;
};
const ar = resx('ErrorMessages.resx');
const en = resx('ErrorMessages.en.resx');

let missingTotal = 0;
for (const module of MODULES) {
  const fixed = new Set();
  const exempt = new Set();
  for (const file of walk(folderOf(module))) {
    for (const m of readFileSync(file, 'utf8').matchAll(FACTORY)) (m[2] === '$' ? exempt : fixed).add(m[1]);
  }
  for (const c of exempt) fixed.delete(c);
  const missing = [...fixed].filter((c) => !ar.has(c) || !en.has(c)).sort();
  missingTotal += missing.length;
  console.log(`${module}: ${fixed.size + exempt.size} codes, ${exempt.size} exempt (parameterized${exempt.size ? `: ${[...exempt].sort().join(', ')}` : ''}), `
    + `${missing.length} missing${missing.length ? ` -> ${missing.map((c) => `${c} (${[!ar.has(c) && 'ar', !en.has(c) && 'en'].filter(Boolean).join('+')})`).join(', ')}` : ''}`);
}
process.exit(missingTotal ? 1 : 0);
