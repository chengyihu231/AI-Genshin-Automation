using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

sealed class Pico : IWire
{
    readonly SerialPort port;
    string pending="";
    public static string Discover()
    {
        const string prefix=@"USB\VID_239A&PID_80F4&MI_00\";
        var ports=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var search=new ManagementObjectSearcher("SELECT Name,PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass='Ports'"))
        using(var results=search.Get())
        foreach(ManagementObject item in results) {
            var id=item["PNPDeviceID"] as string;
            if(id==null || !id.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) continue;
            var m=Regex.Match((string)item["Name"]??"", @"\((COM\d+)\)");
            if(m.Success) ports.Add(m.Groups[1].Value);
        }
        if(ports.Count!=1) throw new IOException("Expected exactly one USB Pico CDC port, found "+ports.Count);
        return ports.Single();
    }
    public Pico(string name)
    {
        port=new SerialPort(name,115200) { DtrEnable=true, WriteTimeout=180, ReadTimeout=120 };
        try { port.Open(); Thread.Sleep(160); port.DiscardInBuffer(); }
        catch { port.Dispose(); throw; }
    }
    public void Send(string s) { port.Write(s+"\n"); }
    public string Poll()
    {
        if(port.BytesToRead>0) pending+=port.ReadExisting();
        if(pending.Length>4096) throw new IOException("Oversize serial response");
        int end=pending.IndexOf('\n');
        if(end<0) return null;
        string line=pending.Substring(0,end).TrimEnd('\r');
        pending=pending.Substring(end+1);
        return line;
    }
    public void Dispose() { port.Dispose(); }
}

sealed class Game
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd,ref Point p);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Rect r);
    readonly IntPtr window;
    public IntPtr Window { get { return window; } }
    readonly uint pid;
    readonly EventWaitHandle cancel;
    public static volatile bool Interrupt;
    public Game(EventWaitHandle ev)
    {
        cancel=ev;
        window=GetForegroundWindow();
        var title=new StringBuilder(128);
        GetWindowThreadProcessId(window,out pid);
        GetWindowText(window,title,title.Capacity);
        if(window==IntPtr.Zero || pid==0 || !(title.ToString()=="原神" || title.ToString()=="Genshin Impact"))
            throw new InvalidOperationException("GAME_NOT_FOREGROUND");
        using(var p=Process.GetProcessById((int)pid)) {
            if(!new[]{"YuanShen","GenshinImpact"}.Contains(p.ProcessName,StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("GAME_NOT_FOREGROUND");
        }
    }
    public static bool Active()
    {
        try { new Game(null); return true; } catch { return false; }
    }
    Point ClientCursor(out Rect rect)
    {
        Point cursor;
        if(!GetCursorPos(out cursor) || GetAncestor(WindowFromPoint(cursor),2)!=window ||
           !ScreenToClient(window,ref cursor) || !GetClientRect(window,out rect) ||
           cursor.X<rect.Left || cursor.X>=rect.Right || cursor.Y<rect.Top || cursor.Y>=rect.Bottom)
            throw new OperationCanceledException("CURSOR_OUTSIDE_GAME");
        return cursor;
    }
    public void CheckPointer()
    {
        Rect rect;
        ClientCursor(out rect);
    }
    public void CheckCombatPointer()
    {
        Rect rect;
        Point p=ClientCursor(out rect);
        if(Math.Abs(p.X-rect.Right/2)>rect.Right/16 || Math.Abs(p.Y-rect.Bottom/2)>rect.Bottom/16)
            throw new OperationCanceledException("COMBAT_CURSOR_NOT_CENTERED");
    }
    Point target;
    Rect aimRect;
    internal static void ValidateAim(int tx,int ty,int width,int height,int x,int y,bool arrived)
    {
        const int tolerance=6;
        int dx=Math.Abs(x-tx),dy=Math.Abs(y-ty);
        if(tx<tolerance || ty<tolerance || tx>=width-tolerance || ty>=height-tolerance ||
           (!arrived && Math.Max(dx,dy)<=tolerance))
            throw new OperationCanceledException("ALT_TARGET_OUT_OF_RANGE");
        if(arrived && (dx>tolerance || dy>tolerance))
            throw new OperationCanceledException("ALT_TARGET_MISSED");
    }
    public void CheckAim(Step step,bool arrived)
    {
        Rect rect;
        Point cursor=ClientCursor(out rect);
        // Only attempt this gesture on a calibrated 1:1 menu cursor.
        // Acceleration, recentering or a missed frame must cancel the click.
        if(!arrived) {
            aimRect=rect;
            target.X=cursor.X+step.X;
            target.Y=cursor.Y+step.Y;
        } else if(aimRect.Right!=rect.Right || aimRect.Bottom!=rect.Bottom)
            throw new OperationCanceledException("ALT_WINDOW_RESIZED");
        ValidateAim(target.X,target.Y,rect.Right,rect.Bottom,cursor.X,cursor.Y,arrived);
    }
    // Latch cancellation even while discovery, CDC open or serial I/O is blocking.
    public void Monitor(object ignored)
    {
        uint current;
        if(GetAsyncKeyState(0x7B)<0 || GetForegroundWindow()!=window ||
           GetWindowThreadProcessId(window,out current)==0 || current!=pid) Interrupt=true;
    }
    public void Check()
    {
        uint current;
        if(Interrupt || cancel.WaitOne(0) || GetAsyncKeyState(0x7B)<0)
            throw new OperationCanceledException("CANCELLED");
        if(GetForegroundWindow()!=window || GetWindowThreadProcessId(window,out current)==0 || current!=pid)
            throw new OperationCanceledException("GAME_LOST_FOCUS");
    }
}

// Opening the installed game never uses a keystroke, mouse event, or serial port.
static class GameLauncher
{
    // Only an explicitly configured local game directory is considered.
    // Never take an executable path, parameters or a command from an action.
    internal static string ResolveGame(string folder)
    {
        if(string.IsNullOrWhiteSpace(folder))
            throw new InvalidOperationException("Set GENSHIN_GAME_DIR or start the game manually");
        if(!Regex.IsMatch(folder,@"\A[A-Za-z]:[\\/][^:\x00-\x1F]*\z"))
            throw new InvalidOperationException("GENSHIN_GAME_DIR must be an absolute local directory");
        string root=Path.GetFullPath(folder);
        if(new DriveInfo(Path.GetPathRoot(root)).DriveType!=DriveType.Fixed)
            throw new InvalidOperationException("Game directory must be on a local fixed drive");
        string selected=null;
        foreach(var name in new[]{"YuanShen","GenshinImpact"}) {
            string candidate=Path.Combine(root,name+".exe");
            if(!File.Exists(candidate) || !Directory.Exists(Path.Combine(root,name+"_Data"))) continue;
            if(selected!=null) throw new InvalidOperationException("Ambiguous installation; start the game manually");
            if((File.GetAttributes(candidate)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException("Linked executable; start the game manually");
            selected=candidate;
        }
        if(selected==null) throw new FileNotFoundException("GAME_INSTALL_NOT_FOUND");
        return selected;
    }
    static bool Running()
    {
        foreach(var name in new[]{"YuanShen","GenshinImpact"}) {
            var matches=Process.GetProcessesByName(name);
            foreach(var p in matches) p.Dispose();
            if(matches.Length>0) return true;
        }
        return false;
    }
    static void Start()
    {
        var exe=ResolveGame(Environment.GetEnvironmentVariable("GENSHIN_GAME_DIR"));
        var info=new ProcessStartInfo(exe) {
            UseShellExecute=true, WorkingDirectory=Path.GetDirectoryName(exe), WindowStyle=ProcessWindowStyle.Normal
        };
        using(var started=Process.Start(info)) { }
    }
    internal static void Ensure(Dictionary<string,object> output,Func<bool> running,Action start,Func<bool> foreground)
    {
        bool active=running();
        output["reused"]=active;
        output["launch_requested"]=false;
        if(!active) {
            output["launch_requested"]=true;
            start();
            var clock=Stopwatch.StartNew();
            while(!running() && clock.ElapsedMilliseconds<7500) Thread.Sleep(150);
        }
        if(!running()) throw new InvalidOperationException("LAUNCH_NOT_CONFIRMED");
        output["game_running"]=true;
        output["game_foreground"]=foreground();
    }
    public static void Open(Dictionary<string,object> output)
    {
        using(var gate=new Mutex(false,@"Local\DragonLink.v1.StartGenshin")) {
            bool owns;
            try { owns=gate.WaitOne(0); } catch(AbandonedMutexException) { owns=true; }
            if(!owns) throw new IOException("LAUNCH_IN_PROGRESS");
            try { Ensure(output,Running,Start,Game.Active); }
            finally { gate.ReleaseMutex(); }
        }
    }
}

// Private, inherited stdin/stdout only. No listener, detached service or replay.
// Keep the CDC handle, but give each request a new firmware SID and counters.
static class CombatChannel
{
    const int IdleMs=30000, TotalMs=120000, MaxRequests=10;

    static string ReadLine()
    {
        var line=new StringBuilder();
        for(;;) {
            int c=Console.In.Read();
            if(c<0) return null;
            if(c=='\n') return line.ToString().TrimEnd('\r');
            if(line.Length>=64) throw new FormatException("COMBAT_BAD_REQUEST");
            line.Append((char)c);
        }
    }

    // A blocking console read must not prevent cancellation while waiting.
    internal static string Wait(Func<string> read,Action check,int timeout)
    {
        string line=null;
        Exception error=null;
        var reader=new Thread(new ThreadStart(delegate {
            try {line=read();} catch(Exception ex) {error=ex;}
        })) {IsBackground=true};
        var timer=Stopwatch.StartNew();
        reader.Start();
        while(!reader.Join(10)) {
            check();
            if(timer.ElapsedMilliseconds>=timeout) return null;
        }
        check();
        if(error!=null) throw error;
        return timer.ElapsedMilliseconds>=timeout ? null:line;
    }

    internal static void Serve(IWire wire,string uid,Action check,Action pointer,
        Func<Session,object> observe,Dictionary<string,object> output,long coldMs,
        Func<string> read,Action<Dictionary<string,object>> emit)
    {
        var lifetime=Stopwatch.StartNew();
        bool used=false;
        long allowAfter=0;
        for(int i=0;i<MaxRequests;i++) {
            check();
            int wait=(int)Math.Min(IdleMs,TotalMs-lifetime.ElapsedMilliseconds);
            if(wait<=0) break;
            string token=Guid.NewGuid().ToString("N");
            var ready=new Dictionary<string,object> {
                {"ok",true},{"mode","combat-ready"},{"request",i+1},{"token",token},
                {"idle_ms",wait},{"cold_setup_ms",coldMs},{"board","RP2040"}
            };
            emit(ready);
            string command=Wait(read,check,wait);
            if(command==null || command=="close") break;
            if(lifetime.ElapsedMilliseconds>=TotalMs) break;
            bool shadow=command=="watch "+token;
            bool status=command=="status "+token;
            if(!shadow && !status && command!="run combat "+token)
                throw new InvalidDataException("COMBAT_BAD_REQUEST");
            if(!shadow && !status && lifetime.ElapsedMilliseconds<allowAfter)
                throw new InvalidDataException("COMBAT_REVIEW_REQUIRED");
            check();
            var setup=Stopwatch.StartNew();
            var session=new Session(wire,check,pointer);
            var r=new Dictionary<string,object> {
                {"mode",shadow?"watch":status?"status":"run"},{"request",i+1},
                {"connection_reused",true},{"board","RP2040"},{"protocol","1.0"}
            };
            try {
                session.Connect(uid);
                r["board_setup_ms"]=setup.ElapsedMilliseconds;
                check();
                if(setup.ElapsedMilliseconds>350) throw new TimeoutException("COMBAT_STARTUP_DELAY");
                if(status) r["state"]="IDLE";
                else r["vision"]=observe(shadow?null:session);
                if(session.Pending || session.Submitted!=session.Completed ||
                   (session.Submitted>0 && session.Released!=true))
                    throw new IOException("COMBAT_RELEASE_UNCERTAIN");
            } catch {
                output["submitted"]=session.Submitted;
                output["completed"]=session.Completed;
                output["released"]=session.Released;
                if(session.Pending) output["stop_unconfirmed"]=true;
                throw;
            }
            r["ok"]=true;
            r["submitted"]=session.Submitted;
            r["completed"]=session.Completed;
            r["released"]=session.Released;
            r["replies"]=session.Receipts;
            if(session.Submitted>0) {
                used=true;
                output["released"]=true;
                allowAfter=lifetime.ElapsedMilliseconds+Combat.Gap;
            }
            emit(r);
        }
        output["state"]="CLOSED";
        output["had_input"]=used;
    }

    internal static void Run(IWire wire,string uid,Game game,Dictionary<string,object> output,long coldMs)
    {
        Serve(wire,uid,game.Check,game.CheckCombatPointer,
            s=>Combat.Observe(game.Window,game.Check,s),output,coldMs,ReadLine,
            delegate(Dictionary<string,object> r) {
                Console.WriteLine(new JavaScriptSerializer().Serialize(r));
                Console.Out.Flush();
            });
    }
}

static class DragonLink
{
    internal static void Bind(string path,Func<string> identify)
    {
        if(File.Exists(path)) throw new IOException("ALREADY_BOUND: inspect board-id.txt before changing devices");
        var uid=identify();
        if(!Regex.IsMatch(uid,@"\A[0-9A-F]{16}\z")) throw new FormatException("Invalid board identifier");
        // CreateNew fails if another process bound a board during the handshake.
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
            var bytes=Encoding.ASCII.GetBytes(uid);
            file.Write(bytes,0,bytes.Length);
        }
    }
    const string StopName=@"Local\DragonLink.v1.Stop", AckName=@"Local\DragonLink.v1.Released";
    const string IdleName=@"Local\DragonLink.v1.NotSent";
    static readonly Dictionary<string,object> result=new Dictionary<string,object>();
    static List<Step> Input()
    {
        if(!Console.IsInputRedirected) throw new FormatException("Pipe UTF-8 JSON on stdin");
        using(var stream=Console.OpenStandardInput())
        using(var data=new MemoryStream()) {
            var buf=new byte[1024];
            int n;
            while((n=stream.Read(buf,0,buf.Length))>0) {
                data.Write(buf,0,n);
                if(data.Length>8192) throw new FormatException("Batch too large");
            }
            return Step.Parse(data.ToArray());
        }
    }
    static bool SignalRun()
    {
        EventWaitHandle stop;
        if(!EventWaitHandle.TryOpenExisting(StopName,out stop)) return false;
        using(stop) {
            using(var ack=EventWaitHandle.OpenExisting(AckName))
            using(var idle=EventWaitHandle.OpenExisting(IdleName)) {
                stop.Set();
                result["stop_requested"]=true;
                int state=WaitHandle.WaitAny(new WaitHandle[]{ack,idle},3000);
                if(state==WaitHandle.WaitTimeout) throw new TimeoutException("Stop requested; release unconfirmed");
                if(state==0) result["released"]=true;
                else result["stopped_before_input"]=true;
            }
        }
        return true;
    }
    static void Board(string mode,List<Step> steps,Action check,Action pointer,Action<Step,bool> aim=null,Game visionGame=null)
    {
        var setup=Stopwatch.StartNew();
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"board-id.txt");
        if(mode=="bind") {
            Bind(path,delegate {
                string detected=Pico.Discover();
                using(var device=new Pico(detected)) {
                    var enrollment=new Session(device,check);
                    return enrollment.IdentifyForBinding();
                }
            });
            result["bound"]=true;
            result["state"]="IDLE";
            return;
        }
        if(!File.Exists(path)) throw new IOException("BOARD_NOT_BOUND: connect one Pico and run DragonLink.exe bind");
        string uid=File.ReadAllText(path).Trim().ToUpperInvariant();
        if(!Regex.IsMatch(uid,@"\A[0-9A-F]{16}\z")) throw new FormatException("Invalid local board binding");
        string name=Pico.Discover();
        result["port"]=name;
        check();
        using(var wire=new Pico(name)) {
            var session=new Session(wire,check,pointer,aim);
            try {
                session.Connect(uid);
                result["board"]="RP2040";
                result["protocol"]="1.0";
                if(mode=="combat-session") {
                    if(setup.ElapsedMilliseconds>3500) throw new TimeoutException("COMBAT_STARTUP_DELAY");
                    CombatChannel.Run(wire,uid,visionGame,result,setup.ElapsedMilliseconds);
                    return;
                }
                if(mode=="stop") session.Stop();
                else if(mode=="probe") {
                    session.Probe();
                    result["neutral_hid"]=true;
                }
                else if(mode=="status") result["state"]="IDLE";
                else if(mode=="combat-run" || mode=="combo-run" || mode=="story-run") {
                    result["board_setup_ms"]=setup.ElapsedMilliseconds;
                    check();
                    if(setup.ElapsedMilliseconds>3500)
                        throw new TimeoutException(mode=="story-run"?"STORY_STARTUP_DELAY":"COMBAT_STARTUP_DELAY");
                    result["vision"]=mode=="story-run"
                        ? Story.Observe(visionGame.Window,check,session)
                        : Combat.Observe(visionGame.Window,check,session,mode=="combo-run");
                }
                else session.Execute(steps,mode=="run");
            } finally {
                if(mode!="combat-session") {
                    if(session.Pending) result["stop_unconfirmed"]=true;
                    result["submitted"]=session.Submitted;
                    result["completed"]=session.Completed;
                    result["released"]=session.Released;
                    result["replies"]=session.Receipts;
                }
            }
        }
    }
    static void Execute(string mode)
    {
        if(mode=="combat-selftest") {
            result["mode"]=mode;
            result["vision"]=Combat.SelfTest();
            return;
        }
        if(mode=="combat-preview" || mode=="combo-preview" || mode=="story-preview") {
            result["mode"]="preview";
            result["vision"]=mode=="story-preview"?Story.Preview():Combat.Preview(mode=="combo-preview");
            return;
        }
        bool vision=mode=="watch" || mode=="route" || mode=="combat-run" || mode=="combo-run" || mode=="combat-session" ||
                    mode=="story-watch" || mode=="story-run";
        if(vision) ClientCapture.EnableDpiAwareness();
        if(!vision && !new[]{"open","preview","plan","status","probe","run","stop","bind"}.Contains(mode))
            throw new ArgumentException("Usage: DragonLink.exe open|preview|plan|status|probe|run|stop|bind|watch|route|combat-preview|combat-run|combat-session|combo-preview|combo-run|story-preview|story-watch|story-run");
        result["mode"]=(mode=="combat-run" || mode=="combo-run" || mode=="story-run")?"run":mode;
        if(mode=="open") { GameLauncher.Open(result); return; }
        var steps=new List<Step>();
        if(mode=="preview" || mode=="plan" || mode=="run") {
            steps=Input();
            result["steps"]=steps.Select((s,i)=>s.Preview(i+1)).ToArray();
        }
        if(mode=="preview") return;
        if(mode=="stop" && SignalRun()) return;
        using(var gate=new Mutex(false,@"Local\DragonLink.v1.Port")) {
            bool owns;
            try { owns=gate.WaitOne(0); } catch(AbandonedMutexException) { owns=true; }
            if(!owns) {
                if(mode=="stop" && SignalRun()) return;
                throw new IOException("BUSY: command rejected, not queued");
            }
            try {
                if(mode=="run" || vision) {
                    using(var ack=new EventWaitHandle(false,EventResetMode.ManualReset,AckName))
                    using(var idle=new EventWaitHandle(false,EventResetMode.ManualReset,IdleName))
                    using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,StopName)) {
                        ack.Reset();
                        idle.Reset();
                        try {
                            var game=new Game(stop);
                            game.Check();
                            using(var monitor=new Timer(game.Monitor,null,0,12)) {
                                if(mode=="watch")
                                    result["vision"]=Combat.Observe(game.Window,game.Check,null);
                                else if(mode=="route")
                                    result["vision"]=TrailObserver.Observe(game.Window,game.Check);
                                else if(mode=="story-watch")
                                    result["vision"]=Story.Observe(game.Window,game.Check,null);
                                else if(mode=="story-run")
                                    Board(mode,steps,game.Check,null,null,game);
                                else if(mode=="combo-run")
                                    Board(mode,steps,delegate { game.Check(); game.CheckCombatPointer(); },game.CheckCombatPointer,null,game);
                                else if(mode=="combat-run" || mode=="combat-session")
                                    Board(mode,steps,game.Check,game.CheckCombatPointer,null,game);
                                else Board(mode,steps,game.Check,game.CheckPointer,game.CheckAim);
                            }
                        } finally {
                            if(true.Equals(result["released"])) ack.Set();
                            else if(!result.ContainsKey("stop_unconfirmed") && (int)result["submitted"]==0)
                                idle.Set();
                        }
                    }
                } else {
                    Board(mode,steps,delegate{},null);
                    if(mode=="status") result["game_foreground"]=Game.Active();
                }
            } finally { gate.ReleaseMutex(); }
        }
    }
    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Console.OutputEncoding=new UTF8Encoding(false);
        Console.CancelKeyPress+=delegate(object sender,ConsoleCancelEventArgs e){Game.Interrupt=true;e.Cancel=true;};
        result["submitted"]=0;
        result["completed"]=0;
        result["released"]=null;
        int rc=0;
        try { Execute(args.Length==1?args[0]:""); result["ok"]=true; }
        catch(Exception e) {
            result["ok"]=false;
            result["error"]=e.Message;
            rc=1;
        }
        Console.WriteLine(new JavaScriptSerializer().Serialize(result));
        return rc;
    }
}
