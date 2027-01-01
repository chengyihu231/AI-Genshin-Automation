using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

// Single-owner, offline Windows OCR. Neither pixels nor recognized text are
// cached, saved or logged. Callers must treat an empty response as unknown.
internal sealed class StoryOcr : IDisposable
{
    OcrEngine engine;
    const int TimeoutMs=1000;

    public StoryOcr()
    {
        engine=OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"));
        if(engine==null) throw new InvalidOperationException("STORY_OCR_ZH_UNAVAILABLE");
    }

    public string Read(byte[] pixels,int width,int height,int x,int y,int cropWidth,int cropHeight)
    {
        if(engine==null) throw new ObjectDisposedException("StoryOcr");
        if(pixels==null || width<=0 || height<=0 || width>8192 || height>8192 ||
           pixels.Length!=width*height*4 || x<0 || y<0 || cropWidth<=0 || cropHeight<=0 ||
           x>width-cropWidth || y>height-cropHeight)
            throw new ArgumentException("STORY_OCR_INVALID_CROP");

        // Normalize small HUD glyphs, add margins and ignore the X in BGRX.
        int scale=width<1440 || (cropWidth<300 && width<=1920) ? 2 : 1;
        const int margin=9;
        int w=Math.Max(64,cropWidth*scale+2*margin), h=Math.Max(64,cropHeight*scale+2*margin);
        if(w>OcrEngine.MaxImageDimension || h>OcrEngine.MaxImageDimension)
            throw new ArgumentException("STORY_OCR_CROP_TOO_LARGE");
        byte[] gray=new byte[w*h];
        try {
            long brightness=0;
            for(int row=0;row<cropHeight;row++) {
                int p=4*((y+row)*width+x);
                int dst=(margin+row*scale)*w+margin;
                for(int col=0;col<cropWidth;col++,p+=4) {
                    byte light=(byte)((29*pixels[p]+150*pixels[p+1]+77*pixels[p+2]+128)>>8);
                    brightness+=light;
                    gray[dst++]=light;
                    if(scale==2) gray[dst++]=light;
                }
                // Interpolate small glyphs rather than duplicating their edges.
                if(scale==2)
                    for(int i=dst-2*cropWidth+1;i<dst-1;i+=2)
                        gray[i]=(byte)((gray[i-1]+gray[i+1]+1)/2);
            }
            if(scale==2) {
                for(int row=margin+1;row<margin+2*cropHeight-1;row+=2)
                for(int i=row*w+margin;i<row*w+margin+2*cropWidth;i++)
                    gray[i]=(byte)((gray[i-w]+gray[i+w]+1)/2);
                int end=(margin+2*cropHeight-1)*w+margin;
                System.Buffer.BlockCopy(gray,end-w,gray,end,2*cropWidth);
            }
            bool invert=brightness<128L*cropWidth*cropHeight;
            for(int row=0;row<h;row++)
            for(int col=0;col<w;col++) {
                int i=row*w+col;
                if(row<margin || row>=margin+cropHeight*scale ||
                   col<margin || col>=margin+cropWidth*scale) gray[i]=255;
                else if(invert) gray[i]=(byte)(255-gray[i]);
            }
            using(var writer=new DataWriter()) {
                writer.WriteBytes(gray);
                using(var bmp=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),
                       BitmapPixelFormat.Gray8,w,h,BitmapAlphaMode.Ignore)) {
                    return Recognize(bmp);
                }
            }
        } finally {
            Array.Clear(gray,0,gray.Length);
        }
    }

    string Recognize(SoftwareBitmap bmp)
    {
        var timer=Stopwatch.StartNew();
        var op=engine.RecognizeAsync(bmp);
        try {
            while(op.Status==AsyncStatus.Started) {
                if(timer.ElapsedMilliseconds>=TimeoutMs) {
                    op.Cancel();
                    throw new TimeoutException("STORY_OCR_TIMEOUT");
                }
                Thread.Sleep(1);
            }
            if(op.Status!=AsyncStatus.Completed) throw new InvalidOperationException("STORY_OCR_FAILED");
            if(timer.ElapsedMilliseconds>=TimeoutMs) throw new TimeoutException("STORY_OCR_TIMEOUT");
            var result=new StringBuilder();
            foreach(var line in op.GetResults().Lines) {
                string value=line.Text.Replace(" ","").Replace("\u3000","").Trim();
                if(value.Length==0) continue;
                if(result.Length>0) result.Append('\n');
                result.Append(value);
            }
            return result.ToString();
        } finally {
            if(op.Status!=AsyncStatus.Started) op.Close();
        }
    }

    public void Dispose() { engine=null; }
}
