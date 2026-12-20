# Changelog

All notable changes to BTAudioGuard are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0-alpha] - 2026-12-20

Initial public source release candidate of BTAudioGuard — an experimental Windows utility for automatic Bluetooth A2DP audio switching with FxSound management.

### Added
- **Event-driven routing engine (`GuardEngine`):** Subscribes to Windows Core Audio `IMMNotificationClient` notifications on a dedicated MTA thread with non-blocking callbacks and one-shot debouncing (default `650 ms`).
- **FxSound CLI integration (`FxSoundBackend`):** Integrates with FxSound `1.2.16.0` via `--status`, `--power=0/1`, `--output`, and `--run_minimized`, including stale `status.json` rejection, path syntax validation, CLI argument escaping, and `WinVerifyTrust` Authenticode verification.
- **Explicit ownership state machine (`state.json`, schema v2):** Tracks `none`, `pending_restore`, and `relinquished` with persist-before-disable ordering, crash/logon/resume reconciliation, and preservation of user-closed and user-modified FxSound states.
- **Audio bridge health probing (`ProbeAudioBridgeHealth`):** Measures paired virtual/physical peak meters, physical mute/active state, and FxSound render session activity, with single-attempt controlled recovery and verified fallback (recovery path covered by unit tests).
- **Property-first Bluetooth classification (`DeviceClassifier`):** Prefers Core Audio transport properties (`BTHHFENUM`, Bluetooth SIG service UUIDs, `FormFactor`) over marketing-name keyword matching, with explicit ambiguous classification.
- **Opt-in Communications role (`switchCommunicationsRole`):** Defaults to `false` so VoIP/communications devices remain untouched unless explicitly enabled. Includes schema migration from v1 configs.
- **Native WinForms tray & settings UI (`TrayAppContext`, `SettingsForm`):** Headless background operation, clean minimize-to-tray, inline save feedback, status banner colors, single-instance user-session mutex, named stop event, global exception logging, and `SessionEnding` handling.
- **Zero-dependency build & test suite (`build.ps1`, `tests/SelfTests.cs`):** Built with Windows' built-in `.NET Framework 4.8` compiler (`csc.exe`) with **51 deterministic automated self-tests** using synthetic endpoint GUIDs.
- **Documentation & repository assets:** `README.md`, `KNOWN-LIMITATIONS.md`, `CONTRIBUTING.md`, `SECURITY.md`, MIT `LICENSE`, `.github/` issue and PR templates, and original SVG/PNG visual identity assets.

### Known Limitations
See [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md) for current alpha caveats (including MPC-HC connect-time stream handoff, undocumented `IPolicyConfig`, FxSound `1.2.16.0`-only testing, single-machine physical validation, and live trigger status of controlled bridge-reset recovery).
