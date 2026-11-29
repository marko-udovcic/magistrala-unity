import bpy, sys, numpy as np, bmesh
f,out=sys.argv[sys.argv.index('--')+1:][:2]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=f)
arm=[o for o in bpy.data.objects if o.type=='ARMATURE'][0]
ob=[o for o in bpy.data.objects if o.type=='MESH'][0]
dg=bpy.context.evaluated_depsgraph_get()
me=ob.data
M=ob.matrix_world
P=np.array([tuple(M@v.co) for v in me.vertices],dtype=np.float32)
gn=[g.name for g in ob.vertex_groups]
bones=[b.name for b in arm.data.bones]
dom=np.zeros(len(me.vertices),dtype=np.int16)
for v in me.vertices:
    if v.groups:
        g=max(v.groups,key=lambda g:g.weight); dom[v.index]=bones.index(gn[g.group]) if gn[g.group] in bones else -1
    else: dom[v.index]=-1
me.calc_loop_triangles()
uvl=me.uv_layers.active.data
T=np.array([[lt.vertices[i] for i in range(3)] for lt in me.loop_triangles],dtype=np.int32)
UV=np.array([[tuple(uvl[lt.loops[i]].uv) for i in range(3)] for lt in me.loop_triangles],dtype=np.float32)
BH={b.name:tuple(arm.matrix_world@b.head_local) for b in arm.data.bones}
BT={b.name:tuple(arm.matrix_world@b.tail_local) for b in arm.data.bones}
np.savez(out,P=P,dom=dom,T=T,UV=UV,bones=np.array(bones),bh=np.array([BH[b] for b in bones]),bt=np.array([BT[b] for b in bones]))
print('OK',P.min(0),P.max(0),len(T))
