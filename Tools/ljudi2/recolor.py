# Renderpeople varijante: prebojanje odjeće/kože/kose + brada, 2K i 1K difuzne teksture
# python -I recolor.py [id ...]   (treba prep.py + classify.py prije)
import sys, os, json, numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from lab import rgb2lab, lab2rgb
from PIL import Image
from scipy import ndimage as nd
W=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/work')
OUT=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/game2k')
V=json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'varijante.json')))['varijante']
IDS={'skin':1,'hair':2,'top':3,'top2':4,'bottom':5,'shoes':6,'other':7}
HAIR={'crna':(13,2,1),'smeda':(24,8,12),'plava':(52,6,24),'sijeda':(60,1,6)}
SKIN={'tan':(-7,2,4),'blijeda':(6,-2,-3)}
def hexlab(h): return rgb2lab(np.array([int(h[i:i+2],16)/255 for i in (1,3,5)]))
cache={}
def base(n):
    if n in cache: return cache[n]
    img=np.asarray(Image.open(f'{W}/{n}_dif2k.png')).astype(np.float32)/255
    cls=np.load(f'{W}/{n}_cls.npy'); mp=np.load(f'{W}/{n}_maps.npz'); d=np.load(f'{W}/{n}.npz')
    lab=rgb2lab(img)
    # ukloni logotipe/natpise: kromatski outlieri i bijele pruge na obući/hlačama -> medijan klase
    for c in (5,6):
        m=cls==c
        if m.sum()<100: continue
        med=np.median(lab[m],0)
        out=m&((np.hypot(lab[...,1]-med[1],lab[...,2]-med[2])>28)|((c==6)&(lab[...,0]>med[0]+35)&(np.hypot(lab[...,1],lab[...,2])<12)))
        out=nd.binary_dilation(out,iterations=2)&m
        if out.any():
            # zamijeni lokalnim prosjekom ne-outliera (zadrži malo šuma)
            ok=(m&~out).astype(np.float32); acc=np.stack([nd.gaussian_filter(lab[...,k]*ok,6) for k in range(3)],-1)
            wts=nd.gaussian_filter(ok,6)[...,None]+1e-4; fill=acc/wts
            fill=np.where(wts>0.05,fill,med)
            lab[out]=fill[out]
    cache[n]=(lab,cls,mp,d); return cache[n]
def soft(m,s=1.2): return nd.gaussian_filter(m.astype(np.float32),s)[...,None]
def recolor(lab,m,target,contrast=1.0,keepab=0.35):
    if m.sum()<50: return lab
    mean=lab[m].mean(0); t=hexlab(target) if isinstance(target,str) else np.array(target,float)
    Ls=np.clip(lab[...,0]-mean[0],-60,60)
    # tamna odjeća ima stisnut raspon -> pojačaj detalje kad svjetlimo
    k=contrast*(1.0+min(0.4,max(0,(t[0]-mean[0]))/80))
    new=np.stack([t[0]+Ls*k,t[1]+(lab[...,1]-mean[1])*keepab,t[2]+(lab[...,2]-mean[2])*keepab],-1)
    w=soft(m); return lab*(1-w)+new*w
def beard(lab,cls,mp,d,kind,n):
    bones=list(d['bones']); bh=d['bh']
    eye=(bh[bones.index('eye_l')]+bh[bones.index('eye_r')])/2; head=bh[bones.index('head')]
    pos=mp['pos'].astype(np.float32); reg=mp['reg']; ez=eye[2]
    H=pos[...,2]; fy=(pos[...,1]-head[1])*np.sign(eye[1]-head[1]); X=np.abs(pos[...,0]-head[0])
    z=(reg==1)|(reg==2)
    # zona brade: ispod nosa, sprijeda i uz čeljust; izostavi usne (sredina usta)
    top=np.clip((ez-0.045-H)/0.015,0,1)   # ispod nosa
    jaw=np.clip((H-(ez-0.16))/0.02,0,1)    # do ispod brade
    front=np.clip((fy+0.03)/0.03,0,1)
    cheek=np.clip(1-np.maximum(0,(H-(ez-0.075)))/0.02*(X>0.035),0,1)  # obrazi samo nisko
    lips=np.exp(-((H-(ez-0.075))/0.008)**2-(X/0.022)**2)
    w=top*jaw*front*cheek*(1-0.85*lips)*z*(cls==1)
    w=nd.gaussian_filter(w,1.5)
    rng=np.random.default_rng(7); noise=nd.gaussian_filter(rng.random(w.shape),0.6); noise=(noise-noise.min())/(np.ptp(noise)+1e-6)
    strength={'strnjika':0.32,'puna':0.8,'sijeda':0.6}[kind]
    a=np.clip(w*strength*(0.55+0.9*noise),0,1)[...,None]
    col=np.array(HAIR['sijeda'] if kind=='sijeda' else (18,4,6))
    return lab*(1-a)+col*a
def make(v):
    n=v['lik']; lab,cls,mp,d=base(n); lab=lab.copy()
    for part in ('top','top2','bottom','shoes'):
        if part in v: lab=recolor(lab,cls==IDS[part],v[part])
    if 'kosa' in v:
        m=cls==2; mean=lab[m].mean(0); t=np.array(HAIR[v['kosa']],float)
        k=0.8 if v['kosa'] in('sijeda','plava') else 0.6
        new=np.stack([t[0]+(lab[...,0]-mean[0])*k,t[1]+(lab[...,1]-mean[1])*0.3,t[2]+(lab[...,2]-mean[2])*0.3],-1)
        if v['kosa']=='sijeda': new[...,0]+=nd.gaussian_filter(np.random.default_rng(3).random(m.shape),0.7)*14-7
        w=soft(m,1.5); lab=lab*(1-w)+new*w
        # postojeća brada (other u zoni lica) prati kosu
        if v['kosa']=='sijeda' and 'brada' not in v: pass
    if 'koza' in v:
        dl=np.array(SKIN[v['koza']],float); w=soft(cls==1,2.0)
        lab=lab+dl*w
    if 'brada' in v:
        if v['brada']=='sijeda':
            # posijedi postojeću bradu (tamni pikseli kože/other u zoni lica)
            reg=mp['reg']; H=mp['pos'][...,2].astype(np.float32); bones=list(d['bones']); ez=(d['bh'][bones.index('eye_l')][2]+d['bh'][bones.index('eye_r')][2])/2
            m=(cls==7)&(reg==1)&(H<ez-0.03)&(lab[...,0]<40)
            w=soft(m,1.0)*0.55; g=np.array(HAIR['sijeda'],float)
            lab=lab*(1-w)+np.stack([g[0]+(lab[...,0]-30)*0.5,lab[...,1]*0.2,lab[...,2]*0.2],-1)*w
        lab=beard(lab,cls,mp,d,v['brada'],n)
    rgb=(lab2rgb(lab)*255).round().clip(0,255).astype(np.uint8)
    im=Image.fromarray(rgb)
    im.save(f"{OUT}/{v['id']}_dif_2k.jpg",quality=90,optimize=True)
    im.resize((1024,1024),Image.LANCZOS).save(f"{OUT}/{v['id']}_dif_1k.jpg",quality=90,optimize=True)
    return im
if __name__=='__main__':
    os.makedirs(OUT,exist_ok=True)
    sel=sys.argv[1:]
    for v in V:
        if sel and v['id'] not in sel and v['lik'] not in sel: continue
        make(v); print('ok',v['id'])
