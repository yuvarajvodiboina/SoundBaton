#!/bin/bash
# Builds SoundBaton.app (menu bar app) next to this script.
set -euo pipefail
cd "$(dirname "$0")"
APP=../dist/mac/SoundBaton.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

swiftc -O -swift-version 5 -target "$(uname -m)-apple-macos26.0" \
  -framework Cocoa -framework IOBluetooth -framework CoreAudio -framework ServiceManagement -framework Network -framework CryptoKit -framework Security -framework CoreBluetooth \
  main.swift SoundRuns.swift Link.swift UI.swift LinkBLE.swift Updater.swift -o "$APP/Contents/MacOS/SoundBaton"
cp Resources/AppIcon.icns Resources/MenuIcon.png Resources/earbuds.png "$APP/Contents/Resources/"

cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>local.soundbaton.mac</string>
  <key>CFBundleName</key><string>SoundBaton</string>
  <key>NSHumanReadableCopyright</key><string>© 2026 CodeHorizon</string>
  <key>CFBundleExecutable</key><string>SoundBaton</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>__VERSION__</string>
  <key>CFBundleVersion</key><string>__BUILD__</string>
  <key>SoundBatonUpdateFeed</key><string>__FEED__</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>LSMinimumSystemVersion</key><string>26.0</string>
  <key>LSUIElement</key><true/>
  <key>NSLocalNetworkUsageDescription</key>
  <string>SoundBaton talks to SoundBaton on your Windows PC over your home network, to switch your AirPods between them.</string>
  <key>NSBluetoothAlwaysUsageDescription</key>
  <string>SoundBaton connects your AirPods to this Mac when it starts playing sound.</string>
</dict>
</plist>
PLIST

# Version and update feed: VERSION / BUILD / UPDATE_FEED override the defaults (the release
# workflow sets them; UPDATE_FEED is the GitHub Releases download URL, empty = no self-updating).
VERSION="${VERSION:-2.7.4}"; BUILD="${BUILD:-22}"; UPDATE_FEED="${UPDATE_FEED:-}"
sed -i '' -e "s|__VERSION__|$VERSION|" -e "s|__BUILD__|$BUILD|" -e "s|__FEED__|$UPDATE_FEED|" "$APP/Contents/Info.plist"

# Sign with a fixed local certificate (made once, kept outside this repository) so macOS keeps
# Bluetooth / Local Network permissions across updates. Its keychain password is read from
# SIGNING_PASSWORD or a file next to the keychain; nothing secret lives in the repository.
BUILD_DIR="$HOME/Library/Application Support/SoundBaton-build"
KC="${SIGNING_KEYCHAIN:-$BUILD_DIR/signing.keychain-db}"
PW="${SIGNING_PASSWORD:-$(cat "$BUILD_DIR/signing-password" 2>/dev/null || true)}"
if [ -f "$KC" ] && [ -n "$PW" ] && security unlock-keychain -p "$PW" "$KC" 2>/dev/null; then
  # Releases are signed with "SoundBaton Release Signing" (SIGNING_IDENTITY, from the release workflow).
  NAME="${SIGNING_IDENTITY:-SoundBaton Local Signing}"
  ID=$(security find-identity -p codesigning "$KC" | awk -v n="$NAME" 'index($0, "\"" n "\"") {print $2; exit}')
  [ -n "$ID" ] || { echo "error: no \"$NAME\" certificate in $KC" >&2; exit 1; }
  codesign --force --keychain "$KC" --sign "$ID" "$APP"
else
  # Ad-hoc signing changes the app's identity every build: macOS then asks again for Keychain,
  # Bluetooth and Local Network access. Refuse unless explicitly allowed.
  if [ "${ALLOW_ADHOC:-0}" != "1" ]; then
    echo "error: local signing certificate unavailable; not building ad-hoc (set ALLOW_ADHOC=1 to override)" >&2
    exit 1
  fi
  codesign --force --sign - "$APP"
fi
echo "Built $APP"
