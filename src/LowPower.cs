// 联想小新 · AC 关屏降频（常驻工具）
// 仅在交流供电下：屏幕因超时关闭后，把 DC 分支的处理器参数套用到 AC 分支；亮屏即还原。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LenovoLowPower
{
    internal static class Native
    {
        public const int WM_POWERBROADCAST = 0x0218;
        public const int PBT_POWERSETTINGCHANGE = 0x8013;

        [StructLayout(LayoutKind.Sequential)]
        public struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public uint DataLength;
            public byte Data;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte Reserved1;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        public static readonly Guid GUID_SESSION_DISPLAY_STATUS = new Guid("2b84c20e-ad23-4ddf-93db-05ffbd7efca5");
        public static readonly Guid GUID_ACDC_POWER_SOURCE = new Guid("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");

        public const int HWND_BROADCAST = 0xFFFF;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public const int WM_SYSCOMMAND = 0x0112;
        public const int SC_MONITORPOWER = 0xF170;

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // 立即关闭显示器：与超时关屏走同一条显示器状态通知，降频逻辑照常触发
        public static void MonitorOff(IntPtr hwnd)
        {
            SendMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)2);
        }

        // 第二个实例用它唤出已在运行的实例（含被隐藏的托盘）
        public static int ShowMessageId = 0;

        // 第二个实例用它要求已有实例退出（等价于「回到默认」）
        public static int QuitMessageId = 0;

        public static bool IsAcOnline()
        {
            SYSTEM_POWER_STATUS st;
            if (!GetSystemPowerStatus(out st)) return true;
            return st.ACLineStatus == 1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        // 距上次输入的秒数，用来判断启动时屏幕是否已经黑着
        public static uint IdleSeconds()
        {
            LASTINPUTINFO li = new LASTINPUTINFO();
            li.cbSize = (uint)Marshal.SizeOf(li);
            if (!GetLastInputInfo(ref li)) return 0;
            uint ticks = (uint)Environment.TickCount;
            return (ticks - li.dwTime) / 1000;
        }
    }

    internal static class PowerCfg
    {
        public static readonly Guid SUB_PROCESSOR = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        public static readonly Guid SUB_VIDEO = new Guid("7516b95f-f776-4464-8c53-06167f40cc99");
        public static readonly Guid THROTTLE_MIN = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c");
        public static readonly Guid THROTTLE_MAX = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec");
        public static readonly Guid VIDEOIDLE = new Guid("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint value);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadDCValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint value);

        [DllImport("powrprof.dll")]
        private static extern uint PowerWriteACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, uint value);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr root, IntPtr scheme);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        // 取当前电源方案的 GUID
        public static Guid CurrentScheme()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return Guid.Empty;
            Guid g = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
            LocalFree(p);
            return g;
        }

        private static IntPtr ToPtr(Guid g)
        {
            IntPtr p = Marshal.AllocHGlobal(16);
            Marshal.StructureToPtr(g, p, false);
            return p;
        }

        // 读交流分支的处理器设置
        public static int ReadAC(Guid scheme, Guid setting)
        {
            return ReadACValue(scheme, SUB_PROCESSOR, setting);
        }

        // 读电池分支的处理器设置
        public static int ReadDC(Guid scheme, Guid setting)
        {
            return ReadDCValue(scheme, SUB_PROCESSOR, setting);
        }

        // 读交流分支的任意子组设置（显示、处理器通用）
        public static int ReadACValue(Guid scheme, Guid subGroup, Guid setting)
        {
            if (scheme == Guid.Empty) return -1;
            Guid sub = subGroup;
            Guid s = setting;
            IntPtr ps = ToPtr(scheme);
            uint v;
            uint r = PowerReadACValueIndex(IntPtr.Zero, ps, ref sub, ref s, out v);
            Marshal.FreeHGlobal(ps);
            return r == 0 ? (int)v : -1;
        }

        // 读电池分支的任意子组设置
        public static int ReadDCValue(Guid scheme, Guid subGroup, Guid setting)
        {
            if (scheme == Guid.Empty) return -1;
            Guid sub = subGroup;
            Guid s = setting;
            IntPtr ps = ToPtr(scheme);
            uint v;
            uint r = PowerReadDCValueIndex(IntPtr.Zero, ps, ref sub, ref s, out v);
            Marshal.FreeHGlobal(ps);
            return r == 0 ? (int)v : -1;
        }

        // 写交流分支的处理器设置并立即生效
        public static bool WriteAC(Guid scheme, Guid setting, int value)
        {
            return WriteACValue(scheme, SUB_PROCESSOR, setting, value);
        }

        // 写交流分支的任意子组设置并立即生效（显示、处理器通用）
        public static bool WriteACValue(Guid scheme, Guid subGroup, Guid setting, int value)
        {
            if (scheme == Guid.Empty) return false;
            Guid sub = subGroup;
            Guid s = setting;
            IntPtr ps = ToPtr(scheme);
            uint r = PowerWriteACValueIndex(IntPtr.Zero, ps, ref sub, ref s, (uint)value);
            Marshal.FreeHGlobal(ps);
            if (r != 0) return false;
            IntPtr p2 = ToPtr(scheme);
            uint r2 = PowerSetActiveScheme(IntPtr.Zero, p2);
            Marshal.FreeHGlobal(p2);
            return r2 == 0;
        }
    }

    public class MainForm : Form
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "LenovoLowPower";
        private const bool ShowTrayDefault = true;
        // 立即关屏的等待秒数：0 = 不等待，默认 1 秒
        private const int OffDelayDefault = 1;
        private const int OffDelayMax = 60;

        private CheckBox chkAuto;
        private Button btnReset;
        private Button btnTray;
        private Button btnScreenOff;
        private Button btnUninstall;
        private Label lblLowPowerName;
        private Label lblLowPowerState;
        private ComboBox cmbVideo;
        private Label lblVideoHint;

        private readonly string appDir;
        private readonly string statePath;
        private readonly string logPath;
        private readonly string videoPath;
        private readonly string prefsPath;

        private Guid scheme = Guid.Empty;
        private bool applied = false;
        private int savedMin = -1;
        private int savedMax = -1;
        private bool enabled = false;
        private bool screenOn = true;
        private bool loading = true;

        // 插电关屏：下拉的值与「第一次改动前」的 AC 超时（0 有效，-1 表示没记过）
        private List<int> videoValues = new List<int>();
        private int savedVideo = -1;
        private bool loadingVideo = false;

        // 托盘图标：持久开关，界面按钮控制显示与隐藏
        private bool showTrayPref = ShowTrayDefault;

        // 立即关屏的等待秒数
        private NumericUpDown numOffDelay;
        private Label lblOffDelayHint;
        private int offDelaySec = OffDelayDefault;
        private bool prefsLoading = false;
        private System.Windows.Forms.Timer offTimer;

        private IntPtr hDisp1 = IntPtr.Zero;
        private IntPtr hDisp2 = IntPtr.Zero;
        private IntPtr hAc = IntPtr.Zero;

        private NotifyIcon tray;
        private bool exiting = false;

        private bool suppressShow;
        private bool startHidden;
        private bool initialized = false;

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            suppressShow = hidden;
            appDir = Path.GetDirectoryName(Application.ExecutablePath);
            statePath = Path.Combine(appDir, "state.ini");
            logPath = Path.Combine(appDir, "lowpower.log");
            videoPath = Path.Combine(appDir, "video.ini");
            prefsPath = Path.Combine(appDir, "prefs.ini");
            BuildUi();
        }

        // --hidden 时拦下首次显示请求，只创建窗口句柄用于接收电源广播
        protected override void SetVisibleCore(bool value)
        {
            if (suppressShow && value)
            {
                base.SetVisibleCore(false);
                if (!IsHandleCreated) CreateHandle();
                InitializeOnce();
                return;
            }
            base.SetVisibleCore(value);
        }

        private void BuildUi()
        {
            Text = "联想小新 · AC 关屏降频";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(438, 252);
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label title = new Label();
            title.Text = "插电时，屏幕超时关闭后把 CPU 降到电池档；亮屏立即还原。";
            title.SetBounds(16, 12, 406, 22);
            Controls.Add(title);

            Label lblVideo = new Label();
            lblVideo.Text = "插入电源时，闲置以下时间后关闭屏幕：";
            lblVideo.SetBounds(16, 46, 248, 22);
            Controls.Add(lblVideo);

            cmbVideo = new ComboBox();
            cmbVideo.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbVideo.SetBounds(264, 42, 158, 24);
            cmbVideo.SelectedIndexChanged += OnVideoChanged;
            Controls.Add(cmbVideo);

            lblVideoHint = new Label();
            lblVideoHint.ForeColor = Color.Gray;
            lblVideoHint.Text = "只改交流（插电）分支，立即生效；设为「从不」则不会自动关屏。";
            lblVideoHint.SetBounds(16, 72, 406, 20);
            Controls.Add(lblVideoHint);

            chkAuto = new CheckBox();
            chkAuto.Text = "开机自启（后台运行）";
            chkAuto.SetBounds(16, 100, 220, 24);
            chkAuto.CheckedChanged += OnAutoChanged;
            Controls.Add(chkAuto);

            Label lblOffDelay = new Label();
            lblOffDelay.Text = "立即关屏延迟：";
            lblOffDelay.SetBounds(16, 132, 108, 24);
            lblOffDelay.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblOffDelay);

            numOffDelay = new NumericUpDown();
            numOffDelay.SetBounds(126, 130, 54, 24);
            numOffDelay.Minimum = 0;
            numOffDelay.Maximum = OffDelayMax;
            numOffDelay.Increment = 1;
            numOffDelay.Value = OffDelayDefault;
            numOffDelay.TextAlign = HorizontalAlignment.Center;
            numOffDelay.ValueChanged += OnOffDelayChanged;
            Controls.Add(numOffDelay);

            Label lblOffDelayUnit = new Label();
            lblOffDelayUnit.Text = "秒";
            lblOffDelayUnit.SetBounds(184, 132, 20, 24);
            lblOffDelayUnit.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblOffDelayUnit);

            lblOffDelayHint = new Label();
            lblOffDelayHint.ForeColor = Color.Gray;
            lblOffDelayHint.Text = "0 = 立即关闭";
            lblOffDelayHint.SetBounds(210, 132, 120, 24);
            lblOffDelayHint.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblOffDelayHint);

            btnReset = new Button();
            btnReset.Text = "回到默认";
            btnReset.SetBounds(16, 164, 94, 30);
            btnReset.Click += OnReset;
            Controls.Add(btnReset);

            btnTray = new Button();
            btnTray.Text = "隐藏托盘";
            btnTray.SetBounds(118, 164, 94, 30);
            btnTray.Enabled = false;
            btnTray.Click += OnTrayButton;
            Controls.Add(btnTray);

            btnScreenOff = new Button();
            btnScreenOff.Text = "立即关屏";
            btnScreenOff.SetBounds(220, 164, 94, 30);
            btnScreenOff.Enabled = false;
            btnScreenOff.Click += OnScreenOff;
            Controls.Add(btnScreenOff);

            btnUninstall = new Button();
            btnUninstall.Text = "卸载";
            btnUninstall.SetBounds(322, 164, 94, 30);
            btnUninstall.Click += OnUninstall;
            Controls.Add(btnUninstall);

            Font lpFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
            lblLowPowerName = new Label();
            lblLowPowerName.AutoSize = true;
            lblLowPowerName.Location = new Point(16, 206);
            lblLowPowerName.TextAlign = ContentAlignment.MiddleLeft;
            lblLowPowerName.Font = lpFont;
            lblLowPowerName.ForeColor = Color.Black;
            lblLowPowerName.Text = "LowPower：";
            Controls.Add(lblLowPowerName);

            lblLowPowerState = new Label();
            lblLowPowerState.AutoSize = true;
            lblLowPowerState.Location = new Point(120, 206);
            lblLowPowerState.TextAlign = ContentAlignment.MiddleLeft;
            lblLowPowerState.Font = lpFont;
            lblLowPowerState.ForeColor = Color.Gray;
            lblLowPowerState.Text = "未启用";
            Controls.Add(lblLowPowerState);

            lblLowPowerName.SizeChanged += delegate
            {
                lblLowPowerState.Left = lblLowPowerName.Right + 4;
            };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            InitializeOnce();
        }

        // 初始化只跑一次：--hidden 下靠 SetVisibleCore 触发，正常模式下靠 OnLoad
        private void InitializeOnce()
        {
            if (initialized) return;
            initialized = true;

            scheme = PowerCfg.CurrentScheme();
            RecoverState();
            LoadVideoOriginal();
            BuildVideoList();
            SyncVideoSelection();
            LoadPrefs();
            enabled = IsAutoStart();
            if (enabled && !IsAutoStartHidden())
            {
                SetAutoStart(true);
                Log("自启改为后台");
            }
            loading = true;
            chkAuto.Checked = enabled;
            loading = false;
            Register();
            if (showTrayPref) BuildTray();

            // 启动时如果屏幕本来就黑着（空闲已超过关屏超时），补一次降频
            int videoIdle = PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE);
            uint idleSec = Native.IdleSeconds();
            if (enabled && videoIdle > 0 && videoIdle < 86400 && idleSec >= (uint)videoIdle)
            {
                screenOn = false;
                ApplyBatteryProfile();
            }

            RefreshState();
            Log((startHidden ? "启动：后台模式"
                    : (showTrayPref ? "启动：托盘模式" : "启动：窗口模式（托盘隐藏）"))
                + "；自启=" + (enabled ? "开机后台" : "关"));
        }

        // 托盘对象按需创建；是否显示由持久开关决定
        private void BuildTray()
        {
            if (tray != null) return;
            tray = new NotifyIcon();
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "联想小新 · AC 关屏降频（单击打开）";

            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) RestoreWindow();
            };
            tray.Visible = showTrayPref;
        }

        private void RestoreWindow()
        {
            suppressShow = false;
            // 等待关屏期间把窗口叫回来，就取消这次关屏
            if (offTimer != null)
            {
                offTimer.Stop();
                offTimer.Dispose();
                offTimer = null;
                Log("立即关屏：已取消");
            }
            if (showTrayPref)
            {
                if (tray == null) BuildTray();
                if (tray != null) tray.Visible = true;
            }
            else if (tray != null)
            {
                tray.Visible = false;
            }
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            RefreshState();
            Log(showTrayPref ? "唤出：显示窗口与托盘" : "唤出：显示窗口（托盘保持隐藏）");
        }

        // 界面按钮控制托盘显示状态
        private void ApplyShowTray(bool value, bool persist)
        {
            showTrayPref = value;
            if (btnTray != null) btnTray.Text = value ? "隐藏托盘" : "显示托盘";

            if (value)
            {
                if (tray == null) BuildTray();
                if (tray != null) tray.Visible = true;
            }
            else if (tray != null)
            {
                tray.Visible = false;
            }

            if (persist)
            {
                SavePrefs();
            }
            Log("托盘图标：" + (value ? "显示" : "隐藏"));
        }

        private void OnTrayButton(object sender, EventArgs e)
        {
            if (!enabled) return;
            ApplyShowTray(!showTrayPref, true);
            RefreshState();
        }

        // 立即关屏：按界面设置的秒数等待后再关显示器，主窗口同时收进后台，进程和托盘状态不变
        // 延迟是必要的：点击本身（鼠标抬起、手离开鼠标）算输入，立刻发会被这次输入唤醒，看起来像闪一下
        private void OnScreenOff(object sender, EventArgs e)
        {
            if (!enabled) return;
            Hide();

            if (offTimer != null)
            {
                offTimer.Stop();
                offTimer.Dispose();
                offTimer = null;
            }

            int sec = offDelaySec;
            if (sec <= 0)
            {
                Native.MonitorOff(Handle);
                Log("立即关屏：窗口已收起，显示器已关闭");
                return;
            }

            Log("立即关屏：窗口已收起，" + sec + " 秒后关闭显示器");
            offTimer = new System.Windows.Forms.Timer();
            offTimer.Interval = sec * 1000;
            offTimer.Tick += delegate
            {
                if (offTimer != null)
                {
                    offTimer.Stop();
                    offTimer.Dispose();
                    offTimer = null;
                }
                if (!IsDisposed && IsHandleCreated) Native.MonitorOff(Handle);
            };
            offTimer.Start();
        }

        private void OnOffDelayChanged(object sender, EventArgs e)
        {
            if (prefsLoading || loading) return;
            offDelaySec = (int)numOffDelay.Value;
            SavePrefs();
            Log("立即关屏延迟：" + offDelaySec + " 秒");
        }

        private void SavePrefs()
        {
            try
            {
                File.WriteAllText(prefsPath,
                    "tray=" + (showTrayPref ? "1" : "0") + Environment.NewLine +
                    "offdelay=" + offDelaySec + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private void DeletePrefs()
        {
            try { if (File.Exists(prefsPath)) File.Delete(prefsPath); } catch { }
        }

        private void LoadPrefs()
        {
            prefsLoading = true;
            try
            {
                if (!File.Exists(prefsPath)) return;
                string[] lines = File.ReadAllLines(prefsPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("tray="))
                    {
                        showTrayPref = t.Substring(5).Trim() != "0";
                        Log("载入托盘设置：" + (showTrayPref ? "显示" : "隐藏"));
                    }
                    else if (t.StartsWith("offdelay="))
                    {
                        int v;
                        if (int.TryParse(t.Substring(9).Trim(), out v) && v >= 0 && v <= OffDelayMax)
                        {
                            offDelaySec = v;
                            numOffDelay.Value = v;
                            Log("载入关屏延迟：" + v + " 秒");
                        }
                    }
                }
            }
            catch { }
            finally { prefsLoading = false; }
        }

        // 托盘退出：等价于「回到默认」，然后结束进程
        private void ExitAndReset()
        {
            DoReset();
            Log("退出：已还原 AC 值并取消开机自启");
            exiting = true;
            Close();
        }

        private void Register()
        {
            Guid g1 = Native.GUID_CONSOLE_DISPLAY_STATE;
            Guid g2 = Native.GUID_SESSION_DISPLAY_STATUS;
            Guid g3 = Native.GUID_ACDC_POWER_SOURCE;
            hDisp1 = Native.RegisterPowerSettingNotification(Handle, ref g1, 0);
            hDisp2 = Native.RegisterPowerSettingNotification(Handle, ref g2, 0);
            hAc = Native.RegisterPowerSettingNotification(Handle, ref g3, 0);
        }

        protected override void WndProc(ref Message m)
        {
            if (Native.ShowMessageId != 0 && m.Msg == Native.ShowMessageId)
            {
                RestoreWindow();
                return;
            }

            if (Native.QuitMessageId != 0 && m.Msg == Native.QuitMessageId)
            {
                ExitAndReset();
                return;
            }

            if (m.Msg == Native.WM_POWERBROADCAST && m.WParam.ToInt64() == Native.PBT_POWERSETTINGCHANGE)
            {
                Native.POWERBROADCAST_SETTING ps =
                    (Native.POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(Native.POWERBROADCAST_SETTING));

                if (ps.PowerSetting == Native.GUID_CONSOLE_DISPLAY_STATE ||
                    ps.PowerSetting == Native.GUID_SESSION_DISPLAY_STATUS)
                {
                    bool on = ps.Data != 0;
                    if (on != screenOn)
                    {
                        screenOn = on;
                        if (on)
                        {
                            if (applied) RestoreOriginal();
                        }
                        else
                        {
                            if (enabled) ApplyBatteryProfile();
                        }
                        RefreshState();
                    }
                }
                else if (ps.PowerSetting == Native.GUID_ACDC_POWER_SOURCE)
                {
                    bool ac = ps.Data == 0;
                    if (!ac)
                    {
                        if (applied) RestoreOriginal();
                    }
                    else if (enabled && !screenOn)
                    {
                        ApplyBatteryProfile();
                    }
                    RefreshState();
                }
            }
            base.WndProc(ref m);
        }

        // 关屏：把 DC 的处理器参数复制到 AC 分支
        private void ApplyBatteryProfile()
        {
            if (applied) return;
            if (!Native.IsAcOnline()) return;
            scheme = PowerCfg.CurrentScheme();

            int acMin = PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MIN);
            int acMax = PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MAX);
            int dcMin = PowerCfg.ReadDC(scheme, PowerCfg.THROTTLE_MIN);
            int dcMax = PowerCfg.ReadDC(scheme, PowerCfg.THROTTLE_MAX);
            if (acMin < 0 || dcMin < 0)
            {
                Log("读取处理器设置失败，未改动");
                return;
            }
            if (acMax < 0) acMax = acMin;
            if (dcMax < 0) dcMax = dcMin;
            if (acMin == dcMin && acMax == dcMax) return;

            savedMin = acMin;
            savedMax = acMax;
            SaveState();

            bool ok1 = PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MIN, dcMin);
            bool ok2 = PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MAX, dcMax);
            applied = ok1 || ok2;

            Log(string.Format("关屏：AC {0}/{1} -> {2}/{3}，{4}",
                acMin, acMax, dcMin, dcMax, (ok1 && ok2) ? "成功" : "部分失败"));
            if (!applied) DeleteState();
        }

        // 亮屏：还原为改动前的 AC 值
        private void RestoreOriginal()
        {
            if (!applied) return;
            scheme = PowerCfg.CurrentScheme();
            if (savedMin >= 0) PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MIN, savedMin);
            if (savedMax >= 0) PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MAX, savedMax);
            applied = false;
            DeleteState();
            Log(string.Format("亮屏：还原 AC 为 {0}/{1}", savedMin, savedMax));
        }

        // 下拉选项：Windows 关屏超时的标准档位，0 = 从不
        private static readonly int[] VideoStandard = new int[]
        {
            0, 60, 120, 180, 300, 600, 900, 1200, 1800, 2700,
            3600, 7200, 10800, 14400, 18000, 21600, 28800, 57600, 86400
        };

        private static string VideoLabel(int sec)
        {
            if (sec <= 0) return "从不";
            if (sec < 3600) return (sec / 60) + " 分钟";
            if (sec % 3600 == 0) return (sec / 3600) + " 小时";
            return (sec / 60) + " 分钟";
        }

        private void BuildVideoList()
        {
            loadingVideo = true;
            videoValues.Clear();
            cmbVideo.Items.Clear();
            for (int i = 0; i < VideoStandard.Length; i++)
            {
                videoValues.Add(VideoStandard[i]);
                cmbVideo.Items.Add(VideoLabel(VideoStandard[i]));
            }
            loadingVideo = false;
        }

        // 把当前 AC 关屏超时同步到下拉框；方案里若是非标准值，临时补一项
        private void SyncVideoSelection()
        {
            if (cmbVideo == null) return;
            int v = PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE);
            if (v < 0) return;

            int idx = videoValues.IndexOf(v);
            loadingVideo = true;
            if (idx < 0)
            {
                videoValues.Add(v);
                cmbVideo.Items.Add(VideoLabel(v));
                idx = videoValues.Count - 1;
            }
            if (idx != cmbVideo.SelectedIndex) cmbVideo.SelectedIndex = idx;
            loadingVideo = false;
        }

        // 改下拉即写 AC 的 VIDEOIDLE；第一次改动用 video.ini 记住原值
        private void OnVideoChanged(object sender, EventArgs e)
        {
            if (loadingVideo) return;
            int idx = cmbVideo.SelectedIndex;
            if (idx < 0 || idx >= videoValues.Count) return;

            int want = videoValues[idx];
            scheme = PowerCfg.CurrentScheme();
            int old = PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE);
            if (scheme == Guid.Empty || old < 0 || old == want) return;

            if (savedVideo < 0)
            {
                savedVideo = old;
                SaveVideoOriginal();
            }

            bool ok = PowerCfg.WriteACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE, want);
            Log("插电关屏：" + VideoLabel(old) + " -> " + VideoLabel(want) + "，" + (ok ? "成功" : "失败"));
            if (!ok) SyncVideoSelection();
            RefreshState();
        }

        // 「回到默认 / 卸载」：把 AC 关屏超时还原成第一次改动前的值
        private void RestoreVideo()
        {
            if (savedVideo < 0) return;
            scheme = PowerCfg.CurrentScheme();

            // 覆盖前留退路：当前值不是原值时，先备份一份
            int cur = PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE);
            if (cur >= 0 && cur != savedVideo)
            {
                try
                {
                    string bak = videoPath + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.WriteAllText(bak,
                        "current=" + cur + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }

            bool ok = PowerCfg.WriteACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE, savedVideo);
            if (!ok)
            {
                Log("还原插电关屏失败，保留 " + Path.GetFileName(videoPath));
                return;
            }
            Log("还原插电关屏为 " + VideoLabel(savedVideo));
            savedVideo = -1;
            DeleteVideoOriginal();
        }

        private void SaveVideoOriginal()
        {
            try
            {
                File.WriteAllText(videoPath,
                    "orig=" + savedVideo + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        private void DeleteVideoOriginal()
        {
            try { if (File.Exists(videoPath)) File.Delete(videoPath); } catch { }
        }

        private void LoadVideoOriginal()
        {
            try
            {
                if (!File.Exists(videoPath)) return;
                string[] lines = File.ReadAllLines(videoPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("orig="))
                    {
                        int v = -1;
                        if (int.TryParse(t.Substring(5), out v) && v >= 0)
                        {
                            savedVideo = v;
                            Log("载入插电关屏原值：" + VideoLabel(v));
                        }
                    }
                }
            }
            catch { }
        }

        private void OnAutoChanged(object sender, EventArgs e)
        {
            if (loading) return;
            enabled = chkAuto.Checked;
            SetAutoStart(enabled);

            if (!enabled)
            {
                if (applied) RestoreOriginal();
            }
            else if (!screenOn)
            {
                ApplyBatteryProfile();
            }

            if (enabled)
            {
                Log("启用托管，自启=开机后台");
            }
            else
            {
                Log("停用托管并移除开机自启");
            }
            RefreshState();
        }

        private void OnReset(object sender, EventArgs e)
        {
            DoReset();
            RefreshState();
            Log("回到默认：已还原 AC 值并取消开机自启");
            MessageBox.Show(this,
                "已还原到改动前的 AC 参数与插电关屏，取消开机自启，托盘恢复显示。\r\n程序仍在运行，重新勾选即可再次启用。",
                "回到默认", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // 回到默认的共用逻辑：还原参数 + 恢复托盘显示 + 取消自启
        private void DoReset()
        {
            if (applied) RestoreOriginal();
            RestoreVideo();
            ApplyShowTray(ShowTrayDefault, false);
            DeletePrefs();
            prefsLoading = true;
            offDelaySec = OffDelayDefault;
            if (numOffDelay != null) numOffDelay.Value = OffDelayDefault;
            prefsLoading = false;
            loading = true;
            chkAuto.Checked = false;
            loading = false;
            enabled = false;
            if (btnTray != null) btnTray.Enabled = false;
            SetAutoStart(false);
        }

        // 卸载：还原参数 -> 删自启 -> 退出后删除整个目录
        private void OnUninstall(object sender, EventArgs e)
        {
            DialogResult r = MessageBox.Show(this,
                "将做三件事：\r\n1. 还原电源参数\r\n2. 删除开机自启\r\n3. 删除整个程序目录（含日志）\r\n\r\n删除后无法恢复，确定继续？",
                "卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            DoReset();
            ScheduleSelfDelete();
            exiting = true;
            Close();
        }

        // 退出后由一个独立进程删掉本目录（exe 自己删不掉自己）
        private void ScheduleSelfDelete()
        {
            try
            {
                string script = "Start-Sleep -Seconds 2; Remove-Item -LiteralPath '" +
                    appDir.Replace("'", "''") + "' -Recurse -Force -ErrorAction SilentlyContinue";
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetTempPath();
                Process.Start(psi);
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (tray != null && tray.Visible)
                {
                    tray.ShowBalloonTip(1500, "仍在后台运行",
                        "窗口已收进托盘。单击托盘图标可显示主界面。", ToolTipIcon.Info);
                }
                else
                {
                    Log("窗口已隐藏：托盘未显示，双击 exe 可唤出");
                }
                return;
            }

            if (applied) RestoreOriginal();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            base.OnFormClosing(e);
        }

        private void RefreshState()
        {
            scheme = PowerCfg.CurrentScheme();

            lblLowPowerState.Text = enabled ? "生效中" : "未启用";
            lblLowPowerState.ForeColor = enabled ? Color.FromArgb(0, 166, 90) : Color.Gray;
            lblLowPowerState.Left = lblLowPowerName.Right + 4;

            btnTray.Enabled = enabled;
            btnTray.Text = showTrayPref ? "隐藏托盘" : "显示托盘";
            if (btnScreenOff != null) btnScreenOff.Enabled = enabled;

            SyncVideoSelection();
        }

        private bool IsAutoStart()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
            {
                if (k == null) return false;
                return k.GetValue(RunValueName) != null;
            }
        }

        // 自启值里带 --hidden 表示开机进后台模式
        private bool IsAutoStartHidden()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
            {
                if (k == null) return false;
                object v = k.GetValue(RunValueName);
                if (v == null) return false;
                return v.ToString().IndexOf("--hidden", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        private void SetAutoStart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (k == null) return;
                if (on)
                {
                    k.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\" --hidden");
                }
                else if (k.GetValue(RunValueName) != null)
                {
                    k.DeleteValue(RunValueName, false);
                }
            }
        }

        private void SaveState()
        {
            try
            {
                File.WriteAllText(statePath,
                    "min=" + savedMin + Environment.NewLine + "max=" + savedMax + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private void DeleteState()
        {
            try { if (File.Exists(statePath)) File.Delete(statePath); } catch { }
        }

        // 上次异常退出（进程被杀）时留下的临时值，启动即修正
        private void RecoverState()
        {
            try
            {
                if (!File.Exists(statePath)) return;
                int mn = -1;
                int mx = -1;
                string[] lines = File.ReadAllLines(statePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("min="))
                    {
                        int.TryParse(t.Substring(4), out mn);
                    }
                    else if (t.StartsWith("max="))
                    {
                        int.TryParse(t.Substring(4), out mx);
                    }
                }
                scheme = PowerCfg.CurrentScheme();
                if (mn >= 0)
                {
                    PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MIN, mn);
                    if (mx >= 0) PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MAX, mx);
                    Log(string.Format("启动修正：还原上次遗留的 AC {0}/{1}", mn, mx));
                }
                DeleteState();
            }
            catch { }
        }

        private void Log(string msg)
        {
            try
            {
                File.AppendAllText(logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (hDisp1 != IntPtr.Zero) Native.UnregisterPowerSettingNotification(hDisp1);
                if (hDisp2 != IntPtr.Zero) Native.UnregisterPowerSettingNotification(hDisp2);
                if (hAc != IntPtr.Zero) Native.UnregisterPowerSettingNotification(hAc);
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 &&
                (args[0].Equals("--probe", StringComparison.OrdinalIgnoreCase) ||
                 args[0].Equals("--probe-write", StringComparison.OrdinalIgnoreCase)))
            {
                RunProbe(args[0].Equals("--probe-write", StringComparison.OrdinalIgnoreCase));
                return;
            }

            Native.ShowMessageId = Native.RegisterWindowMessage("LenovoLowPower_ShowWindow");
            Native.QuitMessageId = Native.RegisterWindowMessage("LenovoLowPower_Quit");

            bool hidden = false;
            bool quit = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--hidden", StringComparison.OrdinalIgnoreCase)) hidden = true;
                else if (args[i].Equals("--quit", StringComparison.OrdinalIgnoreCase)) quit = true;
            }

            // --quit：让正在运行的实例执行「回到默认」并退出
            if (quit)
            {
                if (Native.QuitMessageId != 0)
                {
                    Native.PostMessage((IntPtr)Native.HWND_BROADCAST, Native.QuitMessageId,
                        IntPtr.Zero, IntPtr.Zero);
                }
                return;
            }

            bool createdNew;
            Mutex mtx = new Mutex(true, "LenovoLowPower_SingleInstance", out createdNew);
            if (!createdNew)
            {
                // 已有实例在跑：广播一条消息，让它把窗口和托盘显示出来
                if (Native.ShowMessageId != 0)
                {
                    Native.PostMessage((IntPtr)Native.HWND_BROADCAST, Native.ShowMessageId,
                        IntPtr.Zero, IntPtr.Zero);
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(hidden));
            GC.KeepAlive(mtx);
        }

        // 只读自检：把当前读数写进 probe.txt，不动任何设置
        private static void RunProbe(bool testWrite)
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            Guid scheme = PowerCfg.CurrentScheme();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("scheme=" + scheme.ToString());
            sb.AppendLine("ac_min=" + PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MIN));
            sb.AppendLine("ac_max=" + PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MAX));
            sb.AppendLine("dc_min=" + PowerCfg.ReadDC(scheme, PowerCfg.THROTTLE_MIN));
            sb.AppendLine("dc_max=" + PowerCfg.ReadDC(scheme, PowerCfg.THROTTLE_MAX));
            sb.AppendLine("ac_video_idle=" + PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE));
            sb.AppendLine("dc_video_idle=" + PowerCfg.ReadDCValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE));
            sb.AppendLine("ac_online=" + Native.IsAcOnline());
            if (testWrite)
            {
                int v = PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MIN);
                bool ok = PowerCfg.WriteAC(scheme, PowerCfg.THROTTLE_MIN, v);
                sb.AppendLine("write_same_value=" + ok);
                sb.AppendLine("ac_min_after=" + PowerCfg.ReadAC(scheme, PowerCfg.THROTTLE_MIN));
                int vv = PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE);
                if (vv >= 0)
                {
                    bool okv = PowerCfg.WriteACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE, vv);
                    sb.AppendLine("video_write_same_value=" + okv);
                    sb.AppendLine("ac_video_idle_after=" + PowerCfg.ReadACValue(scheme, PowerCfg.SUB_VIDEO, PowerCfg.VIDEOIDLE));
                }
            }
            File.WriteAllText(Path.Combine(dir, "probe.txt"), sb.ToString(), new UTF8Encoding(false));
        }
    }
}
