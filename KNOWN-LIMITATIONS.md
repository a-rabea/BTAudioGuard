# Known Limitations (`v0.1.0-alpha`)

BTAudioGuard is an experimental alpha utility. Please review these limitations before relying on it for daily audio routing. For general setup and architecture, see [README.md](README.md).

## 1. Existing playback streams in MPC-HC may need pause/resume on connect

When Bluetooth earbuds connect, Windows switches the default playback device away from `FxSound Speakers`. Because the FxSound virtual endpoint stays `ACTIVE` in Windows, some media players (observed with `mpc-hc64`) keep their already-open audio stream bound to the virtual endpoint until playback is paused and resumed (or stopped and restarted).

On disconnect, the Bluetooth endpoint becomes `UNPLUGGED`, which invalidates the stream and typically prompts the player to follow the restored default automatically.

## 2. `IPolicyConfig` is an undocumented Windows interface

Windows does not expose a documented public SDK API for programmatically setting the default playback device. BTAudioGuard uses the widely known undocumented COM interface `IPolicyConfig` (`CLSID {870AF99C-171D-4F9E-AF0D-E63DF40C2BC9}`, `IID {F8679F50-850A-41CF-9C72-430F290290C8}`, vtable slot 13).

Future Windows updates could alter or remove this interface. When permanent COM errors occur (`E_NOINTERFACE`, `REGDB_E_CLASSNOTREG`, `E_NOTIMPL`, or `CLASS_E_CLASSNOTAVAILABLE`), BTAudioGuard fails fast instead of retrying endlessly or touching the registry directly.

## 3. FxSound CLI behavior verified only on `1.2.16.0`

BTAudioGuard drives FxSound exclusively through its command-line interface (`--status`, `--power=0`, `--power=1`, `--output="..."`, `--run_minimized`) and reads `%APPDATA%\FxSound\status.json`.

This behavior has only been empirically tested against **FxSound `1.2.16.0`**. Earlier or newer releases may change flags, status output timing, JSON schema, or default-reclaim behavior. Startup diagnostics warn when a version older than `1.2.16.0` is detected.

## 4. Bluetooth profile classification varies across hardware and drivers

BTAudioGuard prefers Windows Core Audio endpoint properties (`BTHHFENUM`, Bluetooth SIG service UUIDs for A2DP Sink vs. HFP/HSP, and `PKEY_AudioEndpoint_FormFactor`) over marketing-name keyword matching to avoid rejecting A2DP headphones that include "Headset" in their name.

Real-world Bluetooth stacks, dongles, and vendor drivers can populate inconsistent metadata. Where metadata is genuinely ambiguous, BTAudioGuard marks the endpoint as ambiguous rather than guessing.

## 5. Single physical hardware configuration validated

Thorough end-to-end physical validation has been completed on **only one Windows 11 setup** (a desktop PC with a TP-Link UB500 Bluetooth adapter, Soundcore Life P2 Mini earbuds, Realtek desktop speakers, a USB PnP communications device, and FxSound `1.2.16.0`).

Compatibility with other Windows versions, Bluetooth adapters, multi-headset setups, docking stations, HDMI/DisplayPort audio switching, or other audio enhancers has not been verified.

## 6. Controlled FxSound bridge-reset recovery not yet triggered live

During earlier testing, FxSound `1.2.16.0` occasionally entered a half-open state (`power=true`, virtual capture session active, physical render session inactive, silent physical output). BTAudioGuard includes:

- Multi-sample audio bridge health probing (`ProbeAudioBridgeHealth`).
- A single controlled recovery sequence (`--power=0` → wait → `--output` → wait → `--power=1`) triggered **only** when a broken bridge is confirmed during active playback against an active, unmuted physical endpoint.
- A mandatory fallback away from the dead virtual endpoint with post-fallback reclaim detection if recovery fails.

This recovery and fallback logic is verified by **automated unit tests (Tests 47–51)**, and live bridge health probing has been verified during healthy playback. However, because FxSound did not enter that half-open state during the final physical retest, the controlled power-cycle recovery path has **not yet been deliberately triggered in a successful physical recovery test**.

## 7. Other practical notes

- **No installer or auto-update yet:** Built manually with Windows' built-in `.NET Framework 4.8` compiler (`csc.exe`).
- **Communications role is opt-in:** `switchCommunicationsRole` defaults to `false` so VoIP/communications devices remain under Windows control unless you explicitly enable it.
- **No registry edits or driver changes:** BTAudioGuard never edits `MMDevices` registry keys or modifies audio drivers.
- **Single-instance user-session utility:** Runs per interactive user session via a named mutex and stop event.
- **Log file sharing:** If an external tool opens `guard.log` without `FileShare.ReadWrite`, concurrent log appends may be skipped to avoid blocking audio routing.
