using System;
using System.Linq;
namespace AscendantRealms {
 public sealed class GrandAtlas {
 public static readonly string[] Specs={"Worldroot","Stormcaller","Wildheart","Thornweaver","Moonwarden","Sunfire","Ironbark","Spiritwalker","Starweaver","Beastlord","Eclipse","Eternal Grove","Frostveil","Bloodthorn","Earthshaper","Dreamwalker","Celestial Phoenix","Astral Serpent","Primordial Titan","Cosmic Sovereign"};
 static readonly string[] Themes={"maximum health|healing|health regeneration","lightning damage|spell critical chance|mana recovery","companion health|companion damage|companion mitigation","poison damage|damage over time|poison duration","maximum mana|mana regeneration|mana efficiency","direct spell damage|fire damage|spell critical chance","armor|damage reduction|maximum health","recovery|movement speed|mana regeneration","spell damage|mana efficiency|spell critical chance","companion damage|companion health|companion speed","low-health damage|spell critical chance|mana efficiency","health regeneration|healing|maximum health","cold damage|slow duration|spell damage","poison damage|damage-based recovery|maximum health","armor|control duration|damage reduction","control duration|debuff duration|mana efficiency","fire damage|healing|health regeneration","poison damage|lightning damage|spell damage","companion mitigation|companion health|companion damage","spell damage|healing|companion damage"};
 static readonly string[] Keys={"Heart of the Ancient|Living Spring","Eye of the Storm|Thunder Crown","Alpha Spirit|Pack Bond","Endless Blight|Venom Crown","Lunar Cycle|Silver Tide","Solar Ascendance|Flame Crown","Living Fortress|Ancient Shell","Beyond the Veil|Spirit Return","Astral Convergence|Starlight","Primal Avatar|Pack Sovereign","Total Eclipse|Dark Horizon","Seed of Eternity|Evergreen","Eternal Winter|Frozen Crown","Crimson Harvest|Blood Pact","Mountain Heart|Stone Dominion","Dream Prison|Lucid Mind","Rebirth|Phoenix Flame","Twin Venom|Serpent Crown","Ancient Colossus|Titan Guard","Celestial Dominion|Cosmic Balance"};
 public const int Cap=90;
 public readonly bool[,] Owned=new bool[20,20];
 public int Spent {get {int s=0;for(int b=0;b<20;b++)for(int n=0;n<20;n++)if(Owned[b,n])s+=Cost(n);return s;}}
 public static int Cost(int n)=>n<12?1:n<18?2:3;
 public static int Parent(int n)=>n==0?-1:n<12?(n-1)/2:n<18?n-6:n==18?16:17;
 public bool Ready(int b,int n)=>n==0||Owned[b,Parent(n)];
 public bool Buy(int b,int n){if(Owned[b,n]||!Ready(b,n)||Spent+Cost(n)>Cap)return false;Owned[b,n]=true;return true;}
 public bool Refund(int b,int n){if(!Owned[b,n])return false;for(int i=0;i<20;i++)if(Parent(i)==n&&Owned[b,i])return false;Owned[b,n]=false;return true;}
 public void Reset()=>Array.Clear(Owned,0,Owned.Length);
 public int Count(int b)=>Enumerable.Range(0,20).Count(n=>Owned[b,n]);
 public static string Name(int b,int n){if(n>=18)return Keys[b].Split('|')[n-18];string[] prefix={"Initiate","Attunement","Resonance","Affinity","Focus","Ward","Insight","Essence","Flow","Resolve","Harmony","Echo","Greater","Empowered","Masterful","Deep","Exalted","Radiant"};return prefix[n]+" of "+Themes[b].Split('|')[n%3];}
 public static string Effect(int b,int n)=>n>=18?"Proposed keystone: "+Keys[b].Split('|')[n-18]+". Special mechanic pending game integration.":"Proposed +"+(n<12?2:5)+"% "+Themes[b].Split('|')[n%3]+".";
 }
}