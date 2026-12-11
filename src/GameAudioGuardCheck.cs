using System;
using System.Collections.Generic;

internal static class GameAudioGuardCheck
{
    [MTAThread]
    private static int Main(string[] args)
    {
        Verify(new FakeHeadset(), "status", true);
        Verify(new FakeHeadset { Enabled = true }, "status,connected", false);
        Verify(new FakeHeadset { Enabled = true, Connected = true, Changed = true },
            "status,connected,verify,disable,disconnect,connect", true);
        Verify(new FakeHeadset { Enabled = true, Connected = true },
            "status,connected,verify,disable", true);
        var failed = new FakeHeadset { Enabled = true, Connected = true, Changed = true, FailDisconnect = true };
        try
        {
            MonitorWorkflow.Apply(failed, delegate { });
            throw new Exception("Expected a disconnect failure.");
        }
        catch (TestDisconnectException)
        {
            Check(string.Join(",", failed.Calls) == "status,connected,verify,disable,disconnect",
                "A failed disconnect must not trigger reconnect.");
        }
        Console.WriteLine("PASS: five workflow scenarios");

        List<HeadsetChoice> devices = Headset.FindPairedAudio();
        Check(devices.Count > 0, "Expected at least one discoverable headset on this computer.");
        foreach (HeadsetChoice device in devices)
        {
            using (Headset headset = Headset.Find(device.Address))
            {
                Check(headset != null, "The dynamic headset entry is missing.");
                headset.VerifyAudioControls();
                Console.WriteLine("{0} / Connected={1} / HandsFreeEnabled={2}",
                    device.Name, headset.IsConnected(), headset.IsHandsfreeEnabled());
            }
        }
        try { Console.WriteLine("Login startup enabled: {0}", LogonStartup.IsEnabled()); }
        catch (Exception error)
        {
            Console.WriteLine("Startup check failed: {0} ({1:X8}) {2}",
                error.GetType().FullName, error.HResult, error.Message);
            return 1;
        }
#if INTERNAL_TEST
        if (args.Length == 1)
        {
            LogonStartup.ValidateDefinition();
            System.IO.File.WriteAllText(args[0], "PASS: Task Scheduler accepted the logon definition.");
        }
#endif
        return 0;
    }

    private static void Verify(FakeHeadset device, string actions, bool completed)
    {
        string result = MonitorWorkflow.Apply(device, delegate { });
        Check((result != null) == completed && string.Join(",", device.Calls) == actions,
            "Unexpected workflow: " + string.Join(",", device.Calls));
    }

    private static void Check(bool result, string reason)
    {
        if (!result)
            throw new Exception(reason);
    }

    private sealed class TestDisconnectException : Exception { }

    private sealed class FakeHeadset : IHeadset
    {
        internal bool Enabled, Connected, Changed, FailDisconnect;
        internal readonly List<string> Calls = new List<string>();

        public bool IsHandsfreeEnabled() { Calls.Add("status"); return Enabled; }
        public bool IsConnected() { Calls.Add("connected"); return Connected; }
        public void VerifyAudioControls() { Calls.Add("verify"); }
        public bool DisableHandsfree() { Calls.Add("disable"); return Changed; }
        public void DisconnectAudio()
        {
            Calls.Add("disconnect");
            if (FailDisconnect)
                throw new TestDisconnectException();
        }
        public void ConnectAudio() { Calls.Add("connect"); }
    }
}
