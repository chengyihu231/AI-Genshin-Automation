using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class StoryFrame
{
    public string kind,reason,key;
    public int score;
    internal static StoryFrame Stop(string kind,string reason,int score=0)
    {
        return new StoryFrame {kind=kind,reason=reason,score=score};
    }
}

// OCR is evidence, never instructions. Only known conversational replies qualify.
internal static class StoryPolicy
{
    static readonly Regex Risk=new Regex(
        "推理|线索|联想|解读|提交|证据|答案|正确|错误|以下哪|下列|判断题|真凶|嫌疑人|依据|结论|猜测|哪一项|第几|选择题|"+
        "确定|确认|取消|购买|付费|出售|交换|兑换|花费|消耗|支付|领取|奖励|领取|摩拉|原石|树脂|道具|交付|交出|材料|"+
        "永久|无法|不可|一旦|仅此一次|机会|慎重|决定|重要|影响|后果|分支|结局|选择|难度|挑战|准备好|做好准备|准备好了|"+
        "发起|开始战斗|进入战斗|进入秘境|离开秘境|退出|放弃|离去|拒绝|接受任务|同意|交易|跳过|匹配|联机|邀请|删除|重置|销毁|替换|耗时|[0-9０-９¥￥]");
    static readonly Regex Chat=new Regex(
        @"\A(?:嗯+|哦+|啊+|唔+|诶+|哎+|好的?|对呀|是啊|是吗|是这样吗|真的吗|果然如此|原来如此|原来是这样|"+
        "我明白了|我知道了|知道了|谢谢你?|辛苦了|没关系|我也是|没错|没想到|是这样啊|很沉重|很悲伤|着急|情况如何|"+
        "先进去看看|听起来不错|继续说吧|请继续|然后呢|后来呢|还有呢|怎么了|怎么回事|发生了什么|为什么|什么意思|那是什么|"+
        @"你的意思是|这是什么意思|你还好吗|你没事吧|真厉害|太好了|[一-龥]{1,6}(?:怎么了|还好吗|是怎么回事|是什么意思|是这样吗))\z");
    internal static StoryFrame Decide(bool choices,string speech,string options,int rows,bool highlighted,int score)
    {
        if(score<80) return StoryFrame.Stop("unknown","weak_layout",score);
        speech=Regex.Replace(speech??"",@"\s+","");
        options=options??"";
        if(Risk.IsMatch(speech) || Risk.IsMatch(options))
            return StoryFrame.Stop("complex","decision_or_cost",score);
        if(Regex.Matches(speech,"[一-龥]").Count<3 || speech.Length>220)
            return StoryFrame.Stop("unknown","text_unreadable",score);
        string key=Regex.Replace(speech,"[^一-龥]","");
        if(choices) {
            string[] texts=options.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(!highlighted || rows<1 || rows>3 || texts.Length!=rows)
                return StoryFrame.Stop("complex","selection_unclear",score);
            foreach(string line in texts) {
                string answer=Regex.Replace(line,@"[\s。？?！!…，,、·.「」“”]","");
                if(!Chat.IsMatch(answer)) return StoryFrame.Stop("complex","review_reply",score);
                key+="|"+answer;
            }
        } else if(rows!=0 || options.Length!=0) {
            return StoryFrame.Stop("complex","unexpected_option",score);
        }
        // In-memory only. The loop never serializes a frame or its equality key.
        string kind=choices?"reply":"dialogue";
        return new StoryFrame {kind=kind,reason="ordinary",score=score,key=kind+":"+key};
    }
}

internal sealed class StoryReader
{
    readonly int w,h;
    readonly HudReader hud;
    readonly StoryOcr ocr;
    readonly PatchNet model=new PatchNet(StoryWeights.W,StoryWeights.B,StoryWeights.V,
                                         StoryWeights.C,StoryWeights.Z,StoryWeights.F);
    readonly float[] features=new float[16*16*3];
    readonly int[] whiteRows=new int[900], first=new int[900],last=new int[900];
    public StoryReader(int width,int height,StoryOcr engine)
    {
        w=width; h=height; ocr=engine;
        hud=new HudReader(w,h,false);
    }
    int X(int x) {return x*w/1600;}
    int Y(int y) {return y*h/900;}
    string Text(byte[] pixels,int x,int y,int right,int bottom)
    {
        return ocr.Read(pixels,w,h,X(x),Y(y),X(right)-X(x),Y(bottom)-Y(y));
    }

    // Match the two normalized grids in vision/train_story.py. Include text
    // strokes, name ink and panel shading independently of the scenery.
    internal StoryFrame Read(byte[] px)
    {
        var ui=hud.Read(px);
        if(ui.Visible || ui.action_keys || ui.hp_pct.HasValue)
            return StoryFrame.Stop("free","world_hud");
        Array.Clear(whiteRows,0,900);
        int name=0,words=0,diamond=0,shade=0;
        int xmin=1600,xmax=0,ymin=900,ymax=0;
        for(int row=0;row<16;row++) {
            bool right=row<8;
            int y0=right?240+row*50:620+(row-8)*35;
            int y1=y0+(right?50:35);
            for(int col=0;col<16;col++) {
                int x0=right?920+col*40:200+col*75;
                int x1=x0+(right?40:75);
                int gold=0,white=0,dark=0;
                for(int y=y0;y<y1;y++) {
                    int start=Y(y)*w;
                    for(int x=x0;x<x1;x++) {
                        int i=4*(start+X(x));
                        int b=px[i],g=px[i+1],r=px[i+2];
                        if(r<128 && g<128 && b<144) {
                            dark++;
                            if(!right && y>=720) shade++;
                        }
                        if(r>=198 && g>=140 && r>=g+8 && g>=b+43) {
                            gold++;
                            if(!right && x>=672 && x<=928 && y>=630 && y<=724) name++;
                            if(!right && x>=769 && x<=831 && y>=811 && y<=886) {
                                diamond++;
                                xmin=Math.Min(xmin,x);xmax=Math.Max(xmax,x);
                                ymin=Math.Min(ymin,y);ymax=Math.Max(ymax,y);
                            }
                        }
                        if(r>=188 && g>=188 && b>=178 && Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))<60) {
                            white++;
                            if(right) {
                                if(whiteRows[y]++==0) first[y]=x;
                                last[y]=x;
                            } else if(y>=706 && y<820) words++;
                        }
                    }
                }
                int f=3*(16*row+col);
                float n=(x1-x0)*(y1-y0);
                features[f]=Math.Min(1,gold*14/n)*2-1;
                features[f+1]=Math.Min(1,white*10/n)*2-1;
                features[f+2]=dark*2/n-1;
            }
        }
        if(name<38 || words<65 || shade<52000)
            return StoryFrame.Stop("wait","no_dialogue_panel");
        bool next=diamond>=14 && diamond<620 && xmin<805 && xmax>795 &&
                  xmax-xmin>=4 && xmax-xmin<=32 && ymax-ymin>=3 && ymax-ymin<=32;
        int rows=0,top=0,end=0,markerX=0,markerY=0,weak=0,textStart=1600,textEnd=0;
        for(int y=240;y<640;) {
            if(whiteRows[y]<7 || whiteRows[y]>305 || last[y]-first[y]<23) {y++;continue;}
            int start=y,stop=y,inks=0,left=1600;
            while(y<640 && y-stop<=4) {
                if(whiteRows[y]>=7 && whiteRows[y]<=305 && last[y]-first[y]>=23) {
                    stop=y;inks++;left=Math.Min(left,first[y]);textEnd=Math.Max(textEnd,last[y]);
                }
                y++;
            }
            if(inks<5) continue;
            if(stop-start<7 || stop-start>38 || left>1370) {weak++;continue;}
            if(rows==0) {top=start;markerX=left;markerY=(start+stop)/2;}
            textStart=Math.Min(textStart,left);
            end=stop;rows++;
        }
        bool choices=rows>0;
        if(weak>0 || rows>3) return StoryFrame.Stop("complex","unclear_panel");
        if(!choices && !next) return StoryFrame.Stop("wait","await_continue");
        int score=model.Predict(features,choices?2:1);
        if(score<80) return StoryFrame.Stop("unknown","weak_layout",score);
        bool selected=false;
        if(choices) {
            // A single reply needs a visible reply bubble too. Verify the bright
            // marker to the left of the top line and its dark surrounding panel.
            int marker=0,bg=0;
            for(int y=markerY-16;y<=markerY+16;y++)
            for(int x=markerX-58;x<markerX+25;x++) {
                int p=4*(Y(y)*w+X(x));
                if(px[p+2]>215 && px[p+1]>170 && (x<markerX-3 || px[p]<146)) marker++;
                if(px[p]<142 && px[p+1]<128 && px[p+2]<128) bg++;
            }
            selected=bg>920 && marker>=14;
            if(!selected) return StoryFrame.Stop("complex","selection_unclear",score);
        }
        string speech=Text(px,160,620,1440,829);
        string options=choices?Text(px,textStart-9,Math.Max(218,top-12),textEnd+10,Math.Min(655,end+14)):"";
        return StoryPolicy.Decide(choices,speech,options,rows,selected,score);
    }
}
