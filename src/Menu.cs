using System.Collections.Generic;
using UnityEngine.UI;
using BepInEx.Configuration;
using UnityEngine;

namespace HexPrism;
public partial class Plugin
{
    bool open, visible;
    CursorLockMode savedLock;
    int tab;
    float frameTime;
    Canvas panel;
    Font face;
    RectTransform backdrop, words;
    readonly List<Image> boxes=new();
    readonly List<Text> labels=new();
    int boxIndex,textIndex;
    Vector2 mouse;
    bool click;
    static readonly Color dark=new(.046f,.067f,.101f,.985f), tile=new(.095f,.129f,.18f,1);
    static readonly Color muted=new(.62f,.715f,.8f), mint=new(.36f,.94f,.78f);
    void InputUpdate()
    {
        if(Input.GetKeyDown(KeyCode.F4))
        {
            if(open)Close();
            else
            {
                savedLock=Cursor.lockState;visible=Cursor.visible;
                open=true;
            }
        }
        if(Input.GetKeyDown(KeyCode.F3))
        {
            active.Value=!active.Value;
            Config.Save(); Request();
        }
        if(!open)return;
        frameTime=Mathf.Lerp(frameTime,Time.unscaledDeltaTime,.075f);
    }
    void LateUpdate()
    {
        FadeTrees();
        weather?.Tick(view);
        if(!open)return;
        Cursor.lockState=CursorLockMode.None;
        Cursor.visible=true;
        DrawMenu();
    }
    void Close()
    {
        if(!open)return;
        open=false;
        if(panel)panel.gameObject.SetActive(false);
        Cursor.lockState=savedLock;
        Cursor.visible=visible;
        Config.Save();
    }
    void Preset(int id)
    {
        active.Value=true;filtering.Value=true;sky.Value=true;surfaces.Value=true;
        aa.Value=2;
        scale.Value=id==0?100:id==1?125:150;
        shadows.Value=id==0?1:id==1?2:3;
        occlusion.Value=id==0?1:2;
        sun.Value=100;look.Value=1;
        color.Value=0;exposure.Value=0;bloom.Value=24;vignette.Value=15;
        Changed();
    }
    void Changed()
    {
        Config.Save();
        Request(.08f);
    }
    RectTransform Layer(string name)
    {
        var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(panel.transform,false);
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
        rect.offsetMin=rect.offsetMax=Vector2.zero;
        return rect;
    }
    void CreateMenu()
    {
        var root=new GameObject("Prism | Settings",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
        DontDestroyOnLoad(root);
        panel=root.GetComponent<Canvas>();
        panel.renderMode=RenderMode.ScreenSpaceOverlay;
        panel.sortingOrder=32760;
        face=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        backdrop=Layer("Background");words=Layer("Typography");
        boxes.Clear();labels.Clear();
    }
    T Element<T>(List<T> pool,RectTransform layer,int index,Rect r) where T:Graphic
    {
        if(index==pool.Count)
        {
            var go=new GameObject("Item",typeof(RectTransform));
            go.transform.SetParent(layer,false);
            var graphic=go.AddComponent<T>();
            var rt=graphic.rectTransform;
            rt.anchorMin=rt.anchorMax=rt.pivot=Vector2.up;
            graphic.raycastTarget=index==0 && layer==backdrop;
            pool.Add(graphic);
        }
        var node=pool[index];
        if(!node.gameObject.activeSelf)node.gameObject.SetActive(true);
        var rect=node.rectTransform;
        rect.anchoredPosition=new Vector2(r.x,-r.y);
        rect.sizeDelta=r.size;
        return node;
    }
    void Box(Rect r,Color c)
    {
        Element(boxes,backdrop,boxIndex++,r).color=c;
    }
    void Text(Rect r,string s,int size,Color col,bool center=false,bool bold=false)
    {
        var label=Element(labels,words,textIndex++,r);
        label.font=face;label.fontSize=size;label.color=col;
        label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
        label.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
        label.horizontalOverflow=HorizontalWrapMode.Overflow;
        label.verticalOverflow=VerticalWrapMode.Overflow;
        label.text=s;
    }
    bool Button(float x,float y,float w,float h,string caption,bool selected=false)
    {
        Rect r=new(x,y,w,h);
        bool hover=r.Contains(mouse);
        Box(r,selected?mint:hover?new Color(.18f,.25f,.32f):tile);
        Text(r,caption,15,selected?dark:Color.white,true,true);
        return click && hover;
    }
    float row;
    void Choice(string title, ConfigEntry<int> setting,params string[] names)
    {
        Text(new Rect(28,row,266,36),title,16,Color.white);
        float w=338f/names.Length;
        for(int i=0;i<names.Length;i++)
            if(Button(300+i*w,row,w-3,36,names[i],setting.Value==i)) {setting.Value=i;Changed();}
        row+=49;
    }
    void Toggle(string title,ConfigEntry<bool> setting)
    {
        Text(new Rect(28,row,410,36),title,16,Color.white);
        if(Button(471,row,164,36,setting.Value?"Включено":"Выключено",setting.Value))
        {setting.Value=!setting.Value; Changed();}
        row+=49;
    }
    void Range(string title,ConfigEntry<int> setting,int min,int max,int step,string suffix="")
    {
        Text(new Rect(28,row,266,36),title,16,Color.white);
        int n=setting.Value;
        if(Button(300,row,38,36,"–"))n-=step;
        if(Button(597,row,38,36,"+"))n+=step;
        if(n!=setting.Value){setting.Value=Mathf.Clamp(n,min,max);Changed();}
        Text(new Rect(340,row,255,32),setting.Value+suffix,16,mint,true,true);
        Box(new Rect(348,row+33,239,3),tile);
        Box(new Rect(348,row+33,239*Mathf.InverseLerp(min,max,setting.Value),3),mint);
        row+=49;
    }
    void DrawMenu()
    {
        if(!panel)CreateMenu();
        if(!panel.gameObject.activeSelf)panel.gameObject.SetActive(true);
        const float w=666,h=554;
        float z=Mathf.Min(Screen.width/(w+40),Screen.height/(h+24),Mathf.Max(1,Screen.height/960f));
        panel.scaleFactor=z;
        var offset=new Vector2(20,(Screen.height/z-h)*.5f);
        backdrop.anchoredPosition=words.anchoredPosition=new Vector2(offset.x,-offset.y);
        mouse=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/z-offset;
        click=Input.GetMouseButtonDown(0);
        boxIndex=textIndex=0;
        Box(new Rect(0,0,w,h),dark); Box(new Rect(0,0,w,4),mint);
        Text(new Rect(28,17,230,33),"HEX  /  PRISM",25,mint,false,true);
        int fps=Mathf.RoundToInt(1f/Mathf.Max(.001f,frameTime));
        Text(new Rect(28,51,360,21),$"ГРАФИКА     {Screen.width} × {Screen.height}     {fps} FPS",13,muted);
        if(Button(409,24,166,37,active.Value?"Мод включён":"Оригинал",active.Value))
        {active.Value=!active.Value;Changed();}
        if(Button(585,24,50,37,"F4")) Close();
        if(Button(28,88,148,38,"Качество",tab==0))tab=0;
        if(Button(181,88,148,38,"Освещение",tab==1))tab=1;
        if(Button(334,88,148,38,"Цвет",tab==2))tab=2;
        if(Button(487,88,148,38,"Погода",tab==3))tab=3;
        row=150;
        if(tab==0)
        {
            if(Button(28,row,199,36,"Баланс"))Preset(0);
            if(Button(232,row,199,36,"Ультра"))Preset(1);
            if(Button(436,row,199,36,"Максимум"))Preset(2);
            row+=49;
            Range("Масштаб рендера",scale,75,200,5,"%");
            Choice("Сглаживание",aa,"Нет","FXAA","SMAA","TAA");
            Toggle("Новые текстуры 2K и 4K",surfaces);
            Toggle("Анизотропная фильтрация 16×",filtering);
            Text(new Rect(28,row,610,35),$"Внутреннее разрешение при {scale.Value}%     {Screen.width*scale.Value/100} × {Screen.height*scale.Value/100}",15,muted);
        }
        else if(tab==1)
        {
            Choice("Карта теней",shadows,"Игра","2K","4K","8K");
            Choice("Затенение SSAO",occlusion,"Нет","Лёгкое","Полное","Сильное");
            Range("Солнечный свет",sun,0,150,10,"%");
            Range("Время суток",hour,0,23,1,":00");
            Toggle("Небо и облака",sky);
            Text(new Rect(28,row,600,32),"Время меняет свет, небо и направление теней на улице.",14,muted);
        }
        else if(tab==3)
        {
            Choice("Осадки",precipitation,"Сезон","Нет","Дождь","Снег");
            Range("Сила осадков",amount,10,100,5,"%");
            Range("Облачность",coverage,0,100,5,"%");
            Choice("Туман",mist,"Нет","Дымка","Густой");
            Range("Дальность тумана",fog,80,200,10,"%");
            Text(new Rect(28,row,620,35),mist.Value==0?"Без тумана могут быть видны края карты.":"Погода действует на улице. Туман Backrooms остаётся игровым.",14,muted);
        }
        else
        {
            Choice("Палитра",look,"Чистая","Кино","Янтарь","Север");
            Range("Экспозиция",exposure,-15,15,1," / 10 EV");
            Range("Насыщенность",color,-50,50,5);
            Range("Свечение",bloom,0,100,2,"%");
            Range("Виньетка",vignette,0,45,1,"%");
            Text(new Rect(28,row,600,32),"HDR и цветокоррекция применяются к изображению с камеры.",14,muted);
        }
        Box(new Rect(28,461,607,1),tile);
        string status=failed?"Ошибка применения. Подробности в журнале BepInEx.":!active.Value?"Оригинал. Нажмите F3, чтобы включить мод.":dirty?"Применяю настройки…":
            occlusion.Value>0 && !aoReady?"SSAO недоступно":"Настройки сохраняются автоматически";
        Text(new Rect(28,474,610,26),status,15,mint);
        Text(new Rect(28,504,610,27),"F3   Сравнить с оригиналом             F4   Закрыть меню",15,muted);
        for(int i=boxIndex;i<boxes.Count;i++)boxes[i].gameObject.SetActive(false);
        for(int i=textIndex;i<labels.Count;i++)labels[i].gameObject.SetActive(false);
    }
}