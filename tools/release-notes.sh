#!/bin/bash
# Prints the GitHub release notes for a version: its CHANGELOG.md section, then how to install.
#   tools/release-notes.sh 2.7.0 > notes.md
set -euo pipefail
VERSION="$1"
HERE="$(cd "$(dirname "$0")" && pwd)"
notes="$(awk -v v="## $VERSION" '
  index($0, v) == 1 { on = 1; next }
  on && /^## / { exit }
  on { print }' "$HERE/../CHANGELOG.md")"
[ -n "$(echo "$notes" | tr -d '[:space:]')" ] || { echo "CHANGELOG.md has no section for $VERSION" >&2; exit 1; }
echo "$notes"
cat <<'MD'

## Download

| | Download | Needs |
|---|---|---|
| **Mac** | **SoundBaton.dmg** | macOS 26 or later |
| **Windows** | **SoundBaton-Setup.exe** | Windows 10 (1809) or 11, x64 |

Already have SoundBaton? It updates itself within a few hours, or check now: **About › Check for
updates** on the Mac, **Help & about › Updates** on Windows.

Updates use these same two files, installed in the background; `latest.json` tells the apps about
them. (This release also carries `SoundBaton-mac.zip`, one last time, so Macs on 2.7.2 or older can
update.)

## Installing on the Mac for the first time

SoundBaton isn't signed with a paid Apple developer ID, so macOS asks you to confirm it once.

1. Open **SoundBaton.dmg** and drag **SoundBaton** onto **Applications**.
2. Open SoundBaton from Applications. macOS says it can't verify the app: click **Done**
   (not Move to Trash).
3. Open **System Settings › Privacy & Security**, scroll down to **Security**, and click
   **Open Anyway** next to "SoundBaton was blocked". Confirm with your password, then click **Open**.
4. Allow what SoundBaton asks for: **Bluetooth** (to connect the AirPods), **Local Network** (to talk to
   your PC) and, optionally, **Accessibility** (to press Play/Pause for apps that don't pause otherwise).

You only do this once. Updates install by themselves and keep these permissions.

## Installing on Windows

Run **SoundBaton-Setup.exe**. If SmartScreen says "Windows protected your PC", click
**More info › Run anyway**. It installs for your user (no admin needed).

Then link the two: open SoundBaton on both computers and confirm the same 6-digit code on both.
The [user guide](https://github.com/yuvarajvodiboina/SoundBaton/blob/main/docs/USER-GUIDE.md) covers
setup, every setting and troubleshooting.
MD
