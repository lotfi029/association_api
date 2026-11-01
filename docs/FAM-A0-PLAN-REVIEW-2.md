# Review 2: FAM-A0 revised plan

**Verdict: approve, with six small corrections.** All of R1–R8 are folded in correctly, and these additions are good:
- §1b lists every place that creates a beneficiary, and correctly notes that the web e2e files can't share an API commit;
- the R6 reference graph shows no cycle, so the event declarations stay with the consumer;
- the blocker table gives the real status values;
- the delete snapshot shape is quoted.

None of the corrections below changes the scope.

| # | Correction | Severity |
|---|---|---|
| **M1** | Push the session branch, or the work can be lost | Medium |
| **M2** | The `translate()` call: the from-list and to-list must both be exactly 20 characters, with no space | Medium |
| **M3** | The local-dev command doesn't work in PowerShell | Medium |
| **M4** | The production command assumes the SQL file is already on the VPS | Low |
| **M5** | Don't add a new SharedKernel file without the owner's OK. SharedKernel is frozen. | Low |
| **M6** | The "parses" count must mirror `EgyptianNationalId.TryParse` exactly, and quote its rules | Low |

## M1 — push the session branch

`claude/relaxed-gates-rnwsiy` runs in a **cloud** container, and that container is reclaimed when it sits idle. A commit that is never pushed is lost along with it.

- **Push the session branch only:** `git push -u origin claude/relaxed-gates-rnwsiy`.
- **Don't** push master, open a PR, or merge.
- Every later FAM session does the same.

This replaces "No push" for the session branch only.

## M2 — `translate()` lengths

The plan writes the to-list as `'0…9 0…9'`. If that space is literal, every Persian digit maps to the wrong character. Use exactly:

```sql
translate(btrim("NationalId"), '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789')
```

That is 20 characters → 20 characters. Add a self-check row to the script:

```sql
SELECT translate('٢٩۰١', '٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹','01234567890123456789') = '2901';
```

It must return `t`.

## M3 — local dev on Windows

PowerShell doesn't support `<` input redirection, so the command as written fails. Give the owner both forms:

```powershell
# PowerShell
Get-Content -Raw scripts\fam\a0-duplicate-nid.sql | docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -v ON_ERROR_STOP=1 -f -
```
```bash
# Git Bash / WSL
docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -v ON_ERROR_STOP=1 -f - < scripts/fam/a0-duplicate-nid.sql
```

Also confirm the container name `ams-modular-postgres` from the repo's local compose file, and quote that file and line.

## M4 — getting the file onto the VPS

Add the copy step before the production command:

```bash
scp scripts/fam/a0-duplicate-nid.sql <user>@<vps>:/opt/ams/
```

Alternatively, run it without copying anything by piping the local file over ssh:

```bash
ssh <user>@<vps> 'cd /opt/ams && docker compose -f compose.prod.yml --env-file .env exec -T db psql -U postgres -d ams_modular -v ON_ERROR_STOP=1 -f -' < scripts/fam/a0-duplicate-nid.sql
```

This doesn't need credentials beyond the owner's own SSH access.

## M5 — where the normaliser lives

SharedKernel was "frozen at ~9 files", and an earlier plan had to get the owner's OK to add a single file to it. **Add `Normalize` as a static method on the existing `EgyptianNationalId` type** instead of creating a new `NationalIdNormalizer` file. That keeps the same single rule without unfreezing SharedKernel. Record this choice for A1.

## M6 — the "parses" count

The SQL mirror must apply **exactly** the rules that `EgyptianNationalId.TryParse` applies: century digit, date, and any governorate-code or check-digit rule. Otherwise the cloud "parses" count disagrees with what A1's C# cross-check finds.

- Quote `TryParse`'s rules from its source in PROGRESS.
- State that the SQL mirrors them.
- If the SQL is deliberately looser, label the count "plausible", not "parses".

---

Everything else stands as written: §1–§8, the gates, and committing only `docs/*`, PROGRESS and the one SQL script. **STOP** after the push. A1 waits for "go" and for the owner's duplicate results, or for the owner's approval of the §5 default rule.
