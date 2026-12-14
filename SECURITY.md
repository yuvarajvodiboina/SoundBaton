# Security

## Reporting a problem

Please report security issues privately through **GitHub › Security › Report a vulnerability**
on this repository, or by email to yvodiboina@gmail.com, not in a public issue.

## How SoundBaton protects the link

- **Linking:** a PC can only link after you confirm the same 6-digit code on both computers. That
  creates a random key shared by the two (P-256 key agreement). The PC sends a SHA-256 commitment
  to its public key before it sees the Mac's, and reveals the key only afterwards, so someone in the
  middle of your network can't try key after key until both screens show the same code.
- **Messages:** every message after linking is encrypted with AES-256-GCM under a per-session key,
  with a sequence number, so nothing else on your network or nearby over Bluetooth can read them
  (battery levels, calls, what's playing), control either app or replay old messages.
- **Keys at rest:** on Windows the key is encrypted with DPAPI for your user account. On the Mac it
  sits in `~/Library/Application Support/SoundBaton/link-keys`, readable only by your user.
- **Unlinking** on either side deletes the key on both. If the Mac is off when you unlink on the
  PC, the PC tells it later. If the PC is off when you unlink on the Mac, the PC says the Mac
  doesn't recognise it next time and you unlink it there. (The PC never deletes its key because of
  an unsigned message, so a fake "Mac" on the network can't unlink it.)
- **Limits:** connections that don't prove themselves within 15 seconds are closed, lines are
  capped at 16 KB, and at most 8 connections are open at once. When all 8 are taken, the oldest
  connection that hasn't proved itself makes way, so a flood of idle connections can't keep your
  PC out. Only one link request is shown at a time, and each one that isn't approved (declined,
  timed out, or abandoned) makes the next wait: 20 seconds, then 40, 80, up to 2 minutes.
- **Local network only:** over Wi-Fi the Mac answers discovery and accepts connections only from
  private, link-local and loopback addresses (and 100.64.0.0/10, used by VPNs such as Tailscale).

## What someone nearby can still see or do

- Discovery isn't secret: anyone on your local network or in Bluetooth range can see that SoundBaton
  is running and your Mac's name.
- Someone on your network can send a link request. It shows on your Mac, and nothing happens unless
  you click **Link**, so only click it when you started linking on your own PC and the codes match.
- Someone on your network can slow the link down or block it (as with any network service), but
  can't read it or take control of either app.

## Updates

Release builds check this repository's newest release for `latest.json`. They install an update
only if the manifest's ECDSA P-256 signature matches the public key built into the app **and** the
download's SHA-256 matches the manifest. The private key is held as a GitHub Actions secret and is
never in the repository. Builds from source have updates turned off.

## What SoundBaton doesn't do

No accounts, no servers, no analytics. Nothing leaves your computers except the link between
your own Mac and PC, and the update check against GitHub.
