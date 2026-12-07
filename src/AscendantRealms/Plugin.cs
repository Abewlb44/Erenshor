using Lunaris;
using UnityEngine;
using AscendantRealms;
[LunarisPlugin("AscendantRealms","0.3.0","Abewlb44","Grand Atlas preview")]
public class AscendantRealmsPlugin:LunarisPlugin {
 GrandAtlas atlas; bool open; int branch=-1,node=0; float zoom=1; Vector2 pan; string status=""; GUIStyle title,small,detail;
 Color gold=new Color(.83f,.69f,.42f);
 void Awake(){atlas=new GrandAtlas();Debug.Log("[AscendantRealms] 0.3.0 Grand Atlas preview");}
 void Update(){if(Input.GetKeyDown(KeyCode.F8))open=!open;}
 void Fill(Rect r,Color c){var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
 void Line(Vector2 a,Vector2 b,Color c){var m=GUI.matrix;var d=b-a;GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);Fill(new Rect(a.x,a.y,d.magnitude,2),c);GUI.matrix=m;}
 Color Tint(int b)=>Color.HSVToRGB(b/20f,.48f,.95f);
 void Text(Rect r,string s,GUIStyle st,Color c){var old=GUI.contentColor;GUI.contentColor=c;GUI.Label(r,s,st);GUI.contentColor=old;}
 void OnGUI(){if(!open||atlas==null)return;
 if(title==null){title=new GUIStyle(GUI.skin.label){fontSize=22,alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};small=new GUIStyle(GUI.skin.label){fontSize=11,alignment=TextAnchor.MiddleCenter};detail=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true};}
 float scale=Mathf.Min((Screen.width-12)/1000f,(Screen.height-12)/680f);var m=GUI.matrix;GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1000*scale)/2,(Screen.height-680*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));try{Draw();}finally{GUI.matrix=m;}}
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
 if(branch<0){for(int b=0;b<20;b++){float a=(b%10)*Mathf.PI*2/10+(b/10)*.28f;float radius=b<10?125:230;Vector2 p=Transform(new Vector2(365+Mathf.Cos(a)*radius*1.25f,265+Mathf.Sin(a)*radius));Line(Transform(new Vector2(365,265)),p,new Color(.35f,.31f,.23f));if(GUI.Button(new Rect(p.x-53,p.y-17,106,34),GrandAtlas.Specs[b]+"\n"+atlas.Count(b)+"/20",small)){branch=b;node=0;zoom=1;pan=Vector2.zero;break;}}}
 else {var points=new Vector2[20];for(int i=0;i<20;i++){int depth=i==0?0:i<3?1:i<7?2:i<12?3:i<18?4:5;int start=depth==0?0:depth==1?1:depth==2?3:depth==3?7:depth==4?12:18;int count=depth==0?1:depth==1?2:depth==2?4:depth==3?5:depth==4?6:2;float x=365+(i-start-(count-1)*.5f)*105;float y=465-depth*85;points[i]=Transform(new Vector2(x,y));}
 for(int i=1;i<20;i++)Line(points[GrandAtlas.Parent(i)],points[i],atlas.Owned[branch,i]?Tint(branch):new Color(.26f,.3f,.37f));
 for(int i=0;i<20;i++){var p=points[i];float size=i<12?20:i<18?34:52;Color c=atlas.Owned[branch,i]?Tint(branch):atlas.Ready(branch,i)?gold:new Color(.32f,.35f,.42f);Fill(new Rect(p.x-size/2,p.y-size/2,size,size),c);Fill(new Rect(p.x-size/2+2,p.y-size/2+2,size-4,size-4),new Color(.09f,.12f,.18f));if(GUI.Button(new Rect(p.x-size/2,p.y-size/2,size,size),i<12?"+":i<18?"*":"# ",small))node=i;Text(new Rect(p.x-49,p.y+size/2,98,18),i==node?"SELECTED":atlas.Owned[branch,i]?"Owned":GrandAtlas.Cost(i)+" pt",small,c);}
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
