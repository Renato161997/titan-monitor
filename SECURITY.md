# Security

## Reporting a vulnerability

Please report security problems privately through
[GitHub's private vulnerability reporting](https://github.com/Renato161997/titan-monitor/security/advisories/new),
not in public issues. Include the version, what an attacker could do and how to reproduce it.

Only the latest release is supported.

## How Titan Monitor protects you

- **Read-only hardware access.** The iCUE LINK reader only sends read commands and refuses any
  other; nothing changes pump, fan or lighting settings.
- **Verified updates.** Updates come only from this repository's GitHub releases. The zip is checked
  against its SHA-256 file before installing, and the previous version is restored if the new one
  does not start.
- **Build provenance.** Releases are built by GitHub Actions and carry a signed attestation. To check
  that a download was built here from this repository:

  ```
  gh attestation verify TitanMon-x.y.z.zip --repo Renato161997/titan-monitor
  ```

- **Local data only.** Settings, history and sessions stay in `%LocalAppData%\TitanMon`. Nothing is
  sent anywhere except the Discord webhook you configure and the update check against GitHub.
- **Administrator rights** are needed for the sensor driver (PawnIO); the app starts through
  scheduled tasks created at install, so it does not ask for UAC at every sign-in.

The Discord webhook address is stored in plain text in `settings.ini`. Anyone who reads it can post
to that channel: delete and recreate the webhook in Discord if it leaks.
