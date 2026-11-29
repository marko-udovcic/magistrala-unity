"""CC0 own work: analytic pressed lens flutes and a matching emission mask, both 256 px.
No photographs, brands, downloaded images or external image libraries. Run with Blender's bundled Python.
"""
import os,sys,uuid,re
import numpy as np
from preview_cpu import png
out='Assets/Resources/Vehicles/Look'
def make():
 n=256; yy,xx=np.mgrid[0:n,0:n];u=(xx+.5)/n;v=(yy+.5)/n
 # A 160 mm tile: 20 mm vertical flutes crossed by fine horizontal prism bars.
 dx=.30*np.cos(2*np.pi*8*u)+.055*np.cos(2*np.pi*32*u)
 dy=.13*np.cos(2*np.pi*16*v)
 normal=np.stack((-dx,-dy,np.ones_like(dx)),axis=-1);normal/=np.linalg.norm(normal,axis=-1,keepdims=True)
 emission=.62+.30*(.5+.5*np.sin(2*np.pi*8*u))*(.7+.3*(.5+.5*np.sin(2*np.pi*16*v)))
 png(out+'/rear_lens_n.png',np.uint8(np.clip(normal*.5+.5,0,1)*255+.5))
 png(out+'/rear_lens_e.png',np.uint8(np.repeat(emission[:,:,None],3,axis=2)*255+.5))
 template=open(out+'/paint_detail_n.png.meta').read()
 for suffix in ['n','e']:
  path=out+'/rear_lens_'+suffix+'.png.meta'
  if os.path.exists(path):continue
  text=re.sub(r'^guid: [0-9a-f]+', 'guid: '+uuid.uuid4().hex, template, flags=re.M).replace('maxTextureSize: 2048','maxTextureSize: 256').replace('maxTextureSize: 1024','maxTextureSize: 256')
  if suffix=='e':text=text.replace('sRGBTexture: 0','sRGBTexture: 1').replace('textureType: 1','textureType: 0')
  open(path,'w').write(text)
if __name__=='__main__':make()
