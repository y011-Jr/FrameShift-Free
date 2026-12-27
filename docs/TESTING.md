# Release gates

Use an isolated Windows 11 x64 VM with a checkpoint and security protections enabled. Do not publish if tests fail.

- Build with warnings treated as errors; verify SHA-256 and self-test exit code 0.
- Scan the exact executable using Microsoft Defender with current security intelligence; verify the scan finished and check detections.
- Open the GUI in the intended interactive administrator account, confirm elevation and confirm no settings change on startup.
- Cancel an Apply confirmation; verify no settings changed.
- Disable System Protection only on a disposable test fixture if necessary to test that the app stops safely when no restore point is available; restore the fixture afterward. On other systems do not disable protection.
- Verify missing power plans and settings skip without changes. Verify plugged-in power guard and existing active accessibility features.
- Verify new or explicitly reused recent restore point and successful exact backup before each real setting write.
- Apply only selected settings, perform independent readback, and test Revert all with exact restoration.
- Test independent edits, write failure, legacy backup, restart and partial rollback handling.
- Revert before removal; verify no game files or security features changed.
- Review correct product name and file version metadata.
- After any signature: verify the trusted Authenticode chain, publisher, timestamp, SHA-256 and Defender scan of the exact signed file. Download it from the intended public website in a fresh test environment and record browser and SmartScreen behavior. Do not promise no warnings.
- Physical gaming-PC compatibility and performance testing remain separate; no FPS or latency guarantee.

The automated self-test deliberately avoids real preference writes. It tests the same Apply/Restore transaction code used by the GUI with isolated fixtures, including readback failures and retained recovery data. The separate Windows PowerShell `scripts/test-ui.ps1` accepts the exact candidate executable as its required `-Executable` parameter and checks normal/compact toolbar layout, read-only scan and safe empty Apply/Revert. It does not replace interactive and physical hardware testing.
