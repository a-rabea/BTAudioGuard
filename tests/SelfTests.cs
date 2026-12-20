using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using BTAudioGuard;

namespace BTAudioGuard.Tests
{
    internal sealed class FakeAudioBackend : IAudioBackend
    {
        public List<AudioEndpointInfo> Endpoints = new List<AudioEndpointInfo>();
        public Dictionary<int, string> Defaults = new Dictionary<int, string>();
        public List<string> CallLog = new List<string>();
        public int SetDefaultCallCount;
        public bool FailSetDefault;
        public int FailSetDefaultHr = unchecked((int)0x80070005);
        public Queue<AudioBridgeHealthResult> BridgeProbeResults = new Queue<AudioBridgeHealthResult>();
        public AudioBridgeHealthResult BridgeProbeDefault = new AudioBridgeHealthResult { IsHealthy = true, Diagnostic = "Fake bridge healthy." };
        public string ReclaimToIdAfterFallback;
        private bool _fallbackSetSeen;
        private int _readsAfterFallback;
        public int RegisterThreadId = -1;
        public ApartmentState RegisterApartment = ApartmentState.Unknown;
        public int UnregisterThreadId = -1;
        public ApartmentState UnregisterApartment = ApartmentState.Unknown;
        public ManualResetEvent RegisteredEvent = new ManualResetEvent(false);
        public ManualResetEvent UnregisteredEvent = new ManualResetEvent(false);
        private Action<string> _onRenderDeviceChanged;

        public IList<AudioEndpointInfo> EnumerateRenderEndpoints()
        {
            List<AudioEndpointInfo> snapshot = Endpoints;
            List<AudioEndpointInfo> copy = new List<AudioEndpointInfo>(snapshot.Count);
            for (int i = 0; i < snapshot.Count; i++)
            {
                copy.Add(snapshot[i].Clone());
            }
            return copy;
        }

        public string GetDefaultEndpointId(int role)
        {
            if (_fallbackSetSeen && !string.IsNullOrEmpty(ReclaimToIdAfterFallback) && (role == 0 || role == 1))
            {
                _readsAfterFallback++;
                if (_readsAfterFallback > 2)
                {
                    Defaults[role] = ReclaimToIdAfterFallback;
                }
            }
            string val;
            return Defaults.TryGetValue(role, out val) ? val : null;
        }

        public bool SetDefaultEndpoint(string endpointId, int role, out int hr)
        {
            SetDefaultCallCount++;
            CallLog.Add("SetDefault:" + role + ":" + endpointId);
            if (FailSetDefault)
            {
                hr = FailSetDefaultHr;
                return false;
            }
            Defaults[role] = endpointId;
            if (!string.IsNullOrEmpty(ReclaimToIdAfterFallback) &&
                !string.Equals(endpointId, ReclaimToIdAfterFallback, StringComparison.OrdinalIgnoreCase) &&
                (role == 0 || role == 1))
            {
                _fallbackSetSeen = true;
                _readsAfterFallback = 0;
            }
            hr = 0;
            return true;
        }

        public AudioBridgeHealthResult ProbeAudioBridgeHealth(string virtualEndpointId, string physicalEndpointId)
        {
            if (BridgeProbeResults.Count > 0)
            {
                return BridgeProbeResults.Dequeue();
            }
            return BridgeProbeDefault;
        }

        public void RegisterNotifications(Action<string> onRenderDeviceChanged)
        {
            _onRenderDeviceChanged = onRenderDeviceChanged;
            RegisterThreadId = Thread.CurrentThread.ManagedThreadId;
            RegisterApartment = Thread.CurrentThread.GetApartmentState();
            RegisteredEvent.Set();
        }
        public void SimulateDeviceEvent(string deviceId)
        {
            Action<string> cb = _onRenderDeviceChanged;
            if (cb != null)
            {
                cb(deviceId);
            }
        }
        public void UnregisterNotifications()
        {
            _onRenderDeviceChanged = null;
            UnregisterThreadId = Thread.CurrentThread.ManagedThreadId;
            UnregisterApartment = Thread.CurrentThread.GetApartmentState();
            UnregisteredEvent.Set();
        }
        public void Dispose()
        {
            RegisteredEvent.Dispose();
            UnregisteredEvent.Dispose();
        }
    }

    internal sealed class FakeFxSoundBackend : IFxSoundBackend
    {
        public bool Installed = true;
        public bool Running = true;
        public bool Power = true;
        public string SelectedOutput = string.Empty;
        public List<string> CallLog = new List<string>();
        public string StateFileToCheck;
        public bool? FlagSeenBeforeDisable;
        public bool FailDisable;
        public bool FailRestore;
        public bool FailQueryStatus;
        public bool IgnoreOutputSwitchOnRestore;
        public bool ExitOnFirstRestore;
        public int RestoreAttempts;
        public int ResetBridgeCallCount;
        public bool FailResetBridge;
        public string LastResetTargetOutput = string.Empty;
        public int QueryStatusCount;
        public int DropPowerFromQueryNumber = -1;
        public FxSoundVersionInfo VersionInfo = FxSoundVersionDiagnostics.Evaluate("1.2.16.0", true);

        public string ExecutablePath { get { return Installed ? @"C:\Fake\FxSound.exe" : string.Empty; } }
        public void SetConfiguredPath(string exePath) { }
        public bool IsInstalled() { return Installed; }
        public bool IsRunning() { return Running; }
        public FxSoundVersionInfo GetVersionInfo() { return VersionInfo; }

        public FxSoundStatus QueryStatus()
        {
            if (!Running) return null;
            QueryStatusCount++;
            CallLog.Add("QueryStatus");
            if (FailQueryStatus) return null;
            if (DropPowerFromQueryNumber > 0 && QueryStatusCount >= DropPowerFromQueryNumber)
            {
                Power = false;
            }
            FxSoundStatus st = new FxSoundStatus();
            st.Power = Power;
            st.SelectedOutput = SelectedOutput;
            return st;
        }

        public bool DisableProcessing()
        {
            CallLog.Add("DisableProcessing");
            if (!string.IsNullOrEmpty(StateFileToCheck) && File.Exists(StateFileToCheck))
            {
                string raw = File.ReadAllText(StateFileToCheck, Encoding.UTF8);
                FlagSeenBeforeDisable = raw.IndexOf("\"disabledByAgent\":true", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            if (FailDisable)
            {
                return false;
            }
            Power = false;
            return true;
        }

        public bool SelectOutput(string desktopFriendlyName)
        {
            CallLog.Add("SetOutput:" + desktopFriendlyName);
            SelectedOutput = desktopFriendlyName;
            return true;
        }

        public bool RestoreOutputAndEnable(string desktopFriendlyName)
        {
            RestoreAttempts++;
            CallLog.Add("SetOutput:" + desktopFriendlyName);
            CallLog.Add("EnableProcessing");
            if (ExitOnFirstRestore && RestoreAttempts == 1)
            {
                Running = false;
                return false;
            }
            if (FailRestore)
            {
                return false;
            }
            if (!IgnoreOutputSwitchOnRestore)
            {
                SelectedOutput = desktopFriendlyName;
            }
            Power = true;
            return true;
        }

        public bool ResetBridgeAndEnable(string targetOutputFriendlyName)
        {
            ResetBridgeCallCount++;
            LastResetTargetOutput = targetOutputFriendlyName ?? string.Empty;
            CallLog.Add("ResetBridge:" + LastResetTargetOutput);
            if (FailResetBridge)
            {
                return false;
            }
            SelectedOutput = targetOutputFriendlyName;
            Power = true;
            return true;
        }
    }

    internal static class Program
    {
        // Deterministic synthetic endpoint IDs used strictly as test fixtures.
        private const string FxSoundcoreId = "{0.0.0.00000000}.{10000000-0000-4000-8000-000000000001}";
        private const string FxSoundcoreName = "Headphones (Soundcore Life P2 Mini)";
        private const string FxSoundcoreHfpId = "{0.0.0.00000000}.{10000000-0000-4000-8000-000000000002}";
        private const string FxSoundcoreHfpName = "Headset (Soundcore Life P2 Mini Hands-Free)";
        private const string FxRealtekId = "{0.0.0.00000000}.{10000000-0000-4000-8000-000000000003}";
        private const string FxRealtekName = "Speakers (Realtek(R) Audio)";
        private const string FxVirtualId = "{0.0.0.00000000}.{10000000-0000-4000-8000-000000000004}";
        private const string FxVirtualName = "FxSound Speakers (FxSound Audio Enhancer)";
        private const string FxUsbId = "{0.0.0.00000000}.{10000000-0000-4000-8000-000000000005}";
        private const string FxUsbName = "Speakers (7- USB PnP Audio Device)";

        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "BTAudioGuard_SelfTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            try
            {
                Run("1. Valid config.json save/load round-trip", delegate { TestValidConfigRoundTrip(tempRoot); });
                Run("2. Missing config.json returns safe unconfigured defaults", delegate { TestMissingConfig(tempRoot); });
                Run("3. Malformed config.json fails safely", delegate { TestMalformedConfig(tempRoot); });
                Run("4. Config validation rejects invalid targets & HFP/FxSound", delegate { TestConfigValidation(); });
                Run("5. Device matching: primary ID & FriendlyName fallback after GUID change", delegate { TestDeviceMatchingFallback(); });
                Run("6. A2DP vs HFP/Hands-Free classification & exclusion", delegate { TestA2dpVsHfpExclusion(); });
                Run("7. Duplicate device names: single active disambiguation & multi-active ambiguity", delegate { TestDuplicateDeviceNames(); });
                Run("8. Atomic state.json persistence & reload", delegate { TestAtomicStatePersistence(tempRoot); });
                Run("9. Corrupt state.json safe recovery to false", delegate { TestCorruptStateRecovery(tempRoot); });
                Run("10. Crash recovery on startup & resume", delegate { TestCrashRecoveryStartupResume(tempRoot); });
                Run("11. FxSound ownership: user-OFF & user-closed preserved", delegate { TestFxSoundOwnership(tempRoot); });
                Run("12. Automatic switching disabled performs zero routing/FxSound calls", delegate { TestAutoSwitchDisabled(tempRoot); });
                Run("13. Missing Bluetooth endpoint fails safely", delegate { TestMissingBluetoothEndpoint(tempRoot); });
                Run("14. Missing desktop endpoint defers safely (never hijacks USB)", delegate { TestMissingDesktopEndpoint(tempRoot); });
                Run("15. Ordering invariants: persist-before-disable, sequential restore, Comm untouched", delegate { TestOrderingInvariants(tempRoot); });
                Run("16. FxSound CLI output argument sanitization", delegate { TestCliArgumentBuilder(); });
                Run("17. Fault injection: disable rollback & unverified restore retention", delegate { TestFaultInjection(tempRoot); });
                Run("18. C1: Tray-only RequestExit & background status marshal cleanly without SettingsForm handle", delegate { TestTrayOnlyShutdownAndMarshaling(tempRoot); });
                Run("19. C2: CoreAudio notifications registered & unregistered on same MTA worker thread", delegate { TestMtaNotificationOwnership(tempRoot); });
                Run("20. C2: Live read-only CoreAudio STA/MTA concurrency exits without deadlock", delegate { TestLiveCoreAudioStaMtaConcurrency(tempRoot); });
                Run("21. C3: Stale status.json is rejected on timeout and accepted when refreshed", delegate { TestStaleStatusRejected(tempRoot); });
                Run("22. C3: FxSound exiting mid-disconnect stops retrying and routes to desktop", delegate { TestFxSoundExitMidDisconnect(tempRoot); });
                Run("23. C4: Executable path syntax & Authenticode trust validation", delegate { TestFxSoundTrustValidation(tempRoot); });
                Run("24. C4: CLI argument escaping strips control chars/quotes and escapes trailing backslashes", delegate { TestCliArgumentEscaping(); });
                Run("25. H1: Inactive FxSound virtual endpoint routes to desktop without enabling FxSound", delegate { TestInactiveFxSoundEndpointRestore(tempRoot); });
                Run("26. H2: Deferred desktop recovery triggers on desktop arrival and ignores when BT connected", delegate { TestDeferredDesktopRecovery(tempRoot); });
                Run("27. H2: Failed routing attempt is retried on next device event without suppression", delegate { TestFailedRoutingRetry(tempRoot); });
                Run("28. H2: Rapid duplicate/flapping device events debounce to single clean transition", delegate { TestRapidDeviceNotificationsDebounce(tempRoot); });
                Run("29. H3: Valid A2DP headphones with 'Headset' in marketing name are accepted", delegate { TestA2dpMarketingHeadsetNameAccepted(); });
                Run("30. H3: Genuine HFP/HSP endpoints are excluded by transport, UUID, and FormFactor", delegate { TestGenuineHfpExcluded(); });
                Run("31. H3: Non-English A2DP accepted via properties; ambiguous metadata marked explicitly", delegate { TestNonEnglishAndAmbiguousClassification(); });
                Run("32. H4: eCommunications remains untouched when switchCommunicationsRole is false", delegate { TestCommunicationsUntouchedWhenFalse(tempRoot); });
                Run("33. H4: eCommunications switches on connect (untouched on disconnect) when true", delegate { TestCommunicationsSwitchedWhenTrue(tempRoot); });
                Run("34. H4: Legacy v1 config migrates safely with default false; unsupported schema rejected", delegate { TestLegacyConfigMigrationAndSchemaValidation(tempRoot); });
                Run("35. H5: Disabling AutoSwitchEnabled relinquishes pending ownership without enabling FxSound", delegate { TestDisableAutoSwitchRelinquishesOwnership(tempRoot); });
                Run("36. H5: Disabling FxSoundEnabled or both relinquishes; unrelated edits preserve pending ownership", delegate { TestDisableFxSoundAndBothRelinquishes(tempRoot); });
                Run("37. H5: Ownership state v1->v2 migration and persistence across restarts", delegate { TestOwnershipPersistenceAcrossRestarts(tempRoot); });
                Run("38. H5: Manual FxSound ON relinquishes; unreadable status preserves pending ownership", delegate { TestManualFxSoundOverrideAndAmbiguity(tempRoot); });
                Run("39. H6: FxSound version diagnostics and startup warning logging", delegate { TestFxSoundVersionDiagnostics(tempRoot); });
                Run("40. H6: Permanent IPolicyConfig errors abort without retry; transient errors retry", delegate { TestPermanentVsTransientCoreAudioErrors(tempRoot); });
                Run("41. Manual FxSound ON with bypassed defaults routes Console/Multimedia to FxSound virtual", delegate { TestManualFxOnRoutesBypassedDefaults(tempRoot); });
                Run("42. Manual FxSound ON with defaults already on FxSound makes zero routing or power calls", delegate { TestManualFxOnAlreadyRoutedToFx(tempRoot); });
                Run("43. Manual FxSound ON routing failures retain pending_restore (transient retry, permanent abort)", delegate { TestManualFxOnRoutingFailures(tempRoot); });
                Run("44. Manual FxSound ON with stale disconnected BT output updates output without toggling power", delegate { TestManualFxOnStaleBluetoothOutput(tempRoot); });
                Run("45. Manual FxSound ON with available unrelated output preserves selected_output", delegate { TestManualFxOnPreservesAvailableOutput(tempRoot); });
                Run("46. Manual FxSound ON dropping power post-route retains pending_restore and prevents black hole", delegate { TestManualFxOnDropsPowerPostRoute(tempRoot); });
                Run("47. Broken bridge where single recovery fails falls back off FxVirtual and refuses retry loop", delegate { TestBrokenBridgeRecoveryFailsAndNoLoop(tempRoot); });
                Run("48. Broken bridge where single recovery succeeds verifies active render session and relinquishes", delegate { TestBrokenBridgeRecoverySucceeds(tempRoot); });
                Run("49. Temporary audio gaps, muted output, and idle silence never trigger false recovery", delegate { TestAudioBridgeGapsAndMutedNoFalseRecovery(tempRoot); });
                Run("50. Fallback detects FxSound reclaiming Windows defaults within settle window", delegate { TestFallbackDetectsFxSoundReclaim(tempRoot); });
                Run("51. User-selected available unrelated output preserved during broken-bridge recovery", delegate { TestBrokenBridgePreservesUserOutput(tempRoot); });
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }

            Console.WriteLine("========================================");
            Console.WriteLine(string.Format("SELF-TESTS COMPLETE: {0} PASSED, {1} FAILED", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static string SubDir(string root, string name)
        {
            string p = Path.Combine(root, name);
            Directory.CreateDirectory(p);
            return p;
        }

        private static GuardConfig MakeValidConfig()
        {
            GuardConfig cfg = new GuardConfig();
            cfg.BluetoothDeviceId = FxSoundcoreId;
            cfg.BluetoothDeviceName = FxSoundcoreName;
            cfg.DesktopDeviceId = FxRealtekId;
            cfg.DesktopDeviceName = FxRealtekName;
            cfg.AutoSwitchEnabled = true;
            cfg.FxSoundEnabled = true;
            return cfg;
        }

        private static List<AudioEndpointInfo> MakeStandardEndpoints(uint btState, uint realtekState)
        {
            return new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify(FxSoundcoreId, FxSoundcoreName, "Headphones", "BTHENUM", btState),
                DeviceClassifier.Classify(FxSoundcoreHfpId, FxSoundcoreHfpName, "Headset", "BTHHFENUM", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify(FxRealtekId, FxRealtekName, "Speakers", "HDAUDIO", realtekState),
                DeviceClassifier.Classify(FxVirtualId, FxVirtualName, "FxSound Speakers", "ROOT", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify(FxUsbId, FxUsbName, "Speakers", "USB", AudioConstants.DEVICE_STATE_ACTIVE)
            };
        }

        private static GuardEngine MakeEngine(
            string dir,
            FakeAudioBackend audio,
            FakeFxSoundBackend fx,
            GuardConfig cfg,
            bool initialDisabledByAgent)
        {
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), AudioConstants.DefaultMaxLogBytes);
            ConfigStore configStore = new ConfigStore(Path.Combine(dir, "config.json"), logger);
            StateStore stateStore = new StateStore(Path.Combine(dir, "state.json"), logger);
            string err;
            Assert(configStore.Save(cfg, out err), "Setup Save config failed: " + err);
            Assert(stateStore.SetDisabledByAgent(initialDisabledByAgent), "Setup SetDisabledByAgent failed.");
            fx.StateFileToCheck = Path.Combine(dir, "state.json");
            GuardEngine engine = new GuardEngine(audio, fx, configStore, stateStore, logger, false, false);
            engine.LoadInitialConfigAndState();
            return engine;
        }

        private static void TestValidConfigRoundTrip(string root)
        {
            string dir = SubDir(root, "t1");
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            ConfigStore store = new ConfigStore(Path.Combine(dir, "config.json"), logger);

            GuardConfig cfg = MakeValidConfig();
            cfg.DebounceMs = 800;
            cfg.MaxLogBytes = 32768;
            string err;
            Assert(store.Save(cfg, out err), "Save failed: " + err);

            ConfigLoadResult loaded = store.Load();
            Assert(loaded.Exists && loaded.IsValid, "Load should be valid and exist.");
            Assert(loaded.Config.BluetoothDeviceId == FxSoundcoreId, "BT ID mismatch.");
            Assert(loaded.Config.DesktopDeviceName == FxRealtekName, "Desktop name mismatch.");
            Assert(loaded.Config.AutoSwitchEnabled, "AutoSwitch should be true.");
            Assert(loaded.Config.DebounceMs == 800, "DebounceMs mismatch.");
            Assert(loaded.Config.MaxLogBytes == 32768, "MaxLogBytes mismatch.");
        }

        private static void TestMissingConfig(string root)
        {
            string dir = SubDir(root, "t2");
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            ConfigStore store = new ConfigStore(Path.Combine(dir, "missing.json"), logger);
            ConfigLoadResult loaded = store.Load();
            Assert(!loaded.Exists && loaded.IsValid, "Missing config should return Exists=false, IsValid=true.");
            Assert(!loaded.Config.AutoSwitchEnabled, "Default AutoSwitchEnabled must be false.");
        }

        private static void TestMalformedConfig(string root)
        {
            string dir = SubDir(root, "t3");
            string path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{ broken json !!!", Encoding.UTF8);
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            ConfigStore store = new ConfigStore(path, logger);
            ConfigLoadResult loaded = store.Load();
            Assert(loaded.Exists && !loaded.IsValid, "Malformed config must report Exists=true, IsValid=false.");
            Assert(!loaded.Config.AutoSwitchEnabled, "Malformed config must disable auto-switch.");
        }

        private static void TestConfigValidation()
        {
            string err;
            GuardConfig emptyBt = MakeValidConfig();
            emptyBt.BluetoothDeviceName = "";
            Assert(!emptyBt.Validate(out err), "Empty BT name should fail.");

            GuardConfig same = MakeValidConfig();
            same.DesktopDeviceId = FxSoundcoreId;
            same.DesktopDeviceName = FxSoundcoreName;
            Assert(!same.Validate(out err), "Same BT/Desktop should fail.");

            GuardConfig hfpBt = MakeValidConfig();
            hfpBt.BluetoothDeviceName = FxSoundcoreHfpName;
            Assert(!hfpBt.Validate(out err), "HFP endpoint must be rejected as BT target.");

            GuardConfig fxDesk = MakeValidConfig();
            fxDesk.DesktopDeviceName = FxVirtualName;
            Assert(!fxDesk.Validate(out err), "FxSound virtual endpoint must be rejected as desktop target.");
        }

        private static void TestDeviceMatchingFallback()
        {
            string newGuid = "{0.0.0.00000000}.{11111111-2222-3333-4444-555555555555}";
            List<AudioEndpointInfo> list = new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify(newGuid, "Headphones (Sony WH-1000XM5)", "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify("{0.0.0.00000000}.{99999999-0000-0000-0000-000000000000}", "Headset (Sony WH-1000XM5)", "Headset", "BTHHFENUM", AudioConstants.DEVICE_STATE_ACTIVE)
            };

            EndpointMatchResult m = DeviceMatcher.Match(list, "{0.0.0.00000000}.{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", "Headphones (Sony WH-1000XM5)", true, true);
            Assert(m.Found && !m.Ambiguous && m.Endpoint.Id == newGuid, "Fallback by FriendlyName should find non-Soundcore BT A2DP endpoint.");
        }

        private static void TestA2dpVsHfpExclusion()
        {
            AudioEndpointInfo a2dp = DeviceClassifier.Classify(FxSoundcoreId, FxSoundcoreName, "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE);
            AudioEndpointInfo hfp1 = DeviceClassifier.Classify(FxSoundcoreHfpId, FxSoundcoreHfpName, "Headset", "BTHHFENUM", AudioConstants.DEVICE_STATE_ACTIVE);
            AudioEndpointInfo hfp2 = DeviceClassifier.Classify("{0.0.0.00000000}.{12345678-1234-1234-1234-123456789012}", "Headset (Generic BT)", "Headset", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE);
            AudioEndpointInfo fx = DeviceClassifier.Classify(FxVirtualId, FxVirtualName, "FxSound Speakers", "ROOT", AudioConstants.DEVICE_STATE_ACTIVE);
            AudioEndpointInfo usb = DeviceClassifier.Classify(FxUsbId, FxUsbName, "Speakers", "USB", AudioConstants.DEVICE_STATE_ACTIVE);

            Assert(a2dp.IsBluetoothA2dp && !a2dp.IsHandsFree, "A2DP should classify as BT A2DP.");
            Assert(hfp1.IsHandsFree && !hfp1.IsBluetoothA2dp, "BTHHFENUM should classify as HFP.");
            Assert(hfp2.IsHandsFree && !hfp2.IsBluetoothA2dp, "BT Headset should classify as HFP.");
            Assert(fx.IsFxSoundVirtual && !fx.IsDesktopCandidate, "FxSound must not be desktop candidate.");
            Assert(!usb.IsBluetoothA2dp && usb.IsDesktopCandidate, "USB speaker must not be classified as BT.");
        }

        private static void TestDuplicateDeviceNames()
        {
            List<AudioEndpointInfo> oneActive = new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000001}", "Headphones (AirPods)", "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_UNPLUGGED),
                DeviceClassifier.Classify("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000002}", "Headphones (AirPods)", "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE)
            };
            EndpointMatchResult r1 = DeviceMatcher.Match(oneActive, "", "Headphones (AirPods)", true, true);
            Assert(r1.Found && !r1.Ambiguous && r1.Endpoint.Id.EndsWith("0002}"), "Should disambiguate single active duplicate.");

            List<AudioEndpointInfo> twoActive = new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000001}", "Headphones (AirPods)", "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000002}", "Headphones (AirPods)", "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE)
            };
            EndpointMatchResult r2 = DeviceMatcher.Match(twoActive, "", "Headphones (AirPods)", true, true);
            Assert(!r2.Found && r2.Ambiguous, "Two active identical endpoints must fail safely as Ambiguous.");
        }

        private static void TestAtomicStatePersistence(string root)
        {
            string dir = SubDir(root, "t8");
            string path = Path.Combine(dir, "state.json");
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            StateStore s1 = new StateStore(path, logger);
            Assert(!s1.Load(), "Missing state should load false.");
            Assert(s1.SetDisabledByAgent(true), "Set true failed.");
            Assert(!File.Exists(path + ".tmp"), "Temp file should be removed after atomic move.");

            StateStore s2 = new StateStore(path, logger);
            Assert(s2.Load(), "Reloaded state should be true.");
            Assert(s2.SetDisabledByAgent(false), "Set false failed.");

            StateStore s3 = new StateStore(path, logger);
            Assert(!s3.Load(), "Reloaded state should be false.");
        }

        private static void TestCorruptStateRecovery(string root)
        {
            string dir = SubDir(root, "t9");
            string path = Path.Combine(dir, "state.json");
            File.WriteAllText(path, "{\"disabledByAgent\":\"not-a-bool\"}", Encoding.UTF8);
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            StateStore s = new StateStore(path, logger);
            Assert(!s.Load(), "Corrupt state must fail safe to false.");
        }

        private static void TestCrashRecoveryStartupResume(string root)
        {
            // Case A: Disconnected + disabledByAgent=true on startup -> restores FxSound & clears flag
            string dirA = SubDir(root, "t10a");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioA.Defaults[0] = FxVirtualId;
            audioA.Defaults[1] = FxVirtualId;
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = false;
            fxA.SelectedOutput = FxUsbName;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("startup");
                Assert(fxA.Power, "Startup recovery should restore FxSound power=true.");
                Assert(fxA.SelectedOutput == FxRealtekName, "Startup recovery should restore Realtek output.");
                Assert(!new StateStore(Path.Combine(dirA, "state.json"), new GuardLogger(Path.Combine(dirA, "guard.log"), 51200)).Load(),
                    "Flag must be cleared after verified recovery.");
            }

            // Case B: Connected + disabledByAgent=true on resume -> keeps FxSound OFF & retains flag
            string dirB = SubDir(root, "t10b");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;
            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                e.RunReconcileSync("resume");
                Assert(!fxB.Power, "Connected resume must keep FxSound OFF.");
                Assert(new StateStore(Path.Combine(dirB, "state.json"), new GuardLogger(Path.Combine(dirB, "guard.log"), 51200)).Load(),
                    "Connected resume must retain disabledByAgent=true.");
            }

            // Case C: Disconnected + disabledByAgent=false on startup -> no-op
            string dirC = SubDir(root, "t10c");
            FakeAudioBackend audioC = new FakeAudioBackend();
            audioC.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxC = new FakeFxSoundBackend();
            fxC.Power = false;
            using (GuardEngine e = MakeEngine(dirC, audioC, fxC, MakeValidConfig(), false))
            {
                e.RunReconcileSync("startup");
                Assert(!fxC.Power, "Startup with flag=false must not enable FxSound.");
                Assert(audioC.SetDefaultCallCount == 0, "Startup with flag=false must not touch defaults.");
            }
        }

        private static void TestFxSoundOwnership(string root)
        {
            // User manually turned FxSound OFF before BT connected -> must NOT turn it ON on disconnect
            string dir1 = SubDir(root, "t11a");
            FakeAudioBackend audio1 = new FakeAudioBackend();
            audio1.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx1 = new FakeFxSoundBackend();
            fx1.Power = false;
            using (GuardEngine e = MakeEngine(dir1, audio1, fx1, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(!fx1.Power && !fx1.CallLog.Contains("DisableProcessing"), "Should not disable already-OFF FxSound.");
                audio1.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("device-event");
                Assert(!fx1.Power && !fx1.CallLog.Contains("EnableProcessing"), "Must NOT re-enable user-disabled FxSound.");
                Assert(audio1.Defaults[0] == FxRealtekId && audio1.Defaults[1] == FxRealtekId, "Console/Multimedia should revert to Realtek.");
            }

            // Agent disabled FxSound, then user exited FxSound -> disconnect must NOT relaunch, must clear flag & route to Realtek
            string dir2 = SubDir(root, "t11b");
            FakeAudioBackend audio2 = new FakeAudioBackend();
            audio2.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx2 = new FakeFxSoundBackend();
            fx2.Running = false;
            using (GuardEngine e = MakeEngine(dir2, audio2, fx2, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(!fx2.CallLog.Contains("EnableProcessing"), "Must never call FxSound when exited.");
                Assert(audio2.Defaults[0] == FxRealtekId && audio2.Defaults[1] == FxRealtekId, "Should restore Console/Multimedia to Realtek.");
                Assert(!new StateStore(Path.Combine(dir2, "state.json"), new GuardLogger(Path.Combine(dir2, "guard.log"), 51200)).Load(),
                    "Should clear pending flag after FxSound exited.");
            }
        }

        private static void TestAutoSwitchDisabled(string root)
        {
            string dir = SubDir(root, "t12");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            GuardConfig cfg = MakeValidConfig();
            cfg.AutoSwitchEnabled = false;
            using (GuardEngine e = MakeEngine(dir, audio, fx, cfg, false))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.SetDefaultCallCount == 0, "Disabled auto-switch must not change defaults.");
                Assert(fx.CallLog.Count == 0, "Disabled auto-switch must not invoke FxSound.");
            }
        }

        private static void TestMissingBluetoothEndpoint(string root)
        {
            string dir = SubDir(root, "t13");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify(FxRealtekId, FxRealtekName, "Speakers", "HDAUDIO", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify(FxVirtualId, FxVirtualName, "FxSound Speakers", "ROOT", AudioConstants.DEVICE_STATE_ACTIVE)
            };
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                e.RunReconcileSync("startup");
                Assert(audio.SetDefaultCallCount == 0 && fx.CallLog.Count == 0, "Missing BT endpoint on startup must be safe no-op.");
            }
        }

        private static void TestMissingDesktopEndpoint(string root)
        {
            string dir = SubDir(root, "t14");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_UNPLUGGED);
            audio.Defaults[2] = FxUsbId;
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.SetDefaultCallCount == 0, "Missing desktop must not switch to unrelated USB speaker.");
                Assert(!fx.CallLog.Contains("EnableProcessing"), "Missing desktop must defer FxSound restore.");
                Assert(new StateStore(Path.Combine(dir, "state.json"), new GuardLogger(Path.Combine(dir, "guard.log"), 51200)).Load(),
                    "Pending flag must be retained while desktop is absent.");
            }
        }

        private static void TestOrderingInvariants(string root)
        {
            string dir = SubDir(root, "t15");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.FlagSeenBeforeDisable.HasValue && fx.FlagSeenBeforeDisable.Value,
                    "disabledByAgent=true MUST be persisted BEFORE DisableProcessing.");
                Assert(audio.Defaults[0] == FxSoundcoreId && audio.Defaults[1] == FxSoundcoreId && audio.Defaults[2] == FxUsbId,
                    "Connect with default switchCommunicationsRole=false must set Console/Multimedia to BT and leave Communications untouched.");
                for (int i = 0; i < audio.CallLog.Count; i++)
                {
                    Assert(!audio.CallLog[i].StartsWith("SetDefault:2:"), "Communications role must NOT be modified on connect when switchCommunicationsRole is false.");
                }

                fx.CallLog.Clear();
                audio.CallLog.Clear();
                audio.Defaults[0] = FxVirtualId;
                audio.Defaults[1] = FxVirtualId;
                audio.Defaults[2] = FxUsbId;
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                fx.SelectedOutput = FxUsbName;

                e.RunReconcileSync("device-event");
                int idxOut = fx.CallLog.IndexOf("SetOutput:" + FxRealtekName);
                int idxEn = fx.CallLog.IndexOf("EnableProcessing");
                Assert(idxOut >= 0 && idxEn > idxOut, "Sequential SetOutput MUST precede EnableProcessing.");
                for (int i = 0; i < audio.CallLog.Count; i++)
                {
                    Assert(!audio.CallLog[i].StartsWith("SetDefault:2:"), "Communications role must NEVER be modified on disconnect.");
                }
            }
        }

        private static void TestCliArgumentBuilder()
        {
            string arg = RealFxSoundBackend.BuildOutputArgument("Speakers (Realtek(R) Audio)");
            Assert(arg == "--output=\"Speakers (Realtek(R) Audio)\" --run_minimized", "Unexpected CLI arg: " + arg);

            string injected = RealFxSoundBackend.BuildOutputArgument("Speakers \"Bad\"");
            Assert(injected == "--output=\"Speakers Bad\" --run_minimized", "Quotes must be stripped from device names.");
        }

        private static void TestFaultInjection(string root)
        {
            // A: DisableProcessing fails -> rolls back disabledByAgent=false when FxSound stays ON
            string dirA = SubDir(root, "t17a");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = true;
            fxA.FailDisable = true;
            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(!new StateStore(Path.Combine(dirA, "state.json"), new GuardLogger(Path.Combine(dirA, "guard.log"), 51200)).Load(),
                    "Flag must roll back to false when FxSound stays ON.");
            }

            // B: Restore ignores output switch -> must retain disabledByAgent=true
            string dirB = SubDir(root, "t17b");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioB.Defaults[0] = FxVirtualId;
            audioB.Defaults[1] = FxVirtualId;
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;
            fxB.SelectedOutput = FxUsbName;
            fxB.IgnoreOutputSwitchOnRestore = true;
            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(new StateStore(Path.Combine(dirB, "state.json"), new GuardLogger(Path.Combine(dirB, "guard.log"), 51200)).Load(),
                    "Must retain disabledByAgent=true when output switch cannot be verified.");
            }

            // C: Restore command returns false -> must retain disabledByAgent=true
            string dirC = SubDir(root, "t17c");
            FakeAudioBackend audioC = new FakeAudioBackend();
            audioC.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxC = new FakeFxSoundBackend();
            fxC.Power = false;
            fxC.FailRestore = true;
            using (GuardEngine e = MakeEngine(dirC, audioC, fxC, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(new StateStore(Path.Combine(dirC, "state.json"), new GuardLogger(Path.Combine(dirC, "guard.log"), 51200)).Load(),
                    "Must retain disabledByAgent=true when restore fails.");
            }

            // D: SetDefaultEndpoint failure returns error cleanly without crashing
            string dirD = SubDir(root, "t17d");
            FakeAudioBackend audioD = new FakeAudioBackend();
            audioD.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audioD.FailSetDefault = true;
            FakeFxSoundBackend fxD = new FakeFxSoundBackend();
            fxD.Power = false;
            using (GuardEngine e = MakeEngine(dirD, audioD, fxD, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Failed SetDefault must report Error status.");
            }
        }

        private static void TestTrayOnlyShutdownAndMarshaling(string root)
        {
            string dir = SubDir(root, "t18");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = false;

            Exception uiError = null;
            TrayAppContext ctx = null;
            ManualResetEvent ready = new ManualResetEvent(false);

            using (GuardEngine engine = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                Thread sta = new Thread(delegate()
                {
                    try
                    {
                        ctx = new TrayAppContext(engine, false);
                        ready.Set();
                        if (!ctx.IsExitRequested)
                        {
                            Application.Run(ctx);
                        }
                    }
                    catch (Exception ex)
                    {
                        uiError = ex;
                        ready.Set();
                    }
                });
                sta.SetApartmentState(ApartmentState.STA);
                sta.IsBackground = true;
                sta.Start();

                Assert(ready.WaitOne(3000), "STA UI thread did not initialize in time.");
                Assert(uiError == null && ctx != null, "TrayAppContext init failed: " + (uiError != null ? uiError.Message : "null"));

                // Trigger background status updates while SettingsForm has never been shown.
                engine.Start();
                Assert(audio.RegisteredEvent.WaitOne(3000), "Engine worker did not register notifications.");
                engine.RunReconcileSync("startup");

                // RequestExit from non-UI background thread must cleanly terminate STA Application.Run.
                Thread stopper = new Thread(delegate() { ctx.RequestExit(); });
                stopper.IsBackground = true;
                stopper.Start();
                Assert(stopper.Join(2000), "RequestExit blocked caller thread.");

                bool exited = sta.Join(3000);
                Assert(exited, "STA Application.Run hung when RequestExit was called without showing SettingsForm.");
                Assert(uiError == null, "Unexpected UI thread exception: " + (uiError != null ? uiError.Message : ""));
                Assert(ctx.IsExitRequested, "IsExitRequested should be true after RequestExit.");
            }
            ready.Dispose();
        }

        private static void TestMtaNotificationOwnership(string root)
        {
            string dir = SubDir(root, "t19");
            int callerThreadId = Thread.CurrentThread.ManagedThreadId;
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = false;

            using (GuardEngine engine = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                // Call RefreshDevices on caller thread before starting engine (simulates STA UI load).
                engine.RefreshDevices();
                engine.Start();
                Assert(audio.RegisteredEvent.WaitOne(3000), "RegisterNotifications was not called.");
                engine.Stop();
                Assert(audio.UnregisteredEvent.WaitOne(3000), "UnregisterNotifications was not called.");

                Assert(audio.RegisterApartment == ApartmentState.MTA, "RegisterNotifications must run on MTA (was " + audio.RegisterApartment + ").");
                Assert(audio.UnregisterApartment == ApartmentState.MTA, "UnregisterNotifications must run on MTA (was " + audio.UnregisterApartment + ").");
                Assert(audio.RegisterThreadId == audio.UnregisterThreadId,
                    "Register and Unregister must run on same MTA thread (" + audio.RegisterThreadId + " vs " + audio.UnregisterThreadId + ").");
                Assert(audio.RegisterThreadId != callerThreadId, "RegisterNotifications must not run on caller thread.");
            }
        }

        private static void TestLiveCoreAudioStaMtaConcurrency(string root)
        {
            string dir = SubDir(root, "t20");
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            Exception staEx = null;
            Exception mtaEx = null;
            int staCount = 0;
            int mtaCount = 0;
            bool hasEnumeratorName = false;

            using (CoreAudioBackend audio = new CoreAudioBackend(logger))
            {
                ManualResetEvent mtaRegistered = new ManualResetEvent(false);
                ManualResetEvent staDone = new ManualResetEvent(false);

                Thread sta = new Thread(delegate()
                {
                    try
                    {
                        IList<AudioEndpointInfo> list1 = audio.EnumerateRenderEndpoints();
                        staCount = list1.Count;
                        mtaRegistered.WaitOne(3000);
                        IList<AudioEndpointInfo> list2 = audio.EnumerateRenderEndpoints();
                        staCount = list2.Count;
                        for (int i = 0; i < list2.Count; i++)
                        {
                            if (!string.IsNullOrEmpty(list2[i].EnumeratorName))
                            {
                                hasEnumeratorName = true;
                                break;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        staEx = ex;
                    }
                    finally
                    {
                        staDone.Set();
                    }
                });
                sta.SetApartmentState(ApartmentState.STA);
                sta.IsBackground = true;

                Thread mta = new Thread(delegate()
                {
                    try
                    {
                        audio.RegisterNotifications(delegate(string id) { });
                        mtaRegistered.Set();
                        mtaCount = audio.EnumerateRenderEndpoints().Count;
                        audio.GetDefaultEndpointId(AudioConstants.eConsole);
                        staDone.WaitOne(3000);
                        audio.UnregisterNotifications();
                    }
                    catch (Exception ex)
                    {
                        mtaEx = ex;
                        mtaRegistered.Set();
                    }
                });
                mta.SetApartmentState(ApartmentState.MTA);
                mta.IsBackground = true;

                sta.Start();
                mta.Start();

                Assert(sta.Join(4000), "STA CoreAudio thread deadlocked.");
                Assert(mta.Join(4000), "MTA CoreAudio thread deadlocked.");
                mtaRegistered.Dispose();
                staDone.Dispose();
            }

            Assert(staEx == null, "STA CoreAudio exception: " + (staEx != null ? staEx.Message : ""));
            Assert(mtaEx == null, "MTA CoreAudio exception: " + (mtaEx != null ? mtaEx.Message : ""));
            Assert(staCount >= 0 && mtaCount >= 0, "Unexpected endpoint count.");
            Assert(staCount == 0 || hasEnumeratorName, "Expected at least one live render endpoint with non-empty EnumeratorName (24-byte PROPVARIANT check).");
        }

        private static void TestStaleStatusRejected(string root)
        {
            string dir = SubDir(root, "t21");
            string statusPath = Path.Combine(dir, "status.json");
            GuardLogger logger = new GuardLogger(Path.Combine(dir, "guard.log"), 51200);
            File.WriteAllText(statusPath, "{\"power\":true,\"selected_output\":\"Speakers (Realtek(R) Audio)\"}", Encoding.UTF8);

            // Stale: trigger does NOT update file mtime -> must return null instead of stale power=true.
            FxSoundStatus stale = RealFxSoundBackend.QueryStatusCore(statusPath, delegate { return true; }, 200, logger);
            Assert(stale == null, "Stale status.json must return null, not old data.");

            // Fresh: trigger updates file content and mtime -> must return parsed status.
            FxSoundStatus fresh = RealFxSoundBackend.QueryStatusCore(statusPath, delegate
            {
                Thread.Sleep(40);
                File.WriteAllText(statusPath, "{\"power\":false,\"selected_output\":\"Speakers (Realtek(R) Audio)\"}", Encoding.UTF8);
                File.SetLastWriteTimeUtc(statusPath, DateTime.UtcNow.AddSeconds(2));
                return true;
            }, 1000, logger);
            Assert(fresh != null && !fresh.Power, "Fresh status.json should parse power=false.");
        }

        private static void TestFxSoundExitMidDisconnect(string root)
        {
            string dir = SubDir(root, "t22");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = false;
            fx.ExitOnFirstRestore = true;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.RestoreAttempts == 1, "Should stop immediately after FxSound exits on attempt 1 (was " + fx.RestoreAttempts + ").");
                Assert(audio.Defaults[0] == FxRealtekId && audio.Defaults[1] == FxRealtekId, "Should route Console/Multimedia to desktop.");
                Assert(!new StateStore(Path.Combine(dir, "state.json"), new GuardLogger(Path.Combine(dir, "guard.log"), 51200)).Load(),
                    "Should clear disabledByAgent=false when FxSound exited mid-restore.");
            }
        }

        private static void TestFxSoundTrustValidation(string root)
        {
            string err;
            Assert(!GuardConfig.ValidateFxSoundExePathSyntax(@"\\server\share\FxSound.exe", out err), "UNC path must be rejected.");
            Assert(!GuardConfig.ValidateFxSoundExePathSyntax(@"relative\FxSound.exe", out err), "Relative path must be rejected.");
            Assert(!GuardConfig.ValidateFxSoundExePathSyntax(@"C:\Program Files\..\Temp\FxSound.exe", out err), "Traversal path must be rejected.");
            Assert(!GuardConfig.ValidateFxSoundExePathSyntax(@"C:\Windows\System32\calc.exe", out err), "Non-FxSound.exe must be rejected.");
            Assert(!GuardConfig.ValidateFxSoundExePathSyntax("C:\\Temp\\FxSound.exe\r\n", out err), "Control chars must be rejected.");
            Assert(GuardConfig.ValidateFxSoundExePathSyntax("", out err), "Empty path should be allowed (auto-discover).");

            // Unsigned fake FxSound.exe must be rejected by Authenticode/metadata check.
            string dir = SubDir(root, "t23");
            string fakeExe = Path.Combine(dir, "FxSound.exe");
            File.WriteAllBytes(fakeExe, new byte[] { 0x4D, 0x5A, 0x00, 0x00 });
            string reason;
            Assert(!FxSoundTrustValidator.VerifyExecutable(fakeExe, out reason), "Unsigned fake FxSound.exe must be rejected.");

            // If real FxSound.exe is installed on this host, verify WinVerifyTrust x64 ABI accepts it.
            string realFx = @"C:\Program Files\FxSound LLC\FxSound\FxSound.exe";
            if (File.Exists(realFx))
            {
                string realReason;
                bool realOk = FxSoundTrustValidator.VerifyExecutable(realFx, out realReason);
                Assert(realOk, "Real signed FxSound.exe should pass trust verification: " + realReason);
            }
        }

        private static void TestCliArgumentEscaping()
        {
            Assert(RealFxSoundBackend.BuildOutputArgument("Speakers\r\n\"Test\"") == "--output=\"SpeakersTest\" --run_minimized",
                "Control chars and quotes must be stripped.");
            Assert(RealFxSoundBackend.BuildOutputArgument(@"Speakers\") == "--output=\"Speakers\\\\\" --run_minimized",
                "Single trailing backslash must be doubled.");
            Assert(RealFxSoundBackend.BuildOutputArgument(@"Speakers\\") == "--output=\"Speakers\\\\\\\\\" --run_minimized",
                "Double trailing backslash must be quadrupled.");
        }

        private static string ReadSharedText(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static bool WaitUntil(Func<bool> predicate, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (predicate())
                {
                    return true;
                }
                Thread.Sleep(25);
            }
            return predicate();
        }

        private static void TestInactiveFxSoundEndpointRestore(string root)
        {
            string dir = SubDir(root, "t25");
            string logPath = Path.Combine(dir, "guard.log");
            string statePath = Path.Combine(dir, "state.json");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = new List<AudioEndpointInfo>
            {
                DeviceClassifier.Classify(FxSoundcoreId, FxSoundcoreName, "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_UNPLUGGED),
                DeviceClassifier.Classify(FxSoundcoreHfpId, FxSoundcoreHfpName, "Headset", "BTHHFENUM", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify(FxRealtekId, FxRealtekName, "Speakers", "HDAUDIO", AudioConstants.DEVICE_STATE_ACTIVE),
                DeviceClassifier.Classify(FxVirtualId, FxVirtualName, "FxSound Speakers", "ROOT", AudioConstants.DEVICE_STATE_DISABLED),
                DeviceClassifier.Classify(FxUsbId, FxUsbName, "Speakers", "USB", AudioConstants.DEVICE_STATE_ACTIVE)
            };
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Running = true;
            fx.Power = false;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                // First test failure path: if routing to desktop fails, disabledByAgent MUST be retained.
                audio.FailSetDefault = true;
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Failed desktop routing must publish Error.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).Load(),
                    "disabledByAgent=true must be retained when desktop routing fails with disabled FxSound endpoint.");

                // Now succeed: routes Console/Multimedia to Realtek, does NOT enable FxSound, clears flag.
                audio.FailSetDefault = false;
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[0] == FxRealtekId && audio.Defaults[1] == FxRealtekId,
                    "Console and Multimedia must be routed to Realtek.");
                Assert(!fx.CallLog.Contains("EnableProcessing"), "Must NOT enable FxSound when virtual endpoint is disabled.");
                Assert(!fx.Power, "FxSound power must remain OFF.");
                Assert(!new StateStore(statePath, new GuardLogger(logPath, 51200)).Load(),
                    "disabledByAgent must be cleared after routing Console/Multimedia to desktop.");
                string log = File.ReadAllText(logPath, Encoding.UTF8);
                Assert(log.IndexOf("disabledByAgent=false preserved", StringComparison.OrdinalIgnoreCase) < 0,
                    "Log must not falsely claim 'disabledByAgent=false preserved'.");
                Assert(log.IndexOf("FxSound virtual endpoint unavailable", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Log should explain FxSound virtual endpoint was unavailable.");
            }
        }

        private static void TestDeferredDesktopRecovery(string root)
        {
            string dir = SubDir(root, "t26");
            string logPath = Path.Combine(dir, "guard.log");
            string statePath = Path.Combine(dir, "state.json");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_UNPLUGGED);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Running = true;
            fx.Power = false;
            fx.SelectedOutput = FxUsbName;

            GuardConfig cfg = MakeValidConfig();
            cfg.DebounceMs = 200;

            using (GuardEngine e = MakeEngine(dir, audio, fx, cfg, true))
            {
                e.Start();
                Assert(audio.RegisteredEvent.WaitOne(3000), "Notifications not registered.");
                // Wait for startup reconcile to defer because Realtek is UNPLUGGED.
                Assert(WaitUntil(delegate { return e.GetStatusSnapshot().Kind == GuardStatusKind.Error; }, 3000),
                    "Startup disconnect with unplugged desktop should defer with Error status.");
                Assert(!fx.Power, "FxSound must remain OFF while desktop is unavailable.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).Load(),
                    "disabledByAgent must stay true while desktop is unavailable.");

                // Realtek becomes ACTIVE and fires desktop arrival notification -> recovery must trigger.
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                audio.SimulateDeviceEvent(FxRealtekId);

                Assert(WaitUntil(delegate { return e.GetStatusSnapshot().Kind == GuardStatusKind.Disconnected; }, 4000),
                    "Desktop arrival must trigger deferred restoration.");
                Assert(fx.Power, "FxSound must be restored to power=true.");
                Assert(fx.SelectedOutput == FxRealtekName, "FxSound output must be restored to Realtek.");
                Assert(!new StateStore(statePath, new GuardLogger(logPath, 51200)).Load(),
                    "disabledByAgent must be cleared after recovery.");

                // Connect BT and confirm desktop arrival event while BT is connected causes zero extra calls.
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
                audio.SimulateDeviceEvent(FxSoundcoreId);
                Assert(WaitUntil(delegate { return e.GetStatusSnapshot().Kind == GuardStatusKind.Connected; }, 4000),
                    "BT connect should succeed.");

                int setCountBefore = audio.SetDefaultCallCount;
                int fxCountBefore = fx.CallLog.Count;
                audio.SimulateDeviceEvent(FxRealtekId);
                Thread.Sleep(350);

                Assert(audio.SetDefaultCallCount == setCountBefore,
                    "Desktop event while BT is connected must not trigger extra SetDefaultEndpoint calls.");
                Assert(fx.CallLog.Count == fxCountBefore,
                    "Desktop event while BT is connected must not trigger extra FxSound calls.");
            }
        }

        private static void TestFailedRoutingRetry(string root)
        {
            string dir = SubDir(root, "t27");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.FailSetDefault = true;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Running = true;
            fx.Power = false;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "First attempt must report Error.");

                // Second attempt with working routing must NOT be suppressed by _lastObservedConnected.
                audio.FailSetDefault = false;
                int callsBeforeRetry = audio.SetDefaultCallCount;
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Connected, "Retry must succeed and reach Connected.");
                Assert(audio.SetDefaultCallCount > callsBeforeRetry, "Retry must invoke SetDefaultEndpoint.");
                Assert(audio.Defaults[0] == FxSoundcoreId && audio.Defaults[1] == FxSoundcoreId && !audio.Defaults.ContainsKey(2),
                    "Console and Multimedia must be set on retry while Communications stays untouched (default false).");

                // Third duplicate event after success MUST be suppressed.
                int callsAfterSuccess = audio.SetDefaultCallCount;
                e.RunReconcileSync("device-event");
                Assert(audio.SetDefaultCallCount == callsAfterSuccess,
                    "Duplicate device-event after successful transition must be suppressed.");
            }
        }

        private static void TestRapidDeviceNotificationsDebounce(string root)
        {
            string dir = SubDir(root, "t28");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Running = true;
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            GuardConfig cfg = MakeValidConfig();
            cfg.DebounceMs = 200;

            using (GuardEngine e = MakeEngine(dir, audio, fx, cfg, false))
            {
                e.Start();
                Assert(audio.RegisteredEvent.WaitOne(3000), "Notifications not registered.");
                Assert(WaitUntil(delegate { return e.GetStatusSnapshot().Kind == GuardStatusKind.Monitoring; }, 3000),
                    "Startup did not reach Monitoring.");

                int baselineSetCalls = audio.SetDefaultCallCount;
                uint[] sequence = new uint[]
                {
                    AudioConstants.DEVICE_STATE_ACTIVE,
                    AudioConstants.DEVICE_STATE_UNPLUGGED,
                    AudioConstants.DEVICE_STATE_ACTIVE,
                    AudioConstants.DEVICE_STATE_UNPLUGGED,
                    AudioConstants.DEVICE_STATE_ACTIVE
                };

                for (int i = 0; i < sequence.Length; i++)
                {
                    audio.Endpoints = MakeStandardEndpoints(sequence[i], AudioConstants.DEVICE_STATE_ACTIVE);
                    audio.SimulateDeviceEvent(FxSoundcoreId);
                    Thread.Sleep(25);
                }

                Assert(WaitUntil(delegate { return e.GetStatusSnapshot().Kind == GuardStatusKind.Connected; }, 4000),
                    "Debounced flapping sequence did not settle on Connected.");
                Thread.Sleep(300);

                Assert(!fx.Power, "Final state must have FxSound OFF.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).Load(),
                    "Final state must persist disabledByAgent=true.");
                Assert(audio.Defaults[0] == FxSoundcoreId && audio.Defaults[1] == FxSoundcoreId,
                    "Console and Multimedia must be on Soundcore.");
                int deltaSetCalls = audio.SetDefaultCallCount - baselineSetCalls;
                Assert(deltaSetCalls == 2,
                    "Expected exactly 2 SetDefaultEndpoint calls (Console/Multimedia) for 1 debounced connect transition, got " + deltaSetCalls + ".");
            }
        }

        private static void TestA2dpMarketingHeadsetNameAccepted()
        {
            const string sonyName = "Headphones (Sony WH-1000XM5 Wireless Stereo Headset)";
            const string sonyId = "{0.0.0.00000000}.{22222222-3333-4444-5555-666666666661}";
            const string sonyA2dpPnp = "{1}.BTHENUM\\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\\7&ABC&0&112233445566_C00000000";

            // 1. Sony-style marketing name with A2DP UUID and FormFactor=Headphones (3)
            AudioEndpointInfo sonyProp = DeviceClassifier.Classify(
                sonyId, sonyName, "Headphones", "BTHENUM", AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadphones, sonyA2dpPnp);
            Assert(sonyProp.IsBluetoothA2dp && !sonyProp.IsHandsFree && !sonyProp.IsAmbiguousBluetooth,
                "Sony A2DP endpoint with 'Headset' in marketing name must be accepted.");

            // 2. Same Sony name on BTHENUM without UUID/FormFactor (fallback when desc is 'Headphones')
            AudioEndpointInfo sonyNoProp = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{22222222-3333-4444-5555-666666666662}", sonyName, "Headphones", "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE);
            Assert(sonyNoProp.IsBluetoothA2dp && !sonyNoProp.IsHandsFree && !sonyNoProp.IsAmbiguousBluetooth,
                "BTHENUM endpoint with 'Headset' in FriendlyName and non-Headset desc must not be rejected.");

            // 3. BTHLE stereo endpoint with 'Headset' in marketing name
            AudioEndpointInfo leStereo = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{22222222-3333-4444-5555-666666666663}", "Earbuds (Pro Gaming Headset LE)",
                "Headphones", "BTHLE", AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadphones, "{1}.BTHLE\\DEV_112233445566\\7&0");
            Assert(leStereo.IsBluetoothA2dp && !leStereo.IsHandsFree && !leStereo.IsAmbiguousBluetooth,
                "BTHLE stereo endpoint with FormFactor=Headphones must be accepted.");

            // 4. Config validation accepts Sony marketing name
            GuardConfig cfg = MakeValidConfig();
            cfg.BluetoothDeviceId = sonyId;
            cfg.BluetoothDeviceName = sonyName;
            string err;
            Assert(cfg.Validate(out err), "GuardConfig.Validate must accept valid A2DP marketing name containing 'Headset': " + err);

            // 5. DeviceMatcher matches it cleanly
            EndpointMatchResult match = DeviceMatcher.Match(
                new List<AudioEndpointInfo> { sonyProp }, sonyId, sonyName, true, true);
            Assert(match.Found && !match.Ambiguous && match.Endpoint.Id == sonyId,
                "DeviceMatcher must match valid Sony A2DP endpoint.");
        }

        private static void TestGenuineHfpExcluded()
        {
            // 1. BTHHFENUM with non-English (German) name
            AudioEndpointInfo hfpDe = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{33333333-0000-0000-0000-000000000001}",
                "Kopfh\u00F6rer mit Mikrofon (Sony WH-1000XM5)",
                "Freisprecheinrichtung",
                "BTHHFENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadset,
                "{1}.BTHHFENUM\\BTHHFPAUDIO\\8&1234&0&97");
            Assert(hfpDe.IsHandsFree && !hfpDe.IsBluetoothA2dp && !hfpDe.IsDesktopCandidate,
                "BTHHFENUM German endpoint must be classified as Hands-Free.");

            // 2. BTHENUM with HFP UUID 0000111E
            AudioEndpointInfo hfpUuid = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{33333333-0000-0000-0000-000000000002}",
                "Headphones (Misleading Name)",
                "Headphones",
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadphones,
                "{1}.BTHENUM\\{0000111E-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\\7&0");
            Assert(hfpUuid.IsHandsFree && !hfpUuid.IsBluetoothA2dp,
                "BTHENUM endpoint with HFP UUID 0000111E must be excluded as Hands-Free.");

            // 3. BTHENUM with HSP UUID 00001108
            AudioEndpointInfo hspUuid = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{33333333-0000-0000-0000-000000000003}",
                "Headphones (Legacy HSP)",
                "Headphones",
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorUnknown,
                "{1}.BTHENUM\\{00001108-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\\7&0");
            Assert(hspUuid.IsHandsFree && !hspUuid.IsBluetoothA2dp,
                "BTHENUM endpoint with HSP UUID 00001108 must be excluded as Hands-Free.");

            // 4. BTHENUM with FormFactor=Headset (5) and no A2DP UUID
            AudioEndpointInfo ffHeadset = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{33333333-0000-0000-0000-000000000004}",
                "Casque (BT Device)",
                "Casque",
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadset,
                "{1}.BTHENUM\\DEV_AABBCCDDEEFF\\7&0");
            Assert(ffHeadset.IsHandsFree && !ffHeadset.IsBluetoothA2dp,
                "BTHENUM endpoint with FormFactor=Headset and no A2DP UUID must be excluded as Hands-Free.");

            // DeviceMatcher must never select any of these when requireBluetoothA2dp=true
            List<AudioEndpointInfo> list = new List<AudioEndpointInfo> { hfpDe, hfpUuid, hspUuid, ffHeadset };
            EndpointMatchResult m = DeviceMatcher.Match(list, hfpDe.Id, hfpDe.FriendlyName, true, true);
            Assert(!m.Found, "DeviceMatcher must reject genuine HFP/HSP endpoints for BT A2DP matching.");
        }

        private static void TestNonEnglishAndAmbiguousClassification()
        {
            // Non-English A2DP accepted via FormFactor=Headphones (Japanese)
            AudioEndpointInfo jpA2dp = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{44444444-0000-0000-0000-000000000001}",
                "\u30D8\u30C3\u30C9\u30DB\u30F3 (WH-1000XM5)",
                string.Empty,
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorHeadphones,
                string.Empty);
            Assert(jpA2dp.IsBluetoothA2dp && !jpA2dp.IsHandsFree && !jpA2dp.IsAmbiguousBluetooth,
                "Japanese BTHENUM endpoint with FormFactor=Headphones must be accepted as A2DP.");

            // Non-English A2DP accepted via A2DP UUID 0000110B (German)
            AudioEndpointInfo deA2dp = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{44444444-0000-0000-0000-000000000002}",
                "Kopfh\u00F6rer (Bose QC45)",
                string.Empty,
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorUnknownValue,
                "{1}.BTHENUM\\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\\7&0");
            Assert(deA2dp.IsBluetoothA2dp && !deA2dp.IsHandsFree && !deA2dp.IsAmbiguousBluetooth,
                "German BTHENUM endpoint with A2DP UUID 0000110B must be accepted as A2DP.");

            // Ambiguous 1: empty enumerator & PnP with English "Bluetooth" keyword
            AudioEndpointInfo amb1 = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{44444444-0000-0000-0000-000000000003}",
                "Bluetooth Headphones",
                string.Empty,
                string.Empty,
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorUnknown,
                string.Empty);
            Assert(amb1.IsAmbiguousBluetooth && !amb1.IsBluetoothA2dp && !amb1.IsDesktopCandidate,
                "Endpoint with missing enumerator/PnP and 'Bluetooth' name must be marked ambiguous.");

            // Ambiguous 2: BTHENUM with FormFactor=UnknownValue (10), empty desc, non-English name, no UUID
            AudioEndpointInfo amb2 = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{44444444-0000-0000-0000-000000000004}",
                "\u00C9couteurs BT",
                string.Empty,
                "BTHENUM",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorUnknownValue,
                string.Empty);
            Assert(amb2.IsAmbiguousBluetooth && !amb2.IsBluetoothA2dp && !amb2.IsDesktopCandidate,
                "BTHENUM endpoint with unknown FormFactor (10) and no UUID/desc must be marked ambiguous.");

            // Ambiguous 3: unknown BTHVENDOR enumerator with FormFactor=Unknown (-1)
            AudioEndpointInfo amb3 = DeviceClassifier.Classify(
                "{0.0.0.00000000}.{44444444-0000-0000-0000-000000000005}",
                "Custom BT Audio",
                "Audio",
                "BTHVENDOR",
                AudioConstants.DEVICE_STATE_ACTIVE,
                AudioConstants.FormFactorUnknown,
                string.Empty);
            Assert(amb3.IsAmbiguousBluetooth && !amb3.IsBluetoothA2dp && !amb3.IsDesktopCandidate,
                "Unknown BTH* enumerator without stereo FormFactor or A2DP UUID must be marked ambiguous.");
        }

        private static void TestCommunicationsUntouchedWhenFalse(string root)
        {
            string dir = SubDir(root, "t32");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            GuardConfig cfg = MakeValidConfig();
            Assert(!cfg.SwitchCommunicationsRole, "Default SwitchCommunicationsRole must be false.");

            using (GuardEngine e = MakeEngine(dir, audio, fx, cfg, false))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[0] == FxSoundcoreId && audio.Defaults[1] == FxSoundcoreId,
                    "Connect must route Console and Multimedia to BT.");
                Assert(audio.Defaults[2] == FxUsbId, "Connect must leave eCommunications untouched when false.");

                audio.Defaults[0] = FxVirtualId;
                audio.Defaults[1] = FxVirtualId;
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[2] == FxUsbId, "Disconnect must leave eCommunications untouched when false.");

                for (int i = 0; i < audio.CallLog.Count; i++)
                {
                    Assert(!audio.CallLog[i].StartsWith("SetDefault:2:"),
                        "No SetDefault call for eCommunications (role 2) allowed when switchCommunicationsRole=false.");
                }
            }
        }

        private static void TestCommunicationsSwitchedWhenTrue(string root)
        {
            string dir = SubDir(root, "t33");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            GuardConfig cfg = MakeValidConfig();
            cfg.SwitchCommunicationsRole = true;

            using (GuardEngine e = MakeEngine(dir, audio, fx, cfg, false))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[0] == FxSoundcoreId &&
                       audio.Defaults[1] == FxSoundcoreId &&
                       audio.Defaults[2] == FxSoundcoreId,
                    "Connect with switchCommunicationsRole=true must route Console, Multimedia, and Communications to BT.");

                audio.CallLog.Clear();
                audio.Defaults[2] = FxUsbId;
                audio.Defaults[0] = FxVirtualId;
                audio.Defaults[1] = FxVirtualId;
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[2] == FxUsbId, "Disconnect must leave eCommunications untouched even when switchCommunicationsRole=true.");
                for (int i = 0; i < audio.CallLog.Count; i++)
                {
                    Assert(!audio.CallLog[i].StartsWith("SetDefault:2:"),
                        "Disconnect must never issue SetDefault for eCommunications (role 2).");
                }
            }
        }

        private static void TestLegacyConfigMigrationAndSchemaValidation(string root)
        {
            string dir = SubDir(root, "t34");
            string logPath = Path.Combine(dir, "guard.log");
            string cfgPath = Path.Combine(dir, "config.json");
            GuardLogger logger = new GuardLogger(logPath, 51200);
            ConfigStore store = new ConfigStore(cfgPath, logger);

            // Legacy v1 config omitting switchCommunicationsRole
            string legacyJson = string.Format(
                "{{\"schemaVersion\":1,\"bluetoothDeviceId\":\"{0}\",\"bluetoothDeviceName\":\"{1}\",\"desktopDeviceId\":\"{2}\",\"desktopDeviceName\":\"{3}\",\"autoSwitchEnabled\":true,\"fxSoundEnabled\":true,\"fxSoundExePath\":\"\",\"debounceMs\":750,\"maxLogBytes\":40960}}",
                FxSoundcoreId, FxSoundcoreName, FxRealtekId, FxRealtekName);
            File.WriteAllText(cfgPath, legacyJson, Encoding.UTF8);

            ConfigLoadResult loaded = store.Load();
            Assert(loaded.Exists && loaded.IsValid, "Legacy v1 config must load cleanly: " + loaded.Error);
            Assert(loaded.Config.SchemaVersion == AudioConstants.ConfigSchemaVersion, "Migrated config should have current SchemaVersion (2).");
            Assert(!loaded.Config.SwitchCommunicationsRole, "Missing switchCommunicationsRole must default to false.");
            Assert(loaded.Config.BluetoothDeviceId == FxSoundcoreId && loaded.Config.BluetoothDeviceName == FxSoundcoreName,
                "Legacy BT device selection must be preserved.");
            Assert(loaded.Config.DesktopDeviceId == FxRealtekId && loaded.Config.DesktopDeviceName == FxRealtekName,
                "Legacy desktop device selection must be preserved.");
            Assert(loaded.Config.AutoSwitchEnabled && loaded.Config.FxSoundEnabled && loaded.Config.DebounceMs == 750 && loaded.Config.MaxLogBytes == 40960,
                "All other legacy settings must be preserved.");

            // Save & reload with switchCommunicationsRole=true
            string err;
            loaded.Config.SwitchCommunicationsRole = true;
            Assert(store.Save(loaded.Config, out err), "Saving migrated config failed: " + err);
            ConfigLoadResult reloaded = store.Load();
            Assert(reloaded.IsValid && reloaded.Config.SwitchCommunicationsRole && reloaded.Config.SchemaVersion == 2,
                "Saved switchCommunicationsRole=true must round-trip cleanly.");

            // Unsupported future schemaVersion must fail safely
            File.WriteAllText(cfgPath, "{\"schemaVersion\":99,\"autoSwitchEnabled\":true}", Encoding.UTF8);
            ConfigLoadResult bad = store.Load();
            Assert(bad.Exists && !bad.IsValid && !bad.Config.AutoSwitchEnabled,
                "Unsupported schemaVersion 99 must fail safely with AutoSwitchEnabled=false.");
        }

        private static void TestDisableAutoSwitchRelinquishesOwnership(string root)
        {
            // Case A: BT connected while AutoSwitchEnabled toggled OFF -> relinquish, leave FxSound OFF, re-enable must not turn FxSound ON
            string dirA = SubDir(root, "t35a");
            string stateA = Path.Combine(dirA, "state.json");
            string logA = Path.Combine(dirA, "guard.log");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = false;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("startup");
                GuardConfig disabled = e.GetCurrentConfig();
                disabled.AutoSwitchEnabled = false;
                string err;
                Assert(e.ApplyConfig(disabled, out err), "ApplyConfig(false) failed: " + err);

                GuardStateSnapshot snap = new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot();
                Assert(snap.OwnershipState == FxOwnershipState.Relinquished && !snap.DisabledByAgent,
                    "Disabling AutoSwitchEnabled with BT connected must relinquish ownership.");
                Assert(!fxA.Power && !fxA.CallLog.Contains("EnableProcessing"),
                    "Must NOT turn FxSound ON while disabling AutoSwitchEnabled with BT connected.");

                // Re-enable AutoSwitchEnabled with BT disconnected -> must NOT turn FxSound ON
                GuardConfig reenabled = e.GetCurrentConfig();
                reenabled.AutoSwitchEnabled = true;
                Assert(e.ApplyConfig(reenabled, out err), "ApplyConfig(true) failed: " + err);
                audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("config-applied");
                Assert(!fxA.Power && !fxA.CallLog.Contains("EnableProcessing"),
                    "Re-enabling AutoSwitchEnabled must NEVER turn FxSound ON.");
            }

            // Case B: BT disconnected while AutoSwitchEnabled toggled OFF -> relinquish, leave FxSound OFF
            string dirB = SubDir(root, "t35b");
            string stateB = Path.Combine(dirB, "state.json");
            string logB = Path.Combine(dirB, "guard.log");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;

            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                GuardConfig disabled = e.GetCurrentConfig();
                disabled.AutoSwitchEnabled = false;
                string err;
                Assert(e.ApplyConfig(disabled, out err), "ApplyConfig(false) failed: " + err);
                GuardStateSnapshot snap = new StateStore(stateB, new GuardLogger(logB, 51200)).LoadSnapshot();
                Assert(snap.OwnershipState == FxOwnershipState.Relinquished && !snap.DisabledByAgent,
                    "Disabling AutoSwitchEnabled with BT disconnected must relinquish ownership.");
                Assert(!fxB.Power && !fxB.CallLog.Contains("EnableProcessing"),
                    "Must NOT turn FxSound ON when disabling AutoSwitchEnabled.");
            }
        }

        private static void TestDisableFxSoundAndBothRelinquishes(string root)
        {
            // Case A: Disabling FxSoundEnabled while BT connected relinquishes without touching FxSound
            string dirA = SubDir(root, "t36a");
            string stateA = Path.Combine(dirA, "state.json");
            string logA = Path.Combine(dirA, "guard.log");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = false;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("startup");
                GuardConfig cfg = e.GetCurrentConfig();
                cfg.FxSoundEnabled = false;
                string err;
                Assert(e.ApplyConfig(cfg, out err), "ApplyConfig failed: " + err);

                GuardStateSnapshot snap = new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot();
                Assert(snap.OwnershipState == FxOwnershipState.Relinquished, "Disabling FxSoundEnabled must relinquish ownership.");
                Assert(!fxA.Power && !fxA.CallLog.Contains("EnableProcessing"), "Must NOT turn FxSound ON when disabling FxSoundEnabled.");

                // Re-enable FxSoundEnabled with BT disconnected -> still must NOT turn FxSound ON
                cfg.FxSoundEnabled = true;
                Assert(e.ApplyConfig(cfg, out err), "Re-enable FxSoundEnabled failed: " + err);
                audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("config-applied");
                Assert(!fxA.Power && !fxA.CallLog.Contains("EnableProcessing"), "Re-enabling FxSoundEnabled must NOT turn FxSound ON.");
            }

            // Case B: Disabling BOTH together relinquishes with combined reason
            string dirB = SubDir(root, "t36b");
            string stateB = Path.Combine(dirB, "state.json");
            string logB = Path.Combine(dirB, "guard.log");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;

            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                GuardConfig cfg = e.GetCurrentConfig();
                cfg.AutoSwitchEnabled = false;
                cfg.FxSoundEnabled = false;
                string err;
                Assert(e.ApplyConfig(cfg, out err), "ApplyConfig(both false) failed: " + err);
                GuardStateSnapshot snap = new StateStore(stateB, new GuardLogger(logB, 51200)).LoadSnapshot();
                Assert(snap.OwnershipState == FxOwnershipState.Relinquished, "Disabling both must relinquish ownership.");
                Assert(snap.OwnershipReason == "auto-switch-and-fxsound-disabled", "Expected combined relinquish reason, got: " + snap.OwnershipReason);
                Assert(!fxB.Power, "FxSound must remain OFF.");
            }

            // Case C: Unrelated config edit (DebounceMs) MUST preserve PendingRestore
            string dirC = SubDir(root, "t36c");
            string stateC = Path.Combine(dirC, "state.json");
            string logC = Path.Combine(dirC, "guard.log");
            FakeAudioBackend audioC = new FakeAudioBackend();
            audioC.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxC = new FakeFxSoundBackend();
            fxC.Power = false;

            using (GuardEngine e = MakeEngine(dirC, audioC, fxC, MakeValidConfig(), true))
            {
                GuardConfig cfg = e.GetCurrentConfig();
                cfg.DebounceMs = 900;
                string err;
                Assert(e.ApplyConfig(cfg, out err), "ApplyConfig(DebounceMs) failed: " + err);
                GuardStateSnapshot snap = new StateStore(stateC, new GuardLogger(logC, 51200)).LoadSnapshot();
                Assert(snap.OwnershipState == FxOwnershipState.PendingRestore && snap.DisabledByAgent,
                    "Unrelated edit (DebounceMs) must preserve pending_restore ownership.");
            }
        }

        private static void TestOwnershipPersistenceAcrossRestarts(string root)
        {
            string dir = SubDir(root, "t37");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            // 1. Legacy v1 state.json with disabledByAgent=true migrates cleanly to PendingRestore
            File.WriteAllText(statePath, "{\"schemaVersion\":1,\"disabledByAgent\":true}", Encoding.UTF8);
            StateStore s1 = new StateStore(statePath, new GuardLogger(logPath, 51200));
            GuardStateSnapshot mig = s1.LoadSnapshot();
            Assert(mig.SchemaVersion == 2 && mig.OwnershipState == FxOwnershipState.PendingRestore && mig.DisabledByAgent,
                "Legacy v1 disabledByAgent=true must migrate to PendingRestore.");

            // 2. Restart engine with BT connected -> keeps PendingRestore; disconnect -> restores FxSound and clears to None
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = false;
            fx.SelectedOutput = FxUsbName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("startup");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Restart while BT connected must preserve PendingRestore.");
                Assert(!fx.Power, "Restart while BT connected must keep FxSound OFF.");

                audio.Defaults[0] = FxVirtualId;
                audio.Defaults[1] = FxVirtualId;
                audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
                e.RunReconcileSync("device-event");
                Assert(fx.Power && fx.SelectedOutput == FxRealtekName, "Disconnect after restart must restore FxSound.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.None,
                    "Successful restore must clear ownership to None.");
            }

            // 3. Relinquished survives restart -> restarting with AutoSwitchEnabled=true and BT disconnected must NOT turn FxSound ON
            string dirR = SubDir(root, "t37r");
            string stateR = Path.Combine(dirR, "state.json");
            string logR = Path.Combine(dirR, "guard.log");
            StateStore sr = new StateStore(stateR, new GuardLogger(logR, 51200));
            Assert(sr.SetOwnershipState(FxOwnershipState.Relinquished, "auto-switch-disabled"), "Persist Relinquished failed.");

            FakeAudioBackend audioR = new FakeAudioBackend();
            audioR.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxR = new FakeFxSoundBackend();
            fxR.Power = false;
            GuardLogger lgR = new GuardLogger(logR, 51200);
            ConfigStore csR = new ConfigStore(Path.Combine(dirR, "config.json"), lgR);
            string err;
            Assert(csR.Save(MakeValidConfig(), out err), "Save config failed: " + err);
            using (GuardEngine e = new GuardEngine(audioR, fxR, csR, new StateStore(stateR, lgR), lgR, false, false))
            {
                e.LoadInitialConfigAndState();
                e.RunReconcileSync("startup");
                Assert(!fxR.Power && !fxR.CallLog.Contains("EnableProcessing"),
                    "Restart with persisted Relinquished state must NEVER turn FxSound ON.");
                Assert(new StateStore(stateR, lgR).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Relinquished state must remain persisted across restart.");
            }
        }

        private static void TestManualFxSoundOverrideAndAmbiguity(string root)
        {
            // A: User manually turned FxSound ON while PendingRestore -> disconnect detects live Power=true, relinquishes, preserves output
            string dirA = SubDir(root, "t38a");
            string stateA = Path.Combine(dirA, "state.json");
            string logA = Path.Combine(dirA, "guard.log");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioA.Defaults[0] = FxVirtualId;
            audioA.Defaults[1] = FxVirtualId;
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = true;
            fxA.SelectedOutput = FxUsbName;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(!fxA.CallLog.Contains("EnableProcessing"),
                    "Must NOT call RestoreOutputAndEnable when user already turned FxSound ON.");
                Assert(fxA.SelectedOutput == FxUsbName, "Must preserve user's selected FxSound output.");
                Assert(new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Manual FxSound ON must transition ownership to Relinquished.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Disconnected, "Status should report Disconnected/active.");
            }

            // B: Live FxSound status unreadable (ambiguous) -> preserve PendingRestore without guessing or modifying FxSound
            string dirB = SubDir(root, "t38b");
            string stateB = Path.Combine(dirB, "state.json");
            string logB = Path.Combine(dirB, "guard.log");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;
            fxB.FailQueryStatus = true;

            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(!fxB.CallLog.Contains("EnableProcessing"),
                    "Must NOT blindly restore FxSound when live status cannot be read.");
                Assert(new StateStore(stateB, new GuardLogger(logB, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Ambiguous live status must preserve PendingRestore ownership.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Ambiguous status must publish Error.");
            }
        }

        private static void TestFxSoundVersionDiagnostics(string root)
        {
            Assert(FxSoundVersionDiagnostics.Evaluate("1.2.15.0", true).Status == FxSoundVersionStatus.BelowBaseline,
                "1.2.15.0 must be classified as BelowBaseline.");
            Assert(FxSoundVersionDiagnostics.Evaluate("1.2.16.0", true).Status == FxSoundVersionStatus.VerifiedBaseline,
                "1.2.16.0 must be classified as VerifiedBaseline.");
            Assert(FxSoundVersionDiagnostics.Evaluate("1.3.0.0", true).Status == FxSoundVersionStatus.NewerUntested,
                "1.3.0.0 must be classified as NewerUntested.");
            Assert(FxSoundVersionDiagnostics.Evaluate("", true).Status == FxSoundVersionStatus.Unknown,
                "Blank version must be classified as Unknown.");
            Assert(FxSoundVersionDiagnostics.Evaluate("not-a-version", true).Status == FxSoundVersionStatus.Unknown,
                "Malformed version must be classified as Unknown.");
            Assert(FxSoundVersionDiagnostics.Evaluate("1.2.16.0", false).Status == FxSoundVersionStatus.NotInstalled,
                "Not-installed must report NotInstalled.");

            // Verify startup logs WARN for below-baseline version
            string dir = SubDir(root, "t39");
            string logPath = Path.Combine(dir, "guard.log");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.VersionInfo = FxSoundVersionDiagnostics.Evaluate("1.2.10.0", true);
            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), false))
            {
                e.Start();
                Assert(audio.RegisteredEvent.WaitOne(3000), "Engine worker did not start.");
                Assert(WaitUntil(delegate
                {
                    return File.Exists(logPath) &&
                           ReadSharedText(logPath).IndexOf("1.2.10.0", StringComparison.Ordinal) >= 0;
                }, 3000), "Expected startup log to include FxSound version warning for 1.2.10.0. Log was: " +
                    (File.Exists(logPath) ? ReadSharedText(logPath) : "<missing>"));
                string log = ReadSharedText(logPath);
                Assert(log.IndexOf("[WARN] FxSound compatibility check:", StringComparison.Ordinal) >= 0,
                    "Below-baseline FxSound version must be logged at WARN level.");
            }
        }

        private static void TestPermanentVsTransientCoreAudioErrors(string root)
        {
            Assert(CoreAudioErrorClassifier.IsPermanentPolicyConfigError(CoreAudioErrorClassifier.E_NOINTERFACE), "E_NOINTERFACE must be permanent.");
            Assert(CoreAudioErrorClassifier.IsPermanentPolicyConfigError(CoreAudioErrorClassifier.REGDB_E_CLASSNOTREG), "REGDB_E_CLASSNOTREG must be permanent.");
            Assert(!CoreAudioErrorClassifier.IsPermanentPolicyConfigError(unchecked((int)0x80070005)), "E_ACCESSDENIED must be treated as transient/non-permanent.");

            // Permanent error: E_NOINTERFACE must stop immediately after 1 SetDefaultEndpoint call (zero retries)
            string dirA = SubDir(root, "t40a");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audioA.FailSetDefault = true;
            audioA.FailSetDefaultHr = CoreAudioErrorClassifier.E_NOINTERFACE;
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = false;
            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(audioA.SetDefaultCallCount == 1,
                    "E_NOINTERFACE must abort immediately after 1 call with zero retries, got " + audioA.SetDefaultCallCount + ".");
                Assert(e.GetStatusSnapshot().Summary == "Audio switching unsupported",
                    "Permanent error must publish 'Audio switching unsupported' summary.");
            }

            // Permanent error: REGDB_E_CLASSNOTREG must stop immediately after 1 call
            string dirB = SubDir(root, "t40b");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audioB.FailSetDefault = true;
            audioB.FailSetDefaultHr = CoreAudioErrorClassifier.REGDB_E_CLASSNOTREG;
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = false;
            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(audioB.SetDefaultCallCount == 1,
                    "REGDB_E_CLASSNOTREG must abort immediately after 1 call with zero retries, got " + audioB.SetDefaultCallCount + ".");
            }

            // Transient error: E_ACCESSDENIED must retry (2 attempts x 2 roles = 4 calls) and succeed once cleared
            string dirC = SubDir(root, "t40c");
            FakeAudioBackend audioC = new FakeAudioBackend();
            audioC.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_ACTIVE, AudioConstants.DEVICE_STATE_ACTIVE);
            audioC.FailSetDefault = true;
            audioC.FailSetDefaultHr = unchecked((int)0x80070005);
            FakeFxSoundBackend fxC = new FakeFxSoundBackend();
            fxC.Power = false;
            using (GuardEngine e = MakeEngine(dirC, audioC, fxC, MakeValidConfig(), false))
            {
                e.RunReconcileSync("device-event");
                Assert(audioC.SetDefaultCallCount == 4,
                    "Transient error must attempt 2 roles x 2 retries = 4 calls, got " + audioC.SetDefaultCallCount + ".");
                audioC.FailSetDefault = false;
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Connected,
                    "Transient failure must recover cleanly on retry.");
            }
        }

        private static void TestManualFxOnRoutesBypassedDefaults(string root)
        {
            string dir = SubDir(root, "t41");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxRealtekId;
            audio.Defaults[1] = FxRealtekId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.Defaults[0] == FxVirtualId && audio.Defaults[1] == FxVirtualId,
                    "Console and Multimedia must be routed to FxSound virtual endpoint.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                for (int i = 0; i < audio.CallLog.Count; i++)
                {
                    Assert(!audio.CallLog[i].StartsWith("SetDefault:2:"), "Must never call SetDefault for eCommunications.");
                }
                Assert(!fx.CallLog.Contains("DisableProcessing"),
                    "Must never call DisableProcessing in manual-ON branch.");
                Assert(fx.CallLog.Contains("SetOutput:" + FxRealtekName) && fx.CallLog.Contains("EnableProcessing"),
                    "Bypassed manual-ON path should invoke idempotent FxSound output/power restore.");
                Assert(fx.Power, "FxSound must remain ON.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished after verified routing.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Disconnected, "Status must report Disconnected after verified routing.");
            }
        }

        private static void TestManualFxOnAlreadyRoutedToFx(string root)
        {
            string dir = SubDir(root, "t42");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(audio.SetDefaultCallCount == 0, "Zero SetDefaultEndpoint calls allowed when already routed to FxSound.");
                Assert(!fx.CallLog.Contains("EnableProcessing") && !fx.CallLog.Contains("DisableProcessing") &&
                       !fx.CallLog.Contains("SetOutput:" + FxRealtekName),
                    "Zero FxSound power/output calls allowed when already routed, output valid, and bridge healthy.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished.");
            }
        }

        private static void TestManualFxOnRoutingFailures(string root)
        {
            // Transient failure retries (2 roles x 2 attempts = 4 calls per attempt x 2 attempts = 8 calls), retains PendingRestore, then recovers
            string dirA = SubDir(root, "t43a");
            string stateA = Path.Combine(dirA, "state.json");
            string logA = Path.Combine(dirA, "guard.log");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioA.Defaults[0] = FxRealtekId;
            audioA.Defaults[1] = FxRealtekId;
            audioA.Defaults[2] = FxUsbId;
            audioA.FailSetDefault = true;
            audioA.FailSetDefaultHr = unchecked((int)0x80070005);
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = true;
            fxA.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(audioA.SetDefaultCallCount == 4, "Transient error must retry (4 calls), got " + audioA.SetDefaultCallCount + ".");
                Assert(fxA.ResetBridgeCallCount == 0, "Routing error must not trigger bridge reset.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Failed routing must publish Error.");
                Assert(new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Transient failure must retain PendingRestore for recovery.");
                Assert(fxA.Power && !fxA.CallLog.Contains("DisableProcessing"),
                    "Must never call DisableProcessing on routing failure.");

                audioA.FailSetDefault = false;
                e.RunReconcileSync("device-event");
                Assert(audioA.Defaults[0] == FxVirtualId && audioA.Defaults[1] == FxVirtualId, "Retry must route Console/Multimedia to FxSound.");
                Assert(new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Recovery must relinquish ownership once verified.");
            }

            // Permanent failure aborts after 1 call, publishes 'Audio switching unsupported', retains PendingRestore
            string dirB = SubDir(root, "t43b");
            string stateB = Path.Combine(dirB, "state.json");
            string logB = Path.Combine(dirB, "guard.log");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioB.Defaults[0] = FxRealtekId;
            audioB.Defaults[1] = FxRealtekId;
            audioB.FailSetDefault = true;
            audioB.FailSetDefaultHr = CoreAudioErrorClassifier.E_NOINTERFACE;
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = true;
            fxB.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(audioB.SetDefaultCallCount == 1, "Permanent error must abort after 1 call, got " + audioB.SetDefaultCallCount + ".");
                Assert(e.GetStatusSnapshot().Summary == "Audio switching unsupported", "Permanent error must report unsupported summary.");
                Assert(new StateStore(stateB, new GuardLogger(logB, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Permanent error must retain PendingRestore.");
                Assert(fxB.Power && !fxB.CallLog.Contains("DisableProcessing"),
                    "Must never call DisableProcessing on permanent error.");
            }
        }

        private static void TestManualFxOnStaleBluetoothOutput(string root)
        {
            // Success path: stale disconnected BT output updated via idempotent FxSound CLI (zero DisableProcessing), defaults routed to FxVirtual
            string dirA = SubDir(root, "t44a");
            string stateA = Path.Combine(dirA, "state.json");
            string logA = Path.Combine(dirA, "guard.log");
            FakeAudioBackend audioA = new FakeAudioBackend();
            audioA.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioA.Defaults[0] = FxRealtekId;
            audioA.Defaults[1] = FxRealtekId;
            audioA.Defaults[2] = FxUsbId;
            FakeFxSoundBackend fxA = new FakeFxSoundBackend();
            fxA.Power = true;
            fxA.SelectedOutput = FxSoundcoreName;

            using (GuardEngine e = MakeEngine(dirA, audioA, fxA, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fxA.SelectedOutput == FxRealtekName, "Stale disconnected BT output must be switched to configured desktop output.");
                Assert(fxA.CallLog.Contains("SetOutput:" + FxRealtekName), "SetOutput(Realtek) must be invoked.");
                Assert(!fxA.CallLog.Contains("DisableProcessing"), "Must never call DisableProcessing while fixing stale BT output.");
                Assert(audioA.Defaults[0] == FxVirtualId && audioA.Defaults[1] == FxVirtualId,
                    "Console and Multimedia must be routed to FxSound virtual endpoint.");
                Assert(audioA.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(new StateStore(stateA, new GuardLogger(logA, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished after output, routing, and bridge verification.");
            }

            // Failure path: FailRestore=true retains PendingRestore and publishes Error
            string dirB = SubDir(root, "t44b");
            string stateB = Path.Combine(dirB, "state.json");
            string logB = Path.Combine(dirB, "guard.log");
            FakeAudioBackend audioB = new FakeAudioBackend();
            audioB.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audioB.Defaults[0] = FxRealtekId;
            audioB.Defaults[1] = FxRealtekId;
            FakeFxSoundBackend fxB = new FakeFxSoundBackend();
            fxB.Power = true;
            fxB.SelectedOutput = FxSoundcoreName;
            fxB.FailRestore = true;

            using (GuardEngine e = MakeEngine(dirB, audioB, fxB, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Failed stale-output restore must publish Error.");
                Assert(new StateStore(stateB, new GuardLogger(logB, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Failed stale-output restore must retain PendingRestore.");
                Assert(!fxB.CallLog.Contains("DisableProcessing"), "Must never call DisableProcessing on failure.");
            }
        }

        private static void TestManualFxOnPreservesAvailableOutput(string root)
        {
            string dir = SubDir(root, "t45");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxRealtekId;
            audio.Defaults[1] = FxRealtekId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxUsbName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.SelectedOutput == FxUsbName, "Available unrelated output must be preserved untouched.");
                Assert(!fx.CallLog.Contains("SetOutput:" + FxRealtekName) && !fx.CallLog.Contains("DisableProcessing"),
                    "Must preserve available USB output and never call DisableProcessing.");
                Assert(audio.Defaults[0] == FxVirtualId && audio.Defaults[1] == FxVirtualId,
                    "Console and Multimedia must be routed to FxSound virtual endpoint.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished.");
            }
        }

        private static void TestManualFxOnDropsPowerPostRoute(string root)
        {
            string dir = SubDir(root, "t46");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxRealtekId;
            audio.Defaults[1] = FxRealtekId;
            audio.Defaults[2] = FxUsbId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;
            // Query 1 (liveBefore): true; Query 2 (before route): true; Query 3+ (after route): drops to false!
            fx.DropPowerFromQueryNumber = 3;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error,
                    "FxSound dropping power after routing must report Error.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Must retain PendingRestore when FxSound drops power post-routing.");
                Assert(audio.Defaults[0] == FxRealtekId && audio.Defaults[1] == FxRealtekId,
                    "Black-hole safety net must route Console/Multimedia back to Realtek when FxSound is OFF.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(!fx.CallLog.Contains("DisableProcessing"), "Must never call DisableProcessing.");
            }
        }

        private static AudioBridgeHealthResult MakeBrokenBridgeResult()
        {
            return AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.09f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.14f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.21f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.11f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.08f, PhysicalPeak = 0.0f }
                },
                true, false, false);
        }

        private static AudioBridgeHealthResult MakeActiveHealthyBridgeResult()
        {
            return AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.09f, PhysicalPeak = 0.19f },
                    new AudioBridgeSample { VirtualPeak = 0.11f, PhysicalPeak = 0.24f },
                    new AudioBridgeSample { VirtualPeak = 0.08f, PhysicalPeak = 0.17f }
                },
                true, false, true);
        }

        private static void TestBrokenBridgeRecoveryFailsAndNoLoop(string root)
        {
            string dir = SubDir(root, "t47");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;
            // Fast path sees broken -> normal attempt sees broken -> post-recovery still broken -> next reconcile still broken
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult());
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult());
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult());
            audio.BridgeProbeDefault = MakeBrokenBridgeResult();

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 1, "Must attempt exactly 1 controlled bridge recovery, got " + fx.ResetBridgeCallCount + ".");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Failed recovery must publish Error.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Failed recovery must retain PendingRestore.");
                Assert(audio.Defaults[0] == FxRealtekId && audio.Defaults[1] == FxRealtekId,
                    "Mandatory fallback must route Console/Multimedia off dead FxVirtual onto Realtek.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");

                // Second reconcile in same disconnect cycle must NOT power-cycle again.
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 1, "Must never repeat bridge recovery loop in same disconnect cycle (got " + fx.ResetBridgeCallCount + ").");
            }
        }

        private static void TestBrokenBridgeRecoverySucceeds(string root)
        {
            string dir = SubDir(root, "t48");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult()); // fast path
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult()); // non-destructive attempt
            audio.BridgeProbeResults.Enqueue(MakeActiveHealthyBridgeResult()); // post-recovery verified!

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 1, "Must execute exactly 1 controlled bridge recovery.");
                Assert(fx.Power && fx.SelectedOutput == FxRealtekName, "FxSound must remain ON on Realtek after recovery.");
                Assert(audio.Defaults[0] == FxVirtualId && audio.Defaults[1] == FxVirtualId, "Console/Multimedia must be on FxVirtual.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished only after verified recovery.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Disconnected, "Status must report Disconnected after verified recovery.");
            }
        }

        private static void TestAudioBridgeGapsAndMutedNoFalseRecovery(string root)
        {
            // (a) Only 2 active-silent samples (< 3 threshold)
            AudioBridgeHealthResult shortGap = AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.04f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.0f, PhysicalPeak = 0.0f }
                },
                true, false, false);
            Assert(shortGap.IsHealthy && !shortGap.ConfirmedBrokenBridge, "Short gap (<3 samples) must not trigger broken-bridge recovery.");

            // (b) Intermittent non-zero physical peak
            AudioBridgeHealthResult intermittent = AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.08f }
                },
                true, false, false);
            Assert(intermittent.IsHealthy && !intermittent.ConfirmedBrokenBridge, "Intermittent non-zero physical output must not trigger recovery.");

            // (c) Physical endpoint muted
            AudioBridgeHealthResult muted = AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.05f, PhysicalPeak = 0.0f }
                },
                true, true, false);
            Assert(muted.IsHealthy && !muted.ConfirmedBrokenBridge, "Muted physical endpoint must never trigger broken-bridge recovery.");

            // (d) Idle silence
            AudioBridgeHealthResult idle = AudioBridgeHealthEvaluator.Evaluate(
                new List<AudioBridgeSample>
                {
                    new AudioBridgeSample { VirtualPeak = 0.0f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.0f, PhysicalPeak = 0.0f },
                    new AudioBridgeSample { VirtualPeak = 0.0f, PhysicalPeak = 0.0f }
                },
                true, false, false);
            Assert(idle.IsHealthy && !idle.ConfirmedBrokenBridge, "Idle silence must never trigger recovery.");

            // Engine integration check: zero resets when bridge reports short gap
            string dir = SubDir(root, "t49");
            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.BridgeProbeDefault = shortGap;
            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;
            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 0, "Engine must not power-cycle FxSound on temporary audio gap.");
            }
        }

        private static void TestFallbackDetectsFxSoundReclaim(string root)
        {
            string dir = SubDir(root, "t50");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;
            audio.BridgeProbeDefault = MakeBrokenBridgeResult();
            audio.ReclaimToIdAfterFallback = FxVirtualId;

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxRealtekName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 1, "Expected 1 recovery attempt before fallback.");
                Assert(e.GetStatusSnapshot().Kind == GuardStatusKind.Error, "Reclaimed fallback must report Error.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.PendingRestore,
                    "Must retain PendingRestore when fallback is reclaimed.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                string log = ReadSharedText(logPath);
                Assert(log.IndexOf("reclaimed Windows defaults", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Log must report that FxSound reclaimed Windows defaults during fallback.");
            }
        }

        private static void TestBrokenBridgePreservesUserOutput(string root)
        {
            string dir = SubDir(root, "t51");
            string statePath = Path.Combine(dir, "state.json");
            string logPath = Path.Combine(dir, "guard.log");

            FakeAudioBackend audio = new FakeAudioBackend();
            audio.Endpoints = MakeStandardEndpoints(AudioConstants.DEVICE_STATE_UNPLUGGED, AudioConstants.DEVICE_STATE_ACTIVE);
            audio.Defaults[0] = FxVirtualId;
            audio.Defaults[1] = FxVirtualId;
            audio.Defaults[2] = FxUsbId;
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult());
            audio.BridgeProbeResults.Enqueue(MakeBrokenBridgeResult());
            audio.BridgeProbeResults.Enqueue(MakeActiveHealthyBridgeResult());

            FakeFxSoundBackend fx = new FakeFxSoundBackend();
            fx.Power = true;
            fx.SelectedOutput = FxUsbName;

            using (GuardEngine e = MakeEngine(dir, audio, fx, MakeValidConfig(), true))
            {
                e.RunReconcileSync("device-event");
                Assert(fx.ResetBridgeCallCount == 1, "Expected 1 controlled recovery attempt.");
                Assert(fx.LastResetTargetOutput == FxUsbName, "Bridge recovery must preserve available user-selected output (USB PnP).");
                Assert(fx.SelectedOutput == FxUsbName, "Final FxSound output must remain USB PnP.");
                Assert(audio.Defaults[0] == FxVirtualId && audio.Defaults[1] == FxVirtualId, "Console/Multimedia must be on FxVirtual.");
                Assert(audio.Defaults[2] == FxUsbId, "Communications role must remain untouched.");
                Assert(new StateStore(statePath, new GuardLogger(logPath, 51200)).LoadSnapshot().OwnershipState == FxOwnershipState.Relinquished,
                    "Ownership must transition to Relinquished after verified recovery.");
            }
        }
    }
}
