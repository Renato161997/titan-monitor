# Contributing

Thanks for helping. Bug reports with the system details (Settings → Report a problem) are the most
useful contribution: they tell us which motherboards, coolers and GPUs need work.

## Before you start

- For anything larger than a small fix, open an issue first so we can agree on the approach.
- Titan Monitor only **reads** hardware. Changes that write to the iCUE LINK hub, the pump, the fans
  or the motherboard are not accepted.
- The project is not open source (see [LICENSE](LICENSE)). By opening a pull request you agree
  that your contribution may be used, changed and distributed as part of Titan Monitor under its
  license, and you confirm that you wrote it or have the right to submit it.

## Building

Windows 10/11 with the .NET 8 SDK (it builds the .NET Framework 4.8 app):

```powershell
./tools/package.ps1 -Version 0.0.1
dist\TitanMon-0.0.1\TitanMon.exe --selftest   # loads every dependency and reads the sensors once
```

The interface lives in `src/TitanMon/ui` (plain HTML, CSS and JavaScript, no build step). Strings
go in `ui/i18n.js` in both English and Italian; strings in C# use `L.T("English", "Italiano")`.
`python tools/preview/render.py` renders screenshots with sample data (needs Playwright and Chrome).

## Pull requests

- One topic per pull request, with a short description of what changes for the user.
- Commit messages and code comments in English.
- Every pull request runs: the Windows build and self-test, JavaScript and PowerShell checks,
  CodeQL and a secret scan. They must pass before merging.
- Add a line to `CHANGELOG.md` under the next version for anything users will notice.

## Releases

Maintainers publish releases from **Actions → release**. Test builds use the pre-release option:
installed apps do not update to them.
