"""Read-only material/partition reference for Blender comparison and structural checks.
Mirrors RearLampOptics in glTF coordinates (+Z front). This is a shader approximation, not Unity proof.
Only temporary review GLBs are written by its CLI. Never use this as an asset rebuild step.
"""
import copy,os,sys,math
import numpy as np
from glb import read,write,acc,add,worlds,stats,components
from diagnose import VANS
RENAME={'Lights_Brake':'L_brake','Lights_Reverse':'L_reverse','Lights_Indicator':'L_blink','Lights_Front':'L_head','Lights_Fog':'L_fog','Lights_Marker':'L_marker'}
LAMP={'L_brake','L_tail','L_reverse','L_blink','L_blink_left','L_blink_right','Lamp_Lens','Lamp_Reflector'}
def bulb(p):return p.get('bulb',False) or (max((p['hi']-p['lo'])[:2])<.075 and p['hi'][2]-p['lo'][2]<.09)
def part(v,t,name,source,**kw):
 vv=v[t.ravel()];return dict(v=v,t=t,name=name,source=source,lo=vv.min(0),hi=vv.max(0),**kw)
def baseline(d):
 for m in d['materials']:
  old=m['name'];m['name']=RENAME.get(old,old);p=m.setdefault('pbrMetallicRoughness',{})
  if old=='Lamp_Lens':p.update(baseColorFactor=[.03,.032,.035,.08],metallicFactor=0,roughnessFactor=.02)
  elif old=='Lamp_Reflector':p.update(baseColorFactor=[.95,.95,.95,1],metallicFactor=1,roughnessFactor=.2)
  elif old in ['Body_Paint','Box_White']:p.update(roughnessFactor=.3)
  elif old=='Black_Plastic':p.update(baseColorFactor=[.035,.037,.04,1],metallicFactor=0,roughnessFactor=.6)
  if m['name'].startswith('L_'):m['emissiveFactor']=[0,0,0]
def texture(d,b,name):
 data=open('Assets/Resources/Vehicles/Look/'+name+'.png','rb').read();off=len(b)+(-len(b)%4);b+=b'\0'*(off-len(b))+data
 d['bufferViews'].append(dict(buffer=0,byteOffset=off,byteLength=len(data)))
 d.setdefault('images',[]).append(dict(name=name,bufferView=len(d['bufferViews'])-1,mimeType='image/png'))
 d.setdefault('samplers',[]).append(dict(magFilter=9729,minFilter=9987,wrapS=10497,wrapT=10497))
 d.setdefault('textures',[]).append(dict(source=len(d['images'])-1,sampler=len(d['samplers'])-1));return len(d['textures'])-1
def material(d,name,source,style,separate,normal,emitter):
 m=copy.deepcopy(source);m['name']='Reflector_Red' if style=='reflector' else 'Rear_Cover_'+name if separate else name
 p=m.setdefault('pbrMetallicRoughness',{});m['emissiveFactor']=[0,0,0]
 if style in ['clear','cover']:p.update(baseColorFactor=[.012,.014,.016,.04 if style=='cover' else .065],metallicFactor=0,roughnessFactor=.025);m.update(alphaMode='BLEND',doubleSided=False)
 elif style in ['red','reflector']:p.update(baseColorFactor=[.28,.0045,.007,1],metallicFactor=0,roughnessFactor=.115 if style=='red' else .19)
 elif style=='bowl' or name=='L_reverse':p.update(baseColorFactor=[.72,.75,.78,1],metallicFactor=1 if style=='bowl' else .45,roughnessFactor=.16 if style=='bowl' else .06)
 if style=='bulb' and name.startswith('L_blink'):p.update(baseColorFactor=[.62,.24,.008,1],metallicFactor=.15,roughnessFactor=.07)
 if style=='red':m['normalTexture']=dict(index=normal,scale=.4);m['emissiveTexture']=dict(index=emitter)
 d['materials'].append(m);return len(d['materials'])-1

def corrected(d,b,van):
 W=worlds(d);nmap=texture(d,b,'rear_lens_n');emap=texture(d,b,'rear_lens_e');changes=[]
 for ni,M in W.items():
  node=d['nodes'][ni]
  if 'mesh' not in node:continue
  mesh=d['meshes'][node['mesh']];parts=[];kept=[];locked=set();original_triangles=0
  for pr in mesh['primitives']:
   name=d['materials'][pr['material']]['name'];t=acc(d,b,pr['indices']).reshape(-1,3);original_triangles+=len(t)
   v0=acc(d,b,pr['attributes']['POSITION']);v=(np.c_[v0,np.ones(len(v0))]@M.T)[:,:3]
   rear=[];rest=[]
   if name in LAMP:
    for island in components(v,t):
     p=part(v,island,name,pr)
     if (p['lo'][2]+p['hi'][2])/2<-.2:parts.append(p);rear.extend(island)
     else:rest.extend(island)
   else:rest=t
   rest=np.array(rest,dtype=np.int64).reshape(-1,3)
   if len(rest):
    p=copy.deepcopy(pr);p['indices']=add(d,b,rest.ravel(),'SCALAR');kept.append(p);locked.update((pr['attributes']['POSITION'],int(i)) for i in rest.ravel())
  if not parts:continue
  missing_reverse=van=='mali' and not any(p['name']=='L_reverse' for p in parts)
  if van=='galebl3h2' and not any(p['name'].startswith('L_blink') for p in parts):
   targets=[]
   for window in parts:
    if window['name']!='L_reverse' or bulb(window):continue
    centre=(window['lo']+window['hi'])/2;size=window['hi']-window['lo'];centre[0]-=np.sign(centre[0])*size[0]*.16;centre[1]=window['lo'][1]+size[1]*.67
    half=np.array([.10,.12,size[2]])*.5
    targets.append(dict(v=window['v'],t=np.empty((0,3),dtype=np.int64),name='L_blink',source=window['source'],lo=centre-half,hi=centre+half))
   parts+=targets
  added=[]
  for cover in parts:
   if cover['name'] not in ['L_reverse','L_blink'] or bulb(cover):continue
   side=np.sign((cover['lo'][0]+cover['hi'][0])/2)
   if any(p['name']==cover['name'] and bulb(p) and np.sign((p['lo'][0]+p['hi'][0])/2)==side for p in parts+added):continue
   centre=(cover['lo']+cover['hi'])/2;size=cover['hi']-cover['lo']
   if van=='galebl3h2' and cover['name']=='L_reverse':centre[0]-=side*size[0]*.115;centre[1]=cover['lo'][1]+size[1]*.23
   radius=min(.02,min(size[:2])*.3);picked=[]
   for p in parts:
    if p['name']!='Lamp_Reflector' or not len(p['t']):continue
    q=p['v'][p['t']].mean(1);mask=((q[:,:2]-centre[:2])**2).sum(1)<radius**2;mask&=abs(q[:,2]-centre[2])<size[2]*.5+.12
    if mask.any():
     # All current source lamp slots share one POSITION/NORMAL array per primitive, not across materials.
     pp=part(p['v'],p['t'][mask],cover['name'],p['source'],bulb=True,source_material=cover['source']['material'])
     picked.append(pp);p['t']=p['t'][~mask]
   if not picked and not len(cover['t']):
    nearest=None;distance=.06**2
    for p in parts:
     if p['name']!='Lamp_Reflector' or not len(p['t']):continue
     q=p['v'][p['t']].mean(1);dist=((q[:,:2]-centre[:2])**2).sum(1);dist[abs(q[:,2]-centre[2])>.2]=np.inf;i=np.argmin(dist)
     if dist[i]<distance:nearest=(p,i);distance=dist[i]
    if nearest:
     p,i=nearest;picked.append(part(p['v'],p['t'][i:i+1],cover['name'],p['source'],bulb=True,source_material=cover['source']['material']));p['t']=np.delete(p['t'],i,axis=0)
   added.extend(picked)
  parts+=added;bottom=min([p['lo'][1] for p in parts if p['name']=='Lamp_Reflector'] or [float('inf')]);groups={};project={}
  for p in parts:
   if not len(p['t']):continue
   n=p['name'];isref=n=='L_brake' and p['hi'][1]<bottom-.08
   style='reflector' if isref else 'cover' if n=='Lamp_Lens' else 'bowl' if n=='Lamp_Reflector' else 'bulb' if bulb(p) else 'clear' if n in ['L_reverse','L_blink'] else 'red'
   side=np.sign((p['hi'][0]+p['lo'][0])/2)
   separate=style=='clear' and any(q['name']==n and bulb(q) and np.sign((q['lo'][0]+q['hi'][0])/2)==side for q in parts)
   # A C# Mesh has unified vertex arrays. glTF primitives have separate accessors: keep them separate here, share material.
   key=(n,style,separate);pa=p['source']['attributes']['POSITION'];attrkey=tuple(sorted(p['source']['attributes'].items()));groupkey=(key,attrkey)
   groups.setdefault(groupkey,[]).append(p)
   if style=='red':project.setdefault(pa,set()).update(int(i) for i in p['t'].ravel() if (pa,int(i)) not in locked)
  material_indices={};report=[]
  for (key,_),ps in groups.items():
   n,style,separate=key;p=ps[0]
   if key not in material_indices:
    source=d['materials'][p.get('source_material',p['source']['material'])]
    material_indices[key]=material(d,n,source,style,separate,nmap,emap)
   pr=copy.deepcopy(p['source']);pr['material']=material_indices[key];t=np.concatenate([p['t'] for p in ps]);pr['indices']=add(d,b,t.ravel(),'SCALAR');kept.append(pr)
   report.append(dict(material=d['materials'][pr['material']]['name'],style=style,triangles=len(t),sides=sorted({int(np.sign(q)) for p in ps for q in p['v'][p['t']].mean(1)[:,0]})))
  # Mirror runtime red lens UVs; update only the rear optical vertices, never another material's locked vertices.
  for pa,ids in project.items():
   relevant=[p for p in kept if p['attributes']['POSITION']==pa]
   p=relevant[0];uv=acc(d,b,p['attributes']['TEXCOORD_0']);pos=acc(d,b,pa);norm=acc(d,b,p['attributes']['NORMAL']);ids=np.array(sorted(ids))
   axis=np.abs(norm[ids,0])>np.abs(norm[ids,2]);uv[ids,0]=np.where(axis,pos[ids,2],pos[ids,0])/.16;uv[ids,1]=pos[ids,1]/.16
   ui=add(d,b,uv,'VEC2')
   for p in relevant:p['attributes']['TEXCOORD_0']=ui;p['attributes'].pop('TANGENT',None)
  mesh['primitives']=kept
  assert sum(d['accessors'][p['indices']]['count']//3 for p in kept)==original_triangles
  changes.append(dict(node=node.get('name'),roles=report))
  if missing_reverse:
   role=distant_reverse(d,b,parts);changes.append(dict(node='rear_reverse_lod2',roles=[role]))
 # Bumper colour and the two 8-triangle inserts are previewed separately for the box body.
 if van=='l4h1':box_bumper(d,b)
 return changes

def distant_reverse(d,b,parts):
 v=[];t=[];sides=[]
 for red in parts:
  if red['name']!='L_brake' or abs((red['lo'][0]+red['hi'][0])/2)<.3:continue
  centre=(red['lo']+red['hi'])/2;centre[1]=red['lo'][1]+(red['hi'][1]-red['lo'][1])*.06;centre[2]=red['lo'][2]-.004
  sides.append(int(np.sign(centre[0])));start=len(v);v.append(centre.tolist())
  for i in range(12):
   a=i*math.pi/6;v.append((centre+np.array([math.cos(a)*.035,math.sin(a)*.018,0])).tolist())
  for i in range(12):t.append([start,start+1+(i+1)%12,start+1+i])
 d['materials'].append(dict(name='L_reverse',pbrMetallicRoughness=dict(baseColorFactor=[.65,.7,.75,1],metallicFactor=.45,roughnessFactor=.12),emissiveFactor=[0,0,0]));mi=len(d['materials'])-1
 pr=dict(attributes=dict(POSITION=add(d,b,v,'VEC3'),NORMAL=add(d,b,np.tile([0,0,-1],(len(v),1)),'VEC3')),indices=add(d,b,np.array(t).ravel(),'SCALAR'),material=mi)
 d['meshes'].append(dict(name='rear_reverse_lod2',primitives=[pr]));d['nodes'].append(dict(name='rear_reverse_lod2',mesh=len(d['meshes'])-1));d['scenes'][d.get('scene',0)]['nodes'].append(len(d['nodes'])-1)
 return dict(material='L_reverse',style='opaque distant discs',triangles=len(t),sides=sorted(sides))

def box_bumper(d,b):
 # Same source frame as the measured box rear, GLB coordinates; only review copy is modified.
 for node in d['nodes']:
  if node.get('name')!='body':continue
  mesh=d['meshes'][node['mesh']];append=[]
  for p in mesh['primitives']:
   if d['materials'][p['material']]['name']!='Body_Paint':continue
   v=acc(d,b,p['attributes']['POSITION']);t=acc(d,b,p['indices']).reshape(-1,3);q=v[t].mean(1);mask=(q[:,1]<.6463)&(q[:,1]>.2675)&(abs(q[:,2]+3.393)<.22)&(q[:,2]<-.2)
   if not mask.any():continue
   pp=copy.deepcopy(p);d['materials'].append(dict(name='Rear_Bumper',pbrMetallicRoughness=dict(baseColorFactor=[.045,.048,.052,1],metallicFactor=0,roughnessFactor=.64)))
   pp['material']=len(d['materials'])-1;pp['indices']=add(d,b,t[mask].ravel(),'SCALAR');p['indices']=add(d,b,t[~mask].ravel(),'SCALAR');append.append(pp)
  mesh['primitives']+=append
 d['materials'].append(dict(name='Reflector_Red',pbrMetallicRoughness=dict(baseColorFactor=[.35,.003,.006,1],metallicFactor=0,roughnessFactor=.22)));mi=len(d['materials'])-1
 v=[];t=[]
 for side in [-1,1]:
  start=len(v);cx=side*2.028*.38;cy=.395;z=-3.37;v.append([cx,cy,z-.003])
  for x,y in [(-.034,-.014),(.034,-.014),(.038,-.010),(.038,.010),(.034,.014),(-.034,.014),(-.038,.010),(-.038,-.010)]:v.append([cx+x,cy+y,z])
  for i in range(8):t.append([start,start+1+(i+1)%8,start+1+i])
 pr=dict(attributes=dict(POSITION=add(d,b,v,'VEC3'),NORMAL=add(d,b,np.tile([0,0,-1],(len(v),1)),'VEC3')),indices=add(d,b,np.array(t).ravel(),'SCALAR'),material=mi)
 d['meshes'].append(dict(name='rear_bumper_reflectors',primitives=[pr]));d['nodes'].append(dict(name='rear_bumper_reflectors',mesh=len(d['meshes'])-1));d['scenes'][d.get('scene',0)]['nodes'].append(len(d['nodes'])-1)

def state(d,b,mode):
 for m in d['materials']:
  n=m['name'];on=mode=='tail_brake';brake=on;rev=mode=='reverse'
  values={'L_tail':np.array([1,.05,.02])*3 if on else [0,0,0], 'L_brake':np.array([1,.03,.02])*(8 if brake else 0), 'L_reverse':[5,5,5] if rev else [0,0,0]}
  values.update({'L_head':[6,5.76,5.28] if on else [0,0,0], 'L_fog':[4,3.68,3] if on else [0,0,0], 'L_marker':[3,1.65,.3] if on else [0,0,0]})
  if n in values:m['emissiveFactor']=list(values[n])
  if n in ['L_blink','L_blink_left','L_blink_right']:
   m['emissiveFactor']=[5,1.6,.025] if mode=='indicator' else [0,0,0]
 # Blender proof shows hazards to make both sides visible; Unity left/right still split by TurnSignals.

def build(path,van,stage,mode='unlit'):
 d,b=read(path)
 if stage=='authored':return d,b,[]
 baseline(d);changes=corrected(d,b,van) if stage=='after' else []
 state(d,b,mode);return d,b,changes
if __name__=='__main__':
 path,van,stage,out=sys.argv[1:5];mode=sys.argv[5] if len(sys.argv)>5 else 'unlit';d,b,_=build(path,van,stage,mode);write(out,d,b)
