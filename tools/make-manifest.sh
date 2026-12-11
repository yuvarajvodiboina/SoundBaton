#!/bin/bash
# Writes latest.json (version + SHA-256 of each download) and latest.json.sig next to the files.
#   tools/make-manifest.sh <version> <dir with SoundBaton.exe and SoundBaton-mac.zip>
# Needs RELEASE_SIGNING_KEY (see tools/release-sign.swift). The apps download latest.json from
# the newest GitHub release, check its signature, then check each file's SHA-256 before installing.
set -euo pipefail
VERSION="$1"; DIR="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }
# The .NET major version SoundBaton.exe runs on (from the project file). A PC without that runtime
# is told to install it instead of getting an update that can't start.
DOTNET="$(sed -n 's/.*<TargetFramework>net\([0-9]*\)\..*/\1/p' "$HERE/../windows/SoundBaton.csproj")"
[ -n "$DOTNET" ] || { echo "couldn't read the .NET version from SoundBaton.csproj" >&2; exit 1; }
cat > "$DIR/latest.json" <<JSON
{
  "version": "$VERSION",
  "windows": { "file": "SoundBaton.exe", "sha256": "$(sha "$DIR/SoundBaton.exe")", "dotnet": $DOTNET },
  "mac": { "file": "SoundBaton-mac.zip", "sha256": "$(sha "$DIR/SoundBaton-mac.zip")" }
}
JSON
swift "$HERE/release-sign.swift" sign "$DIR/latest.json" > "$DIR/latest.json.sig"
echo "wrote $DIR/latest.json and latest.json.sig"
