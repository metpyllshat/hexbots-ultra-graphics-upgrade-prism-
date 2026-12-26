using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

namespace HexPrism;
internal sealed class Library
{
    readonly Dictionary<string,Texture2D> maps=new();
    public int Count => maps.Count;
    static string MapFor(string source) => source switch
    {
        "Concrete_Wall_008_basecolor" or "Concrete_Wall_011_basecolor" => "Cast",
        "Snow_003_COLOR" => "Frost",
        "Metal01_AlbedoTransparency" or "Metal_Painted_002_basecolor" => "Alloy",
        "Bricks_Terracotta_003_basecolor 1" => "Kiln",
        "ground_rock_baseColor_grayscale" or "ground_rock_baseColor_grayscale 1"
            or "ground_rock_baseColor_reddish" => "Shale",
        "BackroomsWallpaper" => "Damask",
        "ground_baseColor" => "Loam",
        "BackroomsCarpet" => "Pile",
        "Terrazzo_Tiles_001_basecolor" or "Terrazzo_Tiles_001_basecolor 1" => "Chips",
        _ => null
    };

    public Texture2D Load(string key)
    {
        if(maps.TryGetValue(key,out var t) && t) return t;
        int n=key=="Cast" || key=="Frost" ? 4096 : 2048;
        using var stream=typeof(Library).Assembly.GetManifestResourceStream(key+".bc1");
        if(stream==null) throw new FileNotFoundException(key);
        using var reader=new BinaryReader(stream);
        var bytes=reader.ReadBytes((int)stream.Length);
        t=new Texture2D(n,n,TextureFormat.DXT1,true,false)
        {
            name="Prism "+key, hideFlags=HideFlags.HideAndDontSave,
            filterMode=FilterMode.Trilinear, anisoLevel=16, wrapMode=TextureWrapMode.Repeat
        };
        t.LoadRawTextureData(bytes);
        t.Apply(false,true);
        maps[key]=t;
        return t;
    }

    public void Apply(bool swap,bool filter,List<Action> undo)
    {
        var seen=new HashSet<Texture>();
        void Enhance(Texture tex)
        {
            if(!filter || !(tex is Texture2D) || tex.mipmapCount<2 || !seen.Add(tex))return;
            int aniso=tex.anisoLevel;
            var mode=tex.filterMode;
            float bias=tex.mipMapBias;
            undo.Add(()=>{if(tex){tex.filterMode=mode;tex.anisoLevel=aniso;tex.mipMapBias=bias;}});
            tex.anisoLevel=16;
            tex.filterMode=FilterMode.Trilinear;
            tex.mipMapBias=Math.Min(-.32f,bias);
        }
        foreach(var m in Resources.FindObjectsOfTypeAll<Material>())
        {
            if(!m || !m.shader)continue;
            string shader=m.shader.name;
            if(shader=="Universal Render Pipeline/Lit" || shader=="Universal Render Pipeline/Simple Lit")
            {
                Enhance(m.mainTexture);
                continue;
            }
            if(!shader.StartsWith("Shader Graphs/") || !m.HasProperty("_Texture2D"))continue;
            var original=m.GetTexture("_Texture2D");
            if(!original)continue;
            var key=swap ? MapFor(original.name) : null;
            if(key==null){ Enhance(original); continue; }
            var replacement=Load(key);
            undo.Add(()=>{if(m && m.GetTexture("_Texture2D")==replacement)m.SetTexture("_Texture2D",original);});
            m.SetTexture("_Texture2D",replacement);
        }
        foreach(var t in Terrain.activeTerrains)
        {
            float error=t.heightmapPixelError, dist=t.basemapDistance;
            undo.Add(()=>{if(t){t.heightmapPixelError=error;t.basemapDistance=dist;}});
            t.heightmapPixelError=Math.Min(error,1.2f);
            t.basemapDistance=Math.Max(dist,180);
            foreach(var layer in t.terrainData.terrainLayers)
            {
                if(!layer || !layer.diffuseTexture) continue;
                var original=layer.diffuseTexture;
                var key=swap ? MapFor(original.name) : null;
                if(key==null){Enhance(original);continue;}
                var replacement=Load(key);
                undo.Add(()=>{if(layer && layer.diffuseTexture==replacement)layer.diffuseTexture=original;});
                layer.diffuseTexture=replacement;
            }
        }
    }
    public void Release()
    {
        foreach(var t in maps.Values) if(t) Object.Destroy(t);
        maps.Clear();
    }
}
