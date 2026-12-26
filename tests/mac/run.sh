#!/bin/bash
# Builds and runs the Mac tests (link crypto, local-network check, update checks, link server).
set -euo pipefail
cd "$(dirname "$0")/../.."
OUT="$(mktemp -d)"
trap 'rm -rf "$OUT"' EXIT
swiftc -swift-version 5 -target "$(uname -m)-apple-macos26.0" \
  -framework Cocoa -framework Network -framework CryptoKit -framework Security -framework CoreBluetooth \
  tests/mac/main.swift tests/mac/LinkServerTests.swift tests/mac/SoundRunsTests.swift mac/SoundRuns.swift mac/Link.swift mac/LinkBLE.swift mac/Updater.swift -o "$OUT/tests"
"$OUT/tests" tests/fixtures
