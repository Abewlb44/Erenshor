using Lunaris;
using UnityEngine;
using AscendantRealms;
[LunarisPlugin("AscendantRealms","0.3.2","Abewlb44","Grand Atlas preview")]
public class AscendantRealmsPlugin:LunarisPlugin {
 GrandAtlas atlas; bool open; int branch=-1,node=0; float zoom=1; Vector2 pan; string status=""; GUIStyle title,small,detail; Texture2D orb; Texture2D[] emblems;
 Color gold=new Color(.83f,.69f,.42f);
 void Awake(){atlas=new GrandAtlas();Debug.Log("[AscendantRealms] 0.3.2 Grand Atlas preview");}
 void Update(){if(Input.GetKeyDown(KeyCode.F8))open=!open;}
 void Fill(Rect r,Color c){var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
 void Line(Vector2 a,Vector2 b,Color c){if(Event.current.type!=EventType.Repaint)return;int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/1.5f));for(int j=0;j<=steps;j++){var p=Vector2.Lerp(a,b,j/(float)steps);Fill(new Rect(p.x-1,p.y-1,2,2),c);}}
 Color Tint(int b)=>Color.HSVToRGB((b/20f+.28f)%1f,.48f,.95f);
 void Text(Rect r,string s,GUIStyle st,Color c){var old=GUI.contentColor;GUI.contentColor=c;GUI.Label(r,s,st);GUI.contentColor=old;}
 void OnGUI(){if(!open||atlas==null)return;
 if(title==null){title=new GUIStyle(GUI.skin.label){fontSize=22,alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};small=new GUIStyle(GUI.skin.label){fontSize=11,alignment=TextAnchor.MiddleCenter};detail=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true};}
 float scale=Mathf.Min(1f,Mathf.Min((Screen.width-32)/1000f,(Screen.height-32)/680f));var m=GUI.matrix;GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1000*scale)/2,(Screen.height-680*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));try{Draw();}finally{GUI.matrix=m;}}
 void OnDestroy(){if(orb!=null)Destroy(orb);if(emblems!=null)foreach(var t in emblems)if(t!=null)Destroy(t);}
 static readonly string[][] Glyphs={new string[]{"0,-.8 0,.8","0,.2 -.65,-.35 -.8,-.65 -.3,-.55 0,.2 .65,-.35 .8,-.65 .3,-.55 0,.2"},new string[]{".2,-.85 -.55,.1 -.05,.1 -.25,.85 .65,-.2 .1,-.2 .2,-.85"},new string[]{"-.6,.55 -.75,.2 -.35,-.1 .35,-.1 .75,.2 .6,.55 0,.8 -.6,.55","-.65,-.25 -.75,-.7 -.35,-.7 -.25,-.25",".25,-.25 .35,-.7 .75,-.7 .65,-.25"},new string[]{"-.7,.7 .65,-.7","-.35,.35 -.75,-.15 -.1,-.05",".1,-.1 -.05,-.65 .5,-.4"},new string[]{".35,-.8 -.25,-.65 -.65,-.15 -.55,.45 0,.8 .55,.55 .75,.15 .2,.35 -.1,.05 -.1,-.35 .35,-.8"},new string[]{"-.65,0 -.45,-.45 0,-.65 .45,-.45 .65,0 .45,.45 0,.65 -.45,.45 -.65,0","0,-.95 0,-.7","0,.7 0,.95","-.95,0 -.7,0",".7,0 .95,0"},new string[]{"-.7,-.65 .7,-.65 .6,.2 0,.85 -.6,.2 -.7,-.65","0,-.5 0,.5"},new string[]{"0,-.8 -.55,-.4 -.55,.2 -.8,.7 -.3,.45 0,.8 .3,.45 .8,.7 .55,.2 .55,-.4 0,-.8"},new string[]{"0,-.9 .2,-.2 .9,0 .2,.2 0,.9 -.2,.2 -.9,0 -.2,-.2 0,-.9"},new string[]{"-.8,-.75 -.45,-.2 -.1,-.65 .1,-.65 .45,-.2 .8,-.75 .55,.45 0,.85 -.55,.45 -.8,-.75"},new string[]{"-.7,0 -.5,-.5 0,-.7 .5,-.5 .7,0 .5,.5 0,.7 -.5,.5 -.7,0","-.45,-.5 .45,.5"},new string[]{"0,.85 0,-.65","-.75,.2 0,-.25 .75,.2","-.55,-.25 0,-.85 .55,-.25"},new string[]{"0,-.85 0,.85","-.75,-.43 .75,.43","-.75,.43 .75,-.43","-.2,-.6 0,-.4 .2,-.6"},new string[]{"0,-.85 -.65,.15 -.5,.65 0,.85 .5,.65 .65,.15 0,-.85"},new string[]{"-.9,.7 -.3,-.6 .1,.05 .45,-.75 .9,.7 -.9,.7"},new string[]{"-.85,0 -.4,-.45 0,-.6 .4,-.45 .85,0 .4,.45 0,.6 -.4,.45 -.85,0","0,-.35 .3,0 0,.35 -.3,0 0,-.35"},new string[]{"0,.8 -.15,.2 -.85,-.6 -.35,-.35 0,-.75 .35,-.35 .85,-.6 .15,.2 0,.8"},new string[]{"-.6,.8 .45,.5 .6,.1 -.5,-.1 -.6,-.5 .4,-.8 .7,-.55"},new string[]{"-.75,-.6 .75,-.6 .75,.55 .35,.85 -.35,.85 -.75,.55 -.75,-.6","-.4,-.2 .4,-.2"},new string[]{"-.8,-.5 -.4,.1 0,-.85 .4,.1 .8,-.5 .65,.65 -.65,.65 -.8,-.5"}};
 void Emblem(Vector2 p,float size,int b,Color c,int tier){
 if(emblems==null)emblems=new Texture2D[20];
 if(emblems[b]==null){var t=new Texture2D(64,64,TextureFormat.RGBA32,false);var pixels=new Color[4096];foreach(var path in Glyphs[b]){var pairs=path.Split(' ');Vector2 prev=Vector2.zero;bool first=true;foreach(var pair in pairs){var xy=pair.Split(',');var v=new Vector2(float.Parse(xy[0],System.Globalization.CultureInfo.InvariantCulture),float.Parse(xy[1],System.Globalization.CultureInfo.InvariantCulture))*27+new Vector2(32,32);if(!first){int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(prev,v)*2));for(int j=0;j<=steps;j++){var q=Vector2.Lerp(prev,v,j/(float)steps);for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++){int x=Mathf.RoundToInt(q.x)+dx,y=63-Mathf.RoundToInt(q.y)+dy;if(x>=0&&x<64&&y>=0&&y<64&&dx*dx+dy*dy<=5)pixels[y*64+x]=Color.white;}}}prev=v;first=false;}}t.SetPixels(pixels);t.Apply();emblems[b]=t;}
 var old=GUI.color;GUI.color=c;float d=size*.68f;GUI.DrawTexture(new Rect(p.x-d/2,p.y-d/2,d,d),emblems[b]);GUI.color=old;
 if(tier==2){Fill(new Rect(p.x-2,p.y-size*.43f,4,4),gold);Fill(new Rect(p.x-2,p.y+size*.43f-4,4,4),gold);}
 }
 void Orb(Vector2 p,float size,Color c,bool owned){if(orb==null){orb=new Texture2D(64,64,TextureFormat.RGBA32,false);for(int y=0;y<64;y++)for(int x=0;x<64;x++){float d=Vector2.Distance(new Vector2(x,y),new Vector2(31.5f,31.5f))/32f;float a=d<.62f?.22f:d<.78f?1f:Mathf.Clamp01((1-d)*2);orb.SetPixel(x,y,new Color(1,1,1,a));}orb.Apply();}var old=GUI.color;GUI.color=c;GUI.DrawTexture(new Rect(p.x-size/2,p.y-size/2,size,size),orb);GUI.color=old;if(owned)Fill(new Rect(p.x-3,p.y-3,6,6),c);}
 void Draw(){
 Fill(new Rect(0,0,1000,680),gold);Fill(new Rect(2,2,996,676),new Color(.08f,.075f,.065f));
 Text(new Rect(0,5,1000,35),"ASCENDANT REALMS | GRAND ATLAS",title,gold);
 Text(new Rect(15,42,800,25),"Preview points: "+(90-atlas.Spent)+" / 90   |   400 nodes   |   20 specialisations",detail,gold);
 if(GUI.Button(new Rect(950,10,35,28),"X"))open=false;
 if(GUI.Button(new Rect(15,72,125,27),"All constellations")){branch=-1;zoom=1;pan=Vector2.zero;}
 if(GUI.Button(new Rect(150,72,70,27),"Reset view")){zoom=1;pan=Vector2.zero;}
 if(GUI.Button(new Rect(230,72,100,27),"Reset talents")){atlas.Reset();status="All points refunded";}
 Text(new Rect(345,72,380,27),"Scroll to zoom | Right drag to pan",detail,gold);
 GUI.BeginGroup(new Rect(15,108,730,530));
 Fill(new Rect(0,0,730,530),new Color(.025f,.045f,.085f));
 var e=Event.current; if(new Rect(0,0,730,530).Contains(e.mousePosition)){if(e.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom-e.delta.y*.12f,.65f,3f);e.Use();}if(e.type==EventType.MouseDrag&&e.button==1){pan+=e.delta;e.Use();}}
 var rng=new System.Random(550);for(int i=0;i<230;i++)Fill(new Rect(rng.Next(730),rng.Next(530),i%13==0?2:1,1),new Color(.65f,.75f,.95f,.4f));
 if(branch<0){for(int b=0;b<20;b++){float a=(b%10)*Mathf.PI*2/10+(b/10)*.28f;float radius=b<10?125:205;Vector2 p=Transform(new Vector2(365+Mathf.Cos(a)*radius*1.12f,265+Mathf.Sin(a)*radius));Line(Transform(new Vector2(365,265)),p,new Color(.35f,.31f,.23f));Orb(p,40,Tint(b),atlas.Count(b)>0);Emblem(p,40,b,Tint(b),1);if(GUI.Button(new Rect(p.x-53,p.y+20,106,34),GrandAtlas.Specs[b]+"\n"+atlas.Count(b)+"/20",small)||GUI.Button(new Rect(p.x-20,p.y-20,40,40),GUIContent.none,GUIStyle.none)){branch=b;node=0;zoom=1;pan=Vector2.zero;break;}}}
 else {var points=new Vector2[20];for(int i=0;i<20;i++){int depth=i==0?0:i<3?1:i<7?2:i<12?3:i<18?4:5;int start=depth==0?0:depth==1?1:depth==2?3:depth==3?7:depth==4?12:18;int count=depth==0?1:depth==1?2:depth==2?4:depth==3?5:depth==4?6:2;float x=365+(i-start-(count-1)*.5f)*105;float y=465-depth*85;points[i]=Transform(new Vector2(x,y));}
 for(int i=1;i<20;i++)Line(points[GrandAtlas.Parent(i)],points[i],atlas.Owned[branch,i]?Tint(branch):new Color(.26f,.3f,.37f));
 for(int i=0;i<20;i++){var p=points[i];float size=i<12?26:i<18?42:64;Color c=atlas.Owned[branch,i]?Tint(branch):atlas.Ready(branch,i)?gold:new Color(.32f,.35f,.42f);Orb(p,size,c,atlas.Owned[branch,i]);Emblem(p,size,branch,c,i<12?0:i<18?1:2);if(GUI.Button(new Rect(p.x-size/2,p.y-size/2,size,size),GUIContent.none,GUIStyle.none))node=i;Text(new Rect(p.x-49,p.y+size/2,98,18),i==node?"SELECTED":atlas.Owned[branch,i]?"Owned":GrandAtlas.Cost(i)+" pt",small,c);}
 }
 GUI.EndGroup();
 Fill(new Rect(755,108,230,530),new Color(.15f,.13f,.10f));
 if(branch>=0){Text(new Rect(765,120,210,35),GrandAtlas.Specs[branch],detail,Tint(branch));Text(new Rect(765,160,210,65),GrandAtlas.Name(branch,node),detail,gold);Text(new Rect(765,230,210,110),GrandAtlas.Effect(branch,node),detail,Color.white);Text(new Rect(765,345,210,50),"Cost: "+GrandAtlas.Cost(node)+" | "+atlas.Count(branch)+"/20 owned",detail,gold);
 bool old=GUI.enabled;GUI.enabled=!atlas.Owned[branch,node]&&atlas.Ready(branch,node)&&atlas.Spent+GrandAtlas.Cost(node)<=90;if(GUI.Button(new Rect(765,400,210,35),"Allocate"))status=atlas.Buy(branch,node)?"Allocated":"Unavailable";GUI.enabled=atlas.Owned[branch,node];if(GUI.Button(new Rect(765,442,210,35),"Refund"))status=atlas.Refund(branch,node)?"Refunded":"Refund dependent nodes first";GUI.enabled=old;
 if(!atlas.Ready(branch,node))Text(new Rect(765,485,210,55),"Requires: "+GrandAtlas.Name(branch,GrandAtlas.Parent(node)),detail,gold);
 }else Text(new Rect(765,125,210,140),"Select a constellation to explore its 20 nodes. Three full branches cost 90 points.",detail,gold);
 Text(new Rect(765,550,210,70),status,detail,gold);
 Text(new Rect(15,643,970,28),"TEST MODE: all 90 points granted; no combat effects, XP or permanent saves.",detail,gold);
 }
 Vector2 Transform(Vector2 p)=>new Vector2(365,265)+(p-new Vector2(365,265))*zoom+pan;
}
