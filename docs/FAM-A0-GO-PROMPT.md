# Claude Code prompt: FAM-A0 go

```
Your revised FAM-A0 plan is approved. Apply M1–M6 from docs/FAM-A0-PLAN-REVIEW-2.md (copy it in with the other
docs), then execute:

M1 This is a cloud container: after the commit, push the session branch only
   (git push -u origin claude/relaxed-gates-rnwsiy). Never push master, never open a PR, never merge.
   Every later FAM session does the same.
M2 In the normalisation, use translate(btrim("NationalId"),'٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹','01234567890123456789'),
   which is exactly 20 characters to 20 with no space. Add the self-check row
   translate('٢٩۰١', ...) = '2901', which must return t.
M3 In PROGRESS, give the local-dev command in both a PowerShell form (Get-Content -Raw ... | docker exec -i ...)
   and a Git Bash/WSL form (< redirection). Confirm the container name from the local compose file, with its
   file and line.
M4 For production, add the scp step, or the ssh pipe form that streams the local file into
   'docker compose ... exec -T db psql ... -f -'. The file never needs to persist on the VPS.
M5 Don't create a new SharedKernel file. Record for A1 that the normaliser is a static
   EgyptianNationalId.Normalize on the existing type.
M6 Quote EgyptianNationalId.TryParse's exact rules in PROGRESS. The SQL "parses" count mirrors them exactly;
   if it is looser, label it "plausible".

Gates unchanged: dotnet build -warnaserror green, and git diff --stat shows only docs/*, PROGRESS.md and
scripts/fam/a0-duplicate-nid.sql. Commit with the session trailer, push the session branch, then STOP.
A1 waits for "go" and for the owner's local and production duplicate results, or for the owner's approval of
the plan §5 default rule.
```
