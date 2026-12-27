# FrameShift Free

FrameShift Free is an open-source, optional Windows settings manager written in C# for Windows 11 x64. It lets you inspect supported gaming, power, mouse, accessibility-shortcut and visual preferences, choose specific changes, and restore the saved originals. It is not a game modification, cheat, driver, memory editor, or FPS guarantee.

## Current release status

**0.3 beta candidate.** Signing and interactive validation are pending. No signed public binary is available from this repository yet. Use only binaries identified by the official project website after publication; do not treat an unsigned developer build as a final release.

The revised open-source candidate compiled using the official Microsoft C# compiler, passed automated tests of isolated backup persistence, exact rollback and conflict detection, and returned no matching Defender detections after a custom scan on a Windows 11 virtual machine. Interactive desktop testing (real settings Apply/Revert) and physical-PC testing remain outstanding. The tested unsigned candidate SHA-256 is `475acefd338427dde75e839921e3a6966726957e90d4de6aed887ba10338ab0e`. This is a development-build hash, not the hash of a signed final release.

## How it works

- Select Scan settings, review the optional choices, and select only those you want.
- Apply requires an explicit confirmation and a verified recent Windows restore point.
- Exact original values are saved before each change and verified after writing. Unsupported settings are skipped.
- Revert all restores recorded originals, while preserving changes made independently.
- Keep backups until all changes have been successfully reverted.
- The tool requests administrator elevation for System Restore. Use the intended administrator account; do not enter another user's credentials to change that user's settings.

It does not intentionally modify game files, install drivers, alter security protections, collect telemetry or initiate network connections. Some Windows settings may require restarting Windows or the game. Recording, accessibility, power use and visual preferences may be affected by choices selected by the user. No measured performance improvement is promised.

## Build and test (Windows 11 x64)

From the repository directory in Windows PowerShell, run:

```powershell
.\scripts\build.ps1
```

The script uses the installed Microsoft .NET Framework C# compiler and stops on compiler warnings. It produces an **unsigned development binary** at `dist/FrameShift-Free-v0.3.exe`, plus a SHA-256 file. The self-test exercises isolated fixtures and a read-only power-plan check. For actual system settings, use an isolated disposable VM with a checkpoint and complete the [manual test checklist](docs/TESTING.md). Never disable Windows security to run an untrusted build.

## Uninstall

Revert all saved settings in the app first and confirm no changes remain saved. Close FrameShift, then delete its portable executable. If recovery is incomplete, keep the original backups and seek assistance. The local rollback directory exists under `%LOCALAPPDATA%\FrameShift-Store` (the historical path is retained for recovery compatibility).

## Code signing policy

The project intends to apply for free code signing through SignPath.io and SignPath Foundation. **Approval has not been obtained, and we do not claim their signature or endorsement.**

Only repository-originated builds produced by a trusted GitHub-hosted workflow will be submitted after approval. Each release must be reviewed and approved by the verified project maintainer. Repository and signing-service accounts must use multi-factor authentication. Maintainer, reviewer and release-approver roles will be documented with the verified repository account before application. No credentials or signing tokens are committed to source control.

See [signing setup](docs/SIGNING.md) and the [privacy statement](docs/PRIVACY.md).

## License and scope

FrameShift Free's source, build scripts and the included original icon are available under the MIT License. Only this standalone Free edition is included. This repository does not contain the separately maintained paid editions, payment integrations, storefront code, customer data or account information. The license applies only to the materials in this repository.
