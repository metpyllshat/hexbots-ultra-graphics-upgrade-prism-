using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace HexPrism;
[BepInPlugin("local.hexbots.prism","Hex Prism","2.0.1")]
[BepInProcess("HexBots.exe")]
public partial class Plugin : BaseUnityPlugin
{
    ConfigEntry<bool> active, surfaces, sky, filtering;
    ConfigEntry<int> mist,hour,precipitation,amount,coverage,scale, aa, shadows, occlusion, look, fog, sun, bloom, exposure, color, vignette;
    ConfigEntry<int> Number(string key,int value,int min,int max,string help) =>
        Config.Bind("Graphics",key,value,new ConfigDescription(help,new AcceptableValueRange<int>(min,max)));

    void Awake()
    {
        Config.SaveOnConfigSet=false;
        active=Config.Bind("Graphics","Enabled",true);
        surfaces=Config.Bind("Graphics","Surfaces",true);
        sky=Config.Bind("Graphics","Sky",true);
        filtering=Config.Bind("Graphics","Filtering",true);
        scale=Number("RenderScale",125,75,200,"Internal resolution (%)");
        aa=Number("AA",2,0,3,"Off / FXAA / SMAA / TAA");
        shadows=Number("Shadows",2,0,3,"Original / 2048 / 4096 / 8192");
        occlusion=Number("Occlusion",2,0,3,"SSAO off / fast / high / intense");
        look=Number("Look",1,0,3,"Natural / film / amber / arctic");
        mist=Number("Mist",1,0,2,"Off / atmospheric / dense");
        hour=Number("Hour",15,0,23,"Local solar hour");
        precipitation=Number("Weather",0,0,3,"Season / clear / rain / snow");
        amount=Number("Intensity",65,10,100,"Precipitation intensity");
        coverage=Number("Clouds",45,0,100,"Cloud coverage");
        fog=Number("Fog",130,80,200,"Outdoor fog distance (%)");
        sun=Number("Sun",100,0,150,"Outdoor relighting (%)");
        bloom=Number("Bloom",24,0,100,"Highlight diffusion");
        exposure=Number("Exposure",0,-15,15,"Exposure in tenths of an EV");
        color=Number("Colour",0,-50,50,"Saturation offset");
        vignette=Number("Vignette",15,0,45,"Vignette intensity (%)");
        Config.Save();
        Logger.LogInfo("Hex Prism ready | F4 settings | F3 compare");
    }

    readonly List<Action> undo=new();
    readonly Library library=new();
    UniversalRenderPipelineAsset pipeline;
    Scene scene;
    Camera view;
    int frames;
    float deadline, scanTime;
    bool dirty,failed;
    void Request(float wait=0)
    {
        dirty=true;
        deadline=Time.realtimeSinceStartup+wait;
    }
    void SceneChanged(Scene s,LoadSceneMode mode) => Request(.1f);
    void SceneRemoved(Scene s) => Request(.1f);
    void Update()
    {
        if (++frames==3)
        {
            SceneManager.sceneLoaded+=SceneChanged;
            SceneManager.sceneUnloaded+=SceneRemoved;
            Request();
        }
        if (frames<3) return;
        InputUpdate();
        if (dirty && Time.realtimeSinceStartup>=deadline)
        {
            dirty=false;
            Refresh();
        }
        if (!dirty && !failed && active.Value && Time.realtimeSinceStartup>=scanTime)
        {
            scanTime=Time.realtimeSinceStartup+.4f;
            if (scene!=SceneManager.GetActiveScene() || view!=Camera.main ||
                pipeline!=GraphicsSettings.currentRenderPipeline) Request();
        }
    }

    void Restore()
    {
        for(int i=undo.Count-1;i>=0;i--)
            try { undo[i](); } catch(Exception e){ Logger.LogWarning(e.Message); }
        undo.Clear();
    }
    void Refresh()
    {
        Restore();
        failed=false;
        if(!active.Value) return;
        try
        {
            scene=SceneManager.GetActiveScene();
            pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            view=Camera.main;
            if(!pipeline || !view) { Request(.3f); return; }
            Pipeline(pipeline);
            CameraSetup(view);
            if(scene.buildIndex>0 || scene.name.StartsWith("Level "))
            {
                Relight();
                library.Apply(surfaces.Value,filtering.Value,undo);
            }
            Logger.LogInfo($"{scene.name} | {view.name} | {scale.Value}% | {aa.Value} AA | {library.Count} custom maps loaded");
        }
        catch(Exception e)
        {
            failed=true;
            Restore();
            Logger.LogError(e);
        }
    }
    void OnDestroy()
    {
        SceneManager.sceneLoaded-=SceneChanged;
        SceneManager.sceneUnloaded-=SceneRemoved;
        Restore();
        library.Release();
        Close(); if(panel)Destroy(panel.gameObject);
    }
}

