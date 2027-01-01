"""Compare both compiled combat scorers on unseen synthetic crops. CPU only."""
from train_combat import np, Path, SHAPES, forward, patches, field, data, raster
import os
import re
import struct
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def load():
    source = (ROOT/'CombatWeights.cs').read_text(encoding='utf-8')
    arrays = re.findall(r'float\[\] \w+ = \{([^}]+)\}',source)
    return [np.fromstring(a.strip().rstrip(',').replace('f',''),sep=',',dtype='f').reshape(s).T
            for a,s in zip(arrays,SHAPES,strict=True)]


def metrics(y,score):
    pred = score>=70
    tp = int((y & pred).sum())
    fp = int(pred.sum())-tp
    fn = int(y.sum())-tp
    return dict(tp=tp,fp=fp,fn=fn,precision=round(tp/max(1,tp+fp),5),recall=round(tp/max(1,tp+fn),5))


def verify(exe,p,name,x,y,group=None):
    rgb = np.rint((x+1)*127.5).astype('uint8')
    bgrx = np.zeros((len(x),16,16,4),dtype='uint8')
    bgrx[:,:,:,:3] = rgb[:,:,:,::-1]
    raw = subprocess.check_output([exe],input=struct.pack('<i',len(x))+bgrx.tobytes())
    scores = np.frombuffer(raw,dtype='uint8').reshape(len(y),2)
    ref = np.concatenate([forward(patches(a.astype('f')/127.5-1),p)[2][:,1]
                          for a in np.array_split(rgb,25)])
    error = int(np.abs(scores[:,1]-np.floor(ref*100)).max())
    if error>1 or not np.isfinite(ref).all():
        raise ValueError('C# and Python differ')
    stats = [metrics(y==1,s) for s in scores.T]
    print(name,len(y),'max_delta',error,'v1',stats[0],'green7-synthetic',stats[1])
    if group is not None:
        subset = group<5
        print('short positive',int(subset.sum()),'accepted v1/green7-synthetic',(scores[subset]>=70).sum(0))
    if stats[1]['precision']<.96 or stats[1]['recall']<.9:
        raise ValueError('Synthetic accuracy below release floor')


if __name__=='__main__':
    weights = load()
    print('Synthetic only. Threshold 70. Parameters',sum(a.size for a in weights))
    compiler = Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    with tempfile.TemporaryDirectory() as d:
        exe = Path(d)/'verify.exe'
        subprocess.run([compiler,'/nologo','/optimize+','/codepage:65001','/out:'+str(exe),
                        'PatchWeights.cs','CombatWeights.cs','PatchNet.cs',ROOT/'tests'/'CombatParity.cs'],
                       cwd=ROOT,check=True)
        verify(exe,weights,'prior generator',*data(4500,8792,True))
        verify(exe,weights,'field stress',*field(12000,63005,True))
        verify(exe,weights,'green glyphs',*field(6000,83201,True,green_fraction=1))
        verify(exe,weights,'raster',*raster(6000,71562))
