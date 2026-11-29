import sys, os, numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from lab import rgb2lab
from PIL import Image
from scipy import ndimage as nd
W=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/work')
n=sys.argv[1]; D=W
d=np.load(f'{D}/{n}.npz'); mp=np.load(f'{D}/{n}_maps.npz'); reg=mp['reg']; pos=mp['pos'].astype(np.float32)
bones=list(d['bones']); bh=d['bh']
img=np.asarray(Image.open(f'{D}/{n}_dif2k.png')).astype(np.float32)/255
lab=rgb2lab(img)
eye=(bh[bones.index('eye_l')]+bh[bones.index('eye_r')])/2; head=bh[bones.index('head')]
fwd=np.sign(eye[1]-head[1]); ez=eye[2]
H=pos[...,2]; Y=pos[...,1]
face=(reg==1)&((Y-head[1])*fwd>0.04)&(H<ez-0.015)&(H>ez-0.07)
ref=np.median(lab[face],0)
dab=np.hypot(lab[...,1]-ref[1],lab[...,2]-ref[2]); dL=np.abs(lab[...,0]-ref[0])
chroma=np.hypot(lab[...,1],lab[...,2])
tol={'sophia':(17,38)}.get(n,(11,28))
skin=(dab<tol[0])&(dL<tol[1])&(chroma>12)&(reg>0)
skin=nd.binary_opening(skin,iterations=1)
def med(m):
    m=m&~skin&(reg>0)
    return np.median(lab[m],0) if m.sum()>200 else None
seeds={}
seeds['hair']=med((reg==1)&(H>ez+0.03))
seeds['top']=med((reg==3)&(H>np.percentile(H[reg==3],60)))
seeds['top2']=med(reg==5)
seeds['bottom']=med(reg==8)
seeds['shoes']=med((reg==9))
cfg={'eric':{},'claudia':{},'carla':{},'sophia':{},'manuel':{},'nathan':{}}[n]
if seeds['top2'] is not None and np.linalg.norm(seeds['top2']-seeds['top'])<15: seeds['top2']=None
if seeds['top2'] is not None and np.hypot(seeds['top2'][1]-ref[1],seeds['top2'][2]-ref[2])<20: seeds['top2']=None
close=np.linalg.norm(seeds['top']-seeds['bottom'])<25 and n!='claudia'
LW=1.6 if n=='claudia' else 0.6
zhip=bh[bones.index('hip')][2]
lab_ids={'skin':1,'hair':2,'top':3,'top2':4,'bottom':5,'shoes':6}
allowed={1:['hair'],2:['hair','top','top2'],3:['hair','top','top2'],4:['top','top2','bottom'],5:['top','top2','hair'],6:[],7:['bottom','top','top2','shoes'],8:['bottom','shoes'],9:['bottom','shoes']}
if close:
    allowed[3]=['hair','top','top2']; allowed[4]=['bottom','top2']; hipsplit=True; allowed[7]=['bottom']
cls=np.zeros(reg.shape,np.uint8)
for r,al in allowed.items():
    m=(reg==r)&~skin
    al=[a for a in al if seeds.get(a) is not None]
    if not al: cls[m]=7; continue
    dist=np.stack([np.linalg.norm((lab[m]-seeds[a])*[LW,1,1],axis=-1) for a in al],-1)
    cls[m]=np.array([lab_ids[a] for a in al])[dist.argmin(-1)]
if close:
    # crni prsluk/sako preko crnih hlača: u zoni kukova iznad pojasa = gornji dio
    zb=float(sys.argv[2]) if len(sys.argv)>2 else zhip+0.06
    cls[(reg==4)&~skin&(cls==5)&(H>zb)]=3
cls[skin]=1
# head region non-skin below eyes and not hair -> other (beard/eyes/lips)
cls[(reg==1)&~skin&(H<ez-0.01)&(cls==2)]=7
cls[(reg==6)&~skin]=7
# mode filter to clean speckle per class
out=np.zeros_like(cls); best=np.zeros(cls.shape,np.float32)
for c in range(1,8):
    s=nd.uniform_filter((cls==c).astype(np.float32),5)
    upd=s>best; out[upd]=c; best[upd]=s[upd]
out[reg==0]=0
np.save(f'{D}/{n}_cls.npy',out)
pal=np.array([[0,0,0],[230,180,140],[120,60,20],[220,30,30],[240,160,0],[30,60,220],[30,200,60],[200,0,200]],np.uint8)
Image.fromarray(np.concatenate([pal[out],(img*255).astype(np.uint8)],1)).resize((1024,512)).save(f'{D}/{n}_cls.jpg')
print('zhip',zhip);print(n,'ref',ref.round(1),{k:(None if v is None else v.round(0).tolist()) for k,v in seeds.items()},'fwd',fwd)
