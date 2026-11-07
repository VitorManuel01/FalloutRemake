"""Graft fitted mesh/weights onto the unchanged original FO4 rig and 13 clips.

Uses Blender's bundled Python (numpy) or any Python with numpy. No Blender API.
"""
import argparse
import copy
import hashlib
import json
import os
import struct
import numpy as np

DTYPES={5120:'i1',5121:'u1',5122:'<i2',5123:'<u2',5125:'<u4',5126:'<f4'}
WIDTH={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}

def read(path):
    data=open(path,'rb').read(); magic,version,total=struct.unpack_from('<III',data)
    assert magic==0x46546c67 and version==2 and total==len(data)
    size,kind=struct.unpack_from('<II',data,12); assert kind==0x4e4f534a
    doc=json.loads(data[20:20+size]); offset=20+size
    n,kind=struct.unpack_from('<II',data,offset); assert kind==0x004e4942
    return doc,bytearray(data[offset+8:offset+8+n])

def write(path,doc,blob):
    while len(blob)%4: blob.append(0)
    doc['buffers']=[{'byteLength':len(blob)}]
    js=json.dumps(doc,separators=(',',':'),ensure_ascii=True).encode()
    js+=b' '*((-len(js))%4)
    with open(path,'wb') as f:
        f.write(struct.pack('<III',0x46546c67,2,28+len(js)+len(blob)))
        f.write(struct.pack('<II',len(js),0x4e4f534a)); f.write(js)
        f.write(struct.pack('<II',len(blob),0x004e4942)); f.write(blob)

def array(doc,blob,index):
    a=doc['accessors'][index]; v=doc['bufferViews'][a['bufferView']]; dt=np.dtype(DTYPES[a['componentType']]); width=WIDTH[a['type']]
    return np.ndarray((a['count'],width),dt,blob,offset=v.get('byteOffset',0)+a.get('byteOffset',0),strides=(v.get('byteStride',dt.itemsize*width),dt.itemsize))

def local(n):
    if 'matrix' in n: return np.array(n['matrix']).reshape(4,4).T
    x,y,z,w=n.get('rotation',[0,0,0,1]); s=n.get('scale',[1,1,1])
    r=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
    m=np.eye(4); m[:3,:3]=r@np.diag(s); m[:3,3]=n.get('translation',[0,0,0]); return m

def worlds(doc):
    parents={c:i for i,n in enumerate(doc['nodes']) for c in n.get('children',[])}; cache={}
    def get(i):
        if i not in cache: cache[i]=(get(parents[i]) if i in parents else np.eye(4))@local(doc['nodes'][i])
        return cache[i]
    return [get(i) for i in range(len(doc['nodes']))]

def clip_hash(doc,blob,anim):
    h=hashlib.sha256()
    for sampler in anim['samplers']:
        for key in ('input','output'): h.update(array(doc,blob,sampler[key]).tobytes())
    return h.hexdigest()

def compact(doc,blob):
    """Drop unused base geometry/textures without changing animation payloads."""
    used=set()
    for anim in doc['animations']:
        for sampler in anim['samplers']: used.update((sampler['input'],sampler['output']))
    for mesh in doc['meshes']:
        for prim in mesh['primitives']:
            used.update(prim['attributes'].values())
            if 'indices' in prim: used.add(prim['indices'])
            for target in prim.get('targets',[]): used.update(target.values())
    for skin in doc['skins']: used.add(skin['inverseBindMatrices'])
    remap={old:new for new,old in enumerate(sorted(used))}
    for anim in doc['animations']:
        for sampler in anim['samplers']:
            for key in ('input','output'): sampler[key]=remap[sampler[key]]
    for mesh in doc['meshes']:
        for prim in mesh['primitives']:
            prim['attributes']={k:remap[v] for k,v in prim['attributes'].items()}
            if 'indices' in prim: prim['indices']=remap[prim['indices']]
            for target in prim.get('targets',[]):
                for k in target: target[k]=remap[target[k]]
    for skin in doc['skins']: skin['inverseBindMatrices']=remap[skin['inverseBindMatrices']]
    doc['accessors']=[doc['accessors'][i] for i in sorted(used)]
    used_views={a['bufferView'] for a in doc['accessors']}
    used_views.update(im['bufferView'] for im in doc['images'])
    vmap={old:new for new,old in enumerate(sorted(used_views))}; packed=bytearray(); views=[]
    for old in sorted(used_views):
        view=copy.deepcopy(doc['bufferViews'][old]); offset=view.get('byteOffset',0)
        while len(packed)%4: packed.append(0)
        view['byteOffset']=len(packed); packed.extend(blob[offset:offset+view['byteLength']]); views.append(view)
    for a in doc['accessors']: a['bufferView']=vmap[a['bufferView']]
    for im in doc['images']: im['bufferView']=vmap[im['bufferView']]
    doc['bufferViews']=views
    return packed

def hierarchy_preserved(base, actual, keep, nodemap):
    """Compare preserved nodes and remapped child edges against the reopened GLB."""
    for original in keep:
        node = copy.deepcopy(base['nodes'][original])
        children = [nodemap[c] for c in node.pop('children', []) if c in nodemap]
        if children:
            node['children'] = children
        if actual['nodes'][nodemap[original]] != node:
            return False
    return True


def graft(base_path,stage_path,output):
    base,blob=read(base_path); stage,sblob=read(stage_path); result=copy.deepcopy(base)
    base_world=worlds(base); stage_world=worlds(stage)
    keep=[i for i,n in enumerate(base['nodes']) if 'mesh' not in n]; nodemap={old:new for new,old in enumerate(keep)}
    result['nodes']=[copy.deepcopy(base['nodes'][i]) for i in keep]
    for n in result['nodes']:
        if 'children' in n:
            n['children']=[nodemap[c] for c in n['children'] if c in nodemap]
            if not n['children']: del n['children']
    for scene in result['scenes']: scene['nodes']=[nodemap[n] for n in scene['nodes'] if n in nodemap]
    for anim in result['animations']:
        for ch in anim['channels']: ch['target']['node']=nodemap[ch['target']['node']]
    joints=list(dict.fromkeys(j for skin in base['skins'] for j in skin['joints']))
    byname={base['nodes'][j]['name']:i for i,j in enumerate(joints)}
    staged_meshes=[(i,n) for i,n in enumerate(stage['nodes']) if 'mesh' in n]
    assert len(staged_meshes)==1
    nodeindex,node=staged_meshes[0]; smesh=stage['meshes'][node['mesh']]; sskin=stage['skins'][node['skin']]
    jointmap=np.array([byname[stage['nodes'][j]['name']] for j in sskin['joints']])
    m=stage_world[nodeindex]
    for prim in smesh['primitives']:
        attrs=prim['attributes']; p=array(stage,sblob,attrs['POSITION']); p[:]=p@m[:3,:3].T+m[:3,3]
        stage['accessors'][attrs['POSITION']]['min']=p.min(axis=0).tolist(); stage['accessors'][attrs['POSITION']]['max']=p.max(axis=0).tolist()
        if 'NORMAL' in attrs:
            n=array(stage,sblob,attrs['NORMAL']); n[:]=n@np.linalg.inv(m[:3,:3]); n[:]/=np.maximum(np.linalg.norm(n,axis=1,keepdims=True),1e-12)
        if 'TANGENT' in attrs:
            tang=array(stage,sblob,attrs['TANGENT']); tang[:,:3]=tang[:,:3]@m[:3,:3].T; tang[:,:3]/=np.maximum(np.linalg.norm(tang[:,:3],axis=1,keepdims=True),1e-12)
        a=array(stage,sblob,attrs['JOINTS_0']); a[:]=jointmap[a]
        weights=array(stage,sblob,attrs['WEIGHTS_0']); assert np.isfinite(weights).all() and np.min(weights)>=0
        assert np.max(np.abs(weights.sum(axis=1)-1))<1e-5
        assert len(array(stage,sblob,prim['indices']))//3>=35000
    na=len(result['accessors']); nv=len(result['bufferViews']); start=len(blob); blob.extend(sblob)
    for v in stage['bufferViews']:
        v=copy.deepcopy(v); v['buffer']=0; v['byteOffset']=v.get('byteOffset',0)+start; result['bufferViews'].append(v)
    for a in stage['accessors']:
        a=copy.deepcopy(a); a['bufferView']+=nv; result['accessors'].append(a)
    for key in ['materials','textures','images','samplers']:
        result[key]=copy.deepcopy(stage.get(key,[]))
    for im in result['images']:
        if 'bufferView' in im: im['bufferView']+=nv
    smesh=copy.deepcopy(smesh)
    for prim in smesh['primitives']:
        prim['attributes']={k:v+na for k,v in prim['attributes'].items()}; prim['indices']+=na
    result['meshes']=[smesh]
    ibms=np.array([np.linalg.inv(base_world[j]).T.flatten() for j in joints],dtype='<f4')
    while len(blob)%4: blob.append(0)
    offset=len(blob); blob.extend(ibms.tobytes()); view=len(result['bufferViews'])
    result['bufferViews'].append(dict(buffer=0,byteOffset=offset,byteLength=ibms.nbytes))
    accessor=len(result['accessors']); result['accessors'].append(dict(bufferView=view,componentType=5126,count=len(joints),type='MAT4'))
    result['skins']=[dict(name='HumanArmature',inverseBindMatrices=accessor,joints=[nodemap[j] for j in joints])]
    newnode=len(result['nodes']); result['nodes'].append(dict(name=node['name'],mesh=0,skin=0))
    result['scenes'][result.get('scene',0)]['nodes'].append(newnode)
    # Exporter extension declarations belong to the mesh/material payload.
    for key in ['extensionsUsed','extensionsRequired']:
        names=list(dict.fromkeys(base.get(key,[])+stage.get(key,[])))
        if names: result[key]=names
    blob=compact(result,blob)
    write(output,result,blob)
    actual,actualblob=read(output)
    checks={a['name']:clip_hash(base,read(base_path)[1],a)==clip_hash(actual,actualblob,b) for a,b in zip(base['animations'],actual['animations'])}
    assert len(checks)==13 and all(checks.values())
    hierarchy=hierarchy_preserved(base,actual,keep,nodemap)
    assert hierarchy
    report=dict(output=os.path.abspath(output),bytes=os.path.getsize(output),output_sha256=hashlib.sha256(open(output,'rb').read()).hexdigest(),bones=len(joints),animations=checks,skeleton_transforms_unchanged=hierarchy,source_sha256=hashlib.sha256(open(base_path,'rb').read()).hexdigest())
    with open(output+'.preservation.json','w') as f: json.dump(report,f,indent=2)
    print('GLB_GRAFT_OK',json.dumps(report))

if __name__=='__main__':
    p=argparse.ArgumentParser(); p.add_argument('--base',required=True); p.add_argument('--stage',required=True); p.add_argument('--out',required=True); a=p.parse_args(); graft(a.base,a.stage,a.out)
