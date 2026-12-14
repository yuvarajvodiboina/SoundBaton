# SoundBaton

Share one pair of AirPods between your Mac and your Windows PC, the way they already move between
your iPhone and Mac.

**Rule:** whichever computer starts playing sound last gets the AirPods. It never takes them while
the other computer is playing on them; it offers a one-click switch instead.

![SoundBaton on the Mac](design/mac-overview.png)

## Features

- **Automatic switching** between Mac and PC, plus **Send to Mac / Send to PC** and a shortcut
  (⌃⌥A on the Mac, Ctrl+Alt+A on Windows).
- **Keep AirPods on** one computer (a lock that both apps share).
- **iPhone calls:** when your iPhone rings, the AirPods are let go so the iPhone can take them, and
  come back afterwards (needs **Calls from iPhone** on the Mac).
- **Battery** for left, right and case on both computers (the one without the AirPods shows what
  the other last read); low-battery notices.
- **Pauses** what was playing when the AirPods move away, so it doesn't carry on through the speakers.
- **Ignored apps:** emulators and virtual machines never trigger a switch; add your own.
- On Windows, your **own headset** (USB or wired) is left alone, never taken over or muted.
- The two computers talk over **Bluetooth or Wi-Fi** (Automatic tries Bluetooth first).
- **Signed self-updates** from this repository's releases.

| Switching | Windows PC |
|---|---|
| ![Switching settings](design/mac-switching.png) | ![Linked PC](design/mac-pc.png) |

## Install

Download the latest release:

| | File | Needs |
|---|---|---|
| Windows | `SoundBaton-Setup.exe` | Windows 10 (1809) or 11, x64. Nothing else to install: .NET is built in |
| Mac | `SoundBaton.dmg` | macOS 26 or later |

**Windows:** run `SoundBaton-Setup.exe`. It installs SoundBaton for your user (no admin), adds a
Start menu entry, and lists it in Settings › Apps for uninstalling. If SmartScreen says "Windows
protected your PC", choose **More info › Run anyway** (the release isn't code-signed yet).

**Mac:** open `SoundBaton.dmg` and drag SoundBaton onto Applications. The first time, macOS may
refuse to open it because it isn't notarized: open it once, then go to **System Settings › Privacy
& Security** and choose **Open Anyway**.

(`SoundBaton.exe` and `SoundBaton-mac.zip` in each release are what the apps download to update
themselves; they work for a manual install too.)

Then follow the setup on both computers: pair the AirPods with each one, and link the PC to the Mac
by confirming the same 6-digit code on both screens.

**[Read the user guide](docs/USER-GUIDE.md)** for setup step by step, everyday use, every setting,
troubleshooting and uninstalling.

## How it works

- **Mac:** a menu bar app (Swift, SwiftUI, IOBluetooth, CoreAudio). It watches which apps play
  sound and connects the AirPods when this Mac starts playing.
- **Windows:** a tray app (.NET 10, WPF). It measures each app's audio level, connects the AirPods
  through the Windows Bluetooth audio stack and reads their battery from Bluetooth LE broadcasts.
- **The link:** the PC connects to the Mac over Bluetooth LE (GATT) or the local network (UDP
  discovery on 47820, TCP 47821). Linking uses a 6-digit code; every message after that is encrypted
  and authenticated with a key only the two computers have. See [SECURITY.md](SECURITY.md).

## Build from source

```bash
# Windows (works on Windows, or on a Mac with the .NET 10 SDK)
dotnet publish windows/SoundBaton.csproj -c Release -r win-x64 -o dist/windows   # one .exe with .NET inside

# Mac (Xcode 26 command line tools)
ALLOW_ADHOC=1 ./mac/build.sh        # output: dist/mac/SoundBaton.app
```

Installers: `tools/make-dmg.sh dist/mac/SoundBaton.app dist/SoundBaton.dmg` on a Mac (with
`pip install dmgbuild==1.6.5` for the drag-to-Applications layout), and on
Windows with [Inno Setup 6](https://jrsoftware.org/isinfo.php):
`iscc /DSourceExe=<path to SoundBaton.exe> installer\windows\SoundBaton.iss` (writes
`out\SoundBaton-Setup.exe`). CI builds both on every push.

Tests (link crypto checked against shared reference values, so the two apps stay compatible;
local-network check; release signature check). CI runs both on every push and before every release:

```bash
dotnet run --project tests/windows   # any OS with the .NET 10 SDK
tests/mac/run.sh                     # Mac
```

Local builds don't update themselves. Releases are built by GitHub Actions; see
[docs/RELEASING.md](docs/RELEASING.md).

## Files

| | Settings | Log |
|---|---|---|
| Windows | `%APPDATA%\SoundBaton\settings.json` | `%APPDATA%\SoundBaton\log.txt` |
| Mac | `defaults read local.soundbaton.mac` | `~/Library/Logs/SoundBaton.log` |

Both apps have **Save diagnostics** (Help & about on Windows, About on the Mac): a zip on your
Desktop with the log and settings, link keys removed, to attach to an issue. The log contains your
device names, so read it before sharing.

User guide: [soundbaton.com/guide](https://soundbaton.com/guide/). Help: open an issue, or email
yvodiboina@gmail.com.

## License

[MIT](LICENSE) © 2026 CodeHorizon

AirPods, Mac and macOS are trademarks of Apple Inc. Windows is a trademark of Microsoft
Corporation. SoundBaton is an independent project, not affiliated with or endorsed by either.
