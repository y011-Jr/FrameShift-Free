# FrameShift Free

FrameShift Free is an open-source, optional Windows settings manager written in C# for Windows 11 x64. It lets you inspect supported gaming, power, mouse, accessibility-shortcut and visual preferences, choose specific changes, and restore the saved originals. It is not a game modification, cheat, driver, memory editor, or FPS guarantee.

## Current release status

**0.3.1 private release candidate.** The v0.3.1 source is undergoing release review. The storefront still offers the older unsigned v0.2 beta. Signing, real-settings interactive validation and physical gaming-PC tests are pending. No signed public binary is available from this repository.

The new candidate compiled using the Microsoft C# compiler with warnings treated as errors. Automated tests passed for isolated journal validation, account isolation, recovery persistence, lock handling, the shared Apply transaction, failed writes, readback failures, exact rollback and preserving independent changes. A separate non-interactive WinForms smoke test passed at 960×780 and 580×540, including a read-only scan and safe empty-selection Apply/Revert. Microsoft Defender custom scan start and completion events matched the exact binary; no matching threat detections were reported. These results do not establish universal safety or prove that SmartScreen will recognize the file.

The tested unsigned v0.3.1 candidate SHA-256 is `ce204cc75819247a8f1dbe6faf02f6e789d500f0cd40ac114ddf8c0319722cb1`. This is a private development-build hash, not the hash of a signed final release. See [release testing checklist](docs/TESTING.md) for pending launch gates.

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

The script uses the installed Microsoft .NET Framework C# compiler and stops on compiler warnings. It produces an **unsigned development binary** at `dist/FrameShift-Free-v0.3.1.exe`, plus a SHA-256 file. The self-test exercises the shared transaction engine with isolated fixtures and a read-only power-plan check. The separate `scripts/test-ui.ps1` smoke test verifies desktop toolbar layout, read-only Scan and no-op Apply/Revert without modifying system preferences. For actual system settings, use an isolated disposable VM with a checkpoint and complete the [manual test checklist](docs/TESTING.md). Never disable Windows security to run an untrusted build.

## Uninstall

Revert all saved settings in the app first and confirm no changes remain saved. Close FrameShift, then delete its portable executable. If recovery is incomplete, keep the original backups and seek assistance. The local rollback directory exists under `%LOCALAPPDATA%\FrameShift-Store` (the historical path is retained for recovery compatibility).

## Code signing policy

The project intends to apply for free code signing through SignPath.io and SignPath Foundation. **Approval has not been obtained, and we do not claim their signature or endorsement.**

Only repository-originated builds produced by a trusted GitHub-hosted workflow will be submitted after approval. Each release must be reviewed and approved by the verified project maintainer. Repository and signing-service accounts must use multi-factor authentication. Maintainer, reviewer and release-approver roles will be documented with the verified repository account before application. No credentials or signing tokens are committed to source control.

See [signing setup](docs/SIGNING.md) and the [privacy statement](docs/PRIVACY.md).

## License and scope

FrameShift Free's source, build scripts and the included original icon are available under the MIT License. Only this standalone Free edition is included. This repository does not contain the separately maintained paid editions, payment integrations, storefront code, customer data or account information. The license applies only to the materials in this repository.
