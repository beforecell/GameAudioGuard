using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

internal sealed class AudioGuardWindow : Form
{
    private static readonly Color Navy = Color.FromArgb(19, 36, 58);
    private static readonly Color Blue = Color.FromArgb(27, 91, 216);
    private static readonly Color Ink = Color.FromArgb(23, 42, 64);
    private static readonly Color Muted = Color.FromArgb(78, 98, 119);
    private static readonly Color Paper = Color.FromArgb(244, 247, 252);
    private readonly EventWaitHandle showSignal;
    private readonly bool background;
#if INTERNAL_TEST
    private readonly string preview;
#endif
    private readonly ComboBox headsets;
    private readonly Button refresh;
    private readonly Button monitor;
    private readonly CheckBox logon;
    private readonly Label state;
    private readonly Label game;
    private readonly Label headsetState;
    private readonly Label message;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip trayMenu;
    private readonly System.Windows.Forms.Timer timer;
    private bool loading;
    private bool monitoring;
    private bool handled;
    private bool gameWasRunning;
    private bool busy;
    private bool exiting;
    private bool startupAvailable;
    private HeadsetChoice preferred;

    internal AudioGuardWindow(EventWaitHandle showSignal, bool background, string preview)
    {
        this.showSignal = showSignal;
        this.background = background;
#if INTERNAL_TEST
        this.preview = preview;
#endif
        preferred = UserSettings.LoadHeadset();

        Text = "游戏音频守护";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(566, 428);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = Paper;
        Font = new Font("Microsoft YaHei UI", 10F);

        var header = new Panel { BackColor = Navy, Bounds = new Rectangle(0, 0, 566, 94) };
        Controls.Add(header);
        var mark = new PictureBox
        {
            Bounds = new Rectangle(23, 23, 48, 48),
            Image = Icon.ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom
        };
        header.Controls.Add(mark);
        header.Controls.Add(TextAt("游戏音频守护", 84, 19, 330, 32, 18F, Color.White, true));
        header.Controls.Add(TextAt("《绝地潜兵 2》蓝牙耳机监测", 85, 55, 355, 22, 10F,
            Color.FromArgb(191, 215, 239), false));

        Controls.Add(TextAt("蓝牙耳机", 24, 114, 200, 21, 10F, Ink, true));
        headsets = new ComboBox
        {
            Bounds = new Rectangle(24, 141, 418, 34),
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "选择已配对的立体声蓝牙耳机"
        };
        headsets.SelectedIndexChanged += delegate { HeadsetChanged(); };
        Controls.Add(headsets);
        refresh = ButtonAt("刷新", 455, 140, 87, 32, Color.White, Ink);
        refresh.Click += delegate { RefreshDevices(); };
        Controls.Add(refresh);

        var card = new Panel { BackColor = Color.White, Bounds = new Rectangle(24, 190, 518, 132) };
        Controls.Add(card);
        card.Controls.Add(TextAt("监测", 16, 13, 84, 22, 10F, Muted, false));
        card.Controls.Add(TextAt("游戏", 16, 41, 84, 22, 10F, Muted, false));
        card.Controls.Add(TextAt("耳机", 16, 69, 84, 22, 10F, Muted, false));
        state = TextAt("未启动", 96, 13, 404, 22, 10F, Ink, true);
        game = TextAt("等待检查", 96, 41, 404, 22, 10F, Ink, false);
        headsetState = TextAt("等待检查", 96, 69, 404, 22, 10F, Ink, false);
        message = TextAt("选择耳机后即可启动监测。", 16, 100, 488, 22, 9F, Muted, false);
        message.AutoEllipsis = true;
        card.Controls.AddRange(new Control[] { state, game, headsetState, message });

        logon = new CheckBox
        {
            Bounds = new Rectangle(25, 347, 315, 25),
            Text = "登录 Windows 时自动启动监测",
            ForeColor = Ink
        };
        logon.CheckedChanged += delegate { ChangeLogonSetting(); };
        Controls.Add(logon);
        monitor = ButtonAt("启动监测", 386, 341, 156, 38, Blue, Color.White);
        monitor.Click += delegate
        {
            try { SetMonitoring(!monitoring); }
            catch (Exception error) { ShowDetails("无法启动监测", error); }
        };
        Controls.Add(monitor);
        Controls.Add(TextAt("关闭窗口后可在任务栏托盘查看监测状态。", 25, 393, 511, 20, 9F, Muted, false));

        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("打开游戏音频守护", null, delegate { BringBack(); });
        trayMenu.Items.Add("退出软件", null, delegate { RequestExit(); });
        tray = new NotifyIcon { Icon = Icon, Text = "游戏音频守护", ContextMenuStrip = trayMenu };
        tray.DoubleClick += delegate { BringBack(); };
        timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += delegate { Tick(); };
        Shown += delegate { InitializeWindow(); };
    }

    private void InitializeWindow()
    {
        RefreshDevices();
        UpdateLogonCheckbox();
        if (background && Selected != null)
        {
            SetMonitoring(true, false);
            Hide();
        }
        Tick();
        timer.Start();
#if INTERNAL_TEST
        if (preview != null)
        {
            using (var snapshot = new Bitmap(Width, Height))
            {
                DrawToBitmap(snapshot, new Rectangle(0, 0, Width, Height));
                snapshot.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
            }
            RequestExit();
        }
#endif
    }

    private HeadsetChoice Selected { get { return headsets.SelectedItem as HeadsetChoice; } }

    private void RefreshDevices()
    {
        if (monitoring)
            return;
        try
        {
            List<HeadsetChoice> devices = Headset.FindPairedAudio();
            loading = true;
            try
            {
                headsets.Items.Clear();
                if (preferred != null && !devices.Exists(item => item.Address == preferred.Address))
                    devices.Add(preferred);
                foreach (HeadsetChoice item in devices)
                {
                    int index = headsets.Items.Add(item);
                    if (preferred != null && item.Address == preferred.Address)
                        headsets.SelectedIndex = index;
                }
                if (headsets.SelectedIndex < 0 && devices.Count == 1)
                    headsets.SelectedIndex = 0;
            }
            finally { loading = false; }

            if (devices.Count == 0)
                message.Text = "请在 Windows 蓝牙设置中连接耳机后刷新。";
            HeadsetChanged();
        }
        catch (Exception error) { ShowDetails("读取耳机列表失败", error); }
    }

    private void HeadsetChanged()
    {
        if (loading)
            return;
        HeadsetChoice selection = Selected;
        if (selection != null)
            preferred = selection;
        UpdateControls();
        ReadHeadsetStatus();
    }

    private void ReadHeadsetStatus()
    {
        HeadsetChoice selection = Selected;
        if (selection == null)
        {
            headsetState.Text = "请选择蓝牙耳机";
            return;
        }
        try
        {
            using (Headset headset = Headset.Find(selection.Address))
            {
                if (headset == null)
                {
                    headsetState.Text = "暂时找不到这副耳机";
                    return;
                }
                bool enabled = headset.IsHandsfreeEnabled();
                string connection = headset.IsConnected() ? "已连接" : "等待连接";
                headsetState.Text = connection + " · 免提电话服务" + (enabled ? "已开启" : "已关闭");
            }
        }
        catch (Exception error)
        {
            headsetState.Text = "服务状态读取失败";
            message.Text = error.Message;
        }
    }

    private void SetMonitoring(bool enable, bool remember = true)
    {
        if (busy || (enable && Selected == null))
            return;
        if (enable && remember)
            UserSettings.SaveHeadset(Selected);
        monitoring = enable;
        handled = false;
        tray.Visible = enable;
        message.Text = enable ? "等待游戏启动。" : "已停止监测。";
        UpdateControls();
        if (enable)
            Tick();
    }

    private void Tick()
    {
        if (showSignal.WaitOne(0))
            BringBack();

        bool gameRunning = GameRunning();
        bool gameEnded = gameWasRunning && !gameRunning;
        gameWasRunning = gameRunning;
        game.Text = gameRunning ? "《绝地潜兵 2》运行中" : "《绝地潜兵 2》未运行";
        if (!monitoring || busy)
            return;
        if (!gameRunning)
        {
            if (handled || gameEnded)
                message.Text = "游戏已退出，等待下次启动。";
            handled = false;
            return;
        }
        if (handled)
            return;

        ulong address = Selected.Address;
        busy = true;
        UpdateControls();
        ThreadPool.QueueUserWorkItem(delegate
        {
            string result;
            try
            {
                using (Headset headset = Headset.Find(address))
                    result = headset == null ? null : MonitorWorkflow.Apply(headset,
                        detail => BeginInvoke(new Action(() => message.Text = detail)));
            }
            catch (Exception error) { result = "处理失败：" + error.Message; }
            BeginInvoke(new Action(delegate
            {
                busy = false;
                handled = result != null;
                message.Text = !GameRunning() ? "游戏已退出，等待下次启动。"
                    : result ?? "正在等待耳机连接。";
                if (exiting)
                {
                    Close();
                    return;
                }
                ReadHeadsetStatus();
                UpdateControls();
            }));
        });
    }

    private static bool GameRunning()
    {
        Process[] games = Process.GetProcessesByName("helldivers2");
        foreach (Process process in games)
            process.Dispose();
        return games.Length != 0;
    }

    private void UpdateLogonCheckbox()
    {
        loading = true;
        try
        {
            logon.Checked = LogonStartup.IsEnabled();
            startupAvailable = true;
        }
        catch (Exception error)
        {
            startupAvailable = false;
            message.Text = "读取自启动状态失败：" + error.Message;
        }
        finally
        {
            loading = false;
            UpdateControls();
        }
    }

    private void ChangeLogonSetting()
    {
        if (loading)
            return;
        try
        {
            if (logon.Checked)
            {
                if (Selected == null)
                    throw new InvalidOperationException("请先选择耳机。");
                UserSettings.SaveHeadset(Selected);
            }
            LogonStartup.SetEnabled(logon.Checked);
            message.Text = logon.Checked ? "已启用登录自启动。" : "已关闭登录自启动。";
        }
        catch (Exception error)
        {
            UpdateLogonCheckbox();
            ShowDetails("无法更改登录自启动", error);
        }
    }

    private void UpdateControls()
    {
        headsets.Enabled = !monitoring;
        refresh.Enabled = !monitoring;
        monitor.Enabled = !busy && Selected != null;
        monitor.Text = monitoring ? "停止监测" : "启动监测";
        monitor.BackColor = monitor.Enabled ? (monitoring ? Navy : Blue) : Color.FromArgb(224, 232, 244);
        logon.Enabled = startupAvailable && !busy && (Selected != null || logon.Checked);
        state.Text = busy ? "正在检查" : monitoring ? "后台监测中" : "未启动";
        state.ForeColor = monitoring ? Color.FromArgb(0, 115, 85) : Ink;
    }

    private void BringBack()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void RequestExit()
    {
        exiting = true;
        if (busy)
            Hide();
        else
            Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !exiting && monitoring)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ShowDetails(string title, Exception error)
    {
        message.Text = title + "：" + error.Message;
        MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static Label TextAt(string text, int x, int y, int width, int height, float size,
        Color color, bool strong)
    {
        return new Label
        {
            Text = text,
            Bounds = new Rectangle(x, y, width, height),
            Font = new Font("Microsoft YaHei UI", size, strong ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static Button ButtonAt(string text, int x, int y, int width, int height, Color bg, Color fg)
    {
        var button = new Button
        {
            Text = text,
            Bounds = new Rectangle(x, y, width, height),
            BackColor = bg,
            ForeColor = fg,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(213, 223, 238);
        button.FlatAppearance.BorderSize = bg == Color.White ? 1 : 0;
        return button;
    }
}
