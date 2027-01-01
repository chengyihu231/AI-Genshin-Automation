using System;

// 16x16x3 -> valid 3x3/2 convolution -> ReLU -> dense/ReLU -> scores.
// Learned weights are compiled once. No model loader, service or GPU allocation.
internal sealed class PatchNet
{
    internal const string Model = "hud-trail-cnn-v1";
    internal const string CombatModel = "hud-combat-cnn-green7-synthetic";
    internal const int Bar = 1, Gold = 2;
    readonly float[] rgb = new float[768], features, hidden, scores;
    readonly int[] columns = new int[16];
    readonly float[] w1,b1,w2,b2,w3,b3;
    public int ParameterCount { get { return w1.Length+b1.Length+w2.Length+b2.Length+w3.Length+b3.Length; } }
    public PatchNet(): this(PatchWeights.W,PatchWeights.B,PatchWeights.V,
                           PatchWeights.C,PatchWeights.Z,PatchWeights.F) {}
    internal static PatchNet ForCombat()
    {
        return new PatchNet(CombatWeights.W,CombatWeights.B,CombatWeights.V,
                            CombatWeights.C,CombatWeights.Z,CombatWeights.F);
    }
    public PatchNet(float[] w,float[] b,float[] v,float[] c,float[] z,float[] f)
    {
        w1=w; b1=b; w2=v; b2=c; w3=z; b3=f;
        if(b.Length==0 || c.Length==0 || f.Length<2 || w.Length!=27*b.Length ||
           v.Length!=49*b.Length*c.Length || z.Length!=c.Length*f.Length)
            throw new ArgumentException("VISION_WEIGHTS_SHAPE");
        features=new float[49*b.Length];
        hidden=new float[c.Length];
        scores=new float[f.Length];
    }

    // Input is a BGRX client frame. Crop coordinates and spans are in native pixels.
    internal int Score(byte[] pixels, int width, int height, float cx, float cy,
                       float spanX, float spanY, int label)
    {
        int next=0;
        for(int x=0;x<16;x++)
            columns[x]=4*Math.Max(0,Math.Min(width-1,(int)(cx+.5f+(x-7.5f)*spanX/16)));
        for(int y=0;y<16;y++) {
            int row=4*width*Math.Max(0,Math.Min(height-1,(int)(cy+.5f+(y-7.5f)*spanY/16)));
            for(int x=0;x<16;x++) {
                int i=row+columns[x];
                rgb[next++]=pixels[i+2]/127.5f-1;
                rgb[next++]=pixels[i+1]/127.5f-1;
                rgb[next++]=pixels[i]/127.5f-1;
            }
        }
        return Predict(rgb,label);
    }
    internal int Predict(float[] input,int label)
    {
        int index=0;
        for(int y=0;y<14;y+=2)
        for(int x=0;x<14;x+=2)
        for(int filter=0;filter<b1.Length;filter++) {
            float sum=b1[filter];
            int w=filter*27;
            for(int dy=0;dy<3;dy++) {
                int start=48*(y+dy)+x*3;
                for(int j=start;j<start+9;j++) sum+=input[j]*w1[w++];
            }
            features[index++]=sum>0 ? sum : 0;
        }
        for(int i=0;i<hidden.Length;i++) {
            float sum=b2[i];
            int offset=features.Length*i;
            for(int j=0;j<features.Length;j++) sum+=features[j]*w2[offset+j];
            hidden[i]=sum>0 ? sum : 0;
        }
        for(int i=0;i<scores.Length;i++) {
            float sum=b3[i];
            for(int j=0;j<hidden.Length;j++) sum+=hidden[j]*w3[hidden.Length*i+j];
            scores[i]=sum;
        }
        double total=0;
        for(int i=0;i<scores.Length;i++) total+=Math.Exp(scores[i]-scores[label]);
        return (int)Math.Floor(100/total);
    }
}
