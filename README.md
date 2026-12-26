# SoundBaton

Share one pair of AirPods between your Mac and your Windows PC, the way they already move between
your iPhone and Mac.

**Rule:** whichever computer starts playing sound last gets the AirPods, and the other one pauses.

![SoundBaton on the Mac](design/mac-overview.png)

## Features

- **Automatic switching** between Mac and PC, plus **Send to Mac / Send to PC** and a shortcut
  (⌃⌥A on the Mac, Ctrl+Alt+A on Windows).
- **Quick:** a switch takes 1–2 seconds, either way.
- **Ignores message dings,** and never takes the AirPods out of a call on the other computer.
- **Keep AirPods on** one computer (a lock that both apps share).
- **iPhone calls:** when your iPhone rings, the AirPods are let go so the iPhone can take them, and
  come back afterwards (needs **Calls from iPhone** on the Mac).
- **Battery** for left, right and case on both computers (the one without the AirPods shows what
  the other last read); low-battery notices.
- **Pauses** what was playing when the AirPods move away, so it doesn't carry on through the speakers.
- **Ignored apps:** emulators and virtual machines never trigger a switch; add your own.
- **Only touches the AirPods.** On Windows, the PC's sound moves to them only when they're in your ears; your speakers, monitor and other headsets are never muted or changed.
- The two computers talk over **Bluetooth or Wi-Fi** (Automatic tries Bluetooth first).
- **Signed self-updates** from this repository's releases.

| Switching | Windows PC |
|---|---|
| ![Switching settings](design/mac-switching.png) | ![Linked PC](design/mac-pc.png) |

## Install

Download from the **[latest release](https://github.com/yuvarajvodiboina/SoundBaton/releases/latest)**
(or [soundbaton.com](https://soundbaton.com/#download)). What changed in each version is in the
[changelog](CHANGELOG.md).

| | Download | Needs |
|---|---|---|
| Mac | [`SoundBaton.dmg`](https://github.com/yuvarajvodiboina/SoundBaton/releases/latest/download/SoundBaton.dmg) | macOS 26 or later |
| Windows | [`SoundBaton-Setup.exe`](https://github.com/yuvarajvodiboina/SoundBaton/releases/latest/download/SoundBaton-Setup.exe) | Windows 10 (1809) or 11, x64. Nothing else to install: .NET is built in |

### Mac: the first time

SoundBaton isn't signed with a paid Apple developer ID, so macOS asks you to confirm it once.

1. Open `SoundBaton.dmg` and drag **SoundBaton** onto **Applications**.
2. Open SoundBaton from Applications. macOS says it can't verify the app: click **Done** (not
   Move to Trash).
3. Open **System Settings › Privacy & Security**, scroll down to **Security**, and click
   **Open Anyway** next to "SoundBaton was blocked". Confirm with your password, then click **Open**.
4. Allow what SoundBaton asks for:
   - **Bluetooth**: to connect and disconnect the AirPods.
   - **Local Network**: to talk to SoundBaton on your PC.
   - **Accessibility** (optional): to press Play/Pause for apps that don't pause otherwise.

You only do this once: updates install by themselves and keep these permissions. macOS also won't
let SoundBaton use Notification Center, so its notices appear as SoundBaton's own banner at the
top right of the screen.

### Windows

Run `SoundBaton-Setup.exe`. It installs SoundBaton for your user (no admin), adds a Start menu
entry, and lists it in **Settings › Apps** for uninstalling. If SmartScreen says "Windows protected
your PC", choose **More info › Run anyway** (the app isn't code-signed with a paid certificate).

### Then

Pair the AirPods with both computers, open SoundBaton on both, and link the PC to the Mac by
confirming the same 6-digit code on both screens.

**[Read the user guide](docs/USER-GUIDE.md)** for setup step by step, everyday use, every setting,
troubleshooting and uninstalling.

### Updates

Both apps check this repository's releases a couple of minutes after starting and then every few
hours. A new version downloads in the background and installs when you're not listening to
anything; SoundBaton then restarts. Every update is checked against SoundBaton's signing key, and
each file against its SHA-256, before it's installed ([SECURITY.md](SECURITY.md)).

Check by hand, or turn automatic updates off: **About › Check for updates** on the Mac,
**Help & about › Updates** on Windows. On Windows an update is the same `SoundBaton-Setup.exe`, run
in the background; on the Mac it's the same `SoundBaton.dmg`. `latest.json` lists both.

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
