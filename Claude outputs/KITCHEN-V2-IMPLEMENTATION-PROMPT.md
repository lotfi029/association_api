# Claude Code prompt: Kitchen V2 + Inventory V3 review fixes (API), one session

**Before you paste this:** do the five git commands in the plan's §A.2 by hand, so that `master` is back to `origin/master` and you're on `kitchen-v2`. Then start Claude Code in the repo and paste everything below the line.

---

Implement **Kitchen V2** together with the **Inventory V3 review fixes** in `Ams.Modular` (`association_api`), on branch `kitchen-v2` (= `inv-v3` + a docs commit).

**This is one uninterrupted session.** Do not stop, pause, or ask me anything until phase KZ is finished and pushed. There are no "stop and ask" conditions: every hard case has a default in the plan's **Part E**. Take the default, record it in `docs/KV2-RUN-STATE.md`, and continue. Don't end a turn with a question, and don't ask for confirmation between phases.

## Read first, in this order

1. `docs/KITCHEN-V2-IMPLEMENTATION-PLAN.md`: **the plan you execute**, all of it, especially Part D (phases), Part E (defaults) and Part G (how to run in one session).
2. `CLAUDE.md`:
   - Rules and `## No tests`;
   - the Kitchen section and every Kitchen corrections section;
   - `## INV3`;
   - the Finance F6 corrections (the vendor-receipt events).
3. `PROGRESS.md`: `## INV3` (release gates), `## INV3-P3`, and `## INV3-P7` → "Kitchen follow-up".
4. `docs/KITCHEN-BRD-FULL.md` (v1.4): the business rules (the plan's § numbers point here).
5. `docs/KITCHEN-CODE-REVIEW.md` (F1–F15).
6. `docs/KITCHEN-PROTOTYPE.html`: open it with Playwright when a behaviour is unclear.

If a doc is missing from `docs/`, copy it from `Claude outputs/` in the repo or from `D:\Freelance\Association\docs\`, and commit it in K0.

**Precedence when sources disagree:** BRD v1.4 > this plan > the prototype > the old code. Record the quote of both in the run state.

## Hard rules (these are rules, not reasons to stop)

- **Never push to, merge into, or open a PR against `master`.** Push only `kitchen-v2`.
- **No tests.** Proofs are `scripts/kproof/kv2/*.mjs` runners, quoted in PROGRESS.md. The INV3 runner `node scripts/kproof/inv3/run.mjs` stays green after every phase.
- **Gates every phase:**
  - build `-warnaserror`;
  - `format-check`;
  - `check-resx` (ar + en for every new `Error.Code`);
  - `check-domain-throws`;
  - `check-ledgers`;
  - `check-readiness-lock`.
- **The build is green at the end of every phase.** That's why K2 removes the old features with their tables, maps their routes to 410, and parks Extras with `<Compile Remove>` until K6.
- **Code rules:**
  - handlers return `Result`;
  - domain classes never throw for business reasons;
  - authorization order is 403 → 404 (scope, never 403) → 409;
  - AMS0001 and AMS0002 stay green.
- **The only cross-module write** is `IKitchenStockPosting`, in the kitchen transaction, through `DocumentPosting` / `StockPoster`. Inventory ledger rows are never deleted: a kitchen delete cancels the V3 document.
- **Never rename** a permission string, an event type, its namespace or its assembly. Never remove a shipped event property. Add instead, and mark the old one `[Obsolete]`.
- **Time and text:**
  - server time via `TimeProvider`;
  - the D7 and expiry jobs take an `asOf` date through the Development-only job routes;
  - Arabic-first user text.
- **Migrations** are forward-only. A data reset runs only with `AMS_ALLOW_DATA_RESET=1` (the K0 guard).
- **A proof that fails is fixed in the code.** Never weaken a proof, skip a stock / ledger / money check, or report a failure as a pass.

## Run protocol (plan Part G)

**Order:** K0 → K1 → K2 → K3 → K4 → K5 → K6 → K7 → K8 → K9 → K10 → K11 → KZ. Don't reorder or skip.

**For each phase:**
1. Read its row in Part D and the sections it points to.
2. Explore (use the Explore subagent for wide searches), then implement.
3. Run the gates, the phase's kv2 runner and the INV3 runner. Fix until all are green.
4. PROGRESS.md `## KV2-K<n> — <title> (<date>)`: what changed, decisions, deviations, and the quoted proof lines (no full logs).
5. CLAUDE.md `## KV2`: new rules and corrections.
6. Update `docs/KV2-RUN-STATE.md`: phase done, commit hash, the decisions D-n, and the next action.
7. Commit `KV2-K<n>: <summary>` and push `kitchen-v2`. Then **go straight to the next phase.**

**After a context compaction or a restart:**
1. Read `docs/KV2-RUN-STATE.md`.
2. Run `git log -5` and `git status`.
3. Read the plan row of the current phase.
4. Continue from the recorded next action.

Never redo a committed phase.

**Keep the context lean:** read files in ranges, and don't paste long outputs into your reasoning.

## Acceptance numbers (the kv2 fixture: dates relative to today, quantities as below)

**Seed:**
- Main warehouse: rice 1000 kg @30, chicken 800 kg @120, oil 100 L @70, onion 200 kg @15, lentils 300 kg @45.
- Kitchen store: rice 80, oil 30, onion 100.
- «أرز بالدجاج», per serving: rice 0.15, chicken 0.25, oil 0.02, onion 0.03.
- «شوربة عدس», per serving: lentils 0.08, onion 0.02, oil 0.01.

**Expected results:**
- **Supply split:** a 1,500-serving line with 300 kg of chicken in the main warehouse gives a supply plan of transfer 300 + purchase 75. Receiving 295 with a reason gives line received 295 and a transit loss of 5 × 120.
- **Cost:** runs of 600 + 250 → 850 produced, **36.35** per serving, estimate **36.35**.
- **Closed plan:** a 3,000 plan with 2,000 produced, the day after its end → **Closed**, missed 1,000, reason «انتهت المدة دون تحقيق المخطط».
- **Late production:** a 1,500 plan short at its end → **Closed**. A later run of its line that reaches 1,500 → **Completed**, missed 0.
- **Delete a run:** deleting that run → **Closed** again. The V3 SI is cancelled with reversal rows, and the materials are back in the store and the line.
- **Inventory regression:** the INV3 P3 numbers still hold: 100 @ 20 → … → cancel 127 / 2,624.67.

## Finish

KZ writes and pushes `docs/KV2-RUN-REPORT.md`. It must hold:
- the phases with their commit hashes;
- every decision and deviation;
- V1–V9 and F1–F15, each with how it was closed;
- the regression totals;
- the dead-code grep table;
- the list of kitchen routes answering 410 (input for the kitchen web plan);
- any red warnings from Part E.

Only then end the session. **Do not touch `master`.**
