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
            var h=new Hud{slot=4,action_keys=true,hp_pct=95,bars=1,target_x=800,target_y=330,motion=(uint)++frames};
            alter(frames,h);
            return h;
        }
        public string Run(bool shadow=false,int expectedDecisions=8,int? expectedChanges=null)
        {
            if(!shadow) {
                board=new Session(this,Check,()=>{checksAtCursor++;time+=cursorDelay;});
                board.Connect(Id);
            }
            var c=new Combat(()=>time,Frame,Check,ms=>time+=ms);
            object result=c.Run(board);
            var json=new JavaScriptSerializer();
            var info=json.Deserialize<Dictionary<string,object>>(json.Serialize(result));
            if(shadow) Must(actions==0 && plan==0 && (int)info["decisions"]==expectedDecisions,"watch is read only");
            else Must(actions==board.Submitted && board.Completed==actions && !board.Pending &&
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
    static void Main()
    {
        var r=new Rig();
        Must(r.Run()=="tap_limit" && r.actions==8 && r.time<4000,"bounded run");
        for(int i=1;i<r.sentAt.Count;i++) Must(r.sentAt[i]-r.sentAt[i-1]>=480,"interval");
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
