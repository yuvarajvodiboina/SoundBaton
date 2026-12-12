#!/bin/bash
# Packs SoundBaton.app into a disk image people open and drag to Applications.
#   tools/make-dmg.sh <path to SoundBaton.app> <output .dmg>
# The zip next to it in a release stays: the app's self-updater downloads that, not the image.
set -euo pipefail
APP="$1"; OUT="$2"
[ -d "$APP" ] || { echo "no app at $APP" >&2; exit 1; }
STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
ditto "$APP" "$STAGE/SoundBaton.app"
ln -s /Applications "$STAGE/Applications"
rm -f "$OUT"
hdiutil create -quiet -volname "SoundBaton" -srcfolder "$STAGE" -fs HFS+ -format UDZO -imagekey zlib-level=9 -ov "$OUT"
hdiutil verify -quiet "$OUT"
echo "wrote $OUT"
