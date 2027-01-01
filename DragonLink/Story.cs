using System;
using System.Diagnostics;
using System.Threading;

internal static class Story
{
    public static object Preview() {return StoryLoop.Preview();}
    public static object Observe(IntPtr window,Action check,Session session)
    {
        check();
        using(var ocr=new StoryOcr())
        using(var source=new ClientCapture(window,check)) {
            var reader=new StoryReader(source.Width,source.Height,ocr);
            var timer=Stopwatch.StartNew();
            var loop=new StoryLoop(()=>timer.ElapsedMilliseconds,()=>reader.Read(source.Grab()),check,Thread.Sleep);
            return loop.Run(session);
        }
    }
}
