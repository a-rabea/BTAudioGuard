using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32;

namespace BTAudioGuard
{
    public sealed class GuardEngine : IDisposable
    {
        private readonly IAudioBackend _audio;
        private readonly IFxSoundBackend _fxSound;
        private readonly ConfigStore _configStore;
        private readonly StateStore _stateStore;
        private readonly GuardLogger _logger;
        private readonly bool _dryRun;
        private readonly bool _manageSystemEvents;

        private readonly object _stateLock = new object();
        private readonly AutoResetEvent _stopEvent = new AutoResetEvent(false);
        private readonly AutoResetEvent _workEvent = new AutoResetEvent(false);
        private Timer _debounceTimer;
        private Thread _workerThread;

        private GuardConfig _config = new GuardConfig();
        private bool _configValid;
        private bool _configExists;
        private string _configError;
        private IList<AudioEndpointInfo> _cachedEndpoints = new List<AudioEndpointInfo>();
        private GuardStatusSnapshot _status = new GuardStatusSnapshot();
        private bool? _lastObservedConnected = null;
        private bool _needsRecovery = false;
        private bool _pendingDesktopRecovery = false;
        private bool _manualBridgeResetAttempted = false;
        private int _pendingReason = 0; // 1 = device-event, 2 = resume, 3 = config-applied
        private bool _started;
        private bool _disposed;

        public event Action<GuardStatusSnapshot> StatusChanged;

        public GuardEngine(
            IAudioBackend audio,
            IFxSoundBackend fxSound,
            ConfigStore configStore,
            StateStore stateStore,
            GuardLogger logger,
            bool dryRun,
            bool manageSystemEvents)
        {
            _audio = audio;
            _fxSound = fxSound;
            _configStore = configStore;
            _stateStore = stateStore;
            _logger = logger;
            _dryRun = dryRun;
            _manageSystemEvents = manageSystemEvents;
        }

        public bool IsDryRun
        {
            get { return _dryRun; }
        }

        public string LogFilePath
        {
            get { return _logger.LogFilePath; }
        }

        public string ConfigFilePath
        {
            get { return _configStore.ConfigFilePath; }
        }

        public GuardConfig GetCurrentConfig()
        {
            lock (_stateLock)
            {
                return _config.Clone();
            }
        }

        public bool IsConfigValid()
        {
            lock (_stateLock)
            {
                return _configValid;
            }
        }

        public string GetConfigError()
        {
            lock (_stateLock)
            {
                return _configError ?? string.Empty;
            }
        }

        public GuardStatusSnapshot GetStatusSnapshot()
        {
            lock (_stateLock)
            {
                return CopySnapshot(_status);
            }
        }

        public IList<AudioEndpointInfo> GetDiscoveredEndpoints()
        {
            lock (_stateLock)
            {
                List<AudioEndpointInfo> copy = new List<AudioEndpointInfo>(_cachedEndpoints.Count);
                for (int i = 0; i < _cachedEndpoints.Count; i++)
                {
                    copy.Add(_cachedEndpoints[i].Clone());
                }
                return copy;
            }
        }

        public IList<AudioEndpointInfo> RefreshDevices()
        {
            IList<AudioEndpointInfo> endpoints = _audio.EnumerateRenderEndpoints();
            lock (_stateLock)
            {
                _cachedEndpoints = endpoints;
            }
            return GetDiscoveredEndpoints();
        }

        public void LoadInitialConfigAndState()
        {
            ConfigLoadResult loaded = _configStore.Load();
            lock (_stateLock)
            {
                _config = loaded.Config.Clone();
                _configExists = loaded.Exists;
                _configValid = loaded.IsValid;
                _configError = loaded.Error;
            }
            _logger.SetMaxLogBytes(_config.MaxLogBytes);
            _fxSound.SetConfiguredPath(_config.FxSoundExePath);
            _stateStore.Load();
        }

        public void Start()
        {
            lock (_stateLock)
            {
                if (_started || _disposed)
                {
                    return;
                }
                _started = true;
            }

            LoadInitialConfigAndState();
            _debounceTimer = new Timer(OnDebounceFired, null, Timeout.Infinite, Timeout.Infinite);

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Name = "BTAudioGuard.Worker";
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();
        }

        public void Stop()
        {
            lock (_stateLock)
            {
                if (!_started)
                {
                    return;
                }
                _started = false;
            }

            if (_manageSystemEvents)
            {
                try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            }

            try { if (_debounceTimer != null) _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
            try { _stopEvent.Set(); } catch { }

            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(3000);
            }
        }

        public bool ApplyConfig(GuardConfig newConfig, out string error)
        {
            error = null;
            if (newConfig == null)
            {
                error = "Configuration is null.";
                return false;
            }

            if (!_configStore.Save(newConfig, out error))
            {
                return false;
            }

            GuardConfig prevConfig;
            bool? prevConnected;
            lock (_stateLock)
            {
                prevConfig = _config.Clone();
                prevConnected = _lastObservedConnected;
                _config = newConfig.Clone();
                _configExists = true;
                _configValid = true;
                _configError = null;
                _lastObservedConnected = null;
                _needsRecovery = false;
                _pendingDesktopRecovery = false;
                _manualBridgeResetAttempted = false;
            }

            _logger.SetMaxLogBytes(newConfig.MaxLogBytes);
            _fxSound.SetConfiguredPath(newConfig.FxSoundExePath);
            _logger.LogInfo(string.Format(
                "Configuration saved (autoSwitch={0}, fxSound={1}, switchComm={2}, bt='{3}', desktop='{4}', dryRun={5}).",
                newConfig.AutoSwitchEnabled, newConfig.FxSoundEnabled, newConfig.SwitchCommunicationsRole,
                newConfig.BluetoothDeviceName, newConfig.DesktopDeviceName, _dryRun));

            if (!_dryRun)
            {
                bool autoDisabled = !newConfig.AutoSwitchEnabled;
                bool fxDisabled = !newConfig.FxSoundEnabled;
                if (autoDisabled || fxDisabled)
                {
                    GuardStateSnapshot st = _stateStore.LoadSnapshot();
                    if (st.OwnershipState == FxOwnershipState.PendingRestore)
                    {
                        string reason = (autoDisabled && fxDisabled)
                            ? "auto-switch-and-fxsound-disabled"
                            : (autoDisabled ? "auto-switch-disabled" : "fxsound-management-disabled");
                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, reason);
                        string btNote = prevConnected.HasValue
                            ? (prevConnected.Value ? "connected" : "disconnected")
                            : "unknown";
                        _logger.LogInfo(
                            "Settings change relinquished pending FxSound ownership (reason=" + reason +
                            ", btState=" + btNote + "). FxSound was left unchanged and will not be auto-enabled if settings are later re-enabled.");
                    }
                }
                else if (!prevConfig.FxSoundEnabled ||
                         !string.Equals(prevConfig.FxSoundExePath ?? string.Empty, newConfig.FxSoundExePath ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    LogFxSoundVersionDiagnostics(newConfig);
                }
            }

            if (_started)
            {
                ScheduleReconcile(3, 50);
            }
            return true;
        }

        public bool SetAutoSwitchEnabled(bool enabled, out string error)
        {
            GuardConfig cfg = GetCurrentConfig();
            cfg.AutoSwitchEnabled = enabled;
            return ApplyConfig(cfg, out error);
        }

        private void WorkerLoop()
        {
            try
            {
                _audio.RegisterNotifications(OnRenderDeviceEvent);
                if (_manageSystemEvents)
                {
                    SystemEvents.PowerModeChanged += OnPowerModeChanged;
                }

                _logger.LogInfo("BTAudioGuard engine started" + (_dryRun ? " (DEV DRY-RUN mode)." : "."));
                LogFxSoundVersionDiagnostics(GetCurrentConfig());
                RunReconcileSync("startup");

                WaitHandle[] handles = new WaitHandle[] { _stopEvent, _workEvent };
                while (true)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 0)
                    {
                        _logger.LogInfo("BTAudioGuard engine stopped cleanly.");
                        break;
                    }

                    int code = Interlocked.Exchange(ref _pendingReason, 0);
                    string reason = code == 2 ? "resume" : (code == 3 ? "config-applied" : "device-event");
                    RunReconcileSync(reason);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("Engine worker fatal error: " + ex.Message);
                PublishStatus(GuardStatusKind.Error, "Engine error", ex.Message, "Unknown", "Unknown", "Unknown", ex.Message);
            }
            finally
            {
                // Unregister and release notification COM object on the same MTA worker thread.
                try { _audio.UnregisterNotifications(); } catch { }
            }
        }

        private void OnRenderDeviceEvent(string deviceId)
        {
            // Strictly nonblocking callback.
            GuardConfig cfg;
            IList<AudioEndpointInfo> endpoints;
            bool pendingDesktopRecovery;
            lock (_stateLock)
            {
                cfg = _config;
                endpoints = _cachedEndpoints;
                pendingDesktopRecovery = _pendingDesktopRecovery;
            }

            if (string.IsNullOrEmpty(deviceId))
            {
                return;
            }

            // Detect events for the configured desktop device (by ID or cached exact FriendlyName).
            bool isDesktopEvent = !string.IsNullOrEmpty(cfg.DesktopDeviceId) &&
                string.Equals(deviceId, cfg.DesktopDeviceId, StringComparison.OrdinalIgnoreCase);

            if (!isDesktopEvent && !string.IsNullOrEmpty(cfg.DesktopDeviceName))
            {
                for (int i = 0; i < endpoints.Count; i++)
                {
                    AudioEndpointInfo ep = endpoints[i];
                    if (string.Equals(ep.Id, deviceId, StringComparison.OrdinalIgnoreCase) &&
                        !ep.IsFxSoundVirtual &&
                        !ep.IsHandsFree &&
                        string.Equals(ep.FriendlyName, cfg.DesktopDeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        isDesktopEvent = true;
                        break;
                    }
                }
            }

            if (isDesktopEvent)
            {
                if (pendingDesktopRecovery)
                {
                    ScheduleReconcile(1, cfg.DebounceMs);
                }
                return;
            }

            bool isKnownUnrelated = false;
            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioEndpointInfo ep = endpoints[i];
                if (string.Equals(ep.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    if (ep.IsHandsFree || ep.IsFxSoundVirtual)
                    {
                        isKnownUnrelated = true;
                    }
                    else if (!ep.IsBluetoothA2dp &&
                             !string.Equals(ep.Id, cfg.BluetoothDeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        isKnownUnrelated = true;
                    }
                    break;
                }
            }

            if (!isKnownUnrelated)
            {
                ScheduleReconcile(1, cfg.DebounceMs);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                int delay;
                lock (_stateLock)
                {
                    delay = _config.DebounceMs;
                }
                ScheduleReconcile(2, delay);
            }
        }

        private void ScheduleReconcile(int reasonCode, int delayMs)
        {
            int current = Interlocked.CompareExchange(ref _pendingReason, 0, 0);
            while (current < reasonCode)
            {
                int prev = Interlocked.CompareExchange(ref _pendingReason, reasonCode, current);
                if (prev == current)
                {
                    break;
                }
                current = prev;
            }
            try
            {
                if (_debounceTimer != null)
                {
                    _debounceTimer.Change(delayMs, Timeout.Infinite);
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void OnDebounceFired(object state)
        {
            try
            {
                _workEvent.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void RunReconcileSync(string reason)
        {
            try
            {
                GuardConfig cfg;
                bool cfgValid;
                bool cfgExists;
                string cfgErr;
                lock (_stateLock)
                {
                    cfg = _config.Clone();
                    cfgValid = _configValid;
                    cfgExists = _configExists;
                    cfgErr = _configError;
                }

                IList<AudioEndpointInfo> endpoints = _audio.EnumerateRenderEndpoints();
                lock (_stateLock)
                {
                    _cachedEndpoints = endpoints;
                }

                GuardStateSnapshot stateSnap = _stateStore.LoadSnapshot();
                bool persistedFlag = stateSnap.DisabledByAgent;
                string fxLabel = DescribeFxSoundState(cfg);

                if (!cfgExists && !cfg.AutoSwitchEnabled)
                {
                    PublishStatus(
                        _dryRun ? GuardStatusKind.DryRun : GuardStatusKind.Unconfigured,
                        _dryRun ? "Dev dry-run (not configured)" : "Setup required",
                        "Select your Bluetooth and desktop audio devices, then enable automatic switching.",
                        "Not selected",
                        "Not selected",
                        fxLabel,
                        string.Empty);
                    return;
                }

                if (!cfgValid)
                {
                    PublishStatus(
                        GuardStatusKind.Error,
                        "Configuration error",
                        cfgErr ?? "Invalid config.json.",
                        "Unknown",
                        "Unknown",
                        fxLabel,
                        cfgErr ?? "Invalid config.json.");
                    return;
                }

                EndpointMatchResult btMatch = DeviceMatcher.Match(
                    endpoints, cfg.BluetoothDeviceId, cfg.BluetoothDeviceName, true, true);
                EndpointMatchResult deskMatch = DeviceMatcher.Match(
                    endpoints, cfg.DesktopDeviceId, cfg.DesktopDeviceName, false, true);

                string btStatusText = FormatMatchStatus(btMatch);
                string deskStatusText = FormatMatchStatus(deskMatch);

                if (!cfg.AutoSwitchEnabled)
                {
                    if (!_dryRun && stateSnap.OwnershipState == FxOwnershipState.PendingRestore)
                    {
                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "auto-switch-disabled");
                        _logger.LogInfo("Reconcile: AutoSwitchEnabled is false while pending FxSound restoration existed; ownership relinquished without modifying FxSound.");
                    }
                    PublishStatus(
                        _dryRun ? GuardStatusKind.DryRun : GuardStatusKind.Disabled,
                        _dryRun ? "Dev dry-run (switching off)" : "Automatic switching paused",
                        "Audio routing is not being modified.",
                        btStatusText,
                        deskStatusText,
                        fxLabel,
                        string.Empty);
                    return;
                }

                if (_dryRun)
                {
                    string dryDetail = btMatch.Found && btMatch.Endpoint.IsActive
                        ? "Would disable FxSound (if ON) and route playback to Bluetooth (dry-run: no changes made)."
                        : "Monitoring ready (dry-run: no audio changes made).";
                    PublishStatus(GuardStatusKind.DryRun, "Dev dry-run active", dryDetail, btStatusText, deskStatusText, fxLabel, string.Empty);
                    return;
                }

                if (!cfg.FxSoundEnabled && stateSnap.OwnershipState == FxOwnershipState.PendingRestore)
                {
                    _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "fxsound-management-disabled");
                    _logger.LogInfo("Reconcile: FxSoundEnabled is false while pending FxSound restoration existed; ownership relinquished without modifying FxSound.");
                    stateSnap = _stateStore.LoadSnapshot();
                    persistedFlag = stateSnap.DisabledByAgent;
                }

                if (btMatch.Ambiguous)
                {
                    _logger.LogError("Connect/reconcile aborted safely: " + btMatch.Reason);
                    PublishStatus(GuardStatusKind.Error, "Ambiguous Bluetooth device", btMatch.Reason, btStatusText, deskStatusText, fxLabel, btMatch.Reason);
                    return;
                }

                bool isConnected = btMatch.Found && btMatch.Endpoint.IsActive;
                bool isStartupOrResume = string.Equals(reason, "startup", StringComparison.Ordinal) ||
                                         string.Equals(reason, "resume", StringComparison.Ordinal) ||
                                         string.Equals(reason, "config-applied", StringComparison.Ordinal);

                bool lastConnectedValid;
                bool lastConnectedValue;
                bool needsRecovery;
                lock (_stateLock)
                {
                    lastConnectedValid = _lastObservedConnected.HasValue;
                    lastConnectedValue = _lastObservedConnected.GetValueOrDefault(false);
                    needsRecovery = _needsRecovery;
                }

                // Ignore spurious events for unrelated newly added endpoints when BT state did not change
                // and no prior transition requires recovery or retry.
                if (!isStartupOrResume && !needsRecovery && lastConnectedValid && lastConnectedValue == isConnected)
                {
                    return;
                }

                bool ok = isConnected
                    ? HandleConnect(cfg, btMatch.Endpoint, deskStatusText, persistedFlag, reason)
                    : HandleDisconnect(cfg, endpoints, btStatusText, deskMatch, persistedFlag, reason, isStartupOrResume);

                lock (_stateLock)
                {
                    if (ok)
                    {
                        _lastObservedConnected = isConnected;
                        _needsRecovery = false;
                        _pendingDesktopRecovery = false;
                        if (isConnected)
                        {
                            _manualBridgeResetAttempted = false;
                        }
                    }
                    else
                    {
                        _lastObservedConnected = null;
                        _needsRecovery = true;
                        _pendingDesktopRecovery = !isConnected;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("Reconcile (" + reason + ") failed: " + ex.Message);
                PublishStatus(GuardStatusKind.Error, "Error", ex.Message, "Unknown", "Unknown", "Unknown", ex.Message);
            }
        }

        private void LogFxSoundVersionDiagnostics(GuardConfig cfg)
        {
            if (cfg == null || !cfg.FxSoundEnabled)
            {
                return;
            }
            FxSoundVersionInfo vi = _fxSound.GetVersionInfo();
            if (vi == null)
            {
                return;
            }
            if (vi.Status == FxSoundVersionStatus.BelowBaseline ||
                vi.Status == FxSoundVersionStatus.NewerUntested ||
                vi.Status == FxSoundVersionStatus.Unknown)
            {
                _logger.LogWarn("FxSound compatibility check: " + vi.DiagnosticMessage);
            }
            else
            {
                _logger.LogInfo("FxSound compatibility check: " + vi.DiagnosticMessage);
            }
        }

        private string DescribeFxSoundState(GuardConfig cfg)
        {
            if (!cfg.FxSoundEnabled)
            {
                return "Integration disabled";
            }
            if (!_fxSound.IsInstalled())
            {
                return "Not installed";
            }
            if (!_fxSound.IsRunning())
            {
                return "Installed (closed)";
            }
            if (_dryRun)
            {
                // Do not spawn FxSound --status repeatedly in dry-run UI load.
                return "Running (dry-run)";
            }
            return "Running";
        }

        private static string FormatMatchStatus(EndpointMatchResult match)
        {
            if (match.Ambiguous)
            {
                return "Ambiguous (" + match.Reason + ")";
            }
            if (!match.Found || match.Endpoint == null)
            {
                return "Not found";
            }
            return AudioConstants.StateToLabel(match.Endpoint.State);
        }

        private bool HandleConnect(GuardConfig cfg, AudioEndpointInfo btEndpoint, string deskStatusText, bool persistedFlag, string reason)
        {
            bool manageFx = cfg.FxSoundEnabled && _fxSound.IsInstalled();
            bool fxRunning = manageFx && _fxSound.IsRunning();
            string fxLabel = !cfg.FxSoundEnabled ? "Integration disabled"
                : (!_fxSound.IsInstalled() ? "Not installed"
                : (fxRunning ? "Running" : "Installed (closed)"));

            _logger.LogInfo(string.Format("Connect ({0}): BT={1} ({2}), fxRunning={3}, persistedDisabledByAgent={4}.",
                reason, btEndpoint.Id, btEndpoint.FriendlyName, fxRunning, persistedFlag));

            if (fxRunning)
            {
                FxSoundStatus st = _fxSound.QueryStatus();
                if (st == null)
                {
                    _logger.LogWarn("Connect: FxSound is running but --status failed; proceeding to set defaults.");
                }
                else if (st.Power)
                {
                    // Persist restoration obligation BEFORE disabling FxSound (crash safety).
                    if (!_stateStore.SetOwnershipState(FxOwnershipState.PendingRestore, "bt-connect-disabled-fxsound"))
                    {
                        string msg = "Aborting FxSound power-off because state.json could not be persisted.";
                        _logger.LogError("Connect: " + msg);
                        PublishStatus(GuardStatusKind.Error, "State persistence failed", msg, "Connected", deskStatusText, "Running (ON)", msg);
                        return false;
                    }

                    bool cmdOk = _fxSound.DisableProcessing();
                    Thread.Sleep(350);
                    FxSoundStatus after = _fxSound.IsRunning() ? _fxSound.QueryStatus() : null;

                    if ((!cmdOk || after == null || after.Power) && _fxSound.IsRunning())
                    {
                        Thread.Sleep(400);
                        cmdOk = _fxSound.DisableProcessing();
                        Thread.Sleep(350);
                        after = _fxSound.IsRunning() ? _fxSound.QueryStatus() : null;
                    }

                    if (!_fxSound.IsRunning())
                    {
                        // User closed FxSound mid-connect; no running FxSound processing to restore.
                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "fxsound-exited-mid-connect");
                        _logger.LogInfo("Connect: FxSound exited during disable transition; relinquished ownership without relaunching.");
                        fxLabel = "Installed (closed)";
                    }
                    else if (after != null && after.Power)
                    {
                        _stateStore.SetOwnershipState(FxOwnershipState.None, "disable-failed-rollback");
                        _logger.LogError("Connect: FxSound stayed power=true after retry; rolled back ownership to none.");
                        fxLabel = "Running (ON)";
                    }
                    else if (after != null && !after.Power)
                    {
                        _logger.LogInfo("Connect: FxSound processing disabled (power=false) and pending_restore persisted.");
                        fxLabel = "Running (OFF by guard)";
                    }
                    else
                    {
                        _logger.LogWarn("Connect: could not verify FxSound power after --power=0; keeping pending_restore for safety.");
                        fxLabel = "Running (status unverified)";
                    }
                }
                else
                {
                    _logger.LogInfo("Connect: FxSound already OFF (power=false); preserving disabledByAgent=" + persistedFlag + ".");
                    fxLabel = persistedFlag ? "Running (OFF by guard)" : "Running (OFF by user)";
                }
            }
            else if (manageFx)
            {
                _logger.LogInfo("Connect: FxSound is not running; preserving disabledByAgent=" + persistedFlag + ".");
            }

            int[] roles = cfg.SwitchCommunicationsRole
                ? new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia, AudioConstants.eCommunications }
                : new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
            string rolesLabel = cfg.SwitchCommunicationsRole
                ? "Console/Multimedia/Communications"
                : "Console/Multimedia";
            bool permanentFailure;
            string failureDetail;
            bool allOk = SetAndVerifyDefaults(btEndpoint.Id, roles, "Connect", out permanentFailure, out failureDetail);
            if (allOk)
            {
                _logger.ClearErrorDedup();
                _logger.LogInfo("Connect complete: " + rolesLabel + " verified on " + btEndpoint.Id + ".");
                PublishStatus(
                    GuardStatusKind.Connected,
                    "Connected — Bluetooth active",
                    "Routed to " + btEndpoint.FriendlyName,
                    "Connected",
                    deskStatusText,
                    fxLabel,
                    string.Empty);
                return true;
            }
            else
            {
                string summary = permanentFailure ? "Audio switching unsupported" : "Routing error";
                string err = permanentFailure
                    ? failureDetail
                    : ("Failed verifying all default playback roles on " + btEndpoint.FriendlyName + ".");
                PublishStatus(GuardStatusKind.Error, summary, err, "Connected", deskStatusText, fxLabel, err);
                return false;
            }
        }

        private bool HandleDisconnect(
            GuardConfig cfg,
            IList<AudioEndpointInfo> endpoints,
            string btStatusText,
            EndpointMatchResult deskMatch,
            bool persistedFlag,
            string reason,
            bool isStartupOrResume)
        {
            bool manageFx = cfg.FxSoundEnabled && _fxSound.IsInstalled();
            bool fxRunning = manageFx && _fxSound.IsRunning();
            string fxLabel = !cfg.FxSoundEnabled ? "Integration disabled"
                : (!_fxSound.IsInstalled() ? "Not installed"
                : (fxRunning ? "Running" : "Installed (closed)"));

            // On startup/resume/config-applied, if BT is disconnected and we did not disable FxSound, do not touch routing.
            if (isStartupOrResume && !persistedFlag)
            {
                PublishStatus(
                    GuardStatusKind.Monitoring,
                    "Monitoring — Speakers active",
                    "Waiting for " + cfg.BluetoothDeviceName + ".",
                    btStatusText,
                    FormatMatchStatus(deskMatch),
                    fxLabel,
                    string.Empty);
                return true;
            }

            if (deskMatch.Ambiguous)
            {
                _logger.LogError("Disconnect aborted safely: " + deskMatch.Reason);
                PublishStatus(GuardStatusKind.Error, "Ambiguous desktop device", deskMatch.Reason, btStatusText, FormatMatchStatus(deskMatch), fxLabel, deskMatch.Reason);
                return false;
            }

            bool deskActive = deskMatch.Found && deskMatch.Endpoint.IsActive;
            _logger.LogInfo(string.Format("Disconnect ({0}): desktopActive={1}, fxRunning={2}, persistedDisabledByAgent={3}.",
                reason, deskActive, fxRunning, persistedFlag));

            if (!deskActive)
            {
                string msg = "Configured desktop device '" + cfg.DesktopDeviceName + "' is not active; deferring restoration.";
                _logger.LogWarn("Disconnect: " + msg);
                PublishStatus(GuardStatusKind.Error, "Desktop device unavailable", msg, btStatusText, FormatMatchStatus(deskMatch), fxLabel, msg);
                return false;
            }

            AudioEndpointInfo desktop = deskMatch.Endpoint;
            AudioEndpointInfo fxVirtual = DeviceMatcher.FindFxSoundVirtual(endpoints);

            if (persistedFlag)
            {
                if (fxRunning && fxVirtual != null && fxVirtual.IsActive)
                {
                    // Re-verify live FxSound state before modifying it; never assume a persisted flag
                    // proves FxSound is still in the state the agent originally created.
                    FxSoundStatus liveBefore = _fxSound.QueryStatus();
                    bool verified = false;
                    bool fxExitedMidRestore = false;

                    if (!_fxSound.IsRunning())
                    {
                        fxExitedMidRestore = true;
                    }
                    else if (liveBefore == null)
                    {
                        string ambigMsg = "Could not verify live FxSound status before restore; preserving pending_restore ownership without guessing.";
                        _logger.LogWarn("Disconnect: " + ambigMsg);
                        PublishStatus(GuardStatusKind.Error, "FxSound status unverified", ambigMsg, btStatusText, "Connected", "Running (status unverified)", ambigMsg);
                        return false;
                    }
                    else if (liveBefore.Power)
                    {
                        string selectedOut = (liveBefore.SelectedOutput ?? string.Empty).Trim();
                        string btName = (cfg.BluetoothDeviceName ?? string.Empty).Trim();
                        AudioEndpointInfo matchedActiveOutput = null;

                        if (!string.IsNullOrEmpty(selectedOut) &&
                            !string.Equals(selectedOut, btName, StringComparison.OrdinalIgnoreCase))
                        {
                            for (int i = 0; i < endpoints.Count; i++)
                            {
                                AudioEndpointInfo ep = endpoints[i];
                                if (ep != null &&
                                    ep.IsActive &&
                                    !ep.IsFxSoundVirtual &&
                                    !ep.IsHandsFree &&
                                    !ep.IsBluetoothA2dp &&
                                    string.Equals(ep.FriendlyName, selectedOut, StringComparison.OrdinalIgnoreCase))
                                {
                                    matchedActiveOutput = ep;
                                    break;
                                }
                            }
                        }

                        string targetOutputName;
                        string targetOutputId;
                        bool outputChanged;
                        if (matchedActiveOutput != null)
                        {
                            targetOutputName = matchedActiveOutput.FriendlyName;
                            targetOutputId = matchedActiveOutput.Id;
                            outputChanged = false;
                        }
                        else
                        {
                            targetOutputName = desktop.FriendlyName;
                            targetOutputId = desktop.Id;
                            outputChanged = true;
                            _logger.LogInfo("Disconnect: FxSound is manually ON with unavailable/stale selected_output '" +
                                selectedOut + "'; will target configured desktop output '" + desktop.FriendlyName +
                                "' without turning FxSound OFF.");
                        }

                        // Fast path: output is already valid and Windows defaults already point to FxSound virtual.
                        if (!outputChanged)
                        {
                            string fastC = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                            string fastM = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                            if (string.Equals(fastC, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(fastM, fxVirtual.Id, StringComparison.OrdinalIgnoreCase))
                            {
                                Thread.Sleep(250);
                                if (!_fxSound.IsRunning())
                                {
                                    fxExitedMidRestore = true;
                                }
                                else
                                {
                                    FxSoundStatus settled = _fxSound.QueryStatus();
                                    string settledC = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                    string settledM = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                                    AudioBridgeHealthResult fastBridge = null;
                                    if (settled != null && settled.Power &&
                                        string.Equals(settledC, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(settledM, fxVirtual.Id, StringComparison.OrdinalIgnoreCase))
                                    {
                                        fastBridge = _audio.ProbeAudioBridgeHealth(fxVirtual.Id, targetOutputId);
                                    }
                                    if (settled != null && settled.Power &&
                                        string.Equals(settledC, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(settledM, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                        fastBridge != null && fastBridge.IsHealthy)
                                    {
                                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "user-manual-fxsound-on");
                                        _logger.ClearErrorDedup();
                                        _logger.LogInfo("Disconnect: FxSound is already ON (power=true, output='" + targetOutputName +
                                            "'), Console/Multimedia verified on FxSound virtual endpoint, " + fastBridge.Diagnostic +
                                            " Relinquishing ownership without CLI or routing calls.");
                                        PublishStatus(
                                            GuardStatusKind.Disconnected,
                                            "Monitoring — Speakers active (FxSound ON)",
                                            "FxSound was already enabled manually; Console/Multimedia and bridge verified.",
                                            btStatusText,
                                            "Connected",
                                            "Running (ON)",
                                            string.Empty);
                                        return true;
                                    }
                                    _logger.LogWarn("Disconnect: manual FxSound-ON settle check detected drift or broken bridge (" +
                                        (fastBridge != null ? fastBridge.Diagnostic : "power/defaults drifted") +
                                        "); proceeding with restoration.");
                                }
                            }
                        }

                        if (!fxExitedMidRestore)
                        {
                            bool permanentFailure = false;
                            string failureDetail = string.Empty;
                            bool manualVerified = false;
                            string lastVerifyError = string.Empty;
                            AudioBridgeHealthResult bridgeResult = null;
                            FxSoundStatus after = null;
                            string cDef = null;
                            string mDef = null;

                            // Step 1: One non-destructive idempotent attempt (--output -> --power=1, never --power=0).
                            bool cliOk = _fxSound.RestoreOutputAndEnable(targetOutputName);
                            if (!_fxSound.IsRunning())
                            {
                                fxExitedMidRestore = true;
                            }
                            else
                            {
                                Thread.Sleep(450);
                                if (!_fxSound.IsRunning())
                                {
                                    fxExitedMidRestore = true;
                                }
                                else
                                {
                                    after = _fxSound.QueryStatus();
                                    cDef = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                    mDef = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);

                                    if (after != null && after.Power &&
                                        (!string.Equals(cDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) ||
                                         !string.Equals(mDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                                        bool routedOk = SetAndVerifyDefaults(fxVirtual.Id, roles, "Disconnect(ManualFxOnRouteVirtual)", out permanentFailure, out failureDetail);
                                        if (permanentFailure)
                                        {
                                            lastVerifyError = failureDetail;
                                        }
                                        else if (routedOk)
                                        {
                                            Thread.Sleep(350);
                                            if (!_fxSound.IsRunning())
                                            {
                                                fxExitedMidRestore = true;
                                            }
                                            else
                                            {
                                                after = _fxSound.QueryStatus();
                                                cDef = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                                mDef = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                                            }
                                        }
                                    }

                                    if (!fxExitedMidRestore && !permanentFailure)
                                    {
                                        bool powerOk = after != null && after.Power;
                                        bool outOk = after != null && string.Equals(after.SelectedOutput, targetOutputName, StringComparison.OrdinalIgnoreCase);
                                        bool defOk = string.Equals(cDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                                     string.Equals(mDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase);
                                        if (powerOk && defOk)
                                        {
                                            bridgeResult = _audio.ProbeAudioBridgeHealth(fxVirtual.Id, targetOutputId);
                                        }
                                        if (cliOk && powerOk && outOk && defOk && bridgeResult != null && bridgeResult.IsHealthy)
                                        {
                                            manualVerified = true;
                                        }
                                        else
                                        {
                                            lastVerifyError = string.Format(
                                                "Manual FxSound-ON verify incomplete: cliOk={0}, power={1}, output='{2}', console={3}, multimedia={4}, bridge={5}.",
                                                cliOk, after != null ? after.Power.ToString() : "null",
                                                after != null ? after.SelectedOutput : "null", cDef ?? "null", mDef ?? "null",
                                                bridgeResult != null ? bridgeResult.Diagnostic : "skipped");
                                            _logger.LogWarn("Disconnect: " + lastVerifyError);
                                        }
                                    }
                                }
                            }

                            // Step 2: Single authorized controlled bridge recovery ONLY when multi-sample probe confirms
                            // a genuine broken bridge during active playback on an active, unmuted physical device.
                            if (!manualVerified && !permanentFailure && !fxExitedMidRestore &&
                                bridgeResult != null && bridgeResult.ConfirmedBrokenBridge)
                            {
                                bool alreadyAttempted;
                                lock (_stateLock)
                                {
                                    alreadyAttempted = _manualBridgeResetAttempted;
                                    if (!alreadyAttempted)
                                    {
                                        _manualBridgeResetAttempted = true;
                                    }
                                }

                                if (alreadyAttempted)
                                {
                                    lastVerifyError = "Confirmed broken FxSound bridge persists, but controlled bridge recovery was already attempted once in this cycle; refusing repeated power-cycle.";
                                    _logger.LogWarn("Disconnect: " + lastVerifyError);
                                }
                                else
                                {
                                    _stateStore.SetOwnershipState(FxOwnershipState.PendingRestore, "manual-fxsound-on-bridge-recovery");
                                    _logger.LogWarn("Disconnect: " + bridgeResult.Diagnostic +
                                        " Preserving explicit FxSound ON intent and executing single controlled bridge recovery (--power=0 -> --output='" +
                                        targetOutputName + "' -> --power=1).");

                                    bool resetOk = _fxSound.ResetBridgeAndEnable(targetOutputName);
                                    if (!_fxSound.IsRunning())
                                    {
                                        fxExitedMidRestore = true;
                                    }
                                    else
                                    {
                                        Thread.Sleep(500);
                                        if (!_fxSound.IsRunning())
                                        {
                                            fxExitedMidRestore = true;
                                        }
                                        else
                                        {
                                            FxSoundStatus afterReset = _fxSound.QueryStatus();
                                            cDef = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                            mDef = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);

                                            if (afterReset != null && afterReset.Power &&
                                                (!string.Equals(cDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) ||
                                                 !string.Equals(mDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase)))
                                            {
                                                int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                                                bool routedOk = SetAndVerifyDefaults(fxVirtual.Id, roles, "Disconnect(BridgeRecoveryRouteVirtual)", out permanentFailure, out failureDetail);
                                                if (permanentFailure)
                                                {
                                                    lastVerifyError = failureDetail;
                                                }
                                                else if (routedOk)
                                                {
                                                    Thread.Sleep(350);
                                                    if (!_fxSound.IsRunning())
                                                    {
                                                        fxExitedMidRestore = true;
                                                    }
                                                    else
                                                    {
                                                        afterReset = _fxSound.QueryStatus();
                                                        cDef = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                                        mDef = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                                                    }
                                                }
                                            }

                                            if (!fxExitedMidRestore && !permanentFailure)
                                            {
                                                bool powerOk = afterReset != null && afterReset.Power;
                                                bool outOk = afterReset != null && string.Equals(afterReset.SelectedOutput, targetOutputName, StringComparison.OrdinalIgnoreCase);
                                                bool defOk = string.Equals(cDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                                             string.Equals(mDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase);
                                                AudioBridgeHealthResult postBridge = (powerOk && defOk)
                                                    ? _audio.ProbeAudioBridgeHealth(fxVirtual.Id, targetOutputId)
                                                    : null;
                                                bool playbackProofOk = postBridge != null && postBridge.IsHealthy &&
                                                    (!(bridgeResult.ActivePlaybackObserved || postBridge.ActivePlaybackObserved) ||
                                                     (postBridge.FxRenderSessionActive && postBridge.MaxPhysicalPeak > AudioBridgeHealthEvaluator.SilenceThreshold));

                                                if (resetOk && powerOk && outOk && defOk && playbackProofOk)
                                                {
                                                    manualVerified = true;
                                                    _logger.LogInfo("Disconnect: controlled bridge recovery succeeded (" + postBridge.Diagnostic + ").");
                                                }
                                                else
                                                {
                                                    lastVerifyError = string.Format(
                                                        "Controlled bridge recovery failed verification: resetOk={0}, power={1}, output='{2}', console={3}, multimedia={4}, postBridge={5}.",
                                                        resetOk, afterReset != null ? afterReset.Power.ToString() : "null",
                                                        afterReset != null ? afterReset.SelectedOutput : "null", cDef ?? "null", mDef ?? "null",
                                                        postBridge != null ? postBridge.Diagnostic : "skipped");
                                                    _logger.LogError("Disconnect: " + lastVerifyError);
                                                }
                                            }
                                        }
                                    }
                                }
                            }

                            if (!fxExitedMidRestore)
                            {
                                if (manualVerified)
                                {
                                    _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "user-manual-fxsound-on");
                                    _logger.ClearErrorDedup();
                                    _logger.LogInfo("Disconnect: FxSound verified ON (output='" + targetOutputName +
                                        "'), Console/Multimedia verified on FxSound virtual endpoint, bridge verified healthy; ownership relinquished.");
                                    PublishStatus(
                                        GuardStatusKind.Disconnected,
                                        "Monitoring — Speakers active (FxSound ON)",
                                        "Preserved manual FxSound ON and verified processing path.",
                                        btStatusText,
                                        "Connected",
                                        "Running (ON)",
                                        string.Empty);
                                    return true;
                                }

                                // Mandatory failure fallback: route Console/Multimedia off the known-dead/unverified
                                // FxSound virtual endpoint onto desktop, then verify FxSound did NOT reclaim defaults.
                                string fallbackNote = string.Empty;
                                if (!permanentFailure)
                                {
                                    string curC = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                    string curM = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                                    if (string.Equals(curC, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(curM, fxVirtual.Id, StringComparison.OrdinalIgnoreCase))
                                    {
                                        bool fbPerm;
                                        string fbErr;
                                        int[] fbRoles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                                        bool fbOk = SetAndVerifyDefaults(desktop.Id, fbRoles, "Disconnect(FallbackOffDeadFxVirtual)", out fbPerm, out fbErr);
                                        if (fbOk)
                                        {
                                            Thread.Sleep(500);
                                            string postC = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                                            string postM = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);
                                            if (string.Equals(postC, desktop.Id, StringComparison.OrdinalIgnoreCase) &&
                                                string.Equals(postM, desktop.Id, StringComparison.OrdinalIgnoreCase))
                                            {
                                                fallbackNote = " Fallback verified: Console/Multimedia held on '" + desktop.FriendlyName + "' after 500ms.";
                                                _logger.LogWarn("Disconnect:" + fallbackNote);
                                            }
                                            else
                                            {
                                                fallbackNote = " Disconnect fallback failed to hold: FxSound reclaimed Windows defaults (console=" +
                                                    (postC ?? "null") + ", multimedia=" + (postM ?? "null") + ") within 500ms.";
                                                _logger.LogError("Disconnect:" + fallbackNote);
                                            }
                                        }
                                        else
                                        {
                                            fallbackNote = " Fallback routing to '" + desktop.FriendlyName + "' failed (" +
                                                (fbPerm ? fbErr : "verification failed") + ").";
                                            _logger.LogError("Disconnect:" + fallbackNote);
                                        }
                                    }
                                }

                                string summary = permanentFailure ? "Audio switching unsupported" : "FxSound bridge recovery failed";
                                string err = permanentFailure ? failureDetail : (lastVerifyError + fallbackNote + " Retaining pending_restore.");
                                _logger.LogError("Disconnect: " + err);
                                PublishStatus(GuardStatusKind.Error, summary, err, btStatusText, "Connected", "Bridge failed (fallback active)", err);
                                return false;
                            }
                        }
                    }

                    if (!fxExitedMidRestore)
                    {
                        for (int attempt = 1; attempt <= 2; attempt++)
                        {
                            if (!_fxSound.IsRunning())
                            {
                                fxExitedMidRestore = true;
                                break;
                            }

                            bool seqOk = _fxSound.RestoreOutputAndEnable(desktop.FriendlyName);
                            if (!_fxSound.IsRunning())
                            {
                                fxExitedMidRestore = true;
                                break;
                            }

                            Thread.Sleep(450);

                            if (!_fxSound.IsRunning())
                            {
                                fxExitedMidRestore = true;
                                break;
                            }

                            FxSoundStatus after = _fxSound.QueryStatus();
                            string cDef = _audio.GetDefaultEndpointId(AudioConstants.eConsole);
                            string mDef = _audio.GetDefaultEndpointId(AudioConstants.eMultimedia);

                            bool powerOk = after != null && after.Power;
                            bool outOk = after != null && string.Equals(after.SelectedOutput, desktop.FriendlyName, StringComparison.OrdinalIgnoreCase);
                            bool defOk = string.Equals(cDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase) &&
                                         string.Equals(mDef, fxVirtual.Id, StringComparison.OrdinalIgnoreCase);

                            if (seqOk && powerOk && outOk && defOk)
                            {
                                verified = true;
                                break;
                            }

                            _logger.LogWarn(string.Format(
                                "Disconnect restore attempt {0} incomplete: seqOk={1}, power={2}, output='{3}', console={4}, multimedia={5}.",
                                attempt, seqOk, after != null ? after.Power.ToString() : "null",
                                after != null ? after.SelectedOutput : "null", cDef ?? "null", mDef ?? "null"));

                            if (attempt == 1)
                            {
                                Thread.Sleep(500);
                            }
                        }
                    }

                    if (fxExitedMidRestore)
                    {
                        int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                        bool permanentFailure;
                        string failureDetail;
                        bool ok = SetAndVerifyDefaults(desktop.Id, roles, "Disconnect(FxExitedMidRestore)", out permanentFailure, out failureDetail);
                        if (ok)
                        {
                            _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "fxsound-exited-mid-restore");
                            _logger.ClearErrorDedup();
                            _logger.LogInfo("Disconnect complete: FxSound exited mid-restore (never relaunched); Console/Multimedia set to desktop, ownership relinquished.");
                        }
                        else
                        {
                            _logger.LogError("Disconnect: FxSound exited mid-restore and failed setting Console/Multimedia to " + desktop.FriendlyName + "; retaining pending_restore for retry.");
                        }
                        string summary = ok ? "Monitoring — Speakers active" : (permanentFailure ? "Audio switching unsupported" : "Routing error");
                        string errText = ok ? string.Empty : (permanentFailure ? failureDetail : ("Failed setting Console/Multimedia to " + desktop.FriendlyName + "."));
                        PublishStatus(
                            ok ? GuardStatusKind.Disconnected : GuardStatusKind.Error,
                            summary,
                            "Restored " + desktop.FriendlyName + " (FxSound exited during restore).",
                            btStatusText,
                            "Connected",
                            "Installed (closed)",
                            errText);
                        return ok;
                    }
                    else if (verified)
                    {
                        _stateStore.SetOwnershipState(FxOwnershipState.None, "restored");
                        _logger.ClearErrorDedup();
                        _logger.LogInfo("Disconnect complete: FxSound restored (power=true, output='" + desktop.FriendlyName + "'), ownership cleared.");
                        PublishStatus(
                            GuardStatusKind.Disconnected,
                            "Monitoring — Speakers active (FxSound ON)",
                            "Restored " + desktop.FriendlyName + " via FxSound.",
                            btStatusText,
                            "Connected",
                            "Running (ON)",
                            string.Empty);
                        return true;
                    }
                    else
                    {
                        string err = "FxSound restoration could not be fully verified; retaining pending_restore.";
                        _logger.LogError("Disconnect: " + err);
                        PublishStatus(GuardStatusKind.Error, "Restore verification failed", err, btStatusText, "Connected", "Running (unverified)", err);
                        return false;
                    }
                }
                else if (!fxRunning)
                {
                    // User exited FxSound: never relaunch it. Restore Console & Multimedia to desktop and relinquish ownership once routed.
                    int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                    bool permanentFailure;
                    string failureDetail;
                    bool ok = SetAndVerifyDefaults(desktop.Id, roles, "Disconnect(FxExited)", out permanentFailure, out failureDetail);
                    if (ok)
                    {
                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "fxsound-exited");
                        _logger.ClearErrorDedup();
                        _logger.LogInfo("Disconnect complete: FxSound not running (never relaunched); Console/Multimedia set to desktop, ownership relinquished.");
                        PublishStatus(
                            GuardStatusKind.Disconnected,
                            "Monitoring — Speakers active",
                            "Restored " + desktop.FriendlyName + " (FxSound remained closed).",
                            btStatusText,
                            "Connected",
                            fxLabel,
                            string.Empty);
                        return true;
                    }
                    else
                    {
                        string summary = permanentFailure ? "Audio switching unsupported" : "Routing error";
                        string err = permanentFailure
                            ? failureDetail
                            : ("Failed setting Console/Multimedia to " + desktop.FriendlyName + "; retaining pending_restore for retry.");
                        _logger.LogError("Disconnect: " + err);
                        PublishStatus(GuardStatusKind.Error, summary, err, btStatusText, "Connected", fxLabel, err);
                        return false;
                    }
                }
                else
                {
                    // FxSound running but virtual endpoint is missing or inactive (e.g., disabled/unplugged):
                    // do not enable the disabled endpoint and do not turn FxSound ON.
                    string stateLabel = fxVirtual == null ? "missing" : AudioConstants.StateToLabel(fxVirtual.State);
                    int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                    bool permanentFailure;
                    string failureDetail;
                    bool ok = SetAndVerifyDefaults(desktop.Id, roles, "Disconnect(FxEndpointUnavailable)", out permanentFailure, out failureDetail);
                    if (ok)
                    {
                        _stateStore.SetOwnershipState(FxOwnershipState.Relinquished, "fx-virtual-endpoint-unavailable");
                        _logger.ClearErrorDedup();
                        string msg = "FxSound virtual endpoint unavailable (state=" + stateLabel + "); routed Console/Multimedia to " + desktop.FriendlyName + ", ownership relinquished.";
                        _logger.LogWarn("Disconnect: " + msg);
                        PublishStatus(
                            GuardStatusKind.Disconnected,
                            "Monitoring — Speakers active",
                            msg,
                            btStatusText,
                            "Connected",
                            "Virtual endpoint " + stateLabel,
                            string.Empty);
                        return true;
                    }
                    else
                    {
                        string summary = permanentFailure ? "Audio switching unsupported" : "Routing error";
                        string err = permanentFailure
                            ? failureDetail
                            : ("FxSound virtual endpoint unavailable (state=" + stateLabel + ") and failed setting Console/Multimedia to " + desktop.FriendlyName + "; retaining pending_restore for retry.");
                        _logger.LogError("Disconnect: " + err);
                        PublishStatus(
                            GuardStatusKind.Error,
                            summary,
                            err,
                            btStatusText,
                            "Connected",
                            "Virtual endpoint " + stateLabel,
                            err);
                        return false;
                    }
                }
            }
            else
            {
                // disabledByAgent == false (live disconnect): preserve user's FxSound state, restore Console & Multimedia to desktop.
                int[] roles = new int[] { AudioConstants.eConsole, AudioConstants.eMultimedia };
                bool permanentFailure;
                string failureDetail;
                bool ok = SetAndVerifyDefaults(desktop.Id, roles, "Disconnect(UserPref)", out permanentFailure, out failureDetail);
                if (ok)
                {
                    _logger.ClearErrorDedup();
                    _logger.LogInfo("Disconnect complete: disabledByAgent=false preserved; Console/Multimedia verified on " + desktop.FriendlyName + ".");
                    PublishStatus(
                        GuardStatusKind.Disconnected,
                        "Monitoring — Speakers active",
                        "Restored " + desktop.FriendlyName + " (FxSound state preserved).",
                        btStatusText,
                        "Connected",
                        fxLabel,
                        string.Empty);
                    return true;
                }
                else
                {
                    string summary = permanentFailure ? "Audio switching unsupported" : "Routing error";
                    string err = permanentFailure ? failureDetail : ("Failed setting Console/Multimedia to " + desktop.FriendlyName + ".");
                    PublishStatus(GuardStatusKind.Error, summary, err, btStatusText, "Connected", fxLabel, err);
                    return false;
                }
            }
        }

        private bool SetAndVerifyDefaults(string targetId, int[] roles, string label, out bool permanentFailure, out string failureDetail)
        {
            permanentFailure = false;
            failureDetail = string.Empty;

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                bool setAllOk = true;
                for (int i = 0; i < roles.Length; i++)
                {
                    int hr;
                    if (!_audio.SetDefaultEndpoint(targetId, roles[i], out hr))
                    {
                        if (CoreAudioErrorClassifier.IsPermanentPolicyConfigError(hr))
                        {
                            permanentFailure = true;
                            failureDetail = CoreAudioErrorClassifier.DescribePolicyConfigError(hr);
                            _logger.LogError(label + ": permanent Core Audio policy error; aborting retries. " + failureDetail);
                            return false;
                        }
                        setAllOk = false;
                    }
                }

                Thread.Sleep(250);

                bool verifyAllOk = true;
                for (int i = 0; i < roles.Length; i++)
                {
                    string actual = _audio.GetDefaultEndpointId(roles[i]);
                    if (!string.Equals(actual, targetId, StringComparison.OrdinalIgnoreCase))
                    {
                        verifyAllOk = false;
                        _logger.LogWarn(string.Format("{0} attempt {1}: role {2} expected {3} but got {4}.",
                            label, attempt, roles[i], targetId, actual ?? "null"));
                    }
                }

                if (setAllOk && verifyAllOk)
                {
                    return true;
                }

                if (attempt == 1)
                {
                    Thread.Sleep(400);
                }
            }

            _logger.LogError(label + ": failed to verify all requested default endpoint roles on " + targetId + ".");
            return false;
        }

        private void PublishStatus(
            GuardStatusKind kind,
            string summary,
            string detail,
            string btStatus,
            string deskStatus,
            string fxStatus,
            string lastError)
        {
            GuardStatusSnapshot snap = new GuardStatusSnapshot();
            snap.Kind = kind;
            snap.Summary = summary;
            snap.Detail = detail;
            snap.BluetoothStatus = btStatus;
            snap.DesktopStatus = deskStatus;
            snap.FxSoundStatus = fxStatus;
            snap.DisabledByAgent = _stateStore.Load();
            snap.IsDryRun = _dryRun;
            snap.LastError = lastError ?? string.Empty;
            snap.Timestamp = DateTime.Now;

            lock (_stateLock)
            {
                _status = snap;
            }

            Action<GuardStatusSnapshot> handler = StatusChanged;
            if (handler != null)
            {
                try { handler(CopySnapshot(snap)); } catch { }
            }
        }

        private static GuardStatusSnapshot CopySnapshot(GuardStatusSnapshot s)
        {
            GuardStatusSnapshot c = new GuardStatusSnapshot();
            c.Kind = s.Kind;
            c.Summary = s.Summary;
            c.Detail = s.Detail;
            c.BluetoothStatus = s.BluetoothStatus;
            c.DesktopStatus = s.DesktopStatus;
            c.FxSoundStatus = s.FxSoundStatus;
            c.DisabledByAgent = s.DisabledByAgent;
            c.IsDryRun = s.IsDryRun;
            c.LastError = s.LastError;
            c.Timestamp = s.Timestamp;
            return c;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Stop();
            try { if (_debounceTimer != null) _debounceTimer.Dispose(); } catch { }
            try { _stopEvent.Dispose(); } catch { }
            try { _workEvent.Dispose(); } catch { }
        }
    }
}
