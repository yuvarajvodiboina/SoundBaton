# Using SoundBaton

SoundBaton runs on both computers: a menu bar app on the Mac and a tray app on Windows. Once the two
are linked, the AirPods follow the sound: **whichever computer starts playing last gets them.**

- [1. Set up](#1-set-up)
- [2. Everyday use](#2-everyday-use)
- [3. Settings](#3-settings)
- [4. Updates](#4-updates)
- [5. Troubleshooting](#5-troubleshooting)
- [6. Uninstall](#6-uninstall)

## 1. Set up

You need: AirPods (any model), a Mac with macOS 26 or later, and a Windows 10 (1809+) or 11 PC with
Bluetooth. The two computers need to be within Bluetooth range of each other or on the same
network.

### Pair the AirPods with both computers

The AirPods have to be paired with each computer once, the normal way:

- **Mac:** usually done already. If not: open the case near the Mac, then
  **System Settings › Bluetooth** and connect them.
- **Windows:** **Settings › Bluetooth & devices › Add device › Bluetooth**. Open the case, hold the
  button on the back until the light flashes white, then pick the AirPods. AirPods 4, AirPods 5 and
  AirPods Pro 3 have no button: double-tap the front of the case instead.

### Install

- **Mac:** download `SoundBaton.dmg` from the [latest release](../../../releases/latest), open it
  and drag **SoundBaton** onto **Applications**. Open it from Applications. (Updating by hand? Quit
  SoundBaton first, **About › Quit SoundBaton**, or macOS can't replace it. Updates normally install
  by themselves.) The first time, macOS says it can't verify the app: click **Done**, go to
  **System Settings › Privacy & Security**, scroll down to **Security** and click **Open Anyway**,
  then confirm with your password. Allow **Bluetooth** and **Local Network** when SoundBaton asks.
  You only do this once; updates keep these permissions.
- **Windows:** download and run `SoundBaton-Setup.exe` (it has everything it needs built in). If
  SmartScreen says "Windows protected your PC", choose **More info › Run anyway**. Setup installs
  SoundBaton for your user (no admin needed) and adds it to the Start menu and **Settings › Apps**.

Both apps open a short setup guide the first time. You can see it again later: **About › Setup
guide** on the Mac, **Help & about** on Windows.

### Link the PC to the Mac

1. Open SoundBaton on both computers.
2. On the PC, the setup guide (or **Mac link**) lists your Mac. Click **Link**.
3. Both screens show the same 6-digit code. If they match, click **Link** on the Mac.

That's it. Linking happens once; after that the two find each other by themselves, over Bluetooth
or the network (**Connect over › Automatic** tries Bluetooth first).

## 2. Everyday use

| You do | SoundBaton does |
|---|---|
| Play something on the Mac | Takes the AirPods from the PC and connects them to the Mac |
| Play something on the PC, with the AirPods in your ears | Takes the AirPods from the Mac and connects them to the PC |
| Play on one computer while the other is playing through the AirPods | Takes them, and the other computer pauses. To stop that, set Keep AirPods on to the other computer |
| Take a call on one computer (Teams, Zoom, Discord, a meeting in the browser) | Keeps the AirPods there until the call is over, whatever starts playing on the other one. **Connect** or **Send to** still moves them |
| Get a message ding | Nothing: a short sound from a chat app doesn't take the AirPods |
| Your iPhone rings | The computer holding the AirPods lets them go so the iPhone can take the call, then takes them back afterwards (needs **Calls from iPhone** turned on in FaceTime on the Mac) |

Taking them away also **pauses** what was playing through them on the computer that lost them, so it
doesn't carry on through its speakers.

A video or music switches in 1–2 seconds. On Windows, apps without media controls, such as games, take
about a second longer, because SoundBaton first makes sure it isn't just a ding. Calls and voice
messages in chat apps take a few seconds on both computers, for the same reason.

If a computer can't connect the AirPods it just asked for, the other one takes them back.

### Switching by hand

- **Send to PC / Send to Mac:** a button on the Mac's **Overview** and the PC's **Home**, and in the
  menu bar and tray menus. It moves the AirPods to the other computer right away.
- **Shortcut:** **⌃⌥A** on the Mac, **Ctrl+Alt+A** on Windows. It brings the AirPods to the computer
  you're using, or sends them to the other one if they're already here.
- **Connect / Disconnect** in the menus works on this computer only.

### Keep AirPods on

**Automatic** (the default) follows the rule above. Choose **This Mac** or **PC** to keep the AirPods
on one computer, for a meeting say; the other computer then won't take them. The choice is shared,
so you can set it from either side. Switch back to **Automatic** when you're done.

### Battery

Left, right and case battery are on the Mac's **Overview** and the PC's **Home**, and in the menus.
When the AirPods are on the other computer, SoundBaton shows what that computer last read. You get a
notice when an AirPod drops to 10%.

The PC can show the battery even when the AirPods aren't connected to it: the AirPods broadcast their
levels to everything nearby, the same way an iPhone shows them when you open the case. Home then says
"nearby, not connected". Each broadcast comes from one AirPod, which always sends its own level but
not always the other's (for example when the other is in the closed case), so one side may show "--".
Levels older than 10 minutes aren't shown.

## 3. Settings

Mac: **Switching** and **Windows PC** pages. Windows: **Settings** and **Mac link** pages.

| Setting | What it does |
|---|---|
| Switch to this computer when it plays sound | Turn off to switch only by hand |
| Pause when the AirPods move away | On by default |
| Give AirPods to iPhone calls | See the table above |
| Release after 5 minutes of silence | Disconnects idle AirPods so the other computer or your iPhone can take them easily |
| Switch notices | Small notifications when the AirPods switch, can't switch, or are busy on the other computer |
| Low battery notice | When an AirPod drops to 10% |
| Ignored apps | Sound from these apps never takes the AirPods. Emulators and virtual machines are always ignored, because they keep a silent sound stream open |
| Connect over | **Automatic**, **Wi-Fi** or **Bluetooth**: how the two computers talk to each other |
| Notifications | **Send a test** shows one. If macOS won't let SoundBaton use Notification Center, it shows its own banner at the top right instead. On Windows, check Do not disturb if none appear |
| Start with Windows / Open at login | Starts SoundBaton when you sign in |

On Windows, sound moves to the AirPods only when they're in your ears (or, for AirPods Max, out near
the PC). Press play first and put them in after, and they still come over, for up to 45 seconds. With
the AirPods in their case or on the desk, nothing happens: your speakers, monitor and other headsets
play as usual, and SoundBaton never mutes them, changes them or pauses what plays on them.

## 4. Updates

Release builds check for a new version a couple of minutes after starting and then every few hours.
They install it when you're not listening to anything, then restart. Every update is checked
against SoundBaton's signing key before it's installed (see [SECURITY.md](../SECURITY.md)).

Turn this off, or check by hand, under **About › Check for updates** on the Mac and
**Help & about › Updates** on Windows. What changed in each version is in the
[changelog](../CHANGELOG.md). Builds you make yourself from source don't update.

## 5. Troubleshooting

**The PC says it can't reach the Mac.** Check that SoundBaton is running on the Mac (the AirPods icon
in the menu bar). With **Connect over › Bluetooth**, the computers need to be within Bluetooth range
of each other; with **Wi-Fi**, on the same network, and some guest or office networks block devices
from seeing each other. **Automatic** tries both.

**The AirPods won't connect to the PC.** Make sure they're paired in **Settings › Bluetooth &
devices**. If Windows shows them but they never connect, remove them there and pair again.

**Something switched when it shouldn't have.** **Ignored apps** (on the Mac's **Switching** page,
in **Settings** on Windows) shows the last app that took the AirPods, with a button to ignore it.

**A website's sound took the AirPods on the Mac.** macOS doesn't tell SoundBaton whether a browser is
playing a video or a short ding. If one site keeps doing it, turn its sound off in the browser.

**The AirPods switched, but one app still plays through the speakers.** That app has its own output set.
On Windows, look under **Settings › System › Sound › Volume mixer** and set it to **Default**; Discord,
Zoom and Teams have an output choice of their own too.

**The PC says the Mac doesn't recognise it.** The Mac was unlinked while the PC was off. On the PC,
open **Mac link**, choose **Unlink**, then link again.

**Still stuck?** Use **Save diagnostics** (**About** on the Mac, **Help & about** on Windows). It
saves a zip to your Desktop with the activity log and settings, with link keys removed. Read it
before you share it: the log contains your device names. Attach it to an issue, or email it to
yvodiboina@gmail.com.

## 6. Uninstall

- **Windows:** **Settings › Apps › Installed apps › SoundBaton › Uninstall**, or **Help › Uninstall
  SoundBaton** in the app. This removes the app, its Start menu entry and its startup entry, then asks
  whether to also delete your settings and the link to your Mac (`%APPDATA%\SoundBaton`). Choose No to
  keep them for the next time you install. Running the setup again over an earlier install also lets
  you keep your settings or start fresh.
- **Mac:** **About › Uninstall SoundBaton…** takes it out of Login Items and moves it to the Bin. Tick
  **Also delete my settings and the link to my PC** to remove its settings, link keys and log too.
  Moving the app to the Bin by hand (after **About › Quit SoundBaton**) keeps the settings.

Unlink first if you want the other computer to forget this one. Unlinking while both computers
are running removes the link on both.
