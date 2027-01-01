using System;
using System.Collections.Generic;

// Compile alongside the combat sources with /main:TestCombo. No device or desktop.
static class TestCombo
{
    static void Must(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    sealed class Rig : IWire
    {
        const string Id = "0123456789ABCDEF";
        readonly Queue<string> replies = new Queue<string>();
        readonly Session board;
        long time;
        int frames, plannedAt, plans;
        string planned;
        string actions = "";
        public Action<int, Hud> alter = delegate {};

        public Rig()
        {
            board = new Session(this, delegate {}, delegate {});
            board.Connect(Id);
        }

        public void Send(string line)
        {
            var p = line.Split(' ');
            if (p[1] == "STOP") { replies.Enqueue("DR1 STOPPED"); return; }
            var sid = p[2];
            if (p[1] == "HELLO") { replies.Enqueue("DR1 READY " + sid + " " + Id + " 1.0"); return; }
            if (p[1] == "STATE") { replies.Enqueue("DR1 STATE " + sid + " IDLE"); return; }
            Must(p.Length == 9 && p[3] == (actions.Length + 1).ToString(), "one action per decision");
            var id = sid + " " + p[3];
            var key = p[5];
            Must((key == "E" || key == "Q" || key == "-") && p[6] == (key == "-" ? "1" : "0")
                 && p[7] == "0" && p[8] == "0", "only E, Q or left click");
            if (p[1] == "PLAN") {
                Must(++plans == actions.Length + 1, "no queued plans");
                plannedAt = frames;
                planned = line.Replace(" PLAN ", " DO ");
                var hex = key == "E" ? "0000080000000000" : key == "Q" ? "0000140000000000" : "0000000000000000";
                replies.Enqueue("DR1 PLAN " + id + " " + hex + " " + p[6] + " 0 0 " + p[4]);
                return;
            }
            Must(line == planned && frames > plannedAt, "fresh frame between PLAN and DO");
            actions += key == "-" ? "A" : key;
            time += int.Parse(p[4]);
            replies.Enqueue("DR1 DOWN " + id);
            replies.Enqueue("DR1 UP " + id + " DONE");
        }
        public string Poll() { return replies.Count == 0 ? null : replies.Dequeue(); }
        public void Dispose() {}

        Hud Frame()
        {
            Must(!board.Pending, "previous input still held");
            time += 3;
            var h = new Hud { slot=4, hp_pct=95, action_keys=true, bars=1, bar_score_pct=95,
                              target_x=800, target_y=330, motion=(uint)++frames, e_bright_pct=95, q_color_pct=95 };
            alter(plans, h);
            return h;
        }

        public void Check(string expected, string reason, bool combo=true)
        {
            var combat = new Combat(() => time, Frame, delegate {}, ms => time += ms);
            var result = combo ? combat.Run(board, true) : combat.Run(board);
            var stop = (string)result.GetType().GetProperty("reason").GetValue(result, null);
            Must(actions == expected && stop == reason, "expected " + expected + "/" + reason + ", got " + actions + "/" + stop);
            Must(board.Completed == actions.Length && board.Submitted == board.Completed && !board.Pending
                 && (actions.Length == 0 || board.Released == true), "missing release");
        }
    }

    static void Main()
    {
        new Rig().Check("EQ" + new string('A', Combat.TapLimit - 2), "tap_limit");
        new Rig().Check(new string('A', Combat.TapLimit), "tap_limit", false);
        // Invalidate the target *after* the indicated PLAN, just before E, Q or the first normal.
        new Rig { alter=(n,h)=>{ if(n==1) h.hp_pct=20; } }.Check("", "low_hp");
        new Rig { alter=(n,h)=>{ if(n==2) h.bars=2; } }.Check("E", "multiple_bars");
        new Rig { alter=(n,h)=>{ if(n==3) h.bars=0; } }.Check("EQ", "no_bar");
        int frames=0;
        new Rig { alter=(n,h)=>{ if(n==1 && ++frames>=5 && frames<24) h.bars=0; } }
            .Check("EQ" + new string('A', Combat.TapLimit - 2), "tap_limit");
        frames=0;
        new Rig { alter=(n,h)=>{ if(n==1 && ++frames>=5) h.bars=0; } }.Check("E", "no_bar");
        frames=0;
        new Rig { alter=(n,h)=>{ if(n==1 && ++frames>=5) { if(frames<20) h.bars=0; else h.target_x=880; } } }
            .Check("E", "target_changed");
        frames=0;
        new Rig { alter=(n,h)=>{ if(n==1 && ++frames>=5) { h.bars=0; if(frames==14) h.hp_pct=40; } } }
            .Check("E", "low_hp");
        frames=0;
        new Rig { alter=(n,h)=>{ if(n==2 && ++frames>=5) h.action_keys=false; } }.Check("EQ","hud_unknown");
        Console.WriteLine("10 combat combo scenarios passed with simulated HUD, clock and wire.");
    }
}
