"""Run with Blender --background --python ... -- --name Cameron|Narg --work DIR.

Fits estimated Tripo landmarks to exact canonical rest joints, then solves
bone heat on an anatomical proxy without changing the final skeleton. Raw/base inputs stay read-only.
The companion GLB graft preserves the original skeleton/animation bytes.
"""
import argparse
import json
import os
import sys
import time
import bpy
import numpy as np
from mathutils import Vector

ROOT = r'D:\FalloutRemakeAssets\Characters'
PROFILES = {
    'Cameron': dict(shoulder=(.140, -.002, .765), elbow=(.235, .000, .635), wrist=(.298, .015, .548), palm=(.310, .020, .514), tip=(.317, .025, .480), hip=(.073, .000, .505), knee=(.085, -.005, .278), ankle=(.093, -.022, .065), chin=.800, skull=.949, hair=.977),
    'Narg': dict(shoulder=(.157, -.002, .754), elbow=(.272, .000, .634), wrist=(.340, .018, .527), palm=(.354, .022, .493), tip=(.363, .025, .456), hip=(.083, .000, .504), knee=(.100, -.003, .277), ankle=(.116, -.020, .062), chin=.797, skull=.922, hair=.980),
}

def coords(obj):
    a=np.empty(len(obj.data.vertices)*3,dtype=np.float64)
    obj.data.vertices.foreach_get('co',a)
    m=np.array(obj.matrix_world)
    return a.reshape(-1,3)@m[:3,:3].T+m[:3,3]


def fit_landmarks(points, profile, arm):
    src=[]; dst=[]; labels=[]
    def add(label,a,b): src.append(a); dst.append(b); labels.append(label)
    def joint(n): return np.array(arm.matrix_world@arm.data.bones[n].head_local)
    for side,sgn in [('R',1),('L',-1)]:
        for label,bone in [('shoulder','Arm_UpperArm'),('elbow','Arm_ForeArm1'),('wrist','Arm_Hand'),('palm','Arm_Finger31'),('tip','Arm_Finger33'),('hip','Leg_Thigh'),('knee','Leg_Calf'),('ankle','Leg_Foot')]:
            p=np.array(profile[label]); p[0]*=sgn
            add(label+side,p,joint(bone+'.'+side))
        # Sole/toe and heel constrain pitch, splay, and ground contact.
        x=profile['ankle'][0]
        add('toe'+side,(sgn*(x+.008),.084,.012),(sgn*14.5,8.5,.7))
        add('heel'+side,(sgn*x,-.072,.018),(sgn*12.1,-11.0,1.0))
        # Keep facial breadth independent of the narrower canonical shoulder cage.
        hw=.050 if profile is PROFILES['Cameron'] else .054
        add('temple'+side,(sgn*hw,0,profile['chin']+.080),(sgn*hw*135,-.9,124.5))
        add('jaw'+side,(sgn*.043,.015,profile['chin']+.015),(sgn*5.8,1.8,115.8))
        add('skullback'+side,(sgn*.040,-.045,profile['chin']+.090),(sgn*5.5,-6.8,125.7))
    for label,z,b in [('pelvis',profile['hip'][2],'Pelvis'),('waist',.541,'Spine1'),('abdomen',.610,'Spine2'),('chest',.686,'Chest'),('neck',profile['chin']-.018,'Neck'),('head',profile['chin']+.050,'Head')]:
        add(label,(0,0,z),joint(b))
    add('crown',(0,0,profile['skull']),(0,-.8,132.2))
    add('hairtop',(0,0,profile['hair']),(0,-.8,132.2+(profile['hair']-profile['skull'])*135))
    add('chin',(0,.048,profile['chin']),(0,6.4,113.0))
    add('nose',(0,.086,profile['chin']+.070),(0,8.8,123.3))
    add('back_head',(0,-.064,profile['chin']+.075),(0,-7.5,124.0))
    # 3D biharmonic interpolation (phi(r)=r) plus affine polynomial.
    s=np.asarray(src); d=np.asarray(dst); delta=d-s*135
    distances=np.linalg.norm(s[:,None,:]-s[None,:,:],axis=2)
    poly=np.column_stack((np.ones(len(s)),s))
    mat=np.block([[distances,poly],[poly.T,np.zeros((4,4))]])
    coeff=np.linalg.solve(mat,np.vstack((delta,np.zeros((4,3)))))
    result=np.empty_like(points)
    for start in range(0,len(points),4000):
        p=points[start:start+4000]
        phi=np.linalg.norm(p[:,None,:]-s[None,:,:],axis=2)
        result[start:start+len(p)]=p*135+np.column_stack((phi,np.ones(len(p)),p))@coeff
    residual=np.max(np.linalg.norm(s*135+np.column_stack((distances,poly))@coeff-d,axis=1))
    return result,dict(source=dict(zip(labels,s.tolist())),target=dict(zip(labels,d.tolist())),max_control_residual=float(residual))


def automatic_skin(raw,arm,smooth_iterations=0):
    """Bone heat uses real anatomical segment lengths on a disposable proxy.

    Imported FO4 bone tails are tiny orientation markers. Moving them on the
    final rig would alter bind axes. Only this unanimated solver proxy is edited.
    Groups are then attached by original bone NAME to the untouched canonical rig.
    """
    import re
    proxy=arm.copy(); proxy.data=arm.data.copy(); proxy.animation_data_clear()
    bpy.context.scene.collection.objects.link(proxy); proxy.name='HeatProxy'
    bpy.ops.object.select_all(action='DESELECT'); proxy.select_set(True); bpy.context.view_layer.objects.active=proxy
    bpy.ops.object.mode_set(mode='EDIT'); bones=proxy.data.edit_bones
    for b in bones: b.use_deform=False
    chains=[['Pelvis','Spine1','Spine2','Chest','Neck','Head']]
    for side in ['L','R']:
        chains.extend([[x+'.'+side for x in ['Arm_UpperArm','Arm_ForeArm1','Arm_Hand','Arm_Finger31']], [x+'.'+side for x in ['Leg_Thigh','Leg_Calf','Leg_Foot','Leg_Toe1']]])
    for chain in chains:
        for a,b in zip(chain,chain[1:]): bones[a].tail=bones[b].head; bones[a].use_deform=True
    for b in bones:
        match=re.match(r'Arm_Finger([1-5])([1-3])\.([LR])$',b.name)
        if match:
            finger,index,side=match.groups(); index=int(index); b.use_deform=True
            if index<3: b.tail=bones[f'Arm_Finger{finger}{index+1}.{side}'].head
            else: b.tail=b.head+(b.head-b.parent.head)*.65
        elif b.name=='Head': b.tail=b.head+Vector((0,0,12)); b.use_deform=True
        elif b.name.startswith('Leg_Toe1'):
            b.tail=b.head+(b.head-b.parent.head)*.35; b.use_deform=True
    deform_count=sum(b.use_deform for b in bones)
    bpy.ops.object.mode_set(mode='OBJECT'); raw.parent=None; raw.vertex_groups.clear()
    for mod in list(raw.modifiers):
        if mod.type=='ARMATURE': raw.modifiers.remove(mod)
    bpy.ops.object.select_all(action='DESELECT'); raw.select_set(True); proxy.select_set(True); bpy.context.view_layer.objects.active=proxy
    bpy.ops.object.parent_set(type='ARMATURE_AUTO')
    unweighted=sum(sum(g.weight for g in v.groups)<1e-8 for v in raw.data.vertices)
    if unweighted: raise RuntimeError(f'Bone heat failed: {unweighted} unweighted vertices; no output accepted')
    bpy.context.view_layer.objects.active=raw
    bpy.ops.object.vertex_group_limit_total(limit=4); bpy.ops.object.vertex_group_normalize_all(lock_active=False)
    if smooth_iterations:
        names=[g.name for g in raw.vertex_groups]; field=np.zeros((len(raw.data.vertices),len(names)))
        for v in raw.data.vertices:
            for g in v.groups: field[v.index,g.group]=g.weight
        positions=coords(raw)
        edges=np.empty(len(raw.data.edges)*2,dtype=np.int32); raw.data.edges.foreach_get('vertices',edges); edges=edges.reshape(-1,2)
        a=np.r_[edges[:,0],edges[:,1]]; b=np.r_[edges[:,1],edges[:,0]]
        ew=1/np.maximum(np.linalg.norm(positions[a]-positions[b],axis=1),.1); denom=np.bincount(a,weights=ew,minlength=len(field))
        for iteration in range(smooth_iterations):
            accum=np.zeros_like(field); np.add.at(accum,a,field[b]*ew[:,None]); field=.6*field+.4*accum/np.maximum(denom[:,None],1e-12)
        raw.vertex_groups.clear()
        for group in names: raw.vertex_groups.new(name=group)
        for vertex,row in enumerate(field):
            indices=np.argsort(row)[-4:]; total=row[indices].sum(); assert total>0
            for j in indices:
                if row[j]>0: raw.vertex_groups[j].add([vertex],float(row[j]/total),'REPLACE')
    for mod in raw.modifiers:
        if mod.type=='ARMATURE': mod.object=arm
    raw.parent=arm; raw.matrix_parent_inverse=arm.matrix_world.inverted(); bpy.data.objects.remove(proxy,do_unlink=True)
    sums=[sum(g.weight for g in v.groups) for v in raw.data.vertices]
    assert min(sums)>.99999 and max(sums)<1.00001
    return dict(method='ARMATURE_AUTO_anatomical_proxy',proxy_deform_bones=deform_count,unweighted_final=0,max_influences=max(len(v.groups) for v in raw.data.vertices),topology_smoothing_iterations=smooth_iterations,min_weight_sum=min(sums),max_weight_sum=max(sums))


def render(obj, arm, work, name):
    scene=bpy.context.scene; scene.render.engine='BLENDER_WORKBENCH'; scene.display.shading.light='STUDIO'; scene.display.shading.color_type='TEXTURE'; scene.display.shading.show_cavity=True
    scene.world=bpy.data.worlds.new('RigReview'); scene.world.color=(.10,.10,.10)
    scene.render.resolution_x=800; scene.render.resolution_y=1000; scene.render.resolution_percentage=100
    data=bpy.data.cameras.new('Review'); camera=bpy.data.objects.new('Review',data); scene.collection.objects.link(camera); scene.camera=camera; data.type='ORTHO'; data.ortho_scale=155
    target=Vector((0,0,69)); camera.location=target+Vector((0,350,0)); camera.rotation_euler=(target-camera.location).to_track_quat('-Z','Y').to_euler()
    arm.data.pose_position='REST'; scene.render.filepath=os.path.join(work,name+'_rest.png'); bpy.ops.render.render(write_still=True)
    arm.data.pose_position='POSE'
    for clip in ['Attack_Unarmed_1','Attack_Spear_1']:
        action=bpy.data.actions.get(clip)
        if not action: continue
        arm.animation_data.action=action
        if action.slots: arm.animation_data.action_slot=action.slots[0]
        for track in arm.animation_data.nla_tracks: track.mute=True
        scene.frame_set(round(sum(action.frame_range)/2)); bpy.context.view_layer.update()
        scene.render.filepath=os.path.join(work,name+'_'+clip+'.png'); bpy.ops.render.render(write_still=True)
    arm.data.pose_position='REST'

def main():
    ap=argparse.ArgumentParser(); ap.add_argument('--name',choices=PROFILES,required=True); ap.add_argument('--work',required=True); ap.add_argument('--faces',type=int,default=50000)
    args=ap.parse_args(sys.argv[sys.argv.index('--')+1:]); os.makedirs(args.work,exist_ok=True); name=args.name; profile=PROFILES[name]; t=time.time()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=os.path.join(ROOT,'BaseHumanMale','BaseHumanMale.glb'))
    arm=bpy.data.objects['HumanArmature']; arm.data.pose_position='REST'
    if arm.animation_data:
        arm.animation_data.action=None
        for track in arm.animation_data.nla_tracks: track.mute=True
    bpy.context.view_layer.update()
    before=set(bpy.context.scene.objects); bpy.ops.import_scene.gltf(filepath=os.path.join(ROOT,name,name.lower()+'_raw.glb'))
    raw=next(o for o in bpy.context.scene.objects if o not in before and o.type=='MESH'); raw.name=name+'_Mesh'
    bpy.ops.object.select_all(action='DESELECT'); raw.select_set(True); bpy.context.view_layer.objects.active=raw
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
    initial=dict(vertices=len(raw.data.vertices),faces=len(raw.data.polygons))
    # UV loops/materials survive collapse; weld glTF seam duplicates before decimation.
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.mesh.remove_doubles(threshold=.000001); bpy.ops.object.mode_set(mode='OBJECT')
    mod=raw.modifiers.new('GameBudget','DECIMATE'); mod.ratio=min(1,args.faces/len(raw.data.polygons)); mod.use_collapse_triangulate=True
    bpy.ops.object.modifier_apply(modifier=mod.name)
    source=coords(raw); source[:,:2]*=-1 # raw front -Y -> canonical front +Y, proper 180° rotation.
    fitted,landmarks=fit_landmarks(source,profile,arm)
    raw.data.vertices.foreach_set('co',fitted.astype(np.float32).reshape(-1)); raw.data.update()
    if raw.data.has_custom_normals:
        raw.data.normals_split_custom_set(np.zeros((len(raw.data.loops),3),dtype=np.float32))
    stats=automatic_skin(raw,arm,smooth_iterations=6 if name=='Narg' else 0)
    for o in list(bpy.context.scene.objects):
        if o.type=='MESH' and o!=raw: bpy.data.objects.remove(o,do_unlink=True)
    bpy.context.view_layer.update()
    # Only a staging export: original animation payloads are grafted separately.
    bpy.ops.object.select_all(action='DESELECT'); raw.select_set(True); arm.select_set(True); bpy.context.view_layer.objects.active=raw
    bpy.ops.export_scene.gltf(filepath=os.path.join(args.work,name+'_stage.glb'),export_format='GLB',use_selection=True,export_skins=True,export_animations=False,export_def_bones=False,export_apply=False,export_influence_nb=4)
    report=dict(character=name,initial=initial,final=dict(vertices=len(raw.data.vertices),faces=len(raw.data.polygons),uv_layers=len(raw.data.uv_layers),materials=len(raw.data.materials)),weights=stats,landmarks=landmarks,seconds=time.time()-t)
    with open(os.path.join(args.work,name+'_fit.json'),'w') as f: json.dump(report,f,indent=2)
    render(raw,arm,args.work,name)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args.work,name+'_review.blend'))
    print('CHARACTER_FIT_OK',json.dumps(report['final']),flush=True)

if __name__=='__main__': main()
