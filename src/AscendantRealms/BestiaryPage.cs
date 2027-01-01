using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;
using UnityEngine.SceneManagement;

// The Bestiary under Dungeons: areas with their enemies on the left, what is known of the chosen one on the right.
public partial class AscendantRealmsPlugin
{
    private bool finderBeasts;
    private string beastZone, beastName, beastSearch = "";
    private Vector2 beastRows, beastScroll;
    private GUIStyle beastText;

    private void DrawBestiary()
    {
        beastText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        var zones = Bestiary.Zones();
        if (zones.Length == 0)
        {
            Text(new Rect(41, 178, 900, 60), "Nothing is written here yet. Every enemy you defeat teaches you something about its kind: what it resists, what to interrupt and what it drops.", beastText, AtlasBoardSkin.Muted);
            return;
        }
        // Where you are is what you want to know about first.
        string here = SceneManager.GetActiveScene().name;
        if (beastZone == null || !zones.Contains(beastZone)) beastZone = zones.Contains(here) ? here : zones[0];
        int at = Array.IndexOf(zones, beastZone), next = at;
        if (HeroicButton(new Rect(41, 168, 34, 28), "‹", zones.Length > 1)) next = (at + zones.Length - 1) % zones.Length;
        if (HeroicButton(new Rect(397, 168, 34, 28), "›", zones.Length > 1)) next = (at + 1) % zones.Length;
        if (next != at) { beastZone = zones[next]; beastName = null; beastRows = beastScroll = Vector2.zero; }
        Text(new Rect(80, 168, 312, 28), Bestiary.ZoneName(beastZone) + (beastZone == here ? " (here)" : ""), centered, AtlasBoardSkin.Gold);
        string query = GUI.TextField(new Rect(41, 203, 390, 27), beastSearch, 72);
        if (query != beastSearch) { beastSearch = query; beastRows = Vector2.zero; }
        if (query.Length == 0) Text(new Rect(49, 208, 300, 24), "Find an enemy in this area", detail, AtlasBoardSkin.Muted);
        var all = Bestiary.In(beastZone).Where(beast => beast.Name.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        beastRows = GUI.BeginScrollView(new Rect(41, 238, 390, 456), beastRows, new Rect(0, 0, 368, Math.Max(455, all.Length * 34)));
        try
        {
            for (int i = 0; i < all.Length; i++)
            {
                var beast = all[i];
                if (GUI.Button(new Rect(0, i * 34, 282, 29), beast.Name, beast.Name == beastName ? theme.SelectedGearRow : theme.GearRow)) { beastName = beast.Name; beastScroll = Vector2.zero; }
                int parts = Enum.GetValues(typeof(Bestiary.Part)).Cast<Bestiary.Part>().Count(beast.Knows);
                Text(new Rect(290, i * 34 + 5, 78, 24), beast.Boss ? $"Boss · {parts}/3" : $"{parts}/3", detail, parts == 3 ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted);
            }
        }
        finally { GUI.EndScrollView(); }

        Text(new Rect(462, 168, 690, 46), Bestiary.Plan(beastZone), beastText, AtlasBoardSkin.Light);
        AtlasBoardSkin.Rule(462, 220, 690);
        var chosen = all.FirstOrDefault(beast => beast.Name == beastName) ?? all.FirstOrDefault();
        if (chosen == null) { Text(new Rect(462, 236, 690, 28), "No enemy matches.", detail, AtlasBoardSkin.Muted); return; }
        beastName = chosen.Name;
        Text(new Rect(462, 230, 690, 32), chosen.Name, heading, AtlasBoardSkin.Gold);
        Text(new Rect(462, 262, 690, 26), $"{(chosen.Boss ? "Boss · " : "")}Level {chosen.Level} on {(chosen.Tier == 0 ? "Normal" : $"Tier {chosen.Tier}")} · Defeated {chosen.Kills:N0} {(chosen.Kills == 1 ? "time" : "times")}", detail, AtlasBoardSkin.Muted);
        var lines = BeastLines(chosen);
        const float width = 664f;
        float total = lines.Sum(line => beastText.CalcHeight(new GUIContent(line.Text), width) + (line.Head ? 12f : 4f));
        beastScroll = GUI.BeginScrollView(new Rect(462, 296, 690, 398), beastScroll, new Rect(0, 0, width, Mathf.Max(397f, total)));
        try
        {
            float y = 0f;
            foreach (var line in lines)
            {
                if (line.Head) y += 8f;
                float tall = beastText.CalcHeight(new GUIContent(line.Text), width);
                Text(new Rect(0, y, width, tall + 2f), line.Text, beastText, line.Color);
                y += tall + 4f;
            }
        }
        finally { GUI.EndScrollView(); }
    }

    private static List<(string Text, bool Head, Color Color)> BeastLines(Bestiary.Beast beast)
    {
        var lines = new List<(string Text, bool Head, Color Color)>();
        bool Section(string title, Bestiary.Part part)
        {
            bool known = beast.Knows(part);
            lines.Add((title, true, known ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted));
            int more = Bestiary.Needed(part, beast.Boss) - beast.Kills;
            if (!known) lines.Add(($"Defeat it {more} more {(more == 1 ? "time" : "times")} to learn this.", false, AtlasBoardSkin.Muted));
            return known;
        }
        if (Section("What it resists", Bestiary.Part.Resists))
        {
            var stops = beast.Stops;
            int least = stops.Min();
            for (int i = 0; i < 4; i++)
            {
                bool weakest = beast.Weak && stops[i] == least;
                lines.Add(($"{Bestiary.Schools[i]}: {Bestiary.Stopped(stops[i])}{(weakest ? " · its weakness" : "")}", false, weakest ? new Color(.55f, .9f, .55f) : AtlasBoardSkin.Light));
            }
            if (!beast.Fixed) lines.Add(("These differ a little from one to the next, so it has no weakness of its own.", false, AtlasBoardSkin.Muted));
        }
        if (Section("How to fight it", Bestiary.Part.Attacks)) lines.AddRange(Bestiary.Fight(beast).Select(line => (line, false, AtlasBoardSkin.Light)));
        if (Section("What it drops", Bestiary.Part.Drops))
        {
            if (beast.Drops.Length == 0) lines.Add(("Nothing of its own.", false, AtlasBoardSkin.Light));
            lines.AddRange(beast.Drops.Select(drop => (drop, false, AtlasBoardSkin.Light)));
            if (DungeonClear.IsDungeon(beast.Scene)) lines.Add((beast.Boss ? "On Heroic Tiers it drops that tier's boss gear instead: see its boss journal." : "On Heroic Tiers the gear among these becomes gear of that tier.", false, AtlasBoardSkin.Muted));
        }
        return lines;
    }

    internal void ShowBestiaryForTest(bool show, string zone = null, string name = null)
    {
        open = showDungeonFinder = finderBeasts = show;
        if (show) { showFusion = showHeroic = showSkillRebirth = showStatSheet = false; beastZone = zone; beastName = name; beastSearch = ""; }
    }
}
