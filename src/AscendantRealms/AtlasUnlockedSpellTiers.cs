using System;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private static readonly int[] SpellMilestones = { 2, 4, 6, 8, 10 };
    private bool showUnlockedSpellTiers;
    private string unlockedTierSearch = "";
    private Vector2 unlockedTierScroll;

    private void OpenUnlockedSpellTiers()
    {
        showClassGuide = false;
        showSpellCatalog = showUnlockedSpellTiers = true;
        unlockedTierSearch = "";
        unlockedTierScroll = Vector2.zero;
    }

    private SpellSearchResult[] UnlockedSpellTiers(Class characterClass, string search) =>
        FindSpells(characterClass, search, false, null)
            .Where(spell => atlas.Owned[spell.Main.Branch, spell.Main.Node])
            .OrderBy(spell => spell.Spell == null)
            .ThenBy(spell => spell.Spell?.RequiredLevel ?? 0)
            .ThenBy(spell => spell.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private void DrawUnlockedSpellTiers()
    {
        var panel = AtlasLayout.Board;
        panel.xMax = AtlasLayout.Sidebar.xMax;
        skin.Panel(panel);
        GUI.BeginGroup(panel);
        SpellDestination? destination = null;
        try
        {
            PanelHeading("Unlocked spell tiers", panel.width);
            if (GUI.Button(new Rect(panel.width - 278, 11, 126, 26), "Find spell tiers")) OpenSpellCatalog();
            if (GUI.Button(new Rect(panel.width - 141, 11, 124, 26), "Back to map"))
            {
                GUI.FocusControl(null);
                showSpellCatalog = false;
            }

            Text(new Rect(20, 54, 91, 23), "Spell name", detail, AtlasBoardSkin.Muted);
            string query = GUI.TextField(new Rect(108, 50, 340, 27), unlockedTierSearch, 50);
            if (query != unlockedTierSearch)
            {
                unlockedTierSearch = query;
                unlockedTierScroll = Vector2.zero;
            }
            var matches = UnlockedSpellTiers(GameData.PlayerStats?.CharacterClass ?? GameData.ClassDB?.Druid, query);
            Text(new Rect(464, 52, 420, 26), $"{matches.Length} linked spells with allocated nodes", theme.Column, AtlasBoardSkin.Light);
            AtlasBoardSkin.Rule(20, 88, panel.width - 40);
            if (matches.Length == 0)
                Text(new Rect(20, 103, panel.width - 40, 35), query.Trim().Length == 0
                    ? "Allocate a spell-tier node to see its linked spells here." : "No unlocked spells match this search.",
                    detail, AtlasBoardSkin.Muted);

            const int rowHeight = 46;
            var view = new Rect(18, 98, panel.width - 36, panel.height - 110);
            float width = view.width - 21;
            unlockedTierScroll = GUI.BeginScrollView(view, unlockedTierScroll,
                new Rect(0, 0, width, Mathf.Max(view.height - 1, matches.Length * rowHeight)));
            try
            {
                int first = Math.Max(0, Mathf.FloorToInt(unlockedTierScroll.y / rowHeight));
                int last = Math.Min(matches.Length, first + Mathf.CeilToInt(view.height / rowHeight) + 1);
                for (int i = first; i < last; i++)
                {
                    var item = matches[i];
                    float y = i * rowHeight;
                    if (Event.current.type == EventType.Repaint)
                        AtlasBoardSkin.Fill(new Rect(0, y, width, rowHeight - 3),
                            i % 2 == 0 ? new Color(.115f, .134f, .19f) : new Color(.138f, .157f, .226f));
                    var icon = item.Spell != null ? item.Spell.SpellIcon : fusion?.KeystoneIcon(item.Main.Branch, item.Main.Node);
                    FusionPanel.DrawIcon(icon, new Rect(8, y + 7, 28, 28));
                    string level = item.Spell?.RequiredLevel > 0 ? $" · Level {item.Spell.RequiredLevel}" : "";
                    Text(new Rect(47, y + 2, 395, 21), item.Name + level, theme.RowName, AtlasBoardSkin.Light);
                    Text(new Rect(47, y + 22, 407, 19), $"{atlas.BranchName(item.Main.Branch)} · {atlas.NodeName(item.Main.Branch, item.Main.Node)}",
                        theme.Column, Tint(item.Main.Branch));
                    Text(new Rect(463, y + 6, width - 580, 30), UnlockedTierStatus(item, GetSpellSearchRank(item)), detail, AtlasBoardSkin.Light);
                    if (GUI.Button(new Rect(width - 103, y + 7, 93, 28), "Go to node", theme.Action))
                        destination = item.Main;
                }
            }
            finally { GUI.EndScrollView(); }
        }
        finally { GUI.EndGroup(); }
        if (destination.HasValue) GoToSpellNode(destination.Value);
    }

    private static string UnlockedTierStatus(SpellSearchResult spell, int rank)
    {
        if (spell.Spell == null) return $"Keystone · {AtlasRankPreview.RankLabels[rank]}";
        if (!spell.Known) return "Learn the spell to use its tier perks";
        if (rank < SpellMilestones[0]) return $"{AtlasRankPreview.RankLabels[rank]} · Fuse to +2 for the first milestone";
        var active = SpellMilestones.Where(milestone => milestone <= rank).Select(milestone => $"+{milestone}");
        return $"{AtlasRankPreview.RankLabels[rank]} · Active milestones {string.Join(", ", active)}";
    }
}
