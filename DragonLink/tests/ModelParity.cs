using System;
using System.IO;

// Offline test harness for vision/verify.py. Input is a sequence of test patches.
static class ModelParity
{
    static void Main()
    {
        var net=new PatchNet();
        using(var input=new BinaryReader(Console.OpenStandardInput()))
        using(var output=new BinaryWriter(Console.OpenStandardOutput())) {
            int n=input.ReadInt32();
            for(int i=0;i<n;i++) {
                byte[] pixels=input.ReadBytes(16*16*4);
                if(pixels.Length!=1024) throw new EndOfStreamException();
                for(int label=0;label<3;label++)
                    output.Write((byte)net.Score(pixels,16,16,7.5f,7.5f,16,16,label));
            }
        }
    }
}
