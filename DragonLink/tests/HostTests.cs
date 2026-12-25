using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;

// No serial port or window APIs are linked in this harness.
class FakeWire : IWire {
    public readonly Queue<string> data = new Queue<string>();
    public string behavior, prefix;
    public int actions, keeps, stops, plans, clicks;
    public void Send(string line) {
        var p=line.Split(' ');
        switch(p[1]) {
            case "HELLO":
                data.Enqueue("DR1 READY "+(behavior=="wrong-session"?"INVALID":p[2])+
                             (behavior=="bad-id"?" BAD":" 0123456789ABCDEF")+
                             (behavior=="wrong-version"?" 2.0":" 1.0"));
                break;
            case "STATE": data.Enqueue("DR1 STATE "+p[2]+(behavior=="busy"?" BUSY":" IDLE")); break;
            case "PLAN":
                plans++;
                prefix=p[2]+" "+p[3];
                if(behavior=="old-fw" && (p[5]=="X" || p[5]=="T")) data.Enqueue("DR1 ERR KEYS");
                else if(p[5]=="ALT") data.Enqueue("DR1 PLAN "+prefix+" 0400000000000000 1 -400 100 1000");
                else if(p[5]=="WHEEL") data.Enqueue("DR1 PLAN "+prefix+" 0000000000000000 0 0 -2 80 WHEEL");
                else if(behavior=="outside") data.Enqueue("DR1 PLAN "+prefix+" 0000000000000000 1 0 0 80");
                else data.Enqueue("DR1 PLAN "+prefix+" "+(behavior=="mismatch" && plans==2?"BAD":"0000090000000000")+" 0 0 0 80");
                break;
            case "DO":
                actions++;
                prefix=p[2]+" "+p[3];
                data.Enqueue("DR1 DOWN "+prefix);
                if(p[5]=="ALT") {
                    data.Enqueue(behavior=="bad-aim" ? "DR1 AIM "+p[2]+" 3" : "DR1 AIM "+prefix);
                    break;
                }
                if(behavior=="normal") data.Enqueue("DR1 UP "+prefix+" DONE");
                if(behavior=="wrong-seq") data.Enqueue("DR1 UP "+p[2]+" 9 DONE");
                if(behavior=="lost") throw new IOException("cable loss");
                break;
            case "CLICK":
                if(line!="DR1 CLICK "+prefix) throw new IOException("wrong click");
                clicks++;
                data.Enqueue("DR1 UP "+prefix+" DONE");
                break;
            case "KEEP": keeps++; if(behavior=="pulse") data.Enqueue("DR1 UP "+prefix+" DONE"); break;
            case "STOP":
                stops++;
                if(behavior=="lost") throw new IOException("cable loss");
                data.Enqueue("DR1 STOPPED"); break;
            default: throw new Exception("invalid request");
        }
    }
    public string Poll() {return data.Count>0?data.Dequeue():null;}
    public void Dispose() {}
}
static class Tests {
    static int assertions;
    static void Must(bool ok) {assertions++; if(!ok) throw new Exception("Failed assertion "+assertions);}
    static List<Step> Parse(string steps) {return Step.Parse(Encoding.UTF8.GetBytes(("{'steps':["+steps+"]}").Replace('\'','"')));}
    static void Main() {
        var f=Parse("{'keys':['F']},{'keys':['F']}");
        foreach(string mode in new[]{"normal","wrong-session","bad-id","wrong-version","busy"}) {
            var candidate=new FakeWire{behavior=mode};
            var enrollment=new Session(candidate,delegate{});
            try {
                Must(enrollment.IdentifyForBinding()=="0123456789ABCDEF");
                Must(mode=="normal");
            } catch(IOException) { Must(mode!="normal"); }
            Must(!enrollment.Receipts.Any(r=>r.Contains("0123456789ABCDEF")));
            try { enrollment.Execute(f,true); throw new Exception("Enrollment permitted DO"); }
            catch(InvalidOperationException) { Must(candidate.actions==0 && candidate.plans==0); }
        }
        Must(f[0].Keyboard=="0000090000000000");
        Must(Parse("{'keys':['x']}")[0].Keyboard=="00001B0000000000");
        Must(Parse("{'keys':['t']}")[0].Keyboard=="0000170000000000");
        Must(Parse("{'keys':['W','SHIFT'],'dx':-1600}")[0].Keyboard=="02001A0000000000");
        Must(Parse("{'button':'right'}")[0].Buttons==2);
        var wheel=Parse("{'wheel':-2}");
        Must(wheel[0].Args=="80 WHEEL 0 0 -2" && wheel[0].Y==0 && wheel[0].X==0);
        var wheelWire=new FakeWire{behavior="normal"};
        var scroll=new Session(wheelWire,delegate{},delegate{});
        scroll.Connect("0123456789ABCDEF");
        scroll.Execute(wheel,true);
        Must(scroll.Completed==1 && wheelWire.clicks==0 && scroll.Released==true);
        var outsideWire=new FakeWire{behavior="normal"};
        var noScroll=new Session(outsideWire,delegate{},delegate{throw new OperationCanceledException();});
        noScroll.Connect("0123456789ABCDEF");
        try {noScroll.Execute(wheel,true);throw new Exception("unprotected wheel");}
        catch(OperationCanceledException){Must(outsideWire.actions==0);}
        string gesture="{'keys':['ALT'],'dx':-400,'dy':100,'button':'left','ms':1000}";
        var alt=Parse(gesture);
        Must(alt[0].Args=="1000 ALT 1 -400 100" && alt[0].Keyboard=="0400000000000000");
        foreach(string mode in new[]{"normal","bad-aim","miss","plan","lost-focus"}) {
            var wire=new FakeWire{behavior=mode};
            int checks=0;
            var session=new Session(wire,delegate{
                if(mode=="lost-focus" && checks==2) throw new OperationCanceledException();
            },delegate{},delegate(Step step,bool arrived){
                Must(arrived==(checks==1));
                checks++;
                if(arrived && mode=="miss") throw new OperationCanceledException();
            });
            session.Connect("0123456789ABCDEF");
            bool done=false;
            try {session.Execute(alt,mode!="plan");done=true;}
            catch(OperationCanceledException) {Must(mode=="miss" || mode=="lost-focus");}
            catch(IOException) {Must(mode=="bad-aim");}
            Must(done==(mode=="normal" || mode=="plan"));
            Must(wire.clicks==(mode=="normal"?1:0));
            Must(wire.stops==(done?0:1));
            Must(mode=="plan"?wire.actions==0:session.Released==true);
        }
        Must(Parse("{'keys':['1','2','3','4','ESC','SPACE']}")[0].Keyboard=="00001E1F2021292C");
        foreach(string bad in new[]{"","{}","{'keys':['W','S']}","{'keys':['A','D']}","{'keys':['A','A']}",
          "{'wheel':0}","{'wheel':-7}","{'wheel':true}","{'wheel':1,'dx':1}","{'wheel':2,'keys':['A']}",
          "{'wheel':-1,'button':'left'}",gesture+",{'keys':['W']}",gesture.Replace("1000","499"),
          gesture.Replace("left","right"),gesture.Replace("'ALT'","'ALT','W'"),gesture.Replace("-400","1").Replace(":100,",":0,"),
          "{'keys':['W'],'ms':0}","{'keys':['SHIFT']}","{'keys':['F'],'ms':2501}","{'keys':['ALT']}","{'keys':['Y']}",
          "{'keys':['F'],'gap_ms':-1}","{'dx':1601}","{'dx':true}","{'dx':1.2}","{'keys':'F'}",
          "{'dx':1,'dx':2}","{'dx':1,'exe':'f'}","{'button':'middle'}",
          "{'dx':5,'ms':2300},{'dx':5,'ms':2300},{'dx':5,'ms':2300}",
          string.Join(",",Enumerable.Repeat("{'dx':1}",13))}) {
            bool rejected=false;
            try {Parse(bad);}catch(FormatException){rejected=true;}
            Must(rejected);
        }
        foreach(var mode in new[]{"normal","plan","wrong-uid","mismatch","focus","wrong-seq","lost","pulse","timeout"}) {
            var fake=new FakeWire {behavior=mode};
            var board=new Session(fake,delegate {
                if(mode=="focus" && fake.actions>0) throw new OperationCanceledException();
            });
            bool success=true;
            try {
                board.Connect(mode=="wrong-uid"?"BAD":"0123456789ABCDEF");
                board.Execute(f,mode!="plan");
            } catch(Exception exc) {
                success=false;
                Must(exc is IOException || exc is OperationCanceledException || exc is TimeoutException);
            }
            Must(success==(mode=="normal" || mode=="pulse" || mode=="plan"));
            Must(!board.Receipts.Any(r=>r.Contains("0123456789ABCDEF")));
            if(mode=="mismatch" || mode=="wrong-uid" || mode=="plan") Must(fake.actions==0);
            else if(success) Must(board.Completed==2 && board.Released==true && fake.actions==2 && fake.stops==0);
            else {
                Must(fake.actions==1 && fake.stops==1 && board.Completed==0);
                Must(mode=="lost"? board.Pending && board.Released==null : !board.Pending && board.Released==true);
            }
            if(mode=="pulse") Must(fake.keeps>=2);
        }
        // Reject the whole batch before sending even the first F to an older board.
        foreach(string key in new[]{"X","T"}) {
            var oldWire=new FakeWire {behavior="old-fw"};
            var oldBoard=new Session(oldWire,delegate{});
            oldBoard.Connect("0123456789ABCDEF");
            bool unsupported=false;
            try {oldBoard.Execute(Parse("{'keys':['F']},{'keys':['"+key+"']}"),true);}
            catch(IOException exc) {unsupported=exc.Message=="DR1 ERR KEYS";}
            Must(unsupported && oldWire.plans==2 && oldWire.actions==0 && oldBoard.Submitted==0);
        }
        var click=new FakeWire {behavior="outside"};
        var guarded=new Session(click,delegate{},delegate{throw new OperationCanceledException();});
        guarded.Connect("0123456789ABCDEF");
        bool outside=false;
        try {guarded.Execute(Parse("{'button':'left'}"),true);}
        catch(OperationCanceledException){outside=true;}
        Must(outside && click.actions==0);
        Console.WriteLine("Host offline assertions: "+assertions+" passed");
    }
}
