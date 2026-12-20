using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace BTAudioGuard
{
    public sealed class TrayAppContext : ApplicationContext
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly GuardEngine _engine;
        private readonly int _uiThreadId;
        private readonly Control _uiMarshalControl;
        private readonly ContextMenuStrip _contextMenu;
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _miStatus;
        private readonly ToolStripMenuItem _miAutoSwitch;
        private readonly SettingsForm _settingsForm;
        private Icon _currentIcon;
        private bool _exiting;
        private volatile bool _exitRequested;

        public bool IsExitRequested
        {
            get { return _exitRequested; }
        }

        public TrayAppContext(GuardEngine engine, bool showSettingsOnStart)
        {
            _engine = engine;
            _uiThreadId = Thread.CurrentThread.ManagedThreadId;

            // Dedicated hidden control created on the STA UI thread guarantees
            // reliable BeginInvoke marshaling even when SettingsForm has never been shown.
            _uiMarshalControl = new Control();
            IntPtr marshalHandle = _uiMarshalControl.Handle;
            if (marshalHandle == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to create UI marshaling handle.");
            }

            _settingsForm = new SettingsForm(engine);

            _contextMenu = new ContextMenuStrip();

            _miStatus = new ToolStripMenuItem("Status: Starting...");
            _miStatus.Enabled = false;
            _contextMenu.Items.Add(_miStatus);
            _contextMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miOpen = new ToolStripMenuItem("Open Settings");
            miOpen.Click += OnOpenSettingsClick;
            _contextMenu.Items.Add(miOpen);

            _miAutoSwitch = new ToolStripMenuItem("Automatic Switching");
            _miAutoSwitch.CheckOnClick = false;
            _miAutoSwitch.Click += OnToggleAutoSwitchClick;
            _contextMenu.Items.Add(_miAutoSwitch);

            _contextMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += OnExitClick;
            _contextMenu.Items.Add(miExit);

            _notifyIcon = new NotifyIcon();
            _notifyIcon.ContextMenuStrip = _contextMenu;
            _notifyIcon.Text = engine.IsDryRun ? "BTAudioGuard (DEV)" : "BTAudioGuard";
            _notifyIcon.DoubleClick += OnOpenSettingsClick;
            UpdateIconAndMenu(engine.GetStatusSnapshot());
            _notifyIcon.Visible = true;

            _engine.StatusChanged += OnEngineStatusChanged;

            if (showSettingsOnStart)
            {
                ShowSettings();
            }
        }

        private void InvokeOnUiThread(Action action)
        {
            if (action == null)
            {
                return;
            }
            if (Thread.CurrentThread.ManagedThreadId == _uiThreadId)
            {
                action();
                return;
            }
            if (_uiMarshalControl.IsDisposed || !_uiMarshalControl.IsHandleCreated)
            {
                return;
            }
            try
            {
                _uiMarshalControl.BeginInvoke((MethodInvoker)delegate
                {
                    if (!_exiting)
                    {
                        action();
                    }
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void RequestExit()
        {
            _exitRequested = true;
            InvokeOnUiThread(DoExit);
        }

        private void OnEngineStatusChanged(GuardStatusSnapshot snap)
        {
            if (_exiting || _exitRequested)
            {
                return;
            }
            InvokeOnUiThread(delegate
            {
                if (!_exiting)
                {
                    UpdateIconAndMenu(snap);
                }
            });
        }

        private void UpdateIconAndMenu(GuardStatusSnapshot snap)
        {
            if (_exiting || snap == null)
            {
                return;
            }

            Color dotColor;
            switch (snap.Kind)
            {
                case GuardStatusKind.Connected:
                    dotColor = Color.FromArgb(22, 163, 74);
                    break;
                case GuardStatusKind.Error:
                    dotColor = Color.FromArgb(220, 38, 38);
                    break;
                case GuardStatusKind.DryRun:
                    dotColor = Color.FromArgb(217, 119, 6);
                    break;
                case GuardStatusKind.Disabled:
                case GuardStatusKind.Unconfigured:
                    dotColor = Color.FromArgb(107, 114, 128);
                    break;
                default:
                    dotColor = Color.FromArgb(37, 99, 235);
                    break;
            }

            ReplaceTrayIcon(CreateStatusIcon(dotColor));

            string summary = snap.Summary ?? "Monitoring";
            _miStatus.Text = "Status: " + summary;
            _miAutoSwitch.Checked = _engine.GetCurrentConfig().AutoSwitchEnabled;

            string tooltip = (_engine.IsDryRun ? "BTAudioGuard (DEV) - " : "BTAudioGuard - ") + summary;
            if (tooltip.Length > 63)
            {
                tooltip = tooltip.Substring(0, 63);
            }
            _notifyIcon.Text = tooltip;
        }

        private void ReplaceTrayIcon(Icon newIcon)
        {
            Icon old = _currentIcon;
            _currentIcon = newIcon;
            _notifyIcon.Icon = newIcon;
            if (old != null)
            {
                old.Dispose();
            }
        }

        private static Icon CreateStatusIcon(Color dotColor)
        {
            using (Bitmap bmp = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Simple clean badge representing audio routing state.
                using (Brush bg = new SolidBrush(Color.FromArgb(30, 41, 59)))
                {
                    g.FillEllipse(bg, 0, 0, 15, 15);
                }
                using (Brush dot = new SolidBrush(dotColor))
                {
                    g.FillEllipse(dot, 3, 3, 9, 9);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private void ShowSettings()
        {
            _settingsForm.RefreshView();
            if (!_settingsForm.Visible)
            {
                _settingsForm.Show();
            }
            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }
            _settingsForm.Activate();
        }

        private void OnOpenSettingsClick(object sender, EventArgs e)
        {
            ShowSettings();
        }

        private void OnToggleAutoSwitchClick(object sender, EventArgs e)
        {
            bool next = !_engine.GetCurrentConfig().AutoSwitchEnabled;
            string err;
            if (!_engine.SetAutoSwitchEnabled(next, out err))
            {
                ShowSettings();
            }
            UpdateIconAndMenu(_engine.GetStatusSnapshot());
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            DoExit();
        }

        private void DoExit()
        {
            if (_exiting)
            {
                return;
            }
            _exiting = true;
            _exitRequested = true;

            _engine.StatusChanged -= OnEngineStatusChanged;
            try
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            catch
            {
            }
            try
            {
                _contextMenu.Dispose();
            }
            catch
            {
            }
            if (_currentIcon != null)
            {
                try { _currentIcon.Dispose(); } catch { }
                _currentIcon = null;
            }
            try
            {
                _settingsForm.AllowFinalClose();
                _settingsForm.Close();
                _settingsForm.Dispose();
            }
            catch
            {
            }
            try { _engine.Stop(); } catch { }
            try { _uiMarshalControl.Dispose(); } catch { }
            ExitThread();
        }
    }
}
