using System;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;

namespace HexPrism;
public partial class Plugin
{
    [DllImport("BepInEx/HexPrism/PrismSky.dll")]
    static extern IntPtr PrismEvent201();
    [DllImport("BepInEx/HexPrism/PrismSky.dll")]
    static extern int PrismStatus();

    sealed partial class AirPass : ScriptableRenderPass
    {
        internal readonly Plugin host;
        readonly object shadowPass;
        readonly FieldInfo matrices,spheres;
        readonly IntPtr callback;
        readonly float[] values=new float[128];
        int frames;
        class Inputs
        {
            public TextureHandle color,depth,atlas,layer,layerZ;
        }
        public AirPass(Plugin owner,ScriptableRenderer renderer,IntPtr ptr)
        {
            host=owner;callback=ptr;
            renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
            shadowPass=renderer.GetType().GetField("m_MainLightShadowCasterPass",fields)?.GetValue(renderer);
            matrices=shadowPass?.GetType().GetField("m_MainLightShadowMatrices",fields);
            spheres=shadowPass?.GetType().GetField("m_CascadeSplitDistances",fields);
        }
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer context)
        {
            var r=context.Get<UniversalResourceData>();
            if(!r.cameraDepthTexture.IsValid() || !r.activeColorTexture.IsValid())return;
            var layer=DrawSurfaces(graph,context,r);
            using var b=graph.AddUnsafePass<Inputs>("Prism atmosphere",out var data);
            data.color=r.activeColorTexture;
            data.depth=r.cameraDepthTexture;
            data.atlas=r.mainShadowsTexture;
            b.UseTexture(data.color,AccessFlags.ReadWrite);
            b.UseTexture(data.depth,AccessFlags.Read);
            data.layer=layer.color;
            data.layerZ=layer.depth;
            if(data.layer.IsValid()){
                b.UseTexture(data.layer,AccessFlags.Read);
                b.UseTexture(data.layerZ,AccessFlags.Read);
            }
            if(data.atlas.IsValid())b.UseTexture(data.atlas,AccessFlags.Read);
            b.AllowPassCulling(false);
            b.SetRenderFunc<Inputs>(Execute);
        }
        void Mat(int index,Matrix4x4 m){for(int j=0;j<16;j++)values[index+j]=m[j];}
        void Vec(int i,Vector4 v){for(int j=0;j<4;j++)values[i+j]=v[j];}
        void Execute(Inputs input,UnsafeGraphContext ctx)
        {
            var cam=host.view;
            if(!cam)return;
            RenderTexture color=input.color,depth=input.depth;
            Texture atlas=input.atlas.IsValid()?(Texture)input.atlas:null;
            if(!color || !depth)return;
            Mat(0,(GL.GetGPUProjectionMatrix(cam.projectionMatrix,true)*cam.worldToCameraMatrix).inverse);
            int cascades=0;
            if(atlas && atlas.width>8 && matrices?.GetValue(shadowPass) is Matrix4x4[] ms &&
               spheres?.GetValue(shadowPass) is Vector4[] sp && host.shadows.Value!=0)
            {
                cascades=Math.Min(Math.Min(ms.Length,sp.Length),host.pipeline.shadowCascadeCount);
                for(int i=0;i<cascades;i++){ Mat(16+i*16,ms[i]);Vec(80+i*4,sp[i]); }
            }
            var eye=cam.transform.position;
            Vec(96,new Vector4(eye.x,eye.y,eye.z,Time.time));
            var light=host.solar;
            var dir=light?-light.transform.forward:Vector3.up;
            Vec(100,new Vector4(dir.x,dir.y,dir.z,host.daylight));
            Vec(104,new Vector4(host.mistDistance,host.cloudiness,host.sky.Value?1:0,host.shadowOpacity));
            Vec(108,new Vector4(1f/color.width,1f/color.height,atlas?1f/atlas.width:0,cascades));
            Vec(112,host.horizon);Vec(116,host.zenith);Vec(120,host.sunlight);
            Vec(124,new Vector4(host.mist.Value,host.precipitation.Value,cam.farClipPlane,host.pipeline.shadowDistance));
            var c=color.GetNativeTexturePtr();
            var z=depth.GetNativeTexturePtr();
            var s=cascades>0?atlas.GetNativeTexturePtr():IntPtr.Zero;
            Texture layer=input.layer.IsValid()?(Texture)input.layer:null;
            Texture layerZ=input.layerZ.IsValid()?(Texture)input.layerZ:null;
            var buf=Marshal.AllocCoTaskMem(40+128*4);
            Marshal.WriteIntPtr(buf,0,c); Marshal.WriteIntPtr(buf,8,z);Marshal.WriteIntPtr(buf,16,s);
            Marshal.WriteIntPtr(buf,24,layer?layer.GetNativeTexturePtr():IntPtr.Zero);
            Marshal.WriteIntPtr(buf,32,layerZ?layerZ.GetNativeTexturePtr():IntPtr.Zero);
            Marshal.Copy(values,0,IntPtr.Add(buf,40),128);
            ctx.cmd.IssuePluginEventAndData(callback,1,buf);
            if(++frames==2)
                host.Logger.LogInfo($"PrismSky status {PrismStatus()} | {color.width} x {color.height}, depth {depth.depthStencilFormat}, shadow {atlas?.width}, cascades {cascades} [{values[80]},{values[81]},{values[82]},{values[83]}]");
        }
    }

    Light solar;
    float daylight,cloudiness,shadowOpacity,mistDistance;
    Color horizon,zenith,sunlight;
    bool InstallAir()
    {
        if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11 || IntPtr.Size!=8 ||
            !view.TryGetComponent<UniversalAdditionalCameraData>(out var d))return false;
        try
        {
            ScriptableRenderer attached=null;
            AirPass pass=null;
            var callback=PrismEvent201();
            bool layer=mist.Value!=0 && PrepareSurfaces();
            void Enqueue(ScriptableRenderContext ctx, Camera cam)
            {
                if(cam!=view || !d)return;
                
                var current=d.scriptableRenderer;
                if(current!=attached)
                {
                    attached=current;
                    pass=new AirPass(this,current,callback);
                    if(layer)pass.FindTransparentPass(current);
                }
                current.EnqueuePass(pass);
            }
            void End(ScriptableRenderContext ctx,Camera cam)
            {
                if(cam==view)pass?.RestoreQueue();
            }
            RenderPipelineManager.beginCameraRendering+=Enqueue;
            RenderPipelineManager.endCameraRendering+=End;
            undo.Add(()=>{
                RenderPipelineManager.beginCameraRendering-=Enqueue;
                RenderPipelineManager.endCameraRendering-=End;
                pass?.RestoreQueue();
            });
            return true;
        }
        catch(Exception e){Logger.LogWarning(e.Message);return false;}
    }
}
