// D3D11 URP pass. All colours here are linear, before tonemapping.
cbuffer Air : register(b0) {
    float4x4 inverseVP;
    float4x4 sunVP[4];
    float4 cascade[4];
    float4 eye;          // xyz + seconds
    float4 sun;          // towards key light + daylight
    float4 climate;      // fog range, coverage, custom sky, shadow strength
    float4 texel;        // screen xy, shadow atlas texel, cascade count
    float4 horizon;
    float4 zenith;
    float4 light;
    float4 options;      // fog mode, weather, far clip, shadow distance
};
Texture2D<float> sceneZ : register(t0);
Texture2D<float> shadowZ : register(t1);
Texture2D<float4> surface : register(t2);
Texture2D<float> surfaceZ : register(t3);
SamplerComparisonState compareZ : register(s0);

struct Varyings { float4 pos:SV_Position; float2 uv:TEXCOORD; };
Varyings vertex(uint index:SV_VertexID){
    Varyings o;
    o.pos=float4(index==2?3:-1,index==1?3:-1,0,1);
    o.uv=o.pos.xy*float2(.5,-.5)+.5;
    return o;
}
float hash(float2 p){
    float3 v=frac(float3(p.xyx)*float3(.1031,.1030,.0973));
    v+=dot(v,v.yzx+33.33);
    return frac((v.x+v.y)*v.z);
}
float noise(float2 p){
    float2 a=floor(p),w=frac(p);
    w=w*w*(3-2*w);
    return lerp(lerp(hash(a),hash(a+float2(1,0)),w.x),
                lerp(hash(a+float2(0,1)),hash(a+1),w.x),w.y);
}
float clouds(float2 p){
    float n=0,w=.52;
    [unroll]for(int i=0;i<6;i++){
        n+=noise(p)*w;
        p=mul(float2x2(1.65,-1.25,1.25,1.65),p)+float2(17,32);
        w*=.495;
    }
    return n;
}
float3 skyRadiance(float3 ray){
    float up=saturate(ray.y);
    float mu=saturate(dot(ray,sun.xyz));
    float day=sun.w;
    float amount=climate.y;
    float altitude=smoothstep(.005,.7,up);
    float3 sky=lerp(horizon.rgb,zenith.rgb,pow(altitude,.49));
    float halo=pow(mu,9)*.35+pow(mu,85)*.6+pow(mu,680)*1.6;
    float disk=smoothstep(.999945,.999975,mu);
    float haze=smoothstep(.006,.145,up);
    sky+=light.rgb*(day*(halo+disk*6)+(1-day)*(halo*.21+disk*2.3))*haze;
    if(day<.65 && up>.03){
        float2 cell=ray.xz/(ray.y+.58)*590;
        float star=hash(floor(cell));
        sky+=smoothstep(.986,1,star)*saturate(1-length(frac(cell)-.5)*2.45)*haze*(1-day)*1.75;
    }
    if(amount>.001 && up>.006){
        float2 p=ray.xz/(up+.12)*1.48+float2(.009,.0035)*eye.w;
        p.y*=1.27;
        float2 flow=float2(noise(p*.64),noise(p*.68+14));
        p+=flow*.65;
        float n=clouds(p);
        float threshold=.82-.66*amount;
        float cover=smoothstep(threshold-.115,threshold+.145,n);
        float ridge=clouds(p+sun.xz*.145);
        float scatter=saturate(.46+(n-ridge)*3.55+(threshold-n)*1.48);
        float3 base=lerp(zenith.rgb,horizon.rgb,.55)*.73;
        float3 top=light.rgb*lerp(.182,1.09,day);
        float3 cumulus=lerp(base,top,scatter);
        cumulus+=light.rgb*(1-cover)*pow(mu,12)*day*1.32;
        float wisps=noise(float2(p.x*.46,p.y*3.7)+flow*1.8)*noise(p*2.7);
        sky=lerp(sky,top,wisps*.39*haze*amount);
        sky=lerp(sky,cumulus,cover*haze);
    }
    return sky;
}
float shadowAt(float3 world,float3 normal,float dist){
    if(texel.w<.5 || climate.w<=0 || dist>=options.w)return 0;
    int id=4;
    [unroll]for(int c=0;c<4;c++){
        float3 v=world-cascade[c].xyz;
        if(id==4 && c<texel.w && dot(v,v)<cascade[c].w*cascade[c].w)id=c;
    }
    if(id>=4)return 0;
    float stepWorld=cascade[id].w*texel.z*4;
    float3 bias=normal*max(.018,stepWorld*.95)+sun.xyz*max(.018,stepWorld*.85);
    float3 coord=mul(sunVP[id],float4(world+bias,1)).xyz;
    if(any(coord<0)||any(coord>1))return 0;
    float occlusion=0;
    float r=texel.z*1.18;
    [unroll]for(int j=-1;j<=1;j++){
        [unroll]for(int k=-1;k<=1;k++){
            float2 uv=coord.xy+float2(j,k)*r;
            occlusion+=1-shadowZ.SampleCmpLevelZero(compareZ,uv,coord.z);
        }
    }
    return (occlusion/9.0)*climate.w*(1-smoothstep(options.w*.78,options.w,dist));
}
// Short, jittered integration through the same cascades. The existing
// haze is darker where buildings interrupt the path towards the sun.
float shaftVisibility(float3 delta, float seed){
    float visibility=0;
    [unroll] for(int k=0;k<6;k++){
        float3 p=eye.xyz+delta*((k+seed)/6.0);
        float sampleLight=1;
        [unroll]for(int j=3;j>=0;j--){
            float3 v=p-cascade[j].xyz;
            if(j<texel.w && dot(v,v)<cascade[j].w*cascade[j].w){
                float3 q=mul(sunVP[j],float4(p,1)).xyz;
                sampleLight=shadowZ.SampleCmpLevelZero(compareZ,q.xy,q.z);
            }
        }
        visibility+=sampleLight;
    }
    return visibility/6;
}
float4 mistAt(float3 w,float dist,float3 ray,float2 screen){
    float f=0;
    float3 haze=horizon.rgb;
    if(options.x>0){
        float reach=climate.x;
        float height=exp2(-max(0,w.y*.5+eye.y*.5-2)*.017);
        float density=lerp(.69,1.06,height);
        float optical=max(0,dist-2.5)*density/reach;
        f=1-exp2(-3.3*optical*optical);
        f=lerp(f,1,smoothstep(reach*.62,reach,dist));
        float halo=pow(saturate(dot(ray,sun.xyz)),8);
        haze+=light.rgb*(.15*halo*sun.w);
        haze=lerp(haze,zenith.rgb,saturate(ray.y)*.23);
    }
    // Match the actual sky along the view ray before the far plane.
    // A constant fog colour would leave cut-out silhouettes against clouds.
    if(f>.40 && climate.z>.5)
        haze=lerp(haze,skyRadiance(ray),smoothstep(.40,.997,f));
    if(texel.w>0 && texel.z<=.000245 && f>.02 && f<.97 && sun.w>.25){
        float v=shaftVisibility(w-eye.xyz,hash(screen));
        haze*=1-(1-v)*climate.w*.52*(1-smoothstep(.7,.97,f));
    }
    return float4(haze*f,f);
}
float4 atmosphere(Varyings i,float z,float3 w,float3 ray,float dist){
    float3 normal=normalize(cross(ddx(w),ddy(w))+1e-9);
    if(dot(normal,ray)>0)normal=-normal;
    float4 result=0;
    if(z>.0000001){
        float4 mist=mistAt(w,dist,ray,i.pos.xy);
        float f=mist.a;
        float shade=shadowAt(w,normal,dist)*(1-f);
        if(climate.y>.01 && sun.w>0 && dist<80){
            float2 projected=(w.xz+(85-w.y)*sun.xz/max(.25,sun.y))*.018+eye.w*float2(.009,.0035);
            float cloudShade=smoothstep(.74-.38*climate.y,.98-.38*climate.y,noise(projected));
            shade+=.095*cloudShade*sun.w*(1-f)*(1-smoothstep(60,80,dist));
        }
        // Premultiplied alpha. Existing HDR light underneath remains intact.
        float3 indirect=lerp(float3(.055,.079,.135),float3(.06,.084,.135),sun.w);
        float3 scatter=mist.rgb+shade*indirect;
        // Wet ground sheen starts at grazing angles, broken by ripples.
        if(options.y==2 && normal.y>.65 && dist<45 && ray.y<0){
            float Fresnel=pow(1-saturate(dot(normal,-ray)),4);
            float ripple=noise(w.xz*float2(7,19)+eye.w*.82);
            scatter+=horizon.rgb*Fresnel*(.045+.16*ripple)*(1-f)*smoothstep(.65,.94,normal.y);
        }
        result=float4(scatter,f+shade);
    }else if(climate.z>.5){
        result=float4(skyRadiance(ray),1);
    }
    return result;
}
float4 pixel(Varyings i):SV_Target{
    int3 p=int3(i.pos.xy,0);
    float z=sceneZ.Load(p);
    float2 clip=i.uv*float2(2,-2)+float2(-1,1);
    float4 wp=mul(inverseVP,float4(clip,z,1));
    float3 w=wp.xyz/wp.w;
    float dist=length(w-eye.xyz);
    float3 ray=(w-eye.xyz)/max(.0001,dist);
    float4 base=atmosphere(i,z,w,ray,dist);
    // Reversed Z on D3D11. An empty or unbound layer reads as zero.
    float front=surfaceZ.Load(p);
    if(front>z){
        float4 layer=surface.Load(p);
        float4 hit=mul(inverseVP,float4(clip,front,1));
        float3 pos=hit.xyz/hit.w;
        float4 fog=mistAt(pos,length(pos-eye.xyz),ray,i.pos.xy);
        // Colour is already premultiplied. Fog only the layer's contribution.
        layer.rgb=layer.rgb*(1-fog.a)+fog.rgb*layer.a;
        return layer+base*(1-layer.a);
    }
    return base;
}
