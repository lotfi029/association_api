# Prompts for Claude Code: complete B1 / M0, then finish the web (M1–M8)

**The plan is already saved in both repos, so no copying is needed.**

| Repo | Plan | Review | Prototype |
|---|---|---|---|
| `D:\Freelance\Association\repos\accosiation_api` | `docs/COMPLETION-PLAN.md` | `docs/B1-M0-IMPLEMENTATION-REVIEW.md` | (not needed) |
| `D:\Freelance\Association\repos\association_web` | `docs/COMPLETION-PLAN.md` | `docs/B1-M0-IMPLEMENTATION-REVIEW.md` | `design/association-prototype.html` (v3.1) |

`docs/COMPLETION-PLAN.md` is the **single source of truth** for this work:
- §1–2: API B1.1 and the merge;
- §3: M0.1;
- §4: the one-session checkpoint rules;
- §5: M1–M8, with the rules, session table and prototype → route map;
- §6: risks.

Claude Code reads it from the repo it is working in. If anything in a prompt below differs from the plan file, the plan file wins. Commit the plan file together with the first commit of each repo's session (B1.1 in the API, M0.1 in the web).

Use them in this order: **A** (API, B1.1) → the owner merges `web-support-b1` → **B** (web: M0.1 → M8, one Claude Code session).

---

## Prompt A: API repo (`accosiation_api`), session B1.1

You are on branch `web-support-b1` (HEAD `13cbf1a`). **The plan for this session is `docs/COMPLETION-PLAN.md` in this repo** (§1–2). Before any change, read:
- `docs/B1-M0-IMPLEMENTATION-REVIEW.md` (R3, R6–R9);
- `docs/COMPLETION-PLAN.md` §1–2;
- `CLAUDE.md`.

Implement **B1.1-1 … B1.1-5** from the plan table, exactly as written:
1. **`AssignRoleHandler`:** if `employee.SecurityStamp is null`, return 409 `Employee.AccessNotGranted`, with ar and en resx entries. An employee whose access was revoked still accepts roles.
2. **Operate scope per item:** add `ScopeItem.CanOperate`, true when `CanOperateAll` or when the caller keeps or staffs that item. One extra read; no pragma.
3. **Localisation audit:** trigger one fixed-text 4xx per module with `Accept-Language: ar`, add any missing ar resx entries, and put a before/after table in PROGRESS.md.
4. **Background job:** run with background loops on and one expired meal batch for 10 minutes, and show exactly one `Expired` write-off with no crash. If it crashes, **stop and report** the stack trace.
5. **UTF-8 test data:** add the rule to CLAUDE.md, and repair the `????` names through `PUT` requests. **Never delete anything.**

**Proofs** (live request, response and psql, quoted in PROGRESS.md):
- the proof column of each row;
- build with `-warnaserror` and `format --verify-no-changes` clean;
- catalog 153, every role count unchanged, zero new AMS0002 pragmas.

**Finish:**
- Commit `web-support B1.1: assign-role 409, per-item operate scope, ar resx audit`.
- Run the full tests and a fresh-database bring-up on `ams_modular_fresh`, then drop it.
- **Stop. Don't push or merge**; the owner opens the PR.
- Report what changed, the proofs, and anything that disagreed with the plan.

---

## Prompt B: web repo (`association_web`), one session M0.1 → M8

You are on `master` (`51c0b00`, unpushed). The API is `master` after the owner merged `web-support-b1` (B1 + B1.1). Run it on `:5280` and `ng serve` through the proxy. Your job in **this session** is to **finish the web client**: M0.1, then M1, M2, …, M8, in that order. **The plan is `docs/COMPLETION-PLAN.md` in this repo; follow it section by section.**

**Read before any code:**
- `docs/COMPLETION-PLAN.md`, all of it:
  - §3 is M0.1;
  - §4 is the checkpoint rules for this long session;
  - §5 is the M1–M8 rules, session table and prototype → route map;
  - §6 is the risks.
- `docs/B1-M0-IMPLEMENTATION-REVIEW.md`.
- `docs/WEB-MODULES-PLAN.md` §3 (architecture).
- `../accosiation_api/CLAUDE.md` (every module section), plus each module's `*Contracts.cs`, `*Permissions.cs` and `Infrastructure/Endpoints/*.cs`. **Read every endpoint, DTO and permission string verbatim from source; never guess.**
- `design/association-prototype.html` **v3.1**: the implementation target. Open it in a browser; the persona select is the role test matrix.

**Step 1: M0.1.** Implement §3 rows M0.1-1 … M0.1-10 exactly. The key one is the change-password re-login: `ChangePassword.cs` bumps the stamp and revokes all refresh tokens. Also remove the `ScopeStore` retry, make the caches inactive-aware, chunk lookups at 200, handle `canOperate`, and drop HR `dash`.

**Step 2: M1 → M8.** One sub-session per row of §5.2, in order. For each sub-session:
1. Write the `data/<module>/` clients for exactly the endpoints its pages use.
2. Build each page and drawer from its prototype view (§5.3–5.5), following all 11 rules in §5.1: double guards plus `canOperate`, scope from the header, `?open=<id>` drawers, `ReferenceStore` names, badges, the staleness notice, UTF-8 KPROOF test data, no deletes.
3. Run the exit proofs in §5.2 **live in a browser** against the API. Record the request, the response and what the screen showed. Anything only reasoned about is labelled as such.
4. **Gate:**
   - `ng lint` and `ng build --configuration production` are clean;
   - responsive sweep at 1440, 1100, 768 and 390 px of every page built;
   - `/employees`, `/leaves` and `/roles` still work;
   - prototype screenshot pairs at 1440 and 390 px, with each difference either fixed or given a reason.
5. Add a `## Mx` entry to PROGRESS.md with a route coverage table (called / not called, with the reason) and a **Blocked** list.
6. Commit `Mx: <scope>`. Don't push.
7. If the context is long, `/compact` **after** the commit, then re-read `docs/COMPLETION-PLAN.md` §4–§6 and the last PROGRESS entry before the next sub-session.

**The key end-to-end proofs:**
- **M5 → M6:** issue from a request → confirm → the delivery appears in Kitchen → receive it short with a reason.
- **M7:** replay KFIX-1 §1 from the UI (3 × 5 servings across two batches → 4 allocations, A = 0 / B = 31). A second "generate shortage request" click is refused with the server's Arabic message.
- **M8:** a CSV opens in Excel with correct Arabic; walkthroughs for all 6 roles against the prototype persona matrix; a route coverage summary across all modules; the README "Modules" section and run steps.

**Stop rules:**
- If the API disagrees with its source or the plan, or a needed endpoint is missing, don't work around it in the client and don't change the API. Record it under **Blocked**, skip only that screen, and continue.
- Never commit a password or persist a username.
- Never delete data.

**Report at the end of each sub-session:**
- what was built;
- route coverage;
- the live proofs;
- anything blocked.

**At the end of M8:** check the "web is done" definition in §5.2 and list any item not met.
