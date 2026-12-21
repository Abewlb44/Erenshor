using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private const string SpellSearchControl = "AscendantRealms.SpellFinder";
    private string spellSearch = "";
    private string selectedSpellId;
    private Stats confirmingSpellResetFor;
    private bool learnedOnly, focusSpellSearch;
    private int spellRankPreview;
    private Vector2 spellScroll, spellDetailScroll;
    private SpellDestination? spellNodeFilter;

    private void OpenSpellCatalog(SpellDestination? scope = null)
    {
        showClassGuide = false;
        if (scope.HasValue || spellNodeFilter.HasValue)
        {
            spellSearch = "";
            learnedOnly = false;
            spellScroll = Vector2.zero;
        }
        selectedSpellId = null;
        confirmingSpellResetFor = null;
        spellNodeFilter = scope;
        showSpellCatalog = true;
        showPaladinSkills = false;
        showUnlockedSpellTiers = false;
        focusSpellSearch = !scope.HasValue;
    }

    private SpellSearchResult[] FindSpells(Class characterClass, string search, bool knownOnly, SpellDestination? scope)
    {
        var knownSpells = fusion?.LearnedSpells() ?? Array.Empty<Spell>();
        var learned = new HashSet<string>(knownSpells.Select(FusionGameplay.SpellKey), StringComparer.Ordinal);
        string query = search.Trim();
        var results = new List<SpellSearchResult>();
        var catalog = scope.HasValue ? SpellConstellations.SpellsForNode(characterClass, scope.Value.Branch, scope.Value.Node)
            : SpellConstellations.CatalogForClass(characterClass).Concat(knownSpells
                .Where(spell => !FusionGameplay.IsKeystoneSpell(spell) && !FusionGameplay.IsPaladinKeystoneSpell(spell)))
                .GroupBy(FusionGameplay.SpellKey, StringComparer.Ordinal).Select(group => group.First());
        foreach (var spell in catalog)
        {
            if (spell.SpellName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool known = learned.Contains(FusionGameplay.SpellKey(spell));
            if (knownOnly && !known) continue;
            var route = SpellConstellations.For(spell);
            results.Add(new SpellSearchResult(spell.Id, spell.SpellName, new SpellDestination(route.Branch, route.Node), known, spell));
        }
        if (!scope.HasValue && !atlas.IsClassTree)
        {
            for (int id = 0; id < GrandAtlas.Specs.Length; id++)
            for (int end = 18; end <= 19; end++)
            {
                string name = GrandAtlas.Name(id, end);
                if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool unlocked = atlas.Owned[id, end] || fusion?.OwnAbility(id, end) == true;
                if (knownOnly && !unlocked) continue;
                results.Add(new SpellSearchResult(FusionGameplay.KeystoneSpellId(id, end), name, new SpellDestination(id, end), unlocked));
            }
        }
        return results.OrderBy(result => result.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0
                : result.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(result => result.Spell?.RequiredLevel ?? 0)
            .ThenBy(result => result.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private void DrawSpellCatalog()
    {
        if (showUnlockedSpellTiers)
        {
            DrawUnlockedSpellTiers();
            return;
        }
        var panel = AtlasLayout.Board;
        panel.xMax = AtlasLayout.Sidebar.xMax;
        skin.Panel(panel);
        GUI.BeginGroup(panel);
        PanelHeading(spellNodeFilter.HasValue
            ? $"Spell tiers · {atlas.NodeName(spellNodeFilter.Value.Branch, spellNodeFilter.Value.Node)}"
            : "Find spell tiers", panel.width);
        if (GUI.Button(new Rect(panel.width - 141, 11, 124, 26), "Back to map"))
        {
            GUI.FocusControl(null);
            showSpellCatalog = false;
        }

        Text(new Rect(20, 54, 91, 23), "Spell name", detail, AtlasBoardSkin.Muted);
        GUI.SetNextControlName(SpellSearchControl);
        string query = GUI.TextField(new Rect(108, 50, 340, 27), spellSearch, 50);
        if (focusSpellSearch && Event.current.type == EventType.Repaint)
        {
            GUI.FocusControl(SpellSearchControl);
            focusSpellSearch = false;
        }
        bool knownOnly = learnedOnly;
        if (GUI.Button(new Rect(467, 50, 135, 27), "Learned only", learnedOnly ? theme.ActiveTab : theme.Tab))
            knownOnly = !knownOnly;
        if (spellNodeFilter.HasValue && GUI.Button(new Rect(620, 50, 164, 27), "Search all spells"))
        {
            OpenSpellCatalog();
            query = spellSearch;
            knownOnly = learnedOnly;
        }
        if (query != spellSearch || knownOnly != learnedOnly)
        {
            spellSearch = query;
            learnedOnly = knownOnly;
            selectedSpellId = null;
            spellScroll = Vector2.zero;
        }

        var player = GameData.PlayerStats;
        DrawSpellReset(player, panel.width);
        var characterClass = player?.CharacterClass ?? GameData.ClassDB?.Druid;
        var matches = FindSpells(characterClass, spellSearch, learnedOnly, spellNodeFilter);
        int selected = Array.FindIndex(matches, result => result.Id == selectedSpellId);
        if (selected < 0 && matches.Length > 0) SelectSpellResult(matches[selected = 0]);
        int clicked = DrawSpellMatches(matches, selected);
        if (clicked >= 0)
        {
            selected = clicked;
            SelectSpellResult(matches[selected]);
        }

        SpellDestination? destination = selected < 0 ? (SpellDestination?)null : DrawSpellLinks(matches[selected], player, panel.width);
        var input = Event.current;
        if (selected >= 0 && GUI.GetNameOfFocusedControl() == SpellSearchControl &&
            input.type == EventType.KeyDown && (input.keyCode == KeyCode.Return || input.keyCode == KeyCode.KeypadEnter))
        {
            destination = matches[selected].Main;
            input.Use();
        }
        GUI.EndGroup();
        if (destination.HasValue) GoToSpellNode(destination.Value);
    }

    private int DrawSpellMatches(SpellSearchResult[] matches, int selected)
    {
        Text(new Rect(20, 88, 350, 21), $"{matches.Length} {(matches.Length == 1 ? "spell" : "spells")}", theme.Column, AtlasBoardSkin.Muted);
        AtlasBoardSkin.Rule(20, 112, 374);
        if (matches.Length == 0)
        {
            Text(new Rect(20, 132, 368, 60), "No matching spells. Try a different name or turn off Learned only.",
                detail, AtlasBoardSkin.Light);
            return -1;
        }

        const int rowHeight = 43;
        const int listHeight = 473;
        int clicked = -1;
        spellScroll = GUI.BeginScrollView(new Rect(18, 123, 381, listHeight), spellScroll,
            new Rect(0, 0, 360, Mathf.Max(listHeight - 1, matches.Length * rowHeight)));
        int first = Mathf.Max(0, Mathf.FloorToInt(spellScroll.y / rowHeight));
        int last = Mathf.Min(matches.Length, first + listHeight / rowHeight + 2);
        for (int i = first; i < last; i++)
        {
            var match = matches[i];
            float y = i * rowHeight;
            var row = new Rect(0, y, 357, rowHeight - 3);
            if (Event.current.type == EventType.Repaint)
                AtlasBoardSkin.Fill(row, selected == i ? new Color(.30f, .22f, .13f, .70f) : new Color(.115f, .134f, .19f));
            var icon = match.Spell != null ? match.Spell.SpellIcon : fusion?.KeystoneIcon(match.Main.Branch, match.Main.Node);
            FusionPanel.DrawIcon(icon, new Rect(6, y + 6, 27, 27));
            Color color = selected == i ? AtlasBoardSkin.Gold : AtlasBoardSkin.Light;
            Text(new Rect(41, y + 1, 309, 22), match.Name, theme.RowName, color);
            string info = atlas.BranchName(match.Main.Branch);
            if (match.Spell == null) info += " · Keystone";
            else if (match.Spell.RequiredLevel > 0) info += $" · Level {match.Spell.RequiredLevel}";
            Text(new Rect(41, y + 20, 310, 18), info, theme.Column, AtlasBoardSkin.Muted);
            if (GUI.Button(row, GUIContent.none, GUIStyle.none)) clicked = i;
        }
        GUI.EndScrollView();
        return clicked;
    }

    private SpellDestination? DrawSpellLinks(SpellSearchResult result, Stats player, float panelWidth)
    {
        const float left = 414;
        float width = panelWidth - left - 19;
        Text(new Rect(left, 91, width, 36), result.Name, heading, AtlasBoardSkin.Gold);
        GUI.Label(new Rect(left, 126, width, 17), "Linked nodes", theme.DescriptionHeading);
        DrawSpellDestination(left, 145, width, result.Main, result.Spell == null ? "Keystone unlock" : "Spell-tier bonus",
            out var destination);
        float y = 206;
        if (result.Spell != null && !atlas.IsClassTree)
        {
            foreach (var bonus in WorldrootTalent.ByNode)
            {
                if (bonus.Value.SpellId != result.Spell.Id) continue;
                var extra = new SpellDestination(GrandAtlas.WorldrootBranch, bonus.Key);
                if (extra.Branch == result.Main.Branch && extra.Node == result.Main.Node) continue;
                DrawSpellDestination(left, y, width, extra, "Spell-specific bonus", out var extraDestination);
                if (extraDestination.HasValue) destination = extraDestination;
                y += 61;
            }
        }

        string rank = result.Known ? "Learned rank " + AtlasRankPreview.RankLabels[GetSpellSearchRank(result)]
            : result.Spell == null ? "Unlock the keystone to learn this spell." : "Learn this spell to fuse it.";
        Text(new Rect(left, y, width, 23), rank, theme.Column, AtlasBoardSkin.Muted);
        const float previewWidth = 97;
        GUI.Label(new Rect(left + width - previewWidth, y, previewWidth, 23),
            "Preview " + AtlasRankPreview.RankLabels[spellRankPreview], theme.DescriptionHeading);
        int preview = theme.Tabs(new Rect(left, y + 26, Mathf.Min(width, 420f), 26), spellRankPreview, AtlasRankPreview.RankLabels, gap: 1);
        if (preview != spellRankPreview) spellDetailScroll = Vector2.zero;
        spellRankPreview = preview;
        var sections = result.Spell != null ? FusionGameplay.SpellTierSections(result.Spell, spellRankPreview)
            : fusion != null && player != null
                ? fusion.CurrentKeystoneSections(result.Main.Branch, result.Main.Node, spellRankPreview, player)
                : FusionGameplay.PreviewKeystone(result.Main.Branch, result.Main.Node, spellRankPreview, GrandAtlas.MaxEarnedLevel);
        var mastery = result.Spell != null ? FusionGameplay.MasterySection(result.Spell, player)
            : fusion?.KeystoneMasterySection(result.Main.Branch, result.Main.Node, player);
        if (mastery != null) sections = new[] { mastery }.Concat(sections).ToArray();
        int mana = result.Spell != null ? WorldrootGameplay.CastingManaAtRank(result.Spell, player, spellRankPreview)
            : FusionGameplay.EffectiveKeystoneMana(result.Main.Branch, result.Main.Node, spellRankPreview,
                player?.Level ?? GrandAtlas.MaxEarnedLevel, player);
        sections = new[] { new AtlasTextSection("Casting cost", $"{mana} mana at {AtlasRankPreview.RankLabels[spellRankPreview]}") }
            .Concat(sections).ToArray();
        DrawTextSections(new Rect(left, y + 61, width + 5, 597f - y - 61), ref spellDetailScroll, sections);
        return destination;
    }

    private void DrawSpellReset(Stats player, float panelWidth)
    {
        bool available = fusion?.CanResetAllSpells(player) == true;
        if (!available || confirmingSpellResetFor != player) confirmingSpellResetFor = null;
        if (!available) return;
        if (confirmingSpellResetFor == null)
        {
            if (GUI.Button(new Rect(panelWidth - 186, 50, 169, 27), "Character Rebirth", theme.Action))
                confirmingSpellResetFor = player;
            return;
        }

        Text(new Rect(panelWidth - 479, 82, 462, 29), "Resets your character and spells to level 1. Deletes gear and ordinary backpack items.",
            detail, AtlasBoardSkin.Light);
        if (GUI.Button(new Rect(panelWidth - 259, 50, 156, 27), "Confirm Reset All", theme.Action))
        {
            if (fusion.ResetAllSpells(player)) spellDetailScroll = Vector2.zero;
            confirmingSpellResetFor = null;
        }
        if (GUI.Button(new Rect(panelWidth - 95, 50, 78, 27), "Cancel", theme.Tab))
            confirmingSpellResetFor = null;
    }

    private void DrawSpellDestination(float left, float y, float width, SpellDestination link, string purpose,
        out SpellDestination? destination)
    {
        AtlasBoardSkin.Rule(left, y, width);
        Text(new Rect(left, y + 5, width - 94, 21), atlas.BranchName(link.Branch), theme.RowName, Tint(link.Branch));
        string label = GrandAtlas.IsKeystone(link.Node) ? purpose : $"{atlas.NodeName(link.Branch, link.Node)} · {purpose}";
        Text(new Rect(left, y + 28, width - 93, 30), label, detail, AtlasBoardSkin.Muted);
        destination = GUI.Button(new Rect(left + width - 87, y + 14, 87, 28), "Go to node", theme.Action)
            ? link : (SpellDestination?)null;
    }

    private void SelectSpellResult(SpellSearchResult result)
    {
        selectedSpellId = result.Id;
        spellRankPreview = GetSpellSearchRank(result);
        spellDetailScroll = Vector2.zero;
    }

    private int GetSpellSearchRank(SpellSearchResult result) => result.Spell != null
        ? fusion?.SpellRank(result.Spell) ?? 0 : fusion?.AbilityRank(result.Main.Branch, result.Main.Node) ?? 0;

    private void GoToSpellNode(SpellDestination link)
    {
        GUI.FocusControl(null);
        SelectBranch(link.Branch);
        SelectNode(link.Node);
    }

    private readonly struct SpellDestination
    {
        internal readonly int Branch, Node;
        internal SpellDestination(int branch, int node) { Branch = branch; Node = node; }
    }

    private readonly struct SpellSearchResult
    {
        internal readonly string Id, Name;
        internal readonly SpellDestination Main;
        internal readonly bool Known;
        internal readonly Spell Spell;

        internal SpellSearchResult(string id, string name, SpellDestination main, bool known, Spell spell = null)
        {
            Id = id;
            Name = name;
            Main = main;
            Known = known;
            Spell = spell;
        }
    }
}
