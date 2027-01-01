using System;

// Geometry is in 1600 x 900 client units (no title bar). No process memory or OCR.
internal sealed class Hud
{
    public int? hp_pct;
    public int? slot;
    public bool action_keys;
    public int bars;
    public int cnn_evaluations;
    public int? bar_score_pct;
    public int? bar_width;
    public int? bar_total_width;
    public bool tracked_short_bar;
    public int? target_x, target_y;
    public int? e_bright_pct, q_color_pct;
    internal uint motion;
    internal bool Healthy { get { return hp_pct.HasValue && hp_pct.Value >= 55; } }
    internal bool Visible { get { return hp_pct.HasValue && slot.HasValue && action_keys; } }
}

internal sealed class HudReader
{
    const int LockScore=70;
    readonly int width, height;
    readonly PatchNet model;
    // Native pixel geometry, scoped to this reader and consecutive frames.
    sealed class BarTrack
    {
        public int left,top,height,slot;
        public int anchorX,anchorY,minWidth,total,shade;
        public uint motion;
        public bool locked;
    }
    BarTrack track;
    byte[] px;
    int X(int x) { return (x * width + 800) / 1600; }
    int Y(int y) { return (y * height + 450) / 900; }
    int At(int x,int y) { return 4*(y*width+x); }

    public HudReader(int w,int h,bool combat=true)
    {
        if(w<960 || w>4096 || h<540 || h>2304 || Math.Abs(w*9-h*16)>32)
            throw new ArgumentException("VISION_NEEDS_16_9_CLIENT");
        width=w; height=h;
        model=combat ? PatchNet.ForCombat() : new PatchNet();
    }

    // A bright rim and a darker glyph. Uniform bright sky is not a keycap.
    bool Cap(int cx,int cy,bool party=false)
    {
        int white=0, dark=0, total=0;
        for(int y=Y(cy-9);y<Y(cy+9);y++)
        for(int x=X(cx-10);x<X(cx+10);x++) {
            int p=At(x,y);
            int hi=Math.Max((int)px[p],Math.Max(px[p+1],px[p+2]));
            int lo=Math.Min((int)px[p],Math.Min(px[p+1],px[p+2]));
            // On pale sand or water the active slot's translucent badge can
            // pass the looser E/Q check. Inactive teammates have opaque rims.
            if(party ? lo>=234 && hi-lo<25 : lo>203 && hi-lo<42) white++;
            if(hi<145) dark++;
            total++;
        }
        return white*100>=total*48 && dark*100>=total*3;
    }

    int Color(int i)
    {
        int b=px[i],g=px[i+1],r=px[i+2];
        if(g>=145 && g>r+18 && g>b+55 && r>b+18) return 1;
        if(r>=180 && g>=118 && r>=g+9 && g>b+65) return 2;
        if(r>=170 && r>=g+75 && r>=b+65) return 3;
        return 0;
    }

    // Require a left-anchored fill. Ignore small interruptions by the white HP text.
    int? Health()
    {
        int l=X(675),r=X(927), t=Y(838), b=Y(846);
        int color=0, last=l-1, filled=0, maxGap=X(7);
        for(int x=l;x<r;x++) {
            int green=0, yellow=0, red=0;
            for(int y=t;y<b;y++) {
                int k=Color(At(x,y));
                if(k==1) green++;
                else if(k==2) yellow++;
                else if(k==3) red++;
            }
            int best=Math.Max(green,Math.Max(yellow,red));
            if(best*3>=b-t) {
                int k=green==best?1:yellow==best?2:3;
                if(color==0) color=k;
                if(k==color) { last=x; filled++; }
            }
            if(x-last>maxGap) break;
        }
        int span=last-l+1;
        if(span<X(6) || filled*100<span*75) return null;
        int pct=(100*span+(r-l)/2)/(r-l);
        // Red/yellow bars cannot qualify for attack, even on a bad estimate.
        if(color!=1 && pct>=55) return null;
        return pct;
    }

    // Visible icon proxies for calibration only. Never infer readiness from these.
    int Icon(int cx,int cy,bool color)
    {
        int match=0,total=0;
        for(int y=Y(cy-21);y<Y(cy+21);y+=2)
        for(int x=X(cx-21);x<X(cx+21);x+=2) {
            int p=At(x,y);
            int hi=Math.Max((int)px[p],Math.Max(px[p+1],px[p+2]));
            int lo=Math.Min((int)px[p],Math.Min(px[p+1],px[p+2]));
            if(color ? hi>=170 && hi-lo>=65 : lo>=190) match++;
            total++;
        }
        return 100*match/total;
    }

    bool Red(int i)
    {
        int b=px[i],g=px[i+1],r=px[i+2];
        return r>=180 && r>g+80 && r>b+65 && Math.Abs(g-b)<62;
    }

    // Look for a thin straight bar, clean boundaries and small label highlights above.
    bool Shape(int left,int right,int y,out int top,out int bottom)
    {
        int h=Y(12);
        top=bottom=y;
        int mid=(left+right)/2;
        while(y-top<=h && Red(At(mid,top-1))) top--;
        while(bottom-y<=h && Red(At(mid,bottom+1))) bottom++;
        if(bottom-top+1<Math.Max(2,Y(2)) || bottom-top+1>h) return false;
        int edges=0, body=0, label=0;
        for(int k=1;k<=9;k++) {
            int x=left+k*(right-left)/10;
            if(Red(At(x,top-2)) || Red(At(x,bottom+2))) edges++;
            if(Red(At(x,top)) && Red(At(x,bottom))) body++;
        }
        if(edges>1 || body<7) return false;
        int n=0;
        for(int yy=top-Y(30);yy<top-1;yy+=2)
        for(int x=left;x<right;x+=2) {
            int p=At(x,yy);
            if(px[p+2]>168 && px[p+1]>168 && px[p]>125) label++;
            n++;
        }
        return label>=Math.Max(3,n/160) && label<n*2/5;
    }

    bool Follows(BarTrack previous,int left,int top,int thickness,int span)
    {
        return previous!=null && Math.Abs(previous.left-left)<=X(12) &&
               Math.Abs(previous.top-top)<=Y(24) &&
               Math.Abs(previous.height-thickness)<=Math.Max(1,Y(1)) &&
               span<=previous.minWidth+X(2);
    }

    // Genuine gray remainder only. No extending the CNN crop or repainting it.
    int Gray(int p)
    {
        int b=px[p],g=px[p+1],r=px[p+2];
        int hi=Math.Max(r,Math.Max(g,b)),lo=Math.Min(r,Math.Min(g,b));
        return hi-lo<=30 && lo>=38 && hi<=212 ? (r+g+b)/3 : -1;
    }
    bool Contrast(int p,int value)
    {
        return Math.Abs(px[p]-value)+Math.Abs(px[p+1]-value)+Math.Abs(px[p+2]-value)>=65;
    }
    int FullSlot(int left,int right,int top,int bottom,out int shade)
    {
        int mid=(top+bottom)/2,stop=Math.Min(left+X(238),X(1440));
        shade=Gray(At(right+1,mid));
        if(shade<0 || bottom-top<2) return 0;
        // Require a flush start and a well defined common end on independent rows.
        int extent=0,inset=(bottom-top)/4;
        for(int row=top+inset;row<=bottom-inset;row++) {
            int x=right;
            if(!Red(At(right-2,row)) || !Red(At(left+1,row)) || Red(At(left-2,row))) return 0;
            if(Math.Abs(Gray(At(x,row))-shade)>23) x++; // one blended edge pixel
            while(x<stop && Math.Abs(Gray(At(x,row))-shade)<=23) x++;
            if(x>=stop || x-left<X(44) || x-right<X(6) ||
               !Contrast(At(x+1,row),shade) || (extent!=0 && Math.Abs(x-extent)>X(2))) return 0;
            if(extent==0) extent=x;
        }
        int borders=0;
        for(int i=1;i<=7;i++) {
            int x=right+(extent-right)*i/8;
            if(Contrast(At(x,top-2),shade) && Contrast(At(x,bottom+2),shade)) borders++;
        }
        if(borders<5) return 0;
        // Multiple bright glyph strokes on both sides of the full-slot center.
        int center=(left+extent)/2,l=0,r=0,strokes=0,n=0;
        bool ink=false;
        for(int x=left;x<extent;x++) {
            int hits=0;
            for(int y=top-Y(25);y<top-Y(2);y++) {
                int p=At(x,y);
                if(px[p]>150 && px[p+1]>178 && px[p+2]>178) hits++;
                n++;
            }
            if(x<center-X(3)) l+=hits;
            if(x>center+X(3)) r+=hits;
            bool glyph=hits>=Math.Max(2,Y(3));
            if(glyph && !ink) strokes++;
            ink=glyph;
        }
        if(strokes<2 || Math.Min(l,r)<Math.Max(4,n/120) || (l+r)*3>=n) return 0;
        return extent-left;
    }

    void Enemies(Hud hud,BarTrack previous)
    {
        int start=X(160), end=X(1440), min=X(44), max=X(238);
        bool locked=previous!=null && previous.locked && previous.slot==hud.slot;
        int lastX=-width,lastY=-height;
        BarTrack candidate=null;
        bool rival=false;
        for(int y=Y(158);y<Y(650);y+=2) {
            int x=start;
            while(x<end) {
                int i=At(x,y);
                // Every eligible run contains at least one of these samples.
                if(!Red(i)) { x+=4; continue; }
                int left=x;
                while(left>start && Red(At(left-1,y))) left--;
                while(x<end && Red(At(x,y))) x++;
                int cx=(left+x)/2;
                int top,bottom;
                int span=x-left;
                bool narrow=span<min;
                if(span<X(16) || span>max || left==start || x==end ||
                   (Math.Abs(cx-lastX)<X(10) && y-lastY<=Y(12)) || !Shape(left,x,y,out top,out bottom)) continue;
                lastX=cx; lastY=y;
                int thickness=bottom-top+1;
                bool same=Follows(previous,left,top,thickness,span) && previous.slot==hud.slot;
                bool slotPath=narrow && (!locked || previous.total!=0);
                int shade=0,total=slotPath ? FullSlot(left,x,top,bottom,out shade) : 0;
                if(slotPath && total==0 && !locked) continue;
                if(slotPath) same=same && total>0 && previous.total>0 &&
                    Math.Abs(previous.total-total)<=X(2) && Math.Abs(previous.shade-shade)<=18;
                // Score the unmodified visible fill and its label, never the old
                // extent. A short line that lost the label must not inherit a score.
                int score=model.Score(px,width,height,(left+x-1)*.5f,(top+bottom)*.5f,
                        span*1.33f,Math.Max(Y(30),Math.Min(Y(44),7*thickness)),PatchNet.Bar);
                hud.cnn_evaluations++;
                // Without a complete slot, anchor a short fill to its last full-size view.
                if(narrow && (slotPath ? total==0 || (locked && !same) :
                        !same || Math.Abs(previous.anchorX-left)>X(24) || Math.Abs(previous.anchorY-top)>Y(48))) {
                    // A nearby second short bar can veto, but cannot become a target.
                    if(score<LockScore) continue;
                    rival=true;
                    if(hud.bars==0) continue;
                }
                if(!rival && hud.bars==0) {
                    hud.bars=1;
                    hud.target_x=(slotPath ? left+total/2 : cx)*1600/width;
                    hud.target_y=y*900/height;
                    hud.bar_score_pct=score;
                    hud.bar_width=(span*1600+width/2)/width;
                    if(slotPath) hud.bar_total_width=(total*1600+width/2)/width;
                    hud.tracked_short_bar=narrow && score>=LockScore;
                    if(hud.Healthy && score>=LockScore) {
                        candidate=new BarTrack {
                            left=left,top=top,height=thickness,slot=hud.slot.Value,
                            anchorX=narrow && !slotPath?previous.anchorX:left,
                            anchorY=narrow && !slotPath?previous.anchorY:top,
                            total=total,shade=shade,
                            minWidth=same?Math.Min(previous.minWidth,span):span,
                            motion=hud.motion,locked=same && (previous.locked || previous.motion!=hud.motion)
                        };
                    }
                } else {
                    hud.bars=2;
                    hud.target_x=hud.target_y=null;
                    hud.bar_score_pct=hud.bar_width=hud.bar_total_width=null;
                    hud.tracked_short_bar=false;
                    return; // two or more: no unambiguous target
                }
            }
        }
        track=candidate;
        // A short red fill cannot acquire from a single view. Keep its width
        // for diagnostics but do not expose a target to Combat until confirmed.
        if(hud.bar_total_width.HasValue && (candidate==null || !candidate.locked)) {
            hud.bars=0;
            hud.target_x=hud.target_y=null;
            hud.tracked_short_bar=false;
        }
    }

    public Hud Read(byte[] pixels)
    {
        BarTrack previous=track;
        track=null; // missing HUD, ambiguity, a low score or a gap breaks continuity
        if(pixels==null || pixels.Length!=width*height*4) throw new ArgumentException("VISION_FRAME_SIZE");
        px=pixels;
        var hud=new Hud();
        hud.hp_pct=Health();
        // Bind both keycaps and party spacing to one complete client layout.
        // The 1600x900 live client uses a 76 px pitch. Exclude the title bar.
        bool compact=Cap(1416,866) && Cap(1516,866);
        bool wide=Cap(1349,881) && Cap(1465,881);
        if(compact==wide) return hud;
        int missing=0,slot=0;
        for(int i=0;i<4;i++) if(!Cap(1560,compact?230+76*i:231+85*i,true)) { missing++; slot=i+1; }
        if(missing==1) hud.slot=slot;
        hud.action_keys=true;
        if(!hud.Visible) return hud;
        hud.e_bright_pct=compact?Icon(1416,826,false):Icon(1349,809,false);
        hud.q_color_pct=Icon(compact?1516:1465,809,true);
        // Avoid accepting a frozen surface just because the HUD is still visible.
        uint hash=2166136261;
        for(int y=Y(250);y<Y(740);y+=17)
        for(int x=X(430);x<X(1170);x+=19) {
            int i=At(x,y);
            hash=unchecked((hash^(uint)(px[i]+256*px[i+1]+65536*px[i+2]))*16777619);
        }
        hud.motion=hash;
        Enemies(hud,previous);
        return hud;
    }
}
