# downscale textures + rasterize region/position maps in UV space
import sys, numpy as np, glob, os
from PIL import Image
W=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/work')
R=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free')
OUT=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/game2k')
os.makedirs(OUT,exist_ok=True)
N=2048
def regclass(b):
    if b in('neck',):return 2
    if b.startswith(('head','jaw','eye','mouth')):return 1
    if b.startswith(('spine','shoulder')):return 3
    if b in('hip','root'):return 4
    if b.startswith(('upperarm','lowerarm')):return 5
    if b.startswith(('hand','thumb','index','middle','ring','pinky')):return 6
    if b.startswith(('upperleg',)):return 7
    if b.startswith('lowerleg'):return 8
    if b.startswith(('foot','ball')):return 9
    return 0
def raster(d):
    P,T,UV,dom,bones=d['P'],d['T'],d['UV'],d['dom'],list(d['bones'])
    rc=np.array([regclass(b) for b in bones]+[0])
    reg=np.zeros((N,N),np.uint8); pos=np.zeros((N,N,3),np.float32)
    for t in range(len(T)):
        uv=UV[t]*[N,N]; x=uv[:,0]; y=(1-UV[t][:,1])*N
        x0,x1=int(max(0,np.floor(x.min()))),int(min(N-1,np.ceil(x.max())))
        y0,y1=int(max(0,np.floor(y.min()))),int(min(N-1,np.ceil(y.max())))
        if x1<x0 or y1<y0: continue
        xs,ys=np.meshgrid(np.arange(x0,x1+1)+.5,np.arange(y0,y1+1)+.5)
        den=(y[1]-y[2])*(x[0]-x[2])+(x[2]-x[1])*(y[0]-y[2])
        if abs(den)<1e-12: continue
        a=((y[1]-y[2])*(xs-x[2])+(x[2]-x[1])*(ys-y[2]))/den
        b=((y[2]-y[0])*(xs-x[2])+(x[0]-x[2])*(ys-y[2]))/den
        c=1-a-b; e=-0.02  # slight dilation
        m=(a>=e)&(b>=e)&(c>=e)
        if not m.any(): continue
        vi=T[t]; p=a[...,None]*P[vi[0]]+b[...,None]*P[vi[1]]+c[...,None]*P[vi[2]]
        r=rc[dom[vi]]; w=np.stack([a,b,c],-1).argmax(-1); rr=r[w]
        sub=reg[y0:y1+1,x0:x1+1]; sub[m]=rr[m]
        pos[y0:y1+1,x0:x1+1][m]=p[m]
    return reg,pos
chars={'eric':'rp_eric_rigged_001_U3D/tex/rp_eric_rigged_001','claudia':'rp_claudia_rigged_002_U3D/tex/rp_claudia_rigged_002','carla':'rp_carla_rigged_001_U3D/tex/rp_carla_rigged_001',
'sophia':'animated/rp_sophia_animated_003_idling_U3D/tex/rp_sophia_rigged_003','manuel':'animated/rp_manuel_animated_001_dancing_U3D/tex/rp_manuel_rigged_001','nathan':'animated/rp_nathan_animated_003_walking_U3D/tex/rp_nathan_rigged_003'}
n=sys.argv[1]; base=os.path.join(R,chars[n])
d=np.load(f'{W}/{n}.npz')
reg,pos=raster(d)
np.savez_compressed(f'{W}/{n}_maps.npz',reg=reg,pos=pos.astype(np.float16))
im=Image.open(base+'_dif.jpg'); im.draft('RGB',(N,N)); im=im.convert('RGB').resize((N,N),Image.LANCZOS); im.save(f'{W}/{n}_dif2k.png')
nm=Image.open(base+'_norm.jpg'); nm.draft('RGB',(N,N)); a=np.asarray(nm.convert('RGB').resize((N,N),Image.LANCZOS)).astype(np.float32)/127.5-1
a/=np.linalg.norm(a,axis=-1,keepdims=True)+1e-6
for r,nn in((N,'2k'),(1024,'1k')):
    b=a if r==N else np.asarray(Image.fromarray(((a+1)*127.5).clip(0,255).astype(np.uint8)).resize((r,r),Image.LANCZOS)).astype(np.float32)/127.5-1
    b/=np.linalg.norm(b,axis=-1,keepdims=True)+1e-6
    Image.fromarray(((b+1)*127.5).round().clip(0,255).astype(np.uint8)).save(f'{OUT}/{n}_norm_{nn}.png')
g=Image.open(base+'_gm.tga'); print(n,'gm mode',g.mode,g.size)
g2=g.resize((N,N),Image.LANCZOS); g2.save(f'{OUT}/{n}_gm_2k.png'); g.resize((1024,1024),Image.LANCZOS).save(f'{OUT}/{n}_gm_1k.png')
ga=np.asarray(g2); print('gm chan means',ga.reshape(-1,ga.shape[-1]).mean(0) if ga.ndim==3 else ga.mean())
Image.fromarray((np.array([0,40,70,100,130,160,190,220,250,30],np.uint8)[reg])).save(f'{W}/{n}_reg.png')
print('done',n)
