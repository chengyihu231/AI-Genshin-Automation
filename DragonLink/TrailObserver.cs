using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

// No board connection. Report a local bearing, never a walkable destination.
internal sealed class TrailFrame
{
    internal string state="unclear", reason="hud_unknown", direction;
    internal int candidates, dots, support, x, y, slot;
    internal uint motion;
}

internal sealed class TrailReader
{
    readonly HudReader hud;
    readonly PatchNet model=new PatchNet();
    readonly int w,h;
    const int W=800, H=450;
    readonly byte[] mask=new byte[W*H];
    readonly int[] queue=new int[W*H];
    static readonly int[] Adjacent={-W-1,-W,-W+1,-1,1,W-1,W,W+1};
    struct Point { public int x,y; public Point(int a,int b) { x=a;y=b; } }
    readonly List<Point> dots=new List<Point>(48);

    public TrailReader(int width,int height)
    {
        w=width; h=height;
        hud=new HudReader(w,h,false);
    }

    // Downsample to a fixed grid. Leave a zero border for the flood fill.
    int Mark(byte[] data)
    {
        int count=0;
        for(int y=174;y<=396;y++) {
            int row=4*(y*h/H)*w;
            for(int x=60;x<=716;x++) {
                int i=row+4*(x*w/W);
                int r=data[i+2],g=data[i+1],b=data[i];
                bool amber=r>=206 && g>=150 && r-g>=5 && r-g<=82 && g-b>=41;
                mask[y*W+x]=(byte)(amber?1:0);
                if(amber) count++;
            }
        }
        return count;
    }

    bool Gather(byte[] px,TrailFrame frame)
    {
        dots.Clear();
        int total=Mark(px);
        if(total>12500) return false;
        for(int i=174*W;i<397*W;i++) {
            if(mask[i]==0) continue;
            int n=1,x0=W,x1=0,y0=H,y1=0;
            queue[0]=i; mask[i]=0;
            for(int j=0;j<n;j++) {
                int k=queue[j],x=k%W,y=k/W;
                x0=Math.Min(x0,x); x1=Math.Max(x1,x);
                y0=Math.Min(y0,y); y1=Math.Max(y1,y);
                foreach(int off in Adjacent) {
                    int next=k+off;
                    if(mask[next]==0) continue;
                    mask[next]=0;
                    queue[n++]=next;
                }
            }
            if(n<2) continue;
            int size=Math.Max(x1-x0+1,y1-y0+1);
            if(size>34 || n>440 || n<size || size<2) continue;
            if(++frame.candidates>96) return false;
            float span=Math.Max(12,size*4.4f);
            int score=model.Score(px,w,h,(x0+x1)*w/1600f,(y0+y1)*h/900f,
                                 span*w/1600,span*h/900,PatchNet.Gold);
            if(score>=80) dots.Add(new Point(x0+x1,y0+y1));
        }
        frame.dots=dots.Count;
        // Large swaths or many tiny flecks cannot establish a clear ground view.
        return total<2500 && (frame.candidates>0 || total<20) && dots.Count<=48;
    }

    // A short chain must lead out from near the player's feet. Check both
    // perspective lines and lateral bends. Stop at gaps or competing bearings.
    void Fit(TrailFrame frame)
    {
        if(dots.Count<4) {
            frame.reason=frame.candidates==0 ? "no_marks" : "isolated";
            if(frame.candidates==0) frame.state="absent";
            return;
        }
        int best=0, second=0;
        var votes=new int[3];
        var end=new Point[3];
        var along=new List<float>(dots.Count);
        foreach(Point p in dots) {
            if(p.y<498 || Math.Abs(p.x-800)>280) continue;
            foreach(Point q in dots) {
                float dx=q.x-p.x,dy=q.y-p.y;
                float length=(float)Math.Sqrt(dx*dx+dy*dy);
                if(length<88 || dy>38 || length>490) continue;
                dx/=length; dy/=length;
                // Disallow paths pointing back across the avatar.
                if((p.x-800)*dx+(p.y-685)*dy < -80) continue;
                along.Clear();
                foreach(Point d in dots) {
                    float x=d.x-p.x,y=d.y-p.y, pos=x*dx+y*dy;
                    if(pos<0 || pos>length+1 || Math.Abs(x*dy-y*dx)>13+.035f*pos) continue;
                    along.Add(pos);
                }
                along.Sort();
                float prev=0;
                int support=1;
                foreach(float u in along) {
                    if(u-prev<12) continue;
                    if(u-prev>136) break;
                    prev=u;
                    support++;
                }
                if(support<4 || prev<87 || length-prev>14) continue;
                int side=q.x<715?0:q.x>885?2:1;
                if(support>votes[side]) { votes[side]=support; end[side]=q; }
            }
        }
        int leader=0;
        for(int i=0;i<3;i++) {
            if(votes[i]>best) { second=best;best=votes[i];leader=i; }
            else if(votes[i]>second) second=votes[i];
        }
        frame.support=best;
        if(best<4) {frame.reason="no_chain";return;}
        if(second>=4 && second+1>=best) {frame.reason="ambiguous";return;}
        frame.state="visible";frame.reason="chain";
        frame.direction=leader==0 ? "left" : leader==2 ? "right" : "straight";
        frame.x=end[leader].x;frame.y=end[leader].y;
    }

    public TrailFrame Read(byte[] data)
    {
        Hud ui=hud.Read(data);
        var result=new TrailFrame {motion=ui.motion};
        if(!ui.Visible) return result;
        result.slot=ui.slot.Value;
        if(ui.bars!=0) {result.reason="combat_candidate";return result;}
        if(!Gather(data,result)) {result.reason="clutter";return result;}
        Fit(result);
        return result;
    }
}

internal static class TrailObserver
{
    // The last two fresh observations must agree, including avatar slot.
    internal static object Resolve(TrailFrame a,TrailFrame b,TrailFrame last,int elapsed,int worst)
    {
        string state="unclear", reason=last.reason, direction=null;
        if(worst>120 || elapsed>440) reason="slow_frame";
        else if(last.slot==0 || b.slot==0 || a.slot==0) reason="hud_unknown";
        else if(last.slot!=b.slot || b.slot!=a.slot) reason="slot_changed";
        else if(a.reason=="combat_candidate" || b.reason=="combat_candidate" ||
                last.reason=="combat_candidate") reason="combat_candidate";
        else if(last.motion==b.motion) reason="frozen";
        else if(last.state=="visible" && b.state=="visible" && last.direction==b.direction &&
                Math.Abs(last.x-b.x)<=100 && Math.Abs(last.y-b.y)<=85) {
            state="visible";reason="stable_chain";direction=last.direction;
        } else if(last.state=="absent" && b.state=="absent" && a.state=="absent") {
            state="absent";reason="no_marks";
        } else if(last.state!="unclear") reason="inconsistent";
        return new {model=PatchNet.Model,shadow=true,trail=state,reason=reason,direction=direction,
            reference="1600x900",x=direction==null?(int?)null:last.x,
            y=direction==null?(int?)null:last.y, candidates=last.candidates,
            dots=last.dots,support=last.support,frames=3,elapsed_ms=elapsed,max_frame_ms=worst};
    }
    internal static object Observe(IntPtr window,Action check)
    {
        using(var source=new ClientCapture(window,check)) {
            var reader=new TrailReader(source.Width,source.Height);
            var frames=new TrailFrame[3];
            int worst=0;
            var timer=Stopwatch.StartNew();
            for(int i=0;i<frames.Length;i++) {
                check();
                long start=timer.ElapsedMilliseconds;
                frames[i]=reader.Read(source.Grab());
                check();
                int cost=(int)(timer.ElapsedMilliseconds-start);
                worst=Math.Max(worst,cost);
                if(i<2 && cost<55) Thread.Sleep(55-cost);
            }
            check();
            return Resolve(frames[0],frames[1],frames[2],(int)timer.ElapsedMilliseconds,worst);
        }
    }
}
