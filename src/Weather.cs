using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexPrism;
public partial class Plugin
{
    Weather weather;
    void WeatherSetup()
    {
        int mode=precipitation.Value;
        ParticleSystem seasonal=null;
        // Leave the game in charge of its calendar and snowball mechanics.
        // Only hide the two stock particle renderers while our effects are active.
        var type=Type.GetType("CameraManager, Assembly-CSharp");
        var manager=type!=null?FindAnyObjectByType(type):null;
        if(manager)
        {
            foreach(string name in new[]{"SnowEffect","SnowEffectLocal"})
            {
                var ps=type.GetField(name,fields)?.GetValue(manager) as ParticleSystem;
                if(!ps) continue;
                if(name=="SnowEffect") seasonal=ps;
                foreach(var r in ps.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    bool enabledBefore=r.enabled;
                    r.enabled=false;
                    undo.Add(()=>{if(r)r.enabled=enabledBefore;});
                }
            }
        }
        if(mode==1)return;
        if(mode==0 && !seasonal && DateTime.Now.Month!=12 && DateTime.Now.Month!=1)return;
        var shader=Shader.Find("Sprites/Default");
        if(!shader || !shader.isSupported)return;
        weather=new Weather(shader,mode==2,amount.Value,mode==0?seasonal:null,daylight);
        undo.Add(()=>{weather?.Release();weather=null;});
        weather.Tick(view,true);
    }

    // One dynamic mesh with world-space drops. A ray cast follows the wind
    // from above the map to find the first roof, tree collider or ground.
    sealed class Weather
    {
        struct Drop
        {
            internal Vector3 hit;
            internal float y,start,speed,phase,width;
            internal bool blocked;
        }
        readonly bool rain;
        readonly GameObject group;
        readonly Mesh mesh;
        readonly Texture2D image;
        readonly Material mat;
        readonly Drop[] drops;
        readonly Color32[] tint;
        readonly Vector3[] vertices;
        readonly Vector2[] uv;
        readonly System.Random random=new(377);
        readonly ParticleSystem seasonal;
        readonly float brightness;
        static readonly Vector3 fall=new(.067f,-1,.022f);
        const float radius=13;
        float next;
        Vector3 last;
        public Weather(Shader shader,bool isRain,int amount,ParticleSystem season,float day)
        {
            seasonal=season;rain=isRain;
            brightness=.47f+.53f*day;
            int count=(rain?27:19)*amount;
            drops=new Drop[count];
            tint=new Color32[count*4];vertices=new Vector3[count*4];uv=new Vector2[count*4];
            var indices=new int[count*6];
            for(int i=0;i<count;i++)
            {
                int k=4*i,j=6*i;
                indices[j]=k;indices[j+1]=k+1;indices[j+2]=k+2;
                indices[j+3]=k;indices[j+4]=k+2;indices[j+5]=k+3;
            }
            group=new GameObject("Prism | Weather"){hideFlags=HideFlags.HideAndDontSave};
            mesh=new Mesh{name="Prism | Precipitation"};
            mesh.MarkDynamic();mesh.vertices=vertices;mesh.triangles=indices;
            group.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=group.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            image=MakeAtlas();
            mat=new Material(shader){mainTexture=image,hideFlags=HideFlags.HideAndDontSave,renderQueue=3100};
            renderer.sharedMaterial=mat;
        }
        static Texture2D MakeAtlas()
        {
            var t=new Texture2D(192,64,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
            var data=new Color32[192*64];
            for(int j=0;j<data.Length;j++)
            {
                float x=((j%64)+.5f)/32-1,y=(j/192+.5f)/32-1;
                float r=Mathf.Sqrt(x*x+y*y);
                float a=((j%192)/64) switch
                {
                    0=>Mathf.Exp(-r*r*4.8f)*Mathf.Clamp01((1-r)*6),
                    1=>Mathf.Exp(-x*x*6)*Mathf.Max(0,1-y*y)*(.72f+.28f*y),
                    _=>Mathf.Clamp01(1-Mathf.Abs(r-.75f)*9)
                };
                data[j]=new Color32(255,255,255,(byte)(a*255));
            }
            t.SetPixels32(data);t.Apply(false,true);
            return t;
        }
        float Random01()=>(float)random.NextDouble();
        void Spawn(ref Drop d,Vector3 eye,bool scatter)
        {
            float angle=Random01()*Mathf.PI*2, distance=radius*Mathf.Sqrt(Random01());
            var p=eye+new Vector3(Mathf.Cos(angle)*distance,0,Mathf.Sin(angle)*distance);
            var direction=rain?fall:Vector3.down;
            var from=p-direction*130;
            float floor=eye.y-8;
            if(Physics.Raycast(from,direction,out var hit,150,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                floor=Mathf.Max(floor,hit.point.y);
            d.hit=p+direction*(eye.y-floor);
            d.phase=Random01()*6.28f;
            d.width=rain?.008f+Random01()*.009f:.018f+Random01()*.031f;
            d.speed=rain?15+Random01()*9:.93f+Random01()*1.36f;
            d.start=eye.y+6+Random01()*4-floor;
            d.blocked=d.start<.2f;
            d.y=d.blocked?.3f+Random01()*.85f:d.start*(scatter?Random01():1);
        }
        void Quad(int k,Vector3 p,Vector3 x,Vector3 y,int tile,float opacity)
        {
            var c=new Color32(216,231,255,(byte)Mathf.Clamp(255*opacity*brightness,0,255));
            tint[k]=tint[k+1]=tint[k+2]=tint[k+3]=c;
            vertices[k]=p-x-y;vertices[k+1]=p+x-y;vertices[k+2]=p+x+y;vertices[k+3]=p-x+y;
            float u=(tile+.01f)/3f,v=(tile+.99f)/3f;
            uv[k]=new Vector2(u,0);uv[k+1]=new Vector2(v,0);uv[k+2]=new Vector2(v,1);uv[k+3]=new Vector2(u,1);
        }
        public void Tick(Camera camera,bool init=false)
        {
            if(!group || !camera)return;
            bool enabled=!seasonal || seasonal.gameObject.activeInHierarchy;
            if(enabled!=group.activeSelf)group.SetActive(enabled);
            if(!enabled)return;
            float now=Time.time;
            if(!init && now<next)return;
            float dt=init?0:Mathf.Min(.08f,now-next+.008f);
            next=now+.008f;
            var tr=camera.transform;
            var eye=tr.position;
            var right=tr.right;var up=tr.up;
            bool restart=init || (eye-last).sqrMagnitude>64;
            last=eye;
            for(int i=0;i<drops.Length;i++)
            {
                ref Drop d=ref drops[i];
                d.y-=dt*(d.blocked?1:d.speed);
                bool splash=rain && !d.blocked;
                if(restart || d.y<(splash?-d.speed*.11f:0) || (!d.blocked && (d.hit-eye).sqrMagnitude>420))
                    Spawn(ref d,eye,true);
                else if(d.start+d.hit.y<eye.y-2)Spawn(ref d,eye,true);
                if(d.blocked){Quad(i*4,eye,Vector3.zero,Vector3.zero,0,0);continue;}
                var p=d.hit-(rain?fall:Vector3.down)*Mathf.Max(0,d.y);
                if(!rain)
                {
                    float a=now*1.45f+d.phase;
                    p+=new Vector3(Mathf.Sin(a)*.3f-.19f*d.y,0,Mathf.Cos(a*.83f)*.38f);
                }
                float r=Vector3.Distance(eye,p);
                float alpha=Mathf.Clamp01((r-.63f)*1.7f)*Mathf.Clamp01((radius-r)*.34f);
                if(rain && d.y<=0)
                {
                    float age=-d.y/(d.speed*.11f);
                    float size=.018f+age*.105f;
                    Quad(i*4,p+Vector3.up*.016f,Vector3.right*size,Vector3.forward*size,2,alpha*(1-age)*.43f);
                }
                else if(rain)
                    Quad(i*4,p,right*d.width,fall*(d.speed*.0083f),1,alpha*.47f);
                else
                    Quad(i*4,p,right*d.width,(up+right*.26f)*d.width,0,alpha*(.84f+.16f*Mathf.Sin(d.phase+now*3)));
            }
            mesh.vertices=vertices;mesh.colors32=tint;mesh.uv=uv;
            mesh.bounds=new Bounds(eye,Vector3.one*45);
        }
        public void Release()
        {
            if(group){group.SetActive(false);Destroy(group);}
            Destroy(image);Destroy(mesh);Destroy(mat);
        }
    }
}

