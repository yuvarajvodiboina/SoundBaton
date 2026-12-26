#!/bin/bash
# Builds and runs the Windows app's tests on any computer with the .NET SDK. The random rounds are
# split in four and run next to the rest. Fails if any part does.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build tests/windows -c Release -v q --nologo
run() { dotnet tests/windows/bin/Release/net10.0/SoundBaton.Tests.dll "$@"; }
pids=()
run --no-chaos & pids+=($!)
for i in 1 2 3 4; do run --chaos "$i/4" & pids+=($!); done
ok=0
for p in "${pids[@]}"; do wait "$p" || ok=1; done
exit $ok
