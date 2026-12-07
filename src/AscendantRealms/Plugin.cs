using Lunaris;
using UnityEngine;
using AscendantRealms;
using System.Linq;

[LunarisPlugin("AscendantRealms", "0.2.1", "Abewlb44", "Classic constellation preview")]
public class AscendantRealmsPlugin : LunarisPlugin
{
    private AscensionProgress progress;
    private bool open;
    private int selected;
    private string status = "";
    private Vector2 scroll;
    private readonly string[] trees = { "Worldroot", "Stormcaller", "Wildheart", "Thornweaver" };
    private readonly Color[] accents = { new Color(.55f,.78f,.43f), new Color(.48f,.72f,.95f), new Color(.94f,.73f,.37f), new Color(.77f,.53f,.85f) };
    private GUIStyle heading, detail, centered;
    private void Awake()
    {
        progress = new AscensionProgress();
        progress.GrantPoints(20);
        Debug.Log("[AscendantRealms] v0.2.1 initialized. F8 opens constellation preview.");
    }
    private void Update() { if (Input.GetKeyDown(KeyCode.F8)) open = !open; }
    private void Fill(Rect rect, Color color)
    {
        Color old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = old;
    }
    private void OnGUI()
    {
        if (!open || progress == null) return;
        if (heading == null)
        {
            heading = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            heading.normal.textColor = new Color(.94f,.82f,.55f);
            detail = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 13 };
            centered = new GUIStyle(detail) { alignment = TextAnchor.MiddleCenter };
        }
        float w = Mathf.Min(700, Screen.width - 24), h = Mathf.Min(590, Screen.height - 24);
        Rect panel = new Rect((Screen.width-w)/2,(Screen.height-h)/2,w,h);
        Fill(panel,new Color(.63f,.49f,.28f));
        Fill(new Rect(panel.x+2,panel.y+2,w-4,h-4),new Color(.12f,.105f,.09f));
        GUILayout.BeginArea(new Rect(panel.x+12,panel.y+10,w-24,h-20));
        GUILayout.BeginHorizontal();
        GUILayout.Label("ASCENDANT REALMS",heading);
        if (GUILayout.Button("X",GUILayout.Width(28))) open=false;
        GUILayout.EndHorizontal();
        GUILayout.Label("Druid Ascension  |  Constellation preview",centered);
        GUILayout.Label("Available points: "+progress.AvailablePoints+" / "+progress.EarnedPoints,centered);
        Rect bar = GUILayoutUtility.GetRect(1,8,GUILayout.ExpandWidth(true));
        Fill(bar,new Color(.22f,.19f,.15f));
        Fill(new Rect(bar.x,bar.y,bar.width*progress.AvailablePoints/progress.EarnedPoints,bar.height),new Color(.72f,.58f,.31f));
        GUILayout.Space(8);
        selected = GUILayout.Toolbar(selected,trees);
        scroll = GUILayout.BeginScrollView(scroll);
        var talents = Constellations.Talents.Where(t=>t.Tree==trees[selected]).ToArray();
        for(int i=0;i<talents.Length;i++)
        {
            var talent=talents[i];
            int rank=progress.Rank(talent.Id);
            bool unlocked=talent.Requires==null || progress.Rank(talent.Requires)>=3;
            if(i>0) {
                Rect link=GUILayoutUtility.GetRect(1,12,GUILayout.ExpandWidth(true));
                Fill(new Rect(link.center.x-1,link.y,2,link.height),unlocked?accents[selected]:Color.gray);
            }
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            Color old=GUI.contentColor;
            GUI.contentColor=unlocked?accents[selected]:Color.gray;
            GUILayout.Label((rank==talent.MaxRank?"[MASTERED] ":unlocked?"[OPEN] ":"[LOCKED] ")+talent.Name,detail);
            GUI.contentColor=old;
            GUILayout.Label(rank+"/"+talent.MaxRank,GUILayout.Width(42));
            GUILayout.EndHorizontal();
            Rect pips=GUILayoutUtility.GetRect(1,6,GUILayout.ExpandWidth(true));
            for(int j=0;j<talent.MaxRank;j++) Fill(new Rect(pips.x+j*pips.width/talent.MaxRank,pips.y,pips.width/talent.MaxRank-3,6),j<rank?accents[selected]:new Color(.25f,.23f,.20f));
            GUILayout.Label(talent.Effect,detail);
            if(!unlocked) GUILayout.Label("Requires 3 ranks in "+talents[i-1].Name,detail);
            bool previous=GUI.enabled;
            GUI.enabled=unlocked && rank<talent.MaxRank && progress.AvailablePoints>0;
            if(GUILayout.Button("Invest one point")) progress.TryAllocate(talent.Id,out status);
            GUI.enabled=previous;
            GUILayout.EndVertical();
        }
        GUILayout.EndScrollView();
        GUILayout.BeginHorizontal();
        GUILayout.Label(status,detail);
        if(GUILayout.Button("Reset talents",GUILayout.Width(125))) { progress.Reset(); status="Points refunded"; }
        GUILayout.EndHorizontal();
        GUILayout.Label("F8 to close | Temporary points; no combat effects or saved progress.",centered);
        GUILayout.EndArea();
    }
}
