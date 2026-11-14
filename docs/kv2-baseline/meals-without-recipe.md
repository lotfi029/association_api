# Meals kept by KV2Reset with no recipe version (K2)

`KV2Reset` keeps every meal header but maps no old recipe: `docs/inv3-baseline/` holds no old product list with codes, so an old
`RecipeIngredients.ProductId` can't be matched to a V3 item. Every kept meal therefore starts with **no recipe version** and can't
be requested until the kitchen manager adds one (`/api/kitchen/meals/{id}/recipe-versions`, K4).

| Database | Meals kept |
|---|---|
| cloud dev `ams_modular` (K2) | 0 |
| production | unknown from the session - the release runbook (KZ) lists them before the deploy: `SELECT "Code", "NameAr" FROM kit."Meals" ORDER BY "Code";` |
