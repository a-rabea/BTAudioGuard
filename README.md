<p align="center">
  <img src="docs/assets/readme-header.svg" alt="BTAudioGuard banner showing the dark-navy routing switch logo, wordmark, v0.1.0-alpha tag, and a routing monitor card switching Console and Multimedia playback to Bluetooth A2DP while placing FxSound and desktop speakers on standby" width="100%" />
</p>

<p align="center">
  <strong>Automatic Bluetooth audio switching for Windows, with intelligent FxSound management.</strong>
</p>

<p align="center">
  <a href="CHANGELOG.md"><code>v0.1.0-alpha</code></a> ·
  <a href="#build--run">Build &amp; Run</a> ·
  <a href="#current-test-results">Test Results</a> ·
  <a href="KNOWN-LIMITATIONS.md">Known Limitations</a> ·
  <a href="CONTRIBUTING.md">Contributing</a> ·
  <a href="LICENSE">MIT License</a>
</p>

> [!WARNING]
> **Experimental Alpha (`v0.1.0-alpha`)** — BTAudioGuard is **not** a stable general-purpose release. It has been thoroughly validated on **one** Windows 11 hardware configuration so far, relies on an undocumented Windows COM interface (`IPolicyConfig`), and uses FxSound CLI behavior empirically verified only against FxSound `1.2.16.0`. Please review [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md) before using it.

---

## The Problem

When **FxSound** is closed on Windows 11, connecting Bluetooth earbuds or headphones usually switches playback automatically, and disconnecting returns audio to your desktop speakers.

When **FxSound is running**, its virtual playback endpoint (`FxSound Speakers`) can retain or reclaim the default playback role — even when FxSound processing is toggled OFF — leaving music playing out of your desktop speakers after your earbuds connect.

## The Solution

**BTAudioGuard** sits quietly in your Windows system tray and coordinates Windows Core Audio default routing with FxSound's own command-line interface:

- **Connect your Bluetooth A2DP headphones/earbuds** → disables FxSound processing only if it was ON, records ownership first, and switches `Console` and `Multimedia` playback to your headphones.
- **Disconnect your headphones** → restores FxSound's physical speaker output, re-enables processing only when BTAudioGuard disabled it, and verifies Windows default routing and FxSound state.

No manual tray clicks, no closing FxSound, no polling loops, and no registry edits.

---

## Highlights

| Capability | Design |
|---|---|
| **Event-Driven Core Audio** | Listens to `IMMNotificationClient` events with a one-shot debounce (`650 ms` default). Zero polling loops or recurring timers. |
| **Ownership-Safe FxSound Control** | Tracks `none` / `pending_restore` / `relinquished` atomically in `state.json`. Never relaunches FxSound if you closed it, and never overrides a manual OFF or ON choice. |
| **Property-First Bluetooth Detection** | Prefers Core Audio transport properties (`BTHHFENUM`, Bluetooth SIG UUIDs, `FormFactor`) over marketing-name keywords to distinguish A2DP stereo from Hands-Free (HFP/HSP). |
| **Opt-In Communications Role** | `switchCommunicationsRole` defaults to `false`, keeping your VoIP/call device under Windows control unless you opt in. |
| **Audio Bridge Health Probing** | When reconciling a manually enabled FxSound state during active playback, checks virtual input and physical output peak meters plus FxSound's render session rather than trusting `power=true` alone. |
| **Lightweight & Private** | Built with Windows' built-in `.NET Framework 4.8` compiler (`csc.exe`). Zero external dependencies, zero admin requirement, zero registry edits, zero telemetry. |

---

## How It Works

### On Bluetooth Connect
1. Receives an endpoint state change via `IMMNotificationClient` and coalesces rapid events with a one-shot debounce.
2. Checks whether FxSound is running and queries `FxSound.exe --status`:
   - **Closed:** Never launches FxSound.
   - **Already OFF:** Preserves that state and does not claim ownership.
   - **ON:** Atomically persists `pending_restore` **before** running `FxSound.exe --power=0 --run_minimized`.
3. Switches Windows `Console` and `Multimedia` defaults to the configured Bluetooth A2DP endpoint and verifies both roles.
4. Leaves `Communications` untouched unless `switchCommunicationsRole` is enabled (connect only; disconnect always leaves `eCommunications` to Windows).

### On Bluetooth Disconnect
1. Verifies the configured desktop speaker endpoint is active (if unavailable, defers restoration until it arrives).
2. Reconciles live FxSound state with `state.json`:
   - **`pending_restore` + FxSound running:** Restores FxSound's output (`--output`), re-enables processing (`--power=1`), verifies defaults on `FxSound Speakers`, and clears ownership (`none`).
   - **User exited FxSound:** Never relaunches it; routes `Console` and `Multimedia` directly to desktop speakers and clears ownership.
   - **User turned FxSound OFF (or disabled FxSound management):** Preserves that preference and routes directly to desktop speakers.
   - **User manually turned FxSound ON while connected:** Respects that choice, verifies defaults point to `FxSound Speakers`, probes audio bridge health during active playback, and relinquishes ownership without unnecessary CLI toggles. If a broken half-open bridge is confirmed across multiple samples on an active, unmuted output, BTAudioGuard performs **at most one** controlled power-cycle recovery (`--power=0` → `--output` → `--power=1`), falling back safely off the virtual endpoint if recovery fails.

### Startup & Resume Reconciliation
On application startup (including at logon when configured to start automatically) or resume from sleep, BTAudioGuard compares live endpoint states against persisted `state.json` so a crash or restart while headphones were connected does not leave FxSound stranded in the OFF state.

---

## Architecture

<p align="center">
  <img src="docs/assets/architecture.svg" alt="BTAudioGuard architecture diagram showing an MTA worker thread receiving IMMNotificationClient events and running DeviceClassifier, feeding a one-shot debounce timer, startup and resume reconciliation, and the none/pending_restore/relinquished ownership state machine inside GuardEngine, connected to CoreAudioBackend, FxSoundBackend, an STA WinForms tray and settings UI, and local config.json, state.json, and guard.log files" width="100%" />
</p>

### Observed Windows Endpoint Preference (`Level`) Behavior

Microsoft documents Windows `MMDevices` endpoint `Level` values as a per-role preference tree of previous default-device choices. On our Windows 11 test machine, after FxSound changed default endpoints, Windows appeared to retain preference levels favoring the desktop speakers / `FxSound Speakers` over a reconnecting Bluetooth endpoint.

> [!NOTE]
> This is an **empirical observation from one Windows 11 machine**, not a universal behavior guarantee or an officially documented root cause from Microsoft. BTAudioGuard never writes to `MMDevices` `Level` values or any other registry keys.

---

## Requirements & Compatibility

- **OS:** Windows 11 (x64). Other Windows versions have not been tested.
- **Compiler / Runtime:** Built-in `.NET Framework 4.8` (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) and Windows PowerShell 5.1. No Visual Studio or .NET SDK required.
- **FxSound (optional):** CLI behavior empirically verified **only** on FxSound **`1.2.16.0`**.
- **Hardware:** One Bluetooth A2DP playback device and one wired/desktop speaker playback device.

---

## Build & Run

### 1. Build and run all 51 automated self-tests

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Compiles `.\bin\BTAudioGuard.exe` (headless x64 WinForms tray app) and `.\bin\BTAudioGuard.Tests.exe`, then executes all 51 deterministic self-tests.

### 2. Launch with the settings window

```powershell
.\bin\BTAudioGuard.exe --show-settings
```

Select your Bluetooth A2DP playback device, desktop speakers, and preferences, then click **Save & Apply**. Clicking **Minimize to tray** (or closing the window) keeps background monitoring running; choose **Exit** from the system tray menu to stop BTAudioGuard cleanly.

### Optional Safe Flags for Testing

- `.\bin\BTAudioGuard.exe --dev-ui` — Launches the UI in **dry-run mode** with an isolated mutex and `..\dev-data\` directory (**zero** routing or FxSound changes).
- `.\bin\BTAudioGuard.exe --show-settings --data-dir=C:\path\to\isolated-dir` — Runs in real mode with isolated `config.json`, `state.json`, `guard.log`, mutex, and stop event.

---

## Current Test Results

### Automated Self-Tests: `51 / 51 PASSED`
Deterministic, hardware-independent tests covering configuration/state schema migration, validation, A2DP vs. HFP/HSP classification, duplicate endpoint disambiguation, crash/resume recovery, ownership relinquishment, manual FxSound ON handling, Communications opt-in behavior, permanent `IPolicyConfig` COM error detection, `WinVerifyTrust` executable checks, audio bridge-health evaluation, and single-attempt reset/fallback logic.

### Physical Validation (Single Windows 11 Machine)
Tested on one Windows 11 desktop with a TP-Link UB500 adapter, Soundcore Life P2 Mini (A2DP), Realtek desktop speakers, a USB PnP communications device, and FxSound `1.2.16.0`:

| Test Scenario | Status | Observed Result |
|---|---|---|
| Settings UI, persistence & migration (Test F) | **Pass** | Preferences persisted cleanly; `switchCommunicationsRole` defaults to `false` |
| Normal connect (Test A) | **Pass (caveat)** | Routing & FxSound OFF completed in ~1.0–1.1 s; existing `mpc-hc64` stream needed pause/resume |
| Normal disconnect (Test A) | **Pass** | Audio returned to Realtek via FxSound ON in ~1.0–1.4 s |
| User-disabled FxSound preserved (Test B) | **Pass** | FxSound stayed OFF through connect and disconnect |
| Communications role untouched (Test C) | **Pass** | Zero Role 2 modifications when `switchCommunicationsRole=false` |
| Ownership relinquishment (Test D) | **Pass** | Unchecking FxSound management while connected prevented unexpected re-enable |
| Manual FxSound ON while connected (Test E) | **Pass** | Healthy bridge verified live (`virtualPeak=0.0973–0.2445`, `physicalPeak=0.4398–0.9659`, `fxRenderSessionActive=True`) |
| Broken-bridge power-cycle recovery | **Unit-tested only** | Not yet deliberately triggered in a successful physical recovery test |

---

## Known Limitations

Key caveats in `v0.1.0-alpha` (full details in [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md)):

- Existing playback streams in players like MPC-HC may require pause/resume on Bluetooth connect.
- `IPolicyConfig` is an undocumented Windows COM interface and could change in future OS updates.
- FxSound CLI integration is verified only against version `1.2.16.0`.
- Bluetooth profile classification can vary across adapters and drivers.
- Validated thoroughly on only one physical Windows 11 configuration.
- Controlled bridge-reset recovery is unit-tested but has not yet been deliberately triggered in a live physical recovery test.

---

## Roadmap

Planned direction — not committed dates or guarantees:

- **`v0.1.0-alpha` (current):** Clean open-source baseline, WinForms tray & settings UI, 51 self-tests, single-machine validation.
- **`v0.2.0` (planned):** Broader community hardware testing (multiple Bluetooth adapters/headsets & FxSound versions), live verification of broken-bridge recovery, minor code hygiene (test warning cleanup, safer shared log reads), and clearer diagnostics export.
- **`v0.3.0` (exploratory):** Optional startup task helper, signed release packaging / installer evaluation, and improved handling for existing media playback sessions.

---

## Contributing, Security & License

- **Contributing:** See [CONTRIBUTING.md](CONTRIBUTING.md) for build conventions, testing rules, and how to submit issues or pull requests.
- **Security:** See [SECURITY.md](SECURITY.md) for the security model (`WinVerifyTrust`, zero elevation, no registry writes) and reporting guidance.
- **Changelog:** See [CHANGELOG.md](CHANGELOG.md).
- **License:** Released under the [MIT License](LICENSE).
