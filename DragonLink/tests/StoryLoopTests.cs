using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

// Virtual clock, procedural observations and fake board. Never link a real wire.
static class StoryLoopTests
{
    const string Id="0123456789ABCDEF";
    static int checks;
    static void Must(bool pass,string why)
    {
        if(!pass) throw new Exception("Story loop: "+why);
        checks++;
    }
    static StoryFrame Line(string kind="dialogue",string key="redacted-A",int score=91)
    {
        return new StoryFrame {kind=kind,key=key,score=score,reason="known_scene"};
    }
    sealed class Rig : IWire
    {
        public Session session;
        public int frames,plans,taps,stops,delay,cost=40;
        public long time;
        public bool cancelled,badAck,wireLost;
        public readonly List<long> sent=new List<long>();
        public Func<int,StoryFrame> next=n=>Line();
        public Dictionary<string,object> info;
        readonly Queue<string> queue=new Queue<string>();
        public void Check() { if(cancelled) throw new OperationCanceledException(); }
        public void Dispose() {}
        public string Poll() { return queue.Count>0 ? queue.Dequeue() : null; }
        public void Send(string text)
        {
            string[] p=text.Split(' ');
            if(p[1]=="STOP") { stops++;queue.Enqueue("DR1 STOPPED");return; }
            string sid=p[2];
            if(p[1]=="HELLO") queue.Enqueue("DR1 READY "+sid+" "+Id+" 1.0");
            else if(p[1]=="STATE") queue.Enqueue("DR1 STATE "+sid+" IDLE");
            else {
                string seq=p[3];
                Must(seq==(taps+1).ToString(),"sequence");
                Must(text.EndsWith(" 65 F 0 0 0"),"single short F only");
                if(p[1]=="PLAN") {
                    plans++;time+=delay;
                    queue.Enqueue("DR1 PLAN "+sid+" "+seq+" 0000090000000000 0 0 0 65");
                } else {
                    Must(p[1]=="DO" && plans==taps+1,"no unplanned action");
                    taps++;sent.Add(time);
                    if(wireLost) throw new IOException("wire");
                    queue.Enqueue("DR1 DOWN "+sid+" "+seq);
                    queue.Enqueue("DR1 UP "+sid+" "+(badAck?"99":seq)+" DONE");
                    time+=65;
                }
            }
        }
        StoryFrame Read()
        {
            Must(session==null || !session.Pending,"no OCR during hold");
            time+=cost;
            return next(++frames);
        }
        public string Run(int expected=0,bool shadow=false)
        {
            if(!shadow) {
                session=new Session(this,Check);
                session.Connect(Id);
            }
            var loop=new StoryLoop(()=>time,Read,Check,ms=>time+=ms);
            object output=loop.Run(session);
            var json=new JavaScriptSerializer();
            string report=json.Serialize(output);
            Must(!report.Contains("redacted"),"fingerprint or raw text leaked");
            info=json.Deserialize<Dictionary<string,object>>(report);
            Must((int)info["decisions"]==expected && (bool)info["shadow"]==shadow,"receipt "+report);
            Must((int)info["dialogues"]+(int)info["replies"]==expected,"counts");
            Must((string)info["model"]=="story-cnn-v1","model");
            if(shadow) Must(session==null && taps==0 && plans==0,"observation only");
            else Must(taps==expected && session.Submitted==taps && session.Completed==taps &&
                     !session.Pending && (taps==0 ? session.Released==null : session.Released==true),"release");
            try {loop.Run(session);throw new Exception("rearmed");}
            catch(InvalidOperationException) {Must(true,"one invocation");}
            return (string)info["reason"];
        }
    }
    static void Main()
    {
        var preview=new JavaScriptSerializer().Serialize(StoryLoop.Preview());
        Must(preview.Contains("offline_preview") && preview.Contains("0000090000000000"),"preview");
        foreach(bool shadow in new[]{false,true}) {
            var r=new Rig();
            Must(r.Run(1,shadow)=="unchanged" && (bool)r.info["handoff"],"still frame");
            r=new Rig{cost=125,next=n=> n<=3 ? Line() : n==4 ? Line("wait") :
                       n<=11 ? Line("reply","redacted-B") : Line("complex")};
            Must(r.Run(2,shadow)=="complex" && (bool)r.info["handoff"] &&
                 (int)r.info["replies"]==1,"dialogue -> wait -> reply -> handoff");
            r=new Rig{next=n=>n==1? Line("wait") : n==2? Line() : Line("free")};
            Must(r.Run(0,shadow)=="free" && (bool)r.info["handoff"],"return to movement");
        }
        foreach(string k in new[]{"complex","unknown","free","not_a_scene"}) {
            var r=new Rig{next=n=>Line(k)};
            Must((r.Run()==(k=="not_a_scene"?"unknown":k)) && r.frames==1 &&
                 r.plans==0 && (bool)r.info["handoff"],"immediate "+k);
        }
        foreach(int n in new[]{1,2,3}) {
            var r=new Rig{next=i=>i==n? Line("complex") : Line()};
            Must(r.Run()=="complex" && r.plans==(n==3?1:0),"complex before DO");
            r=new Rig{next=i=>i==n? Line("reply","redacted-X",79) : Line()};
            Must(r.Run()=="uncertain","uncertain before DO");
        }
        foreach(StoryFrame f in new[]{null,Line("reply","redacted-X",101),
                Line("dialogue"," "),Line("wait"),Line("reply"),Line("dialogue","redacted-Z")}) {
            var r=new Rig{next=i=>i==3? f : Line()};
            r.Run();
            Must(r.plans==1 && (bool)r.info["handoff"],"final review veto");
        }
        var a=new Rig{next=n=>Line("wait")};
        Must(a.Run()=="waiting" && a.time<1750,"bounded transition");
        a=new Rig{next=n=>n==1 ? Line() : n==2 ? Line("wait") : n==3 ? Line() : Line("complex")};
        Must(a.Run()=="complex" && a.plans==0,"wait resets confirmation");
        a=new Rig{next=n=>Line(n%2==1 ? "reply" : "dialogue")};
        Must(a.Run()=="time_limit" && a.time<=8100,"kind instability");
        a=new Rig{next=n=>Line("dialogue","redacted-"+n)};
        Must(a.Run()=="time_limit" && a.time<=8100,"line instability");
        a=new Rig{delay=451};
        Must(a.Run()=="stale_plan" && a.plans==1,"stale plan");
        a=new Rig{cost=651};
        Must(a.Run()=="slow_frame" && a.plans==0,"stale OCR");
        a=new Rig();
        a.next=n=>{if(n==3) a.time+=651;return Line();};
        Must(a.Run()=="slow_frame" && a.plans==1,"stale post-plan OCR");
        a=new Rig{next=n=>{var f=Line("complex");f.reason="redacted text";return f;}};
        Must(a.Run()=="complex" && !a.info.ContainsKey("scene_reason"),"unknown reason omitted");
        a=new Rig();
        a.next=n=>Line("reply","redacted-"+(a.taps%2),80);
        Must(a.Run(2)=="unchanged","no repeated prompt within a window");
        a=new Rig();
        a.next=n=>Line("dialogue","redacted-"+a.taps);
        Must(a.Run(8)=="tap_limit" && !(bool)a.info["handoff"] && a.time<8000,"eight unique lines");
        for(int i=1;i<a.sent.Count;i++) Must(a.sent[i]-a.sent[i-1]>=665,"release and gap");
        a=new Rig();
        a.next=n=>{if(n==3) a.cancelled=true;return Line();};
        try { a.Run();throw new Exception("ignored cancellation"); }
        catch(OperationCanceledException) {Must(a.taps==0,"focus lost after PLAN");}
        foreach(bool loss in new[]{true,false}) {
            a=new Rig{wireLost=loss,badAck=!loss};
            try { a.Run();throw new Exception("ignored wire failure"); }
            catch(IOException) {Must(a.taps==1 && a.plans==1 && a.stops==1,"stop without replay");}
        }
        Console.WriteLine("Story loop passed: "+checks+" assertions with fake frames, clock and wire.");
    }
}
