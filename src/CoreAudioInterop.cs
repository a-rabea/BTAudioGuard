using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BTAudioGuard
{
    public interface IAudioBackend : IDisposable
    {
        IList<AudioEndpointInfo> EnumerateRenderEndpoints();
        string GetDefaultEndpointId(int role);
        bool SetDefaultEndpoint(string endpointId, int role, out int hr);
        AudioBridgeHealthResult ProbeAudioBridgeHealth(string virtualEndpointId, string physicalEndpointId);
        void RegisterNotifications(Action<string> onRenderDeviceChanged);
        void UnregisterNotifications();
    }

    #region Core Audio COM & IPolicyConfig Interop

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pwszVal;
        [FieldOffset(8)] public uint uintVal;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT propvar);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, uint dwNewState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string pwstrDefaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
    }

    // Undocumented Windows Core Audio policy interface validated on Windows 11 (vtable slot 13).
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    internal class CPolicyConfigClient
    {
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int eRole);
        [PreserveSig] int SetEndpointVisibility(string pszDeviceName, int bVisible);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float pfPeak);
    }

    // Minimal vtable projection reaching GetMute at slot 15.
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEndpointMuteReader
    {
        [PreserveSig] int _s0();
        [PreserveSig] int _s1();
        [PreserveSig] int _s2();
        [PreserveSig] int _s3();
        [PreserveSig] int _s4();
        [PreserveSig] int _s5();
        [PreserveSig] int _s6();
        [PreserveSig] int _s7();
        [PreserveSig] int _s8();
        [PreserveSig] int _s9();
        [PreserveSig] int _s10();
        [PreserveSig] int _s11();
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr AudioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionCount, out IAudioSessionControl Session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName(string Value, ref Guid EventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath(string Value, ref Guid EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetProcessId(out uint pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
    }

    #endregion

    [ComVisible(true)]
    public sealed class CoreAudioBackend : IAudioBackend, IMMNotificationClient
    {
        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new PROPERTYKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        private static readonly PROPERTYKEY PKEY_Device_DeviceDesc = new PROPERTYKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 2
        };

        private static readonly PROPERTYKEY PKEY_Device_EnumeratorName = new PROPERTYKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 24
        };

        private static readonly PROPERTYKEY PKEY_AudioEndpoint_FormFactor = new PROPERTYKEY
        {
            fmtid = new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"),
            pid = 0
        };

        private static readonly PROPERTYKEY PKEY_Device_AudioEndpointInstanceId = new PROPERTYKEY
        {
            fmtid = new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC"),
            pid = 2
        };

        private readonly GuardLogger _logger;
        private readonly object _sync = new object();
        // Notification enumerator is owned exclusively by the MTA worker thread
        // that calls RegisterNotifications and UnregisterNotifications.
        private IMMDeviceEnumerator _notificationEnumerator;
        private Action<string> _onRenderDeviceChanged;
        private bool _registered;
        private bool _disposed;

        public CoreAudioBackend(GuardLogger logger)
        {
            _logger = logger;
        }

        private static IMMDeviceEnumerator CreateEnumerator()
        {
            return (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
        }

        public IList<AudioEndpointInfo> EnumerateRenderEndpoints()
        {
            List<AudioEndpointInfo> results = new List<AudioEndpointInfo>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection col = null;
            try
            {
                en = CreateEnumerator();
                int hr = en.EnumAudioEndpoints(AudioConstants.eRender, AudioConstants.DEVICE_STATEMASK_ALL, out col);
                if (hr != 0 || col == null)
                {
                    return results;
                }

                uint count;
                if (col.GetCount(out count) != 0)
                {
                    return results;
                }

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (col.Item(i, out dev) != 0 || dev == null)
                        {
                            continue;
                        }

                        string id = string.Empty;
                        uint state = 0;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id))
                        {
                            continue;
                        }
                        if (dev.GetState(out state) != 0)
                        {
                            continue;
                        }

                        string fn = string.Empty;
                        string desc = string.Empty;
                        string enumName = string.Empty;
                        int formFactor = AudioConstants.FormFactorUnknown;
                        string deviceInstanceId = string.Empty;
                        IPropertyStore ps = null;
                        try
                        {
                            if (dev.OpenPropertyStore(0, out ps) == 0 && ps != null)
                            {
                                fn = ReadPropString(ps, PKEY_Device_FriendlyName);
                                desc = ReadPropString(ps, PKEY_Device_DeviceDesc);
                                enumName = ReadPropString(ps, PKEY_Device_EnumeratorName);
                                formFactor = ReadPropUInt(ps, PKEY_AudioEndpoint_FormFactor, AudioConstants.FormFactorUnknown);
                                deviceInstanceId = ReadPropString(ps, PKEY_Device_AudioEndpointInstanceId);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            if (ps != null)
                            {
                                Marshal.ReleaseComObject(ps);
                            }
                        }

                        if (string.IsNullOrEmpty(fn))
                        {
                            continue;
                        }

                        results.Add(DeviceClassifier.Classify(id, fn, desc, enumName, state, formFactor, deviceInstanceId));
                    }
                    finally
                    {
                        if (dev != null)
                        {
                            Marshal.ReleaseComObject(dev);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("EnumerateRenderEndpoints failed: " + ex.Message);
            }
            finally
            {
                if (col != null)
                {
                    Marshal.ReleaseComObject(col);
                }
                if (en != null)
                {
                    Marshal.ReleaseComObject(en);
                }
            }
            return results;
        }

        public string GetDefaultEndpointId(int role)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = CreateEnumerator();
                int hr = en.GetDefaultAudioEndpoint(AudioConstants.eRender, role, out dev);
                if (hr != 0 || dev == null)
                {
                    return null;
                }
                string id;
                hr = dev.GetId(out id);
                return hr == 0 ? id : null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (dev != null)
                {
                    Marshal.ReleaseComObject(dev);
                }
                if (en != null)
                {
                    Marshal.ReleaseComObject(en);
                }
            }
        }

        public bool SetDefaultEndpoint(string endpointId, int role, out int hr)
        {
            hr = -1;
            IPolicyConfig pc = null;
            try
            {
                pc = (IPolicyConfig)(new CPolicyConfigClient());
                hr = pc.SetDefaultEndpoint(endpointId, role);
                if (hr != 0)
                {
                    _logger.LogError(string.Format("IPolicyConfig.SetDefaultEndpoint failed (role={0}, id={1}): {2}",
                        role, endpointId, CoreAudioErrorClassifier.DescribePolicyConfigError(hr)));
                    return false;
                }
                return true;
            }
            catch (InvalidCastException icex)
            {
                hr = (icex.HResult == CoreAudioErrorClassifier.E_NOINTERFACE || icex.HResult == 0)
                    ? CoreAudioErrorClassifier.E_NOINTERFACE
                    : icex.HResult;
                _logger.LogError("IPolicyConfig cast failed (role=" + role + "): " + CoreAudioErrorClassifier.DescribePolicyConfigError(hr));
                return false;
            }
            catch (COMException cex)
            {
                hr = cex.ErrorCode;
                _logger.LogError("IPolicyConfig COM exception (role=" + role + "): " + CoreAudioErrorClassifier.DescribePolicyConfigError(hr));
                return false;
            }
            catch (Exception ex)
            {
                hr = Marshal.GetHRForException(ex);
                _logger.LogError("IPolicyConfig unexpected exception (role=" + role + "): " + CoreAudioErrorClassifier.DescribePolicyConfigError(hr));
                return false;
            }
            finally
            {
                if (pc != null)
                {
                    Marshal.ReleaseComObject(pc);
                }
            }
        }

        public AudioBridgeHealthResult ProbeAudioBridgeHealth(string virtualEndpointId, string physicalEndpointId)
        {
            AudioBridgeHealthResult fallback = new AudioBridgeHealthResult();
            if (string.IsNullOrEmpty(virtualEndpointId) || string.IsNullOrEmpty(physicalEndpointId))
            {
                fallback.Diagnostic = "Endpoint IDs incomplete; skipping bridge probe.";
                return fallback;
            }

            IMMDeviceEnumerator en = null;
            IMMDevice virtDev = null;
            IMMDevice physDev = null;
            object virtMeterObj = null;
            object physMeterObj = null;
            try
            {
                en = CreateEnumerator();
                if (en.GetDevice(virtualEndpointId, out virtDev) != 0 || virtDev == null ||
                    en.GetDevice(physicalEndpointId, out physDev) != 0 || physDev == null)
                {
                    fallback.Diagnostic = "Could not open endpoints for bridge probe.";
                    return fallback;
                }

                uint physState = 0;
                bool physActive = (physDev.GetState(out physState) == 0 && physState == AudioConstants.DEVICE_STATE_ACTIVE);
                bool physMuted = physActive && ReadEndpointMuted(physDev);

                Guid iidMeter = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
                virtDev.Activate(ref iidMeter, 23, IntPtr.Zero, out virtMeterObj);
                if (physActive)
                {
                    physDev.Activate(ref iidMeter, 23, IntPtr.Zero, out physMeterObj);
                }

                IAudioMeterInformation vMeter = virtMeterObj as IAudioMeterInformation;
                IAudioMeterInformation pMeter = physMeterObj as IAudioMeterInformation;

                List<AudioBridgeSample> samples = new List<AudioBridgeSample>(5);
                for (int i = 0; i < 5; i++)
                {
                    float vp = 0f;
                    float pp = 0f;
                    if (vMeter != null) vMeter.GetPeakValue(out vp);
                    if (pMeter != null) pMeter.GetPeakValue(out pp);
                    AudioBridgeSample s = new AudioBridgeSample();
                    s.VirtualPeak = vp;
                    s.PhysicalPeak = pp;
                    samples.Add(s);
                    if (i < 4)
                    {
                        Thread.Sleep(80);
                    }
                }

                bool fxSessionActive = physActive && HasActiveProcessSession(en, physicalEndpointId, "FxSound");
                return AudioBridgeHealthEvaluator.Evaluate(samples, physActive, physMuted, fxSessionActive);
            }
            catch (Exception ex)
            {
                fallback.Diagnostic = "Audio bridge probe unavailable: " + ex.Message;
                _logger.LogWarn(fallback.Diagnostic);
                return fallback;
            }
            finally
            {
                if (virtMeterObj != null) Marshal.ReleaseComObject(virtMeterObj);
                if (physMeterObj != null) Marshal.ReleaseComObject(physMeterObj);
                if (virtDev != null) Marshal.ReleaseComObject(virtDev);
                if (physDev != null) Marshal.ReleaseComObject(physDev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        private static bool ReadEndpointMuted(IMMDevice dev)
        {
            object volObj = null;
            try
            {
                Guid iidVol = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
                if (dev.Activate(ref iidVol, 23, IntPtr.Zero, out volObj) != 0 || volObj == null)
                {
                    return false;
                }
                IEndpointMuteReader reader = (IEndpointMuteReader)volObj;
                bool muted;
                return reader.GetMute(out muted) == 0 && muted;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (volObj != null) Marshal.ReleaseComObject(volObj);
            }
        }

        private static bool HasActiveProcessSession(IMMDeviceEnumerator en, string endpointId, string targetProcessName)
        {
            IMMDevice dev = null;
            object mgrObj = null;
            IAudioSessionEnumerator se = null;
            try
            {
                if (en.GetDevice(endpointId, out dev) != 0 || dev == null)
                {
                    return false;
                }
                uint state;
                if (dev.GetState(out state) != 0 || state != AudioConstants.DEVICE_STATE_ACTIVE)
                {
                    return false;
                }
                Guid iidMgr = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
                if (dev.Activate(ref iidMgr, 23, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                {
                    return false;
                }
                IAudioSessionManager2 mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out se) != 0 || se == null)
                {
                    return false;
                }
                int count;
                if (se.GetCount(out count) != 0)
                {
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl sc = null;
                    try
                    {
                        if (se.GetSession(i, out sc) != 0 || sc == null)
                        {
                            continue;
                        }
                        int st;
                        if (sc.GetState(out st) != 0 || st != 1)
                        {
                            continue;
                        }
                        IAudioSessionControl2 sc2 = sc as IAudioSessionControl2;
                        if (sc2 == null)
                        {
                            continue;
                        }
                        uint pid;
                        if (sc2.GetProcessId(out pid) != 0 || pid == 0)
                        {
                            continue;
                        }
                        try
                        {
                            using (System.Diagnostics.Process proc = System.Diagnostics.Process.GetProcessById((int)pid))
                            {
                                if (string.Equals(proc.ProcessName, targetProcessName, StringComparison.OrdinalIgnoreCase))
                                {
                                    return true;
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                    finally
                    {
                        if (sc != null)
                        {
                            Marshal.ReleaseComObject(sc);
                        }
                    }
                }
                return false;
            }
            finally
            {
                if (se != null)
                {
                    Marshal.ReleaseComObject(se);
                }
                if (mgrObj != null)
                {
                    Marshal.ReleaseComObject(mgrObj);
                }
                if (dev != null)
                {
                    Marshal.ReleaseComObject(dev);
                }
            }
        }

        public void RegisterNotifications(Action<string> onRenderDeviceChanged)
        {
            lock (_sync)
            {
                _onRenderDeviceChanged = onRenderDeviceChanged;
                if (_registered)
                {
                    return;
                }
                if (Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
                {
                    _logger.LogWarn("RegisterNotifications called outside MTA apartment (" + Thread.CurrentThread.GetApartmentState() + ").");
                }
                IMMDeviceEnumerator en = CreateEnumerator();
                int hr = en.RegisterEndpointNotificationCallback(this);
                if (hr != 0)
                {
                    Marshal.ReleaseComObject(en);
                    throw new COMException("RegisterEndpointNotificationCallback failed", hr);
                }
                _notificationEnumerator = en;
                _registered = true;
            }
        }

        public void UnregisterNotifications()
        {
            lock (_sync)
            {
                _onRenderDeviceChanged = null;
                if (_notificationEnumerator != null)
                {
                    if (_registered)
                    {
                        try { _notificationEnumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                        _registered = false;
                    }
                    try { Marshal.ReleaseComObject(_notificationEnumerator); } catch { }
                    _notificationEnumerator = null;
                }
            }
        }

        #region Nonblocking IMMNotificationClient Callbacks

        private void ForwardRenderEvent(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
            {
                return;
            }
            if (!deviceId.StartsWith("{0.0.0.", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            Action<string> handler = _onRenderDeviceChanged;
            if (handler != null)
            {
                handler(deviceId);
            }
        }

        int IMMNotificationClient.OnDeviceStateChanged(string pwstrDeviceId, uint dwNewState)
        {
            ForwardRenderEvent(pwstrDeviceId);
            return 0;
        }

        int IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId)
        {
            ForwardRenderEvent(pwstrDeviceId);
            return 0;
        }

        int IMMNotificationClient.OnDeviceRemoved(string pwstrDeviceId)
        {
            ForwardRenderEvent(pwstrDeviceId);
            return 0;
        }

        int IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string pwstrDefaultDeviceId)
        {
            // No-op to avoid feedback loops with FxSound/AudioSrv default updates.
            return 0;
        }

        int IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key)
        {
            return 0;
        }

        #endregion

        private static string ReadPropString(IPropertyStore ps, PROPERTYKEY key)
        {
            PROPVARIANT pv;
            int hr = ps.GetValue(ref key, out pv);
            if (hr != 0)
            {
                return string.Empty;
            }
            try
            {
                if (pv.vt == 31 && pv.pwszVal != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(pv.pwszVal);
                }
                return string.Empty;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }

        private static int ReadPropUInt(IPropertyStore ps, PROPERTYKEY key, int fallback)
        {
            PROPVARIANT pv;
            int hr = ps.GetValue(ref key, out pv);
            if (hr != 0)
            {
                return fallback;
            }
            try
            {
                if (pv.vt == 19 || pv.vt == 23)
                {
                    return unchecked((int)pv.uintVal);
                }
                return fallback;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            UnregisterNotifications();
        }
    }
}
