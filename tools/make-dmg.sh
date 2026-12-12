#!/bin/bash
# Packs SoundBaton.app into a disk image people open and drag to Applications.
#   tools/make-dmg.sh <path to SoundBaton.app> <output .dmg>
# Uses dmgbuild (pip install dmgbuild==1.6.5) for the window layout in installer/mac/dmg-settings.py:
# the app, an arrow, and Applications. Without dmgbuild it makes a plain image with the same two items.
# The zip next to it in a release stays: the app's self-updater downloads that, not the image.
set -euo pipefail
APP="$1"; OUT="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
[ -d "$APP" ] || { echo "no app at $APP" >&2; exit 1; }
rm -f "$OUT"
if command -v dmgbuild >/dev/null 2>&1; then
  dmgbuild -s "$HERE/../installer/mac/dmg-settings.py" -D app="$APP" \
    -D background="$HERE/../installer/mac/dmg-background.tiff" "SoundBaton" "$OUT" >/dev/null
else
  echo "dmgbuild not found: making a plain disk image" >&2
  STAGE="$(mktemp -d)"
  trap 'rm -rf "$STAGE"' EXIT
  ditto "$APP" "$STAGE/SoundBaton.app"
  ln -s /Applications "$STAGE/Applications"
  hdiutil create -quiet -volname "SoundBaton" -srcfolder "$STAGE" -fs HFS+ -format UDZO -imagekey zlib-level=9 -ov "$OUT"
fi
hdiutil verify -quiet "$OUT"
echo "wrote $OUT"
