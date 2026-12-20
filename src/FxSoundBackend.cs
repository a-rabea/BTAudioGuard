using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace BTAudioGuard
{
    public sealed class FxSoundStatus
    {
        public bool Power { get; set; }
        public string SelectedOutput { get; set; }
    }

    public interface IFxSoundBackend
    {
        string ExecutablePath { get; }
        void SetConfiguredPath(string exePath);
        bool IsInstalled();
        bool IsRunning();
        FxSoundVersionInfo GetVersionInfo();
        FxSoundStatus QueryStatus();
        bool DisableProcessing();
        bool SelectOutput(string desktopFriendlyName);
        bool RestoreOutputAndEnable(string desktopFriendlyName);
        bool ResetBridgeAndEnable(string targetOutputFriendlyName);
    }

    public static class FxSoundTrustValidator
    {
        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_NONE = 0;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_IGNORE = 0;
        private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            [MarshalAs(UnmanagedType.LPWStr)] public string pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        private sealed class CacheEntry
        {
            public string FullPath;
            public long Length;
            public DateTime LastWriteUtc;
            public bool Valid;
            public string Reason;
        }

        private static readonly object CacheLock = new object();
        private static CacheEntry _cache;

        public static bool VerifyExecutable(string exePath, out string reason)
        {
            reason = null;
            string syntaxErr;
            if (!GuardConfig.ValidateFxSoundExePathSyntax(exePath, out syntaxErr))
            {
                reason = syntaxErr;
                return false;
            }
            if (string.IsNullOrEmpty(exePath))
            {
                reason = "Executable path is empty.";
                return false;
            }

            string fullPath;
            FileInfo fi;
            try
            {
                fullPath = Path.GetFullPath(exePath);
                fi = new FileInfo(fullPath);
                if (!fi.Exists)
                {
                    reason = "Executable file does not exist.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                reason = "Cannot inspect executable path: " + ex.Message;
                return false;
            }

            lock (CacheLock)
            {
                if (_cache != null &&
                    string.Equals(_cache.FullPath, fullPath, StringComparison.OrdinalIgnoreCase) &&
                    _cache.Length == fi.Length &&
                    _cache.LastWriteUtc == fi.LastWriteTimeUtc)
                {
                    reason = _cache.Reason;
                    return _cache.Valid;
                }
            }

            bool ok = VerifyExecutableUncached(fullPath, out reason);

            lock (CacheLock)
            {
                CacheEntry entry = new CacheEntry();
                entry.FullPath = fullPath;
                entry.Length = fi.Length;
                entry.LastWriteUtc = fi.LastWriteTimeUtc;
                entry.Valid = ok;
                entry.Reason = reason;
                _cache = entry;
            }
            return ok;
        }

        private static bool VerifyExecutableUncached(string fullPath, out string reason)
        {
            reason = null;

            // 1. Check PE VersionInfo metadata
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(fullPath);
                string company = vi.CompanyName ?? string.Empty;
                string product = vi.ProductName ?? string.Empty;
                if (company.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) < 0 &&
                    product.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    reason = "Executable version metadata does not identify FxSound.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                reason = "Failed reading executable version metadata: " + ex.Message;
                return false;
            }

            // 2. Verify Windows Authenticode signature (offline/cache-only revocation check for reliability)
            uint trustResult = VerifyAuthenticode(fullPath);
            if (trustResult != 0)
            {
                reason = string.Format("Authenticode signature verification failed (status=0x{0:X8}).", trustResult);
                return false;
            }

            // 3. Confirm signer subject identifies FxSound
            try
            {
                using (X509Certificate cert = X509Certificate.CreateFromSignedFile(fullPath))
                {
                    string subject = cert.Subject ?? string.Empty;
                    if (subject.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        reason = "Authenticode signer subject does not match FxSound ('" + subject + "').";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "Failed reading signer certificate: " + ex.Message;
                return false;
            }

            reason = "Verified FxSound Authenticode signature.";
            return true;
        }

        private static uint VerifyAuthenticode(string filePath)
        {
            IntPtr pFile = IntPtr.Zero;
            IntPtr pData = IntPtr.Zero;
            try
            {
                WINTRUST_FILE_INFO fileInfo = new WINTRUST_FILE_INFO();
                fileInfo.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
                fileInfo.pcwszFilePath = filePath;
                fileInfo.hFile = IntPtr.Zero;
                fileInfo.pgKnownSubject = IntPtr.Zero;

                pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fileInfo, pFile, false);

                WINTRUST_DATA data = new WINTRUST_DATA();
                data.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
                data.dwUIChoice = WTD_UI_NONE;
                data.fdwRevocationChecks = WTD_REVOKE_NONE;
                data.dwUnionChoice = WTD_CHOICE_FILE;
                data.pFile = pFile;
                data.dwStateAction = WTD_STATEACTION_IGNORE;
                data.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;

                pData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(data, pData, false);

                return WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, pData);
            }
            finally
            {
                if (pFile != IntPtr.Zero)
                {
                    Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO));
                    Marshal.FreeHGlobal(pFile);
                }
                if (pData != IntPtr.Zero)
                {
                    Marshal.DestroyStructure(pData, typeof(WINTRUST_DATA));
                    Marshal.FreeHGlobal(pData);
                }
            }
        }
    }

    public sealed class RealFxSoundBackend : IFxSoundBackend
    {
        private const string ProcessName = "FxSound";
        private static readonly string[] DefaultPaths = new string[]
        {
            @"C:\Program Files\FxSound LLC\FxSound\FxSound.exe",
            @"C:\Program Files (x86)\FxSound LLC\FxSound\FxSound.exe"
        };

        private readonly GuardLogger _logger;
        private readonly string _statusFilePath;
        private string _configuredPath = string.Empty;

        public RealFxSoundBackend(GuardLogger logger)
        {
            _logger = logger;
            _statusFilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"FxSound\status.json");
        }

        public void SetConfiguredPath(string exePath)
        {
            _configuredPath = exePath ?? string.Empty;
        }

        public string ExecutablePath
        {
            get { return ResolveExePath(); }
        }

        private string ResolveExePath()
        {
            if (!string.IsNullOrEmpty(_configuredPath))
            {
                string reason;
                if (FxSoundTrustValidator.VerifyExecutable(_configuredPath, out reason))
                {
                    return _configuredPath;
                }
                _logger.LogError("Rejected configured FxSound executable '" + _configuredPath + "': " + reason);
                return string.Empty;
            }

            for (int i = 0; i < DefaultPaths.Length; i++)
            {
                if (File.Exists(DefaultPaths[i]))
                {
                    string reason;
                    if (FxSoundTrustValidator.VerifyExecutable(DefaultPaths[i], out reason))
                    {
                        return DefaultPaths[i];
                    }
                    _logger.LogError("Rejected default FxSound executable '" + DefaultPaths[i] + "': " + reason);
                }
            }
            return string.Empty;
        }

        public bool IsInstalled()
        {
            return !string.IsNullOrEmpty(ResolveExePath());
        }

        public FxSoundVersionInfo GetVersionInfo()
        {
            string exePath = ResolveExePath();
            if (string.IsNullOrEmpty(exePath))
            {
                return FxSoundVersionDiagnostics.Evaluate(null, false);
            }
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(exePath);
                string raw = vi.FileVersion;
                if (string.IsNullOrWhiteSpace(raw) &&
                    (vi.FileMajorPart > 0 || vi.FileMinorPart > 0 || vi.FileBuildPart > 0 || vi.FilePrivatePart > 0))
                {
                    raw = string.Format("{0}.{1}.{2}.{3}",
                        vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart, vi.FilePrivatePart);
                }
                if (string.IsNullOrWhiteSpace(raw))
                {
                    raw = vi.ProductVersion;
                }
                return FxSoundVersionDiagnostics.Evaluate(raw, true);
            }
            catch
            {
                return FxSoundVersionDiagnostics.Evaluate(null, true);
            }
        }

        private static List<int> GetRunningFxSoundPids()
        {
            List<int> pids = new List<int>();
            try
            {
                Process[] procs = Process.GetProcessesByName(ProcessName);
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        pids.Add(procs[i].Id);
                    }
                    catch
                    {
                    }
                    finally
                    {
                        procs[i].Dispose();
                    }
                }
            }
            catch
            {
            }
            return pids;
        }

        private static bool AnyPidStillAlive(List<int> pids)
        {
            for (int i = 0; i < pids.Count; i++)
            {
                try
                {
                    using (Process p = Process.GetProcessById(pids[i]))
                    {
                        if (!p.HasExited)
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                }
            }
            return false;
        }

        public bool IsRunning()
        {
            return GetRunningFxSoundPids().Count > 0;
        }

        private bool RunCommand(string arguments, int timeoutMs)
        {
            string exePath = ResolveExePath();
            if (string.IsNullOrEmpty(exePath))
            {
                _logger.LogError("Trusted FxSound.exe not found.");
                return false;
            }

            // Re-check immediately before launch to minimize (cannot fully eliminate) the
            // user-mode TOCTOU window against a simultaneous manual FxSound exit.
            List<int> prePids = GetRunningFxSoundPids();
            if (prePids.Count == 0)
            {
                _logger.LogWarn("FxSound is not running; aborting CLI command to avoid relaunching it: " + arguments);
                return false;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        _logger.LogError("Failed to start FxSound.exe with args: " + arguments);
                        return false;
                    }
                    bool exited = p.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        if (!AnyPidStillAlive(prePids))
                        {
                            // Original FxSound exited right as we launched; terminate only our spawned helper
                            // so we do not leave an unintended fresh FxSound instance running.
                            try
                            {
                                p.Kill();
                                p.WaitForExit(1000);
                            }
                            catch
                            {
                            }
                            _logger.LogWarn("FxSound exited concurrently during CLI call (TOCTOU); terminated spawned instance (PID " + p.Id + ").");
                            return false;
                        }
                        _logger.LogError("FxSound.exe CLI timed out (" + timeoutMs + "ms): " + arguments);
                        return false;
                    }
                    if (p.ExitCode != 0)
                    {
                        _logger.LogError("FxSound.exe CLI exited with code " + p.ExitCode + ": " + arguments);
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("Error invoking FxSound.exe (" + arguments + "): " + ex.Message);
                return false;
            }
        }

        public FxSoundStatus QueryStatus()
        {
            if (!IsRunning())
            {
                return null;
            }

            return QueryStatusCore(_statusFilePath, delegate
            {
                return RunCommand("--status", 5000);
            }, 2500, _logger);
        }

        public static FxSoundStatus QueryStatusCore(string statusFilePath, Func<bool> triggerStatus, int timeoutMs, GuardLogger logger)
        {
            DateTime beforeWriteUtc = DateTime.MinValue;
            try
            {
                if (File.Exists(statusFilePath))
                {
                    beforeWriteUtc = File.GetLastWriteTimeUtc(statusFilePath);
                }
            }
            catch
            {
            }

            if (triggerStatus == null || !triggerStatus())
            {
                return null;
            }

            bool updated = false;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    if (File.Exists(statusFilePath))
                    {
                        DateTime cur = File.GetLastWriteTimeUtc(statusFilePath);
                        if (cur > beforeWriteUtc)
                        {
                            updated = true;
                            break;
                        }
                    }
                }
                catch
                {
                }
                Thread.Sleep(50);
            }

            if (!updated)
            {
                if (logger != null)
                {
                    logger.LogError("FxSound status.json was not updated within " + timeoutMs + "ms; refusing to read stale status.");
                }
                return null;
            }

            Thread.Sleep(75);

            try
            {
                string raw = File.ReadAllText(statusFilePath, Encoding.UTF8);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> dict = serializer.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null || !dict.ContainsKey("power") || !(dict["power"] is bool))
                {
                    if (logger != null)
                    {
                        logger.LogError("FxSound status.json missing boolean 'power' field.");
                    }
                    return null;
                }

                FxSoundStatus st = new FxSoundStatus();
                st.Power = (bool)dict["power"];
                if (dict.ContainsKey("selected_output") && dict["selected_output"] != null)
                {
                    st.SelectedOutput = dict["selected_output"].ToString();
                }
                else
                {
                    st.SelectedOutput = string.Empty;
                }
                return st;
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger.LogError("Failed parsing FxSound status.json: " + ex.Message);
                }
                return null;
            }
        }

        public bool DisableProcessing()
        {
            return RunCommand("--power=0 --run_minimized", 5000);
        }

        public bool SelectOutput(string desktopFriendlyName)
        {
            string outArg = BuildOutputArgument(desktopFriendlyName);
            return RunCommand(outArg, 5000);
        }

        // Validated empirically on FxSound 1.2.16.0:
        // Combined (--output="..." --power=1 --run_minimized) silently failed to switch output.
        // Sequential (--output="..." --run_minimized, then 400ms settle, then --power=1 --run_minimized) passed all checks.
        public bool RestoreOutputAndEnable(string desktopFriendlyName)
        {
            if (!SelectOutput(desktopFriendlyName))
            {
                return false;
            }
            Thread.Sleep(400);
            if (!IsRunning())
            {
                _logger.LogWarn("FxSound exited between --output and --power=1; aborting restore without relaunching.");
                return false;
            }
            if (!RunCommand("--power=1 --run_minimized", 5000))
            {
                return false;
            }
            return true;
        }

        // Single controlled recovery sequence for a confirmed half-open FxSound bridge:
        // --power=0 -> wait -> --output=<target> -> wait -> --power=1 (checks IsRunning before every step).
        public bool ResetBridgeAndEnable(string targetOutputFriendlyName)
        {
            if (!IsRunning())
            {
                return false;
            }
            if (!DisableProcessing())
            {
                return false;
            }
            Thread.Sleep(450);
            if (!IsRunning())
            {
                _logger.LogWarn("FxSound exited during controlled bridge recovery after --power=0; aborting without relaunching.");
                return false;
            }
            if (!SelectOutput(targetOutputFriendlyName))
            {
                return false;
            }
            Thread.Sleep(400);
            if (!IsRunning())
            {
                _logger.LogWarn("FxSound exited during controlled bridge recovery after --output; aborting without relaunching.");
                return false;
            }
            return RunCommand("--power=1 --run_minimized", 5000);
        }

        public static string BuildOutputArgument(string desktopFriendlyName)
        {
            string input = desktopFriendlyName ?? string.Empty;
            StringBuilder sb = new StringBuilder(input.Length + 8);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c < 0x20 || c == '"')
                {
                    continue;
                }
                sb.Append(c);
            }

            // Under Windows CommandLineToArgvW, trailing backslashes immediately before a closing quote
            // must be doubled so they are treated literally rather than escaping the quote.
            int trailingBackslashes = 0;
            for (int i = sb.Length - 1; i >= 0 && sb[i] == '\\'; i--)
            {
                trailingBackslashes++;
            }
            for (int i = 0; i < trailingBackslashes; i++)
            {
                sb.Append('\\');
            }

            return "--output=\"" + sb.ToString() + "\" --run_minimized";
        }
    }
}
