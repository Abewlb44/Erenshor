using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private void DrawReaverNodeArt(Vector2 point, float size, int constellation, int tier, bool owned, bool ready, bool selected, int index)
    {
        int tint = ReaverConstellations.ColorIndex(constellation);
        nodeArt.Draw(point, size, tint, tier, owned, ready, selected);
        if (tier == 0) return;
        Sprite icon = null;
        if (fusion != null)
        {
            // Keystones show their spell; the constellation's centre shows its first keystone; major nodes show their stat.
            int keystone = index >= 0 && GrandAtlas.IsKeystone(index) ? index : index < 0 ? 18 : -1;
            if (keystone >= 0 && FusionGameplay.TryReaverArt(constellation, keystone, out var art))
                icon = fusion.ReaverSpell(art).SpellIcon;
            else if (index >= 0 && tier >= 1)
            {
                // Stat icons are round, drawn at the Druid talent icons' size.
                icon = fusion.ReaverNodeIcon(constellation, index);
                if (icon != null) { FusionPanel.DrawIcon(icon, NodeBounds(point, size * .72f), frame: false); return; }
            }
        }
        if (icon != null) FusionPanel.DrawIcon(icon, NodeBounds(point, size * .53f), frame: false);
        else AtlasNodeArt.DrawCentered(point, size * .47f, Emblem(index >= 0 && GrandAtlas.IsKeystone(index) ? 21 : constellation), Tint(constellation));
    }

    private void DrawReaverSelectedNode(float width, float height)
    {
        PanelHeading(atlas.BranchName(branch), width);
        bool keystone = GrandAtlas.IsKeystone(node);
        bool castable = FusionGameplay.TryReaverArt(branch, node, out var art); // only keystone nodes have arts
        bool owned = atlas.Owned[branch, node];
        int tier = AtlasNodeArt.Tier(node);
        DrawNode(new Vector2(47, 77), AtlasNodeArt.Size(tier) * .85f, branch, tier, owned, atlas.Ready(branch, node), true, node);
        int bridgeStep = GrandAtlas.BridgePosition(node);
        string position = bridgeStep > 0 && bridgeStep < GrandAtlas.BridgeSegments
            ? $"Middle bridge · {bridgeStep}/{GrandAtlas.BridgeSegments - 1}"
            : keystone ? $"Keystone · After step {GrandAtlas.KeystoneStep}"
                : $"{(GrandAtlas.IsSecondary(node) ? "Secondary node" : GrandAtlas.IsLink(node) ? "Connector" : "Minor node")} · Step {GrandAtlas.Step(node)}/{GrandAtlas.KeystoneStep}";
        Text(new Rect(91, 50, 243, 26), position, detail, Color.Lerp(Tint(branch), AtlasBoardSkin.Light, .30f));
        Text(new Rect(91, 72, 245, 50), atlas.NodeName(branch, node), heading, AtlasBoardSkin.Gold);

        var sections = new List<AtlasTextSection>();
        if (castable)
        {
            sections.Add(new AtlasTextSection("Spell effects", AtlasTextSection.LinesOf(
                fusion.ReaverDescription(art, GameData.PlayerStats))));
            sections.Add(fusion.ReaverTierSection(art));
        }
        else if (keystone)
            sections.Add(new AtlasTextSection("Keystone", $"{ReaverConstellations.FamilyName(branch)} keystone. Allocate it to learn its spell."));
        else
        {
            sections.Add(new AtlasTextSection("Node bonuses", atlas.NodeRewards(branch, node).Select(reward => reward.ToString()).ToArray()));
            var linked = SpellConstellations.SpellsForNode(GameData.PlayerStats?.CharacterClass, branch, node)
                .Select(spell => spell.SpellName).ToArray();
            if (linked.Length > 0) sections.Add(new AtlasTextSection("Unlocks tier perks for", linked));
        }
        sections.Add(new AtlasTextSection("Reaver resources",
            $"Souls {fusion?.ReaverSouls ?? 0}/{FusionGameplay.MaxSouls}: each Soul held adds 2% Reaver damage; finishers spend them.",
            $"Corruption stacks up to {FusionGameplay.MaxCorruption} per enemy; a corrupted enemy's death grants a Soul.",
            "Weapon: " + FusionGameplay.ReaverStyleName() + "."));

        float actions = height - (castable ? 130 : 68);
        DrawTextSections(new Rect(19, 129, 317, actions - 129 - 14), ref nodeScroll, sections);

        int pathCost = atlas.PurchasePath(branch, node).Length;
        Text(new Rect(19, actions - 13, 318, 24),
            $"{(owned ? "Allocated" : $"Path {pathCost} pts")} · {atlas.Count(branch)}/{GrandAtlas.NodeCount} nodes · Family {atlas.FamilyPointsLeft(GrandAtlas.MotherOf(branch))} pts left",
            detail, AtlasBoardSkin.Muted);
        bool enabled = GUI.enabled;
        bool canChange = worldroot != null && worldroot.HasActiveCharacter;
        GUI.enabled = enabled && canChange && !owned && atlas.CanAffordPath(branch, pathCost);
        if (GUI.Button(new Rect(20, actions + 13, 152, 27), owned ? "Allocated"
            : pathCost > 1 ? $"Allocate path · {pathCost} pts" : "Allocate · 1 pt", theme.Action))
            status = UpdateReaverAtlas(current => current.BuyPath(branch, node))
                ? $"{pathCost} {(pathCost == 1 ? "node" : "nodes")} allocated." : "Path unavailable.";
        GUI.enabled = enabled && canChange && atlas.CanRefund(branch, node);
        if (GUI.Button(new Rect(180, actions + 13, 152, 27), "Refund", theme.Tab))
            status = UpdateReaverAtlas(current => current.Refund(branch, node)) ? "Node refunded." : "Node unavailable.";
        GUI.enabled = enabled;
        if (castable)
        {
            GUI.enabled = enabled && owned && fusion != null;
            if (GUI.Button(new Rect(20, actions + 48, 150, 25), "Cast", theme.Tab) && !fusion.CastReaverArt(art))
                status = fusion.Status;
            int rank = fusion?.ReaverRank(art) ?? 0;
            int copies = fusion?.ReaverScrollCount(art) ?? 0;
            int cost = FusionLedger.CopyCost(rank);
            GUI.enabled = enabled && fusion != null && cost > 0 && copies >= cost;
            if (GUI.Button(new Rect(180, actions + 48, 152, 25), cost > 0 ? $"Fuse · {copies}/{cost} scrolls" : "Maximum rank", theme.Tab))
                status = fusion.FuseReaverArt(art, all: false) ? $"{atlas.NodeName(branch, node)} is now rank +{fusion.ReaverRank(art)}." : fusion.Status ?? "Not enough scrolls.";
            GUI.enabled = enabled && fusion != null && cost > 0 && copies > 0;
            if (GUI.Button(new Rect(20, actions + 80, 312, 25), "Fuse all matching scrolls", theme.Tab))
                status = fusion.FuseReaverArt(art, all: true) ? $"{atlas.NodeName(branch, node)} is now rank +{fusion.ReaverRank(art)}." : fusion.Status ?? "Not enough scrolls.";
            GUI.enabled = enabled;
        }
        else if (!keystone && GrandAtlas.IsSecondary(node)
            && SpellConstellations.SpellsForNode(GameData.PlayerStats?.CharacterClass, branch, node).Any()
            && GUI.Button(new Rect(20, actions + 46, 312, 22), "Browse spell tiers", theme.Tab))
            OpenSpellCatalog(new SpellDestination(branch, node));
    }

    private bool UpdateReaverAtlas(Func<GrandAtlas, bool> change)
    {
        if (worldroot == null || !worldroot.ChangeAtlas(current => current.IsReaver && change(current))) return false;
        worldroot.Refresh();
        FusionGameplay.RefreshKeystoneBook();
        atlas = worldroot.CurrentAtlas;
        return true;
    }
}
