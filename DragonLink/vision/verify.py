"""Compare the installed C# model with the training implementation. Offline."""
from train import np, data, fwd, patches, Path
import os
import re
import struct
import subprocess
import tempfile

root=Path(__file__).resolve().parents[1]
source=(root/'PatchWeights.cs').read_text(encoding='utf-8')
arrays=re.findall(r'float\[\] \w+ = \{([^}]+)\}',source)
shapes=[(8,27),(8,),(12,392),(12,),(3,12),(3,)]
weights=[np.fromstring(a.strip().rstrip(',').replace('f',''),sep=',',dtype='f').reshape(s).T
         for a,s in zip(arrays,shapes,strict=True)]
compiler=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
x,y=data(4500,8792,True)
rgb=np.rint((x+1)*127.5).astype('uint8')
bgra=np.zeros((len(x),16,16,4),dtype='uint8')
bgra[:,:,:,:3]=rgb[:,:,:,::-1]
ref=fwd(patches(rgb.astype('f')/127.5-1),weights)[2]
with tempfile.TemporaryDirectory() as d:
    exe=Path(d)/'verify.exe'
    subprocess.run([compiler,'/nologo','/optimize+','/codepage:65001','/out:'+str(exe),
                    'PatchWeights.cs','CombatWeights.cs','PatchNet.cs',root/'tests'/'ModelParity.cs'],cwd=root,check=True)
    raw=subprocess.check_output([exe],input=struct.pack('<i',len(x))+bgra.tobytes())
scores=np.frombuffer(raw,dtype='uint8').reshape(-1,3)
error=int(np.abs(scores-np.floor(ref*100)).max())
if error>1 or scores.shape!=ref.shape:
    raise ValueError('Score mismatch between Python and C#')
print('C# / Python, synthetic RGB patches:',len(x),'maximum score difference:',error,'point(s)')
for i,cutoff in [(1,70),(2,80)]:
    pred=scores[:,i]>=cutoff
    tp=int(((y==i)&pred).sum())
    print(('bar' if i==1 else 'gold'),'TP',tp,'FP',int(pred.sum())-tp,'FN',int((y==i).sum())-tp)
    if tp<.90*(y==i).sum() or tp<.96*pred.sum():
        raise ValueError('Held-out synthetic patch regression')
