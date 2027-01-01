using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
static class LaunchTests
{
    static void Must(bool ok,string detail)
    {
        if(!ok) throw new Exception("Combat channel: "+detail);
    }

    // One simulated CDC handle for an entire conversation. Reject a repeated
    // session ID, a carried-over sequence number or any non-combat action.
    sealed class ChannelRig : IWire
    {
        const string Uid="0123456789ABCDEF";
        readonly Queue<string> replies=new Queue<string>();
        readonly HashSet<string> sessions=new HashSet<string>(), tokens=new HashSet<string>();
        readonly List<Dictionary<string,object>> rounds=new List<Dictionary<string,object>>();
        readonly Dictionary<string,object> output=new Dictionary<string,object>();
        int seq,actions,stops,observed;
        bool cancel,wrongUp;
        string sid,token,first;

        public void Send(string line)
        {
            var p=line.Split(' ');
            if(p[1]=="STOP") { stops++; replies.Enqueue("DR1 STOPPED"); return; }
            if(p[1]=="HELLO") {
                sid=p[2]; seq=0;
                Must(sessions.Add(sid),"stale SID");
                replies.Enqueue("DR1 READY "+sid+" "+Uid+" 1.0");
                return;
            }
            Must(p[2]==sid,"wrong SID");
            if(p[1]=="STATE") { replies.Enqueue("DR1 STATE "+sid+" IDLE"); return; }
            string id=sid+" "+(seq+1);
            Must(line=="DR1 "+p[1]+" "+id+" "+Combat.Tap[0].Args,"bad sequence or tap");
            if(p[1]=="PLAN") replies.Enqueue("DR1 PLAN "+id+" "+Combat.Tap[0].Expected);
            else {
                Must(p[1]=="DO","unexpected command");
                actions++; seq++;
                replies.Enqueue("DR1 DOWN "+id);
                replies.Enqueue("DR1 UP "+(wrongUp?sid+" 99":id)+" DONE");
            }
        }
        public string Poll() { return replies.Count==0 ? null : replies.Dequeue(); }
        public void Dispose() {}
        void Emit(Dictionary<string,object> r)
        {
            Must((bool)r["ok"] && (int)r["request"]==rounds.Count+1,"request number");
            if((string)r["mode"]=="combat-ready") {
                token=(string)r["token"];
                Must(!String.IsNullOrEmpty(token) && tokens.Add(token),"fresh token");
                if(first==null) first=token;
            } else rounds.Add(r);
        }
        void Serve(params string[] commands)
        {
            int next=0;
            CombatChannel.Serve(this,Uid,delegate {
                if(cancel && actions!=0) throw new OperationCanceledException();
            },delegate {},delegate(Session session) {
                observed++;
                if(session!=null) session.Execute(Combat.Tap,true);
                return new {shadow=session==null};
            },output,380,delegate {
                string cmd=commands[next++];
                if(cmd=="close" || cmd==null) return cmd;
                if(cmd=="replay") return "run combat "+first;
                if(cmd=="after-review") { Thread.Sleep(Combat.Gap+20); cmd="run combat"; }
                return cmd+" "+token;
            },Emit);
        }
        public static void Test()
        {
            var rig=new ChannelRig();
            rig.Serve("status","watch","run combat","after-review","close");
            Must(rig.sessions.Count==4 && rig.rounds.Count==4 && rig.actions==2 &&
                rig.observed==3 && rig.stops==0,"two runs on a single wire");
            Must((string)rig.output["state"]=="CLOSED" && (bool)rig.output["had_input"] &&
                (bool)rig.output["released"],"close after input");
            for(int i=0;i<4;i++) {
                var r=rig.rounds[i];
                int n=i<2?0:1;
                Must((bool)r["connection_reused"] && (int)r["submitted"]==n &&
                    (int)r["completed"]==n && (n==0?r["released"]==null:true.Equals(r["released"])),
                    "per-request counters");
            }
            foreach(string end in new string[]{"close",null}) {
                rig=new ChannelRig();
                rig.Serve(end);
                Must((string)rig.output["state"]=="CLOSED" && !(bool)rig.output["had_input"] &&
                    rig.sessions.Count==0 && rig.observed==0,"close/EOF cannot arm");
            }
            rig=new ChannelRig();
            try { rig.Serve("status","replay","close"); throw new Exception("accepted stale token"); }
            catch(InvalidDataException e) {
                Must(e.Message=="COMBAT_BAD_REQUEST" && rig.sessions.Count==1 &&
                    rig.actions==0 && rig.observed==0,"reject replay before handshake");
            }
            foreach(bool cancel in new[]{true,false}) {
                rig=new ChannelRig{cancel=cancel,wrongUp=!cancel};
                try { rig.Serve("run combat","after-review","close"); throw new Exception("missing failure"); }
                catch(Exception e) {
                    Must(cancel ? e is OperationCanceledException : e is IOException,"failure propagated");
                    Must(rig.actions==1 && rig.stops==1 && rig.sessions.Count==1 &&
                        rig.rounds.Count==0 && (int)rig.output["submitted"]==1 &&
                        (int)rig.output["completed"]==0 && true.Equals(rig.output["released"]),
                        "stop without another attempt");
                }
            }
        }
    }
    static void WaitTests()
    {
        // A late line must not be accepted when the guard cancels or time runs out.
        foreach(bool cancel in new[]{false,true}) {
            using(var resume=new ManualResetEvent(false))
            using(var done=new ManualResetEvent(false)) {
                try {
                    string line=CombatChannel.Wait(delegate {
                        resume.WaitOne(); done.Set(); return "late";
                    },delegate {
                        if(cancel) throw new OperationCanceledException();
                    },cancel?1000:20);
                    Must(!cancel && line==null,"blocked read timeout");
                } catch(OperationCanceledException) { Must(cancel,"unexpected cancellation"); }
                finally { resume.Set(); Must(done.WaitOne(2000),"release simulated reader"); }
            }
        }
    }
    static void TestLocalConfiguration()
    {
        foreach(string input in new[]{null,"","game",@"\\server\games",@"..\game"}) {
            try { GameLauncher.ResolveGame(input); throw new Exception("Accepted unsafe path"); }
            catch(InvalidOperationException) { }
        }
        string root=Path.Combine(Path.GetTempPath(),"Dragon Configuration "+Guid.NewGuid().ToString("N"));
        string path=Path.Combine(root,"board-id.txt");
        Directory.CreateDirectory(root);
        try {
            try { DragonLink.Bind(path,()=>"BAD"); throw new Exception("Invalid binding"); }
            catch(FormatException) { }
            if(File.Exists(path)) throw new Exception("Invalid ID persisted");
            DragonLink.Bind(path,()=>"0123456789ABCDEF");
            try {
                DragonLink.Bind(path,delegate{throw new Exception("Existing binding should reject before discovery");});
                throw new Exception("Binding overwritten");
            } catch(IOException) { }
            if(File.ReadAllText(path)!="0123456789ABCDEF") throw new Exception("Wrong binding");
            foreach(string name in new[]{"YuanShen","GenshinImpact"}) {
                string exe=Path.Combine(root,name+".exe");
                string data=Path.Combine(root,name+"_Data");
                File.WriteAllBytes(exe,new byte[0]);
                try { GameLauncher.ResolveGame(root); throw new Exception("Missing data accepted"); }
                catch(FileNotFoundException) { }
                Directory.CreateDirectory(data);
                if(GameLauncher.ResolveGame(root)!=exe) throw new Exception("Valid layout rejected");
                File.Delete(exe);
                Directory.Delete(data);
            }
            Console.WriteLine("Offline configuration: enrollment, privacy, launch path and client layouts passed");
        } finally {
            File.Delete(path);
            foreach(string name in new[]{"YuanShen","GenshinImpact"}) {
                File.Delete(Path.Combine(root,name+".exe"));
                string dir=Path.Combine(root,name+"_Data");
                if(Directory.Exists(dir)) Directory.Delete(dir);
            }
            Directory.Delete(root);
        }
    }
    static void RejectAim(int tx,int ty,int x,int y,bool arrived)
    {
        try { Game.ValidateAim(tx,ty,1024,768,x,y,arrived); }
        catch(OperationCanceledException) { return; }
        throw new Exception("Invalid pointer location accepted");
    }
    // Only delegates over simulated states. No game or device is touched.
    static void Main()
    {
        TestLocalConfiguration();
        int launches=0;
        bool running=false;
        var output=new Dictionary<string,object>();
        Action start=delegate { launches++; running=true; };
        GameLauncher.Ensure(output,()=>running,start,()=>false);
        if(launches!=1 || (bool)output["reused"] || (bool)output["game_foreground"] ||
           !(bool)output["launch_requested"] || !(bool)output["game_running"]) throw new Exception("first");
        output.Clear();
        GameLauncher.Ensure(output,()=>running,start,()=>true);
        if(launches!=1 || !(bool)output["reused"] || !(bool)output["game_foreground"] ||
           (bool)output["launch_requested"]) throw new Exception("reuse");
        output.Clear();
        try {
            GameLauncher.Ensure(output,()=>false,delegate{throw new OperationCanceledException();},()=>true);
            throw new Exception("cancellation ignored");
        } catch(OperationCanceledException) {
            if(output.ContainsKey("game_running")) throw new Exception("false success");
        }
        Console.WriteLine("Offline launcher: initial start, reuse and cancellation passed");
        Game.ValidateAim(6,6,1024,768,13,6,false);
        Game.ValidateAim(1017,761,1024,768,1023,755,true);
        RejectAim(5,25,80,40,false);
        RejectAim(50,762,80,40,false);
        RejectAim(90,85,96,91,false);
        RejectAim(72,80,79,80,true);
        RejectAim(72,80,72,73,true);
        Console.WriteLine("Offline Alt target: bounds, minimum motion and arrival tolerance passed");
        ChannelRig.Test();
        WaitTests();
        Console.WriteLine("Offline combat channel: fresh sessions, close, EOF, replay, cancel, timeout and bad receipt passed");
    }
}
