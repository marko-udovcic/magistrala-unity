"""Read-only rear geometry/material audit. Run with Blender or its bundled Python (numpy)."""
import sys,json,glob,os
import numpy as np
from glb import read,acc,worlds,stats
VANS={'l4h1':('KombiL4H1','kombi-l4h1',-3.2),'galebl3h2':('GalebL3H2','galeb',-2.65),'sprinter':('SprinterFirma','sprinter',-3.12),'mali':('MaliKombi','mali-kombi',-1.89)}
def audit(path,rear):
 d,b=read(path); W=worlds(d); parts=[]
 for ni,M in W.items():
  n=d['nodes'][ni]
  if 'mesh' not in n:continue
  for si,p in enumerate(d['meshes'][n['mesh']]['primitives']):
   mat=d['materials'][p['material']]; name=mat['name']
   if not any(t in name.lower() for t in ['lamp','light','reflector','l_']):continue
   v=acc(d,b,p['attributes']['POSITION']);v=(np.c_[v,np.ones(len(v))]@M.T)[:,:3];t=acc(d,b,p['indices']).reshape(-1,3);sel=(v[t].mean(1)[:,2]<rear);t=t[sel]
   if not len(t):continue
   # Connectivity after welding coincident positions: split bulbs / bowls / ridges even across UV seams.
   _,inv=np.unique(np.round(v,5),axis=0,return_inverse=True);parent=np.arange(inv.max()+1)
   def root(x):
    while parent[x]!=x:parent[x]=parent[parent[x]];x=parent[x]
    return x
   for a,c,e in inv[t]:
    ra,rc,re=root(a),root(c),root(e);parent[rc]=ra;parent[re]=ra
   groups={}
   for tri in t:groups.setdefault(int(root(inv[tri[0]])),[]).append(tri)
   comps=[]
   for tris in groups.values():
    vv=v[np.array(tris).ravel()];lo=vv.min(0);hi=vv.max(0)
    comps.append(dict(triangles=len(tris),min=np.round(lo,5).tolist(),max=np.round(hi,5).tolist(),depth=round(float(hi[2]-lo[2]),5)))
   parts.append(dict(node=n.get('name'),mesh=n['mesh'],slot=si,material=mat,triangles=len(t),components=sorted(comps,key=lambda x:-x['triangles'])))
 return dict(path=path,counts=stats(d),parts=parts)
if __name__=='__main__':
 args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else sys.argv[1:];out=args[0];os.makedirs(out,exist_ok=True);result={}
 for van,(folder,stem,rear) in VANS.items():
  result[van]=[audit(p,rear) for p in sorted(glob.glob('Assets/Resources/Vehicles/'+folder+'/'+stem+'*.glb'))]
 json.dump(result,open(out+'/diagnosis.json','w'),indent=2)
 for van,lods in result.items():
  print('\n'+van)
  for x in lods:
   print(os.path.basename(x['path']),x['counts'])
   if '_lod' in x['path']:continue
   for p in x['parts']:
    print(p['node'],p['material']['name'],p['triangles'],'tri',len(p['components']),'parts',json.dumps(p['material']))
    for c in p['components'][:6]:print(' ',c)
