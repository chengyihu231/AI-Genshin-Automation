"""Fit a second head for story UI, without using screenshots or OCR data."""
from train import np, train, write, fwd, patches, Path
import argparse

def layouts(n,seed,holdout=False):
    # The top 8 rows are the right-hand reply region, the bottom 8 are the
    # subtitle band. Channels encode gold ink, white ink and dark background.
    r=np.random.default_rng(seed)
    x=np.zeros((n,16,16,3),'f')
    x[:,:,:,:2]=r.exponential(.022,(n,16,16,2))
    x[:,:,:,2]=r.uniform(.01,.96,(n,1,1))
    x[:,8:,:,2]=r.uniform(.5,1,(n,1,1))
    x+=r.normal(0,.055 if holdout else .03,x.shape)
    clutter=r.random((n,16,16))<(.048 if holdout else .025)
    x[clutter]=r.random((clutter.sum(),3))
    y=r.integers(0,3,n)
    for i,kind in enumerate(y):
        case=r.integers(0,6)
        if r.random()<.35: x[i,:,:,2]=r.uniform(.84,1.0)
        # Vary the position and length of names and one to three subtitle lines.
        if kind or case in (0,3,4):
            j=r.integers(8,11)
            half=r.integers(1,3)
            x[i,j,8-half:8+half,0]=r.uniform(.50,1.15)
            x[i,j+1,7:9,0]+=r.uniform(0,.58)
        if kind or case in (1,2,3,5):
            row=r.integers(10,13)
            for t in range(r.integers(1,4)):
                half=r.integers(1,9)
                a=8-half if t==0 or r.random()<.7 else r.integers(0,8)
                x[i,row+t,a:a+half*2,1]=r.uniform(.35,1.4)
        if kind==1 or (not kind and case in (1,4)):
            x[i,r.integers(13,15),7:9,0]=r.uniform(.22,1.1)
        if kind==2 or (not kind and case in (0,2,5)):
            col=r.integers(2,7)
            first=r.integers(4,8)
            for j in range(first,r.integers(0,4),-1):
                x[i,j,col:15,2]=r.uniform(.8,1)
                x[i,j,col:col+r.integers(2,8),1]=r.uniform(.55,1.3)
                if j==first and r.random()<.88:
                    x[i,j,col-1,0]=r.uniform(.55,1.35)
                if r.random()<.55: break
    return np.clip(x,0,1)*2-1,y

if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('--output',type=Path,default=Path(__file__).resolve().parents[1]/'StoryWeights.cs')
    args=cli.parse_args()
    weights=train(20000,18,layouts)
    x,y=layouts(4500,9846,True)
    prob=fwd(patches(x),weights)[2]
    print('Synthetic UI only. Rows=true, columns=other/dialogue/reply.')
    cm=np.zeros((3,3),int)
    np.add.at(cm,(y,prob.argmax(1)),1)
    print(cm)
    for kind in [1,2]:
        pred=prob[:,kind]>=.80
        print('class',kind,'accepted',int(pred.sum()),'correct',int((y[pred]==kind).sum()))
    write(weights,args.output,'StoryWeights')
