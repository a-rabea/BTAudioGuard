using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BTAudioGuard
{
    public sealed class GuardLogger
    {
        private readonly object _lockObj = new object();
        private readonly string _logFilePath;
        private int _maxLogBytes;
        private string _lastErrorMessage;
        private int _suppressedErrorCount;

        public GuardLogger(string logFilePath, int maxLogBytes)
        {
            _logFilePath = logFilePath;
            _maxLogBytes = maxLogBytes < AudioConstants.MinMaxLogBytes
                ? AudioConstants.DefaultMaxLogBytes
                : maxLogBytes;
        }

        public string LogFilePath
        {
            get { return _logFilePath; }
        }

        public void SetMaxLogBytes(int maxLogBytes)
        {
            if (maxLogBytes >= AudioConstants.MinMaxLogBytes && maxLogBytes <= AudioConstants.MaxMaxLogBytes)
            {
                lock (_lockObj)
                {
                    _maxLogBytes = maxLogBytes;
                }
            }
        }

        public void LogInfo(string message)
        {
            WriteLine("INFO", message);
        }

        public void LogWarn(string message)
        {
            WriteLine("WARN", message);
        }

        public void LogError(string message)
        {
            lock (_lockObj)
            {
                if (string.Equals(_lastErrorMessage, message, StringComparison.Ordinal))
                {
                    _suppressedErrorCount++;
                    return;
                }
                FlushSuppressedLocked();
                _lastErrorMessage = message;
                WriteRawLocked("ERROR", message);
            }
        }

        public void ClearErrorDedup()
        {
            lock (_lockObj)
            {
                FlushSuppressedLocked();
                _lastErrorMessage = null;
            }
        }

        private void FlushSuppressedLocked()
        {
            if (_suppressedErrorCount > 0)
            {
                WriteRawLocked("ERROR", "(previous error repeated " + _suppressedErrorCount + " more time(s))");
                _suppressedErrorCount = 0;
            }
        }

        private void WriteLine(string level, string message)
        {
            lock (_lockObj)
            {
                FlushSuppressedLocked();
                _lastErrorMessage = null;
                WriteRawLocked(level, message);
            }
        }

        private void WriteRawLocked(string level, string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] {2}{3}",
                    DateTime.Now, level, message, Environment.NewLine);

                byte[] lineBytes = Encoding.UTF8.GetBytes(line);
                FileInfo fi = new FileInfo(_logFilePath);
                if (fi.Exists && fi.Length + lineBytes.Length > _maxLogBytes)
                {
                    TrimLogLocked();
                }

                File.AppendAllText(_logFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash the guard process.
            }
        }

        private void TrimLogLocked()
        {
            try
            {
                int targetBytes = _maxLogBytes / 2;
                byte[] existing = File.ReadAllBytes(_logFilePath);
                int start = existing.Length - targetBytes;
                if (start < 0)
                {
                    start = 0;
                }
                while (start < existing.Length && existing[start] != (byte)'\n')
                {
                    start++;
                }
                if (start < existing.Length)
                {
                    start++;
                }
                int keepLen = existing.Length - start;
                byte[] trimmed = new byte[keepLen];
                if (keepLen > 0)
                {
                    Buffer.BlockCopy(existing, start, trimmed, 0, keepLen);
                }
                File.WriteAllBytes(_logFilePath, trimmed);
            }
            catch
            {
            }
        }
    }

    internal static class AtomicFileWriter
    {
        public static void WriteUtf8(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmpPath = filePath + ".tmp";
            try
            {
                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(content);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }

                if (File.Exists(filePath))
                {
                    File.Replace(tmpPath, filePath, null);
                }
                else
                {
                    File.Move(tmpPath, filePath);
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch
                {
                }
                throw;
            }
        }
    }

    public sealed class ConfigLoadResult
    {
        public GuardConfig Config { get; set; }
        public bool Exists { get; set; }
        public bool IsValid { get; set; }
        public string Error { get; set; }
    }

    public sealed class ConfigStore
    {
        private readonly string _configFilePath;
        private readonly GuardLogger _logger;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

        public ConfigStore(string configFilePath, GuardLogger logger)
        {
            _configFilePath = configFilePath;
            _logger = logger;
        }

        public string ConfigFilePath
        {
            get { return _configFilePath; }
        }

        public ConfigLoadResult Load()
        {
            ConfigLoadResult res = new ConfigLoadResult();
            res.Config = new GuardConfig();

            if (!File.Exists(_configFilePath))
            {
                res.Exists = false;
                res.IsValid = true;
                res.Error = null;
                return res;
            }

            res.Exists = true;
            try
            {
                string raw = File.ReadAllText(_configFilePath, Encoding.UTF8);
                Dictionary<string, object> dict = _serializer.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null)
                {
                    res.IsValid = false;
                    res.Error = "config.json is empty or not a JSON object.";
                    res.Config.AutoSwitchEnabled = false;
                    _logger.LogError(res.Error);
                    return res;
                }

                int rawSchemaVersion = ReadInt(dict, "schemaVersion", AudioConstants.MinSupportedConfigSchemaVersion);
                if (rawSchemaVersion < AudioConstants.MinSupportedConfigSchemaVersion ||
                    rawSchemaVersion > AudioConstants.ConfigSchemaVersion)
                {
                    res.IsValid = false;
                    res.Config = new GuardConfig();
                    res.Config.AutoSwitchEnabled = false;
                    res.Error = string.Format(
                        "Unsupported config.json schemaVersion {0} (supported: {1}-{2}).",
                        rawSchemaVersion, AudioConstants.MinSupportedConfigSchemaVersion, AudioConstants.ConfigSchemaVersion);
                    _logger.LogError(res.Error);
                    return res;
                }

                GuardConfig cfg = new GuardConfig();
                cfg.SchemaVersion = AudioConstants.ConfigSchemaVersion;
                cfg.BluetoothDeviceId = ReadString(dict, "bluetoothDeviceId", string.Empty);
                cfg.BluetoothDeviceName = ReadString(dict, "bluetoothDeviceName", string.Empty);
                cfg.DesktopDeviceId = ReadString(dict, "desktopDeviceId", string.Empty);
                cfg.DesktopDeviceName = ReadString(dict, "desktopDeviceName", string.Empty);
                cfg.AutoSwitchEnabled = ReadBool(dict, "autoSwitchEnabled", false);
                cfg.FxSoundEnabled = ReadBool(dict, "fxSoundEnabled", true);
                cfg.SwitchCommunicationsRole = ReadBool(dict, "switchCommunicationsRole", false);
                cfg.FxSoundExePath = ReadString(dict, "fxSoundExePath", string.Empty);
                cfg.DebounceMs = ReadInt(dict, "debounceMs", AudioConstants.DefaultDebounceMs);
                cfg.MaxLogBytes = ReadInt(dict, "maxLogBytes", AudioConstants.DefaultMaxLogBytes);

                if (rawSchemaVersion < AudioConstants.ConfigSchemaVersion)
                {
                    _logger.LogInfo(string.Format(
                        "Migrated config.json in memory from schemaVersion {0} to {1} (switchCommunicationsRole={2}).",
                        rawSchemaVersion, AudioConstants.ConfigSchemaVersion, cfg.SwitchCommunicationsRole));
                }

                string validationError;
                if (!cfg.Validate(out validationError))
                {
                    res.Config = cfg;
                    res.Config.AutoSwitchEnabled = false;
                    res.IsValid = false;
                    res.Error = validationError;
                    _logger.LogError("Invalid config.json: " + validationError);
                    return res;
                }

                res.Config = cfg;
                res.IsValid = true;
                res.Error = null;
                return res;
            }
            catch (Exception ex)
            {
                res.IsValid = false;
                res.Error = "Malformed config.json: " + ex.Message;
                res.Config = new GuardConfig();
                res.Config.AutoSwitchEnabled = false;
                _logger.LogError(res.Error);
                return res;
            }
        }

        public bool Save(GuardConfig cfg, out string error)
        {
            error = null;
            if (cfg == null)
            {
                error = "Configuration object is null.";
                return false;
            }
            if (!cfg.Validate(out error))
            {
                return false;
            }

            Dictionary<string, object> dict = new Dictionary<string, object>();
            dict["schemaVersion"] = AudioConstants.ConfigSchemaVersion;
            dict["bluetoothDeviceId"] = cfg.BluetoothDeviceId ?? string.Empty;
            dict["bluetoothDeviceName"] = cfg.BluetoothDeviceName ?? string.Empty;
            dict["desktopDeviceId"] = cfg.DesktopDeviceId ?? string.Empty;
            dict["desktopDeviceName"] = cfg.DesktopDeviceName ?? string.Empty;
            dict["autoSwitchEnabled"] = cfg.AutoSwitchEnabled;
            dict["fxSoundEnabled"] = cfg.FxSoundEnabled;
            dict["switchCommunicationsRole"] = cfg.SwitchCommunicationsRole;
            dict["fxSoundExePath"] = cfg.FxSoundExePath ?? string.Empty;
            dict["debounceMs"] = cfg.DebounceMs;
            dict["maxLogBytes"] = cfg.MaxLogBytes;

            try
            {
                string json = _serializer.Serialize(dict);
                AtomicFileWriter.WriteUtf8(_configFilePath, json);
                return true;
            }
            catch (Exception ex)
            {
                error = "Failed writing config.json: " + ex.Message;
                _logger.LogError(error);
                return false;
            }
        }

        private static string ReadString(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
            {
                return fallback;
            }
            return val.ToString();
        }

        private static bool ReadBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
            {
                return fallback;
            }
            if (val is bool)
            {
                return (bool)val;
            }
            bool parsed;
            if (bool.TryParse(val.ToString(), out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
            {
                return fallback;
            }
            if (val is int)
            {
                return (int)val;
            }
            int parsed;
            if (int.TryParse(val.ToString(), out parsed))
            {
                return parsed;
            }
            return fallback;
        }
    }

    public sealed class StateStore
    {
        private readonly string _stateFilePath;
        private readonly GuardLogger _logger;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
        private FxOwnershipState _cachedState = FxOwnershipState.None;
        private string _cachedReason = string.Empty;
        private bool _loaded;
        private bool _migratedLogWritten;

        public StateStore(string stateFilePath, GuardLogger logger)
        {
            _stateFilePath = stateFilePath;
            _logger = logger;
        }

        public GuardStateSnapshot LoadSnapshot()
        {
            GuardStateSnapshot snap = new GuardStateSnapshot();
            try
            {
                if (!File.Exists(_stateFilePath))
                {
                    _cachedState = FxOwnershipState.None;
                    _cachedReason = string.Empty;
                    _loaded = true;
                    return snap;
                }

                string raw = File.ReadAllText(_stateFilePath, Encoding.UTF8);
                Dictionary<string, object> dict = _serializer.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null)
                {
                    _logger.LogWarn("state.json is corrupt or not a JSON object; failing safe to none.");
                    _cachedState = FxOwnershipState.None;
                    _cachedReason = string.Empty;
                    _loaded = true;
                    return snap;
                }

                int rawSchemaVersion;
                if (!TryReadInt(dict, "schemaVersion", AudioConstants.MinSupportedStateSchemaVersion, out rawSchemaVersion))
                {
                    _logger.LogWarn("state.json schemaVersion is invalid; failing safe to none.");
                    _cachedState = FxOwnershipState.None;
                    _cachedReason = string.Empty;
                    _loaded = true;
                    return snap;
                }
                if (rawSchemaVersion < AudioConstants.MinSupportedStateSchemaVersion ||
                    rawSchemaVersion > AudioConstants.StateSchemaVersion)
                {
                    _logger.LogWarn(string.Format("state.json schemaVersion {0} is unsupported (supported: {1}-{2}); failing safe to none.",
                        rawSchemaVersion, AudioConstants.MinSupportedStateSchemaVersion, AudioConstants.StateSchemaVersion));
                    _cachedState = FxOwnershipState.None;
                    _cachedReason = string.Empty;
                    _loaded = true;
                    return snap;
                }

                if (dict.ContainsKey("ownershipState"))
                {
                    object stateObj = dict["ownershipState"];
                    FxOwnershipState parsedState;
                    if (stateObj == null || !GuardStateSnapshot.TryParseOwnershipState(stateObj.ToString(), out parsedState))
                    {
                        _logger.LogWarn("state.json ownershipState is invalid; failing safe to none.");
                        _cachedState = FxOwnershipState.None;
                        _cachedReason = string.Empty;
                        _loaded = true;
                        return snap;
                    }

                    if (dict.ContainsKey("disabledByAgent"))
                    {
                        object flagObj = dict["disabledByAgent"];
                        if (!(flagObj is bool) || ((bool)flagObj) != (parsedState == FxOwnershipState.PendingRestore))
                        {
                            _logger.LogWarn("state.json disabledByAgent contradicts ownershipState; failing safe to none.");
                            _cachedState = FxOwnershipState.None;
                            _cachedReason = string.Empty;
                            _loaded = true;
                            return snap;
                        }
                    }

                    string reason = string.Empty;
                    object reasonObj;
                    if (dict.TryGetValue("ownershipReason", out reasonObj) && reasonObj != null)
                    {
                        reason = reasonObj.ToString();
                    }

                    _cachedState = parsedState;
                    _cachedReason = reason;
                    _loaded = true;
                    snap.SchemaVersion = AudioConstants.StateSchemaVersion;
                    snap.OwnershipState = parsedState;
                    snap.OwnershipReason = reason;
                    return snap;
                }

                // Legacy v1 state.json migration (in memory only until next state transition).
                if (!dict.ContainsKey("disabledByAgent") || !(dict["disabledByAgent"] is bool))
                {
                    _logger.LogWarn("state.json is corrupt or missing boolean disabledByAgent; failing safe to none.");
                    _cachedState = FxOwnershipState.None;
                    _cachedReason = string.Empty;
                    _loaded = true;
                    return snap;
                }

                bool legacyFlag = (bool)dict["disabledByAgent"];
                FxOwnershipState mappedState = legacyFlag ? FxOwnershipState.PendingRestore : FxOwnershipState.None;
                string mappedReason = legacyFlag ? "migrated-v1" : string.Empty;

                _cachedState = mappedState;
                _cachedReason = mappedReason;
                _loaded = true;
                if (!_migratedLogWritten)
                {
                    _migratedLogWritten = true;
                    _logger.LogInfo(string.Format(
                        "Migrated state.json in memory from schemaVersion {0} to {1} (ownershipState={2}).",
                        rawSchemaVersion, AudioConstants.StateSchemaVersion, GuardStateSnapshot.OwnershipStateToWire(mappedState)));
                }
                snap.SchemaVersion = AudioConstants.StateSchemaVersion;
                snap.OwnershipState = mappedState;
                snap.OwnershipReason = mappedReason;
                return snap;
            }
            catch (Exception ex)
            {
                _logger.LogWarn("Failed reading state.json (" + ex.Message + "); failing safe to none.");
                _cachedState = FxOwnershipState.None;
                _cachedReason = string.Empty;
                _loaded = true;
                return snap;
            }
        }

        public bool Load()
        {
            return LoadSnapshot().DisabledByAgent;
        }

        public bool SetOwnershipState(FxOwnershipState newState, string reason)
        {
            if (!_loaded)
            {
                LoadSnapshot();
            }
            string normalizedReason = reason ?? string.Empty;
            if (_cachedState == newState &&
                string.Equals(_cachedReason, normalizedReason, StringComparison.Ordinal) &&
                File.Exists(_stateFilePath))
            {
                return true;
            }

            string oldWire = GuardStateSnapshot.OwnershipStateToWire(_cachedState);
            string newWire = GuardStateSnapshot.OwnershipStateToWire(newState);
            bool disabledFlag = newState == FxOwnershipState.PendingRestore;

            Dictionary<string, object> dict = new Dictionary<string, object>();
            dict["schemaVersion"] = AudioConstants.StateSchemaVersion;
            dict["disabledByAgent"] = disabledFlag;
            dict["ownershipState"] = newWire;
            dict["ownershipReason"] = normalizedReason;

            string json = _serializer.Serialize(dict);
            try
            {
                AtomicFileWriter.WriteUtf8(_stateFilePath, json);
                bool stateChanged = _cachedState != newState;
                _cachedState = newState;
                _cachedReason = normalizedReason;
                _loaded = true;
                if (stateChanged)
                {
                    _logger.LogInfo("Ownership transition: " + oldWire + " -> " + newWire + " (reason=" + normalizedReason + ").");
                }
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError("Atomic write to state.json failed: " + ex.Message);
                return false;
            }
        }

        public bool SetDisabledByAgent(bool value)
        {
            return SetOwnershipState(
                value ? FxOwnershipState.PendingRestore : FxOwnershipState.None,
                value ? "disabled-by-agent" : "cleared");
        }

        private static bool TryReadInt(Dictionary<string, object> dict, string key, int fallback, out int result)
        {
            result = fallback;
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
            {
                return true;
            }
            if (val is int)
            {
                result = (int)val;
                return true;
            }
            return int.TryParse(val.ToString(), out result);
        }
    }
}
