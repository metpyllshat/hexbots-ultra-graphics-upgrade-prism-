using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace HexPrism;
public partial class Plugin
{
    // Reserve the start of the transparent queue, keeping the relative order
    // of the original submeshes. An entrance mesh also contains opaque walls.
    const int firstSurface=2501, lastSurface=2508;
    bool PrepareSurfaces()
    {
        var materials=Resources.FindObjectsOfTypeAll<Material>();
        foreach(var m in materials)
            if(m && m.renderQueue>=firstSurface && m.renderQueue<=lastSurface)
                return false;
        bool found=false;
        foreach(var m in materials)
        {
            if(!m || !m.shader)continue;
            string shader=m.shader.name;
            // GreenFog is a separate sheet just above the radioactive lake.
            bool lakeFog=shader=="Universal Render Pipeline/Particles/Unlit" &&
                         m.name.StartsWith("GreenFog") && m.renderQueue==3010;
            bool surface=m.renderQueue>=2998 && m.renderQueue<=3004 && (shader switch {
                "Shader Graphs/River" or "Shader Graphs/DisgustingWater" or "Shader Graphs/GarbageWater"=>true,
                "Shader Graphs/Triplanar"=>m.name=="Ice",
                "Universal Render Pipeline/Lit"=>m.name.Contains("Glass"),
                _=>false
            });
            if(!surface && !lakeFog)continue;
            int original=m.rawRenderQueue;
            int queue=lakeFog?lastSurface:firstSurface+m.renderQueue-2998;
            undo.Add(()=>{if(m && m.renderQueue==queue)m.renderQueue=original;});
            m.renderQueue=queue;
            found=true;
        }
        return found;
    }

    sealed partial class AirPass
    {
        object transparentPass;
        FieldInfo filter;
        object saved;
        static readonly ShaderTagId[] forward={
            new("UniversalForward"),new("UniversalForwardOnly"),new("SRPDefaultUnlit")
        };
        class SurfaceInputs { public RendererListHandle list; }
        class DepthInputs { public TextureHandle src,dst; }

        internal void FindTransparentPass(ScriptableRenderer renderer)
        {
            transparentPass=renderer.GetType().GetField("m_RenderTransparentForwardPass",fields)?.GetValue(renderer);
            filter=transparentPass?.GetType().GetField("m_FilteringSettings",fields);
            if(filter==null)host.Logger.LogWarning("URP transparent pass unavailable");
        }
        internal void RestoreQueue()
        {
            if(saved==null)return;
            filter.SetValue(transparentPass,saved);
            saved=null;
        }
        (TextureHandle color,TextureHandle depth) DrawSurfaces(RenderGraph graph,ContextContainer context,UniversalResourceData r)
        {
            if(filter?.GetValue(transparentPass) is not FilteringSettings settings ||
               settings.renderQueueRange.lowerBound!=firstSurface)return default;
            var rendering=context.Get<UniversalRenderingData>();
            var desc=new RendererListDesc(forward,rendering.cullResults,host.view){
                rendererConfiguration=rendering.perObjectData,
                sortingCriteria=SortingCriteria.CommonTransparent,
                layerMask=settings.layerMask,
                renderingLayerMask=settings.renderingLayerMask,
                renderQueueRange=new RenderQueueRange(firstSurface,lastSurface),
                stateBlock=new RenderStateBlock(RenderStateMask.Depth){
                    depthState=new DepthState(true,CompareFunction.LessEqual)
                }
            };
            // Preserve the material's own blending. Only the private surface
            // depth is writable, leaving the game's depth and particles alone.
            var tex=graph.GetTextureDesc(r.activeColorTexture);
            tex.name="Prism surface colour";
            tex.format=GraphicsFormat.R16G16B16A16_SFloat;
            tex.clearBuffer=true;
            tex.clearColor=Color.clear;
            var color=graph.CreateTexture(tex);
            // Seed depth before blending, so a window in front of a wall
            // cannot pick up water on the other side of that wall.
            var z=graph.GetTextureDesc(r.cameraDepthTexture);
            bool copy=z.depthBufferBits!=DepthBits.None;
            if(!copy){z=tex;z.format=GraphicsFormat.D32_SFloat;}
            z.name="Prism surface depth";
            z.clearBuffer=!copy;
            var depth=graph.CreateTexture(z);
            if(copy)
            {
                using var b=graph.AddUnsafePass<DepthInputs>("Prism opaque depth",out var data);
                data.src=r.cameraDepthTexture;
                data.dst=depth;
                b.UseTexture(data.src,AccessFlags.Read);
                b.UseTexture(data.dst,AccessFlags.WriteAll);
                b.SetRenderFunc<DepthInputs>((input,ctx)=>ctx.cmd.CopyTexture(input.src,input.dst));
            }
            using(var b=graph.AddRasterRenderPass<SurfaceInputs>("Prism glass and water",out var data))
            {
                data.list=graph.CreateRendererList(desc);
                b.UseRendererList(data.list);
                b.SetRenderAttachment(color,0,AccessFlags.Write);
                b.SetRenderAttachmentDepth(depth,AccessFlags.ReadWrite);
                b.UseAllGlobalTextures(true);
                b.AllowPassCulling(false);
                b.SetRenderFunc<SurfaceInputs>((input,ctx)=>ctx.cmd.DrawRendererList(input.list));
            }
            // URP records its ordinary transparent list next. Exclude only
            // our range for this camera and restore its filter at camera end.
            saved=settings;
            settings.renderQueueRange=new RenderQueueRange(lastSurface+1,settings.renderQueueRange.upperBound);
            filter.SetValue(transparentPass,settings);
            return (color,depth);
        }
    }
}
