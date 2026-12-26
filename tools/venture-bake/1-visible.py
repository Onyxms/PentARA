import bpy,os,math,json,sys
import numpy as np
from collections import defaultdict,Counter
from mathutils import Vector
if bpy.context.object and bpy.context.object.mode!='OBJECT':bpy.ops.object.mode_set(mode='OBJECT')
o=bpy.data.objects['Cylinder'];me=o.data;N=[m.name for m in me.materials];n=len(me.polygons);W=o.matrix_world
for m in list(o.modifiers):o.modifiers.remove(m)
mat=[N[p.material_index] for p in me.polygons]
ca=me.color_attributes.new('fid','FLOAT_COLOR','CORNER');me.color_attributes.active_color=ca
col=np.ones((len(me.loops),4),dtype=np.float32)
for p in me.polygons:
    k=p.index+1
    for l in p.loop_indices:col[l,:3]=((k%256)/255,(k//256)/255,1)
ca.data.foreach_set('color',col.ravel())
s=bpy.context.scene;s.render.engine='BLENDER_WORKBENCH';sh=s.display.shading;sh.light='FLAT';sh.color_type='VERTEX';sh.show_cavity=False;sh.show_object_outline=False;sh.show_backface_culling=False;s.display.render_aa='OFF';s.view_settings.view_transform='Raw';s.render.dither_intensity=0
R=2000;s.render.resolution_x=s.render.resolution_y=R;s.render.resolution_percentage=100;s.render.image_settings.file_format='PNG';s.render.image_settings.color_depth='8'
cam=bpy.data.objects['Camera'];s.camera=cam;cam.data.type='ORTHO';S=2.3;cam.data.ortho_scale=S;mid=W@Vector((0,0,.1))
px=np.zeros(n+1);best=np.zeros(n+1);bv=np.zeros(n+1,int);V=160;dirs=[]
bad=0
for i in range(V):
    z=1-2*(i+.5)/V;a=i*2.399963;r=math.sqrt(1-z*z);v=Vector((r*math.cos(a),r*math.sin(a),z));dirs.append(v[:])
    cam.location=mid+v*4;cam.rotation_euler=(-v).to_track_quat('-Z','Y').to_euler();s.render.filepath=os.path.abspath('sc/f.png');bpy.ops.render.render(write_still=True)
    im=bpy.data.images.load(s.render.filepath,check_existing=False);im.colorspace_settings.name='Non-Color';A=np.empty(R*R*4,dtype=np.float32);im.pixels.foreach_get(A);bpy.data.images.remove(im)
    A=np.rint(A.reshape(-1,4)[:,:3]*255).astype(int);ok=A[:,2]==255;k=A[ok,0]+256*A[ok,1];bad+=int((k>n).sum());k=k[(k>0)&(k<=n)]
    c=np.bincount(k,minlength=n+1);px+=c;u=c>best;best[u]=c[u];bv[u]=i
print("CHK bad ids",bad,"faces",n,"ever seen",int((px>0).sum()))
json.dump((best[1:]>=1).tolist(),open("cb/vis.json","w"),default=bool);raise SystemExit
ed=defaultdict(list)
for p in me.polygons:
    for e in p.edge_keys:ed[e].append(p.index)
T=3
vis=best[1:]>=T
def comps(use):
    par=list(range(n))
    def f(x):
        while par[x]!=x:par[x]=par[par[x]];x=par[x]
        return x
    for q in ed.values():
        for a in q[1:]:
            if use[a] and use[q[0]]:par[f(a)]=f(q[0])
    d=defaultdict(list)
    for i in range(n):
        if use[i]:d[f(i)].append(i)
    return list(d.values())
allc=comps(np.ones(n,bool));own={}
for k,c in enumerate(allc):
    for i in c:own[i]=k
out=[]
for c in comps(vis):
    tot=best[1:][c].sum()*(S/R)**2;ar=sum(me.polygons[i].area for i in c);j=max(c,key=lambda i:best[i+1])
    w=len(allc[own[c[0]]])
    out.append(dict(faces=c,seen=tot*1e6,area=ar*1e6,of=w,m=dict(Counter(mat[i] for i in c)),pm=dict(Counter(mat[i] for i in allc[own[c[0]]])),c=[round(x,3) for x in me.polygons[j].center],view=int(bv[j+1])))
out.sort(key=lambda x:x['seen'])
json.dump(dict(out=out,dirs=dirs),open('sc/out.json','w'))
for x in out:
    if x['seen']<4000 or x['seen']<.25*x['area']:print("CHK patch faces %d of %d seen %.0fmm2 of %.0f"%(len(x['faces']),x['of'],x['seen'],x['area']),x['m'],"part",x['pm'],"at",x['c'])
print("CHK patches",len(out),"parts",len(allc))
