using System;
using System.Collections.Generic;

namespace BTAudioGuard
{
    public static class AudioConstants
    {
        public const uint DEVICE_STATE_ACTIVE = 1;
        public const uint DEVICE_STATE_DISABLED = 2;
        public const uint DEVICE_STATE_NOTPRESENT = 4;
        public const uint DEVICE_STATE_UNPLUGGED = 8;
        public const uint DEVICE_STATEMASK_ALL = 0x0000000F;

        public const int eRender = 0;
        public const int eConsole = 0;
        public const int eMultimedia = 1;
        public const int eCommunications = 2;

        public const int MinSupportedConfigSchemaVersion = 1;
        public const int ConfigSchemaVersion = 2;
        public const int MinSupportedStateSchemaVersion = 1;
        public const int StateSchemaVersion = 2;

        public const int FormFactorUnknown = -1;
        public const int FormFactorSpeakers = 1;
        public const int FormFactorHeadphones = 3;
        public const int FormFactorHeadset = 5;
        public const int FormFactorHandset = 6;
        public const int FormFactorUnknownValue = 10;
        public const int DefaultDebounceMs = 650;
        public const int MinDebounceMs = 200;
        public const int MaxDebounceMs = 5000;
        public const int DefaultMaxLogBytes = 51200;
        public const int MinMaxLogBytes = 10240;
        public const int MaxMaxLogBytes = 524288;

        public static string StateToLabel(uint state)
        {
            switch (state)
            {
                case DEVICE_STATE_ACTIVE: return "Connected";
                case DEVICE_STATE_DISABLED: return "Disabled";
                case DEVICE_STATE_NOTPRESENT: return "Not Present";
                case DEVICE_STATE_UNPLUGGED: return "Disconnected";
                default: return "Unknown(" + state + ")";
            }
        }
    }

    public sealed class AudioEndpointInfo
    {
        public string Id { get; set; }
        public string FriendlyName { get; set; }
        public string DeviceDesc { get; set; }
        public string EnumeratorName { get; set; }
        public uint State { get; set; }
        public int FormFactor { get; set; }
        public string DeviceInstanceId { get; set; }
        public bool IsBluetoothA2dp { get; set; }
        public bool IsHandsFree { get; set; }
        public bool IsFxSoundVirtual { get; set; }
        public bool IsAmbiguousBluetooth { get; set; }

        public AudioEndpointInfo()
        {
            FormFactor = AudioConstants.FormFactorUnknown;
            DeviceInstanceId = string.Empty;
        }

        public bool IsActive
        {
            get { return State == AudioConstants.DEVICE_STATE_ACTIVE; }
        }

        public bool IsDesktopCandidate
        {
            get
            {
                return !IsBluetoothA2dp &&
                       !IsHandsFree &&
                       !IsFxSoundVirtual &&
                       !IsAmbiguousBluetooth &&
                       State != AudioConstants.DEVICE_STATE_DISABLED &&
                       State != AudioConstants.DEVICE_STATE_NOTPRESENT;
            }
        }

        public AudioEndpointInfo Clone()
        {
            AudioEndpointInfo copy = new AudioEndpointInfo();
            copy.Id = this.Id;
            copy.FriendlyName = this.FriendlyName;
            copy.DeviceDesc = this.DeviceDesc;
            copy.EnumeratorName = this.EnumeratorName;
            copy.State = this.State;
            copy.FormFactor = this.FormFactor;
            copy.DeviceInstanceId = this.DeviceInstanceId ?? string.Empty;
            copy.IsBluetoothA2dp = this.IsBluetoothA2dp;
            copy.IsHandsFree = this.IsHandsFree;
            copy.IsFxSoundVirtual = this.IsFxSoundVirtual;
            copy.IsAmbiguousBluetooth = this.IsAmbiguousBluetooth;
            return copy;
        }
    }

    public static class DeviceClassifier
    {
        public const string A2dpSinkUuid = "0000110B-0000-1000-8000-00805F9B34FB";
        public const string HfpHandsFreeUuid = "0000111E-0000-1000-8000-00805F9B34FB";
        public const string HfpAudioGatewayUuid = "0000111F-0000-1000-8000-00805F9B34FB";
        public const string HspHeadsetUuid = "00001108-0000-1000-8000-00805F9B34FB";
        public const string HspAudioGatewayUuid = "00001112-0000-1000-8000-00805F9B34FB";

        public static bool IsHandsFreeEndpoint(string friendlyName, string deviceDesc, string enumeratorName)
        {
            return IsHandsFreeEndpoint(
                friendlyName,
                deviceDesc,
                enumeratorName,
                AudioConstants.FormFactorUnknown,
                string.Empty);
        }

        public static bool IsHandsFreeEndpoint(
            string friendlyName,
            string deviceDesc,
            string enumeratorName,
            int formFactor,
            string deviceInstanceId)
        {
            string fn = (friendlyName ?? string.Empty).Trim();
            string desc = (deviceDesc ?? string.Empty).Trim();
            string en = (enumeratorName ?? string.Empty).Trim();
            string pnp = (deviceInstanceId ?? string.Empty).Trim();

            if (string.Equals(en, "BTHHFENUM", StringComparison.OrdinalIgnoreCase) ||
                pnp.IndexOf("BTHHFENUM", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (pnp.IndexOf(HfpHandsFreeUuid, StringComparison.OrdinalIgnoreCase) >= 0 ||
                pnp.IndexOf(HfpAudioGatewayUuid, StringComparison.OrdinalIgnoreCase) >= 0 ||
                pnp.IndexOf(HspHeadsetUuid, StringComparison.OrdinalIgnoreCase) >= 0 ||
                pnp.IndexOf(HspAudioGatewayUuid, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (fn.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0 ||
                desc.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (fn.IndexOf("AG Audio", StringComparison.OrdinalIgnoreCase) >= 0 ||
                desc.IndexOf("AG Audio", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            bool hasA2dpUuid = pnp.IndexOf(A2dpSinkUuid, StringComparison.OrdinalIgnoreCase) >= 0;
            bool isBtTransport = en.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) ||
                                 pnp.IndexOf("BTHENUM\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 pnp.IndexOf("BTHLE\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 pnp.IndexOf("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isBtTransport && !hasA2dpUuid)
            {
                if (formFactor == AudioConstants.FormFactorHeadset ||
                    formFactor == AudioConstants.FormFactorHandset)
                {
                    return true;
                }
                if (formFactor == AudioConstants.FormFactorUnknown &&
                    string.Equals(desc, "Headset", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsFxSoundVirtualEndpoint(string friendlyName, string deviceDesc, string enumeratorName)
        {
            string fn = friendlyName ?? string.Empty;
            string desc = deviceDesc ?? string.Empty;
            if (fn.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                desc.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }

        public static bool IsBluetoothA2dpEndpoint(string friendlyName, string deviceDesc, string enumeratorName, bool isHandsFree, bool isFxSoundVirtual)
        {
            bool ambiguous;
            return EvaluateBluetoothA2dp(
                friendlyName,
                deviceDesc,
                enumeratorName,
                AudioConstants.FormFactorUnknown,
                string.Empty,
                isHandsFree,
                isFxSoundVirtual,
                out ambiguous);
        }

        private static bool EvaluateBluetoothA2dp(
            string friendlyName,
            string deviceDesc,
            string enumeratorName,
            int formFactor,
            string deviceInstanceId,
            bool isHandsFree,
            bool isFxSoundVirtual,
            out bool isAmbiguousBluetooth)
        {
            isAmbiguousBluetooth = false;
            if (isHandsFree || isFxSoundVirtual)
            {
                return false;
            }

            string en = (enumeratorName ?? string.Empty).Trim();
            string pnp = (deviceInstanceId ?? string.Empty).Trim();
            string desc = (deviceDesc ?? string.Empty).Trim();
            string fn = (friendlyName ?? string.Empty).Trim();

            bool hasA2dpUuid = pnp.IndexOf(A2dpSinkUuid, StringComparison.OrdinalIgnoreCase) >= 0;
            bool isBthEnum = string.Equals(en, "BTHENUM", StringComparison.OrdinalIgnoreCase) ||
                             pnp.IndexOf("BTHENUM\\", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isBthLe = string.Equals(en, "BTHLE", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(en, "BTHLEDEVICE", StringComparison.OrdinalIgnoreCase) ||
                           pnp.IndexOf("BTHLE\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           pnp.IndexOf("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isOtherBtEnum = !isBthEnum && !isBthLe && en.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
            bool isStereoFormFactor = formFactor == AudioConstants.FormFactorHeadphones ||
                                      formFactor == AudioConstants.FormFactorSpeakers;

            if (hasA2dpUuid)
            {
                return true;
            }
            if (isBthEnum || isBthLe)
            {
                if (isStereoFormFactor)
                {
                    return true;
                }
                if (formFactor == AudioConstants.FormFactorUnknown && !string.IsNullOrEmpty(desc))
                {
                    return true;
                }
                isAmbiguousBluetooth = true;
                return false;
            }
            if (isOtherBtEnum)
            {
                if (isStereoFormFactor)
                {
                    return true;
                }
                isAmbiguousBluetooth = true;
                return false;
            }
            if (string.IsNullOrEmpty(en) && string.IsNullOrEmpty(pnp) &&
                fn.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isAmbiguousBluetooth = true;
                return false;
            }
            return false;
        }

        public static AudioEndpointInfo Classify(string id, string friendlyName, string deviceDesc, string enumeratorName, uint state)
        {
            return Classify(
                id,
                friendlyName,
                deviceDesc,
                enumeratorName,
                state,
                AudioConstants.FormFactorUnknown,
                string.Empty);
        }

        public static AudioEndpointInfo Classify(
            string id,
            string friendlyName,
            string deviceDesc,
            string enumeratorName,
            uint state,
            int formFactor,
            string deviceInstanceId)
        {
            bool fx = IsFxSoundVirtualEndpoint(friendlyName, deviceDesc, enumeratorName);
            bool hfp = !fx && IsHandsFreeEndpoint(friendlyName, deviceDesc, enumeratorName, formFactor, deviceInstanceId);
            bool ambiguousBt;
            bool a2dp = EvaluateBluetoothA2dp(
                friendlyName,
                deviceDesc,
                enumeratorName,
                formFactor,
                deviceInstanceId,
                hfp,
                fx,
                out ambiguousBt);

            AudioEndpointInfo info = new AudioEndpointInfo();
            info.Id = id ?? string.Empty;
            info.FriendlyName = friendlyName ?? string.Empty;
            info.DeviceDesc = deviceDesc ?? string.Empty;
            info.EnumeratorName = enumeratorName ?? string.Empty;
            info.State = state;
            info.FormFactor = formFactor;
            info.DeviceInstanceId = deviceInstanceId ?? string.Empty;
            info.IsHandsFree = hfp;
            info.IsFxSoundVirtual = fx;
            info.IsBluetoothA2dp = a2dp;
            info.IsAmbiguousBluetooth = ambiguousBt;
            return info;
        }
    }

    public sealed class EndpointMatchResult
    {
        public bool Found { get; set; }
        public bool Ambiguous { get; set; }
        public AudioEndpointInfo Endpoint { get; set; }
        public string Reason { get; set; }
    }

    public static class DeviceMatcher
    {
        public static EndpointMatchResult Match(
            IList<AudioEndpointInfo> endpoints,
            string preferredId,
            string preferredFriendlyName,
            bool requireBluetoothA2dp,
            bool excludeFxSoundVirtual)
        {
            EndpointMatchResult result = new EndpointMatchResult();
            if (endpoints == null || endpoints.Count == 0)
            {
                result.Reason = "No render endpoints available.";
                return result;
            }

            List<AudioEndpointInfo> eligible = new List<AudioEndpointInfo>();
            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioEndpointInfo ep = endpoints[i];
                if (ep == null || string.IsNullOrEmpty(ep.Id))
                {
                    continue;
                }
                if (requireBluetoothA2dp && (ep.IsHandsFree || !ep.IsBluetoothA2dp))
                {
                    continue;
                }
                if (!requireBluetoothA2dp && ep.IsHandsFree)
                {
                    continue;
                }
                if (excludeFxSoundVirtual && ep.IsFxSoundVirtual)
                {
                    continue;
                }
                eligible.Add(ep);
            }

            // 1. Primary match by saved endpoint ID
            if (!string.IsNullOrEmpty(preferredId))
            {
                for (int i = 0; i < eligible.Count; i++)
                {
                    if (string.Equals(eligible[i].Id, preferredId, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Found = true;
                        result.Endpoint = eligible[i];
                        result.Reason = "Matched by endpoint ID.";
                        return result;
                    }
                }
            }

            // 2. Fallback match by exact friendly name (handles BT re-pairing GUID changes)
            if (!string.IsNullOrEmpty(preferredFriendlyName))
            {
                List<AudioEndpointInfo> activeMatches = new List<AudioEndpointInfo>();
                List<AudioEndpointInfo> unpluggedMatches = new List<AudioEndpointInfo>();
                List<AudioEndpointInfo> otherMatches = new List<AudioEndpointInfo>();

                for (int i = 0; i < eligible.Count; i++)
                {
                    if (string.Equals(eligible[i].FriendlyName, preferredFriendlyName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (eligible[i].State == AudioConstants.DEVICE_STATE_ACTIVE)
                        {
                            activeMatches.Add(eligible[i]);
                        }
                        else if (eligible[i].State == AudioConstants.DEVICE_STATE_UNPLUGGED)
                        {
                            unpluggedMatches.Add(eligible[i]);
                        }
                        else
                        {
                            otherMatches.Add(eligible[i]);
                        }
                    }
                }

                if (activeMatches.Count == 1)
                {
                    result.Found = true;
                    result.Endpoint = activeMatches[0];
                    result.Reason = "Matched uniquely by active friendly name.";
                    return result;
                }
                if (activeMatches.Count > 1)
                {
                    result.Ambiguous = true;
                    result.Reason = "Multiple active endpoints share the name '" + preferredFriendlyName + "'.";
                    return result;
                }
                if (unpluggedMatches.Count == 1)
                {
                    result.Found = true;
                    result.Endpoint = unpluggedMatches[0];
                    result.Reason = "Matched uniquely by unplugged friendly name.";
                    return result;
                }
                if (unpluggedMatches.Count > 1)
                {
                    result.Ambiguous = true;
                    result.Reason = "Multiple unplugged endpoints share the name '" + preferredFriendlyName + "'.";
                    return result;
                }
                if (otherMatches.Count == 1)
                {
                    result.Found = true;
                    result.Endpoint = otherMatches[0];
                    result.Reason = "Matched uniquely by inactive friendly name.";
                    return result;
                }
                if (otherMatches.Count > 1)
                {
                    result.Ambiguous = true;
                    result.Reason = "Multiple endpoints share the name '" + preferredFriendlyName + "'.";
                    return result;
                }
            }

            result.Reason = "Configured endpoint not found.";
            return result;
        }

        public static AudioEndpointInfo FindFxSoundVirtual(IList<AudioEndpointInfo> endpoints)
        {
            if (endpoints == null)
            {
                return null;
            }
            AudioEndpointInfo fallback = null;
            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioEndpointInfo ep = endpoints[i];
                if (ep != null && ep.IsFxSoundVirtual)
                {
                    if (ep.IsActive)
                    {
                        return ep;
                    }
                    if (fallback == null)
                    {
                        fallback = ep;
                    }
                }
            }
            return fallback;
        }
    }

    public sealed class GuardConfig
    {
        public int SchemaVersion { get; set; }
        public string BluetoothDeviceId { get; set; }
        public string BluetoothDeviceName { get; set; }
        public string DesktopDeviceId { get; set; }
        public string DesktopDeviceName { get; set; }
        public bool AutoSwitchEnabled { get; set; }
        public bool FxSoundEnabled { get; set; }
        public bool SwitchCommunicationsRole { get; set; }
        public string FxSoundExePath { get; set; }
        public int DebounceMs { get; set; }
        public int MaxLogBytes { get; set; }

        public GuardConfig()
        {
            SchemaVersion = AudioConstants.ConfigSchemaVersion;
            BluetoothDeviceId = string.Empty;
            BluetoothDeviceName = string.Empty;
            DesktopDeviceId = string.Empty;
            DesktopDeviceName = string.Empty;
            AutoSwitchEnabled = false;
            FxSoundEnabled = true;
            SwitchCommunicationsRole = false;
            FxSoundExePath = string.Empty;
            DebounceMs = AudioConstants.DefaultDebounceMs;
            MaxLogBytes = AudioConstants.DefaultMaxLogBytes;
        }

        public GuardConfig Clone()
        {
            GuardConfig copy = new GuardConfig();
            copy.SchemaVersion = this.SchemaVersion;
            copy.BluetoothDeviceId = this.BluetoothDeviceId ?? string.Empty;
            copy.BluetoothDeviceName = this.BluetoothDeviceName ?? string.Empty;
            copy.DesktopDeviceId = this.DesktopDeviceId ?? string.Empty;
            copy.DesktopDeviceName = this.DesktopDeviceName ?? string.Empty;
            copy.AutoSwitchEnabled = this.AutoSwitchEnabled;
            copy.FxSoundEnabled = this.FxSoundEnabled;
            copy.SwitchCommunicationsRole = this.SwitchCommunicationsRole;
            copy.FxSoundExePath = this.FxSoundExePath ?? string.Empty;
            copy.DebounceMs = this.DebounceMs;
            copy.MaxLogBytes = this.MaxLogBytes;
            return copy;
        }

        public static bool ValidateFxSoundExePathSyntax(string exePath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(exePath))
            {
                return true; // Empty means auto-discover trusted default installs.
            }
            if (string.IsNullOrWhiteSpace(exePath))
            {
                error = "FxSound executable path cannot be whitespace only.";
                return false;
            }
            for (int i = 0; i < exePath.Length; i++)
            {
                if (exePath[i] < 0x20)
                {
                    error = "FxSound executable path contains invalid control characters.";
                    return false;
                }
            }
            if (exePath.StartsWith(@"\\", StringComparison.Ordinal))
            {
                error = "FxSound executable path must be a local path (UNC and device paths are not allowed).";
                return false;
            }
            if (!System.IO.Path.IsPathRooted(exePath))
            {
                error = "FxSound executable path must be fully qualified.";
                return false;
            }
            string[] segments = exePath.Split(new char[] { '\\', '/' });
            for (int i = 0; i < segments.Length; i++)
            {
                if (string.Equals(segments[i], "..", StringComparison.Ordinal))
                {
                    error = "FxSound executable path must not contain traversal segments ('..').";
                    return false;
                }
            }
            string fileName;
            try
            {
                fileName = System.IO.Path.GetFileName(exePath);
            }
            catch (ArgumentException)
            {
                error = "FxSound executable path contains invalid characters.";
                return false;
            }
            if (!string.Equals(fileName, "FxSound.exe", StringComparison.OrdinalIgnoreCase))
            {
                error = "FxSound executable path must point to 'FxSound.exe'.";
                return false;
            }
            return true;
        }

        public bool Validate(out string error)
        {
            error = null;

            if (DebounceMs < AudioConstants.MinDebounceMs || DebounceMs > AudioConstants.MaxDebounceMs)
            {
                error = string.Format("DebounceMs must be between {0} and {1}.",
                    AudioConstants.MinDebounceMs, AudioConstants.MaxDebounceMs);
                return false;
            }
            if (MaxLogBytes < AudioConstants.MinMaxLogBytes || MaxLogBytes > AudioConstants.MaxMaxLogBytes)
            {
                error = string.Format("MaxLogBytes must be between {0} and {1}.",
                    AudioConstants.MinMaxLogBytes, AudioConstants.MaxMaxLogBytes);
                return false;
            }
            if (!ValidateFxSoundExePathSyntax(FxSoundExePath, out error))
            {
                return false;
            }

            if (!AutoSwitchEnabled)
            {
                // Allow saving incomplete device selections while auto-switching is disabled,
                // except obviously forbidden selections.
                if (!string.IsNullOrWhiteSpace(BluetoothDeviceName) &&
                    DeviceClassifier.IsHandsFreeEndpoint(BluetoothDeviceName, string.Empty, string.Empty))
                {
                    error = "Hands-Free/HFP endpoints cannot be selected as the Bluetooth A2DP device.";
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(DesktopDeviceName) &&
                    DeviceClassifier.IsFxSoundVirtualEndpoint(DesktopDeviceName, string.Empty, string.Empty))
                {
                    error = "FxSound virtual endpoint cannot be selected as the physical desktop speaker output.";
                    return false;
                }
                return true;
            }

            if (string.IsNullOrWhiteSpace(BluetoothDeviceName))
            {
                error = "Select a Bluetooth A2DP playback device before enabling automatic switching.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(DesktopDeviceName))
            {
                error = "Select a desktop speaker playback device before enabling automatic switching.";
                return false;
            }
            if (!string.IsNullOrEmpty(BluetoothDeviceId) &&
                !string.IsNullOrEmpty(DesktopDeviceId) &&
                string.Equals(BluetoothDeviceId, DesktopDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                error = "Bluetooth device and desktop speaker device cannot be the same endpoint.";
                return false;
            }
            if (string.Equals(BluetoothDeviceName, DesktopDeviceName, StringComparison.OrdinalIgnoreCase))
            {
                error = "Bluetooth device and desktop speaker device cannot have the same name.";
                return false;
            }
            if (DeviceClassifier.IsHandsFreeEndpoint(BluetoothDeviceName, string.Empty, string.Empty))
            {
                error = "Hands-Free/HFP endpoints cannot be selected as the Bluetooth A2DP device.";
                return false;
            }
            if (DeviceClassifier.IsFxSoundVirtualEndpoint(DesktopDeviceName, string.Empty, string.Empty))
            {
                error = "FxSound virtual endpoint cannot be selected as the physical desktop speaker output.";
                return false;
            }
            if (DeviceClassifier.IsFxSoundVirtualEndpoint(BluetoothDeviceName, string.Empty, string.Empty))
            {
                error = "FxSound virtual endpoint cannot be selected as the Bluetooth playback device.";
                return false;
            }

            return true;
        }
    }

    public enum GuardStatusKind
    {
        Unconfigured,
        Disabled,
        Monitoring,
        Connected,
        Disconnected,
        DryRun,
        Error
    }

    public sealed class GuardStatusSnapshot
    {
        public GuardStatusKind Kind { get; set; }
        public string Summary { get; set; }
        public string Detail { get; set; }
        public string BluetoothStatus { get; set; }
        public string DesktopStatus { get; set; }
        public string FxSoundStatus { get; set; }
        public bool DisabledByAgent { get; set; }
        public bool IsDryRun { get; set; }
        public string LastError { get; set; }
        public DateTime Timestamp { get; set; }

        public GuardStatusSnapshot()
        {
            Kind = GuardStatusKind.Unconfigured;
            Summary = "Not configured";
            Detail = string.Empty;
            BluetoothStatus = "Unknown";
            DesktopStatus = "Unknown";
            FxSoundStatus = "Unknown";
            LastError = string.Empty;
            Timestamp = DateTime.Now;
        }
    }

    public enum FxOwnershipState
    {
        None,
        PendingRestore,
        Relinquished
    }

    public sealed class GuardStateSnapshot
    {
        public int SchemaVersion { get; set; }
        public FxOwnershipState OwnershipState { get; set; }
        public string OwnershipReason { get; set; }

        public bool DisabledByAgent
        {
            get { return OwnershipState == FxOwnershipState.PendingRestore; }
        }

        public GuardStateSnapshot()
        {
            SchemaVersion = AudioConstants.StateSchemaVersion;
            OwnershipState = FxOwnershipState.None;
            OwnershipReason = string.Empty;
        }

        public static string OwnershipStateToWire(FxOwnershipState state)
        {
            switch (state)
            {
                case FxOwnershipState.PendingRestore: return "pending_restore";
                case FxOwnershipState.Relinquished: return "relinquished";
                case FxOwnershipState.None:
                default: return "none";
            }
        }

        public static bool TryParseOwnershipState(string wire, out FxOwnershipState state)
        {
            state = FxOwnershipState.None;
            if (string.IsNullOrEmpty(wire))
            {
                return false;
            }
            if (string.Equals(wire, "none", StringComparison.OrdinalIgnoreCase))
            {
                state = FxOwnershipState.None;
                return true;
            }
            if (string.Equals(wire, "pending_restore", StringComparison.OrdinalIgnoreCase))
            {
                state = FxOwnershipState.PendingRestore;
                return true;
            }
            if (string.Equals(wire, "relinquished", StringComparison.OrdinalIgnoreCase))
            {
                state = FxOwnershipState.Relinquished;
                return true;
            }
            return false;
        }
    }

    public enum FxSoundVersionStatus
    {
        NotInstalled,
        Unknown,
        BelowBaseline,
        VerifiedBaseline,
        NewerUntested
    }

    public sealed class FxSoundVersionInfo
    {
        public FxSoundVersionStatus Status { get; set; }
        public string RawVersion { get; set; }
        public Version ParsedVersion { get; set; }
        public string DiagnosticMessage { get; set; }

        public FxSoundVersionInfo()
        {
            Status = FxSoundVersionStatus.Unknown;
            RawVersion = string.Empty;
            DiagnosticMessage = string.Empty;
        }
    }

    public static class FxSoundVersionDiagnostics
    {
        public static readonly Version VerifiedBaselineVersion = new Version(1, 2, 16, 0);

        public static FxSoundVersionInfo Evaluate(string rawVersion, bool isInstalled)
        {
            FxSoundVersionInfo info = new FxSoundVersionInfo();
            info.RawVersion = (rawVersion ?? string.Empty).Trim();

            if (!isInstalled)
            {
                info.Status = FxSoundVersionStatus.NotInstalled;
                info.DiagnosticMessage = "FxSound is not installed or failed executable trust verification.";
                return info;
            }

            Version parsed = TryParseNormalizedVersion(info.RawVersion);
            if (parsed == null)
            {
                info.Status = FxSoundVersionStatus.Unknown;
                info.DiagnosticMessage = "FxSound version could not be determined; CLI compatibility is unverified (tested baseline: " +
                    VerifiedBaselineVersion + ").";
                return info;
            }

            info.ParsedVersion = parsed;
            int cmp = parsed.CompareTo(VerifiedBaselineVersion);
            if (cmp < 0)
            {
                info.Status = FxSoundVersionStatus.BelowBaseline;
                info.DiagnosticMessage = "FxSound version " + info.RawVersion +
                    " is below the tested CLI baseline (" + VerifiedBaselineVersion +
                    "); CLI commands (--status/--output/--power) may be unsupported or behave unexpectedly.";
            }
            else if (cmp == 0)
            {
                info.Status = FxSoundVersionStatus.VerifiedBaseline;
                info.DiagnosticMessage = "FxSound version " + info.RawVersion +
                    " matches the tested CLI baseline (" + VerifiedBaselineVersion + ").";
            }
            else
            {
                info.Status = FxSoundVersionStatus.NewerUntested;
                info.DiagnosticMessage = "FxSound version " + info.RawVersion +
                    " is newer than the tested CLI baseline (" + VerifiedBaselineVersion +
                    "); compatibility has not been verified on this version.";
            }
            return info;
        }

        private static Version TryParseNormalizedVersion(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            int end = 0;
            while (end < raw.Length && ((raw[end] >= '0' && raw[end] <= '9') || raw[end] == '.'))
            {
                end++;
            }
            string numeric = raw.Substring(0, end).TrimEnd('.');
            if (string.IsNullOrEmpty(numeric))
            {
                return null;
            }

            Version v;
            if (!Version.TryParse(numeric, out v))
            {
                return null;
            }

            int build = v.Build < 0 ? 0 : v.Build;
            int rev = v.Revision < 0 ? 0 : v.Revision;
            return new Version(v.Major, v.Minor, build, rev);
        }
    }

    public static class CoreAudioErrorClassifier
    {
        public const int E_NOINTERFACE = unchecked((int)0x80004002);
        public const int REGDB_E_CLASSNOTREG = unchecked((int)0x80040154);
        public const int E_NOTIMPL = unchecked((int)0x80004001);
        public const int CLASS_E_CLASSNOTAVAILABLE = unchecked((int)0x80040111);

        public static bool IsPermanentPolicyConfigError(int hr)
        {
            return hr == E_NOINTERFACE ||
                   hr == REGDB_E_CLASSNOTREG ||
                   hr == E_NOTIMPL ||
                   hr == CLASS_E_CLASSNOTAVAILABLE;
        }

        public static string DescribePolicyConfigError(int hr)
        {
            string hex = string.Format("0x{0:X8}", hr);
            switch (hr)
            {
                case E_NOINTERFACE:
                    return "Undocumented IPolicyConfig interface is unavailable on this Windows build (E_NOINTERFACE, " + hex + "). Automatic default-device switching is not supported here.";
                case REGDB_E_CLASSNOTREG:
                    return "PolicyConfig COM class is not registered on this Windows installation (REGDB_E_CLASSNOTREG, " + hex + "). Automatic default-device switching is not supported here.";
                case E_NOTIMPL:
                    return "IPolicyConfig.SetDefaultEndpoint is not implemented on this Windows build (E_NOTIMPL, " + hex + "). Automatic default-device switching is not supported here.";
                case CLASS_E_CLASSNOTAVAILABLE:
                    return "PolicyConfig COM class is unavailable on this Windows installation (CLASS_E_CLASSNOTAVAILABLE, " + hex + "). Automatic default-device switching is not supported here.";
                default:
                    return "Core Audio policy call failed with HRESULT " + hex + " (may be transient or device-state related).";
            }
        }
    }

    public sealed class AudioBridgeSample
    {
        public float VirtualPeak { get; set; }
        public float PhysicalPeak { get; set; }
    }

    public sealed class AudioBridgeHealthResult
    {
        public bool IsHealthy { get; set; }
        public bool ConfirmedBrokenBridge { get; set; }
        public bool ActivePlaybackObserved { get; set; }
        public bool PhysicalEndpointUsable { get; set; }
        public bool FxRenderSessionActive { get; set; }
        public float MaxVirtualPeak { get; set; }
        public float MaxPhysicalPeak { get; set; }
        public int SustainedSilentSamples { get; set; }
        public string Diagnostic { get; set; }

        public AudioBridgeHealthResult()
        {
            IsHealthy = true;
            Diagnostic = string.Empty;
        }
    }

    public static class AudioBridgeHealthEvaluator
    {
        public const float ActiveAudioThreshold = 0.001f;
        public const float SilenceThreshold = 0.0001f;
        public const int MinSustainedBrokenSamples = 3;

        public static AudioBridgeHealthResult Evaluate(
            IList<AudioBridgeSample> samples,
            bool physicalActive,
            bool physicalMuted,
            bool fxRenderSessionActive)
        {
            AudioBridgeHealthResult res = new AudioBridgeHealthResult();
            res.PhysicalEndpointUsable = physicalActive && !physicalMuted;
            res.FxRenderSessionActive = fxRenderSessionActive;

            int activeVirtualSamples = 0;
            int brokenSamples = 0;
            float maxV = 0f;
            float maxP = 0f;

            if (samples != null)
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    AudioBridgeSample s = samples[i];
                    if (s == null)
                    {
                        continue;
                    }
                    if (s.VirtualPeak > maxV) maxV = s.VirtualPeak;
                    if (s.PhysicalPeak > maxP) maxP = s.PhysicalPeak;
                    if (s.VirtualPeak > ActiveAudioThreshold)
                    {
                        activeVirtualSamples++;
                        if (s.PhysicalPeak <= SilenceThreshold)
                        {
                            brokenSamples++;
                        }
                    }
                }
            }

            res.MaxVirtualPeak = maxV;
            res.MaxPhysicalPeak = maxP;
            res.ActivePlaybackObserved = activeVirtualSamples > 0;
            res.SustainedSilentSamples = brokenSamples;
            res.ConfirmedBrokenBridge =
                res.PhysicalEndpointUsable &&
                !fxRenderSessionActive &&
                brokenSamples >= MinSustainedBrokenSamples &&
                maxP <= SilenceThreshold;
            res.IsHealthy = !res.ConfirmedBrokenBridge;

            if (res.ConfirmedBrokenBridge)
            {
                res.Diagnostic = string.Format(
                    "Confirmed broken bridge: virtualPeak={0:F4}, physicalPeak={1:F4}, silentActiveSamples={2}, fxRenderSessionActive=False, physicalUsable=True.",
                    maxV, maxP, brokenSamples);
            }
            else if (!res.PhysicalEndpointUsable)
            {
                res.Diagnostic = string.Format(
                    "Physical endpoint not usable for bridge fault check (active={0}, muted={1}, virtualPeak={2:F4}, physicalPeak={3:F4}).",
                    physicalActive, physicalMuted, maxV, maxP);
            }
            else
            {
                res.Diagnostic = string.Format(
                    "Bridge healthy (virtualPeak={0:F4}, physicalPeak={1:F4}, silentActiveSamples={2}, fxRenderSessionActive={3}).",
                    maxV, maxP, brokenSamples, fxRenderSessionActive);
            }
            return res;
        }
    }
}
