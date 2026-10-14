// KX: adds error-message entries to both resx files from a UTF-8 JSON file (the H4 rule: Arabic never travels through
// a shell argument). The file maps each code to { "ar": "...", "en": "..." }. An existing code is left alone (reported),
// so a re-run is a no-op. Line endings follow the file (CRLF).
//
//   node scripts/kproof/resx-add.mjs <entries.json>
import { readFileSync, writeFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const dir = join(root, 'src', 'BuildingBlocks.Web', 'Localization');
const entries = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

for (const [file, lang] of [['ErrorMessages.resx', 'ar'], ['ErrorMessages.en.resx', 'en']]) {
  const path = join(dir, file);
  let text = readFileSync(path, 'utf8');
  const eol = text.includes('\r\n') ? '\r\n' : '\n';
  let added = 0;
  for (const [code, values] of Object.entries(entries)) {
    if (text.includes(`<data name="${code}"`)) { console.log(`${file}: ${code} exists - left alone`); continue; }
    if (!values[lang]) throw new Error(`${code}: no ${lang} text`);
    const block = `  <data name="${code}" xml:space="preserve">${eol}    <value>${esc(values[lang])}</value>${eol}  </data>${eol}`;
    text = text.replace(/<\/root>\s*$/, `${block}</root>${eol}`);
    added++;
  }
  writeFileSync(path, text, 'utf8');
  console.log(`${file}: ${added} added`);
}
