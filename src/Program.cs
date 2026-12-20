using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BTAudioGuard
{
    internal static class Program
    {
        private const string ProdMutexName = @"Local\BTAudioGuard_SingleInstance_v1";
        private const string ProdStopEventName = @"Local\BTAudioGuard_StopEvent_v1";

        private const string DevMutexName = @"Local\BTAudioGuard_DevUI_SingleInstance_v1";
        private const string DevStopEventName = @"Local\BTAudioGuard_DevUI_StopEvent_v1";

        [STAThread]
        private static int Main(string[] args)
        {
            bool devUi = false;
            bool showSettings = false;
            bool explicitDataDir = false;
            string dataDir = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? string.Empty;
                    if (string.Equals(a, "--dev-ui", StringComparison.OrdinalIgnoreCase))
                    {
                        devUi = true;
                        showSettings = true;
                    }
                    else if (string.Equals(a, "--show-settings", StringComparison.OrdinalIgnoreCase))
                    {
                        showSettings = true;
                    }
                    else if (a.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
                    {
                        string val = a.Substring("--data-dir=".Length).Trim().Trim('"');
                        if (!string.IsNullOrEmpty(val))
                        {
                            dataDir = Path.GetFullPath(val);
                            explicitDataDir = true;
                        }
                    }
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrEmpty(dataDir))
            {
                if (devUi)
                {
                    dataDir = Path.GetFullPath(Path.Combine(baseDir, @"..\dev-data"));
                }
                else
                {
                    dataDir = Path.GetFullPath(baseDir);
                }
            }

            if (!Directory.Exists(dataDir))
            {
                Directory.CreateDirectory(dataDir);
            }

            string mutexName;
            string stopEventName;
            if (devUi)
            {
                mutexName = DevMutexName;
                stopEventName = DevStopEventName;
            }
            else if (explicitDataDir)
            {
                string hash8 = ComputeShortHash(dataDir.TrimEnd('\\').ToLowerInvariant());
                mutexName = @"Local\BTAudioGuard_Data_" + hash8 + "_SingleInstance_v1";
                stopEventName = @"Local\BTAudioGuard_Data_" + hash8 + "_StopEvent_v1";
            }
            else
            {
                mutexName = ProdMutexName;
                stopEventName = ProdStopEventName;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                using (EventWaitHandle stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, stopEventName))
                {
                    string logPath = Path.Combine(dataDir, "guard.log");
                    string configPath = Path.Combine(dataDir, "config.json");
                    string statePath = Path.Combine(dataDir, "state.json");

                    GuardLogger logger = new GuardLogger(logPath, AudioConstants.DefaultMaxLogBytes);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                    {
                        logger.LogError("Unhandled UI thread exception: " + e.Exception.GetType().Name + ": " + e.Exception.Message);
                    };
                    AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                    {
                        Exception ex = e.ExceptionObject as Exception;
                        logger.LogError("Unhandled AppDomain exception (terminating=" + e.IsTerminating + "): " +
                            (ex != null ? (ex.GetType().Name + ": " + ex.Message) : Convert.ToString(e.ExceptionObject)));
                    };

                    logger.LogInfo(string.Format(
                        "Process starting (mode={0}, dataDir='{1}', mutex='{2}', stopEvent='{3}').",
                        devUi ? "dry-run" : "real", dataDir, mutexName, stopEventName));

                    ConfigStore configStore = new ConfigStore(configPath, logger);
                    StateStore stateStore = new StateStore(statePath, logger);
                    RealFxSoundBackend fxSound = new RealFxSoundBackend(logger);

                    try
                    {
                        using (CoreAudioBackend audio = new CoreAudioBackend(logger))
                        using (GuardEngine engine = new GuardEngine(audio, fxSound, configStore, stateStore, logger, devUi, true))
                        {
                            engine.LoadInitialConfigAndState();

                            Application.EnableVisualStyles();
                            Application.SetCompatibleTextRenderingDefault(false);

                            TrayAppContext context = new TrayAppContext(engine, showSettings);

                            SessionEndingEventHandler sessionHandler = delegate(object sender, SessionEndingEventArgs e)
                            {
                                logger.LogInfo("Windows session ending (" + e.Reason + "); requesting clean exit.");
                                context.RequestExit();
                            };
                            SystemEvents.SessionEnding += sessionHandler;

                            ManualResetEvent localExit = new ManualResetEvent(false);
                            Thread stopWatcher = new Thread(delegate()
                            {
                                WaitHandle[] waitHandles = new WaitHandle[] { stopEvent, localExit };
                                int hit = WaitHandle.WaitAny(waitHandles);
                                if (hit == 0)
                                {
                                    context.RequestExit();
                                }
                            });
                            stopWatcher.IsBackground = true;
                            stopWatcher.Name = "BTAudioGuard.StopWatcher";
                            stopWatcher.Start();

                            try
                            {
                                engine.Start();
                                if (!context.IsExitRequested)
                                {
                                    Application.Run(context);
                                }
                            }
                            finally
                            {
                                try { SystemEvents.SessionEnding -= sessionHandler; } catch { }
                                localExit.Set();
                                stopWatcher.Join(1000);
                                localExit.Dispose();
                                engine.Stop();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogError("Fatal startup/runtime error: " + ex.GetType().Name + ": " + ex.Message);
                        return 1;
                    }
                }
            }

            return 0;
        }

        private static string ComputeShortHash(string input)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
                StringBuilder sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                {
                    sb.Append(bytes[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }
    }
}
