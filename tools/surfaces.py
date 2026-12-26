"""Generate original periodic surface maps with BC1 mip chains for Hex Prism."""
import io
from pathlib import Path
import numpy as np
from PIL import Image

OUT = Path(__file__).resolve().parents[1] / "assets"
OUT.mkdir(exist_ok=True)
rng = np.random.default_rng(60571)
def size(n):
    global N, x, y
    N = n
    x = np.arange(n,dtype=np.float32)[None,:]/n
    y = x.T

def noise(w,h=None):
    h=h or w
    z=rng.standard_normal((h,w),dtype=np.float32)
    if w==N and h==N:
        return z
    # Interpolate with a wrapped border for seamless tiling.
    px,py=2*N//w,2*N//h
    a=Image.fromarray(np.pad(z,2,mode="wrap"))
    return np.asarray(a.resize((N+2*px,N+2*py),Image.Resampling.BICUBIC))[py:py+N,px:px+N]

def fbm(*weights):
    z=np.zeros((N,N),dtype=np.float32)
    for j,k in enumerate(weights):
        z+=noise(4<<j)*k
    return z

def sat(a):
    return np.clip(a,0,1)

def relief(a):
    return np.roll(a,1,axis=1)-np.roll(a,-1,axis=1)+np.roll(a,1,axis=0)-np.roll(a,-1,axis=0)

def save(name,base,d,stain=0,tint=(0,0,0)):
    rgb=np.empty((N,N,3),np.uint8)
    for i in range(3):
        rgb[:,:,i]=np.clip(base[i]+d+tint[i]*stain,0,255)
    im=Image.fromarray(rgb)
    with (OUT/(name+".bc1")).open("wb") as f:
        while True:
            buf=io.BytesIO()
            im.save(buf,"DDS",pixel_format="DXT1")
            f.write(buf.getbuffer()[128:])
            if im.width==1:
                break
            im=im.resize((im.width//2,im.height//2),Image.Resampling.BOX)
    print(name,flush=True)

def concrete():
    mottling=fbm(5,5,6,4,3,3,3,2,3,4)
    holes=sat((noise(1024)+noise(256)*.55-1.65)*1.8)
    mineral=sat((fbm(.7,.4,.25,.1)+noise(512,8)*.21)-.35)
    seams=np.minimum(abs((x*2)%1-.5),abs(y*2%1-.5))
    groove=sat(1.5-seams*650+noise(2048)*.25)
    radius=np.hypot(x*4%1-.5,y*4%1-.5)
    ties=sat((.018+noise(1024)*.001-radius)*500)
    edge=holes*19+groove*17+ties*30
    crack=sat(1-abs(fbm(1,.28,.14,.055,.035,.012,.008))*185)*sat(noise(8)+.1)
    save("Cast",(172,171,167),mottling+noise(N)*7-edge+relief(edge)*.84-42*crack,mineral,(-12,-16,-22))

def snow():
    wind=fbm(4,3,2,2,1,1,1,1)+noise(16,128)*2.7
    grains=noise(2048)
    rime=sat((noise(128)+grains*.48-.62)*2)
    save("Frost",(207,213,219),wind+grains*4+relief(rime)*7+noise(N)*5+sat(grains-1.5)*27)

def brick():
    warp=fbm(.002,.002,.002,.002,.002,.002)
    a=y*16+warp
    b=x*8+(np.floor(a)%2)*.5+warp
    mortar=np.minimum((.5-abs(b%1-.5))*2,.5-abs(a%1-.5))
    line=sat((.045-mortar+noise(512)*.006)*85)
    kiln=rng.normal(size=(16,8)).astype(np.float32)[np.floor(a).astype(int)%16,np.floor(b).astype(int)%8]
    d=fbm(4,5,4,4,6,5,6,6,8,8)+kiln*14+relief(line)*35
    save("Kiln",(184,107,72),d,line,(-9,62,85))

def metal():
    patina=sat(fbm(.38,.36,.32,.24,.2,.11,.1)-.52)
    lines=noise(16,2048)*6+noise(64,1024)*5
    scratch=sat((noise(32,2048)-1.75)*2)
    save("Alloy",(153,159,164),fbm(4,4,2,2,2,2,3,3,4,4)+lines+relief(scratch)*24,patina,(-18,-36,-50))

def rock():
    ridge=np.abs(fbm(1,.62,.38,.23,.17,.08,.04,.02,.01))
    f=sat(.9-ridge*6)
    save("Shale",(117,108,102),fbm(9,9,8,7,6,5,6,7,6,9)-f*39+relief(ridge)*148+relief(f)*15)

def paper():
    u=abs((x*6)%1-.5)
    v=y*4%1
    motif=sat((.023-abs(v-.32-u*.71))*200)+sat((.008-abs(v-.23-u*.71))*300)
    vine=sat((.012-abs(u-.29-.051*np.cos(6.283*v)))*270)
    leaf=sat(1.2-((u-.195)**2*350+(v-.36+u*.43)**2*1200))
    stripe=sat((.024-abs(u-.46))*250)
    ink=sat(motif+stripe*.48+vine*.8+leaf)
    save("Damask",(184,179,98),fbm(4,3,3,2,2,1,1,2,3,5)+noise(1024,32)*2+relief(ink)*9,ink,(-50,-52,-29))

def soil():
    stone=sat((noise(256)+noise(512)*.26-1.22)*2)
    save("Loam",(108,88,66),fbm(6,5,5,6,5,6,7,7,8,10)+stone*17+relief(stone)*22)

def carpet():
    weave=noise(1024,256)*6+noise(256,1024)*7+noise(N)*9
    save("Pile",(152,130,65),fbm(5,5,4,4,3,2,2,3)+weave+np.sin(2*np.pi*512*x)*5)

def terrazzo():
    flecks=noise(256)+noise(1024)*.34
    joints=sat((.006-np.minimum(abs(x*4%1-.5),abs(y*4%1-.5)))*350)
    save("Chips",(186,181,172),fbm(3,3,2,2,2,2,2,2,4,5)-sat((flecks-1)*4)*42+sat((-flecks-1.1)*3)*30-joints*50+relief(joints)*28)

size(4096)
concrete()
snow()
size(2048)
for fn in brick,metal,rock,paper,soil,carpet,terrazzo:
    fn()
