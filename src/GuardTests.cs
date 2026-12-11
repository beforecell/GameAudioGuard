using System;
using System.Collections.Generic;

internal static class GuardTests
{
    [MTAThread]
    private static int Main()
    {
        RunLog.SuppressWrites = true;
        var disabled = new FakeHeadset();
        Require(MonitorWorkflow.Apply(disabled, Ignore) != null && Calls(disabled) == "status", "disabled skips audio changes");
        var unplugged = new FakeHeadset { Enabled = true };
        Require(MonitorWorkflow.Apply(unplugged, Ignore) == null && Calls(unplugged) == "status,connected", "unplugged waits");
        var on = new FakeHeadset { Enabled = true, Connected = true, Changes = true };
        var progress = new List<GuardStage>();
        MonitorWorkflow.Apply(on, progress.Add);
        Require(Calls(on) == "status,connected,verify,disable,disconnect,connect", "real transition order");
        Require(string.Join(",", progress) == "Disabling,Disconnecting,Reconnecting", "real progress order");
        var race = new FakeHeadset { Enabled = true, Connected = true };
        MonitorWorkflow.Apply(race, Ignore);
        Require(Calls(race) == "status,connected,verify,disable", "concurrent disable skips audio changes");
        var fail = new FakeHeadset { Enabled = true, Connected = true, Changes = true, FailDisconnect = true };
        try { MonitorWorkflow.Apply(fail, Ignore); throw new Exception("Expected disconnect error"); }
        catch (DisconnectFailure) { Require(Calls(fail).EndsWith(",disconnect"), "failed disconnect blocks reconnect"); }
        using (var engine = new GuardEngine(() => true, (address, update) => MonitorWorkflow.Apply(fail, update)))
        {
            engine.SetMonitoring(true, 1234);
            engine.PollOnce();
            Require(engine.Read().Stage == GuardStage.Failed, "failure is not shown as completed");
        }
        bool gameRunning = false;
        int gamesChecked = 0;
        using (var engine = new GuardEngine(() => gameRunning, (address, update) =>
        {
            gamesChecked++;
            Require(address == 1234, "only chosen address processed");
            return MonitorWorkflow.Apply(disabled, update);
        }))
        {
            engine.SetMonitoring(true, 1234);
            engine.PollOnce();
            Require(gamesChecked == 0 && engine.Read().Stage == GuardStage.Waiting, "no game no audio");
            gameRunning = true;
            engine.PollOnce();
            engine.PollOnce();
            Require(gamesChecked == 1 && engine.Read().Stage == GuardStage.Skipped, "same game only checked once");
            gameRunning = false;
            engine.PollOnce();
            Require(gamesChecked == 1 && engine.Read().Stage == GuardStage.Waiting &&
                engine.Read().Result != null, "exit keeps last result and does not touch headset");
            gameRunning = true;
            engine.PollOnce();
            Require(gamesChecked == 2, "next launch checks again");
            engine.SetMonitoring(false, 0);
            engine.PollOnce();
            Require(gamesChecked == 2 && engine.Read().Stage == GuardStage.Paused, "paused engine doesn't touch headset");
        }
        Require(Headset.IsFindMyAlias(" AirPods - Find My ") &&
            Headset.IsFindMyAlias("AirPods (Find My)") && !Headset.IsFindMyAlias("My AirPods"), "Find My selection filter");

        foreach (HeadsetChoice device in Headset.FindPairedAudio())
        {
            Require(!Headset.IsFindMyAlias(device.Name), "no Find My companion entry displayed");
            using (Headset headset = Headset.Find(device.Address))
            {
                if (headset == null) continue;
                Console.WriteLine("{0}: connected={1}, HFP={2}", device.Name, headset.IsConnected(), headset.IsHandsfreeEnabled());
                if (headset.IsConnected() && !headset.IsHandsfreeEnabled())
                {
                    var readOnly = new ReadOnlyHeadset(headset);
                    string skipped = MonitorWorkflow.Apply(readOnly, Ignore);
                    Require(skipped != null && readOnly.Reads == 1, "active hardware reads HFP once and skips writes");
                    Console.WriteLine("Hardware skip verified: no change request was sent.");
                }
            }
        }
        Console.WriteLine("PASS: workflow, session transitions, device filtering and hardware read-only checks.");
        return 0;
    }

    private static void Ignore(GuardStage state) { }
    private static string Calls(FakeHeadset headset) { return string.Join(",", headset.Calls); }
    private static void Require(bool result, string reason) { if (!result) throw new InvalidOperationException(reason); }
    private sealed class DisconnectFailure : Exception { }

    private sealed class FakeHeadset : IHeadset
    {
        internal bool Enabled, Connected, Changes, FailDisconnect;
        internal readonly List<string> Calls = new List<string>();
        public bool IsHandsfreeEnabled() { Calls.Add("status"); return Enabled; }
        public bool IsConnected() { Calls.Add("connected"); return Connected; }
        public void VerifyAudioControls() { Calls.Add("verify"); }
        public bool DisableHandsfree() { Calls.Add("disable"); return Changes; }
        public void DisconnectAudio() { Calls.Add("disconnect"); if (FailDisconnect) throw new DisconnectFailure(); }
        public void ConnectAudio() { Calls.Add("connect"); }
    }

    private sealed class ReadOnlyHeadset : IHeadset
    {
        private readonly IHeadset headset;
        internal int Reads;
        internal ReadOnlyHeadset(IHeadset headset) { this.headset = headset; }
        public bool IsHandsfreeEnabled() { Reads++; return headset.IsHandsfreeEnabled(); }
        public bool IsConnected() { return headset.IsConnected(); }
        public void VerifyAudioControls() { throw new InvalidOperationException("Unexpected hardware action"); }
        public bool DisableHandsfree() { throw new InvalidOperationException("Unexpected hardware action"); }
        public void DisconnectAudio() { throw new InvalidOperationException("Unexpected hardware action"); }
        public void ConnectAudio() { throw new InvalidOperationException("Unexpected hardware action"); }
    }
}
