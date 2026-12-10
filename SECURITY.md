# Security

## Reporting a problem

Please report security issues privately through **GitHub › Security › Report a vulnerability**
on this repository, not in a public issue.

## How SoundBaton protects the link

- **Linking:** a PC can only link after you confirm the same 6-digit code on both computers. That
  creates a random key shared by the two.
- **Messages:** every message after linking carries a sequence number and an HMAC with a per-session
  key, so nothing else on your network or nearby over Bluetooth can control either app or replay
  old messages.
- **Keys at rest:** on Windows the key is encrypted with DPAPI for your user account. On the Mac it
  sits in `~/Library/Application Support/SoundBaton/link-keys`, readable only by your user.
- **Unlinking** on either side deletes the key on both (delivered later if the other is offline).

## Updates

Release builds check this repository's newest release for `latest.json`. They install an update
only if the manifest's ECDSA P-256 signature matches the public key built into the app **and** the
download's SHA-256 matches the manifest. The private key is held as a GitHub Actions secret and is
never in the repository. Builds from source have updates turned off.

## What SoundBaton doesn't do

No accounts, no servers, no analytics. Nothing leaves your computers except the link between
your own Mac and PC, and the update check against GitHub.
