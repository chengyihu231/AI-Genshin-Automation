using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

// Synthetic text in memory only. No game capture, controller or device.
static class StoryOcrTests
{
    static byte[] Scene(int width,int height,bool dark,bool blank)
    {
        var pixels=new byte[width*height*4];
        using(var bmp=new Bitmap(width,height,PixelFormat.Format32bppRgb))
        using(var g=Graphics.FromImage(bmp))
        using(var font=new Font("Microsoft YaHei",width/58f,FontStyle.Regular,GraphicsUnit.Pixel)) {
            g.Clear(dark?Color.FromArgb(33,40,52):Color.White);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            if(!blank) {
                var ink=dark?Brushes.White:Brushes.Black;
                g.DrawString("我们继续前进吧",font,ink,120,92);
                g.DrawString("明天再来看看",font,ink,120,155);
                g.DrawString("取消",font,ink,width-180,92);
            }
            var region=bmp.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,
                                    PixelFormat.Format32bppRgb);
            try { Marshal.Copy(region.Scan0,pixels,0,pixels.Length); }
            finally { bmp.UnlockBits(region); }
            for(int i=3;i<pixels.Length;i+=4) pixels[i]=0;
        }
        return pixels;
    }
    static void Must(bool ok,string name)
    {
        if(!ok) throw new Exception("Synthetic OCR check failed: "+name);
    }
    static void Main()
    {
        var sw=Stopwatch.StartNew();
        var reader=new StoryOcr();
        Console.WriteLine("OCR setup {0} ms",sw.ElapsedMilliseconds);
        using(reader) {
            foreach(int w in new[]{1600,1280,1920,960}) {
                int h=w*9/16;
                foreach(bool dark in new[]{true,false}) {
                    var frame=Scene(w,h,dark,false);
                    sw.Restart();
                    string lines=reader.Read(frame,w,h,90,70,470,162);
                    Console.WriteLine("OCR {0} {1} {2} ms",w,dark?"dark":"light",sw.ElapsedMilliseconds);
                    Must(lines=="我们继续前进吧\n明天再来看看","two lines and crop");
                    Must(reader.Read(frame,w,h,w-200,73,190,86)=="取消","separate option");
                }
                Must(reader.Read(Scene(w,h,true,true),w,h,90,70,470,162)=="","blank");
            }
            try {
                reader.Read(new byte[400],10,10,2,2,10,10);
                throw new Exception("Out-of-bounds crop accepted");
            } catch(ArgumentException) {}
        }
        try {
            reader.Read(new byte[400],10,10,0,0,10,10);
            throw new Exception("Disposed reader accepted");
        } catch(ObjectDisposedException) {}
        Console.WriteLine("Synthetic Chinese OCR checks passed, no game or serial connection.");
    }
}
