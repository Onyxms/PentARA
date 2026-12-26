import bpy,bmesh,json,os,math,time
import numpy as np
from collections import Counter
if bpy.context.object and bpy.context.object.mode!='OBJECT':bpy.ops.object.mode_set(mode='OBJECT')
SIZE=2048
o=bpy.data.objects['Cylinder'];me=o.data;vis=json.load(open('cb/vis.json'));assert len(vis)==len(me.polygons)
print("CHK visible",sum(vis),"of",len(vis))
for x in bpy.data.objects:x.select_set(x==o)
bpy.context.view_layer.objects.active=o;o.hide_render=False
for u in list(me.uv_layers):me.uv_layers.remove(u)
me.uv_layers.new(name='UVMap');me.uv_layers.active=me.uv_layers[0];me.uv_layers[0].active_render=True
N=[m.name for m in me.materials]
D={'Main':1.7,'Rings':1.7,'Smol Brims':1.5,'Caps':1.4,'Nozzle1':.9,'Nozzle':.65}
key=np.array([(p.material_index,vis[p.index]) for p in me.polygons]);dens={}
# unwrap every material by itself (seen and unseen faces apart), all islands at the same scale
tot=len(me.loops);start=np.array([p.loop_start for p in me.polygons]);cnt=np.array([p.loop_total for p in me.polygons]);lp=np.repeat(np.arange(len(cnt)),cnt)
allco=np.zeros((tot,2));off=0.
for mi in range(len(N)):
    for v in (0,1):
        sel=(key[:,0]==mi)&(key[:,1]==v)
        if not sel.any():continue
        me.polygons.foreach_set('select',sel)
        me.update()
        bpy.ops.object.mode_set(mode='EDIT');bpy.context.tool_settings.mesh_select_mode=(False,False,True)
        bpy.ops.uv.smart_project(angle_limit=math.radians(60),island_margin=0.002,area_weight=0,correct_aspect=True,scale_to_bounds=False)
        bpy.ops.uv.select_all(action='SELECT');bpy.ops.uv.average_islands_scale()
        bpy.ops.object.mode_set(mode='OBJECT')
        a=np.empty(tot*2,dtype=np.float32);me.uv_layers[0].data.foreach_get('uv',a);a=a.reshape(-1,2)
        L=sel[lp]
        # real size of this group in UV: make uv area = surface area, then times the wanted density
        area=0;ua=0
        for i in np.nonzero(sel)[0]:
            s0,c=start[i],cnt[i];q=a[s0:s0+c];x,y=q[:,0],q[:,1];ua+=abs(np.dot(x,np.roll(y,-1))-np.dot(y,np.roll(x,-1)))/2;area+=me.polygons[i].area
        k=math.sqrt(area/max(ua,1e-12))*(D.get(N[mi],.7) if v else .08)
        b=a[L]*k;mn=b.min(0);allco[L]=b-mn+[off,0];off+=(b.max(0)-mn)[0]+.05
me.uv_layers[0].data.foreach_set('uv',(allco/max(off,1)).astype(np.float32).ravel())
for p in me.polygons:p.select=True
bpy.ops.object.mode_set(mode='EDIT');bpy.ops.mesh.select_all(action='SELECT');bpy.ops.uv.select_all(action='SELECT')
bpy.ops.uv.pack_islands(rotate=True,scale=True,margin_method='FRACTION',margin=2.5/SIZE,shape_method='CONCAVE')
bpy.ops.object.mode_set(mode='OBJECT')
a=np.empty(tot*2,dtype=np.float32);me.uv_layers[0].data.foreach_get('uv',a);a=a.reshape(-1,2);x=a[:,0];y=a[:,1]
print("CHK uv range",a.min(0),a.max(0));g={}
for p in me.polygons:
    q=a[p.loop_start:p.loop_start+p.loop_total];ar=abs(np.dot(q[:,0],np.roll(q[:,1],-1))-np.dot(q[:,1],np.roll(q[:,0],-1)))/2
    t=g.setdefault((N[p.material_index],vis[p.index]),[0,0]);t[0]+=ar;t[1]+=p.area
print("CHK used share %.2f"%sum(t[0] for t in g.values()))
for k,t in sorted(g.items()):print("CHK mm per pixel",k,"%.2f"%(1000*math.sqrt(t[1]/max(t[0],1e-12))/SIZE))
s=bpy.context.scene;s.render.engine='CYCLES';s.cycles.device='CPU';s.cycles.use_denoising=False;s.render.bake.margin=8;s.render.bake.use_clear=True;s.render.bake.margin_type='EXTEND'
nodes={}
for m in me.materials:
    t=m.node_tree;b=next(n for n in t.nodes if n.type=='BSDF_PRINCIPLED');im=t.nodes.new('ShaderNodeTexImage');em=t.nodes.new('ShaderNodeEmission');out=next(n for n in t.nodes if n.type=='OUTPUT_MATERIAL')
    t.nodes.active=im
    for n in t.nodes:n.select=n==im
    nodes[m.name]=(t,b,im,em,out)
def bake(name,what,samples,cs):
    img=bpy.data.images.new(name,SIZE,SIZE,alpha=False,float_buffer=False);img.colorspace_settings.name=cs;t0=time.time()
    for t,b,im,em,out in nodes.values():
        im.image=img
        for l in list(out.inputs['Surface'].links):t.links.remove(l)
        if what in('NORMAL','AO'):t.links.new(b.outputs[0],out.inputs['Surface']);continue
        i=b.inputs[what];c=em.inputs['Color']
        for l in list(c.links):t.links.remove(l)
        if i.is_linked:t.links.new(i.links[0].from_socket,c)
        else:
            v=i.default_value;c.default_value=tuple(v) if hasattr(v,'__len__') else (v,v,v,1)
        t.links.new(em.outputs[0],out.inputs['Surface'])
    s.cycles.samples=samples;bpy.ops.object.bake(type={'NORMAL':'NORMAL','AO':'AO'}.get(what,'EMIT'))
    img.filepath_raw=os.path.abspath('cb/%s.png'%name);img.file_format='PNG';img.save();print("CHK baked",name,"%.0fs"%(time.time()-t0))
for w in bpy.data.worlds:w.light_settings.distance=.15
bake('color','Base Color',32,'sRGB');bake('rough','Roughness',4,'Non-Color');bake('metal','Metallic',4,'Non-Color');bake('normal','NORMAL',16,'Non-Color');bake('ao','AO',96,'Non-Color')
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath('cb/baked.blend'),copy=True)
