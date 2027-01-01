using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

static class StoryTests
{
    static int n;
    static void Must(bool ok,string label) {
        if(!ok) throw new Exception("Story fixture: "+label);
        n++;
    }
    static StoryFrame Fixture(StoryOcr engine,int width,string answer,bool cursor,bool prompt,string line)
    {
        int height=width*9/16;
        byte[] data=new byte[4*width*height];
        using(var b=new Bitmap(width,height,PixelFormat.Format32bppRgb))
        using(var g=Graphics.FromImage(b))
        using(var font=new Font("Microsoft YaHei",24,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var gold=new SolidBrush(Color.FromArgb(255,201,74))) {
            g.Clear(Color.FromArgb(37,41,54));
            g.ScaleTransform(width/1600f,height/900f);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            if(line!=null) {
                g.DrawString("旅行者",font,gold,757,669);
                g.DrawString(line,font,Brushes.White,638,737);
            }
            if(prompt) g.FillPolygon(gold,new Point[]{new Point(792,850),new Point(800,842),
                new Point(808,850),new Point(800,858)});
            if(answer!=null) {
                g.FillRectangle(Brushes.Black,1022,497,430,50);
                if(cursor) g.FillRectangle(gold,1038,513,14,16);
                g.DrawString(answer,font,Brushes.White,1070,503);
            }
            var bitmap=b.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try {Marshal.Copy(bitmap.Scan0,data,0,data.Length);}
            finally {b.UnlockBits(bitmap);}
        }
        var frame=new StoryReader(width,height,engine).Read(data);
        Console.WriteLine("Story {0} synthetic: {1} {2} {3}",width,frame.kind,frame.reason,frame.score);
        return frame;
    }
    static void Main()
    {
        const string line="我们明天再去看看那座山吧";
        foreach(string text in new[]{"降低难度","不可恢复","你准备好了吗","花费20原石","推理题","提交线索","购买道具","确认退出","正确答案","选择结局","接受任务"}) {
            Must(StoryPolicy.Decide(true,text,"我知道了",1,true,99).kind=="complex","risk");
            Must(StoryPolicy.Decide(true,line,"我知道了\n"+text,2,true,99).kind=="complex","risky second");
        }
        Must(StoryPolicy.Decide(true,line,"情况如何？\n怎么了？",2,true,91).kind=="reply","normal");
        Must(StoryPolicy.Decide(true,line,"情况如何？",2,true,91).kind=="complex","missing");
        Must(StoryPolicy.Decide(true,line,"",1,true,91).kind=="complex","blank");
        Must(StoryPolicy.Decide(true,line,"陌生按钮",1,true,99).kind=="complex","unknown");
        Must(StoryPolicy.Decide(true,line,"继续说吧",1,false,92).kind=="complex","cursor");
        Must(StoryPolicy.Decide(false,line,"",0,false,79).kind=="unknown","weak");
        using(var ocr=new StoryOcr()) {
            Must(Fixture(ocr,1600,null,false,false,null).kind=="wait","cutscene");
            Must(Fixture(ocr,1600,null,false,false,line).kind=="wait","no continue");
            foreach(int width in new[]{1600,1920,1280}) {
                Must(Fixture(ocr,width,null,false,true,line).kind=="dialogue","dialogue");
                Must(Fixture(ocr,width,"我知道了",true,false,line).kind=="reply","default");
                Must(Fixture(ocr,width,"我知道了",false,false,line).kind=="complex","no highlight");
                Must(Fixture(ocr,width,"购买道具",true,true,line).kind=="complex","do not buy");
                Must(Fixture(ocr,width,null,false,true,"是否确认降低挑战难度").kind=="complex","difficulty");
            }
        }
        Console.WriteLine("Story recognition checks passed: "+n);
    }
}
