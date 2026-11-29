# Blender (headless): za jedan RP lik napravi dodatke (naočale, kapa, šešir, zimska kapa) prilagođene glavi,
# izvezi ih u FBX (koordinate mirovanja lika), i renderaj sve varijante tog lika (Eevee, neutralno svjetlo).
# Blender -b --disable-autoexec --python blender_dodaci_render.py -- <lik> <fbx> <out_dir>
import bpy, sys, json, os, math, bmesh
from mathutils import Vector
args=sys.argv[sys.argv.index('--')+1:]
lik,fbx,outdir=args[:3]
T=os.path.dirname(os.path.abspath(__file__))
G=os.path.expanduser('~/Documents/BalkanDriver/assets-src/renderpeople-free/game2k')
V=[v for v in json.load(open(os.path.join(T,'varijante.json')))['varijante'] if v['lik']==lik]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=fbx)
arm=[o for o in bpy.data.objects if o.type=='ARMATURE'][0]
ob=[o for o in bpy.data.objects if o.type=='MESH'][0]
# ukloni animaciju -> poza mirovanja
if arm.animation_data: arm.animation_data.action=None
for pb in arm.pose.bones: pb.location=(0,0,0); pb.rotation_quaternion=(1,0,0,0); pb.rotation_euler=(0,0,0); pb.scale=(1,1,1)
B={b.name:arm.matrix_world@b.head_local for b in arm.data.bones}
eye=(B['eye_l']+B['eye_r'])/2; ez=eye.z
hb=set(n for n in B if n.startswith(('head','jaw','eye','mouth')))
gi={g.index:g.name for g in ob.vertex_groups}
M=ob.matrix_world; pts=[]
for v in ob.data.vertices:
    if v.groups:
        g=max(v.groups,key=lambda g:g.weight)
        if gi[g.group] in hb:
            p=M@v.co
            if p.z>ez-0.01: pts.append(p)
xs=[p.x for p in pts]; ys=[p.y for p in pts]; zs=[p.z for p in pts]
cx=(min(xs)+max(xs))/2; cy=(min(ys)+max(ys))/2; w=max(xs)-min(xs); dd=max(ys)-min(ys); zt=max(zs)
front=min(ys)
info=dict(lik=lik,eye=list(eye),head=list(B['head']),cx=cx,cy=cy,w=w,d=dd,zt=zt,front=front)
print('HEAD',info)
def mat(name,col,rough=0.6,metal=0.0,alpha=1.0):
    m=bpy.data.materials.get(name)
    if m: return m
    m=bpy.data.materials.new(name); m.use_nodes=True
    bs=m.node_tree.nodes['Principled BSDF']; bs.inputs['Base Color'].default_value=(*col,1); bs.inputs['Roughness'].default_value=rough
    bs.inputs['Metallic'].default_value=metal; return m
def srgb(h): 
    c=[int(h[i:i+2],16)/255 for i in (1,3,5)]; return tuple(x/12.92 if x<=0.04045 else ((x+0.055)/1.055)**2.4 for x in c)
def half_ellipsoid(name,c,r,zcut=0.0,seg=32,ring=16):
    bm=bmesh.new(); bmesh.ops.create_uvsphere(bm,u_segments=seg,v_segments=ring,radius=1.0)
    for v in list(bm.verts):
        if v.co.z< zcut-1e-4: bm.verts.remove(v)
    for v in bm.verts: v.co=Vector((c[0]+v.co.x*r[0],c[1]+v.co.y*r[1],c[2]+v.co.z*r[2]))
    me=bpy.data.meshes.new(name); bm.to_mesh(me); o=bpy.data.objects.new(name,me); bpy.context.scene.collection.objects.link(o); return o
def join(objs,name):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active=objs[0]; bpy.ops.object.join(); objs[0].name=name; objs[0].data.name=name
    bpy.ops.object.shade_smooth(); return objs[0]
def prim(kind,**kw):
    getattr(bpy.ops.mesh,'primitive_'+kind+'_add')(**kw); return bpy.context.active_object
acc={}
# --- kapa (šilterica)
cz=ez+0.012; rx=w/2+0.012; ry=dd/2+0.012; rz=zt-cz+0.022
cr=half_ellipsoid('kapa_k',(cx,cy,cz),(rx,ry,rz)); cr.data.materials.append(mat('kapa_tkanina',srgb('#2f4a6e'),0.8))
br=prim('cylinder',vertices=32,radius=1,depth=0.006); br.scale=(0.085,0.075,1); br.location=(cx,front-0.035,cz+0.005); br.rotation_euler=(math.radians(-8),0,0)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); br.data.materials.append(mat('kapa_tkanina',(0,0,0)))
acc['kapa']=join([cr,br],'kapa')
# --- šešir (slamnati)
z0=ez+0.035; R=max(rx,ry)+0.006
cr=prim('cylinder',vertices=40,radius=1,depth=1); cr.scale=(rx+0.006,ry+0.006,0.11); cr.location=(cx,cy,z0+0.055)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); cr.data.materials.append(mat('slama',srgb('#d6bf86'),0.85))
bd=prim('cylinder',vertices=40,radius=1,depth=1); bd.scale=(rx+0.008,ry+0.008,0.025); bd.location=(cx,cy,z0+0.014)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); bd.data.materials.append(mat('vrpca',srgb('#3a2c22'),0.7))
bm=bmesh.new(); bmesh.ops.create_circle(bm,cap_ends=False,segments=48,radius=1)
inner=[v.co.copy() for v in bm.verts]; bm.free()
me=bpy.data.meshes.new('obod'); verts=[]; faces=[]
n=48
for i in range(n):
    a=2*math.pi*i/n; verts.append((cx+math.cos(a)*(rx+0.006),cy+math.sin(a)*(ry+0.006),z0)); 
for i in range(n):
    a=2*math.pi*i/n; verts.append((cx+math.cos(a)*(R+0.07),cy+math.sin(a)*(R+0.07),z0-0.012))
for i in range(n): faces.append((i,(i+1)%n,n+(i+1)%n,n+i))
me.from_pydata(verts,[],faces); ob2=bpy.data.objects.new('obod',me); bpy.context.scene.collection.objects.link(ob2)
bpy.context.view_layer.objects.active=ob2; ob2.select_set(True); m2=ob2.modifiers.new('s','SOLIDIFY'); m2.thickness=0.004
bpy.ops.object.modifier_apply(modifier='s'); ob2.data.materials.append(mat('slama',(0,0,0)))
acc['sesir']=join([cr,bd,ob2],'sesir')
# --- zimska kapa
kz=ez+0.02; kb=half_ellipsoid('kz',(cx,cy+0.004,kz),(rx+0.004,ry+0.004,zt-kz+0.045)); kb.data.materials.append(mat('pletivo',srgb('#7a2430'),0.95))
cu=prim('torus',major_radius=1,minor_radius=0.07,major_segments=40,minor_segments=8); cu.scale=(rx+0.004,ry+0.004,rx+0.004); cu.location=(cx,cy+0.004,kz+0.012)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); cu.data.materials.append(mat('pletivo',(0,0,0)))
acc['kapa_zimska']=join([kb,cu],'kapa_zimska')
# --- sunčane naočale
parts=[]
ly=front+0.012 if False else min(ys)  # lice sprijeda
ly=eye.y-0.028
for s in (-1,1):
    l=prim('cylinder',vertices=24,radius=1,depth=0.003); l.scale=(0.027,0.019,1); l.rotation_euler=(math.radians(90),0,0); l.location=(eye.x+s*0.032,ly,ez-0.003)
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); l.data.materials.append(mat('staklo_tamno',(0.01,0.012,0.015),0.05,0.3)); parts.append(l)
    t=prim('cube',size=1); t.scale=(0.003,0.10,0.004); t.location=(eye.x+s*min(w/2,0.074),ly+0.05,ez+0.004)
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); t.data.materials.append(mat('okvir',(0.02,0.02,0.02),0.4)); parts.append(t)
    f=prim('cube',size=1); f.scale=(abs(eye.x+s*min(w/2,0.074)-(eye.x+s*0.058))+0.003,0.004,0.004); f.location=((eye.x+s*0.058+eye.x+s*min(w/2,0.074))/2,ly,ez+0.004)
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); f.data.materials.append(mat('okvir',(0,0,0))); parts.append(f)
br=prim('cube',size=1); br.scale=(0.014,0.003,0.004); br.location=(eye.x,ly,ez+0.006)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True); br.data.materials.append(mat('okvir',(0,0,0))); parts.append(br)
acc['naocale']=join(parts,'naocale')
# izvoz dodataka
os.makedirs(outdir,exist_ok=True)
bpy.ops.object.select_all(action='DESELECT')
for o in acc.values(): o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(G,f'{lik}_dodaci.fbx'),use_selection=True,apply_unit_scale=True,bake_space_transform=False,object_types={'MESH'})
json.dump(info,open(os.path.join(G,f'{lik}_glava.json'),'w'),indent=1)
# --- render
sc=bpy.context.scene
for e in ('BLENDER_EEVEE_NEXT','BLENDER_EEVEE'):
    try: sc.render.engine=e; break
    except Exception: pass
sc.render.resolution_x=360; sc.render.resolution_y=720; sc.render.film_transparent=False
sc.view_settings.view_transform='Standard'
wd=bpy.data.worlds.new('w'); sc.world=wd; wd.use_nodes=True; wd.node_tree.nodes['Background'].inputs[0].default_value=(0.6,0.62,0.65,1); wd.node_tree.nodes['Background'].inputs[1].default_value=0.9
sun=bpy.data.objects.new('sun',bpy.data.lights.new('sun','SUN')); sun.data.energy=2.6; sun.rotation_euler=(math.radians(50),0,math.radians(-30)); sc.collection.objects.link(sun)
cam=bpy.data.objects.new('cam',bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera=cam
cam.data.lens=85
m=bpy.data.materials.new('koza'); m.use_nodes=True; nt=m.node_tree; bs=nt.nodes['Principled BSDF']
ti=nt.nodes.new('ShaderNodeTexImage'); nt.links.new(ti.outputs[0],bs.inputs['Base Color'])
tn=nt.nodes.new('ShaderNodeTexImage'); nm=nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(tn.outputs[0],nm.inputs['Color']); nt.links.new(nm.outputs[0],bs.inputs['Normal'])
tn.image=bpy.data.images.load(os.path.join(G,f'{lik}_norm_2k.png')); tn.image.colorspace_settings.name='Non-Color'
bs.inputs['Roughness'].default_value=0.62
ob.data.materials.clear(); ob.data.materials.append(m)
H=1.8
for v in V:
    ti.image=bpy.data.images.load(os.path.join(G,f"{v['id']}_dif_2k.jpg"))
    for k,o in acc.items(): o.hide_render = k not in v['dodaci']
    for vi,(ang,name) in enumerate(((0,'a'),(35,'b'))):
        a=math.radians(ang); d=5.2
        cam.location=(math.sin(a)*d,-math.cos(a)*d,0.95); cam.rotation_euler=(math.radians(90),0,a)
        sc.render.filepath=os.path.join(outdir,f"{v['id']}_{name}.png"); bpy.ops.render.render(write_still=True)
    # krupni plan glave
    cam.location=(eye.x+math.sin(math.radians(25))*1.1,eye.y-math.cos(math.radians(25))*1.1,ez-0.02); cam.rotation_euler=(math.radians(90),0,math.radians(25))
    sc.render.resolution_y=360; sc.render.filepath=os.path.join(outdir,f"{v['id']}_c.png"); bpy.ops.render.render(write_still=True); sc.render.resolution_y=720
    print('RENDER',v['id'])
