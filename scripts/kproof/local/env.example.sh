# Local proof kit: runs the kproof runners and the web's browser proofs on a throwaway database, on any port, beside the
# dev database. A starting point: the runners themselves still hard-code port 5544 and the dev container; shim.mjs works
# around that and goes away once they read these variables.
#
# 1. Copy this file out of the repo, fill in throwaway values, and point AMS_PROOF_ENV at the copy. Never commit the copy.
# 2. Start a postgres:17 container named $AMS_PG_CONTAINER on 127.0.0.1:$AMS_PG_PORT, create $AMS_KPROOF_DB, and apply
#    deploy/migrate/sql (made by deploy/migrate/build-scripts.sh).
# 3. dotnet build Ams.Modular.slnx, then in the background: bash scripts/kproof/local/api.sh
# 4. API proofs:     bash scripts/kproof/local/prove.sh kro krp
#    Browser proofs: bash scripts/kproof/local/walk.sh <web checkout> 4353 kout kbuy     (after ng build there)
#
# Run browser proofs one after another: some change shared settings, such as the kitchen's default warehouse.
export AMS_PG_CONTAINER=ams-proof-pg
export AMS_PG_PORT=5548
export AMS_API_URL=http://localhost:5293
export AMS_KPROOF_DB=ams_modular
export AMS_KPROOF_CONFIRM=$AMS_KPROOF_DB
export AMS_PROOF_OUT="${TMPDIR:-/tmp}/ams-proof"
AMS_PG_PASSWORD=
export AMS_ADMIN_USER=
export AMS_ADMIN_PASSWORD=
export AMS_SEED_ADMIN_PASSWORD=
export AMS_TEST_PASSWORD=
export JwtSettings__Key=
export ConnectionStrings__DefaultConnection="Host=localhost;Port=$AMS_PG_PORT;Database=$AMS_KPROOF_DB;Username=postgres;Password=$AMS_PG_PASSWORD"
