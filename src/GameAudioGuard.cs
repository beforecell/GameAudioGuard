using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("游戏音频守护")]
[assembly: AssemblyDescription("《绝地潜兵 2》蓝牙耳机监测")]
[assembly: AssemblyProduct("游戏音频守护")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

internal static class GameAudioGuard
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool background = args.Length == 1 && args[0] == "--background";
        string preview = null;
#if INTERNAL_TEST
        if (args.Length == 2 && args[0] == "--render-preview")
            preview = args[1];
#endif
        if (args.Length != 0 && !background && preview == null)
            return 2;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool first;
        using (var instance = new Mutex(true, @"Local\GameAudioGuard.Monitor", out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GameAudioGuard.Show"))
        {
            if (!first)
            {
                if (!background && preview == null)
                    show.Set();
                return 0;
            }

            using (var window = new AudioGuardWindow(show, background, preview))
                Application.Run(window);
        }
        return 0;
    }
}

internal static class MonitorWorkflow
{
    internal static string Apply(IHeadset headset, Action<string> notify)
    {
        if (!headset.IsHandsfreeEnabled())
            return "免提电话服务已关闭，本次跳过断连。";
        if (!headset.IsConnected())
            return null;

        headset.VerifyAudioControls();
        if (!headset.DisableHandsfree())
            return "免提电话服务已关闭，本次跳过断连。";

        notify("免提电话服务已关闭，正在断开耳机…");
        headset.DisconnectAudio();
        notify("已确认断开，正在连接立体声音频…");
        headset.ConnectAudio();
        return "已关闭免提电话服务，立体声音频已重新连接。";
    }
}

internal static class UserSettings
{
    private const string Key = @"Software\GameAudioGuard";

    internal static HeadsetChoice LoadHeadset()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key))
        {
            if (key == null)
                return null;
            ulong address;
            if (!ulong.TryParse(key.GetValue("Address") as string, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out address) || address == 0 || address > 0xFFFFFFFFFFFF)
                return null;
            return new HeadsetChoice(address, key.GetValue("Name", "上次选中的耳机") as string);
        }
    }

    internal static void SaveHeadset(HeadsetChoice headset)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
        {
            key.SetValue("Address", headset.Address.ToString("X12", CultureInfo.InvariantCulture));
            key.SetValue("Name", headset.Name);
        }
    }
}

internal static class LogonStartup
{
    private const uint RegisterOrUpdate = 6;
    private const int InteractiveUser = 3;
    private const int Highest = 1;
    private const int IgnoreNewInstance = 2;
    private const int LogonTrigger = 9;
    private const int ExecutableAction = 0;
    private const int NotFound = unchecked((int)0x80070002);
    private static readonly string UserSid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
    private static readonly string TaskName = "Game Audio Guard " + UserSid;
    private static readonly string InstallFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Game Audio Guard");
    private static readonly string InstallExe = Path.Combine(InstallFolder, "GameAudioGuard.exe");

    private static dynamic Connect()
    {
        Type type = Type.GetTypeFromProgID("Schedule.Service", true);
        dynamic scheduler = Activator.CreateInstance(type);
        scheduler.Connect();
        return scheduler;
    }

    internal static bool IsEnabled()
    {
        dynamic scheduler = Connect();
        dynamic root = scheduler.GetFolder("\\");
        try
        {
            dynamic registered = root.GetTask(TaskName);
            return (bool)registered.Enabled;
        }
        catch (FileNotFoundException) { return false; }
        catch (COMException error)
        {
            if (error.ErrorCode != NotFound)
                throw;
            return false;
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        dynamic scheduler = Connect();
        dynamic root = scheduler.GetFolder("\\");
        if (!enabled)
        {
            try { root.DeleteTask(TaskName, 0); }
            catch (FileNotFoundException) { }
            catch (COMException error)
            {
                if (error.ErrorCode != NotFound)
                    throw;
            }
            return;
        }

        InstallForLogon();
        root.RegisterTaskDefinition(TaskName, BuildDefinition(scheduler), RegisterOrUpdate,
            UserSid, null, InteractiveUser, null);
    }

    private static dynamic BuildDefinition(dynamic scheduler)
    {
        dynamic task = scheduler.NewTask(0);
        task.RegistrationInfo.Description = "登录时监测游戏与所选蓝牙耳机。";
        task.Principal.UserId = UserSid;
        task.Principal.LogonType = InteractiveUser;
        task.Principal.RunLevel = Highest;
        task.Settings.ExecutionTimeLimit = "PT0S";
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.MultipleInstances = IgnoreNewInstance;
        task.Settings.RestartCount = 3;
        task.Settings.RestartInterval = "PT1M";
        dynamic trigger = task.Triggers.Create(LogonTrigger);
        trigger.UserId = UserSid;
        dynamic action = task.Actions.Create(ExecutableAction);
        action.Path = InstallExe;
        action.Arguments = "--background";
        action.WorkingDirectory = InstallFolder;
        return task;
    }

#if INTERNAL_TEST
    internal static void ValidateDefinition()
    {
        const int taskValidateOnly = 1;
        dynamic scheduler = Connect();
        dynamic root = scheduler.GetFolder("\\");
        root.RegisterTaskDefinition(TaskName, BuildDefinition(scheduler), taskValidateOnly,
            UserSid, null, InteractiveUser, null);
    }
#endif

    private static void InstallForLogon()
    {
        DirectoryInfo folder = Directory.CreateDirectory(InstallFolder);
        if ((folder.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("安装目录是重解析点，无法设置自启动。");

        string source = Path.GetFullPath(Application.ExecutablePath);
        if (string.Equals(source, InstallExe, StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(InstallExe))
        {
            if ((File.GetAttributes(InstallExe) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("现有安装文件是重解析点。");
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] oldHash, newHash;
                using (FileStream stream = File.OpenRead(InstallExe))
                    oldHash = sha.ComputeHash(stream);
                using (FileStream stream = File.OpenRead(source))
                    newHash = sha.ComputeHash(stream);
                if (Convert.ToBase64String(oldHash) != Convert.ToBase64String(newHash))
                    throw new InvalidOperationException("安装目录已有不同版本，请先退出已安装的版本并移除旧安装文件。");
            }
            return;
        }
        File.Copy(source, InstallExe);
    }
}
