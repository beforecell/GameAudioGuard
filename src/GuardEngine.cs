using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

internal enum GuardStage
{
    Paused, Waiting, Checking, WaitingForHeadset, Disabling, Disconnecting,
    Reconnecting, Skipped, Completed, Failed
}

internal sealed class GuardSnapshot
{
    internal bool Monitoring, Busy, GameRunning;
    internal GuardStage Stage;
    internal string Result;
    internal DateTime? ResultTime;
}

internal static class MonitorWorkflow
{
    internal static string Apply(IHeadset headset, Action<GuardStage> notify)
    {
        if (!headset.IsHandsfreeEnabled())
            return "免提服务已关闭，无需处理。";
        if (!headset.IsConnected())
            return null;

        headset.VerifyAudioControls();
        notify(GuardStage.Disabling);
        if (!headset.DisableHandsfree())
            return "免提服务已关闭，无需处理。";

        notify(GuardStage.Disconnecting);
        headset.DisconnectAudio();
        notify(GuardStage.Reconnecting);
        headset.ConnectAudio();
        return "已关闭免提服务，立体声音频已重新连接。";
    }
}

internal sealed class GuardEngine : IDisposable
{
    private readonly object gate = new object();
    private readonly GuardSnapshot state = new GuardSnapshot { Stage = GuardStage.Paused };
    private readonly Func<bool> gameIsRunning;
    private readonly Func<ulong, Action<GuardStage>, string> apply;
    private readonly Timer timer;
    private bool handled, disposed;
    private ulong address;

    internal GuardEngine(Func<bool> gameIsRunning, Func<ulong, Action<GuardStage>, string> apply)
    {
        this.gameIsRunning = gameIsRunning;
        this.apply = apply;
        timer = new Timer(PollOnTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal static GuardEngine Create()
    {
        return new GuardEngine(GameRunning, delegate(ulong target, Action<GuardStage> progress)
        {
            using (Headset headset = Headset.Find(target))
                return headset == null ? null : MonitorWorkflow.Apply(headset, progress);
        });
    }

    internal void BeginPolling() { timer.Change(0, Timeout.Infinite); }

    internal bool SetMonitoring(bool enabled, ulong target)
    {
        lock (gate)
        {
            if (state.Busy || disposed)
                return false;
            if (enabled != state.Monitoring || (enabled && address != target))
            {
                address = target;
                state.Monitoring = enabled;
                handled = false;
                state.Stage = enabled ? GuardStage.Waiting : GuardStage.Paused;
                RunLog.Write(enabled ? "已启用后台监测。" : "已暂停后台监测。");
            }
            return true;
        }
    }

    internal GuardSnapshot Read()
    {
        lock (gate)
            return new GuardSnapshot
            {
                Monitoring = state.Monitoring, Busy = state.Busy, GameRunning = state.GameRunning,
                Stage = state.Stage, Result = state.Result, ResultTime = state.ResultTime
            };
    }

    private void PollOnTimer(object ignored)
    {
        try { PollOnce(); }
        catch (Exception error) { RunLog.Write("监测检查失败：" + error.Message); }
        finally
        {
            lock (gate)
                if (!disposed) timer.Change(1500, Timeout.Infinite);
        }
    }

    internal void PollOnce()
    {
        bool running = gameIsRunning();
        ulong target;
        lock (gate)
        {
            if (disposed) return;
            if (state.Monitoring && running != state.GameRunning)
                RunLog.Write(running ? "检测到《绝地潜兵 2》启动。" : "游戏已退出，等待下次启动。");
            state.GameRunning = running;
            if (!state.Monitoring || state.Busy) return;
            if (!running)
            {
                handled = false;
                state.Stage = GuardStage.Waiting;
                return;
            }
            if (handled) return;
            target = address;
            state.Stage = GuardStage.Checking;
            state.Busy = true;
        }

        GuardStage outcome = GuardStage.WaitingForHeadset;
        string result;
        bool reconnected = false;
        try
        {
            result = apply(target, delegate(GuardStage stage)
            {
                lock (gate) state.Stage = stage;
                if (stage == GuardStage.Reconnecting) reconnected = true;
                RunLog.Write(Caption(stage));
            });
            if (result != null)
                outcome = reconnected ? GuardStage.Completed : GuardStage.Skipped;
        }
        catch (Exception error)
        {
            result = "操作失败：" + error.Message;
            outcome = GuardStage.Failed;
        }

        lock (gate)
        {
            state.Busy = false;
            state.Stage = outcome;
            handled = result != null;
            if (handled)
            {
                state.Result = result;
                state.ResultTime = DateTime.Now;
                RunLog.Write(result);
            }
        }
    }

    internal static string Caption(GuardStage stage)
    {
        switch (stage)
        {
            case GuardStage.Waiting: return "等待游戏启动";
            case GuardStage.Checking: return "正在检查免提电话服务";
            case GuardStage.WaitingForHeadset: return "等待耳机连接";
            case GuardStage.Disabling: return "正在关闭免提电话服务";
            case GuardStage.Disconnecting: return "正在断开耳机";
            case GuardStage.Reconnecting: return "正在重新连接耳机";
            case GuardStage.Skipped: return "免提服务已关闭，无需处理";
            case GuardStage.Completed: return "音频优化完成";
            case GuardStage.Failed: return "操作失败";
            default: return "监测已暂停";
        }
    }

    internal static bool GameRunning()
    {
        Process[] games = Process.GetProcessesByName("helldivers2");
        foreach (Process process in games) process.Dispose();
        return games.Length != 0;
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            timer.Dispose();
        }
    }
}

internal static class RunLog
{
    private static readonly object Gate = new object();
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameAudioGuard");
    private static readonly string LogPath = Path.Combine(Folder, "运行日志.txt");
#if INTERNAL_TEST
    internal static bool SuppressWrites;
#endif

    internal static void Write(string message)
    {
#if INTERNAL_TEST
        if (SuppressWrites) return;
#endif
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length >= 256 * 1024)
                    File.WriteAllText(LogPath, "", Encoding.UTF8);
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    message.Replace("\r", " ").Replace("\n", " ") + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException error) { Trace.WriteLine(error.Message); }
            catch (UnauthorizedAccessException error) { Trace.WriteLine(error.Message); }
        }
    }

    internal static string Read()
    {
        lock (Gate)
            return File.Exists(LogPath) ? File.ReadAllText(LogPath, Encoding.UTF8) : "暂无运行记录。";
    }
}
