# Contributing

Thanks for helping. A few notes:

- **Bugs:** open an issue and attach the zip from **Save diagnostics** (both computers if the
  problem involves the link). Say what you did, what you expected and what happened. If you'd
  rather not post it in public, email it to yvodiboina@gmail.com instead.
- **Code:** keep the Mac and Windows apps in step. The link protocol is shared (see the comments
  at the top of `mac/Link.swift` and `windows/MacLink.cs`); a new message has to be ignored safely
  by the older version on the other side.
- **Builds and tests:** see the README. CI builds and tests both apps for every pull request. If you
  touch the link crypto, both `tests/windows` and `tests/mac/run.sh` must still pass against
  `tests/fixtures/link-vectors.json`; never regenerate that file from one of the apps.
- **Style:** match the code around you. Comments explain why, not what.
- **Screenshots:** start the Mac app with `SOUNDBATON_SCREENSHOTS=1` (and `SOUNDBATON_PAGE=overview`,
  `switching`, `pc` or `about`) so the window shows sample names instead of your own devices.
