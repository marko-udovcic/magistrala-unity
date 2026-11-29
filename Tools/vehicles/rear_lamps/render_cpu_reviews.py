"""Generate clearly labelled geometry-only fallback reviews when Blender cannot initialize.
Transparent covers are OMITTED, shading is flat, and no normal/colour textures are sampled. NOT visual acceptance proof.
"""
from pathlib import Path
import os,sys,tempfile,json
from diagnose import VANS
from material_preview import build
from glb import write
from preview_cpu import render
root=Path(__file__).resolve().parents[3];os.chdir(root)
out=Path(sys.argv[1] if len(sys.argv)>1 else 'Tools/vehicles/rear_lamps/proof/cpu_geometry_only');out.mkdir(parents=True,exist_ok=True)
manifest=[]
with tempfile.TemporaryDirectory(prefix='rear-lamp-review-') as tmp:
 for van,(folder,stem,rear) in VANS.items():
  src=root/'Assets/Resources/Vehicles'/folder/(stem+'.glb')
  for stage in ['authored','before','after']:
   for mode in (['default'] if stage=='authored' else ['unlit','tail_brake','reverse','indicator']):
    d,b,_=build(src,van,stage,mode);path=Path(tmp)/'review.glb';write(path,d,b)
    file=out/(van+'_'+stage+'_'+mode+'.png');render(path,file)
    manifest.append(dict(file=file.name,stage=stage,state=mode,renderer='CPU geometry-only; no transparent covers, textures, normal maps or URP'))
    print(file,flush=True)
 for van,mode in [('galebl3h2','indicator'),('mali','reverse')]:
  folder,stem,_=VANS[van];src=root/'Assets/Resources/Vehicles'/folder/(stem+'_lod2.glb')
  for state in ['unlit',mode]:
   d,b,_=build(src,van,'after',state);path=Path(tmp)/'review.glb';write(path,d,b)
   file=out/(van+'_lod2_after_'+state+'.png');render(path,file)
   manifest.append(dict(file=file.name,stage='after',state=state,lod=2,renderer='CPU geometry-only; no transparent covers, textures, normal maps or URP'))
   print(file,flush=True)
(out/'manifest.json').write_text(json.dumps(manifest,indent=2))
