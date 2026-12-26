import bpy,os,numpy as np
from mathutils import Matrix
SZ=2048;ID='PentARA_Subpart_Venture'
def rd(n):
    i=bpy.data.images.load(os.path.abspath('cb/%s.png'%n),check_existing=False);i.colorspace_settings.name='Non-Color';a=np.empty(SZ*SZ*4,dtype=np.float32);i.pixels.foreach_get(a);return a.reshape(SZ,SZ,4)
def wr(n,a):
    h=a.shape[0];i=bpy.data.images.new(n,h,h,alpha=False);i.colorspace_settings.name='Non-Color';i.pixels.foreach_set(a.astype(np.float32).ravel());i.filepath_raw=os.path.abspath('cb/out/%s.png'%n);i.file_format='PNG';i.save()
def half(a):return (a[::2,::2]+a[1::2,::2]+a[::2,1::2]+a[1::2,1::2])/4
c=rd('color');c[...,3]=1;wr(ID+'_Diffuse',c)
p=rd('ao');p[...,1]=rd('rough')[...,0];p[...,2]=rd('metal')[...,0];p[...,3]=1;wr(ID+'_PBR',half(p))
n=rd('normal');print("CHK normal mean",n[...,:3].reshape(-1,3).mean(0),"min",n[...,:3].reshape(-1,3).min(0));n[...,1]=1-n[...,1];n[...,3]=1;wr(ID+'_Normal',n)
o=bpy.data.objects['Cylinder']
dg=bpy.context.evaluated_depsgraph_get();me=bpy.data.meshes.new_from_object(o.evaluated_get(dg),preserve_all_data_layers=True,depsgraph=dg)
me.transform(Matrix.Scale(1.6,4)@Matrix.Translation((1.002,0,0))@o.matrix_world)
me.materials.clear();me.name=ID;k=bpy.data.objects.new(ID,me);o.name='old';me.name=ID;k.name=ID;bpy.context.scene.collection.objects.link(k)
for x in bpy.data.objects:x.select_set(x==k)
bpy.context.view_layer.objects.active=k
bpy.ops.export_scene.gltf(filepath=os.path.abspath('cb/out/raw.glb'),export_format='GLB',use_selection=True,export_yup=True,export_materials='NONE',export_animations=False,export_skins=False,export_morph=False)
print("CHK bounds",[(round(min(v.co[i] for v in me.vertices),3),round(max(v.co[i] for v in me.vertices),3)) for i in range(3)])
