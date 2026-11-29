"""Minimal lossless GLB container/accessor helpers; Blender's bundled Python provides numpy."""
import json, struct
import numpy as np
DT={5120:'i1',5121:'u1',5122:'<i2',5123:'<u2',5125:'<u4',5126:'<f4'}
NC={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}
def read(path):
 r=open(path,'rb').read(); magic,ver,total=struct.unpack_from('<III',r); assert magic==0x46546c67 and ver==2 and total==len(r)
 n,k=struct.unpack_from('<II',r,12); assert k==0x4e4f534a
 d=json.loads(r[20:20+n]); size,k=struct.unpack_from('<II',r,20+n); assert k==0x004e4942
 return d,bytearray(r[28+n:28+n+size])
def write(path,d,b):
 b+=b'\0'*(-len(b)%4); d['buffers'][0]['byteLength']=len(b)
 j=json.dumps(d,separators=(',',':')).encode(); j+=b' '*(-len(j)%4)
 open(path,'wb').write(struct.pack('<5I',0x46546c67,2,28+len(j)+len(b),len(j),0x4e4f534a)+j+struct.pack('<2I',len(b),0x004e4942)+b)
def acc(d,b,i):
 a=d['accessors'][i]; bv=d['bufferViews'][a['bufferView']]; dt=np.dtype(DT[a['componentType']]); nc=NC[a['type']]
 return np.ndarray((a['count'],nc),dtype=dt,buffer=b,offset=bv.get('byteOffset',0)+a.get('byteOffset',0),strides=(bv.get('byteStride',dt.itemsize*nc),dt.itemsize)).copy()
def add(d,b,x,kind):
 idx=kind=='SCALAR'; x=np.asarray(x,dtype='<u4' if idx else '<f4'); data=x.tobytes(); off=len(b)+(-len(b)%4); b+=b'\0'*(off-len(b))+data
 d['bufferViews'].append(dict(buffer=0,byteOffset=off,byteLength=len(data),target=34963 if idx else 34962))
 a=dict(bufferView=len(d['bufferViews'])-1,componentType=5125 if idx else 5126,count=len(x),type=kind)
 if kind=='VEC3': a.update(min=x.min(0).tolist(),max=x.max(0).tolist())
 d['accessors'].append(a); return len(d['accessors'])-1
def matrix(n):
 if 'matrix' in n:return np.array(n['matrix']).reshape(4,4).T
 x,y,z,w=n.get('rotation',[0,0,0,1]); M=np.eye(4)
 M[:3,:3]=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])*np.array(n.get('scale',[1,1,1]))
 M[:3,3]=n.get('translation',[0,0,0]); return M
def worlds(d):
 out={}
 def walk(i,M):
  W=M@matrix(d['nodes'][i]); out[i]=W
  for c in d['nodes'][i].get('children',[]):walk(c,W)
 for r in d['scenes'][d.get('scene',0)]['nodes']:walk(r,np.eye(4))
 return out
def stats(d):
 p=[p for m in d['meshes'] for p in m['primitives']]
 return dict(triangles=sum(d['accessors'][p['indices']]['count']//3 for p in p),materials=len(d['materials']),used_materials=len({p['material'] for p in p}))
def components(v,t):
 """Triangle islands after 10 micrometre welding. Connectivity only; never changes positions."""
 _,inv=np.unique(np.round(v,5),axis=0,return_inverse=True);parent=np.arange(inv.max()+1)
 def root(x):
  while parent[x]!=x:parent[x]=parent[parent[x]];x=parent[x]
  return x
 for a,c,e in inv[t]:
  ra,rc,re=root(a),root(c),root(e);parent[rc]=ra;parent[re]=ra
 groups={}
 for tri in t:groups.setdefault(int(root(inv[tri[0]])),[]).append(tri)
 return [np.array(x,dtype=np.int64) for x in groups.values()]
