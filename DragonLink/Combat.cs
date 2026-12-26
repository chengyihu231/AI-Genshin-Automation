using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

// Local, finite, single-target basic attacks. No aim, movement, skills or retries.
// All coordinates are client-relative, normalized to the 1600x900 HUD layout.
internal sealed class Combat
{
    internal const int Duration=4000, Period=50, TapLimit=8, Gap=420, MaxAge=120;
    const int Reserve=150;
    internal static readonly List<Step> Tap=Step.Parse(Encoding.UTF8.GetBytes(
        "{\"steps\":[{\"button\":\"left\",\"ms\":60}]}"));

    public static object Preview()
    {
        return new {reason="offline_preview", duration_ms=Duration, interval_ms=Period,
            max_taps=TapLimit, min_gap_ms=Gap, max_frame_ms=MaxAge, min_hp_pct=55,
            step=Tap[0].Preview(1)};
    }

    readonly Func<long> now;
    readonly Func<Hud> read;
    readonly Action guard;
    readonly Action<int> sleep;
    readonly List<long> times=new List<long>();
    readonly Dictionary<string,int> counts=new Dictionary<string,int>();
    readonly List<object> events=new List<object>();
    long start, captured, lastCapture=-1, lastChange, firstDecision=-1, nextTap, decisionFrame;
    int taps, visible, healthy, barFrames, changes, peak, sameTarget;
    int? lowest;
    Hud last, previous;
    uint? observedMotion;
    string reason="time_limit";
    bool ended;

    public Combat(Func<long> clock,Func<Hud> readFrame,Action check,Action<int> wait)
    {
        now=clock; read=readFrame; guard=check; sleep=wait;
    }

    // Null return is a valid target. Every other result blocks a tap.
    string Block(Hud h)
    {
        if(!h.Visible) return "hud_unknown";
        if(!h.Healthy) return "low_hp";
        if(peak-h.hp_pct.Value>=12) return "hp_drop";
        if(previous!=null && previous.slot!=h.slot) return "slot_changed";
        if(h.bars!=1) return h.bars==0 ? "no_bar" : "multiple_bars";
        if(!h.target_x.HasValue || !h.target_y.HasValue ||
           Math.Abs(h.target_x.Value-800)>215 || h.target_y<175 || h.target_y>570)
            return "off_center";
        if(previous!=null && (Math.Abs(previous.target_x.Value-h.target_x.Value)>65 ||
                              Math.Abs(previous.target_y.Value-h.target_y.Value)>50))
            return "target_changed";
        return null;
    }

    string Sample()
    {
        guard();
        long prior=lastCapture;
        captured=lastCapture=now();
        last=read();
        guard();
        long end=now();
        times.Add(end-captured);
        if(last.Visible) {
            if(observedMotion.HasValue && observedMotion.Value!=last.motion) changes++;
            observedMotion=last.motion;
            visible++;
            if(last.Healthy) healthy++;
            if(last.bars>0) barFrames++;
            int hp=last.hp_pct.Value;
            lowest=Math.Min(lowest??hp,hp);
            peak=Math.Max(peak,hp);
        }
        if(end-captured>MaxAge || (prior>=0 && captured-prior>250)) return "slow_frame";
        if(end-start>=Duration-Reserve) return "time_limit";
        return Block(last);
    }

    // PLAN can stall. Inspect another frame while the board is still idle.
    // Never capture from a firmware heartbeat or hold a button while reading.
    sealed class Veto : Exception {}
    void RefreshBeforeSend()
    {
        decisionFrame=captured;
        string block=Sample();
        if(block==null && now()-decisionFrame>MaxAge) block="stale_decision";
        if(block!=null) {
            reason=block;
            throw new Veto();
        }
        previous=last;
    }

    void CheckDeadline()
    {
        long at=now();
        if(at-start>=Duration-Reserve) reason="time_limit";
        else if(at-decisionFrame>MaxAge) reason="stale_decision";
        else return;
        throw new Veto();
    }

    void Record(string state)
    {
        if(!counts.ContainsKey(state)) {
            counts[state]=0;
            events.Add(new {ms=captured-start,state=state,hud=last});
        }
        counts[state]++;
    }

    // A null session is a read-only observation. Continue collecting diagnostics
    // after a veto, but the shadow policy never rearms within the same call.
    public object Run(Session session)
    {
        start=now();
        long due=start;
        while(now()-start<Duration-Reserve) {
            guard();
            long delay=due-now();
            if(delay>0) { sleep((int)Math.Min(10,delay)); continue; }
            string block=Sample();
            due=captured+Period;
            if(!ended && block==null) {
                if(previous==null) lastChange=captured;
                else if(previous.motion!=last.motion) lastChange=captured;
                else if(captured-lastChange>=180) block="frozen";
            }
            if(block!=null && !ended) { reason=block; ended=true; }
            if(ended) {
                Record(block??"observation_only");
                if(session!=null) break;
                continue;
            }
            bool moving=previous!=null && previous.motion!=last.motion;
            previous=last;
            sameTarget++;
            if(sameTarget<2 || !moving || now()<nextTap) {
                Record(!moving || sameTarget<2 ? "confirming" : "recovery");
                continue;
            }
            if(firstDecision<0) firstDecision=now()-start;
            Record("eligible");
            long decision=now();
            if(session!=null) {
                try {
                    session.Execute(Tap,true,RefreshBeforeSend,CheckDeadline);
                } catch(Veto) { Record(reason); break; }
                if(session.Pending || session.Released!=true ||
                   session.Submitted!=taps+1 || session.Completed!=taps+1)
                    throw new InvalidOperationException("COMBAT_RELEASE_UNCERTAIN");
            }
            taps++;
            events.Add(new {ms=decision-start,state=session==null?"would_tap":"released",
                            plan_to_down_ms=session==null?(long?)null:session.LastDownMs,
                            cycle_ms=now()-decision,hp=last.hp_pct});
            nextTap=now()+Gap;
            sameTarget=0;
            if(taps>=TapLimit) {
                reason="tap_limit";
                ended=true;
                if(session!=null) break;
            }
        }
        guard();
        times.Sort();
        return new {reason=reason, shadow=session==null, elapsed_ms=now()-start,
            samples=times.Count, hud_frames=visible, healthy_frames=healthy,
            bar_frames=barFrames, min_hp_pct=lowest, changed_frames=changes,
            frame_p95_ms=times.Count==0 ? -1 : times[(times.Count*95-1)/100],
            first_decision_ms=firstDecision, decisions=taps, states=counts, last=last, events=events};
    }

    public static object Observe(IntPtr window,Action check,Session session)
    {
        using(var source=new ClientCapture(window,check)) {
            var reader=new HudReader(source.Width,source.Height);
            var timer=Stopwatch.StartNew();
            var loop=new Combat(()=>timer.ElapsedMilliseconds,()=>reader.Read(source.Grab()),check,Thread.Sleep);
            return loop.Run(session);
        }
    }
}
