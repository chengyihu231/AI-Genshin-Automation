using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

interface IWire : IDisposable
{
    void Send(string line);
    string Poll();
}

sealed class Session
{
    readonly IWire wire;
    readonly Action guard;
    readonly Action checkPointer;
    readonly Action<Step,bool> checkAim;
    bool requirePointer;
    readonly Stopwatch timer = Stopwatch.StartNew();
    readonly string sid = Guid.NewGuid().ToString("N").Substring(0,8).ToUpperInvariant();
    public readonly List<string> Receipts = new List<string>();
    public int Submitted, Completed;
    public long LastDownMs {get; private set;}
    public bool? Released;
    string boardId;
    public bool Pending;
    public Session(IWire w, Action check, Action pointer=null, Action<Step,bool> aim=null)
    { wire=w; guard=check; checkPointer=pointer; checkAim=aim; }

    string Wait(int timeout, int seq, string desired, bool stopping=false, Func<string,bool> matches=null)
    {
        long deadline=timer.ElapsedMilliseconds+timeout, pulse=timer.ElapsedMilliseconds+80;
        while(timer.ElapsedMilliseconds<deadline) {
            if(!stopping) guard();
            if(!stopping && requirePointer) checkPointer();
            string s=wire.Poll();
            if(s!=null) {
                if(!s.StartsWith("DR1 ",StringComparison.Ordinal)) continue;
                string printable=System.Text.RegularExpressions.Regex.Replace(s,@"(DR1 READY \S+ )\S+", "$1[board]");
                Receipts.Add(printable);
                if(s.StartsWith("DR1 ERR ")) throw new IOException(s);
                if(matches==null ? s==desired : matches(s)) return s;
                if(stopping) continue; // a previous DOWN/UP may already be in the buffer
                throw new IOException("Unexpected board reply: "+printable);
            }
            if(seq>0 && timer.ElapsedMilliseconds>=pulse) {
                wire.Send("DR1 KEEP "+sid+" "+seq);
                pulse=timer.ElapsedMilliseconds+80;
            }
            Thread.Sleep(5);
        }
        throw new TimeoutException("Board did not confirm the request; no replay");
    }

    public void Connect(string uid)
    {
        boardId=null;
        guard();
        wire.Send("DR1 HELLO "+sid);
        Wait(1400,0,"DR1 READY "+sid+" "+uid+" 1.0");
        wire.Send("DR1 STATE "+sid);
        Wait(600,0,"DR1 STATE "+sid+" IDLE");
        boardId=uid;
    }

    // A first-use handshake reads the device ID but does not unlock Execute or Probe.
    public string IdentifyForBinding()
    {
        boardId=null;
        guard();
        wire.Send("DR1 HELLO "+sid);
        string pattern=@"\ADR1 READY "+sid+@" [0-9A-F]{16} 1\.0\z";
        var ready=Wait(1400,0,null,false,s=>System.Text.RegularExpressions.Regex.IsMatch(s,pattern));
        wire.Send("DR1 STATE "+sid);
        Wait(600,0,"DR1 STATE "+sid+" IDLE");
        return ready.Split(' ')[3];
    }

    public void Stop()
    {
        wire.Send("DR1 STOP");
        Wait(650,0,"DR1 STOPPED",true);
        Released=true;
        Pending=false;
    }

    public void Probe()
    {
        if(boardId==null) throw new InvalidOperationException("Handshake required");
        Pending=true;
        try {
            wire.Send("DR1 PROBE "+sid);
            Wait(550,1,"DR1 DOWN "+sid+" 1");
            Wait(1100,1,"DR1 UP "+sid+" 1 DONE");
            Pending=false;
            Released=true;
        } finally {
            if(Pending) { try { Stop(); } catch { } }
        }
    }

    public void Execute(List<Step> steps,bool send,Action beforeSend=null,Action checkDeadline=null)
    {
        if(boardId==null) throw new InvalidOperationException("Handshake required");
        try { Process(steps,send,beforeSend,checkDeadline); }
        finally {
            if(Pending) {
                try { Stop(); }
                catch { /* The original error and Pending flag must survive. */ }
            }
        }
    }

    void Process(List<Step> steps,bool send,Action beforeSend,Action checkDeadline)
    {
        long planning=timer.ElapsedMilliseconds;
        // Repeated decisions on the same connection share a firmware sequence.
        int offset=Submitted;
        if(offset!=Completed || Pending) throw new InvalidOperationException("Incomplete prior action");
        // Check every report against the physical board before issuing any DO.
        for(int i=0;i<steps.Count;i++) {
            guard();
            var a=steps[i];
            string prefix="DR1 PLAN "+sid+" "+(offset+i+1)+" ";
            wire.Send(prefix+a.Args);
            Wait(700,0,prefix+a.Expected);
        }
        if(!send) return;
        for(int i=0;i<steps.Count;i++) {
            var a=steps[i];
            int seq=offset+i+1;
            string id=sid+" "+seq;
            guard();
            if(beforeSend!=null) { beforeSend(); guard(); }
            requirePointer=a.Buttons!=0 || a.Wheel!=0;
            if(requirePointer) {
                if(checkPointer==null) throw new InvalidOperationException("POINTER_CHECK_REQUIRED");
                checkPointer();
            }
            if(a.AltClick) {
                if(checkAim==null) throw new InvalidOperationException("ALT_TARGET_CHECK_REQUIRED");
                checkAim(a,false);
            }
            guard();
            if(checkDeadline!=null) checkDeadline();
            Pending=true;
            Released=null;
            wire.Send("DR1 DO "+id+" "+a.Args);
            Submitted++;
            Wait(550,seq,"DR1 DOWN "+id);
            LastDownMs=timer.ElapsedMilliseconds-planning;
            if(a.AltClick) {
                Wait(a.Ms+100,seq,"DR1 AIM "+id);
                guard();
                checkPointer();
                checkAim(a,true);
                guard();
                wire.Send("DR1 CLICK "+id);
            }
            Wait(a.AltClick ? 550 : a.Ms+550,seq,"DR1 UP "+id+" DONE");
            Released=true;
            requirePointer=false;
            Pending=false;
            Completed++;
            long until=timer.ElapsedMilliseconds+a.Gap;
            while(timer.ElapsedMilliseconds<until) {
                guard();
                Thread.Sleep(5);
            }
        }
    }
}
