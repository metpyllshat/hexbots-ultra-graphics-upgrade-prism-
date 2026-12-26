using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexPrism;
public partial class Plugin
{
    // Shadow-only meshes reuse the real crown silhouettes, with no new
    // scripts, physics objects or colour-pass geometry.
    void Canopy(Terrain terrain)
    {
        var data=terrain.terrainData;
        var prefabs=data.treePrototypes;
        var trees=data.treeInstances;
        if(trees.Length==0 || trees.Length>800)return;
        var root=new GameObject("Prism | Forest"){hideFlags=HideFlags.HideAndDontSave};
        root.transform.SetParent(terrain.transform,false);
        undo.Add(()=>{if(root){root.SetActive(false);Destroy(root);}});
        foreach(var item in trees)
        {
            var prefab=prefabs[item.prototypeIndex].prefab;
            if(!prefab)continue;
            var mf=prefab.GetComponentInChildren<MeshFilter>();
            if(!mf || !mf.sharedMesh || !mf.TryGetComponent<MeshRenderer>(out var source))continue;
            var go=new GameObject("Prism | Tree"){hideFlags=HideFlags.HideAndDontSave};
            var tr=go.transform;
            tr.SetParent(root.transform,false);
            tr.localPosition=Vector3.Scale(item.position,data.size);
            tr.localRotation=Quaternion.Euler(0,item.rotation*Mathf.Rad2Deg,0)*prefab.transform.rotation;
            tr.localScale=Vector3.Scale(prefab.transform.localScale,new Vector3(item.widthScale,item.heightScale,item.widthScale));
            go.AddComponent<MeshFilter>().sharedMesh=mf.sharedMesh;
            var caster=go.AddComponent<MeshRenderer>();
            caster.sharedMaterials=source.sharedMaterials;
            caster.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
            caster.receiveShadows=false;
        }
    }
    // The terrain graph does not sample the URP shadow atlas. Draw a soft,
    // stylized crown projection over the height field in one transparent batch.
    static Texture2D Crown()
    {
        const int n=256;
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,true){wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
        var pixels=new Color32[n*n];
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            float u=(x+.5f)/n*2-1, t=(y+.5f)/n*1.28f-.16f;
            float branch=Mathf.PerlinNoise(2+u*5,t*35)*.24f+Mathf.PerlinNoise(u*31+36,t*86)*.13f;
            float radius=Mathf.Clamp01((t-.09f)*12)*(1-t)*(.77f+branch);
            float local=Mathf.Abs(u);
            float canopy=Mathf.Clamp01((radius-local)*15)*Mathf.Clamp01((1-t)*28);
            float trunk=Mathf.Clamp01((.105f-local)*25)*Mathf.Clamp01(t*70+1)*Mathf.Clamp01((.35f-t)*12);
            float contact=Mathf.Clamp01(1-Mathf.Sqrt(u*u+t*t*14)*2.1f);
            float a=Mathf.Max(Mathf.Max(canopy*.72f,trunk*.8f),contact);
            pixels[y*n+x]=new Color32(8,14,27,(byte)(a*212));
        }
        tex.SetPixels32(pixels);tex.Apply(true,true);
        return tex;
    }
    Mesh grove;
    Vector3[] centres;
    Color32[] fade;
    int perTree;
    float nextFade;
    Vector3 previous;
    void FadeTrees(bool force=false)
    {
        if(!grove || !view || (!force && Time.unscaledTime<nextFade))return;
        nextFade=Time.unscaledTime+.12f;
        var pos=view.transform.position;
        if(!force && (pos-previous).sqrMagnitude<.0625f)return;
        previous=pos;
        float end=RenderSettings.fogEndDistance;
        for(int i=0;i<centres.Length;i++)
        {
            float distance=Vector3.Distance(pos,centres[i]);
            byte alpha=(byte)(228*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(6,end*.88f,distance))));
            var shade=new Color32(255,255,255,alpha);
            for(int j=i*perTree;j<(i+1)*perTree;j++)fade[j]=shade;
        }
        grove.colors32=fade;
    }
    void TreeShadows(Terrain terrain,Light light)
    {
        var data=terrain.terrainData;
        var trees=data.treeInstances;
        var shader=Shader.Find("Sprites/Default");
        if(!light || !shader || !shader.isSupported || trees.Length==0 || trees.Length>800)return;
        var prototypes=data.treePrototypes;
        var vertices=new List<Vector3>();
        var uv=new List<Vector2>();
        var triangles=new List<int>();
        var points=new List<Vector3>();
        Vector3 dir=light.transform.forward;
        var axis=new Vector3(dir.x,0,dir.z).normalized;
        var side=Vector3.Cross(Vector3.up,axis);
        float ratio=Mathf.Clamp(new Vector2(dir.x,dir.z).magnitude/Mathf.Max(.1f,-dir.y),.3f,2f);
        const int nx=9,ny=15;
        perTree=nx*ny;
        var origin=terrain.transform.position;
        foreach(var tree in trees)
        {
            var prefab=prototypes[tree.prototypeIndex].prefab;
            if(!prefab || tree.heightScale==0 || prefab.name=="deadtree")continue;
            var item=prefab.GetComponentInChildren<MeshFilter>();
            if(!item || !item.sharedMesh)continue;
            var bounds=item.sharedMesh.bounds;
            var root=Vector3.Scale(data.size,tree.position)+origin;
            float radius=bounds.extents.x*tree.widthScale;
            float length=bounds.size.y*tree.heightScale*ratio;
            points.Add(root+axis*(length*.4f));
            for(int y=0;y<ny;y++)
            for(int x=0;x<nx;x++)
            {
                float u=(float)x/(nx-1),v=(float)y/(ny-1);
                var p=root+axis*((v*1.28f-.16f)*length)+side*((2*u-1)*radius);
                p.y=terrain.SampleHeight(p)+origin.y+.022f;
                int k=vertices.Count;
                vertices.Add(p);uv.Add(new Vector2(u,v));
                if(x==0 || y==0)continue;
                triangles.Add(k-nx-1);triangles.Add(k-1);triangles.Add(k);
                triangles.Add(k-nx-1);triangles.Add(k);triangles.Add(k-nx);
            }
        }
        if(points.Count==0)return;
        var group=new GameObject("Prism | Canopy"){hideFlags=HideFlags.HideAndDontSave};
        var mask=Crown();
        var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave,mainTexture=mask,renderQueue=2950};
        var mesh=new Mesh{name="Prism Canopy",indexFormat=IndexFormat.UInt32};
        undo.Add(()=>{
            if(group){group.SetActive(false);Destroy(group);}
            if(mesh)Destroy(mesh);if(mask)Destroy(mask);if(mat)Destroy(mat);
            grove=null;centres=null;fade=null;
        });
        mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);
        grove=mesh;centres=points.ToArray();fade=new Color32[vertices.Count];FadeTrees(true);
        group.AddComponent<MeshFilter>().sharedMesh=mesh;
        var shadow=group.AddComponent<MeshRenderer>();
        shadow.sharedMaterial=mat;
        shadow.shadowCastingMode=ShadowCastingMode.Off;
        shadow.receiveShadows=false;
    }
}