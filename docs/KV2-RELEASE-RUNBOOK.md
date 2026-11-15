# Kitchen V2 + Inventory V3 — release runbook

Kitchen V2 (`kitchen-v2`) is built on Inventory V3 (`inv-v3`). They ship in **one release**, together with the two web branches.
Both API branches carry a migration that deletes data (`INV3_P1_Reset` deletes every `inv` row and drops `inv_legacy`; `KV2Reset`
deletes every transactional `kit` row). Master stays untouched until step 4.

## Steps, in order

1. **All four branches are ready.** `inv-v3` and `kitchen-v2` (API), and both web branches, each reviewed and green on its own
   proofs. `kitchen-v2` already contains `inv-v3` (checked at KZ: `git merge-base --is-ancestor origin/inv-v3 origin/kitchen-v2`).
2. **Take a `pg_dump` of production** (custom format, the whole database) and copy it off the server. This dump is the only
   rollback: every KV2 / INV3 migration is forward-only (`Down()` refuses or is not supported).
   ```bash
   pg_dump -Fc -h <host> -U <owner> -d <db> -f ams-pre-kv2-$(date +%F).dump
   ```
3. **Count the kitchen rows in production** and keep the numbers with the dump (they are what `KV2Reset` deletes):
   ```bash
   psql -h <host> -U <owner> -d <db> -f deploy/migrate/kv2-counts.sql
   ```
   (`deploy/migrate/kv2-counts.sql` lists every `kit` table with its row count; `docs/kv2-baseline/counts.txt` is the dev copy.)
4. **Merge everything to master together** - `inv-v3`, `kitchen-v2` and both web branches, in one go, so CI builds one image set.
5. **Set `AMS_ALLOW_DATA_RESET=1` for that one deploy only.** `deploy/migrate/run.sh` refuses to apply `INV3_P1_Reset` or `KV2Reset`
   without it (V1 guard). Put it in `/opt/ams/.env` for this deploy, run the deploy, then **remove it** from `.env` before the next one.

## Drill (done)

Steps 2-5 were rehearsed on a stand-in database at `origin/master` with data (PROGRESS `## KW2-FU`): `run.sh` refused without
`AMS_ALLOW_DATA_RESET`, applied 10 migrations with it, re-ran clean without it; kitchens, seasons and meals survived; the
`kitchen-v2` API ran the kitchen chain proofs on it as `ams_app`. Repeat it on a restored copy of the real step-2 dump before the
deploy - the drill used test data, not production's.

## After the deploy

- `deploy/migrate/checks.sh` (the counts in `deploy/migrate/expect.env`): catalog **213**; Admin 213, KitchenManager 63, Cook 27.
- Every kitchen route the web used before KV2 answers **410** with `replacedBy` (`KitchenGoneEndpoints.Gone`, listed in
  `docs/KV2-RUN-REPORT.md`).
- Re-enter kitchen data from scratch: kitchens, staff, seasons, season sponsors and meal headers survive `KV2Reset`; recipes
  (versions), plans, requests, lines and stock do not. Each kitchen needs a kitchen store warehouse (`Warehouses.KitchenId`,
  `RequireReceiving` on) before its first material request.

## Rollback

Restore the step-2 dump (`pg_restore --clean --if-exists`) and deploy the previous image tag. There is no partial rollback.
