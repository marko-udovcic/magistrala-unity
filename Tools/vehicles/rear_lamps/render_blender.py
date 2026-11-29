"""Matched rear-camera Eevee proof: authored GLB, old runtime approximation, corrected runtime approximation.

Blender -b --factory-startup -P Tools/vehicles/rear_lamps/render_blender.py -- --out ~/Desktop/Magistrala-slike/2911-svjetla
36 PNGs: authored default plus old/new unlit, tail+brake, reverse, indicators for each van.
Blender is NOT URP: blend ordering / SSAO / environment reflections still require Unity verification.
No source assets, scenes or ProjectSettings are written. Review GLBs live only in a temporary directory.
"""
import argparse,os,sys,tempfile,json
from pathlib import Path
import bpy
from mathutils import Vector
sys.path.insert(0,str(Path(__file__).resolve().parent))
from glb import write
from diagnose import VANS
from material_preview import build

def camera_and_studio(van,rear):
 scene=bpy.context.scene
 corners=[o.matrix_world@Vector(c) for o in scene.objects if o.type=='MESH' and o.name!='windscreen_fx' for c in o.bound_box]
 low=Vector((min(p.x for p in corners),min(p.y for p in corners),min(p.z for p in corners)))
 high=Vector((max(p.x for p in corners),max(p.y for p in corners),max(p.z for p in corners)))
 # glTF +Y up / +Z forward -> Blender +Z up / -Y forward.
 target=Vector((0,-rear-.32,(low.z+high.z)/2));height=high.z-low.z
 cam_data=bpy.data.cameras.new('matched_rear_camera');cam=bpy.data.objects.new('matched_rear_camera',cam_data);scene.collection.objects.link(cam)
 cam.location=target+Vector((3,12,1.6));cam.rotation_euler=(target-cam.location).to_track_quat('-Z','Y').to_euler()
 cam_data.type='ORTHO';cam_data.ortho_scale=height+.55;cam_data.lens=55;scene.camera=cam
 scene.world=bpy.data.worlds.new('review_world');scene.world.use_nodes=True
 scene.world.node_tree.nodes.get('Background').inputs['Color'].default_value=(.22,.22,.22,1)
 scene.world.node_tree.nodes.get('Background').inputs['Strength'].default_value=.55
 def area(name,position,power,size):
  light=bpy.data.lights.new(name,'AREA');light.energy=power;light.shape='DISK';light.size=size
  obj=bpy.data.objects.new(name,light);scene.collection.objects.link(obj);obj.location=target+Vector(position);obj.rotation_euler=(target-obj.location).to_track_quat('-Z','Y').to_euler()
 area('large_left_softbox',(-4,5,5),1700,5);area('narrow_right_strip',(4,2,3),1100,2.5);area('roof_fill',(0,-3,6),1300,5)
 bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,low.z-.015));floor=bpy.context.object;floor.name='review_floor'
 mat=bpy.data.materials.new('review_floor');mat.diffuse_color=(.11,.12,.135,1);mat.use_nodes=True;mat.node_tree.nodes.get('Principled BSDF').inputs['Roughness'].default_value=.55;mat.node_tree.nodes.get('Principled BSDF').inputs['Base Color'].default_value=(.11,.12,.135,1);floor.data.materials.append(mat)
 if ENGINE=='cycles':scene.render.engine='CYCLES'
 else:
  try:scene.render.engine='BLENDER_EEVEE_NEXT'
  except TypeError:scene.render.engine='BLENDER_EEVEE'
 if scene.render.engine=='CYCLES':scene.cycles.device='CPU';scene.cycles.samples=32
 scene.render.resolution_x=1100;scene.render.resolution_y=1100;scene.render.resolution_percentage=100
 scene.render.image_settings.file_format='PNG';scene.render.film_transparent=False
 scene.view_settings.view_transform='AgX';scene.view_settings.exposure=0
 return dict(camera=list(cam.location),target=list(target),ortho_scale=cam_data.ortho_scale,engine=scene.render.engine)

def main():
 parser=argparse.ArgumentParser();parser.add_argument('--out',default=os.path.expanduser('~/Desktop/Magistrala-slike/2911-svjetla'));parser.add_argument('--van',choices=list(VANS));parser.add_argument('--engine',default='eevee',choices=['eevee','cycles']);parser.add_argument('--quick',action='store_true')
 args=parser.parse_args(sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []);global ENGINE;ENGINE=args.engine
 root=Path(__file__).resolve().parents[3];os.chdir(root);out=Path(args.out).expanduser();out.mkdir(parents=True,exist_ok=True);manifest=[]
 with tempfile.TemporaryDirectory(prefix='rear-lamp-blender-') as tmp:
  for van,(folder,stem,rear) in VANS.items():
   if args.van and args.van!=van:continue
   src=root/'Assets/Resources/Vehicles'/folder/(stem+'.glb')
   for stage in ['authored','before','after']:
    for mode in (['default'] if stage=='authored' else ['unlit'] if args.quick else ['unlit','tail_brake','reverse','indicator']):
     bpy.ops.wm.read_factory_settings(use_empty=True)
     if stage=='authored':glb=src
     else:
      d,b,_=build(src,van,stage,mode);glb=Path(tmp)/(van+'.glb');write(glb,d,b)
     bpy.ops.import_scene.gltf(filepath=str(glb))
     framing=camera_and_studio(van,rear);bpy.context.scene.render.filepath=str(out/(van+'_'+stage+'_'+mode+'.png'));bpy.ops.render.render(write_still=True)
     manifest.append(dict(van=van,stage=stage,state=mode,**framing))
 (out/'blender_manifest.json').write_text(json.dumps(manifest,indent=2))
 print('PROOF COMPLETE:',out)
if __name__=='__main__':main()
