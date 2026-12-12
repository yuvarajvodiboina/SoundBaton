# Security

## Reporting a problem

Please report security issues privately through **GitHub › Security › Report a vulnerability**
on this repository, or by email to yvodiboina@gmail.com, not in a public issue.

## How SoundBaton protects the link

- **Linking:** a PC can only link after you confirm the same 6-digit code on both computers. That
  creates a random key shared by the two.
- **Messages:** every message after linking carries a sequence number and an HMAC with a per-session
  key, so nothing else on your network or nearby over Bluetooth can control either app or replay
  old messages.
- **Keys at rest:** on Windows the key is encrypted with DPAPI for your user account. On the Mac it
  sits in `~/Library/Application Support/SoundBaton/link-keys`, readable only by your user.
- **Unlinking** on either side deletes the key on both. If the Mac is off when you unlink on the
  PC, the PC tells it later. If the PC is off when you unlink on the Mac, the PC says the Mac
  doesn't recognise it next time and you unlink it there. (The PC never deletes its key because of
  an unsigned message, so a fake "Mac" on the network can't unlink it.)
- **Limits:** connections that don't prove themselves within 15 seconds are closed, lines are
  capped at 16 KB, at most 8 connections are open at once, and only one link request is shown at a
  time (20 seconds' pause after you decline one).
- **Local network only:** over Wi-Fi the Mac answers discovery and accepts connections only from
  private, link-local and loopback addresses (and 100.64.0.0/10, used by VPNs such as Tailscale).

## What someone nearby can still see or do

- Discovery isn't secret: anyone on your local network or in Bluetooth range can see that SoundBaton
  is running and your Mac's name.
- Someone on your network can send a link request. It shows on your Mac, and nothing happens unless
  you click **Link**, so only click it when you started linking on your own PC and the codes match.

## Updates

Release builds check this repository's newest release for `latest.json`. They install an update
only if the manifest's ECDSA P-256 signature matches the public key built into the app **and** the
download's SHA-256 matches the manifest. The private key is held as a GitHub Actions secret and is
never in the repository. Builds from source have updates turned off.

## What SoundBaton doesn't do

No accounts, no servers, no analytics. Nothing leaves your computers except the link between
your own Mac and PC, and the update check against GitHub.
