# Security Policy

## Supported Versions

Only the current alpha release branch is maintained at this time:

| Version | Status |
|---|---|
| `0.1.0-alpha` | Experimental — best-effort fixes only |

## Security Model

BTAudioGuard is designed to operate with minimal privilege and narrow system impact:

- **No administrator privileges required:** Runs strictly in the interactive user session using a user-scoped named mutex and stop event.
- **No registry edits or driver modifications:** Reads Core Audio properties and invokes `IPolicyConfig` in memory without modifying `MMDevices` registry keys or audio drivers.
- **No network access or telemetry:** Makes zero outbound network connections and collects no usage or diagnostic data.
- **Executable trust validation:** Before invoking `FxSound.exe`, `FxSoundTrustValidator` validates path syntax (rejecting UNC, relative, traversal, and control-character paths, and requiring the exact `FxSound.exe` filename) and verifies the Authenticode signature via Windows `WinVerifyTrust`.
- **Safe CLI invocation:** Sanitizes and escapes `--output` arguments to prevent control-character or quote injection.
- **Fail-safe defaults:** Permanent `IPolicyConfig` COM errors fail fast without blind retries. User-closed or manually configured FxSound states are preserved.

### Residual Trust Boundaries

- **Local config file permissions:** `config.json` resides in the user's writable data directory; any process already running as that user can modify it, though `FxSound.exe` path syntax and signature checks still apply.
- **Undocumented Windows COM interface:** `IPolicyConfig` is not a documented public Windows SDK API. See [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md).
- **TOCTOU window when checking FxSound process state:** Checking `IsRunning()` immediately before invoking `FxSound.exe` significantly reduces—but cannot eliminate—the race where the user exits FxSound between the check and process launch.

## Reporting a Vulnerability

Please report security vulnerabilities privately through **GitHub Security Advisories** instead of opening a public issue:

1. Open the repository on GitHub and go to the **Security** tab.
2. Select **Advisories** → **Report a vulnerability**.
3. Describe the issue, potential impact, affected Windows and FxSound versions, and reproduction steps (using synthetic paths and device names where possible).

Private reporting keeps vulnerability details confidential until a fix or mitigation is ready and avoids exposing personal email addresses.

Please **do not** open public issues containing unredacted logs, endpoint GUIDs, usernames, or private machine paths.
