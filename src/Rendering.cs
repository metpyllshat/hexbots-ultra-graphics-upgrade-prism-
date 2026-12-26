using System;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace HexPrism;
public partial class Plugin
{
    // URP 17 exposes these build-time switches as read-only properties.
    const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    void SetFlag(object obj,string key,bool enabled)
    {
        var f=obj.GetType().GetField(key,fields);
        if(f==null) {Logger.LogWarning("Missing URP field "+key);return;}
        object saved=f.GetValue(obj);
        undo.Add(()=>f.SetValue(obj,saved));
        f.SetValue(obj,enabled);
    }
    void Pipeline(UniversalRenderPipelineAsset u)
    {
        var hdr=u.supportsHDR; var msaa=u.msaaSampleCount;
        var rs=u.renderScale; var mode=u.colorGradingMode;
        var lut=u.colorGradingLutSize; var aniso=QualitySettings.anisotropicFiltering;
        var lod=QualitySettings.lodBias; var mapsize=u.mainLightShadowmapResolution;
        var extra=u.additionalLightsShadowmapResolution;
        var cascades=u.shadowCascadeCount; var distance=u.shadowDistance;
        var count=u.maxAdditionalLightsCount;
        var normal=u.shadowNormalBias; var depth=u.shadowDepthBias;
        undo.Add(()=>{
            QualitySettings.anisotropicFiltering=aniso; QualitySettings.lodBias=lod;
            if(!u)return;
            u.supportsHDR=hdr;u.msaaSampleCount=msaa;u.renderScale=rs;
            u.colorGradingMode=mode; u.colorGradingLutSize=lut;
            u.mainLightShadowmapResolution=mapsize; u.additionalLightsShadowmapResolution=extra;
            u.shadowDistance=distance; u.shadowCascadeCount=cascades;
            u.shadowNormalBias=normal; u.shadowDepthBias=depth;
            u.maxAdditionalLightsCount=count;
        });
        u.supportsHDR=true;u.msaaSampleCount=1;u.renderScale=scale.Value/100f;
        u.colorGradingMode=ColorGradingMode.HighDynamicRange;u.colorGradingLutSize=32;
        QualitySettings.lodBias=Math.Max(lod,2.5f);
        if(filtering.Value)QualitySettings.anisotropicFiltering=AnisotropicFiltering.ForceEnable;
        u.maxAdditionalLightsCount=8;
        if(shadows.Value==0)return;
        SetFlag(u,"m_MainLightShadowsSupported",true);
        SetFlag(u,"m_AdditionalLightShadowsSupported",true);
        SetFlag(u,"m_SoftShadowsSupported",true);
        u.mainLightShadowmapResolution=1024<<shadows.Value;
        u.additionalLightsShadowmapResolution=shadows.Value==3?4096:2048;
        u.shadowDistance=shadows.Value==1?55:90;
        u.shadowCascadeCount=shadows.Value==1?2:4;
        u.shadowNormalBias=.45f;u.shadowDepthBias=.7f;
    }

    bool aoReady;
    void AmbientOcclusion(ScriptableRenderer renderer)
    {
        aoReady=false;
        if(occlusion.Value==0)return;
        var type=typeof(UniversalRenderPipelineAsset).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
        var list=typeof(ScriptableRenderer).GetProperty("rendererFeatures",fields)?.GetValue(renderer) as List<ScriptableRendererFeature>;
        var shader=Shader.Find("Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion");
        if(!shader||!shader.isSupported||list==null||type==null){Logger.LogWarning("SSAO unavailable");return;}
        if(list.Exists(f=>f && f.GetType()==type && f.isActive)){aoReady=true;return;}
        var feature=(ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
        feature.name="Prism Occlusion";
        undo.Add(()=>{list.Remove(feature);if(feature){feature.Dispose();Destroy(feature);}});
        var settings=type.GetField("m_Settings",fields).GetValue(feature);
        void Set(string name,object value)
        {
            var f=settings.GetType().GetField(name,fields);
            f.SetValue(settings,f.FieldType.IsEnum?Enum.Parse(f.FieldType,(string)value):value);
        }
        Set("AOMethod","InterleavedGradient");Set("Source","Depth");Set("NormalSamples","High");
        Set("AfterOpaque",true);Set("Downsample",occlusion.Value==1);
        Set("Samples",occlusion.Value==1?"Medium":"High"); Set("BlurQuality","High");
        Set("Radius",.52f); Set("Falloff",65f); Set("Intensity",occlusion.Value==3?2.6f:1.2f);
        feature.Create();feature.SetActive(true);
        list.Add(feature);
        aoReady=true;
    }

    void CameraSetup(Camera cam)
    {
        if(!cam.TryGetComponent<UniversalAdditionalCameraData>(out var d))return;
        bool hdr=cam.allowHDR,post=d.renderPostProcessing,shadow=d.renderShadows,dither=d.dithering;
        var method=d.antialiasing;var quality=d.antialiasingQuality;
        var mask=d.volumeLayerMask;
        undo.Add(()=>{
            if(cam)cam.allowHDR=hdr;
            if(!d)return;
            d.renderPostProcessing=post;d.renderShadows=shadow;d.dithering=dither;
            d.antialiasing=method;d.antialiasingQuality=quality;d.volumeLayerMask=mask;
        });
        cam.allowHDR=true;d.renderPostProcessing=true; d.dithering=true;
        if(shadows.Value>0)d.renderShadows=true;
        d.antialiasing=aa.Value switch{
            1=>AntialiasingMode.FastApproximateAntialiasing,
            2=>AntialiasingMode.SubpixelMorphologicalAntiAliasing,
            3=>AntialiasingMode.TemporalAntiAliasing,
            _=>AntialiasingMode.None
        };
        d.antialiasingQuality=AntialiasingQuality.High;
        d.volumeLayerMask=mask.value | 1<<10;
        Grade();
        AmbientOcclusion(d.scriptableRenderer);
    }

    void Grade()
    {
        var go=new GameObject("Prism | Colour"){hideFlags=HideFlags.HideAndDontSave,layer=10};
        DontDestroyOnLoad(go);
        var p=ScriptableObject.CreateInstance<VolumeProfile>();
        var v=go.AddComponent<Volume>();v.isGlobal=true;v.priority=100;v.sharedProfile=p;
        undo.Add(()=>{
            if(v)v.enabled=false;
            if(go)Destroy(go);
            if(p){foreach(var item in p.components)if(item)Destroy(item);Destroy(p);}
        });
        bool film=look.Value!=0;
        var c=p.Add<ColorAdjustments>();
        c.colorFilter.Override(Color.white);
        c.contrast.Override(film?5:0); c.postExposure.Override(exposure.Value*.1f+(scene.buildIndex==2?-.04f:scene.buildIndex==3?.25f:scene.buildIndex==1?-.29f:-.09f));
        c.saturation.Override(color.Value+(film?8:0));
        var wb=p.Add<WhiteBalance>();
        wb.temperature.Override(look.Value switch{2=>23,3=>-18,_=>0});
        wb.tint.Override(3);
        var l=p.Add<LiftGammaGain>();
        l.lift.Override(new Vector4(1,1,1,scene.buildIndex>=2?.006f:.004f));l.gamma.Override(new Vector4(1,1,1,scene.buildIndex>=2?.16f:.148f));l.gain.Override(new Vector4(1,1,1,0));
        var split=p.Add<ShadowsMidtonesHighlights>();
        split.shadows.Override(film?new Vector4(.965f,.985f,1,.002f):new Vector4(1,1,1,0));
        split.midtones.Override(new Vector4(1,1,1,0));
        split.highlights.Override(film?new Vector4(1,.978f,.93f,0):new Vector4(1,1,1,0));
        p.Add<Tonemapping>().mode.Override(look.Value==2?TonemappingMode.ACES:TonemappingMode.Neutral);
        var b=p.Add<Bloom>();
        b.intensity.Override(bloom.Value*.01f);b.threshold.Override(1.12f);
        b.scatter.Override(.63f);b.clamp.Override(5f);b.highQualityFiltering.Override(true);
        var edge=p.Add<Vignette>();edge.intensity.Override(vignette.Value*.01f);edge.smoothness.Override(.42f);
    }

    void Relight()
    {
        var current=scene;
        bool outdoors=RenderSettings.ambientMode==AmbientMode.Trilight;
        Light key=null;
        foreach(var l in FindObjectsByType<Light>())
        {
            if(!l.enabled || !l.gameObject.activeInHierarchy)continue;
            var sh=l.shadows;float strength=l.shadowStrength, intensity=l.intensity;
            var tint=l.color;
            if(l.type==LightType.Directional)
            {
                if(outdoors && !key)key=l;
            }
            else if(l.type!=LightType.Spot || l.intensity<5 || outdoors)continue;
            undo.Add(()=>{if(l){l.shadows=sh;l.shadowStrength=strength;l.color=tint;l.intensity=intensity;}});
            if(shadows.Value>0)
            {
                l.shadows=LightShadows.Soft;
                l.shadowStrength=scene.buildIndex==1?.9f:.56f;
            }
        }
        if(!outdoors)return;
        foreach(var t in Terrain.activeTerrains)
        {

            var mat=t.materialTemplate;
            if(!mat || !mat.HasProperty("_SnowTexture") || !surfaces.Value)continue;
            var original=mat.GetTexture("_SnowTexture");
            if(!original || original.name!="Snow_003_COLOR")continue;
            var frost=library.Load("Frost");
            undo.Add(()=>{if(mat && mat.GetTexture("_SnowTexture")==frost)mat.SetTexture("_SnowTexture",original);});
            mat.SetTexture("_SnowTexture",frost);
        }
        EnvironmentSetup(key);
        WeatherSetup();
    }

    void EnvironmentSetup(Light key)
    {
        var current=scene;
        solar=key;
        var cam=view;
        float oldFar=cam.farClipPlane;
        var oldClear=cam.clearFlags;var oldBG=cam.backgroundColor;
        var top=RenderSettings.ambientSkyColor;var eq=RenderSettings.ambientEquatorColor;
        var bottom=RenderSettings.ambientGroundColor;var haze=RenderSettings.fogColor;
        float start=RenderSettings.fogStartDistance,end=RenderSettings.fogEndDistance;
        var originalSun=RenderSettings.sun;
        var originalFog=RenderSettings.fog;
        var rotation=key?key.transform.rotation:Quaternion.identity;
        undo.Add(()=>{
            if(key)key.transform.rotation=rotation;
            if(cam){cam.farClipPlane=oldFar;cam.clearFlags=oldClear;cam.backgroundColor=oldBG;}
            if(current!=SceneManager.GetActiveScene())return;
            RenderSettings.ambientSkyColor=top;RenderSettings.ambientEquatorColor=eq;
            RenderSettings.ambientGroundColor=bottom;RenderSettings.fogColor=haze;
            RenderSettings.fogStartDistance=start;RenderSettings.fogEndDistance=end;
            RenderSettings.fog=originalFog;RenderSettings.sun=originalSun;
        });
        float angle=(hour.Value-6)*Mathf.PI/12f;
        float altitude=Mathf.Sin(angle);
        daylight=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.23f,.28f,altitude));
        float twilight=1-Mathf.SmoothStep(0,1,Mathf.Abs(altitude)*2.05f);
        bool rain=precipitation.Value==2, snow=precipitation.Value==3;
        cloudiness=Mathf.Max(coverage.Value*.01f,rain?.88f:snow?.73f:0);
        float overcast=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.52f,1,cloudiness));
        float orange=twilight*(1-overcast*.8f);
        horizon=Color.Lerp(new Color(.17f,.225f,.32f),new Color(.535f,.642f,.734f),daylight);
        horizon=Color.Lerp(horizon,new Color(.8f,.535f,.407f),orange*.77f);
        horizon=Color.Lerp(horizon,new Color(.25f,.32f,.39f),overcast*daylight*.93f);
        zenith=Color.Lerp(new Color(.036f,.079f,.159f),new Color(.093f,.24f,.45f),daylight);
        zenith=Color.Lerp(zenith,horizon*.49f,overcast*.85f);
        sunlight=Color.Lerp(new Color(.57f,.72f,1),new Color(1,.922f,.815f),daylight);
        sunlight=Color.Lerp(sunlight,new Color(1,.688f,.421f),orange);
        shadowOpacity=Mathf.Lerp(.27f,.445f,daylight)*(1-.68f*overcast)*Mathf.Clamp01(sun.Value*.01f);
        mistDistance=Mathf.Min(114,fog.Value*.48f)*(mist.Value==2?.63f:1)*(rain?.83f:snow?.75f:1);
        cam.farClipPlane=Mathf.Max(oldFar,mist.Value==0?500:Mathf.Max(145,mistDistance*1.38f));
        if(key)
        {
            float elevation=12+Mathf.Abs(altitude)*47;
            float azimuth=360-((hour.Value+5)%12-5)*14;
            key.transform.rotation=Quaternion.Euler(elevation,azimuth,0);
            key.color=sunlight;
            key.intensity=Mathf.Lerp(.385f,.84f,daylight)*(1-overcast*.48f)*sun.Value*.01f;
            if(shadows.Value!=0)key.shadowStrength=.51f;
            RenderSettings.sun=key;
        }
        float a=Mathf.Lerp(.715f,1.05f,daylight)*(1-overcast*.15f);
        RenderSettings.ambientSkyColor=Color.Lerp(new Color(.68f,.78f,.94f),new Color(.97f,.76f,.725f),orange*.46f)*a;
        RenderSettings.ambientEquatorColor=Color.Lerp(new Color(.67f,.71f,.79f),new Color(.8f,.61f,.54f),orange*.52f)*a;
        RenderSettings.ambientGroundColor=new Color(.43f,.42f,.42f)*a;
        bool custom=InstallAir();
        RenderSettings.fogColor=horizon.gamma;
        RenderSettings.fogStartDistance=custom?mistDistance*.86f:2;
        RenderSettings.fogEndDistance=custom?mistDistance*1.5f:mistDistance;
        RenderSettings.fog=mist.Value!=0 && !custom;
        if(sky.Value || mist.Value!=0)
        {
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=horizon.gamma;
        }
        if(shadows.Value!=0)
        {
            foreach(var t in Terrain.activeTerrains)
            {
                if(custom)Canopy(t);
                else TreeShadows(t,key);
            }
            foreach(var mr in FindObjectsByType<MeshRenderer>())
            {
                if(!mr.enabled || mr.shadowCastingMode!=ShadowCastingMode.Off)continue;
                var mat=mr.sharedMaterial;
                if(!mat || mat.renderQueue>2500 || mat.FindPass("ShadowCaster")<0)continue;
                var box=mr.bounds.size;
                if(box.sqrMagnitude<.03f || box.sqrMagnitude>30000)continue;
                mr.shadowCastingMode=ShadowCastingMode.On;
                undo.Add(()=>{if(mr)mr.shadowCastingMode=ShadowCastingMode.Off;});
            }
        }
    }
}