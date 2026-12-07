using Lunaris;
using UnityEngine;
using AscendantRealms;
using System.Linq;

[LunarisPlugin("AscendantRealms", "0.2.0", "Abewlb44", "Constellation interface preview")]
public class AscendantRealmsPlugin : LunarisPlugin
{
    private AscensionProgress progress;
    private bool open;
    private int selected;
    private string status = "";
    private Vector2 scroll;
    private readonly string[] trees = { "Worldroot", "Stormcaller", "Wildheart", "Thornweaver" };

    void Awake()
    {
        progress = new AscensionProgress();
        progress.GrantPoints(20);
        Debug.Log("[AscendantRealms] v0.2.0 initialized. F8 opens constellation preview.");
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F8)) open = !open;
    }

    void OnGUI()
    {
        if (!open || progress == null) return;
        float width = Mathf.Min(760, Screen.width - 24);
        float height = Mathf.Min(580, Screen.height - 24);
        GUILayout.BeginArea(new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height), GUI.skin.box);
        GUILayout.BeginHorizontal();
        GUILayout.Label("ASCENDANT REALMS | Druid Ascension");
        if (GUILayout.Button("Close", GUILayout.Width(80))) open = false;
        GUILayout.EndHorizontal();
        GUILayout.Label("PREVIEW ONLY - no combat effects or saved progress");
        GUILayout.Label("Available points: " + progress.AvailablePoints + " / " + progress.EarnedPoints);
        selected = GUILayout.Toolbar(selected, trees);
        scroll = GUILayout.BeginScrollView(scroll);
        foreach (var talent in Constellations.Talents.Where(t => t.Tree == trees[selected]))
        {
            GUILayout.BeginVertical(GUI.skin.box);
            int rank = progress.Rank(talent.Id);
            GUILayout.Label(talent.Name + "   " + rank + "/" + talent.MaxRank);
            GUILayout.Label(talent.Effect);
            bool unlocked = talent.Requires == null || progress.Rank(talent.Requires) >= 3;
            if (!unlocked) GUILayout.Label("Requires 3 ranks in " + Constellations.Talents.First(t => t.Id == talent.Requires).Name);
            bool previous = GUI.enabled;
            GUI.enabled = unlocked && rank < talent.MaxRank && progress.AvailablePoints > 0;
            if (GUILayout.Button("Allocate 1 point")) progress.TryAllocate(talent.Id, out status);
            GUI.enabled = previous;
            GUILayout.EndVertical();
        }
        GUILayout.EndScrollView();
        if (GUILayout.Button("Reset preview talents")) { progress.Reset(); status = "Points refunded"; }
        GUILayout.Label(status);
        GUILayout.EndArea();
    }
}
