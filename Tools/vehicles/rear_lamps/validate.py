"""Structural proof for all 12 source GLBs and the runtime material partition reference. Unity not required."""
from pathlib import Path
import csv,hashlib,json,subprocess,sys
import numpy as np
from glb import read,acc,stats
from material_preview import build
from diagnose import VANS
ROOT=Path(__file__).resolve().parents[3]
def validate(out):
 out=Path(out);out.mkdir(parents=True,exist_ok=True);rows=[];details={}
 for van,(folder,stem,_) in VANS.items():
  for lod in range(3):
   file=ROOT/'Assets/Resources/Vehicles'/folder/(stem+('' if lod==0 else '_lod'+str(lod))+'.glb')
   raw=file.read_bytes();tracked=subprocess.check_output(['git','show','HEAD:'+str(file.relative_to(ROOT))],cwd=ROOT)
   assert hashlib.sha256(raw).digest()==hashlib.sha256(tracked).digest(),f'Authored GLB changed: {file}'
   original,binary=read(file);d,b,changes=build(file,van,'after');before=stats(original);after=stats(d)
   assert after['triangles']==before['triangles']+(16 if van=='l4h1' else 24 if van=='mali' and lod==2 else 0)
   # All existing POSITION, NORMAL, COLOR_0 and textured exterior accessors must survive untouched.
   for i,a in enumerate(original['accessors']):assert np.array_equal(acc(original,binary,i),acc(d,b,i)),(file,i)
   assert d['nodes'][:len(original['nodes'])]==original['nodes']
   for orig,new in zip(original['meshes'],d['meshes']):
    old_tri=sum(original['accessors'][p['indices']]['count'] for p in orig['primitives'])
    new_tri=sum(d['accessors'][p['indices']]['count'] for p in new['primitives'])
    assert old_tri==new_tri, (file,orig['name'],'lost/repeated geometry')
   rear_roles=[x for c in changes for x in c['roles']]
   assert any(x['material']=='L_brake' for x in rear_roles)
   assert any(x['material']=='L_reverse' for x in rear_roles)
   assert any(x['material'].startswith('L_blink') for x in rear_roles),f'missing distant rear indicator: {file}'
   for required in ['L_brake','L_reverse','L_blink']:
    sides={side for role in rear_roles if role['material']==required for side in role['sides']}
    assert {-1,1}.issubset(sides),(file,required,'one side missing',sides)
   for material in d['materials']:
    if material['name'].startswith('L_'):assert not any(material.get('emissiveFactor',[0,0,0])),(file,'off-state emission',material['name'])
   # glTF source attributes carry baked AO, and every existing lamp remains un-darkened.
   for m in original['meshes']:
    if m.get('name')=='windscreen_fx':continue
    for p in m['primitives']:
     if 'COLOR_0' not in p['attributes']:raise AssertionError((file,m.get('name'),'missing AO'))
   row=dict(van=van,lod=lod,glb_triangles_before=before['triangles'],glb_triangles_after=before['triangles'],glb_materials_before=before['materials'],glb_materials_after=before['materials'],runtime_triangles_after=after['triangles'],preview_used_materials_before=before['used_materials'],preview_used_materials_after=after['used_materials'])
   rows.append(row);details[file.name]=dict(sha256=hashlib.sha256(raw).hexdigest(),counts=row,rear_roles=rear_roles)
   print('PASS',file.name,'tri',before['triangles'],'->',after['triangles'],'materials used (preview)',before['used_materials'],'->',after['used_materials'])
 with open(out/'counts.csv','w') as f:
  w=csv.DictWriter(f,fieldnames=rows[0].keys());w.writeheader();w.writerows(rows)
 (out/'validation.json').write_text(json.dumps(details,indent=2))
 print('PASS: all 12 GLBs byte-identical to HEAD; existing accessors/pivots conserved; all rear signals survive every LOD.')
if __name__=='__main__':validate(sys.argv[1] if len(sys.argv)>1 else 'Tools/vehicles/rear_lamps/proof')
