"""Train the larger combat-only classifier offline. No game image or client is used."""
from train import np, data, patches, write, Path
import argparse
import time

FILTERS, UNITS = 24, 128
SHAPES = [(FILTERS,27),(FILTERS,),(UNITS,49*FILTERS),(UNITS,),(2,UNITS),(2,)]


def field(n, seed, stress=False, green_fraction=0):
    """Crops around an actual red fill, with a possible dark track to its right.

    Patches represent silhouettes and label strokes only. Hard negatives include
    unlabeled bars, letters under a line, reddish reflections and colored borders.
    """
    rng = np.random.default_rng(seed)
    def u(a,b):
        return rng.uniform(a,b,(n,1,1)).astype('f')
    def color(a,b):
        return rng.uniform(a,b,(n,1,1,3)).astype('f')
    y,x = np.mgrid[:16,:16].astype('f')-7.5
    k = rng.integers(0,16,(n,1,1))
    positive = k < 8
    short = (k < 5) | (k == 8) | (k == 10)
    # Low and high saturation grass, sky, shadow and pale surfaces.
    base = color(30,192)
    base = np.where((u(0,1)<.40)[...,None],np.stack([u(34,140),u(95,200),u(38,139)],-1),base)
    im = base+((x*u(-3,3)+y*u(-4,4))[...,None])
    im += rng.normal(0,24 if stress else 15,im.shape).astype('f')
    def paint(mask,c):
        im[:] = np.where(mask[...,None],c,im)
    xx = x+u(-.31,.31)
    yy = y+u(-.42,.42)
    # The HUD centers the crop on the remaining fill, not on the name.
    half = u(5.65,6.38)
    thick = u(.79,1.55)
    dark = u(45,128)[...,None]+color(-10,10)
    red = np.stack([u(198,255),u(40,107),u(42,109)],-1)
    band = (k < 12) | (k == 15)
    mask = (xx > -half) & ((xx < half) | short)
    paint(band & mask & (np.abs(yy)<thick+.58),color(25,70))
    paint(band & mask & (np.abs(yy)<thick),dark)
    paint(band & (np.abs(xx)<half) & (np.abs(yy)<thick),red)
    # Vary the visibility and alignment of the white outlined level glyphs.
    shift = np.where(short,u(.25,4.1),u(-.95,.95))
    gx = xx-shift
    top = u(-7.55,-4.6)
    gy = np.where(k==9,-yy,yy)
    bound = (np.abs(gx)<u(2.55,6.65)) & (gy>top) & (gy<u(-2.0,-1.54))
    rnd = rng.random((n,16,16))
    stroke = bound & (rnd < u(.24,.69))
    if stress:
        stroke = bound & ((np.abs(np.sin(gx*u(1.11,2.02)+gy*.18))<.58) | (rnd < .16))
    mark = (positive | (k==9) | (k==12) | (k==13) | (k==15)) & stroke
    paint(mark,u(176,249)[...,None]+color(-13,10))
    # Apply the same color distribution to true bars and distractors.
    # An independent stream leaves the geometry and background unchanged.
    if green_fraction:
        tint = np.random.default_rng(seed + 71999)
        green = tint.uniform([75, 190, 38], [154, 254, 137], (n,1,1,3)).astype('f')
        paint(mark & (tint.random((n,1,1)) < green_fraction), green)
    # Light flecks, warm stones, thick marks, off-axis streaks, broken lines.
    paint(((k==8)|(k==10)) & (rnd<.015) & (yy<-2),color(174,248))
    paint((k==11) & (np.abs(yy)<u(2.8,6.8)), red)
    paint((k==12) & (np.abs(yy+.6*xx)<1.1),red)
    paint((k==13) & (np.abs(xx)<half) & (np.abs(yy)<thick),
          np.stack([u(192,252),u(145,207),u(70,160)],-1))
    paint((k==14) & (rnd<.08),red)
    paint((k==15) & (np.abs(xx)<u(1.4,3)) & (np.abs(yy)<thick+.6),base)
    im += rng.normal(0,11 if stress else 6,im.shape).astype('f')
    return np.clip(im,0,255)/127.5-1,positive.reshape(-1).astype(int),k.reshape(-1)


def raster(n,seed):
    """Sample screens of different sizes with a nearest-pixel crop as in PatchNet."""
    rng = np.random.default_rng(seed)
    def u(a,b):
        return rng.uniform(a,b,(n,1,1)).astype('f')
    def c(a,b):
        return rng.uniform(a,b,(n,1,1,3)).astype('f')
    scale = u(.62,1.93)
    t = np.maximum(2,np.rint(u(3.6,7.15)*scale))
    full = np.rint(u(52,129)*scale)
    width = np.rint(full*u(.39,1.01))
    y,x = np.mgrid[:16,:16].astype('f')-7.5
    xx = np.floor(width*.5+x*width*1.33/16)
    h = np.clip(7*t,np.rint(scale*30),np.rint(scale*44))
    yy = np.floor(t*.5+y*h/16)
    bg = c(21,161)
    scene = np.broadcast_to(bg,(n,16,16,3)).copy()
    def paint(mask,rgb):
        scene[:] = np.where(mask[...,None],rgb,scene)
    band = (yy>=0)&(yy<t)&(xx>=0)
    paint(band & (xx<full),c(25,129))
    paint(band & (xx<width),np.stack([u(199,255),u(42,102),u(45,104)],-1))
    center = full/2
    glyph = (np.abs(xx-center) < u(17,29)*scale)&(yy < -u(2,7)*scale)&(yy >= -u(14,19)*scale)
    strokes = ((xx-center+u(-5,5)) % (scale*u(5,9))) < scale*u(2.3,4.7)
    white = glyph & strokes
    draw = u(0,1)>.22
    paint(white & draw,c(183,255))
    label = draw.ravel() & (white.sum(axis=(1,2))>=3)
    scene += rng.normal(0,1.7,scene.shape).astype('f')
    return np.clip(scene,0,255)/127.5-1,label.astype(int)


def corpus():
    # Generate in blocks to bound memory and keep the evaluation seeds separate.
    batches = []
    for i in range(10):
        x,y = data(3000,8100+i)
        batches.append((x,(y==1).astype(int)))
        batches.append(field(6000,9200+i,green_fraction=.35)[:2])
        batches.append(raster(1500,7350+i))
    return tuple(np.concatenate(a) for a in zip(*batches))


def forward(a,p):
    w,b,v,c,z,f = p
    h = np.maximum(a@w+b,0).reshape(-1,49*FILTERS)
    m = np.maximum(h@v+c,0)
    score = m@z+f
    e = np.exp(score-score.max(1,keepdims=True))
    return h,m,e/e.sum(1,keepdims=True)


def fit(x,y,epochs):
    rng = np.random.default_rng(1403)
    def init(i,j):
        return [rng.normal(0,np.sqrt(2/i),(i,j)).astype('f'),np.zeros(j,'f')]
    p = init(27,FILTERS)+init(49*FILTERS,UNITS)+init(UNITS,2)
    mt,vt = [[np.zeros_like(v) for v in p] for _ in range(2)]
    t = 0
    start = time.perf_counter()
    for epoch in range(epochs):
        order = rng.permutation(len(y))
        loss = 0.
        for i in range(0,len(y),256):
            ix = order[i:i+256]
            a = patches(x[ix])
            h,m,d = forward(a,p)
            truth = np.arange(len(ix)),y[ix]
            loss -= float(np.log(np.maximum(d[truth],1e-12)).sum())
            d[truth] -= 1
            d /= len(ix)
            dm = (d@p[4].T)*(m>0)
            dh = ((dm@p[2].T)*(h>0)).reshape(-1,FILTERS)
            t += 1
            rate = (.0016 if epoch < epochs*.72 else .00028)*np.sqrt(1-.999**t)/(1-.9**t)
            for j,g in enumerate((a.T@dh,dh.sum(0),h.T@dm,dm.sum(0),m.T@d,d.sum(0))):
                mt[j] = .9*mt[j]+.1*g
                vt[j] = .999*vt[j]+.001*g*g
                p[j] -= rate*mt[j]/(np.sqrt(vt[j])+1e-8)
        print('epoch',epoch+1,'train_loss',round(loss/len(y),6),
              'elapsed_s',round(time.perf_counter()-start,2),flush=True)
    if not all(np.isfinite(v).all() for v in p):
        raise ValueError('non-finite parameters')
    return p


if __name__=='__main__':
    cli = argparse.ArgumentParser()
    cli.add_argument('--output',type=Path,default=Path(__file__).resolve().parents[1]/'CombatWeights.cs')
    args = cli.parse_args()
    x,y = corpus()
    print('Training patches:',len(x),'positive:',int(y.sum()),'synthetic only',flush=True)
    weights = fit(x,y,16)
    print('Parameters:',sum(v.size for v in weights))
    write(weights,args.output,'CombatWeights')
