# BS release checklist (API PR #30 + web BS-W0b … W6)

**What this release drops.** These are the beneficiary-adjacent schema pieces:
- the Needs table;
- the 18 English-name columns;
- `ben.Beneficiaries.CaseTypeId`, after it is copied to `ben.BeneficiaryCaseTypes`;
- `inv.Distributions.EntitlementOverrideReason`;
- `inv.DistributionItems.NeedId`;
- `fin.SponsorSettings.OverpaymentPolicy`.

The owner approved these drops, but they can't be undone without the backup below. Follow the steps in order, and don't skip
the backup.

## 1. Before migrating (production)

Run these from `/opt/ams` (see `docs/DEPLOY-HOSTINGER.md`). `deploy.sh` takes its own `pg_dump` before it migrates; take this
one by hand anyway, **before** starting the deploy, and keep a copy off the server.

1. **Full backup:**

   ```bash
   docker compose -f compose.prod.yml exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' \
     > backups/pre-bs-$(date +%Y%m%d_%H%M).dump
   ```

2. **The English beneficiary names the release drops.** Run the three commands below and quote the row count from the
   count query and from `wc -l` (which includes the header line, so it is one more):

   ```bash
   docker compose -f compose.prod.yml exec -T db sh -c \
     'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "\copy (SELECT \"Id\", \"BeneficiaryNumber\", \"FullNameEn\" FROM ben.\"Beneficiaries\" ORDER BY \"Id\") TO STDOUT WITH CSV HEADER"' \
     > backups/beneficiaries_fullnameen_$(date +%Y%m%d).csv
   docker compose -f compose.prod.yml exec -T db sh -c \
     'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SELECT count(*) FROM ben.\"Beneficiaries\""'
   wc -l backups/beneficiaries_fullnameen_*.csv
   ```

3. **Note the global grace days.** BS-A9's migration turns 7 into 0, but only where the value is still 7:

   ```bash
   docker compose -f compose.prod.yml exec -T db sh -c \
     'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SELECT \"Value\" FROM fin.\"Settings\" WHERE \"Key\" = '"'"'Finance.SponsorshipGraceDays'"'"'"'
   ```

## 2. Deploy together (R1)

1. **API and web ship together.** This API PR deploys at the same time as:
   - web **BS-W0b**, which stops reading and sending English names;
   - web **BS-W1 … W6**: Needs removed, case types and priority, attachments, delete, sponsorships, and the sponsorship
     dashboard and reports.
2. **BS-W0b may go out first**, but never after the API.
3. **Run `./deploy.sh <api-sha> <web-sha>`.** It applies the migrations (`deploy/migrate`, one transaction per context, in
   order), starts the API and runs `checks.sh`.
4. **Smoke test:**
   - `/health/ready`;
   - the beneficiary list;
   - the sponsorship dashboard;
   - one report CSV: its dates read `dd/MM/yyyy`.

## 3. After the merge (dev only)

1. **Drop the dev snapshot.** It was never in a migration and never on production:

   ```sql
   DROP SCHEMA bs_snap CASCADE;
   ```

2. **Delete the dev scratchpad copies:**
   - `ams_modular_pre_bs.dump`, `ams_modular_pre_a1b.dump`, `ams_modular_pre_a2.dump`, `ams_modular_pre_a3.dump`,
     `ams_modular_pre_a5.dump` and `ams_modular_pre_a9.dump`;
   - `beneficiaries_fullnameen_backup.csv`.
3. **Keep the production backup and CSV** from section 1, under the association's own retention rule.
