#!/usr/bin/env bash
# api.sh: runs this checkout's built API against the throwaway database. Sign-in lasts four hours: a long proof outlives the
# default 15 minutes.
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"
export JwtSettings__ExpiryMinutes=240
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=$AMS_API_URL
export Serilog__MinimumLevel__Default=Warning Serilog__MinimumLevel__Override__Microsoft=Warning
export Logging__LogLevel__Default=Warning Logging__LogLevel__Microsoft=Warning
cd "$ROOT/src/Api"
exec dotnet run --no-build --no-launch-profile > "$AMS_PROOF_OUT/api.log" 2>&1
