using System;
using System.IO;

// Same 8-bit crops for the old and new classifier. No input, device or capture API.
static class CombatParity
{
    static void Main()
    {
        var baseline=new PatchNet();
        var larger=PatchNet.ForCombat();
        using(var input=new BinaryReader(Console.OpenStandardInput()))
        using(var output=new BinaryWriter(Console.OpenStandardOutput())) {
            int count=input.ReadInt32();
            for(int i=0;i<count;i++) {
                byte[] pixels=input.ReadBytes(1024);
                if(pixels.Length!=1024) throw new EndOfStreamException();
                output.Write((byte)baseline.Score(pixels,16,16,7.5f,7.5f,16,16,PatchNet.Bar));
                output.Write((byte)larger.Score(pixels,16,16,7.5f,7.5f,16,16,PatchNet.Bar));
            }
        }
    }
}
