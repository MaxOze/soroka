#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
dotnet run --project Desktop/Looplet.csproj -c Debug -r linux-x64 --no-launch-profile
