#!/bin/bash
# Writes latest.json (version + SHA-256 of each download) and latest.json.sig next to the files.
#   tools/make-manifest.sh <version> <dir with SoundBaton-Setup.exe and SoundBaton-mac.zip>
# Needs RELEASE_SIGNING_KEY (see tools/release-sign.swift). The apps download latest.json from
# the newest GitHub release, check its signature, then check each file's SHA-256 before installing.
set -euo pipefail
VERSION="$1"; DIR="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }
cat > "$DIR/latest.json" <<JSON
{
  "version": "$VERSION",
  "windows": { "file": "SoundBaton-Setup.exe", "sha256": "$(sha "$DIR/SoundBaton-Setup.exe")" },
  "mac": { "file": "SoundBaton-mac.zip", "sha256": "$(sha "$DIR/SoundBaton-mac.zip")" }
}
JSON
swift "$HERE/release-sign.swift" sign "$DIR/latest.json" > "$DIR/latest.json.sig"
# Check the signature against the public key built into both apps, so a wrong RELEASE_SIGNING_KEY
# can't publish an update that every install would refuse.
WIN_KEY="$(sed -n 's/.*PublicKey = "\(.*\)";.*/\1/p' "$HERE/../windows/ReleaseCheck.cs")"
MAC_KEY="$(sed -n 's/.*publicKey = "\(.*\)".*/\1/p' "$HERE/../mac/Updater.swift")"
[ -n "$WIN_KEY" ] && [ "$WIN_KEY" = "$MAC_KEY" ] || { echo "the apps' public keys are missing or differ" >&2; exit 1; }
swift "$HERE/release-sign.swift" verify "$DIR/latest.json" "$DIR/latest.json.sig" "$WIN_KEY" >/dev/null \
  || { echo "latest.json.sig doesn't match the apps' public key: wrong RELEASE_SIGNING_KEY?" >&2; exit 1; }
echo "wrote $DIR/latest.json and latest.json.sig"
