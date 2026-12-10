# SoundBaton

AirPods companion for Windows + Mac: **automatic switching between your Mac and your Windows PC**, plus
battery levels, ear detection and one-key connect on Windows.

Rule both apps follow: **whichever computer starts playing sound last gets the AirPods.**

## Windows (`dist/windows/SoundBaton.exe`)

Single file, no install, no .NET needed. Windows 10 (1809+) or 11, x64.

1. Pair the AirPods with the PC once (Settings → Bluetooth & devices → Add device).
2. Run `SoundBaton.exe`. An earbuds icon appears in the tray (blue = connected to this PC).
3. Right-click the icon → **Start with Windows**.

Features
- **Auto-switch**: when the PC plays sound for ~1 s, it connects the AirPods and makes them the default output.
- **Pause when AirPods leave**: if they switch to your Mac/iPhone mid-song, the PC pauses instead of blasting from speakers.
- **Battery card** (left / right / case, charging) when you open the case near the PC, or left-click the tray icon.
- **Ear detection**: take one out → pause; put it back → resume.
- **Ctrl+Alt+A** connects / disconnects.
- Optional: release the AirPods after 5 minutes of silence.

Settings: `%APPDATA%\SoundBaton\settings.json` · log: `%APPDATA%\SoundBaton\log.txt`

Test commands (results also go to `%APPDATA%\SoundBaton\diag.txt`):
```
SoundBaton.exe --diag          # Bluetooth audio devices, default output, sound level
SoundBaton.exe --ble 15        # listen 15 s for AirPods battery/in-ear broadcasts
SoundBaton.exe --connect
SoundBaton.exe --disconnect
```

Build from source: `cd windows && dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o ../dist/windows`

## Mac (`dist/mac/SoundBaton.app`)

Menu bar app. Apple's own switching already handles iPhone ↔ Mac; this adds **PC → Mac**: when the Mac
starts playing sound and the AirPods aren't connected to it, it pulls them back.

1. Move `SoundBaton.app` to Applications and open it (allow Bluetooth when asked).
2. Menu bar earbuds icon → **Open at Login**.
3. Recommended: System Settings → your AirPods → *Connect to This Mac* → **When Last Connected to This Mac**,
   so Apple's switching doesn't fight SoundBaton.

Build from source: `cd mac && ./build.sh` · log: `~/Library/Logs/SoundBaton.log`

## How it works

- **Connecting on Windows**: asks the Bluetooth audio driver for a "one-shot reconnect" through the Kernel
  Streaming property `KSPROPSETID_BtAudio` — the same request the Sound settings *Connect* button makes.
- **Battery / in-ear**: AirPods broadcast a Bluetooth LE "proximity pairing" message (Apple company ID 0x004C,
  type 0x07) with battery nibbles, charging flags and in-ear bits; the format is publicly documented by
  reverse-engineering projects (OpenPods, AirPodsDesktop). SoundBaton decodes it with its own code.
- **"Is this computer playing?"**: Windows reads the output peak meter (real sound, not just an open stream);
  Mac reads Core Audio's "device is running" flag.

## Limits
- Switching takes ~2–5 s (Bluetooth reconnect time), not Apple's ~1 s.
- The PC can't see what your iPhone is doing; it only reacts to its own sound.
- AirPods must be out of the case (or the lid open) to connect.
