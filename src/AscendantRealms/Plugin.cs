using Lunaris;
using UnityEngine;
using AscendantRealms;
using System.Linq;

[LunarisPlugin("AscendantRealms", "0.2.2", "Abewlb44", "Celestial constellation atlas")]
public class AscendantRealmsPlugin : LunarisPlugin
{
    private AscensionProgress progress;
    private bool open;
    private int selected;
    private string status = "";
    private GUIStyle title, label, small, star;
    private Texture2D glow;
    private readonly Color gold = new Color(.78f,.65f,.38f);
    private readonly Color[] colors = {new Color(.55f,.83f,.48f),new Color(.48f,.74f,1f),new Color(1f,.77f,.38f),new Color(.83f,.56f,.95f)};
    private readonly string[] trees = {"Worldroot","Stormcaller","Wildheart","Thornweaver"};
    private readonly Vector2[] positions = {
        new Vector2(.16f,.39f),new Vector2(.10f,.22f),new Vector2(.30f,.13f),
        new Vector2(.56f,.13f),new Vector2(.76f,.24f),new Vector2(.61f,.38f),
        new Vector2(.16f,.65f),new Vector2(.34f,.78f),new Vector2(.22f,.90f),
        new Vector2(.65f,.64f),new Vector2(.86f,.73f),new Vector2(.70f,.90f)
    };
    void Awake() {
        progress=new AscensionProgress(); progress.GrantPoints(20);
        Debug.Log("[AscendantRealms] v0.2.2 celestial atlas initialized");
    }
    void Update() { if(Input.GetKeyDown(KeyCode.F8)) open=!open; }
    void OnDestroy() { if(glow!=null) Destroy(glow); }
    void Fill(Rect r,Color c) { var old=GUI.color; GUI.color=c; GUI.DrawTexture(r,Texture2D.whiteTexture); GUI.color=old; }
    void Line(Vector2 a,Vector2 b,Color c,float thickness) {
        var old=GUI.matrix; var d=b-a;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);
        Fill(new Rect(a.x,a.y-thickness/2,d.magnitude,thickness),c);
        GUI.matrix=old;
    }
    void Init() {
        title=new GUIStyle(GUI.skin.label){fontSize=22,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};
        title.normal.textColor=gold;
        label=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true};
        small=new GUIStyle(GUI.skin.label){fontSize=11,alignment=TextAnchor.MiddleCenter};
        star=new GUIStyle(GUI.skin.label){fontSize=24,alignment=TextAnchor.MiddleCenter};
        glow=new Texture2D(64,64,TextureFormat.RGBA32,false);
        for(int y=0;y<64;y++) for(int x=0;x<64;x++) {
            float d=Vector2.Distance(new Vector2(x,y),new Vector2(31.5f,31.5f))/32;
            glow.SetPixel(x,y,new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-d),2)));
        }
        glow.Apply();
    }
    void Text(Rect r,string s,GUIStyle style,Color c) {
        var old=GUI.contentColor; GUI.contentColor=c; GUI.Label(r,s,style); GUI.contentColor=old;
    }
    void OnGUI() {
        if(!open || progress==null) return;
        if(title==null) Init();
        float scale=Mathf.Min(1f,Mathf.Min((Screen.width-16)/920f,(Screen.height-16)/620f));
        var oldMatrix=GUI.matrix;
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-920*scale)/2,(Screen.height-620*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));
        try { DrawAtlas(); } finally { GUI.matrix=oldMatrix; }
    }
    void DrawAtlas() {
        Fill(new Rect(0,0,920,620),gold);
        Fill(new Rect(2,2,916,616),new Color(.075f,.07f,.065f));
        GUI.Label(new Rect(0,8,920,32),"ASCENDANT REALMS",title);
        if(GUI.Button(new Rect(872,10,32,28),"X")) open=false;
        Text(new Rect(16,43,880,24),"DRUID ASCENSION   |   "+progress.AvailablePoints+" / "+progress.EarnedPoints+" points available",label,gold);
        Rect sky=new Rect(16,76,650,484);
        Fill(sky,gold); Fill(new Rect(18,78,646,480),new Color(.025f,.045f,.085f));
        var rng=new System.Random(550);
        for(int i=0;i<180;i++) {
            float x=sky.x+5+(float)rng.NextDouble()*(sky.width-10),y=sky.y+5+(float)rng.NextDouble()*(sky.height-10);
            float a=.15f+(float)rng.NextDouble()*.45f;
            Fill(new Rect(x,y,i%9==0?2:1,i%9==0?2:1),new Color(.75f,.82f,1,a));
        }
        var nodes=Constellations.Talents.ToArray();
        var points=positions.Select(p=>new Vector2(sky.x+p.x*sky.width,sky.y+p.y*sky.height)).ToArray();
        for(int i=0;i<nodes.Length;i++) {
            if(i%3==0) continue;
            bool unlocked=progress.Rank(nodes[i-1].Id)>=3;
            Color c=colors[i/3]; c.a=unlocked?.9f:.24f;
            Line(points[i-1],points[i],c,unlocked?2:1);
        }
        Text(new Rect(35,83,180,22),"WORLDROOT",small,colors[0]);
        Text(new Rect(420,83,200,22),"STORMCALLER",small,colors[1]);
        Text(new Rect(35,324,180,22),"WILDHEART",small,colors[2]);
        Text(new Rect(420,324,200,22),"THORNWEAVER",small,colors[3]);
        for(int i=0;i<nodes.Length;i++) {
            var p=points[i]; int rank=progress.Rank(nodes[i].Id);
            bool unlocked=i%3==0||progress.Rank(nodes[i-1].Id)>=3;
            Color c=unlocked?colors[i/3]:new Color(.4f,.43f,.5f);
            var old=GUI.color; GUI.color=new Color(c.r,c.g,c.b,rank>0?.95f:.42f);
            GUI.DrawTexture(new Rect(p.x-27,p.y-27,54,54),glow); GUI.color=old;
            Text(new Rect(p.x-20,p.y-20,40,40),"✦",star,c);
            if(i==selected) { Fill(new Rect(p.x-15,p.y+18,30,2),gold); }
            if(GUI.Button(new Rect(p.x-21,p.y-21,42,42),GUIContent.none,GUIStyle.none)) selected=i;
            Text(new Rect(p.x-58,p.y+22,116,17),nodes[i].Name,small,c);
            Text(new Rect(p.x-30,p.y+39,60,15),rank+"/5",small,c);
        }
        var t=nodes[selected]; int current=progress.Rank(t.Id);
        bool can=t.Requires==null||progress.Rank(t.Requires)>=3;
        Fill(new Rect(678,76,226,484),new Color(.15f,.13f,.10f));
        Text(new Rect(690,90,202,26),t.Tree,label,colors[selected/3]);
        Text(new Rect(690,125,202,48),t.Name,label,gold);
        Text(new Rect(690,180,202,68),t.Effect,label,Color.white);
        Text(new Rect(690,250,202,25),"Rank "+current+" / "+t.MaxRank,label,Color.white);
        for(int i=0;i<5;i++) Fill(new Rect(690+i*39,282,33,7),i<current?colors[selected/3]:new Color(.3f,.27f,.22f));
        Text(new Rect(690,305,202,60),can?"Available when points remain":"Requires 3 ranks in "+nodes[selected-1].Name,label,can?gold:Color.gray);
        bool enabled=GUI.enabled; GUI.enabled=can&&current<t.MaxRank&&progress.AvailablePoints>0;
        if(GUI.Button(new Rect(690,380,202,34),"Invest one point")) progress.TryAllocate(t.Id,out status);
        GUI.enabled=enabled;
        Text(new Rect(690,425,202,60),status,label,gold);
        if(GUI.Button(new Rect(690,508,202,32),"Reset preview talents")) {progress.Reset();status="Points refunded";}
        Text(new Rect(16,570,888,35),"F8 to close | Preview only: temporary points, no combat effects or saved progress.",label,gold);
    }
}
