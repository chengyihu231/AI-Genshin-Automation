using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

// Deterministic virtual clock, fake frames, strict simulated board. No Windows calls.
static class CombatTests
{
    static int checks;
    static void Must(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
        checks++;
    }

    sealed class Rig : IWire
    {
        const string Id="0123456789ABCDEF";
        public readonly Queue<string> queue=new Queue<string>();
        public long time;
        public int frames,plan,actions,stops,delay,frameCost=3,checksAtCursor,cursorDelay;
        public bool cancelled, loseWire, wrongAck;
        public int firstTarget,firstDecision,confirm,reacquired,edgeFrames,postTapJumps;
        public Action<int,Hud> alter=delegate{};
        public Session board;
        public readonly List<long> sentAt=new List<long>();
        public void Send(string line)
        {
            string[] p=line.Split(' ');
            if(p[1]=="STOP") { stops++; queue.Enqueue("DR1 STOPPED"); return; }
            string sid=p[2];
            if(p[1]=="HELLO") queue.Enqueue("DR1 READY "+sid+" "+Id+" 1.0");
            else if(p[1]=="STATE") queue.Enqueue("DR1 STATE "+sid+" IDLE");
            else {
                string seq=p[3];
                Must(line.EndsWith(" 60 - 1 0 0"),"only 60ms left clicks");
                Must(seq==(actions+1).ToString(),"sequence must increase");
                if(p[1]=="PLAN") {
                    plan++;
                    time+=delay;
                    queue.Enqueue("DR1 PLAN "+sid+" "+seq+" 0000000000000000 1 0 0 60");
                } else {
                    Must(p[1]=="DO" && actions+1==plan && checksAtCursor>actions,"unplanned input");
                    actions++;
                    sentAt.Add(time);
                    if(loseWire) throw new IOException("wire lost");
                    queue.Enqueue("DR1 DOWN "+sid+" "+seq);
                    queue.Enqueue("DR1 UP "+sid+" "+(wrongAck?"99":seq)+" DONE");
                    time+=60;
                }
            }
        }
        public string Poll() {return queue.Count==0?null:queue.Dequeue();}
        public void Dispose() {}
        public void Check() {if(cancelled) throw new OperationCanceledException();}
        Hud Frame()
        {
            Must(board==null || !board.Pending,"capture during hold");
            time+=frameCost;
            var h=new Hud{slot=4,action_keys=true,hp_pct=95,bars=1,bar_score_pct=95,
                          target_x=800,target_y=330,motion=(uint)++frames};
            alter(frames,h);
            return h;
        }
        public string Run(bool shadow=false,int expectedDecisions=8,int? expectedChanges=null)
        {
            if(!shadow && board==null) {
                board=new Session(this,Check,()=>{checksAtCursor++;time+=cursorDelay;});
                board.Connect(Id);
            }
            int startActions=actions;
            var c=new Combat(()=>time,Frame,Check,ms=>time+=ms);
            object result=c.Run(board);
            var json=new JavaScriptSerializer();
            var info=json.Deserialize<Dictionary<string,object>>(json.Serialize(result));
            firstTarget=(int)info["first_target_ms"];
            firstDecision=(int)info["first_decision_ms"];
            confirm=(int)info["confirm_ms"];
            reacquired=(int)info["reacquired"];
            edgeFrames=(int)info["edge_frames"];
            postTapJumps=(int)info["post_tap_jumps"];
            if(shadow) Must(actions==0 && plan==0 && (int)info["decisions"]==expectedDecisions,"watch is read only");
            else Must((int)info["decisions"]==actions-startActions &&
                      actions==board.Submitted && board.Completed==actions && !board.Pending &&
                      (actions==0 ? board.Released==null : board.Released==true),"release");
            if(expectedChanges.HasValue) Must((int)info["changed_frames"]==expectedChanges.Value,"motion without a target");
            return (string)info["reason"];
        }
    }

    static void Reject(string reason,Action<Hud> change)
    {
        var r=new Rig();
        r.alter=delegate(int n,Hud h){if(n==3) change(h);};
        Must(r.Run()==reason && r.actions==0 && r.plan==1,"final check: "+reason);
    }
    static void NoBar(Hud h)
    {
        h.bars=0;
        h.bar_score_pct=h.target_x=h.target_y=null;
    }
    static void Acquisition()
    {
        var r=new Rig{alter=(n,h)=>{if(n<5) NoBar(h);}};
        Must(r.Run()=="tap_limit" && r.firstTarget==100 && r.firstDecision==128 &&
             r.confirm==28 && r.sentAt[0]==131,"acquire then two fresh frames and final check");
        r=new Rig{alter=(n,h)=>{if(n<5) NoBar(h);}};
        Must(r.Run(true)=="tap_limit" && r.firstTarget==100 && r.confirm==28,"watch same timing");
        r=new Rig{alter=(n,h)=>{if(n<=12) NoBar(h);}};
        Must(r.Run()=="no_bar" && r.plan==0 && r.firstTarget==-1 && r.confirm==-1 &&
             r.firstDecision==-1,"arrival at acquisition deadline must not arm");
        r=new Rig{alter=(n,h)=>{if(n<=12) NoBar(h);}};
        Must(r.Run(true,0)=="no_bar" && r.firstTarget==-1,"watch stays disarmed after timeout");
        r=new Rig{alter=(n,h)=>{if(n==1) NoBar(h);else h.slot=2;}};
        Must(r.Run()=="slot_changed" && r.plan==0,"initial wait guards slot");
        r=new Rig{alter=(n,h)=>{if(n==1) NoBar(h);else h.hp_pct=83;}};
        Must(r.Run()=="hp_drop" && r.plan==0,"initial wait guards HP");
        r=new Rig{alter=(n,h)=>{if(n==1) NoBar(h);else h.bars=2;}};
        Must(r.Run()=="multiple_bars" && r.plan==0,"initial wait guards ambiguity");
        r=new Rig{alter=(n,h)=>{if(n<=9) {NoBar(h); h.motion=1;}}};
        Must(r.Run()=="no_bar" && r.plan==0 && r.time<225,"frozen acquisition stops early");
        r=new Rig{alter=(n,h)=>{if(n==2) NoBar(h);}};
        Must(r.Run()=="tap_limit" && r.firstDecision==78,"require two fresh samples after a missing candidate");
        r=new Rig{alter=(n,h)=>{if(n<4 || n==5) h.bar_score_pct=54;}};
        Must(r.Run()=="tap_limit" && r.firstDecision==153,"weak acquisition does not count as confirmation");
        r=new Rig{alter=(n,h)=>{if(n<=12) h.bar_score_pct=5;}};
        Must(r.Run()=="no_bar" && r.plan==0,"weak acquisition expires at 300ms");
        r=new Rig{alter=(n,h)=>{if(n>=4) NoBar(h);}};
        Must(r.Run()=="no_bar" && r.actions==1 && r.frames>4 && r.time<300,"stop on sustained disappearance");
        foreach(int? score in new int?[]{null,-1,0,69,101}) {
            r=new Rig{alter=(n,h)=>h.bar_score_pct=score};
            Must(r.Run()=="bar_uncertain" && r.plan==0,"reject missing, low or invalid score");
        }
        r=new Rig{alter=(n,h)=>h.bar_score_pct=70};
        Must(r.Run()=="tap_limit" && r.actions==8,"score threshold inclusive");
        Reject("bar_uncertain",h=>h.bar_score_pct=69);
        Reject("bar_uncertain",h=>h.bar_score_pct=null);
    }
    static void Tracking()
    {
        // Observed slime jumped across the old y=175 cutoff after the first hit.
        Action<int,Hud> jump=(n,h)=>{
            h.target_x=785;
            h.target_y=n==1?201:n==2?195:n==3?189:n==4?173:n==5?158:233;
            if(n==7 || n==8 || n==9) NoBar(h);
        };
        var r=new Rig{alter=jump};
        Must(r.Run()=="tap_limit" && r.actions==8 && r.edgeFrames==2 &&
             r.reacquired==1,"keep the same jumping target and bridge three missing frames");
        r=new Rig{alter=jump};
        Must(r.Run(true)=="tap_limit" && r.reacquired==1,"shadow tracks gaps without sending");
        foreach(int frame in new[]{1,2}) {
            r=new Rig{alter=(n,h)=>{h.target_y=n==frame?173:190;}};
            Must(r.Run()=="off_center" && r.actions==0 && r.plan==0,"no edge acquisition");
        }
        r=new Rig{alter=(n,h)=>h.target_y=n<=3?190:157};
        Must(r.Run()=="off_center" && r.actions==1,"no tracking above the search band");
        r=new Rig{alter=(n,h)=>{if(n>=4 && n%2==0) NoBar(h);}};
        Must(r.Run()=="no_bar" && r.actions==1 && r.time<300 && r.reacquired==0,
             "single frame flicker cannot extend gap");
        // Lose the bar just as the next tap would be eligible. No PLAN from
        // the first returning sample, even though the release gap has elapsed.
        r=new Rig();
        r.alter=(n,h)=>{
            if(r.actions==1 && r.time-r.sentAt[0]>=360 && n<18) NoBar(h);
            if(n==19) { Must(r.plan==1,"reconfirm before PLAN"); h.bars=2; }
        };
        Must(r.Run()=="multiple_bars" && r.actions==1 && r.frames==19,"two fresh frames required after loss");
        r=new Rig{alter=(n,h)=>{if(n==4) NoBar(h);if(n>=5) h.target_x=855;}};
        Must(r.Run()=="target_changed" && r.actions==1 && r.plan==1,"reject a nearby replacement across loss");
        r=new Rig{alter=(n,h)=>{if(n==4) NoBar(h);if(n>=5) h.target_y=416;}};
        Must(r.Run()=="target_changed" && r.actions==1,"vertical jump after gap is bounded");
        r=new Rig{alter=(n,h)=>{if(n==4) NoBar(h);if(n==5) h.bars=2;}};
        Must(r.Run()=="multiple_bars" && r.actions==1 && r.frames==5,"ambiguity vetoes grace");
        r=new Rig{alter=(n,h)=>{if(n>=4) NoBar(h);if(n==5) h.hp_pct=79;}};
        Must(r.Run()=="hp_drop" && r.actions==1 && r.frames==5,"health still checked during gap");
        r=new Rig{alter=(n,h)=>{if(n>=4) NoBar(h);if(n==5) h.slot=1;}};
        Must(r.Run()=="slot_changed" && r.actions==1 && r.frames==5,"slot still checked during gap");
        r=new Rig{alter=(n,h)=>{if(n==4) NoBar(h);if(n==5) h.bar_score_pct=69;}};
        Must(r.Run()=="tap_limit" && r.reacquired==1,"short weak occlusion followed by a fresh pair");
        r=new Rig{alter=(n,h)=>{if(n>=4) h.bar_score_pct=69;}};
        Must(r.Run()=="bar_uncertain" && r.actions==1 && r.time<300,"extended weak occlusion stops");
        r=new Rig{alter=(n,h)=>{if(n==4) h.bar_score_pct=1;if(n==5) h.bars=2;}};
        Must(r.Run()=="multiple_bars" && r.actions==1 && r.frames==5,"no grace for ambiguity");
        r=new Rig{alter=(n,h)=>{
            h.target_x=839+Math.Min(n-1,20)*3;
            h.target_y=265+Math.Min(n-1,20)*146/20;
        }};
        Must(r.Run()=="tap_limit" && r.actions==8,"water slime trajectory 839,265 to 899,411");
        Action<int,Hud> leap=(n,h)=>{h.target_x=n<=3?952:873;h.target_y=n<=3?436:338;};
        r=new Rig();
        r.alter=(n,h)=>{leap(n,h); if(n==3) r.time+=52;};
        Must(r.Run()=="tap_limit" && r.postTapJumps==1 && r.actions==8,"observed post-hold jump 952,436 to 873,338");
        r=new Rig{alter=leap};
        Must(r.Run()=="target_changed" && r.actions==1,"no large displacement allowance in a short gap");
        r=new Rig();
        r.alter=(n,h)=>{leap(n,h);if(n==3) r.time+=52;if(n==4) h.bar_score_pct=75;};
        Must(r.Run()=="target_changed" && r.actions==1,"strong evidence required for a post-hold jump");
        r=new Rig();
        r.alter=(n,h)=>{leap(n,h);if(n==3) r.time+=52;if(n==5) h.slot=2;};
        Must(r.Run()=="slot_changed" && r.actions==1 && r.plan==1,"post-hold jump alone cannot authorize a tap");
        r=new Rig{alter=(n,h)=>h.target_x+=n*12};
        Must(r.Run()=="target_changed" && r.actions==1,"incremental drift cannot walk the lock away");
        r=new Rig();
        r.alter=(n,h)=>{if(r.plan==2) NoBar(h);};
        Must(r.Run()=="no_bar" && r.plan==2 && r.actions==1 && r.reacquired==0,"no retry on second PLAN veto");
        r=new Rig();
        r.alter=(n,h)=>{if(n>=4) NoBar(h);if(n==5) r.cancelled=true;};
        try {r.Run();throw new Exception("ignored gap cancellation");}
        catch(OperationCanceledException) {Must(r.actions==1 && r.frames==5,"cancel during gap");}
        r=new Rig();
        Must(r.Run()=="tap_limit" && r.Run()=="tap_limit" && r.actions==16,"second authorized round uses fresh counters on the same wire");
    }
    static void Main()
    {
        Acquisition();
        Tracking();
        var verify=new JavaScriptSerializer();
        var report=verify.Deserialize<Dictionary<string,object>>(verify.Serialize(Combat.SelfTest()));
        Must((int)report["parameters"]==151586 && (int)report["cnn_evaluations"]==2 && (int)report["decisions"]==0 &&
             (string)report["model"]=="hud-combat-cnn-green7-synthetic","offline smoke test");
        var r=new Rig();
        Must(r.Run()=="tap_limit" && r.actions==8 && r.time<4000,"bounded run");
        Must(Combat.Period==25 && r.firstTarget==0 && r.firstDecision==28 && r.confirm==28 &&
             r.sentAt[0]==31,"25ms cadence, 3ms frame and final frame before DO");
        for(int i=1;i<r.sentAt.Count;i++) {
            long elapsed=r.sentAt[i]-r.sentAt[i-1];
            Must(elapsed>=360 && elapsed<400,"60ms hold + 300ms recovery + bounded fresh checks");
        }
        Must(new Rig().Run(true)=="tap_limit","shadow");
        r=new Rig{alter=(n,h)=>{h.bars=0;h.motion=(uint)Math.Min(4,n);}};
        Must(r.Run(true,0,3)=="no_bar","motion must not arm attacks in an empty field");
        r=new Rig{alter=(n,h)=>{h.bars=0;h.motion=1;}};
        Must(r.Run(true,0,0)=="no_bar","stale frames must not count as changes");
        Reject("low_hp",h=>h.hp_pct=49);
        Reject("hp_drop",h=>h.hp_pct=83);
        Reject("slot_changed",h=>h.slot=3);
        Reject("target_changed",h=>h.target_x=910);
        Reject("off_center",h=>h.target_y=620);
        Reject("hud_unknown",h=>h.action_keys=false);
        Reject("hud_unknown",h=>h.slot=null);
        Reject("hud_unknown",h=>h.hp_pct=null);
        Reject("multiple_bars",h=>h.bars=2);
        Reject("no_bar",h=>h.bars=0);
        r=new Rig{delay=140};
        Must(r.Run()=="stale_decision" && r.actions==0,"stale plan");
        r=new Rig{cursorDelay=300};
        Must(r.Run()=="stale_decision" && r.actions==0,"late cursor check");
        r=new Rig{frameCost=125};
        Must(r.Run()=="slow_frame" && r.actions==0,"slow capture");
        r=new Rig{alter=(n,h)=>h.motion=1};
        Must(r.Run()=="frozen" && r.actions==0,"frozen");
        r=new Rig{alter=(n,h)=>{if(n>=4) h.hp_pct=12;}};
        Must(r.Run()=="low_hp" && r.actions==1,"stop after damage");
        r=new Rig();
        r.alter=(n,h)=>{if(n==3) r.cancelled=true;};
        try {r.Run();throw new Exception("ignored cancellation");}
        catch(OperationCanceledException) {Must(r.actions==0,"cancel during last frame");}
        foreach(bool lost in new[]{true,false}) {
            r=new Rig{loseWire=lost,wrongAck=!lost};
            try {r.Run(); throw new Exception("missed wire failure");}
            catch(IOException) { Must(r.actions==1 && r.stops==1 && r.frames==3,"stop without retry"); }
        }
        Console.WriteLine("Combat checks passed: "+checks+" assertions with simulated time, frames and serial.");
    }
}
