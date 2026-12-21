using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private bool showPaladinSkills;
    private Skill selectedPaladinSkill;
    private Vector2 paladinSkillListScroll, paladinSkillDetailScroll;

    private void DrawPaladinPrototype()
    {
        if (GUI.Button(new Rect(22, 66, 138, 25), "All constellations")) SelectBranch(-1);
        if (GUI.Button(new Rect(170, 66, 98, 25), "Reset view")) ResetView();
        if (GUI.Button(new Rect(280, 66, 112, 25), "Reset talents")
            && fusion.ChangePaladinAtlas(current =>
            {
                if (current.Spent == 0) return false;
                current.Reset();
                return true;
            }))
            atlas = worldroot.CurrentAtlas;

        if (GUI.Button(new Rect(405, 66, 112, 25), "Spell tiers", showSpellCatalog ? theme.ActiveTab : theme.Tab))
            OpenSpellCatalog();
        if (GUI.Button(new Rect(527, 66, 121, 25), "Combat skills", showPaladinSkills ? theme.ActiveTab : theme.Tab))
        {
            showSpellCatalog = showClassGuide = false;
            showPaladinSkills = true;
        }
        if (GUI.Button(new Rect(658, 66, 106, 25), "Class guide", showClassGuide ? theme.ActiveTab : theme.Tab)) OpenClassGuide();
        var (sun, moon) = fusion.ConvictionOrbs;
        Text(new Rect(774, 67, 143, 24), $"Sun {sun}/{FusionGameplay.MaxConviction} · Moon {moon}/{FusionGameplay.MaxConviction}",
            detail, AtlasBoardSkin.Gold);
        Text(new Rect(918, 66, 263, 25), worldroot.StorageStatus ?? status, centered, AtlasBoardSkin.Gold);
        if (showSpellCatalog) { DrawSpellCatalog(); return; }
        if (showClassGuide) { DrawClassGuide(); return; }
        if (showPaladinSkills) { DrawPaladinCombatSkills(); return; }
        DrawMap();
        DrawSidebar();
    }

    private void DrawPaladinCombatSkills()
    {
        var panel = AtlasLayout.Board;
        panel.xMax = AtlasLayout.Sidebar.xMax;
        skin.Panel(panel);
        GUI.BeginGroup(panel);
        try
        {
            PanelHeading("Combat skills", panel.width);
            if (GUI.Button(new Rect(panel.width - 141, 11, 124, 26), "Back to map", theme.Tab))
                showPaladinSkills = false;
            var skills = FusionGameplay.KnownPaladinSkills(GameData.PlayerStats);
            if (skills.Length == 0)
            {
                Text(new Rect(20, 54, 390, 24), "Learn a combat skill to track its mastery here.", detail, AtlasBoardSkin.Muted);
                return;
            }
            if (!skills.Contains(selectedPaladinSkill)) selectedPaladinSkill = skills[0];
            const int rowHeight = 38;
            const int height = 510;
            paladinSkillListScroll = GUI.BeginScrollView(new Rect(18, 54, 354, height), paladinSkillListScroll,
                new Rect(0, 0, 332, Mathf.Max(height - 1, skills.Length * rowHeight)));
            try
            {
                for (int i = 0; i < skills.Length; i++)
                {
                    var skill = skills[i];
                    float y = i * rowHeight;
                    FusionPanel.DrawIcon(skill.SkillIcon, new Rect(5, y + 4, 27, 27));
                    if (GUI.Button(new Rect(39, y + 2, 286, 30), skill.SkillName,
                        skill == selectedPaladinSkill ? theme.ActiveTab : theme.Tab))
                    {
                        selectedPaladinSkill = skill;
                        paladinSkillDetailScroll = Vector2.zero;
                    }
                }
            }
            finally { GUI.EndScrollView(); }
            Text(new Rect(395, 57, panel.width - 415, 28), selectedPaladinSkill.SkillName, heading, AtlasBoardSkin.Gold);
            DrawTextSections(new Rect(395, 93, panel.width - 415, 463),
                ref paladinSkillDetailScroll, fusion.PaladinNativeSkillSections(selectedPaladinSkill));
        }
        finally { GUI.EndGroup(); }
    }

    private void DrawPaladinNodeArt(Vector2 point, float size, int constellation, int tier, bool owned, bool ready, bool selected, int index)
    {
        int tint = PaladinConstellations.ColorIndex(constellation);
        bool signature = PaladinConstellations.TryArt(constellation, out var art);
        bool starter = signature && PaladinConstellations.HasStarter(art) && index == PaladinConstellations.StarterNode;
        nodeArt.Draw(point, size, tint, starter ? 1 : tier, owned, ready, selected);
        if (tier == 0 && !starter) return;

        Sprite icon;
        if (PaladinConstellations.TryArt(constellation, index, out var keystone)) icon = fusion.PaladinSpell(keystone).SpellIcon;
        else if (signature && (starter || index < 0))
            icon = PaladinConstellations.HasStarter(art) ? fusion.PaladinIcon((int)art) : fusion.PaladinSpell(art).SpellIcon;
        else if (tier == 2) icon = fusion.PaladinIcon(8);
        else icon = signature ? fusion.PaladinTalentIcon(art, index) : null;
        if (icon != null) FusionPanel.DrawIcon(icon, NodeBounds(point, size * .50f), frame: false);
        else AtlasNodeArt.DrawCentered(point, size * .47f, Emblem(tint), Tint(constellation));
    }

    private void DrawPaladinSelectedNode(float width, float height)
    {
        PanelHeading(atlas.BranchName(branch), width);
        bool signature = PaladinConstellations.TryArt(branch, out var art);
        bool starter = signature && PaladinConstellations.HasStarter(art) && node == PaladinConstellations.StarterNode;
        bool castable = PaladinConstellations.TryArt(branch, node, out var keystone);
        if (castable) art = keystone;
        bool owned = atlas.Owned[branch, node];
        int tier = starter ? 1 : AtlasNodeArt.Tier(node);
        DrawNode(new Vector2(47, 77), AtlasNodeArt.Size(tier) * .85f, branch, tier, owned, atlas.Ready(branch, node), true, node);
        int bridgeStep = GrandAtlas.BridgePosition(node);
        string position = bridgeStep > 0 && bridgeStep < GrandAtlas.BridgeSegments
            ? $"Middle bridge · {bridgeStep}/{GrandAtlas.BridgeSegments - 1}"
            : starter ? "Starter star · Step 1" : GrandAtlas.IsKeystone(node)
                ? $"Keystone · After step {GrandAtlas.KeystoneStep}"
                : $"{(GrandAtlas.IsSecondary(node) ? "Secondary node" : GrandAtlas.IsLink(node) ? "Connector" : "Minor node")} · Step {GrandAtlas.Step(node)}/{GrandAtlas.KeystoneStep}";
        Text(new Rect(91, 50, 243, 26), position, detail, Color.Lerp(Tint(branch), AtlasBoardSkin.Light, .30f));
        Text(new Rect(91, 72, 245, 50), atlas.NodeName(branch, node), heading, AtlasBoardSkin.Gold);
        var sections = new List<AtlasTextSection>();
        float contentTop = 129f;
        if (castable)
        {
            DrawKeystoneRankTabs();
            string description = fusion.PaladinDescription(art, rankPreview, GameData.PlayerStats);
            sections.Add(new AtlasTextSection("Spell effects", AtlasTextSection.LinesOf(description)));
            if (FusionGameplay.PaladinExpansionMilestones(art).Length > 0)
                sections.Add(new AtlasTextSection("Tier perks", FusionGameplay.PaladinExpansionMilestones(art)
                    .Select((perk, i) => $"+{2 + 2 * i} {perk}").ToArray()));
            sections = KeystoneDescriptionSections(sections, fusion.PaladinSpell(art), GameData.PlayerStats).ToList();
            contentTop += 30;
        }
        else if (starter) sections.Add(new AtlasTextSection("Starter perk", FusionGameplay.PaladinStarDescription(art)));
        else
        {
            sections.Add(new AtlasTextSection("Node bonuses", PaladinConstellations.Rewards(branch, node).Select(reward => reward.ToString()).ToArray()));
            var linked = SpellConstellations.SpellsForNode(GameData.PlayerStats?.CharacterClass, branch, node)
                .Select(spell => spell.SpellName).ToArray();
            if (linked.Length > 0) sections.Add(new AtlasTextSection("Unlocks tier perks for", linked));
        }

        float actions = height - (castable ? 127 : 68);
        DrawTextSections(new Rect(19, contentTop, 317, actions - contentTop - 14), ref nodeScroll, sections);

        int pathCost = atlas.PurchasePath(branch, node).Length;
        Text(new Rect(19, actions - 13, 318, 24),
            $"{(owned ? "Allocated" : $"Path {pathCost} pts")} · {atlas.Count(branch)}/{GrandAtlas.NodeCount} nodes · Family {atlas.FamilyPointsLeft(GrandAtlas.MotherOf(branch))} pts left",
            detail, AtlasBoardSkin.Muted);
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && !owned && atlas.CanAffordPath(branch, pathCost);
        if (GUI.Button(new Rect(20, actions + 13, 152, 27), owned ? "Allocated"
            : pathCost > 1 ? $"Allocate path · {pathCost} pts" : "Allocate · 1 pt", theme.Action))
            AllocatePaladinSelectedNode();
        GUI.enabled = enabled && atlas.CanRefund(branch, node);
        if (GUI.Button(new Rect(180, actions + 13, 152, 27), "Refund", theme.Tab))
            UpdatePaladinAtlas(a => a.Refund(branch, node));
        GUI.enabled = enabled;

        if (!castable)
        {
            if (GrandAtlas.IsSecondary(node) && SpellConstellations.SpellsForNode(GameData.PlayerStats?.CharacterClass, branch, node).Any()
                && GUI.Button(new Rect(20, actions + 46, 312, 22), "Browse spell tiers", theme.Tab))
                OpenSpellCatalog(new SpellDestination(branch, node));
            return;
        }
        GUI.enabled = enabled && owned;
        if (GUI.Button(new Rect(20, actions + 48, 150, 25), "Cast", theme.Tab))
            fusion.CastPaladinArt(art);
        int rank = fusion.PaladinRank(art);
        int copies = fusion.PaladinScrollCount(art);
        int cost = FusionLedger.CopyCost(rank);
        GUI.enabled = enabled && cost > 0 && copies >= cost;
        if (GUI.Button(new Rect(180, actions + 48, 152, 25), cost > 0 ? $"Fuse · {copies}/{cost} scrolls" : "Maximum rank", theme.Tab))
        {
            if (fusion.FusePaladinArt(art, all: false)) ResetKeystoneRankPreview();
        }
        if (GUI.Button(new Rect(20, actions + 80, 312, 25), "Fuse all matching scrolls", theme.Tab))
        {
            if (fusion.FusePaladinArt(art, all: true)) ResetKeystoneRankPreview();
        }
        GUI.enabled = enabled;
    }

    private bool UpdatePaladinAtlas(Func<GrandAtlas, bool> change)
    {
        if (!fusion.ChangePaladinAtlas(change)) return false;
        atlas = worldroot.CurrentAtlas;
        return true;
    }

    private bool AllocatePaladinSelectedNode() => UpdatePaladinAtlas(current => current.BuyPath(branch, node));

#if PALADIN_FIXTURE
    private void SelectPaladinMapNode(FusionGameplay.PaladinArt art, bool starter)
    {
        SelectBranch(PaladinConstellations.ArtBranch(art));
        SelectNode(starter ? PaladinConstellations.StarterNode : PaladinConstellations.ArtNodeOf(art));
    }

    private void OpenPaladinMapGroup(int group) =>
        SelectBranch(group < 0 ? -1 : PaladinConstellations.ArtBranch((FusionGameplay.PaladinArt)group));

    private bool AllocateSelectedPaladinPath() => AllocatePaladinSelectedNode();
    private bool AllocateSelectedPaladinStar() => AllocatePaladinSelectedNode();
#endif
}
