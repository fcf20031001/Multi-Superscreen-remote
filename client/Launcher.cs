using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ApolloDualLauncher
{
    internal static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODEW
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const int GWL_STYLE = -16;
        public const int WS_CAPTION = 0x00C00000;
        public const int WS_THICKFRAME = 0x00040000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);
    }

    internal sealed class MonitorInfoItem
    {
        public int Index;
        public string Device;
        public bool Primary;
        public Rectangle Bounds;
        public int Hz;

        public override string ToString()
        {
            return string.Format("屏 {0}: {1}×{2} @{3}Hz{4}",
                Index + 1, Bounds.Width, Bounds.Height, Hz, Primary ? " [主屏]" : "");
        }
    }

    internal sealed class ScreenPanelConfig
    {
        public int Slot;
        public ComboBox MonCombo;
        public ComboBox ResCombo;
        public TextBox CustW;
        public TextBox CustH;
        public ComboBox FpsCombo;
        public ComboBox BitrateCombo;
        public ComboBox CodecCombo;
        public ComboBox ModeCombo;
        public CheckBox AbsMouseChk;
        public CheckBox VSyncChk;
        public CheckBox PerfChk;
    }

    internal sealed class HudOverlayForm : Form
    {
        private readonly int _slot;
        private readonly Process _proc;
        private readonly Rectangle _monBounds;
        private readonly string _specText;
        private readonly Func<string> _getIp;
        private readonly Func<string> _getPass;
        private readonly Action<int> _onDisconnect;
        private readonly Action<bool> _onPrivacyChanged;

        private bool _expanded = false;
        private bool _privacyOn = true;
        private int _pingMs = -1;
        private bool _dragging = false;
        private Point _dragDownScreen;
        private int _dragStartLeft;
        private bool _dragMoved = false;

        private readonly Label _pillLbl;
        private readonly Panel _drawerPanel;
        private readonly Button _privacyBtn;
        private readonly System.Windows.Forms.Timer _timer;
        private int _tickCount = 0;
        private bool _pingBusy = false;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public HudOverlayForm(
            int slot,
            Process proc,
            Rectangle monBounds,
            string specText,
            Func<string> getIp,
            Func<string> getPass,
            Action<int> onDisconnect,
            Action<bool> onPrivacyChanged)
        {
            _slot = slot;
            _proc = proc;
            _monBounds = monBounds;
            _specText = specText;
            _getIp = getIp;
            _getPass = getPass;
            _onDisconnect = onDisconnect;
            _onPrivacyChanged = onPrivacyChanged;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(17, 24, 39);
            ForeColor = Color.FromArgb(241, 245, 249);
            Opacity = 0.78;
            DoubleBuffered = true;
            Font = new Font("Microsoft YaHei UI", 8.5f);

            _pillLbl = new Label
            {
                Location = new Point(20, 0),
                Size = new Size(236, 24),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(226, 232, 240),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand,
                Text = string.Format("超级屏 {0} · {1} · ▾", _slot + 1, _specText)
            };
            _pillLbl.MouseDown += OnPillMouseDown;
            _pillLbl.MouseMove += OnPillMouseMove;
            _pillLbl.MouseUp += OnPillMouseUp;
            MouseDown += OnPillMouseDown;
            MouseMove += OnPillMouseMove;
            MouseUp += OnPillMouseUp;
            Controls.Add(_pillLbl);

            _drawerPanel = new Panel
            {
                Location = new Point(6, 26),
                Size = new Size(344, 34),
                BackColor = Color.FromArgb(24, 33, 52),
                Visible = false
            };
            Controls.Add(_drawerPanel);

            _privacyBtn = MakeHudBtn("🔒 隐藏物理屏", 6, 4, 114, Color.FromArgb(37, 99, 235));
            _privacyBtn.Click += async (s, e) => await TogglePrivacyFromHudAsync();
            _drawerPanel.Controls.Add(_privacyBtn);

            var statTipBtn = MakeHudBtn("📊 详显热键", 126, 4, 92, Color.FromArgb(51, 65, 85));
            statTipBtn.Click += (s, e) =>
            {
                _pillLbl.Text = "在画面内按 Ctrl+Alt+Shift+S 开关解码详情";
            };
            _drawerPanel.Controls.Add(statTipBtn);

            var discBtn = MakeHudBtn("✕ 断开本屏", 224, 4, 112, Color.FromArgb(185, 28, 28));
            discBtn.Click += (s, e) =>
            {
                if (_onDisconnect != null) _onDisconnect(_slot);
            };
            _drawerPanel.Controls.Add(discBtn);

            ApplyLayoutSize(centerOnMonitor: true);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1200;
            _timer.Tick += OnTimerTick;
            _timer.Start();
            PollStatsAsync();
        }

        private static Button MakeHudBtn(string text, int x, int y, int w, Color bg)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 8f)
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void ApplyLayoutSize(bool centerOnMonitor)
        {
            int pillW = _expanded ? 356 : 268;
            int totalH = _expanded ? 64 : 25;
            int prevCenter = Left + (Width / 2);
            Size = new Size(pillW, totalH);
            _pillLbl.Size = new Size(pillW - 24, 24);
            _drawerPanel.Visible = _expanded;

            if (centerOnMonitor)
            {
                Left = _monBounds.Left + (_monBounds.Width - pillW) / 2;
                Top = _monBounds.Top;
            }
            else
            {
                int nl = prevCenter - (pillW / 2);
                if (nl < _monBounds.Left + 8) nl = _monBounds.Left + 8;
                if (nl + pillW > _monBounds.Right - 8) nl = _monBounds.Right - pillW - 8;
                Left = nl;
                Top = _monBounds.Top;
            }
            UpdateRegion();
        }

        private void UpdateRegion()
        {
            int r = 11;
            var path = new GraphicsPath();
            int w = Width;
            int h = Height;
            path.AddLine(0, 0, w, 0);
            path.AddLine(w, 0, w, h - r);
            path.AddArc(w - r * 2, h - r * 2, r * 2, r * 2, 0, 90);
            path.AddLine(w - r, h, r, h);
            path.AddArc(0, h - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            Region = new Region(path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color dotColor = _pingMs < 0 ? Color.FromArgb(245, 158, 11) : (_pingMs < 35 ? Color.FromArgb(16, 185, 129) : Color.FromArgb(245, 158, 11));
            using (var b = new SolidBrush(dotColor))
            {
                e.Graphics.FillEllipse(b, 10, 8, 8, 8);
            }
            using (var pen = new Pen(Color.FromArgb(65, 255, 255, 255), 1))
            {
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }
        }

        private void OnPillMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragMoved = false;
            _dragDownScreen = Control.MousePosition;
            _dragStartLeft = Left;
        }

        private void OnPillMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point cur = Control.MousePosition;
            int dx = cur.X - _dragDownScreen.X;
            if (Math.Abs(dx) > 4) _dragMoved = true;
            if (_dragMoved)
            {
                int nl = _dragStartLeft + dx;
                if (nl < _monBounds.Left + 4) nl = _monBounds.Left + 4;
                if (nl + Width > _monBounds.Right - 4) nl = _monBounds.Right - Width - 4;
                Left = nl;
            }
        }

        private void OnPillMouseUp(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            if (!_dragMoved)
            {
                _expanded = !_expanded;
                Opacity = _expanded ? 0.90 : 0.78;
                ApplyLayoutSize(centerOnMonitor: false);
            }
        }

        private async void OnTimerTick(object sender, EventArgs e)
        {
            if (_proc == null || _proc.HasExited)
            {
                _timer.Stop();
                Close();
                return;
            }
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            _tickCount++;
            await PollStatsAsync();
        }

        private async Task PollStatsAsync()
        {
            if (_pingBusy) return;
            _pingBusy = true;
            try
            {
                string ip = _getIp();
                int ms = await Task.Run(() =>
                {
                    try
                    {
                        using (var p = new Ping())
                        {
                            var rep = p.Send(ip, 1000);
                            if (rep != null && rep.Status == IPStatus.Success) return (int)rep.RoundtripTime;
                        }
                    }
                    catch { }
                    return -1;
                });
                _pingMs = ms;

                if (_tickCount % 3 == 0)
                {
                    string pass = _getPass();
                    string stJson = await Task.Run(() => MainForm.HttpGetSimple(string.Format("http://{0}:48995/status?token={1}", ip, Uri.EscapeDataString(pass)), 1200));
                    if (!string.IsNullOrEmpty(stJson) && stJson.Contains("\"privacy\""))
                    {
                        _privacyOn = stJson.Contains("\"privacy\": true") || stJson.Contains("\"privacy\":true");
                        if (!IsDisposed)
                        {
                            _privacyBtn.Text = _privacyOn ? "🔓 恢复物理屏" : "🔒 隐藏物理屏";
                        }
                    }
                }

                if (!IsDisposed)
                {
                    string rttStr = _pingMs >= 0 ? string.Format("{0}ms", _pingMs) : "测速中";
                    _pillLbl.Text = string.Format("超级屏 {0} · {1} · {2} · {3}",
                        _slot + 1, _specText, rttStr, _expanded ? "▴" : "▾");
                    Invalidate();
                }
            }
            catch { }
            finally { _pingBusy = false; }
        }

        private async Task TogglePrivacyFromHudAsync()
        {
            string ip = _getIp();
            string pass = _getPass();
            string targetMode = _privacyOn ? "off" : "on";
            _privacyBtn.Enabled = false;
            try
            {
                string resp = await Task.Run(() => MainForm.HttpGetSimple(string.Format("http://{0}:48995/privacy?mode={1}&token={2}", ip, targetMode, Uri.EscapeDataString(pass)), 8000));
                if (!string.IsNullOrEmpty(resp))
                {
                    _privacyOn = targetMode == "on";
                    _privacyBtn.Text = _privacyOn ? "🔓 恢复物理屏" : "🔒 隐藏物理屏";
                    if (_onPrivacyChanged != null) _onPrivacyChanged(_privacyOn);
                }
            }
            finally
            {
                if (!IsDisposed) _privacyBtn.Enabled = true;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
            base.OnFormClosed(e);
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly List<MonitorInfoItem> _monitors = new List<MonitorInfoItem>();
        private readonly ScreenPanelConfig[] _panels = new ScreenPanelConfig[2];
        private readonly Process[] _procs = new Process[2];
        private readonly HudOverlayForm[] _huds = new HudOverlayForm[2];

        private TextBox _hostIpBox;
        private TextBox _port1Box;
        private TextBox _port2Box;
        private TextBox _userBox;
        private TextBox _passBox;
        private CheckBox _dualEnableChk;
        private CheckBox _autoPrivacyChk;
        private CheckBox _hudEnableChk;
        private Label _hostScreenLbl;
        private Label _statusLbl;
        private bool _displayEventSubscribed = false;

        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;

        public MainForm()
        {
            ServicePointManager.ServerCertificateValidationCallback = (s, c, ch, err) => true;
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)192; } catch { }

            LoadMonitors();
            BuildUi();
            LoadConfig();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _displayEventSubscribed = true;
            if (_monitors.Count <= 1)
            {
                _statusLbl.Text = "就绪：当前仅检测到 1 块控制屏；若连接了平板/拓展屏，请按 Win+P 选「扩展」后点「🔄 刷新屏数」。";
            }
            RefreshHostScreenStatusAsync();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsHandleCreated && !IsDisposed)
            {
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        RefreshLocalMonitors(true);
                    });
                }
                catch { }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_displayEventSubscribed)
            {
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                _displayEventSubscribed = false;
            }
            base.OnFormClosed(e);
        }

        private int FindMonitorIndex(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return -1;
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (string.Equals(_monitors[i].Device, deviceName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private void RefreshLocalMonitors(bool showStatus)
        {
            int prevCount = _monitors.Count;
            string[] prevDevices = new string[2];
            for (int s = 0; s < 2; s++)
            {
                if (_panels[s] != null && _panels[s].MonCombo != null)
                {
                    var cur = _panels[s].MonCombo.SelectedItem as MonitorInfoItem;
                    if (cur != null) prevDevices[s] = cur.Device;
                }
            }

            LoadMonitors();
            if (_monitors.Count == 0) return;

            for (int s = 0; s < 2; s++)
            {
                var p = _panels[s];
                if (p == null || p.MonCombo == null) continue;
                p.MonCombo.BeginUpdate();
                p.MonCombo.Items.Clear();
                foreach (var m in _monitors) p.MonCombo.Items.Add(m);
                p.MonCombo.EndUpdate();
            }

            int idx0 = FindMonitorIndex(prevDevices[0]);
            if (idx0 < 0) idx0 = 0;
            _panels[0].MonCombo.SelectedIndex = idx0;

            int idx1 = 0;
            if (_monitors.Count > 1)
            {
                if (prevCount <= 1 || string.Equals(prevDevices[0], prevDevices[1], StringComparison.OrdinalIgnoreCase))
                {
                    idx1 = idx0 == 0 ? 1 : 0;
                }
                else
                {
                    idx1 = FindMonitorIndex(prevDevices[1]);
                    if (idx1 < 0) idx1 = idx0 == 0 ? 1 : 0;
                }
            }
            _panels[1].MonCombo.SelectedIndex = idx1;

            if (showStatus && _statusLbl != null)
            {
                if (_monitors.Count >= 2)
                {
                    _statusLbl.Text = string.Format("已检测到 {0} 块本地控制屏，可分别投送到主屏与拓展屏；勾选「同时开启双超级屏」即可双屏控制。", _monitors.Count);
                }
                else
                {
                    _statusLbl.Text = "当前仅检测到 1 块本地控制屏。若已连接 iQOO Pad6 Pro 等拓展屏，请按 Win+P 确认选择「扩展」再点「🔄 刷新屏数」。";
                }
            }
        }

        private void LoadMonitors()
        {
            _monitors.Clear();
            var screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var s = screens[i];
                var dm = new Native.DEVMODEW();
                dm.dmSize = (ushort)Marshal.SizeOf(typeof(Native.DEVMODEW));
                int hz = 60;
                int w = s.Bounds.Width;
                int h = s.Bounds.Height;
                if (Native.EnumDisplaySettingsW(s.DeviceName, -1, ref dm))
                {
                    if (dm.dmDisplayFrequency > 0) hz = (int)dm.dmDisplayFrequency;
                    if (dm.dmPelsWidth > 0) w = (int)dm.dmPelsWidth;
                    if (dm.dmPelsHeight > 0) h = (int)dm.dmPelsHeight;
                }
                _monitors.Add(new MonitorInfoItem
                {
                    Index = i,
                    Device = s.DeviceName,
                    Primary = s.Primary,
                    Bounds = new Rectangle(s.Bounds.X, s.Bounds.Y, w, h),
                    Hz = hz
                });
            }
        }

        private void BuildUi()
        {
            Text = "Apollo 双超级屏控制中心 (超低延迟 2B 方案)";
            Width = 980;
            Height = 768;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(14, 19, 30);
            ForeColor = Color.FromArgb(240, 244, 248);
            Font = new Font("Microsoft YaHei UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            var title = new Label
            {
                Text = "Apollo + Moonlight 双超级屏低延迟远控启动器",
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(147, 197, 253),
                Location = new Point(22, 14),
                AutoSize = true
            };
            Controls.Add(title);

            // Connection Group
            var connGrp = new GroupBox
            {
                Text = "1. 被控端连接与一键配对",
                ForeColor = Color.FromArgb(203, 213, 225),
                Location = new Point(22, 48),
                Size = new Size(920, 102)
            };
            Controls.Add(connGrp);

            AddLabel(connGrp, "被控端 Tailscale IP:", 16, 26);
            _hostIpBox = AddTextBox(connGrp, "", 16, 48, 145);

            AddLabel(connGrp, "屏1端口:", 175, 26);
            _port1Box = AddTextBox(connGrp, "47989", 175, 48, 75);

            AddLabel(connGrp, "屏2端口:", 264, 26);
            _port2Box = AddTextBox(connGrp, "48989", 264, 48, 75);

            AddLabel(connGrp, "Apollo 账号:", 354, 26);
            _userBox = AddTextBox(connGrp, "admin", 354, 48, 85);

            AddLabel(connGrp, "Apollo 密码:", 452, 26);
            _passBox = AddTextBox(connGrp, "", 452, 48, 85);

            var pairBtn = MakeButton("一键配对双实例", 554, 42, 155, 34, Color.FromArgb(37, 99, 235));
            pairBtn.Click += async (s, e) => await PairBothAsync();
            connGrp.Controls.Add(pairBtn);

            var guiBtn = MakeButton("打开 Moonlight 原生界面", 720, 42, 184, 34, Color.FromArgb(51, 65, 85));
            guiBtn.Click += (s, e) => OpenMoonlightGui();
            connGrp.Controls.Add(guiBtn);

            // Privacy & HUD Options Strip
            _dualEnableChk = new CheckBox
            {
                Text = "同时开启双超级屏",
                Checked = true,
                Location = new Point(24, 160),
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 231, 183)
            };
            Controls.Add(_dualEnableChk);

            _autoPrivacyChk = new CheckBox
            {
                Text = "远控时自动关闭主机物理屏 (超级屏自动设为主屏，断开自动恢复)",
                Checked = true,
                Location = new Point(195, 160),
                AutoSize = true,
                ForeColor = Color.FromArgb(253, 224, 71)
            };
            _autoPrivacyChk.CheckedChanged += async (s, e) => await SyncAutoPrivacyAsync();
            Controls.Add(_autoPrivacyChk);

            _hudEnableChk = new CheckBox
            {
                Text = "顶部半透明悬浮胶囊 (UU/SuperDesk风格)",
                Checked = true,
                Location = new Point(655, 160),
                AutoSize = true,
                ForeColor = Color.FromArgb(147, 197, 253)
            };
            Controls.Add(_hudEnableChk);

            _panels[0] = BuildScreenBox(0, "超级屏 1（对应 Apollo 端口 47989）", 22, 192);
            _panels[1] = BuildScreenBox(1, "超级屏 2（对应 Apollo 端口 48989）", 490, 192);

            // Bottom Actions & Privacy Controls
            var launchBtn = MakeButton("🚀 一键开启双超级屏远控", 22, 546, 250, 46, Color.FromArgb(5, 150, 105));
            launchBtn.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            launchBtn.Click += async (s, e) => await LaunchAllAsync();
            Controls.Add(launchBtn);

            var stopBtn = MakeButton("断开并关闭双远控", 286, 546, 170, 46, Color.FromArgb(185, 28, 28));
            stopBtn.Click += async (s, e) => await StopAllAsync();
            Controls.Add(stopBtn);

            var privOnBtn = MakeButton("🔒 隐藏主机物理屏", 472, 546, 155, 46, Color.FromArgb(30, 64, 175));
            privOnBtn.Click += async (s, e) => await SetHostPrivacyAsync("on");
            Controls.Add(privOnBtn);

            var privOffBtn = MakeButton("🔓 恢复主机物理屏", 639, 546, 155, 46, Color.FromArgb(51, 65, 85));
            privOffBtn.Click += async (s, e) => await SetHostPrivacyAsync("off");
            Controls.Add(privOffBtn);

            var refreshBtn = MakeButton("🔄 刷新屏数", 806, 546, 136, 46, Color.FromArgb(30, 41, 59));
            refreshBtn.Click += async (s, e) =>
            {
                RefreshLocalMonitors(true);
                await RefreshHostScreenStatusAsync();
            };
            Controls.Add(refreshBtn);

            _hostScreenLbl = new Label
            {
                Text = "主机屏幕状态：检测中...",
                Location = new Point(22, 604),
                Size = new Size(920, 22),
                ForeColor = Color.FromArgb(110, 231, 183),
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold)
            };
            Controls.Add(_hostScreenLbl);

            var helpLbl = new Label
            {
                Text = "快捷热键：Ctrl+Alt+Shift+Q 断开当前屏 | Ctrl+Alt+Shift+M 切换桌面/FPS相对鼠标 | Ctrl+Alt+Shift+S 详细解码统计 | Ctrl+Alt+Shift+Z 释放鼠标",
                Location = new Point(22, 632),
                Size = new Size(920, 22),
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            Controls.Add(helpLbl);

            _statusLbl = new Label
            {
                Text = "就绪：点击「一键开启双超级屏远控」后，主机物理屏将自动息屏，所有新开窗口直接显示在超级屏内。",
                Location = new Point(22, 660),
                Size = new Size(920, 46),
                ForeColor = Color.FromArgb(147, 197, 253)
            };
            Controls.Add(_statusLbl);
        }

        private ScreenPanelConfig BuildScreenBox(int slot, string title, int x, int y)
        {
            var cfg = new ScreenPanelConfig { Slot = slot };
            var grp = new GroupBox
            {
                Text = title,
                ForeColor = Color.FromArgb(226, 232, 240),
                Location = new Point(x, y),
                Size = new Size(452, 340)
            };
            Controls.Add(grp);

            AddLabel(grp, "投送到控制端哪块屏幕:", 16, 28);
            cfg.MonCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(16, 50),
                Width = 418,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            foreach (var m in _monitors) cfg.MonCombo.Items.Add(m);
            if (_monitors.Count > 0)
                cfg.MonCombo.SelectedIndex = Math.Min(slot, _monitors.Count - 1);
            grp.Controls.Add(cfg.MonCombo);

            AddLabel(grp, "虚拟超级屏分辨率:", 16, 86);
            cfg.ResCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(16, 108),
                Width = 220,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            cfg.ResCombo.Items.AddRange(new object[]
            {
                "匹配所选本地屏原生",
                "3840x2160",
                "2560x1600",
                "2560x1440",
                "1920x1200",
                "1920x1080",
                "1600x900",
                "自定义"
            });
            cfg.ResCombo.SelectedIndex = 0;
            grp.Controls.Add(cfg.ResCombo);

            AddLabel(grp, "自定义宽×高:", 250, 86);
            cfg.CustW = AddTextBox(grp, "2560", 250, 108, 76);
            cfg.CustH = AddTextBox(grp, "1600", 336, 108, 76);
            cfg.CustW.Enabled = false;
            cfg.CustH.Enabled = false;
            cfg.ResCombo.SelectedIndexChanged += (s, e) =>
            {
                bool custom = cfg.ResCombo.SelectedItem.ToString() == "自定义";
                cfg.CustW.Enabled = custom;
                cfg.CustH.Enabled = custom;
            };

            AddLabel(grp, "帧率 (FPS):", 16, 146);
            cfg.FpsCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(16, 168),
                Width = 120,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            cfg.FpsCombo.Items.AddRange(new object[] { "60", "90", "120", "144", "165" });
            var selMon = cfg.MonCombo.SelectedItem as MonitorInfoItem;
            cfg.FpsCombo.SelectedItem = (selMon != null && selMon.Hz >= 144) ? "144" : ((selMon != null && selMon.Hz >= 120) ? "120" : "60");
            grp.Controls.Add(cfg.FpsCombo);

            AddLabel(grp, "码率 (Mbps):", 150, 146);
            cfg.BitrateCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(150, 168),
                Width = 125,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            cfg.BitrateCombo.Items.AddRange(new object[] { "10", "15", "20", "25", "35", "50", "80" });
            cfg.BitrateCombo.SelectedItem = "25";
            grp.Controls.Add(cfg.BitrateCombo);

            AddLabel(grp, "编码格式:", 290, 146);
            cfg.CodecCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(290, 168),
                Width = 144,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            cfg.CodecCombo.Items.AddRange(new object[] { "HEVC", "H.264", "AV1", "auto" });
            cfg.CodecCombo.SelectedItem = "HEVC";
            grp.Controls.Add(cfg.CodecCombo);

            AddLabel(grp, "显示模式:", 16, 206);
            cfg.ModeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(16, 228),
                Width = 150,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White
            };
            cfg.ModeCombo.Items.AddRange(new object[] { "borderless", "fullscreen", "windowed" });
            cfg.ModeCombo.SelectedItem = "borderless";
            grp.Controls.Add(cfg.ModeCombo);

            cfg.AbsMouseChk = new CheckBox { Text = "桌面绝对鼠标 (游戏请取消)", Checked = true, Location = new Point(182, 228), AutoSize = true };
            cfg.VSyncChk = new CheckBox { Text = "垂直同步 (关=最低延迟)", Checked = false, Location = new Point(16, 260), AutoSize = true };
            cfg.PerfChk = new CheckBox { Text = "Moonlight原生详细统计", Checked = false, Location = new Point(220, 260), AutoSize = true };
            grp.Controls.Add(cfg.AbsMouseChk);
            grp.Controls.Add(cfg.VSyncChk);
            grp.Controls.Add(cfg.PerfChk);

            var applyBtn = MakeButton(string.Format("仅启动 / 重调超级屏 {0}", slot + 1), 16, 294, 418, 34, Color.FromArgb(30, 64, 175));
            applyBtn.Click += async (s, e) =>
            {
                SaveConfig();
                int cap = await ResolveBitrateCapKbpsAsync(slot == 0, slot == 1);
                if (cap < 0) return;
                await LaunchSlotAsync(slot, cap);
            };
            grp.Controls.Add(applyBtn);

            return cfg;
        }

        private static Label AddLabel(Control parent, string txt, int x, int y)
        {
            var l = new Label { Text = txt, Location = new Point(x, y), AutoSize = true, ForeColor = Color.FromArgb(148, 163, 184) };
            parent.Controls.Add(l);
            return l;
        }

        private static TextBox AddTextBox(Control parent, string val, int x, int y, int w)
        {
            var tb = new TextBox
            {
                Text = val,
                Location = new Point(x, y),
                Width = w,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            parent.Controls.Add(tb);
            return tb;
        }

        private static Button MakeButton(string txt, int x, int y, int w, int h, Color bg)
        {
            return new Button
            {
                Text = txt,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
        }

        private string GetMoonlightExe(int slot)
        {
            return Path.Combine(BaseDir, string.Format("Moonlight_Screen{0}", slot + 1), "Moonlight.exe");
        }

        public static string HttpGetSimple(string url, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch { return ""; }
        }

        private async Task SyncAutoPrivacyAsync()
        {
            string ip = _hostIpBox.Text.Trim();
            string pass = _passBox.Text;
            string mode = _autoPrivacyChk.Checked ? "on" : "off";
            await Task.Run(() => HttpGetSimple(string.Format("http://{0}:48995/autoprivacy?mode={1}&token={2}", ip, mode, Uri.EscapeDataString(pass)), 4000));
        }

        private async Task SetHostPrivacyAsync(string mode)
        {
            string ip = _hostIpBox.Text.Trim();
            string pass = _passBox.Text;
            _statusLbl.Text = mode == "on" ? "正在通知主机关闭物理屏并设超级屏为主屏..." : "正在通知主机恢复物理显示器...";
            string resp = await Task.Run(() => HttpGetSimple(string.Format("http://{0}:48995/privacy?mode={1}&token={2}", ip, mode, Uri.EscapeDataString(pass)), 10000));
            if (string.IsNullOrEmpty(resp))
            {
                _statusLbl.Text = string.Format("无法连接主机控制接口 {0}:48995，请确认主机已重跑最新版管理员安装脚本。", ip);
            }
            else
            {
                _statusLbl.Text = mode == "on" ? "主机已进入隐私模式（物理屏关闭，所有窗口都在超级屏中显示）。" : "主机物理显示器已恢复显示。";
            }
            await RefreshHostScreenStatusAsync();
        }

        private sealed class TailscaleLinkInfo
        {
            public bool Known;
            public bool IsDirect;
            public string CurAddr = "";
            public string Relay = "";
        }

        private static TailscaleLinkInfo GetTailscalePeerLink(string targetIp)
        {
            var info = new TailscaleLinkInfo();
            try
            {
                string tsExe = File.Exists(@"C:\Program Files\Tailscale\tailscale.exe")
                    ? @"C:\Program Files\Tailscale\tailscale.exe"
                    : "tailscale";
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = tsExe,
                    Arguments = "status --json",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                });
                var readTask = Task.Run(() => p.StandardOutput.ReadToEnd());
                if (!p.WaitForExit(2000))
                {
                    try { p.Kill(); } catch { }
                    return info;
                }
                string raw = readTask.Wait(500) ? readTask.Result : "";
                if (string.IsNullOrEmpty(raw)) return info;
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
                if (root == null || !root.ContainsKey("Peer")) return info;
                var peers = root["Peer"] as Dictionary<string, object>;
                if (peers == null) return info;
                foreach (var kv in peers)
                {
                    var peer = kv.Value as Dictionary<string, object>;
                    if (peer == null || !peer.ContainsKey("TailscaleIPs")) continue;
                    var ips = peer["TailscaleIPs"] as System.Collections.ArrayList;
                    if (ips == null) continue;
                    bool match = false;
                    foreach (var ipObj in ips)
                    {
                        if (string.Equals(Convert.ToString(ipObj), targetIp, StringComparison.OrdinalIgnoreCase))
                        {
                            match = true;
                            break;
                        }
                    }
                    if (!match) continue;
                    info.Known = true;
                    info.CurAddr = peer.ContainsKey("CurAddr") ? (Convert.ToString(peer["CurAddr"]) ?? "").Trim() : "";
                    info.Relay = peer.ContainsKey("Relay") ? (Convert.ToString(peer["Relay"]) ?? "").Trim() : "";
                    info.IsDirect = !string.IsNullOrEmpty(info.CurAddr);
                    break;
                }
            }
            catch { }
            return info;
        }

        private async Task<int> ResolveBitrateCapKbpsAsync(bool check0, bool check1)
        {
            string ip = _hostIpBox.Text.Trim();
            var ts = await Task.Run(() => GetTailscalePeerLink(ip));
            if (!ts.Known || ts.IsDirect) return 0;

            int b0 = check0 ? int.Parse(_panels[0].BitrateCombo.SelectedItem.ToString()) : 0;
            int b1 = check1 ? int.Parse(_panels[1].BitrateCombo.SelectedItem.ToString()) : 0;
            int maxMbps = Math.Max(b0, b1);
            if (maxMbps <= 10) return 0;

            string relay = string.IsNullOrEmpty(ts.Relay) ? "DERP" : ts.Relay.ToUpperInvariant();
            string msg = string.Format(
                "检测到 Tailscale 未打通 P2P 直连（当前正走 {0} DERP 中继）。\r\n" +
                "在中继下使用 {1} Mbps 高码率会严重丢包并在几秒内报错「会话已终止 (-1)」！\r\n\r\n" +
                "[是] 自动降为 10 Mbps 尝试降低丢包（不改保存的配置）\r\n" +
                "[否] 仍按原 {1} Mbps 强制启动\r\n" +
                "[取消] 先去排查两端路由器 UPnP / 双层 NAT / 代理直连",
                relay, maxMbps);
            var res = MessageBox.Show(msg, "Tailscale 当前未直连 (走中继易断连)", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (res == DialogResult.Cancel) return -1;
            if (res == DialogResult.Yes) return 10000;
            return 0;
        }

        private async Task RefreshHostScreenStatusAsync()
        {
            string ip = _hostIpBox.Text.Trim();
            string pass = _passBox.Text;
            if (string.IsNullOrEmpty(ip))
            {
                _hostScreenLbl.Text = "主机屏幕状态：请先填写被控端 IP 与 Apollo 密码（配置将自动保存）";
                _hostScreenLbl.ForeColor = Color.FromArgb(147, 197, 253);
                return;
            }
            var statusTask = Task.Run(() => HttpGetSimple(string.Format("http://{0}:48995/status?token={1}", ip, Uri.EscapeDataString(pass)), 4000));
            var tsTask = Task.Run(() => GetTailscalePeerLink(ip));
            await Task.WhenAll(statusTask, tsTask);
            string resp = statusTask.Result;
            var ts = tsTask.Result;
            string tsText = "";
            if (ts.Known)
            {
                tsText = ts.IsDirect
                    ? string.Format(" | Tailscale: ⚡P2P直连({0})", ts.CurAddr)
                    : string.Format(" | Tailscale: ⚠️DERP中继({0})未直连", string.IsNullOrEmpty(ts.Relay) ? "?" : ts.Relay);
            }
            if (string.IsNullOrEmpty(resp))
            {
                _hostScreenLbl.Text = string.Format("主机屏幕状态：未连接控制端口 ({0}:48995){1}", ip, tsText);
                _hostScreenLbl.ForeColor = Color.FromArgb(251, 191, 36);
                return;
            }
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(resp);
                int total = d.ContainsKey("total") ? Convert.ToInt32(d["total"]) : 0;
                int phys = d.ContainsKey("physical_active") ? Convert.ToInt32(d["physical_active"]) : 0;
                int virt = d.ContainsKey("virtual_active") ? Convert.ToInt32(d["virtual_active"]) : 0;
                bool priv = d.ContainsKey("privacy") && Convert.ToBoolean(d["privacy"]);
                _hostScreenLbl.Text = string.Format("主机 {0} 屏（超级 {1} | 物理 {2}）{3}{4}",
                    total, virt, phys, priv ? "隐私屏已开" : (phys > 0 ? "物理屏仍亮" : "物理屏正常"), tsText);
                _hostScreenLbl.ForeColor = (ts.Known && !ts.IsDirect)
                    ? Color.FromArgb(251, 191, 36)
                    : (priv ? Color.FromArgb(110, 231, 183) : (virt > 0 && phys > 0 ? Color.FromArgb(251, 191, 36) : Color.FromArgb(147, 197, 253)));
            }
            catch
            {
                _hostScreenLbl.Text = "主机屏幕状态解析失败";
            }
        }

        private async Task PairBothAsync()
        {
            string ip = _hostIpBox.Text.Trim();
            if (string.IsNullOrEmpty(ip))
            {
                MessageBox.Show("请先填写被控端 Tailscale 或局域网 IP。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SaveConfig();
            int p1 = int.Parse(_port1Box.Text.Trim());
            int p2 = int.Parse(_port2Box.Text.Trim());
            string user = _userBox.Text.Trim();
            string pass = _passBox.Text;

            _statusLbl.Text = "正在检查并自动配对 Apollo 实例 1 与实例 2...";
            string r1 = await PairOneAsync(0, ip, p1, p1 + 1, user, pass);
            string r2 = await PairOneAsync(1, ip, p2, p2 + 1, user, pass);
            _statusLbl.Text = string.Format("配对结果：屏1[{0}] | 屏2[{1}]", r1, r2);
        }

        private static bool TestTcpPort(string ip, int port, int timeoutMs)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        private static bool CheckMoonlightPaired(string exe, string hostTarget)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = string.Format("list {0}", hostTarget),
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                p.WaitForExit(7000);
                if (!p.HasExited) { try { p.Kill(); } catch { } return false; }
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        private async Task<string> PairOneAsync(int slot, string ip, int port, int webPort, string user, string pass)
        {
            string exe = GetMoonlightExe(slot);
            if (!File.Exists(exe)) return "缺少Moonlight.exe";

            bool portUp = await Task.Run(() => TestTcpPort(ip, port, 5500));
            if (!portUp) return string.Format("无法连接 {0}:{1}", ip, port);
            bool webUp = await Task.Run(() => TestTcpPort(ip, webPort, 5500));
            if (!webUp) return string.Format("Web端口未开 {0}:{1}", ip, webPort);

            string hostTarget = port == 47989 ? ip : string.Format("{0}:{1}", ip, port);
            if (await Task.Run(() => CheckMoonlightPaired(exe, hostTarget)))
            {
                return "已配对OK";
            }

            string pin = new Random().Next(1000, 9999).ToString();
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = string.Format("pair {0} --pin {1}", hostTarget, pin),
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var proc = Process.Start(psi);
            string tmpDir = Path.GetTempPath();
            string cookiePath = Path.Combine(tmpDir, string.Format("apollo_ck_{0}.txt", slot));
            string loginJsonPath = Path.Combine(tmpDir, string.Format("apollo_login_{0}.json", slot));
            string pinJsonPath = Path.Combine(tmpDir, string.Format("apollo_pin_{0}.json", slot));
            var ser = new JavaScriptSerializer();
            File.WriteAllText(loginJsonPath, ser.Serialize(new Dictionary<string, object> { { "username", user }, { "password", pass } }), new UTF8Encoding(false));
            File.WriteAllText(pinJsonPath, ser.Serialize(new Dictionary<string, object> { { "pin", pin }, { "name", string.Format("{0}_Screen{1}", Environment.MachineName, slot + 1) } }), new UTF8Encoding(false));

            RunCurl(string.Format("-k -s -c \"{0}\" -X POST -H \"Content-Type: application/json\" --data-binary \"@{1}\" https://{2}:{3}/api/login",
                cookiePath, loginJsonPath, ip, webPort));

            bool submitted = false;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                await Task.Delay(700);
                if (proc.HasExited) break;
                string resp = RunCurl(string.Format("-k -s -b \"{0}\" -X POST -H \"Content-Type: application/json\" --data-binary \"@{1}\" https://{2}:{3}/api/pin",
                    cookiePath, pinJsonPath, ip, webPort));
                if (resp.Contains("true"))
                {
                    submitted = true;
                    break;
                }
            }

            if (submitted) await Task.Delay(3500);
            if (!proc.HasExited) try { proc.Kill(); } catch { }
            try { File.Delete(cookiePath); File.Delete(loginJsonPath); File.Delete(pinJsonPath); } catch { }

            if (await Task.Run(() => CheckMoonlightPaired(exe, hostTarget)))
            {
                string devName = string.Format("{0}_Screen{1}", Environment.MachineName, slot + 1);
                await Task.Run(() => EnsureClientFullPermissions(cookiePath, loginJsonPath, ip, webPort, user, pass, devName));
                return "配对成功OK";
            }
            return submitted ? "PIN已提交但验证超时" : "登录/PIN提交失败(检查账密)";
        }

        private static void EnsureClientFullPermissions(string cookiePath, string loginJsonPath, string ip, int webPort, string user, string pass, string devName)
        {
            try
            {
                var ser = new JavaScriptSerializer();
                File.WriteAllText(loginJsonPath, ser.Serialize(new Dictionary<string, object> { { "username", user }, { "password", pass } }), new UTF8Encoding(false));
                RunCurl(string.Format("-k -s -c \"{0}\" -X POST -H \"Content-Type: application/json\" --data-binary \"@{1}\" https://{2}:{3}/api/login",
                    cookiePath, loginJsonPath, ip, webPort));
                string listJson = RunCurl(string.Format("-k -s -b \"{0}\" https://{1}:{2}/api/clients/list", cookiePath, ip, webPort));
                var d = ser.Deserialize<Dictionary<string, object>>(listJson);
                if (d == null || !d.ContainsKey("named_certs")) return;
                var list = d["named_certs"] as System.Collections.ArrayList;
                if (list == null) return;
                foreach (var item in list)
                {
                    var c = item as Dictionary<string, object>;
                    if (c == null) continue;
                    string name = c.ContainsKey("name") ? Convert.ToString(c["name"]) : "";
                    if (!string.Equals(name, devName, StringComparison.OrdinalIgnoreCase)) continue;
                    long perm = c.ContainsKey("perm") ? Convert.ToInt64(c["perm"]) : 0;
                    if (perm == 119480064) break;
                    string updPath = Path.Combine(Path.GetTempPath(), string.Format("apollo_upd_{0}.json", webPort));
                    var payload = new Dictionary<string, object>
                    {
                        { "uuid", c["uuid"] },
                        { "name", name },
                        { "display_mode", c.ContainsKey("display_mode") ? Convert.ToString(c["display_mode"]) : "" },
                        { "allow_client_commands", true },
                        { "enable_legacy_ordering", true },
                        { "always_use_virtual_display", false },
                        { "perm", 119480064 },
                        { "do", new object[0] },
                        { "undo", new object[0] }
                    };
                    File.WriteAllText(updPath, ser.Serialize(payload), new UTF8Encoding(false));
                    RunCurl(string.Format("-k -s -b \"{0}\" -X POST -H \"Content-Type: application/json\" --data-binary \"@{1}\" https://{2}:{3}/api/clients/update",
                        cookiePath, updPath, ip, webPort));
                    try { File.Delete(updPath); } catch { }
                    break;
                }
            }
            catch { }
            finally
            {
                try { File.Delete(cookiePath); File.Delete(loginJsonPath); } catch { }
            }
        }

        private static string RunCurl(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = "curl.exe",
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                string s = p.StandardOutput.ReadToEnd();
                p.WaitForExit(4000);
                return s ?? "";
            }
            catch { return ""; }
        }

        private void OpenMoonlightGui()
        {
            for (int i = 0; i < 2; i++)
            {
                string exe = GetMoonlightExe(i);
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = Path.GetDirectoryName(exe) });
                }
            }
        }

        private async Task LaunchAllAsync()
        {
            if (string.IsNullOrEmpty(_hostIpBox.Text.Trim()))
            {
                MessageBox.Show("请先填写被控端 Tailscale 或局域网 IP。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (Screen.AllScreens.Length != _monitors.Count)
            {
                RefreshLocalMonitors(false);
            }
            SaveConfig();
            int cap = await ResolveBitrateCapKbpsAsync(true, _dualEnableChk.Checked);
            if (cap < 0) return;
            await SyncAutoPrivacyAsync();
            await LaunchSlotAsync(0, cap);
            if (_dualEnableChk.Checked)
            {
                await Task.Delay(700);
                await LaunchSlotAsync(1, cap);
            }
            await Task.Delay(2500);
            await RefreshHostScreenStatusAsync();
        }

        private async Task LaunchSlotAsync(int slot, int maxBitrateKbps)
        {
            var cfg = _panels[slot];
            string exe = GetMoonlightExe(slot);
            if (!File.Exists(exe))
            {
                MessageBox.Show("找不到 Moonlight: " + exe);
                return;
            }

            if (_huds[slot] != null && !_huds[slot].IsDisposed)
            {
                try { _huds[slot].Close(); } catch { }
                _huds[slot] = null;
            }

            if (_procs[slot] != null && !_procs[slot].HasExited)
            {
                await CloseSlotAsync(slot, restoreIfLast: false);
                await Task.Delay(300);
            }

            var mon = cfg.MonCombo.SelectedItem as MonitorInfoItem ?? _monitors[0];
            int w = mon.Bounds.Width, h = mon.Bounds.Height;
            string resChoice = cfg.ResCombo.SelectedItem.ToString();
            if (resChoice == "自定义")
            {
                int.TryParse(cfg.CustW.Text.Trim(), out w);
                int.TryParse(cfg.CustH.Text.Trim(), out h);
            }
            else if (resChoice != "匹配所选本地屏原生")
            {
                var parts = resChoice.Split('x');
                int.TryParse(parts[0], out w);
                int.TryParse(parts[1], out h);
            }
            w = Math.Max(640, w);
            h = Math.Max(480, h);

            int fps = int.Parse(cfg.FpsCombo.SelectedItem.ToString());
            int bitrateKbps = int.Parse(cfg.BitrateCombo.SelectedItem.ToString()) * 1000;
            if (maxBitrateKbps > 0 && bitrateKbps > maxBitrateKbps) bitrateKbps = maxBitrateKbps;
            string codec = cfg.CodecCombo.SelectedItem.ToString();
            string dmode = cfg.ModeCombo.SelectedItem.ToString();

            string ip = _hostIpBox.Text.Trim();
            int port = int.Parse((slot == 0 ? _port1Box : _port2Box).Text.Trim());
            if (!await Task.Run(() => TestTcpPort(ip, port, 5500)))
            {
                string msg = string.Format("超级屏 {0} 无法连接 {1}:{2}（请确认主机 Apollo 双实例已开，且两端 Tailscale/代理软件未拦截）", slot + 1, ip, port);
                _statusLbl.Text = msg;
                MessageBox.Show(msg, "连接失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string hostTarget = port == 47989 ? ip : string.Format("{0}:{1}", ip, port);
            string appName = slot == 0 ? "SuperScreen 1" : "SuperScreen 2";

            string args = string.Format(
                "stream {0} \"{1}\" --resolution {2}x{3} --fps {4} --bitrate {5} --display-mode {6} --video-codec {7} --video-decoder hardware {8} {9} {10} --capture-system-keys fullscreen --quit-after --frame-pacing",
                hostTarget,
                appName,
                w, h,
                fps,
                bitrateKbps,
                dmode,
                codec,
                cfg.AbsMouseChk.Checked ? "--absolute-mouse" : "--no-absolute-mouse",
                cfg.VSyncChk.Checked ? "--vsync" : "--no-vsync",
                cfg.PerfChk.Checked ? "--performance-overlay" : "--no-performance-overlay"
            );

            _statusLbl.Text = string.Format("正在启动超级屏 {0} ({1}×{2}@{3}FPS) 到本地屏幕 {4}...", slot + 1, w, h, fps, mon.Index + 1);
            var proc = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false
            });
            _procs[slot] = proc;

            if (_hudEnableChk.Checked)
            {
                string spec = string.Format("{0}×{1}@{2}", w, h, fps);
                var hud = new HudOverlayForm(
                    slot,
                    proc,
                    mon.Bounds,
                    spec,
                    () => _hostIpBox.Text.Trim(),
                    () => _passBox.Text,
                    async (sIdx) => await CloseSlotAsync(sIdx, restoreIfLast: true),
                    (isPriv) =>
                    {
                        if (!IsDisposed) RefreshHostScreenStatusAsync();
                    });
                _huds[slot] = hud;
                hud.Show();
            }

            // Watch and move both Qt launcher window and SDL stream window onto target monitor
            Task.Run(async () =>
            {
                var movedHandles = new HashSet<IntPtr>();
                for (int i = 0; i < 60 && !proc.HasExited; i++)
                {
                    await Task.Delay(250);
                    Native.EnumWindows((hwnd, lp) =>
                    {
                        uint pid;
                        Native.GetWindowThreadProcessId(hwnd, out pid);
                        if (pid == (uint)proc.Id && Native.IsWindowVisible(hwnd) && !movedHandles.Contains(hwnd))
                        {
                            var sb = new StringBuilder(256);
                            Native.GetWindowTextW(hwnd, sb, 256);
                            string title = sb.ToString();
                            if (title.Contains("Moonlight") || i > 2)
                            {
                                if (dmode == "borderless" || dmode == "fullscreen")
                                {
                                    if (title.Contains(" - Moonlight"))
                                    {
                                        int style = Native.GetWindowLongW(hwnd, Native.GWL_STYLE);
                                        style &= ~(Native.WS_CAPTION | Native.WS_THICKFRAME);
                                        Native.SetWindowLongW(hwnd, Native.GWL_STYLE, style);
                                        Native.SetWindowPos(hwnd, IntPtr.Zero, mon.Bounds.X, mon.Bounds.Y, mon.Bounds.Width, mon.Bounds.Height, Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW);
                                        movedHandles.Add(hwnd);
                                    }
                                    else
                                    {
                                        Native.SetWindowPos(hwnd, IntPtr.Zero, mon.Bounds.X + 80, mon.Bounds.Y + 80, 900, 600, Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW);
                                    }
                                }
                                else
                                {
                                    int ww = Math.Min(mon.Bounds.Width - 80, w);
                                    int wh = Math.Min(mon.Bounds.Height - 80, h);
                                    Native.SetWindowPos(hwnd, IntPtr.Zero, mon.Bounds.X + 40, mon.Bounds.Y + 40, ww, wh, Native.SWP_NOZORDER | Native.SWP_SHOWWINDOW);
                                    if (title.Contains(" - Moonlight")) movedHandles.Add(hwnd);
                                }
                            }
                        }
                        return true;
                    }, IntPtr.Zero);
                    if (movedHandles.Count > 0 && i > 15) break;
                }
            });
        }

        private async Task CloseSlotAsync(int slot, bool restoreIfLast)
        {
            if (_huds[slot] != null && !_huds[slot].IsDisposed)
            {
                try { _huds[slot].Close(); } catch { }
                _huds[slot] = null;
            }
            if (_procs[slot] != null && !_procs[slot].HasExited)
            {
                try { _procs[slot].CloseMainWindow(); } catch { }
                for (int i = 0; i < 6 && !_procs[slot].HasExited; i++) await Task.Delay(150);
                if (!_procs[slot].HasExited) try { _procs[slot].Kill(); } catch { }
                _procs[slot] = null;
            }

            // Explicitly tell Apollo Web API to close any paused virtual display app
            string ip = _hostIpBox.Text.Trim();
            int port = int.Parse((slot == 0 ? _port1Box : _port2Box).Text.Trim());
            string user = _userBox.Text.Trim();
            string pass = _passBox.Text;
            await Task.Run(() => CloseApolloApp(ip, port + 1, user, pass, slot));

            if (restoreIfLast)
            {
                await RefreshHostScreenStatusAsync();
            }
        }

        private static void CloseApolloApp(string ip, int webPort, string user, string pass, int slot)
        {
            try
            {
                string tmp = Path.GetTempPath();
                string ck = Path.Combine(tmp, string.Format("apollo_close_ck_{0}.txt", slot));
                string lj = Path.Combine(tmp, string.Format("apollo_close_lj_{0}.json", slot));
                var ser = new JavaScriptSerializer();
                File.WriteAllText(lj, ser.Serialize(new Dictionary<string, object> { { "username", user }, { "password", pass } }), new UTF8Encoding(false));
                RunCurl(string.Format("-k -s -c \"{0}\" -X POST -H \"Content-Type: application/json\" --data-binary \"@{1}\" https://{2}:{3}/api/login",
                    ck, lj, ip, webPort));
                RunCurl(string.Format("-k -s -b \"{0}\" -X POST https://{1}:{2}/api/apps/close", ck, ip, webPort));
                try { File.Delete(ck); File.Delete(lj); } catch { }
            }
            catch { }
        }

        private async Task StopAllAsync()
        {
            _statusLbl.Text = "正在断开远控并自动恢复主机物理显示器...";
            await CloseSlotAsync(0, restoreIfLast: false);
            await CloseSlotAsync(1, restoreIfLast: false);
            if (_autoPrivacyChk.Checked)
            {
                await Task.Delay(1200);
                string ip = _hostIpBox.Text.Trim();
                string pass = _passBox.Text;
                await Task.Run(() => HttpGetSimple(string.Format("http://{0}:48995/privacy?mode=off&token={1}", ip, Uri.EscapeDataString(pass)), 8000));
            }
            _statusLbl.Text = "已关闭所有远控窗口，主机已恢复原本显示器。";
            await RefreshHostScreenStatusAsync();
        }

        private string ConfigFilePath { get { return Path.Combine(BaseDir, "launcher_config.json"); } }

        private void SaveConfig()
        {
            try
            {
                var data = new Dictionary<string, object>
                {
                    { "cfg_ver", 2 },
                    { "ip", _hostIpBox.Text.Trim() },
                    { "p1", _port1Box.Text.Trim() },
                    { "p2", _port2Box.Text.Trim() },
                    { "user", _userBox.Text.Trim() },
                    { "pass", _passBox.Text },
                    { "dual", _dualEnableChk.Checked },
                    { "auto_privacy", _autoPrivacyChk.Checked },
                    { "hud", _hudEnableChk.Checked }
                };
                var slots = new List<Dictionary<string, object>>();
                foreach (var p in _panels)
                {
                    slots.Add(new Dictionary<string, object>
                    {
                        { "mon", p.MonCombo.SelectedIndex },
                        { "res", p.ResCombo.SelectedIndex },
                        { "cw", p.CustW.Text },
                        { "ch", p.CustH.Text },
                        { "fps", p.FpsCombo.SelectedIndex },
                        { "br", p.BitrateCombo.SelectedIndex },
                        { "codec", p.CodecCombo.SelectedIndex },
                        { "mode", p.ModeCombo.SelectedIndex },
                        { "abs", p.AbsMouseChk.Checked },
                        { "vsync", p.VSyncChk.Checked },
                        { "perf", p.PerfChk.Checked }
                    });
                }
                data["slots"] = slots;
                File.WriteAllText(ConfigFilePath, new JavaScriptSerializer().Serialize(data), Encoding.UTF8);
            }
            catch { }
        }

        private void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigFilePath)) return;
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(ConfigFilePath, Encoding.UTF8));
                if (d == null) return;
                int ver = d.ContainsKey("cfg_ver") ? Convert.ToInt32(d["cfg_ver"]) : 1;
                if (d.ContainsKey("ip")) _hostIpBox.Text = Convert.ToString(d["ip"]);
                if (d.ContainsKey("p1")) _port1Box.Text = Convert.ToString(d["p1"]);
                if (d.ContainsKey("p2")) _port2Box.Text = Convert.ToString(d["p2"]);
                if (d.ContainsKey("user")) _userBox.Text = Convert.ToString(d["user"]);
                if (d.ContainsKey("pass")) _passBox.Text = Convert.ToString(d["pass"]);
                if (d.ContainsKey("dual")) _dualEnableChk.Checked = Convert.ToBoolean(d["dual"]);
                if (d.ContainsKey("auto_privacy")) _autoPrivacyChk.Checked = Convert.ToBoolean(d["auto_privacy"]);
                if (d.ContainsKey("hud")) _hudEnableChk.Checked = Convert.ToBoolean(d["hud"]);
                var slots = d["slots"] as System.Collections.ArrayList;
                if (slots != null)
                {
                    for (int i = 0; i < Math.Min(2, slots.Count); i++)
                    {
                        var sd = slots[i] as Dictionary<string, object>;
                        var p = _panels[i];
                        if (sd == null) continue;
                        SetIdx(p.MonCombo, sd, "mon");
                        SetIdx(p.ResCombo, sd, "res");
                        if (sd.ContainsKey("cw")) p.CustW.Text = Convert.ToString(sd["cw"]);
                        if (sd.ContainsKey("ch")) p.CustH.Text = Convert.ToString(sd["ch"]);
                        SetIdx(p.FpsCombo, sd, "fps");
                        SetIdx(p.BitrateCombo, sd, "br");
                        SetIdx(p.CodecCombo, sd, "codec");
                        SetIdx(p.ModeCombo, sd, "mode");
                        if (sd.ContainsKey("abs")) p.AbsMouseChk.Checked = Convert.ToBoolean(sd["abs"]);
                        if (sd.ContainsKey("vsync")) p.VSyncChk.Checked = Convert.ToBoolean(sd["vsync"]);
                        if (ver >= 2 && sd.ContainsKey("perf")) p.PerfChk.Checked = Convert.ToBoolean(sd["perf"]);
                    }
                    if (_monitors.Count > 1 && _panels[0].MonCombo.SelectedIndex == _panels[1].MonCombo.SelectedIndex)
                    {
                        _panels[1].MonCombo.SelectedIndex = _panels[0].MonCombo.SelectedIndex == 0 ? 1 : 0;
                    }
                }
            }
            catch { }
        }

        private static void SetIdx(ComboBox cb, Dictionary<string, object> d, string key)
        {
            if (d.ContainsKey(key))
            {
                int idx = Convert.ToInt32(d[key]);
                if (idx >= 0 && idx < cb.Items.Count) cb.SelectedIndex = idx;
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
