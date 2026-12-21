# Changelog

Every release of SoundBaton, newest first. Each version is the same for the Mac and Windows apps.

## 2.7.3 (2026-12-21)

- Mac: updates now install from the same SoundBaton.dmg you install from, opened in the background,
  so each release has one Mac download. A Mac on 2.7.2 or older can't update to this by
  itself: install SoundBaton.dmg once, and it updates itself from then on.
- Mac: downloaded updates are removed after they install.

## 2.7.2 (2026-12-21)

- Windows: updates now install with the same SoundBaton-Setup.exe you install from, in the
  background, so each release has one Windows download. Settings › Apps shows the new version too.
- Windows: the downloaded update (about 80 MB) is removed after it installs.

## 2.7.1 (2026-12-19)

- Mac: the sidebar says "Switching…" while the AirPods are moving, like the rest of the window,
  instead of "Not connected".
- Release builds of the Mac app are signed with one fixed certificate, so updates keep
  SoundBaton's Bluetooth and Local Network permissions.

## 2.7.0 (2026-12-19)

The first public release.

### Switching
- Whichever computer starts playing sound last gets the AirPods, and the other one pauses.
- Mac to PC now takes about 3 seconds (it took over 20 on PCs with Windows' December Bluetooth
  update): SoundBaton connects the AirPods' sound and microphone together, the way Windows
  Settings does.
- The PC no longer takes the AirPods back right after giving them to the Mac, because of sound
  that only resumed when they left.
- **Send to Mac / Send to PC**, and a shortcut on each computer (⌃⌥A on the Mac, Ctrl+Alt+A on Windows).
- **Keep AirPods on** one computer, shared by both apps. Switching by hand sets it back to Automatic.
- iPhone calls: when your iPhone rings, the AirPods are let go so it can take them, and come back afterwards.
- On Windows, your own USB or wired headset is left alone. Only when you're wearing the AirPods
  near the PC does its sound move to them.
- After a failed try, the Mac waits a minute before trying again by itself.

### Notifications
- Mac: notices now appear. macOS doesn't let apps without an Apple developer ID use Notification
  Center, so SoundBaton shows its own banner at the top right instead.
- Mac: "Couldn't switch" shows once, not every time sound plays while another device has the AirPods.
- Both: **Send a test** in Settings, and every notice is written to the activity log.
- Windows: the dark battery card that popped up as the AirPods connected is gone.

### Windows app
- The Send to Mac button no longer gets cut off by a long Mac name.
- Buttons, the page list and the Keep AirPods on / Connect over choices work with the keyboard
  (Tab, Enter, Space) and screen readers.
- Clearer wording: "Linked over Wi-Fi", apps by their real names (Google Chrome, not chrome),
  one consistent description of Ctrl+Alt+A. About shows the build number.

### Mac app
- Settings no longer scroll over the page title.
- Apps by their real names (Google Chrome, not com.google.Chrome.helper).
- About shows the build number. The "Can't reach the PC" hint names only the link you use.
- The Keep AirPods on choices are named for VoiceOver.

### Updates
- Both apps update themselves from this repository's releases. Every update is checked against
  SoundBaton's signing key before it's installed.
