#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
./build.sh
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
OUT=tests/PhanKhuc.Tests/bin/Release/net10.0
"$OUT/PhanKhuc.Tests" --coverage --coverage-output-format cobertura --coverage-output coverage.xml | sed "s#$PWD/##g" | tee data/artifacts/test_log.txt
sed "s#$PWD/##g" "$OUT/TestResults/coverage.xml" > data/artifacts/coverage.xml
