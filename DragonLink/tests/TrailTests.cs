using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Web.Script.Serialization;

// CPU-only BGRX fixtures. No window, board, game, or captured assets.
static class TrailTests
{
    static int w,h,count;
    static byte[] px;
    static TrailReader reader;
    static void Check(bool ok,string name)
    {
        count++;
        if(!ok) throw new Exception("Trail "+w+" "+name);
    }
    static void Paint(int x,int y,int dx,int dy,int rgb)
    {
        for(int j=y*h/900;j<(y+dy)*h/900;j++)
        for(int i=x*w/1600;i<(x+dx)*w/1600;i++) {
            int p=4*(j*w+i);
            px[p]=(byte)rgb;
            px[p+1]=(byte)(rgb>>8);
            px[p+2]=(byte)(rgb>>16);
        }
    }
    static void Cap(int x,int y)
    {
        Paint(x-11,y-10,22,20,0xf0f1f8);
        Paint(x-3,y-7,6,14,0x151420);
    }
    static void Scene(int bg=0x213448)
    {
        Paint(0,0,1600,900,bg);
        Cap(1416,866);Cap(1516,866);
        for(int i=1;i<=3;i++) Cap(1560,230+i*76);
        Paint(674,837,253,10,0x94d435);
    }
    static void Dot(int x,int y,int size)
    {
        for(int i=-size;i<=size;i++) {
            int dx=size-Math.Abs(i);
            Paint(x-dx,y+i,1+2*dx,1,0xffc844);
        }
        Paint(x-1,y-1,3,3,0xfff4bc);
    }
    static void Path(int sign,int offset=0)
    {
        for(int i=0;i<7;i++) Dot(800+sign*(56+i*51)+offset,679-i*32,9-i/2);
    }
    static TrailFrame Get() {return reader.Read(px);}
    static Dictionary<string,object> Vote(TrailFrame a,TrailFrame b,TrailFrame c,int lag=15)
    {
        var j=new JavaScriptSerializer();
        return j.Deserialize<Dictionary<string,object>>(j.Serialize(TrailObserver.Resolve(a,b,c,175,lag)));
    }
    static void Cases()
    {
        Array.Clear(px,0,px.Length);
        Check(Get().reason=="hud_unknown","no HUD");
        Scene();
        Check(Get().state=="absent","blank");
        Dot(838,655,8);
        Check(Get().state=="unclear","one diamond");
        Dot(1000,590,6);
        Check(Get().state!="visible","loot");
        Scene();
        Paint(450,370,490,360,0xffc758);
        Check(Get().state=="unclear","gold wall");
        Scene();
        for(int i=0;i<8;i++) Dot(603+39*i,224,7);
        for(int i=0;i<8;i++) Dot(603+39*i,808,7);
        Check(Get().state!="visible","UI text");
        Scene();
        for(int i=0;i<8;i++) Dot(1280,410+39*i,6);
        Check(Get().state!="visible","unanchored lights");
        Scene();
        Path(-1);Path(1);
        Check(Get().state=="unclear","conflicting branches");
        Scene();
        Path(1);
        Paint(752,300,108,5,0xe34547);
        for(int i=780;i<822;i+=7) Paint(i,283,3,10,0xeef2ff);
        var interrupted=Get();
        Check(interrupted.reason=="combat_candidate","interrupt");
        foreach(int side in new[]{-1,0,1}) {
            Scene();Path(side);
            TrailFrame frame=Get();
            string direction=side==0?"straight":side==1?"right":"left";
            Check(frame.state=="visible" && frame.direction==direction,
                direction+" "+frame.reason+" dots="+frame.dots+" candidates="+frame.candidates);
            Check((string)Vote(frame,frame,frame)["reason"]=="frozen","frozen");
            Paint(500,370,80,45,0x52443a);
            TrailFrame moved=Get();
            var confirmed=Vote(frame,frame,moved);
            Check((string)confirmed["trail"]=="visible" && (string)confirmed["direction"]==direction,"stable");
            Check((string)Vote(interrupted,frame,moved)["reason"]=="combat_candidate","earlier combat");
            Check((string)Vote(frame,moved,moved)["reason"]=="frozen","repeated last");
            Check((string)Vote(frame,frame,moved,121)["reason"]=="slow_frame","slow");
            Scene();
            var blank=Get();
            Check((string)Vote(frame,moved,blank)["trail"]=="unclear","missing final");
            Check((string)Vote(blank,blank,moved)["trail"]=="unclear","one flash");
            moved.slot=2;
            Check((string)Vote(frame,frame,moved)["reason"]=="slot_changed","handoff");
        }
        Scene(0x9d8980);Path(1);
        Check(Get().state=="visible","daylight");
        Scene();
        var noTrail=Get();
        Paint(588,460,82,40,0xaaaca9);
        Check((string)Vote(noTrail,noTrail,Get())["trail"]=="absent","no marks");
        Paint(730,495,140,12,0xffcb54);
        Check(Get().state=="unclear","broad coloured stripe");
        Scene();
        Path(-1);
        Paint(570,532,84,81,0x254330);
        Check(Get().state=="visible","partial occlusion");
        long[] ticks=new long[100];
        for(int i=0;i<ticks.Length;i++) {
            long t=Stopwatch.GetTimestamp();
            Get();
            ticks[i]=Stopwatch.GetTimestamp()-t;
        }
        Array.Sort(ticks);
        double ms=1000.0/Stopwatch.Frequency;
        Console.WriteLine("Synthetic trail {0}x{1} median={2:F3} ms p95={3:F3} ms",w,h,ticks[49]*ms,ticks[94]*ms);
    }
    static void Main()
    {
        foreach(int width in new[]{960,1280,1600,1920,2560,3840}) {
            w=width;h=w*9/16;
            px=new byte[w*h*4];
            reader=new TrailReader(w,h);
            Cases();
        }
        Console.WriteLine("Trail checks passed: "+count+" synthetic assertions, no capture or inputs.");
    }
}
