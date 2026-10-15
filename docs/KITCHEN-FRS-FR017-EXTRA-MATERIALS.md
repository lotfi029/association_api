# FR-017: Extra Materials on a Production Request

**Document:** an addition to *Functional Requirements: Kitchen, Inventory, Procurement & Accounting Integration*
**Date:** 2026-10-14
**Prototype:** the «مواد إضافية على الطلب» section is on the production request file and on the production and consumption screen of the clickable prototype (`kitchen-frs-prototype.html`).

## Objective

Kitchen users can ask Inventory for an **extra** material that a production request needs on top of its recipe. The extra can be:

- **a material outside the recipe**, for example spices, lemon, ghee, or packaging boxes;
- **more of an ingredient the recipe already has**, for example extra rice or chicken.

The extra stays linked to its production request. It goes through the same availability, issue, procurement, approval, and audit flow as recipe materials, and its quantity and cost are counted against that production.

---

## FR-017: Supplementary (Extra) Material Request

* **FR-017.1:** Authorized kitchen users can create an extra material request linked to an existing production request whose status is not Completed or Cancelled.
* **FR-017.2:** Each extra request has:
  * a unique reference number (`KXR_`);
  * the parent production request;
  * **the meal it is for** (FR-017.2a);
  * the material and its unit;
  * the quantity;
  * **a mandatory reason** (FR-017.2b);
  * the requesting user and the date and time;
  * a cost-allocation choice (see FR-017.6).
* **FR-017.2a (Meal link):** Every extra must name one meal of the current production request. The meal list contains only the meals of that request:
  * if the request has one meal, it is selected automatically;
  * if it has several, the user must choose one, and nothing is pre-selected.

  The extra's quantity, cost, consumption line, variance and reports are tied to that meal. The cost-per-meal effect uses that meal's servings, not the request's total servings.
* **FR-017.2b (Mandatory reason):** The request cannot be submitted without:
  * a reason category, chosen with no default: taste change at the sponsor's request, more beneficiaries than planned, recipe shortfall, packaging, or other;
  * a written explanation.

  The reason and explanation are shown to approvers, printed on the issue and procurement lines, kept in the audit log, and reported by meal and by reason.
* **FR-017.3:** The material may be outside the recipe, or an increase to a recipe ingredient. Increases are shown separately from the recipe quantity, and the recipe itself is not changed.
* **FR-017.4:** The system runs the same available-to-issue check as FR-002 for each extra line. It splits the line into an inventory issue quantity and a procurement quantity using the FR-003 rules:
  * no zero-quantity issue line is created;
  * nothing is duplicated against open requests or purchase orders.
* **FR-017.5:** The system shows the estimated value of the extra and its effect on the cost per meal before the request is submitted.
* **FR-017.6:** The user chooses how the extra is charged:
  * **charged to this production:** it is included in the production cost and the cost per meal;
  * **charged to general kitchen expense:** it goes to the kitchen cost center and stays out of the cost per meal.
* **FR-017.7:** Approval:
  * extras at or below the configured value limit (default 300 EGP) are approved within the kitchen manager's authority;
  * extras above the limit, or above a configured percentage of the request's planned material cost, need finance-manager approval and go through FR-013.
* **FR-017.8:** Once approved, the issue part is added to the production request's inventory issue request as a line marked **Extra**. The procurement part is added to a procurement request linked to the same production request (FR-005).
* **FR-017.9:** In the production record (FR-009), each approved extra appears as its own consumption line marked **Extra**:
  * its planned quantity is the approved extra quantity;
  * actual consumption, returns, the variance threshold and the variance reason all apply to it, as they do to recipe lines.
* **FR-017.10:** Production cost is calculated per meal, and shows these separately:
  * the cost of recipe materials;
  * the cost of extras charged to the production;
  * extras charged to general kitchen expense, outside the cost per meal.
* **FR-017.11:** A production request cannot be completed while one of its extras is still pending approval or still has quantity waiting to be bought, unless an authorized waiver is approved.
* **FR-017.12:** Unused extra quantities are returned to stock with a return document linked to the extra request and the production request (FR-004.11).
* **FR-017.13:** Rejecting an extra requires a reason. A rejected extra stays in the history and does not change stock or cost.
* **FR-017.14:** The production request file lists all extras with their status, issue and purchase split, value, and charging choice. The quantity reconciliation table (FR-016.9) includes them as separate lines.
* **FR-017.15:** Reports show the extras per production request, meal, sponsor, and period, broken down by reason and charging choice. Material extras that recur for the same meal are flagged as a suggestion to update its recipe.

## Business rules

* **BR-017:** An extra is always linked to exactly one production request and to exactly one meal within that request. There are no free-standing extras through this flow; general kitchen supplies use a normal material request.
* **BR-018:** Extras never change the recipe. Changing the recipe is a separate, versioned action.
* **BR-019:** Only extras charged to the production go into its cost per meal. Extras charged to general kitchen expense are booked to the kitchen cost center (KIT-01).
* **BR-021:** An extra without a reason category and a written explanation cannot be submitted, approved, issued or bought.
* **BR-020:** Extras use the same budget check (FR-011.6) and the same rules against duplicate procurement (FR-005.10) as the original allocation.

## Acceptance scenario H: extra materials

**Given** production request KPR_000041 is open and the sponsor asks for a stronger taste,
**when** the kitchen manager picks the meal «أرز بالدجاج» from the request's meals, chooses a reason, writes the explanation, and requests 2 kg of mixed spices (value 240 EGP, charged to the production) and 2 kg of ghee (value 520 EGP, 0 available),
**then**:

* the spices are approved immediately and added to issue request KIS_000058 as an **Extra** line;
* the ghee goes to the finance manager for approval;
* once the ghee is approved, its full 2 kg is added to procurement request KPQ_000020;
* both appear as **Extra** lines in the request's reconciliation table;
* the request cannot be completed until the ghee is received and issued.

When the production is recorded, both extras appear as consumption lines under «أرز بالدجاج», and the cost per meal of that meal includes them. The side dish «سلطة خضراء» is unaffected.

Trying to submit without a meal or a reason is blocked, and the missing fields are shown.

## Records and relationships (additions to §6)

14. **Extra Material Request (`KXR_`):** an extra quantity linked to a production request, plus the issue lines, procurement lines, consumption lines and return lines it produces.

## Configuration decisions (additions to §7)

* The value limit and the percentage limit above which an extra needs finance approval.
* Whether a cook may request extras, or only the kitchen manager.
* The default charging choice for each reason category, for example packaging defaults to general kitchen expense.
* After how many repeats an extra is flagged as a suggestion to update the recipe.
