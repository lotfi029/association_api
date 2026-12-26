// Points the kproof runners at the throwaway container ($AMS_PG_CONTAINER): they name the dev container, or call a psql that
// must be installed and listen on 5544. Loaded with node --import.
import cp from 'node:child_process';
import { syncBuiltinESMExports } from 'node:module';

const container = process.env.AMS_PG_CONTAINER;
if (!container) throw new Error('AMS_PG_CONTAINER is not set');
const { execFileSync, spawn } = cp;
const { AMS_TEST_PASSWORD: secret } = process.env;

/** The same call, made inside the throwaway container. */
function routed(file, args) {
  if (file === 'docker' && args[0] === 'exec') return [file, args.map((a) => (a === 'ams-modular-postgres' ? container : a))];
  if (file !== 'psql') return [file, args];
  const inside = args.filter((a, i) => !['-h', '-p'].includes(a) && !['-h', '-p'].includes(args[i - 1]));
  return ['docker', ['exec', '-i', container, 'psql', ...inside]];
}

cp.execFileSync = (file, args = [], opts) =>
  file === 'dotnet' && args[0] === 'user-secrets'
    ? JSON.stringify({ AMS_SEED_ADMIN_PASSWORD: secret })
    : execFileSync(...routed(file, args), opts);
cp.spawn = (file, args = [], opts) => spawn(...routed(file, args), opts);
syncBuiltinESMExports();
