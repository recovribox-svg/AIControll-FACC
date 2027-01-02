# Security

## Supported versions

Only the [latest release](https://github.com/recovribox-svg/AIControll-FACC/releases/latest) gets fixes.

## Reporting a problem

AI Control runs inside the game and has no online service. A security problem would be, for example, a download that does not match its published checksum, or a way
to make the mod run something it should not.

- If the repository's **Security** tab offers **Report a vulnerability**, use it. The report stays private.
- If it does not, open an issue that says only that you have a security report, without details. The author will arrange how to send them.

Ordinary bugs go to [Issues](https://github.com/recovribox-svg/AIControll-FACC/issues/new/choose).

## Checking a download

The release ZIP holds exactly `CompanionAI_Pathfinder.dll` and `Info.json`. Its SHA-256 is in the [release folder](release/README.md). In PowerShell:

```powershell
Get-FileHash .\<downloaded file>.zip -Algorithm SHA256
```

The file name on GitHub Releases can differ from the one in the repository; the checksum is the same.
