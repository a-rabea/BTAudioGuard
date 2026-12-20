using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace BTAudioGuard
{
    public sealed class SettingsForm : Form
    {
        private sealed class DeviceComboItem
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Display { get; set; }

            public override string ToString()
            {
                return Display;
            }
        }

        private readonly GuardEngine _engine;
        private readonly Panel _statusBanner;
        private readonly Label _lblStatusSummary;
        private readonly Label _lblStatusDetail;
        private readonly Label _lblDevicesStatus;
        private readonly ComboBox _cmbBluetooth;
        private readonly ComboBox _cmbDesktop;
        private readonly CheckBox _chkAutoSwitch;
        private readonly CheckBox _chkFxSound;
        private readonly CheckBox _chkSwitchComm;
        private readonly Label _lblFeedback;
        private readonly Button _btnRefresh;
        private readonly Button _btnOpenLog;
        private readonly Button _btnSave;
        private readonly Button _btnClose;

        private bool _allowClose;

        public SettingsForm(GuardEngine engine)
        {
            _engine = engine;

            Text = engine.IsDryRun ? "BTAudioGuard — Settings (DEV DRY-RUN)" : "BTAudioGuard — Settings";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.0f, FontStyle.Regular, GraphicsUnit.Point);
            ClientSize = new Size(520, 434);
            BackColor = Color.FromArgb(248, 249, 250);

            _statusBanner = new Panel();
            _statusBanner.Location = new Point(16, 14);
            _statusBanner.Size = new Size(488, 72);
            _statusBanner.BackColor = Color.FromArgb(232, 240, 254);
            _statusBanner.BorderStyle = BorderStyle.FixedSingle;

            _lblStatusSummary = new Label();
            _lblStatusSummary.Location = new Point(12, 8);
            _lblStatusSummary.Size = new Size(462, 22);
            _lblStatusSummary.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point);
            _lblStatusSummary.ForeColor = Color.FromArgb(25, 42, 86);
            _lblStatusSummary.Text = "Starting...";

            _lblStatusDetail = new Label();
            _lblStatusDetail.Location = new Point(12, 31);
            _lblStatusDetail.Size = new Size(462, 18);
            _lblStatusDetail.ForeColor = Color.FromArgb(55, 65, 81);
            _lblStatusDetail.AutoEllipsis = true;

            _lblDevicesStatus = new Label();
            _lblDevicesStatus.Location = new Point(12, 49);
            _lblDevicesStatus.Size = new Size(462, 18);
            _lblDevicesStatus.Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
            _lblDevicesStatus.ForeColor = Color.FromArgb(75, 85, 99);
            _lblDevicesStatus.AutoEllipsis = true;

            _statusBanner.Controls.Add(_lblStatusSummary);
            _statusBanner.Controls.Add(_lblStatusDetail);
            _statusBanner.Controls.Add(_lblDevicesStatus);

            Label lblBt = new Label();
            lblBt.Text = "Bluetooth playback device (A2DP stereo only):";
            lblBt.Location = new Point(16, 102);
            lblBt.Size = new Size(380, 18);

            _btnRefresh = new Button();
            _btnRefresh.Text = "Refresh";
            _btnRefresh.Location = new Point(424, 98);
            _btnRefresh.Size = new Size(80, 25);
            _btnRefresh.Click += OnRefreshClick;

            _cmbBluetooth = new ComboBox();
            _cmbBluetooth.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbBluetooth.Location = new Point(16, 125);
            _cmbBluetooth.Size = new Size(488, 24);

            Label lblDesk = new Label();
            lblDesk.Text = "Desktop speaker playback device:";
            lblDesk.Location = new Point(16, 162);
            lblDesk.Size = new Size(488, 18);

            _cmbDesktop = new ComboBox();
            _cmbDesktop.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDesktop.Location = new Point(16, 183);
            _cmbDesktop.Size = new Size(488, 24);

            _chkAutoSwitch = new CheckBox();
            _chkAutoSwitch.Text = "Enable automatic switching";
            _chkAutoSwitch.Location = new Point(18, 222);
            _chkAutoSwitch.Size = new Size(480, 22);
            _chkAutoSwitch.Font = new Font("Segoe UI", 9.0f, FontStyle.Bold, GraphicsUnit.Point);

            _chkFxSound = new CheckBox();
            _chkFxSound.Text = "Automatically manage FxSound processing";
            _chkFxSound.Location = new Point(18, 248);
            _chkFxSound.Size = new Size(480, 22);

            Label lblFxHint = new Label();
            lblFxHint.Text = "Controls BTAudioGuard's automatic FxSound management only — it does not toggle FxSound's own power setting until a switch occurs.";
            lblFxHint.Location = new Point(36, 270);
            lblFxHint.Size = new Size(466, 30);
            lblFxHint.Font = new Font("Segoe UI", 8.0f, FontStyle.Regular, GraphicsUnit.Point);
            lblFxHint.ForeColor = Color.FromArgb(90, 99, 114);

            _chkSwitchComm = new CheckBox();
            _chkSwitchComm.Text = "Also switch Communications role on Bluetooth connect";
            _chkSwitchComm.Location = new Point(18, 304);
            _chkSwitchComm.Size = new Size(480, 22);

            _lblFeedback = new Label();
            _lblFeedback.Location = new Point(16, 334);
            _lblFeedback.Size = new Size(488, 40);
            _lblFeedback.ForeColor = Color.FromArgb(180, 35, 24);
            _lblFeedback.Text = string.Empty;

            _btnOpenLog = new Button();
            _btnOpenLog.Text = "Open Log";
            _btnOpenLog.Location = new Point(16, 386);
            _btnOpenLog.Size = new Size(92, 30);
            _btnOpenLog.Click += OnOpenLogClick;

            _btnSave = new Button();
            _btnSave.Text = "Save && Apply";
            _btnSave.Location = new Point(260, 386);
            _btnSave.Size = new Size(112, 30);
            _btnSave.Click += OnSaveClick;

            _btnClose = new Button();
            _btnClose.Text = "Minimize to tray";
            _btnClose.Location = new Point(380, 386);
            _btnClose.Size = new Size(124, 30);
            _btnClose.Click += OnCloseClick;

            Controls.Add(_statusBanner);
            Controls.Add(lblBt);
            Controls.Add(_btnRefresh);
            Controls.Add(_cmbBluetooth);
            Controls.Add(lblDesk);
            Controls.Add(_cmbDesktop);
            Controls.Add(_chkAutoSwitch);
            Controls.Add(_chkFxSound);
            Controls.Add(lblFxHint);
            Controls.Add(_chkSwitchComm);
            Controls.Add(_lblFeedback);
            Controls.Add(_btnOpenLog);
            Controls.Add(_btnSave);
            Controls.Add(_btnClose);

            AcceptButton = _btnSave;
            CancelButton = _btnClose;

            LoadFromEngine();
            ApplyStatus(_engine.GetStatusSnapshot());
            _engine.StatusChanged += OnEngineStatusChanged;
        }

        public void AllowFinalClose()
        {
            _allowClose = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            _engine.StatusChanged -= OnEngineStatusChanged;
            base.OnFormClosing(e);
        }

        public void RefreshView()
        {
            LoadFromEngine();
            ApplyStatus(_engine.GetStatusSnapshot());
        }

        private void LoadFromEngine()
        {
            GuardConfig cfg = _engine.GetCurrentConfig();
            IList<AudioEndpointInfo> endpoints = _engine.RefreshDevices();

            PopulateBluetoothList(endpoints, cfg);
            PopulateDesktopList(endpoints, cfg);

            _chkAutoSwitch.Checked = cfg.AutoSwitchEnabled;
            _chkFxSound.Checked = cfg.FxSoundEnabled;
            _chkSwitchComm.Checked = cfg.SwitchCommunicationsRole;

            if (!_engine.IsConfigValid())
            {
                _lblFeedback.ForeColor = Color.FromArgb(180, 35, 24);
                _lblFeedback.Text = _engine.GetConfigError();
            }
            else if (_engine.IsDryRun)
            {
                _lblFeedback.ForeColor = Color.FromArgb(51, 65, 85);
                _lblFeedback.Text = "DEV DRY-RUN mode: saving writes to isolated dev config only. No audio routing or FxSound commands will be executed.";
            }
            else
            {
                _lblFeedback.Text = string.Empty;
            }
        }

        private static string FormatEndpointDisplay(AudioEndpointInfo ep, Dictionary<string, int> nameCounts, Dictionary<string, int> nameEnumCounts)
        {
            string stateLabel = AudioConstants.StateToLabel(ep.State);
            int count;
            if (!nameCounts.TryGetValue(ep.FriendlyName ?? string.Empty, out count) || count <= 1)
            {
                return string.Format("{0} [{1}]", ep.FriendlyName, stateLabel);
            }

            string enumName = ep.EnumeratorName ?? string.Empty;
            string suffix = enumName;
            string pairKey = (ep.FriendlyName ?? string.Empty) + "|" + enumName;
            int pairCount;
            if (string.IsNullOrEmpty(suffix) || (nameEnumCounts.TryGetValue(pairKey, out pairCount) && pairCount > 1))
            {
                string id = ep.Id ?? string.Empty;
                int lastDash = id.LastIndexOf('-');
                string shortId = (lastDash >= 0 && id.Length > lastDash + 1) ? id.Substring(lastDash + 1).TrimEnd('}') : id;
                if (shortId.Length > 6)
                {
                    shortId = shortId.Substring(shortId.Length - 6);
                }
                suffix = string.IsNullOrEmpty(suffix) ? shortId : (suffix + ":" + shortId);
            }

            return string.Format("{0} [{1} — {2}]", ep.FriendlyName, stateLabel, suffix);
        }

        private static void CountNames(IList<AudioEndpointInfo> list, out Dictionary<string, int> nameCounts, out Dictionary<string, int> nameEnumCounts)
        {
            nameCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            nameEnumCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                AudioEndpointInfo ep = list[i];
                string n = ep.FriendlyName ?? string.Empty;
                int c;
                nameCounts[n] = nameCounts.TryGetValue(n, out c) ? c + 1 : 1;

                string k = n + "|" + (ep.EnumeratorName ?? string.Empty);
                int kc;
                nameEnumCounts[k] = nameEnumCounts.TryGetValue(k, out kc) ? kc + 1 : 1;
            }
        }

        private void PopulateBluetoothList(IList<AudioEndpointInfo> endpoints, GuardConfig cfg)
        {
            _cmbBluetooth.Items.Clear();
            List<AudioEndpointInfo> candidates = new List<AudioEndpointInfo>();
            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioEndpointInfo ep = endpoints[i];
                if (ep.IsBluetoothA2dp && !ep.IsHandsFree)
                {
                    candidates.Add(ep);
                }
            }

            Dictionary<string, int> nameCounts;
            Dictionary<string, int> nameEnumCounts;
            CountNames(candidates, out nameCounts, out nameEnumCounts);

            DeviceComboItem selected = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                AudioEndpointInfo ep = candidates[i];
                DeviceComboItem item = new DeviceComboItem();
                item.Id = ep.Id;
                item.Name = ep.FriendlyName;
                item.Display = FormatEndpointDisplay(ep, nameCounts, nameEnumCounts);
                _cmbBluetooth.Items.Add(item);

                if (!string.IsNullOrEmpty(cfg.BluetoothDeviceId) &&
                    string.Equals(ep.Id, cfg.BluetoothDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                }
                else if (selected == null &&
                         !string.IsNullOrEmpty(cfg.BluetoothDeviceName) &&
                         string.Equals(ep.FriendlyName, cfg.BluetoothDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                }
            }

            if (selected == null && !string.IsNullOrEmpty(cfg.BluetoothDeviceName))
            {
                DeviceComboItem saved = new DeviceComboItem();
                saved.Id = cfg.BluetoothDeviceId ?? string.Empty;
                saved.Name = cfg.BluetoothDeviceName;
                saved.Display = cfg.BluetoothDeviceName + " [Saved / Not detected]";
                _cmbBluetooth.Items.Add(saved);
                selected = saved;
            }

            if (selected != null)
            {
                _cmbBluetooth.SelectedItem = selected;
            }
            else if (_cmbBluetooth.Items.Count > 0)
            {
                _cmbBluetooth.SelectedIndex = 0;
            }
        }

        private void PopulateDesktopList(IList<AudioEndpointInfo> endpoints, GuardConfig cfg)
        {
            _cmbDesktop.Items.Clear();
            List<AudioEndpointInfo> candidates = new List<AudioEndpointInfo>();
            for (int i = 0; i < endpoints.Count; i++)
            {
                AudioEndpointInfo ep = endpoints[i];
                if (ep.IsDesktopCandidate)
                {
                    candidates.Add(ep);
                }
            }

            Dictionary<string, int> nameCounts;
            Dictionary<string, int> nameEnumCounts;
            CountNames(candidates, out nameCounts, out nameEnumCounts);

            DeviceComboItem selected = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                AudioEndpointInfo ep = candidates[i];
                DeviceComboItem item = new DeviceComboItem();
                item.Id = ep.Id;
                item.Name = ep.FriendlyName;
                item.Display = FormatEndpointDisplay(ep, nameCounts, nameEnumCounts);
                _cmbDesktop.Items.Add(item);

                if (!string.IsNullOrEmpty(cfg.DesktopDeviceId) &&
                    string.Equals(ep.Id, cfg.DesktopDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                }
                else if (selected == null &&
                         !string.IsNullOrEmpty(cfg.DesktopDeviceName) &&
                         string.Equals(ep.FriendlyName, cfg.DesktopDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    selected = item;
                }
            }

            if (selected == null && !string.IsNullOrEmpty(cfg.DesktopDeviceName))
            {
                DeviceComboItem saved = new DeviceComboItem();
                saved.Id = cfg.DesktopDeviceId ?? string.Empty;
                saved.Name = cfg.DesktopDeviceName;
                saved.Display = cfg.DesktopDeviceName + " [Saved / Not detected]";
                _cmbDesktop.Items.Add(saved);
                selected = saved;
            }

            if (selected != null)
            {
                _cmbDesktop.SelectedItem = selected;
            }
            else if (_cmbDesktop.Items.Count > 0)
            {
                _cmbDesktop.SelectedIndex = 0;
            }
        }

        private void OnEngineStatusChanged(GuardStatusSnapshot snap)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!IsDisposed)
                    {
                        ApplyStatus(snap);
                    }
                });
            }
            catch
            {
            }
        }

        private void ApplyStatus(GuardStatusSnapshot snap)
        {
            if (snap == null)
            {
                return;
            }

            string summaryText = snap.Summary ?? "Monitoring";
            string detailText = snap.Detail ?? string.Empty;

            switch (snap.Kind)
            {
                case GuardStatusKind.Monitoring:
                case GuardStatusKind.Connected:
                case GuardStatusKind.Disconnected:
                    // Active monitoring: green
                    _statusBanner.BackColor = Color.FromArgb(220, 252, 231);
                    _lblStatusSummary.ForeColor = Color.FromArgb(22, 101, 52);
                    break;
                case GuardStatusKind.Error:
                    // Error: red
                    _statusBanner.BackColor = Color.FromArgb(254, 226, 226);
                    _lblStatusSummary.ForeColor = Color.FromArgb(153, 27, 27);
                    break;
                case GuardStatusKind.DryRun:
                    // Dry-run: neutral gray/blue
                    _statusBanner.BackColor = Color.FromArgb(238, 242, 247);
                    _lblStatusSummary.ForeColor = Color.FromArgb(51, 65, 85);
                    if (!_engine.GetCurrentConfig().AutoSwitchEnabled)
                    {
                        detailText = "Paused — no audio routing changes will happen. (DEV dry-run)";
                    }
                    break;
                case GuardStatusKind.Disabled:
                    // Warning/paused: amber
                    _statusBanner.BackColor = Color.FromArgb(254, 243, 199);
                    _lblStatusSummary.ForeColor = Color.FromArgb(146, 64, 14);
                    summaryText = "Paused — no audio routing changes will happen.";
                    detailText = "Enable automatic switching and click Save & Apply to resume.";
                    break;
                case GuardStatusKind.Unconfigured:
                default:
                    // Warning/unconfigured: amber
                    _statusBanner.BackColor = Color.FromArgb(254, 243, 199);
                    _lblStatusSummary.ForeColor = Color.FromArgb(146, 64, 14);
                    break;
            }

            _lblStatusSummary.Text = summaryText;
            _lblStatusDetail.Text = detailText;
            _lblDevicesStatus.Text = string.Format("BT: {0}  |  Desktop: {1}  |  FxSound: {2}",
                snap.BluetoothStatus ?? "?", snap.DesktopStatus ?? "?", snap.FxSoundStatus ?? "?");
        }

        private void OnRefreshClick(object sender, EventArgs e)
        {
            LoadFromEngine();
            _lblFeedback.ForeColor = Color.FromArgb(30, 64, 175);
            _lblFeedback.Text = "Device list refreshed.";
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            GuardConfig cfg = _engine.GetCurrentConfig();
            DeviceComboItem btItem = _cmbBluetooth.SelectedItem as DeviceComboItem;
            DeviceComboItem deskItem = _cmbDesktop.SelectedItem as DeviceComboItem;

            cfg.BluetoothDeviceId = btItem != null ? btItem.Id : string.Empty;
            cfg.BluetoothDeviceName = btItem != null ? btItem.Name : string.Empty;
            cfg.DesktopDeviceId = deskItem != null ? deskItem.Id : string.Empty;
            cfg.DesktopDeviceName = deskItem != null ? deskItem.Name : string.Empty;
            cfg.AutoSwitchEnabled = _chkAutoSwitch.Checked;
            cfg.FxSoundEnabled = _chkFxSound.Checked;
            cfg.SwitchCommunicationsRole = _chkSwitchComm.Checked;

            string error;
            if (!_engine.ApplyConfig(cfg, out error))
            {
                _lblFeedback.ForeColor = Color.FromArgb(180, 35, 24);
                _lblFeedback.Text = error ?? "Failed to save configuration.";
                return;
            }

            _lblFeedback.ForeColor = Color.FromArgb(22, 101, 52);
            _lblFeedback.Text = _engine.IsDryRun
                ? "Saved and applied (isolated dev dry-run config)"
                : "Saved and applied";
        }

        private void OnOpenLogClick(object sender, EventArgs e)
        {
            string logPath = _engine.LogFilePath;
            try
            {
                if (!File.Exists(logPath))
                {
                    _lblFeedback.ForeColor = Color.FromArgb(75, 85, 99);
                    _lblFeedback.Text = "Log file does not exist yet: " + logPath;
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = logPath;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                _lblFeedback.ForeColor = Color.FromArgb(180, 35, 24);
                _lblFeedback.Text = "Could not open log: " + ex.Message;
            }
        }

        private void OnCloseClick(object sender, EventArgs e)
        {
            Hide();
        }
    }
}
