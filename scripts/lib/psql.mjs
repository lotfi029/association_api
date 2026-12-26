// How a proof script reaches PostgreSQL: the one place that knows the container and the port (association_docs#117).
//
//   AMS_PG_CONTAINER  the container psql runs in, on any platform. Unset: Windows uses ams-modular-postgres
//                     (docker-compose.yml), Linux runs its own psql against localhost.
//   AMS_PG_PORT       the port on localhost (default 5544, docker-compose.yml). Not used by a psql inside a container.
//
// scripts/kproof/stack/stack.sh sets both for its own database. Always this machine: there is no host to set.

import { execFileSync, spawn } from 'node:child_process';

/** A container was named, so psql runs in it whatever the platform. */
export const PG_CONTAINER_SET = Boolean(process.env.AMS_PG_CONTAINER);
export const PG_CONTAINER = process.env.AMS_PG_CONTAINER || 'ams-modular-postgres';
export const PG_PORT = process.env.AMS_PG_PORT || '5544';
if (!/^\d+$/.test(PG_PORT)) throw new Error(`AMS_PG_PORT is not a port: ${PG_PORT}`);

/** The program and its arguments for psql with `args`. `stdin`: the call feeds psql through its input. */
export function psqlCommand(args, { stdin = false } = {}) {
  return PG_CONTAINER_SET || process.platform === 'win32'
    ? ['docker', ['exec', ...(stdin ? ['-i'] : []), PG_CONTAINER, 'psql', ...args]]
    : ['psql', ['-h', 'localhost', '-p', PG_PORT, ...args]];
}

/** Runs psql and returns what it printed. `input`: text for its standard input (`-f -`). */
export function psqlText(args, input) {
  const [file, argv] = psqlCommand(args, { stdin: input !== undefined });
  return execFileSync(file, argv, { encoding: 'utf8', input, env: process.env });
}

/** A psql of its own beside this process, for a proof that holds a lock while it calls the API. */
export function psqlSpawn(args, { stdin = false, ...options } = {}) {
  const [file, argv] = psqlCommand(args, { stdin });
  return spawn(file, argv, { env: process.env, ...options });
}
