using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed class GuardApp
{
    private readonly Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    private readonly GuardEngine engine;
    private readonly EventWaitHandle show;
    private readonly System.Drawing.Icon icon;
    private HeadsetChoice selected = UserSettings.LoadHeadset();
    private GuardWindow view;

    internal GuardApp(GuardEngine engine, EventWaitHandle show)
    {
        this.engine = engine;
        this.show = show;
        icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs error)
        {
            RunLog.Write("界面异常，后台监测仍运行：" + error.Exception.Message);
            error.Handled = true;
            GuardWindow failed = view;
            view = null;
            try { if (failed != null) failed.Dispose(); }
            catch (Exception disposeError) { RunLog.Write(disposeError.Message); }
        };
    }

    internal int Run(bool background
#if INTERNAL_TEST
        , string trayCheckPath = null
#endif
    )
    {
        using (icon)
        using (var menu = new Forms.ContextMenuStrip())
        using (var tray = new Forms.NotifyIcon())
        {
            var open = menu.Items.Add("打开游戏音频守护", null, (s, e) => Open());
            open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
            var toggle = menu.Items.Add("启用监测", null, (s, e) => ToggleFromTray());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出软件", null, (s, e) => ExitWhenIdle());
            menu.Opening += delegate
            {
                GuardSnapshot snapshot = engine.Read();
                toggle.Enabled = !snapshot.Busy;
                toggle.Text = snapshot.Monitoring ? "暂停监测" : "启用监测";
            };
            tray.Icon = icon;
            tray.Text = "游戏音频守护";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) Open();
            };
            tray.Visible = true;
            RegisteredWaitHandle activation = ThreadPool.RegisterWaitForSingleObject(show,
                (s, timedOut) => app.Dispatcher.BeginInvoke(new Action(Open)), null, Timeout.Infinite, false);
            try
            {
                if (background && !SetMonitor(true))
                    RunLog.Write("登录启动成功，请从托盘打开窗口选择有效的蓝牙耳机。");
                engine.BeginPolling();
                if (!background) Open();
#if INTERNAL_TEST
                if (trayCheckPath != null)
                    app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                        new Action(() => CheckTrayClick(tray, trayCheckPath)));
#endif
                return app.Run();
            }
            finally
            {
                activation.Unregister(null);
                if (view != null) view.Dispose();
            }
        }
    }

    private void Open()
    {
        if (view == null)
        {
            view = new GuardWindow(engine, selected, icon, SetMonitor,
                value => { UserSettings.SaveHeadset(value); selected = value; });
        }
        view.Show();
    }

    private bool SetMonitor(bool enabled)
    {
        if (enabled && (selected == null || Headset.IsFindMyAlias(selected.Name)))
            return false;
        return engine.SetMonitoring(enabled, selected == null ? 0 : selected.Address);
    }

    private void ToggleFromTray()
    {
        if (!SetMonitor(!engine.Read().Monitoring))
            Open();
    }

    private void ExitWhenIdle()
    {
        if (engine.SetMonitoring(false, 0))
        {
            if (view != null) view.Dispose();
            view = null;
            app.Shutdown();
            return;
        }
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        wait.Tick += delegate
        {
            if (!engine.Read().Busy) { wait.Stop(); ExitWhenIdle(); }
        };
        wait.Start();
    }

#if INTERNAL_TEST
    internal static int RunTrayCheck(string path)
    {
        RunLog.SuppressWrites = true;
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var engine = new GuardEngine(() => false, (address, notify) =>
        {
            throw new InvalidOperationException("Tray check must not run the audio workflow.");
        }))
            return new GuardApp(engine, signal).Run(false, path);
    }

    private void CheckTrayClick(Forms.NotifyIcon tray, string path)
    {
        try
        {
            GuardWindow original = view;
            if (original == null || !original.IsVisibleForCheck)
                throw new InvalidOperationException("The main window did not open.");
            original.CloseForCheck();
            if (original.IsVisibleForCheck || !tray.Visible)
                throw new InvalidOperationException("Closing did not hide the main window to the tray.");

            // Dispatch the shell's left-button notification to the actual NotifyIcon HWND.
            var field = typeof(Forms.NotifyIcon).GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
            var native = (Forms.NativeWindow)field.GetValue(tray);
            const uint trayMouseMessage = 0x800;
            SendMessage(native.Handle, trayMouseMessage, IntPtr.Zero, new IntPtr(0x201));
            SendMessage(native.Handle, trayMouseMessage, IntPtr.Zero, new IntPtr(0x202));
            if (view != original || !original.IsVisibleForCheck)
                throw new InvalidOperationException("One tray left click did not restore the same window.");

            File.WriteAllText(path, "PASS: close hides the main window; one NotifyIcon left click restores the same window.");
            app.Shutdown(0);
        }
        catch (Exception error)
        {
            File.WriteAllText(path, error.ToString());
            app.Shutdown(1);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    internal static int RunQualityCheck(string mode, string path)
    {
        RunLog.SuppressWrites = true;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using (GuardEngine backend = GuardEngine.Create())
        using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
        using (var view = new GuardWindow(backend, UserSettings.LoadHeadset(), icon, enabled => false,
            choice => { throw new InvalidOperationException("QA does not write device settings."); },
            mode == "dark" ? 2 : 1))
        {
            backend.BeginPolling();
            view.PrepareQualityWindow();
            view.Show();
            var capture = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            capture.Tick += delegate
            {
                capture.Stop();
                try { view.CaptureForQualityCheck(path); app.Shutdown(0); }
                catch (Exception e) { File.WriteAllText(path + ".error", e.ToString()); app.Shutdown(1); }
            };
            capture.Start();
            return app.Run();
        }
    }
#endif
}

internal sealed class GuardWindow : IDisposable
{
    private readonly Window window;
    private readonly GuardEngine engine;
    private readonly Func<bool, bool> setMonitor;
    private readonly Action<HeadsetChoice> save;
    private readonly ComboBox picker, themePicker;
    private readonly ToggleButton monitorSwitch, startupSwitch;
    private readonly Button refreshButton;
    private readonly DispatcherTimer timer;
    private readonly TextBlock monitorStatus, gameStatus, taskStatus, lastResult, linkStatus, handsfreeStatus;
    private HeadsetChoice chosen;
    private bool updating, loading, reading, closing, startupAvailable;
    private bool? startup;
    private DateTime refreshStatusAt;
    private int mode;
    private string deviceNotice;
    private bool deviceAvailable;

    internal GuardWindow(GuardEngine engine, HeadsetChoice chosen, System.Drawing.Icon icon,
        Func<bool, bool> setMonitor, Action<HeadsetChoice> save, int? overrideTheme = null)
    {
        this.engine = engine;
        this.chosen = chosen;
        this.setMonitor = setMonitor;
        this.save = save;
        mode = overrideTheme ?? UserSettings.ReadTheme();
        using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
            window = (Window)XamlReader.Load(xaml);

        window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.SourceInitialized += delegate { UpdateTheme(); };
        window.Closing += OnClosing;
        SystemParameters.StaticPropertyChanged += SystemThemeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += UserPreferenceChanged;

        picker = Find<ComboBox>("HeadsetPicker");
        themePicker = Find<ComboBox>("ThemePicker");
        monitorSwitch = Find<ToggleButton>("MonitorSwitch");
        startupSwitch = Find<ToggleButton>("StartupSwitch");
        refreshButton = Find<Button>("RefreshButton");
        monitorStatus = Find<TextBlock>("MonitorStatus");
        gameStatus = Find<TextBlock>("GameStatus");
        taskStatus = Find<TextBlock>("TaskStatus");
        lastResult = Find<TextBlock>("LastResult");
        linkStatus = Find<TextBlock>("LinkStatus");
        handsfreeStatus = Find<TextBlock>("HandsfreeStatus");
        Find<TextBlock>("VersionText").Text = "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        themePicker.SelectedIndex = mode;
        themePicker.SelectionChanged += delegate
        {
            if (themePicker.SelectedIndex < 0) return;
            try
            {
                mode = themePicker.SelectedIndex;
                if (!overrideTheme.HasValue) UserSettings.SaveTheme(mode);
                UpdateTheme();
            }
            catch (Exception error) { Error("无法保存外观", error); }
        };
        picker.SelectionChanged += delegate { OnSelection(); };
        monitorSwitch.Click += delegate { setMonitor(monitorSwitch.IsChecked == true); Present(); };
        startupSwitch.Click += delegate { SetStartup(); };
        refreshButton.Click += delegate { RefreshDevices(); };
        Find<Button>("LogsButton").Click += delegate { ShowLog(); };
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += delegate { Present(); ReadDevice(); };
        UpdateTheme();
    }

    internal void Show()
    {
        if (!window.IsVisible)
        {
            Present();
            window.Show();
            RefreshDevices();
            ReadStartup();
            timer.Start();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private T Find<T>(string name) where T : class { return (T)window.FindName(name); }

    private void OnClosing(object sender, CancelEventArgs args)
    {
        if (closing) return;
        args.Cancel = true;
        timer.Stop();
        window.Hide();
    }

    private void RefreshDevices()
    {
        if (loading) return;
        loading = true;
        Present();
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<HeadsetChoice> devices = null;
            string failure = null;
            try { devices = Headset.FindPairedAudio(); }
            catch (Exception error) { failure = error.Message; }
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (closing) return;
                loading = false;
                if (devices != null)
                {
                    updating = true;
                    picker.ItemsSource = devices.Select(d => new DeviceRow(d,
                        devices.Count(other => string.Equals(other.Name, d.Name, StringComparison.CurrentCultureIgnoreCase)) > 1))
                        .ToArray();
                    MatchChoice();
                    updating = false;
                }
                deviceNotice = failure == null ? UnavailableMessage(devices.Count) : "读取设备失败：" + failure;
                refreshStatusAt = DateTime.MinValue;
                Present();
                ReadDevice();
            }));
        });
    }

    private void MatchChoice()
    {
        DeviceRow row = chosen == null ? null : picker.Items.Cast<DeviceRow>().FirstOrDefault(d => d.Choice.Address == chosen.Address);
        picker.SelectedItem = row;
        deviceAvailable = row != null;
    }

    private string UnavailableMessage(int deviceCount)
    {
        if (chosen != null && !deviceAvailable)
            return chosen.Name + " · 已保存，当前不可用";
        if (chosen == null)
            return deviceCount == 0 ? "请连接蓝牙立体声耳机后刷新" : "选择要守护的耳机";
        return null;
    }

    private void OnSelection()
    {
        var row = picker.SelectedItem as DeviceRow;
        if (updating || row == null || (chosen != null && chosen.Address == row.Choice.Address)) return;
        if (chosen != null && MessageBox.Show(window,
            "将守护设备从「" + chosen.Name + "」切换到「" + row.Choice.Name + "」？",
            "切换蓝牙耳机", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            updating = true;
            MatchChoice();
            updating = false;
            return;
        }
        try
        {
            save(row.Choice);
            chosen = row.Choice;
            deviceAvailable = true;
            deviceNotice = null;
            refreshStatusAt = DateTime.MinValue;
            linkStatus.Text = "正在读取";
            handsfreeStatus.Text = "正在读取";
            ReadDevice();
        }
        catch (Exception error)
        {
            updating = true;
            MatchChoice();
            updating = false;
            Error("无法保存耳机", error);
        }
        Present();
    }

    private void ReadDevice()
    {
        if (closing || reading || chosen == null || !deviceAvailable ||
            DateTime.UtcNow < refreshStatusAt || engine.Read().Busy) return;
        reading = true;
        ulong address = chosen.Address;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string link = "等待连接";
            string service = "无法读取";
            try
            {
                using (Headset headset = Headset.Find(address))
                {
                    if (headset != null)
                    {
                        link = headset.IsConnected() ? "已连接" : "未连接";
                        service = headset.IsHandsfreeEnabled() ? "已开启" : "已关闭";
                    }
                }
            }
            catch (Exception error) { RunLog.Write("读取耳机状态失败：" + error.Message); }
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (closing) return;
                reading = false;
                if (chosen == null || chosen.Address != address || !deviceAvailable) return;
                refreshStatusAt = DateTime.UtcNow.AddSeconds(5);
                linkStatus.Text = link;
                handsfreeStatus.Text = service;
            }));
        });
    }

    private void Present()
    {
        GuardSnapshot state = engine.Read();
        monitorSwitch.IsChecked = state.Monitoring;
        monitorSwitch.IsEnabled = !state.Busy && (state.Monitoring || deviceAvailable);
        monitorStatus.Text = state.Monitoring ? "后台监测已启用" : "后台监测已暂停";
        picker.IsEnabled = !state.Monitoring && !state.Busy && !loading && picker.HasItems;
        refreshButton.IsEnabled = !state.Busy && !loading;
        startupSwitch.IsChecked = startup == true;
        startupSwitch.IsEnabled = startupAvailable && !state.Busy && (deviceAvailable || startup == true);
        gameStatus.Text = state.GameRunning ? "运行中" : "未运行";
        taskStatus.Text = GuardEngine.Caption(state.Stage);
        string result = state.ResultTime.HasValue ? "最近一次 " + state.ResultTime.Value.ToString("MM-dd HH:mm") +
            "  " + state.Result : "暂无处理记录";
        if (lastResult.Text != result)
        {
            lastResult.Text = result;
            refreshStatusAt = DateTime.MinValue;
        }
        if (!deviceAvailable)
        {
            linkStatus.Text = deviceNotice ?? (loading ? "正在查找耳机" : "等待选择");
            handsfreeStatus.Text = "—";
        }
    }

    private void ReadStartup()
    {
        try { startup = LogonStartup.IsEnabled(); startupAvailable = true; }
        catch (Exception error)
        {
            RunLog.Write("读取自启动失败：" + error.Message);
            startupAvailable = false;
            startupSwitch.ToolTip = "暂时无法读取开机自启动设置";
        }
        Present();
    }

    private void SetStartup()
    {
        try
        {
            bool enabled = startupSwitch.IsChecked == true;
            LogonStartup.SetEnabled(enabled);
            RunLog.Write(enabled ? "已启用登录自启动。" : "已关闭登录自启动。");
        }
        catch (Exception error) { Error("无法更改登录自启动", error); }
        ReadStartup();
    }

    private void ShowLog()
    {
        try
        {
            var body = new TextBox
            {
                Text = RunLog.Read(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16), Padding = new Thickness(10),
                FontFamily = window.FontFamily, FontSize = 13,
                Background = (Brush)window.Resources["Card"], Foreground = (Brush)window.Resources["Ink"],
                BorderBrush = (Brush)window.Resources["Stroke"],
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            var log = new Window { Title = "运行日志", Owner = window, Content = body, Width = 526,
                Height = 400, Background = (Brush)window.Resources["SolidSurface"], Icon = window.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            log.SourceInitialized += delegate { FluentTheme.NativeFrame(log, FluentTheme.Dark(mode), false); };
            log.Loaded += delegate { body.ScrollToEnd(); };
            log.ShowDialog();
        }
        catch (Exception error) { Error("无法读取运行日志", error); }
    }

    private void SystemThemeChanged(object sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == "WindowGlassColor" || args.PropertyName == "HighContrast")
            window.Dispatcher.BeginInvoke(new Action(UpdateTheme));
    }

    private void UserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
    {
        if (args.Category == Microsoft.Win32.UserPreferenceCategory.General ||
            args.Category == Microsoft.Win32.UserPreferenceCategory.Color ||
            args.Category == Microsoft.Win32.UserPreferenceCategory.VisualStyle)
            window.Dispatcher.BeginInvoke(new Action(UpdateTheme));
    }

    private void UpdateTheme() { if (!closing) FluentTheme.Apply(window, mode); }

    private void Error(string title, Exception error)
    {
        RunLog.Write(title + "：" + error.Message);
        MessageBox.Show(window, error.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        timer.Stop();
        SystemParameters.StaticPropertyChanged -= SystemThemeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
        window.Close();
    }

    private sealed class DeviceRow
    {
        internal readonly HeadsetChoice Choice;
        private readonly bool duplicate;
        internal DeviceRow(HeadsetChoice choice, bool duplicate) { Choice = choice; this.duplicate = duplicate; }
        public override string ToString()
        {
            return duplicate ? Choice.Name + "  ·  " + (Choice.Address & 0xFFFF).ToString("X4") : Choice.Name;
        }
    }

#if INTERNAL_TEST
    internal bool IsVisibleForCheck { get { return window.IsVisible; } }
    internal void CloseForCheck() { window.Close(); }

    internal void PrepareQualityWindow()
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 35;
        window.Top = 36;
        window.Topmost = true;
    }

    internal void CaptureForQualityCheck(string path)
    {
        if (loading) throw new InvalidOperationException("设备列表尚未完成读取。");
        var hwnd = new WindowInteropHelper(window).Handle;
        window.Topmost = true;
        window.Activate();
        FluentTheme.FlushComposition();
        QualityCapture.SaveWindow(hwnd, path);
        FrameworkElement surface = (FrameworkElement)window.Content;
        QualityCapture.SaveScaled(surface, (Brush)window.Resources["SolidSurface"], path + ".200.png", 192);
        File.WriteAllText(path + ".txt", "设备数量=" + picker.Items.Count +
            "; 已选=" + (chosen == null ? "无" : chosen.Name) + "; 窗口DIP宽度=" + window.ActualWidth +
            "; 免提=" + handsfreeStatus.Text + "; DWM背景=" + FluentTheme.Backdrop(hwnd) +
            "; 窗口 DPI=" + QualityCapture.GetDpiForWindow(hwnd));

        int themeBefore = themePicker.SelectedIndex;
        Brush before = (Brush)window.Resources["Ink"];
        themePicker.SelectedIndex = mode == 2 ? 1 : 2;
        if (((SolidColorBrush)before).Color == ((SolidColorBrush)window.Resources["Ink"]).Color)
            throw new InvalidOperationException("Switching the theme did not update the live window.");
        themePicker.SelectedIndex = themeBefore;
        if (picker.IsEnabled)
        {
            picker.IsDropDownOpen = true;
            picker.UpdateLayout();
            var popup = (Popup)picker.Template.FindName("PART_Popup", picker);
            if (popup == null || !popup.IsOpen) throw new InvalidOperationException("Device picker popup did not open.");
            picker.IsDropDownOpen = false;
        }
        window.Close();
        if (window.IsVisible) throw new InvalidOperationException("Closing the window did not hide it.");
        Show();
        if (!window.IsVisible) throw new InvalidOperationException("The window did not reopen.");
        File.AppendAllText(path + ".txt", Environment.NewLine + "通过：实时主题切换、设备下拉菜单、关闭隐藏和重新打开。");
    }
#endif
}
