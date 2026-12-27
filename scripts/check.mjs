// Every check that CI runs before the images, in one command: `node scripts/check.mjs`. CI runs this file too, so add or
// remove a check here only. On Windows run it from Git Bash.
import { fileURLToPath } from 'node:url';
import { runChecks } from './lib/run-checks.mjs';

process.chdir(fileURLToPath(new URL('..', import.meta.url)));

await runChecks({
  light: [
    { name: 'error texts', run: ['node', 'scripts/kproof/check-resx.mjs'] },
    { name: 'lock order', run: ['node', 'scripts/kproof/check-readiness-lock.mjs'] },
    { name: 'deploy consistency', run: ['bash', 'deploy/check-consistency.sh'] },
    { name: 'secrets', run: ['bash', 'deploy/secret-scan.sh'] },
    { name: 'this command', run: ['node', '--test', 'scripts/lib/run-checks.test.mjs'] },
  ],
  heavy: [
    { name: 'build', run: ['dotnet', 'build', 'Ams.Modular.slnx', '-warnaserror'] },
    { name: 'unit tests', run: ['dotnet', 'test', 'Ams.Modular.slnx', '--no-build'], needs: 'build' },
    // With the domain-throws and nameEn gates.
    { name: 'format', run: ['bash', 'scripts/format-check.sh'] },
  ],
  ciOnly: ['the migration scripts', 'the production images', 'the proofs on test stacks (job `proofs`)'],
});
