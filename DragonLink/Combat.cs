using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

// Local, finite, single-target attacks. Optional E and Q opener. No aim or movement.
// All coordinates are client-relative, normalized to the 1600x900 HUD layout.
internal sealed class Combat
{
    internal const int Duration=4000, Period=25, TapLimit=8, Gap=300, MaxAge=120;
    const int Reserve=150, Acquire=300, MinBarScore=70;
    const int EntryY=175, TrackedY=158, LossWindow=150;
    internal static readonly List<Step> Tap=Step.Parse(Encoding.UTF8.GetBytes(
        "{\"steps\":[{\"button\":\"left\",\"ms\":60}]}"));

    static readonly List<Step> Skill=Step.Parse(Encoding.UTF8.GetBytes(
        "{\"steps\":[{\"keys\":[\"E\"],\"ms\":70}]}"));
    static readonly List<Step> Burst=Step.Parse(Encoding.UTF8.GetBytes(
        "{\"steps\":[{\"keys\":[\"Q\"],\"ms\":70}]}"));
    const string ComboPolicy="eq-normal-v1";
    const int AfterE=710, AfterQ=660, EffectGap=800;

    // Exercise the actual compiled weights, including preprocessing, on two
    // synthetic crops. No window, device discovery, or command execution.
    internal static object SelfTest()
    {
        var net=PatchNet.ForCombat();
        byte[] image=new byte[16*16*4];
        int bg=net.Score(image,16,16,7.5f,7.5f,16,16,PatchNet.Bar);
        for(int y=0;y<16;y++) for(int x=0;x<16;x++) {
            int p=(16*y+x)*4;
            bool line=y>=7 && y<=8 && x>=2 && x<=13;
            bool text=y>=2 && y<=5 && x>=4 && x<=11 && (x+y)%3!=1;
            image[p]=(byte)(text ? 225 : line ? 76 : 48);
            image[p+1]=(byte)(text ? 230 : line ? 71 : 62);
            image[p+2]=(byte)(text ? 244 : line ? 239 : 44);
        }
        int bar=net.Score(image,16,16,7.5f,7.5f,16,16,PatchNet.Bar);
        if(net.ParameterCount!=151586 || bg>=MinBarScore || bar<MinBarScore)
            throw new InvalidOperationException("COMBAT_MODEL_SELFTEST_FAILED");
        return new {model=PatchNet.CombatModel,parameters=net.ParameterCount,reason="synthetic_only",
            cnn_evaluations=2,background_score_pct=bg,bar_score_pct=bar,decisions=0};
    }

    public static object Preview(bool combo=false)
    {
        return new {model=PatchNet.CombatModel,reason="offline_preview", duration_ms=Duration, interval_ms=Period,
            cnn_evaluations=0,cnn_frames=0,
            max_taps=TapLimit, min_gap_ms=Gap, max_frame_ms=MaxAge, min_hp_pct=55,
            min_bar_score_pct=MinBarScore, acquire_ms=Acquire, loss_window_ms=LossWindow,
            entry_y_min=EntryY, tracked_y_min=TrackedY,
            policy=combo ? ComboPolicy : "normal", sequence=combo ? "E Q left*6" : "left*8",
            after_e_ms=combo?AfterE:0, after_q_ms=combo?AfterQ:0, effect_gap_ms=combo?EffectGap:0,
            step=(combo ? Skill : Tap)[0].Preview(1)};
    }

    readonly Func<long> now;
    readonly Func<Hud> read;
    readonly Action guard;
    readonly Action<int> sleep;
    readonly List<long> times=new List<long>();
    readonly Dictionary<string,int> counts=new Dictionary<string,int>();
    readonly List<object> events=new List<object>();
    long start, captured, lastCapture=-1, lastChange, firstTarget=-1, firstDecision=-1, nextTap, decisionFrame;
    int taps, visible, healthy, barFrames, changes, peak, sameTarget;
    int? lowest, initialSlot;
    Hud last, previous, origin, beforeLoss;
    long lossStarted;
    int reacquired, edgeFrames, postTapJumps;
    int evaluations, evaluatedFrames;
    bool locked;
    uint? observedMotion;
    string reason="time_limit";
    bool ended;

    public Combat(Func<long> clock,Func<Hud> readFrame,Action check,Action<int> wait)
    {
        now=clock; read=readFrame; guard=check; sleep=wait;
    }

    static bool Near(Hud a,Hud b,int dx,int dy)
    {
        return Math.Abs(a.target_x.Value-b.target_x.Value)<=dx &&
               Math.Abs(a.target_y.Value-b.target_y.Value)<=dy;
    }

    // Null return is a valid target. Every other result blocks a tap.
    string Block(Hud h,long elapsed)
    {
        if(!h.Visible) return "hud_unknown";
        if(!h.Healthy) return "low_hp";
        if(peak-h.hp_pct.Value>=12) return "hp_drop";
        if(!initialSlot.HasValue) initialSlot=h.slot;
        if(initialSlot!=h.slot) return "slot_changed";
        if(h.bars!=1) return h.bars==0 ? "no_bar" : "multiple_bars";
        if(!h.bar_score_pct.HasValue || h.bar_score_pct<MinBarScore || h.bar_score_pct>100)
            return "bar_uncertain";
        // Only a confirmed track may ride the top edge of HudReader's scan.
        if(!h.target_x.HasValue || !h.target_y.HasValue ||
           Math.Abs(h.target_x.Value-800)>215 || h.target_y<(locked?TrackedY:EntryY) || h.target_y>570)
            return "off_center";
        if(origin!=null && !Near(h,origin,140,230)) return "target_changed";
        if(beforeLoss!=null && !Near(h,beforeLoss,42,80)) return "target_changed";
        if(previous!=null && !Near(h,previous,65,50) &&
           !(locked && Near(h,previous,42,80))) {
            // Serial DO..UP blocks sampling during the hold. A longer step is
            // allowed only on the first recovery frame, never for a PLAN or
            // through occlusion. It earns just one frame of confirmation.
            if(!locked || taps==0 || sameTarget!=0 || beforeLoss!=null || now()>=nextTap ||
               elapsed<60 || elapsed>175 || h.motion==previous.motion ||
               h.bar_score_pct<85 || previous.bar_score_pct<85 ||
               !Near(h,previous,Math.Min(95,(int)elapsed),Math.Min(125,(int)elapsed+25)))
                return "target_changed";
            if(!ended) postTapJumps++;
        }
        if(!ended && h.target_y<EntryY) edgeFrames++;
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
        evaluations+=last.cnn_evaluations;
        if(last.cnn_evaluations>0) evaluatedFrames++;
        if(last.Visible) {
            if(!observedMotion.HasValue || observedMotion.Value!=last.motion) {
                if(observedMotion.HasValue) changes++;
                lastChange=captured;
            }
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
        return Block(last,captured-prior);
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
    public object Run(Session session,bool combo=false)
    {
        int offset=session==null ? 0 : session.Submitted;
        if(session!=null && (session.Pending || session.Completed!=offset))
            throw new InvalidOperationException("COMBAT_RELEASE_UNCERTAIN");
        start=now();
        long due=start, effectUntil=-1, lossDeadline=-1;
        while(now()-start<Duration-Reserve) {
            guard();
            long delay=due-now();
            if(delay>0) { sleep((int)Math.Min(10,delay)); continue; }
            string block=Sample();
            due=captured+Period;
            bool weak=block=="bar_uncertain" && last.bar_score_pct>=0 && last.bar_score_pct<MinBarScore &&
                      last.target_x>=585 && last.target_x<=1015 && last.target_y>=(locked?TrackedY:EntryY) &&
                      last.target_y<=570;
            bool missing=block=="no_bar" || weak;
            if(!ended && !locked) {
                // No PLAN, tap or confirmation credit from an empty or weak frame.
                if(missing && now()-start<Acquire && captured-lastChange<180) {
                    sameTarget=0;
                    Record("acquiring");
                    continue;
                }
                if(block==null && now()-start>=Acquire) block="no_bar";
                if(block==null && origin==null) { firstTarget=captured-start; origin=last; }
            }
            if(!ended && (block==null || (locked && missing)) && captured-lastChange>=180) {
                block="frozen";
                missing=false;
            }
            // A brief missing bar is observation only, never a predicted click.
            // Keep the original deadline and position across one-frame flashes.
            // PLAN vetoes, ambiguity and all safety stops bypass this grace.
            if(!ended && locked && (block==null || missing)) {
                if(beforeLoss==null && missing) {
                    beforeLoss=previous;
                    lossStarted=captured;
                    // A damage number can cover a bar after E or Q. Observe only,
                    // never send from prediction, and do not renew the deadline.
                    lossDeadline=Math.Max(lossStarted+LossWindow,effectUntil);
                }
                if(beforeLoss!=null) {
                    if(now()>=lossDeadline) block=weak?"bar_uncertain":"no_bar";
                    else if(missing) {
                        sameTarget=0;
                        previous=beforeLoss;
                        Record("tracking_gap");
                        continue;
                    }
                }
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
            if(sameTarget<2 || !moving) {
                Record(beforeLoss==null?"confirming":"reconfirming");
                continue;
            }
            locked=true;
            if(beforeLoss!=null) { beforeLoss=null; reacquired++; }
            if(now()<nextTap) { Record("recovery"); continue; }
            if(firstDecision<0) firstDecision=now()-start;
            Record("eligible");
            long decision=now();
            var step=combo && taps==0 ? Skill : combo && taps==1 ? Burst : Tap;
            string action=step==Skill ? "E" : step==Burst ? "Q" : "left";
            if(session!=null) {
                try {
                    session.Execute(step,true,RefreshBeforeSend,CheckDeadline);
                } catch(Veto) { Record(reason); break; }
                if(session.Pending || session.Released!=true ||
                   session.Submitted!=offset+taps+1 || session.Completed!=offset+taps+1)
                    throw new InvalidOperationException("COMBAT_RELEASE_UNCERTAIN");
            }
            taps++;
            events.Add(new {ms=decision-start,state=session==null?"would_tap":"released",action=action,
                            plan_to_down_ms=session==null?(long?)null:session.LastDownMs,
                            cycle_ms=now()-decision,hp=last.hp_pct});
            long up=now()+(session==null ? step[0].Ms : 0);
            effectUntil=step==Tap ? -1 : up+EffectGap;
            nextTap=up+(step==Skill?AfterE:step==Burst?AfterQ:Gap);
            sameTarget=0;
            if(taps>=TapLimit) {
                reason="tap_limit";
                ended=true;
                if(session!=null) break;
            }
        }
        guard();
        times.Sort();
        return new {model=PatchNet.CombatModel,reason=reason, shadow=session==null, elapsed_ms=now()-start,
            policy=combo ? ComboPolicy : "normal", cnn_evaluations=evaluations, cnn_frames=evaluatedFrames,
            samples=times.Count, hud_frames=visible, healthy_frames=healthy,
            bar_frames=barFrames, min_hp_pct=lowest, changed_frames=changes,
            frame_p95_ms=times.Count==0 ? -1 : times[(times.Count*95-1)/100],
            first_target_ms=firstTarget, first_decision_ms=firstDecision,
            confirm_ms=firstDecision<0 ? -1 : firstDecision-firstTarget,
            decisions=taps, reacquired=reacquired, edge_frames=edgeFrames, post_tap_jumps=postTapJumps,
            states=counts, last=last, events=events};
    }

    public static object Observe(IntPtr window,Action check,Session session,bool combo=false)
    {
        using(var source=new ClientCapture(window,check)) {
            var reader=new HudReader(source.Width,source.Height);
            var timer=Stopwatch.StartNew();
            var loop=new Combat(()=>timer.ElapsedMilliseconds,()=>reader.Read(source.Grab()),check,Thread.Sleep);
            return loop.Run(session,combo);
        }
    }
}
