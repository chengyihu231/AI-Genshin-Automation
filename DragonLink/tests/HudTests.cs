using System;
using System.Diagnostics;

// Synthetic BGRX clients only. This test binary does not link the capture or input code.
static class HudTests
{
    const int Sky=0xEEF2FF, Dark=0x283344, Ink=0x26212D, Red=0xE34547, Green=0x94D435;
    static byte[] pixels;
    static HudReader reader;
    static int w,h;

    static void Check(bool ok,string test)
    {
        if(!ok) {
            Console.Error.WriteLine(w+"x"+h+" failed: "+test);
            throw new Exception(test);
        }
    }
    static void Reject(Action create)
    {
        try { create(); } catch(ArgumentException) { return; }
        throw new Exception("Invalid input was accepted");
    }
    static void Paint(int x,int y,int width,int height,int rgb)
    {
        int x0=(int)Math.Round(x*w/1600.0),x1=(int)Math.Round((x+width)*w/1600.0);
        int y0=(int)Math.Round(y*h/900.0),y1=(int)Math.Round((y+height)*h/900.0);
        for(int v=y0;v<y1;v++)
        for(int p=4*(v*w+x0);p<4*(v*w+x1);p+=4) {
            pixels[p]=(byte)(rgb&255);
            pixels[p+1]=(byte)((rgb>>8)&255);
            pixels[p+2]=(byte)(rgb>>16);
            pixels[p+3]=255;
        }
    }
    static void Cap(int x,int y)
    {
        Paint(x-11,y-10,22,20,Sky);
        Paint(x-2,y-6,4,12,Ink);
        Paint(x-5,y-6,7,3,Ink);
    }
    static void Health(int pct,int rgb)
    {
        Paint(674,837,253,10,Ink);
        Paint(674,837,(253*pct+50)/100,10,rgb);
        // White strokes from the current and maximum HP text obscure some columns.
        for(int x=764;x<844;x+=8) {
            Paint(x,835,2,14,Sky);
            Paint(x,841,6,2,Sky);
        }
    }
    static void Scene(int active)
    {
        Paint(0,0,1600,900,Dark);
        for(int i=1;i<=4;i++) if(i!=active) Cap(1560,231+85*(i-1));
        Cap(1349,881);
        Cap(1465,881);
        Health(100,Green);
    }
    static void Bar(int x,int y)
    {
        Paint(x-54,y,108,5,Red);
        for(int i=-21;i<21;i+=7) Paint(x+i,y-17,3,10,Sky);
    }
    static Hud Read() { return reader.Read(pixels); }

    static Hud ShortScene(int fill,int shift=0,int dy=0,bool label=true,int active=1)
    {
        Scene(active);
        Paint(480,500,40,40,fill==64 ? Sky : Dark);
        Paint(768+shift,320+dy,64,5,Ink);
        Paint(768+shift,320+dy,fill,5,Red);
        if(label) for(int i=-21;i<21;i+=7) Paint(800+shift+i,303+dy,3,10,Sky);
        return Read();
    }
    static void Lock()
    {
        Scene(1); Read();
        var first=ShortScene(64);
        Paint(480,500,40,40,Dark);
        var second=Read();
        Check(first.bar_score_pct>=70 && second.bar_score_pct>=70 && first.motion!=second.motion,
            "two distinct labeled full bars");
    }
    static void ShortCases()
    {
        Check(ShortScene(41).bars==0,"no short acquisition");
        ShortScene(64);
        Check(ShortScene(41).bars==0,"one observation cannot grant a lock");
        ShortScene(64); ShortScene(64);
        Check(ShortScene(41).bars==0,"frozen observations cannot grant a lock");
        Lock();
        Hud damaged=ShortScene(41);
        Check(damaged.bars==1 && damaged.tracked_short_bar && Math.Abs(damaged.bar_width.Value-41)<=1 &&
            damaged.bar_score_pct>=70,"shrinking real crop "+damaged.bar_score_pct);
        Check(ShortScene(41,5,5).tracked_short_bar,"consecutive short fill");
        Check(ShortScene(41,5,5,false).bars==0,"unlabeled short line");
        Check(ShortScene(41).bars==0,"cannot relock after loss");
        Lock(); Check(ShortScene(41,30).bars==0,"left edge jumped");
        Lock(); Check(ShortScene(41,0,30).bars==0,"vertical jump");
        Lock(); Check(ShortScene(41,0,0,true,2).bars==0,"new slot");
        Lock(); ShortScene(41); ShortScene(41,10); ShortScene(41,20);
        Check(ShortScene(41,30).bars==0,"cumulative drift");
        Lock(); ShortScene(41);
        Bar(945,320);
        var pair=Read();
        Check(pair.bars==2 && pair.bar_width==null && !pair.tracked_short_bar,"second bar stops track");
        Check(ShortScene(41).bars==0,"ambiguity clears history");
        Lock(); ShortScene(41);
        Paint(868,320,41,5,Red);
        for(int i=-21;i<21;i+=7) Paint(900+i,303,3,10,Sky);
        Check(Read().bars==2,"rival short fill blocks attack");
        Lock(); Check(ShortScene(10).bars==0,"tiny red blips");
        Lock(); Scene(1); Read(); Check(ShortScene(41).bars==0,"empty frame breaks lock");
    }
    static void GraySlot(int total=64,int fill=41,int shift=0,int labelShift=0,int shade=0x85878A)
    {
        Paint(768+shift,320,total,5,shade);
        Paint(768+shift,320,fill,5,Red);
        for(int i=-21;i<21;i+=7) Paint(800+shift+i+labelShift,303,3,10,Sky);
    }
    static void SlotCases()
    {
        Scene(1); Read();
        GraySlot();
        Check(Read().bars==0 && Read().bars==0,"single and repeated slot must wait");
        Paint(480,500,40,40,Sky);
        Hud found=Read();
        Check(found.bars==1 && found.tracked_short_bar && found.bar_score_pct>=70 &&
              Math.Abs(found.bar_total_width.Value-64)<=1 && Math.Abs(found.bar_width.Value-41)<=1 &&
              Math.Abs(found.target_x.Value-800)<=2,"confirmed complete slot "+found.bar_score_pct);
        Scene(1); GraySlot(64,41,5);
        Check(Read().bars==1,"moving complete slot");
        Scene(1); GraySlot(64,41,5,0,Dark);
        Check(Read().bars==0,"lost gray slot cannot inherit lock");
        Scene(1); GraySlot(); Read();
        Paint(480,500,40,40,Sky); GraySlot(77);
        Check(Read().bars==0,"mismatched slot width");
        Scene(1); Read(); GraySlot(64,41,0,-24); Read();
        Paint(480,500,40,40,Sky);
        Check(Read().bars==0,"offset label");
        Scene(1); Read(); GraySlot(42,35); Read();
        Paint(480,500,40,40,Sky);
        Check(Read().bars==0,"entire slot too short");
        Scene(1); Read(); GraySlot(); Paint(813,310,25,30,0x85878A); Read();
        Paint(480,500,40,40,Sky);
        Check(Read().bars==0,"unbounded gray texture");
        Scene(1); Read(); GraySlot(); Read();
        GraySlot(64,41,100); Paint(480,500,40,40,Sky);
        Check(Read().bars==2,"competing full slots");
    }

    static void Cases()
    {
        Check(!Read().Visible,"black");
        Paint(0,0,1600,900,Sky);
        Check(!Read().Visible,"bright scene");
        for(int slot=1;slot<=4;slot++) {
            Paint(0,0,1600,900,Dark);
            Health(100,Green);
            for(int i=1;i<=4;i++) if(i!=slot) Cap(1560,230+76*(i-1));
            Cap(1416,866);
            Check(!Read().Visible,"incomplete compact layout");
            Cap(1516,866);
            Bar(790,350);
            Hud live=Read();
            Check(live.Visible && live.slot==slot && live.hp_pct==100 && live.bars==1,"compact slot "+slot);
            int cy=230+76*(slot-1);
            Paint(1549,cy-10,22,20,0xDAE5E8);
            Paint(1558,cy-6,4,12,0x74787E);
            Check(Read().slot==slot,"translucent badge on pale ground");
            Cap(1560,cy);
            Check(!Read().Visible,"four opaque party badges must not select a slot");
            Check(live.bar_score_pct>=70,"compact bar CNN score "+live.bar_score_pct);
            Cap(1349,881);
            Cap(1465,881);
            Check(!Read().Visible,"competing layouts");
        }
        for(int slot=1;slot<=4;slot++) {
            Scene(slot);
            var full=Read();
            Check(full.Visible && full.slot==slot && full.hp_pct==100 && full.bars==0 &&
                full.cnn_evaluations==0,"full HP and slot "+slot);
        }
        foreach(int pct in new[]{14,35,52,58,73,93}) {
            Health(pct,pct<20?Red:pct<50?0xF3BA31:Green);
            var hp=Read();
            Check(hp.Visible && Math.Abs(hp.hp_pct.Value-pct)<=2 && hp.Healthy==(pct>=55),"HP "+pct);
        }
        Health(100,Red);
        Check(!Read().Healthy,"oversized red bar");
        Health(100,Green);
        Paint(674,837,36,10,Ink);
        Check(!Read().Visible,"missing left anchor");
        Scene(4);
        Paint(1337,870,24,22,Sky);
        Check(!Read().Visible,"blank keycap");
        Scene(4);
        Cap(1560,486);
        Check(!Read().Visible,"ambiguous active slot");
        Scene(4);
        Paint(1326,786,46,46,Sky);
        Paint(1442,786,46,46,0x42A6FF);
        Paint(200,160,1100,130,Red);
        Paint(540,360,120,4,Red);
        Paint(710,420,106,25,Red);
        Paint(750,403,32,10,Sky);
        Hud clutter=Read();
        Check(clutter.bars==0 && clutter.target_x==null,"red background, unlabeled line and thick stripe");
        Check(clutter.e_bright_pct==100 && clutter.q_color_pct==100,"icon proxies");
        Bar(800,320);
        Hud target=Read();
        Check(target.bars==1 && target.target_x.HasValue && target.target_y.HasValue &&
              Math.Abs(target.target_x.Value-800)<=2 && Math.Abs(target.target_y.Value-320)<=3,"one bar");
        Check(target.bar_score_pct>=70 && target.cnn_evaluations==1,"bar CNN score "+target.bar_score_pct);
        Check(target.motion==Read().motion,"frozen frame");
        Paint(690,520,180,100,Sky);
        Check(target.motion!=Read().motion,"changed scene");
        Bar(955,320);
        Hud group=Read();
        Check(group.bars==2 && group.target_x==null && group.target_y==null && group.bar_score_pct==null,"ambiguous target");
    }
    static void Benchmark()
    {
        Scene(1);
        Bar(804,352);
        for(int i=0;i<10;i++) Read();
        long[] ticks=new long[200];
        for(int i=0;i<ticks.Length;i++) {
            long t=Stopwatch.GetTimestamp();
            Hud hud=Read();
            ticks[i]=Stopwatch.GetTimestamp()-t;
            Check(hud.bars==1,"benchmark fixture");
        }
        Array.Sort(ticks);
        double ms=1000.0/Stopwatch.Frequency;
        Console.WriteLine("Synthetic HudReader.Read {0}x{1} n=200 median={2:F3} ms p95={3:F3} ms",
            w,h,(ticks[99]+ticks[100])*0.5*ms,ticks[189]*ms);
    }
    static void Main()
    {
        Reject(delegate { new HudReader(800,450); });
        Reject(delegate { new HudReader(1600,1000); });
        foreach(int width in new[]{1280,1600,1920,2560}) {
            w=width; h=w*9/16;
            reader=new HudReader(w,h);
            pixels=new byte[w*h*4];
            Reject(delegate { reader.Read(null); });
            Reject(delegate { reader.Read(new byte[16]); });
            Cases();
            ShortCases();
            SlotCases();
            Benchmark();
        }
        Console.WriteLine("HUD checks passed. Capture, serial and game latency excluded.");
    }
}
