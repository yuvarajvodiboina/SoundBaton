# Releasing

## One-time setup

1. Make a release signing key:

   ```bash
   swift tools/release-sign.swift keygen
   ```

   Keep the `private:` value secret. Put it in the repository secret **RELEASE_SIGNING_KEY**
   (Settings › Secrets and variables › Actions). The `public:` value is built into both apps
   (`windows/ReleaseCheck.cs` and `mac/Updater.swift`); if you ever change keys, update both, and
   older installs will stop accepting updates.

2. Make the Mac signing certificate (once; keep it, or Mac updates ask for permissions again):
   a self-signed code-signing certificate named **SoundBaton Release Signing**, exported as a
   `.p12`. Put it, base64-encoded, in the secret **MAC_SIGNING_P12** and its password in
   **MAC_SIGNING_P12_PASSWORD**. The release workflow refuses to publish a Mac app not signed with it.

3. Self-updating downloads from `https://github.com/<owner>/<repo>/releases/latest/download/`,
   which only works when the repository is **public**. While it's private, people update by
   downloading the new release by hand.

4. When the repository goes public, turn on **Settings › Code security › Private vulnerability
   reporting** so the link in [SECURITY.md](../SECURITY.md) works.

## Making a release

1. Add a `## <version> (<date>)` section to [CHANGELOG.md](../CHANGELOG.md): it becomes the
   release notes, followed by the download and install steps (`tools/release-notes.sh`). The
   release fails if the section is missing.
2. Bump the version in `windows/SoundBaton.csproj` and the default in `mac/build.sh` (the release
   workflow overrides both from the tag anyway).
3. Commit, then tag and push:

   ```bash
   git tag v2.6.1
   git push origin v2.6.1
   ```

4. The **Release** workflow builds both apps, writes and signs `latest.json`, and publishes the
   release with `SoundBaton-Setup.exe` and `SoundBaton.dmg` (what people install from),
   `SoundBaton-mac.zip` (what the Mac app updates from; Windows updates with the setup), `latest.json` and
   `latest.json.sig`.

## Checking a release by hand

```bash
swift tools/release-sign.swift verify latest.json latest.json.sig <public key>
shasum -a 256 SoundBaton-Setup.exe SoundBaton-mac.zip     # compare with latest.json
```
