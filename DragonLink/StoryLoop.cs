using System;
using System.Collections.Generic;
using System.Text;

// One bounded observation window. No raw text, frame data or fingerprints in reports.
internal sealed class StoryLoop
{
    const string Model="story-cnn-v1";
    const int Duration=8000, TapLimit=8, Gap=600, MaxFrame=650, MinScore=80;
    const int Poll=100, Settle=1500, Reserve=180, MaxPlan=450;
    static readonly List<Step> Tap=Step.Parse(Encoding.UTF8.GetBytes(
        "{\"steps\":[{\"keys\":[\"F\"],\"ms\":65}]}"));

    public static object Preview()
    {
        return new {model=Model,reason="offline_preview",duration_ms=Duration,
            max_taps=TapLimit,min_gap_ms=Gap,max_frame_ms=MaxFrame,min_score=MinScore,
            step=Tap[0].Preview(1)};
    }

    readonly Func<long> now;
    readonly Func<StoryFrame> read;
    readonly Action check;
    readonly Action<int> sleep;
    readonly HashSet<string> consumed=new HashSet<string>(StringComparer.Ordinal);
    long start, captured, lastSample, planned;
    string reason="time_limit", kind="unknown", sceneReason;
    int samples, worst, actions, replies,score;
    bool used;

    public StoryLoop(Func<long> clock,Func<StoryFrame> readFrame,Action guard,Action<int> wait)
    {
        now=clock; read=readFrame; check=guard; sleep=wait;
    }

    sealed class Blocked : Exception {}
    void Block(string code)
    {
        reason=code;
        throw new Blocked();
    }

    // Keep the focus/stop checks active both during idle time and around OCR.
    StoryFrame Sample()
    {
        check();
        captured=now();
        if(captured-start>=Duration-Reserve) Block("time_limit");
        if(samples>0 && captured-lastSample>MaxPlan) Block("stale_frame");
        StoryFrame frame=read();
        check();
        kind="unknown";
        score=0;
        sceneReason=null;
        samples++;
        lastSample=now();
        long elapsed=lastSample-captured;
        worst=Math.Max(worst,(int)Math.Min(int.MaxValue,elapsed));
        if(elapsed<0 || elapsed>MaxFrame) Block("slow_frame");
        if(lastSample-start>=Duration-Reserve) Block("time_limit");
        if(frame==null) Block("unknown");
        score=frame.score;
        if(frame.reason!=null && System.Text.RegularExpressions.Regex.IsMatch(frame.reason,@"\A[a-z_]{1,40}\z"))
            sceneReason=frame.reason;
        switch(frame.kind) {
            case "wait": kind="wait";return frame;
            case "complex": kind="complex";Block("complex");break;
            case "free": kind="free";Block("free");break;
            case "dialogue": case "reply":
                kind=frame.kind;
                if(frame.score<MinScore || frame.score>100 || string.IsNullOrWhiteSpace(frame.key))
                    Block("uncertain");
                return frame;
        }
        Block("unknown");
        return null;
    }

    static bool Same(StoryFrame a,StoryFrame b)
    {
        return a!=null && a.kind==b.kind && a.key==b.key;
    }

    void Reconfirm(StoryFrame candidate)
    {
        if(now()-planned>MaxPlan) Block("stale_plan");
        StoryFrame fresh=Sample();
        if(!Same(candidate,fresh)) Block("changed");
    }

    void Deadline()
    {
        long t=now();
        if(t-start>=Duration-Reserve) Block("time_limit");
        if(t-captured>MaxFrame || t-lastSample>80) Block("stale_frame");
    }

    public object Run(Session session)
    {
        if(used) throw new InvalidOperationException("STORY_ALREADY_FINISHED");
        used=true;
        if(session!=null && (session.Submitted!=0 || session.Completed!=0 || session.Pending))
            throw new InvalidOperationException("STORY_FRESH_SESSION_REQUIRED");
        start=now();
        long due=start,nextTap=start,waiting=-1;
        StoryFrame previous=null;
        try {
            while(now()-start<Duration-Reserve) {
                check();
                long delay=due-now();
                if(delay>0) {sleep((int)Math.Min(delay,15));continue;}
                StoryFrame current=Sample();
                due=captured+Poll;
                if(current.kind=="wait" || consumed.Contains(current.key)) {
                    previous=null;
                    if(waiting<0) waiting=captured;
                    if(lastSample-waiting>=Settle)
                        Block(current.kind=="wait" ? "waiting" : "unchanged");
                    continue;
                }
                waiting=-1;
                bool stable=Same(previous,current);
                previous=current;
                if(!stable || lastSample<nextTap) continue;
                planned=lastSample;
                if(session!=null) {
                    session.Execute(Tap,true,()=>Reconfirm(current),Deadline);
                    if(session.Pending || session.Released!=true ||
                       session.Submitted!=actions+1 || session.Completed!=actions+1)
                        throw new InvalidOperationException("STORY_RELEASE_UNCERTAIN");
                } else {
                    Reconfirm(current);
                    Deadline();
                }
                consumed.Add(current.key);
                actions++;
                if(kind=="reply") replies++;
                if(actions>=TapLimit) {reason="tap_limit";break;}
                previous=null;
                due=now(); // Check the post-release scene before any next action.
                nextTap=due+Gap;
            }
        } catch(Blocked) { /* The guard or transport may still throw independently. */ }
        check();
        var result=new Dictionary<string,object> {
            {"model",Model},{"shadow",session==null},{"reason",reason},{"decisions",actions},
            {"handoff",reason!="tap_limit" && reason!="time_limit"},{"last_kind",kind},
            {"last_score",score},{"dialogues",actions-replies},{"replies",replies},
            {"samples",samples},{"elapsed_ms",now()-start},{"max_frame_ms",worst}
        };
        if(sceneReason!=null) result["scene_reason"]=sceneReason;
        return result;
    }
}
