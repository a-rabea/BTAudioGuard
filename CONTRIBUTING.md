# Contributing to BTAudioGuard

Thank you for your interest in improving BTAudioGuard. This is an early experimental utility (`v0.1.0-alpha`), so clear bug reports, hardware compatibility notes, and carefully scoped pull requests are especially valuable.

## Engineering Principles

Please keep contributions aligned with these core constraints:

- **Zero external dependencies:** Code compiles with Windows' built-in `.NET Framework 4.8` compiler (`csc.exe`). Do not add NuGet packages, SDK requirements, Electron/WebView layers, or third-party binaries.
- **Strict C# 5 compatibility:** Avoid C# 6+ syntax (`$""` interpolation, `?.`, `nameof`, expression-bodied members, inline `out` declarations, `using var`).
- **Event-driven, not polling:** Use Core Audio `IMMNotificationClient` notifications and one-shot debouncing rather than background polling loops.
- **Fail safely & respect user choices:** Never relaunch FxSound if the user closed it, never override a user-disabled FxSound state, never edit the Windows registry or audio drivers, and never switch `eCommunications` unless the user opts in.
- **Honest verification claims:** Always distinguish automated unit test coverage from live physical hardware verification. Never mark a hardware scenario as verified unless it was actually run.

## Local Build & Test

From the repository root on Windows 11 with PowerShell 5.1:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This builds `.\bin\BTAudioGuard.exe` and `.\bin\BTAudioGuard.Tests.exe`, then executes all 51 deterministic self-tests.

### Safe UI & Isolated Testing

- Use `--dev-ui` for **dry-run mode** with an isolated mutex and `..\dev-data\` directory (zero routing or FxSound changes).
- Use `--show-settings --data-dir=C:\path\to\isolated-dir` to test real-mode switching without colliding with another instance's config, state, logs, or mutex.

## Submitting Pull Requests

1. Keep changes small and focused on one bug or improvement.
2. Add or update deterministic self-tests in `tests/SelfTests.cs` using **synthetic** endpoint GUIDs only (never commit real machine GUIDs, usernames, paths, logs, `config.json`, or `state.json`).
3. Confirm `build.ps1` compiles with no new warnings and all self-tests pass.
4. Fill out the checklist in [.github/PULL_REQUEST_TEMPLATE.md](.github/PULL_REQUEST_TEMPLATE.md).

## Reporting Issues

Use the GitHub issue templates for [bug reports](.github/ISSUE_TEMPLATE/bug_report.md) and [feature requests](.github/ISSUE_TEMPLATE/feature_request.md). Please redact personal usernames, absolute home paths, and real endpoint GUIDs before pasting logs or configs.
