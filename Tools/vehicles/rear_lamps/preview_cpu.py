"""Geometry-only CPU review fallback, NOT Blender/Unity appearance proof. No external packages except numpy."""
import sys,os,math,struct,zlib,ctypes,tempfile,subprocess
from pathlib import Path
import numpy as np
from glb import read,acc,worlds

_native=None
def ptr(a):return a.ctypes.data_as(ctypes.POINTER(ctypes.c_double))
def native():
 global _native
 if _native is None:
  source=Path(__file__).with_name('raster.cpp');lib=Path(tempfile.gettempdir())/('rear-lamp-raster-'+str(int(source.stat().st_mtime))+'.dylib')
  if not lib.exists():subprocess.run(['clang++','-O3','-std=c++17','-dynamiclib',str(source),'-o',str(lib)],check=True)
  _native=ctypes.CDLL(str(lib));_native.raster.argtypes=[ctypes.c_int,ctypes.c_int,ctypes.c_int]+[ctypes.POINTER(ctypes.c_double)]*4
 return _native

def png(path,a):
 def ch(t,b):return struct.pack('>I',len(b))+t+b+struct.pack('>I',zlib.crc32(t+b)&0xffffffff)
 h,w,_=a.shape; open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>2I5B',w,h,8,2,0,0,0))+ch(b'IDAT',zlib.compress(b''.join(b'\0'+r.tobytes() for r in a)))+ch(b'IEND',b''))
def render(path,out):
 d,b=read(path); W=worlds(d); width=900;height=950
 # Near rear, slight view of the right corner. Same framing for all vans in normalized rear height.
 f=np.array([-.25,-.12,1.]); f/=np.linalg.norm(f); r=np.cross(f,[0,1,0]); r/=np.linalg.norm(r); up=np.cross(r,f)
 allv=[]; data=[]
 for ni,M in W.items():
  n=d['nodes'][ni]
  if 'mesh' not in n or n.get('name')=='windscreen_fx':continue
  for p in d['meshes'][n['mesh']]['primitives']:
   v=acc(d,b,p['attributes']['POSITION']); v=(np.c_[v,np.ones(len(v))]@M.T)[:,:3]; idx=acc(d,b,p['indices']).reshape(-1,3)
   mat=d['materials'][p['material']];name=mat['name']; pbr=mat.get('pbrMetallicRoughness',{}); c=np.array(pbr.get('baseColorFactor',[.5,.5,.5,1.]))
   if mat.get('alphaMode')=='BLEND':continue
   data.append((v,idx,c[:3],pbr.get('metallicFactor',1),name,np.asarray(mat.get('emissiveFactor',[0,0,0]))));allv.append(v)
 v=np.concatenate(allv); low=v.min(0);high=v.max(0); target=np.array([0,(high[1]+low[1])/2,low[2]+.4]); scale=height/(high[1]-low[1]+.5)
 pix=np.full((height,width,3),.19); depth=np.full((height,width),np.inf)
 for v,idx,col,metal,name,emission in data:
  q=v-target; xy=np.c_[q@r*scale+width/2,height/2-q@up*scale]; zz=q@f
  # Native rasterization only accelerates the geometry review; shading stays deliberately simple.
  P=np.stack((xy[idx,0],xy[idx,1],zz[idx]),axis=-1)
  N=np.cross(v[idx[:,1]]-v[idx[:,0]],v[idx[:,2]]-v[idx[:,0]]);N/=np.maximum(np.linalg.norm(N,axis=1,keepdims=True),1e-9)
  shade=.35+.65*np.abs(N@np.array([.3,.65,-.7]));C=col[None,:]*shade[:,None]
  if metal>.5:C=C*(.55+.45*np.abs(N[:,1,None]))+.2*metal*np.abs(N[:,1,None])
  C+=emission[None,:]
  native().raster(width,height,len(idx),ptr(np.ascontiguousarray(P)),ptr(np.ascontiguousarray(C)),ptr(depth),ptr(pix))

 png(out,np.asarray(np.clip(pix,0,1)**(1/2.2)*255,np.uint8))
if __name__=='__main__':render(sys.argv[1],sys.argv[2])
