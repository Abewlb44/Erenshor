using System.Collections.Generic;
using AscendantRealms;
using UnityEngine;

// The "Class guide" sheet in the Grand Atlas: how constellations work, with a page for each class that has them.
public partial class AscendantRealmsPlugin
{
    private enum GuideClass { Druid, Paladin, Reaver }

    private static readonly string[] GuideClassNames = { "Druid", "Paladin", "Reaver" };
    private bool showClassGuide;
    private GuideClass guideClass;
    private Vector2 classGuideScroll;
    private bool comboSheet;

    private void OpenClassGuide()
    {
        showSpellCatalog = showPaladinSkills = false;
        showClassGuide = true;
        guideClass = atlas != null && atlas.IsPaladin ? GuideClass.Paladin : atlas != null && atlas.IsReaver ? GuideClass.Reaver : GuideClass.Druid;
        classGuideScroll = Vector2.zero;
    }

    private void DrawClassGuide()
    {
        var panel = AtlasLayout.Board;
        panel.xMax = AtlasLayout.Sidebar.xMax;
        skin.Panel(panel);
        GUI.BeginGroup(panel);
        try
        {
            PanelHeading("Class guide", panel.width);
            if (GUI.Button(new Rect(150, 11, 128, 26), "Constellations", comboSheet ? theme.Tab : theme.ActiveTab)) { comboSheet = false; classGuideScroll = Vector2.zero; }
            if (GUI.Button(new Rect(284, 11, 98, 26), "Combos", comboSheet ? theme.ActiveTab : theme.Tab)) { comboSheet = true; classGuideScroll = Vector2.zero; }
            for (int i = 0; i < GuideClassNames.Length; i++)
            {
                var style = (int)guideClass == i ? theme.ActiveTab : theme.Tab;
                if (GUI.Button(new Rect(panel.width - 480 + i * 104, 11, 98, 26), GuideClassNames[i], style) && (int)guideClass != i)
                {
                    guideClass = (GuideClass)i;
                    classGuideScroll = Vector2.zero;
                }
            }
            if (GUI.Button(new Rect(panel.width - 141, 11, 124, 26), "Back to map")) showClassGuide = false;
            if (comboSheet) DrawComboSheet(panel, (ClassCombos.Folk)System.Enum.Parse(typeof(ClassCombos.Folk), guideClass.ToString()));
            else DrawTextSections(new Rect(20, 54, panel.width - 40, panel.height - 66), ref classGuideScroll, GuideSections(guideClass));
        }
        finally { GUI.EndGroup(); }
    }

    private static IEnumerable<AtlasTextSection> GuideSections(GuideClass which)
    {
        foreach (var section in ClassSections(which)) yield return section;
        yield return new AtlasTextSection("Combos", ClassCombos.Guide(which.ToString()));
        foreach (var section in SharedSections()) yield return section;
    }

    private static IEnumerable<AtlasTextSection> SharedSections()
    {
        yield return new AtlasTextSection("Earning points",
            "You earn 2 points for every level you gain, up to level 35 (68 points).",
            "From level 35, experience keeps earning points: 1 point per 46,240 experience, up to 256 points in all.",
            "The header shows points available and points earned out of 256.");
        yield return new AtlasTextSection("The board",
            "Your board has 20 constellations in 4 families of 5. Each family's large anchor constellation names it.",
            "Every constellation has 32 nodes and every node costs 1 point. A node can be taken once a neighbouring node is yours; each constellation starts from its root.",
            "Selecting a node shows \"Path N pts\": the cheapest chain of nodes that reaches it. \"Allocate path\" takes the whole chain at once.",
            "Minor nodes give +5 to one stat, larger nodes +10, and the greater nodes three bonuses each. Link and bridge nodes add resistances or attributes.",
            "Each constellation has two keystones, reached after step 10. Keystones give no stats: they teach that constellation's spells.");
        yield return new AtlasTextSection("Family budgets",
            "The first family you spend in becomes your Primary family and can take up to 96 points.",
            "The second and third families can take 64 points each, and the fourth 32. That is the full 256.",
            "\"Family N pts left\" on a node shows what its family can still take. Refunding every point in a family frees its place in this order.");
        yield return new AtlasTextSection("Refunds",
            "Refunding a node is free, as long as no other node you own depends on it. A root is refunded last.",
            "\"Reset talents\" refunds every point at once, also for free.");
        yield return new AtlasTextSection("Keystone spells and fusion",
            "Allocate a keystone to learn its spell; \"Cast\" uses it from the board.",
            "Enemies drop upgrade scrolls. Fusing scrolls raises a keystone from +0 to +10 (60 copies in all: 1, 2, 3, 4, 6, 7, 8, 9, 10 and 10 per rank). \"Fuse all matching scrolls\" spends every copy you hold.",
            "Each keystone gains a perk at +2, +4, +6, +8 and +10; its node lists them.");
        yield return new AtlasTextSection("Spell tiers",
            "Your class's own spells are linked to greater nodes that match their nature (fire, frost, healing, pets and so on) and their level.",
            "A spell's tier perks work once you own its linked node and the spell is fused to +2 or more (spell scrolls cost twice as many copies). More perks open at +4, +6, +8 and +10.",
            "\"Find spell tiers\" shows where any spell is linked; \"Unlocked tiers\" lists the linked spells whose nodes you own.");
    }

    private static IEnumerable<AtlasTextSection> ClassSections(GuideClass which)
    {
        switch (which)
        {
            case GuideClass.Paladin:
                yield return new AtlasTextSection("Paladin families",
                    "Bastion of Soluna (defence and armour): Bastion of Soluna, Shieldbearer, Vanguard, Faithguard, Wardkeeper.",
                    "Oathblade (melee): Oathblade, Templar, Inquisitor, Sunforged, Oathsworn.",
                    "Solunarian Covenant (holy magic and healing): Solunarian Covenant, Merciful Hand, Dawnkeeper, Sanctuary, Chalice Keeper.",
                    "Twin Lights (melee and holy together): Moon Sentinel, Eclipse Watch, Sun Herald, Astral Litany, Twin Lights.");
                yield return new AtlasTextSection("Sun and Moon orbs",
                    "Build: Sun spells, keystones and skills give a Sun orb, Moon ones and heals a Moon orb. Openers give two. Anything neutral gives the colour you hold fewer of. You hold up to 5 of each, for 30 seconds after the last one.",
                    $"Spend: only Finishers use orbs, and they use all of them. Every orb adds {FusionGameplay.OrbDamagePercent}% damage. Finishers include Judgment of Reckoning, Aegis Breaker, Solstice Whirl, Celestial Smite, Moonburst and Moon Bolt II.",
                    $"Sun is offence: each Sun orb spent adds a Sunder stack, and a Sundered enemy takes {FusionGameplay.SunderStackPercent}% more damage from you per stack for 10 seconds. Moon is survival: each Moon orb spent heals you and restores mana.",
                    $"Eclipse: a Finisher cast with at least {FusionGameplay.EclipseOrbs} Sun and {FusionGameplay.EclipseOrbs} Moon orbs costs no mana and adds a Holy burst.",
                    "Example: Judgment of the Bulwark (2 Sun), Slash and Bash (1 Sun), Crescent Riposte (2 Moon), Moon Bolt (1 Moon), then Aegis Breaker as an Eclipse.");
                yield return new AtlasTextSection("Weapons",
                    "Bulwark Quake needs a shield and Sundering Tide a two-handed melee weapon. Threefold Dawnblade and Hallowed Edge need a melee weapon. Auras work with anything.",
                    "Some constellations start with a starter star whose perk is shown on its root node. \"Combat skills\" lists the Paladin's combat skills.");
                break;
            case GuideClass.Reaver:
                yield return new AtlasTextSection("Reaver families",
                    "Void Spellblade (Rend): turns Corruption into Souls with rifts, spreads and ranged harvest. Voidedge, Hexblade, Nullward, Abyssal Weave, Riftcaller.",
                    "Shadow Assassin (Reap): spends Souls on single targets, from behind and on marks. Shadowstep, Executioner, Bladeshroud, Venom Night, Phantom.",
                    "Bloodletter (Feast): trades health and Souls back and forth, and cleaves. Bloodletter, Ravager, Soulforge, Gravebreaker, Hungering Maw.",
                    "Dread Warden (Bind): turns Souls into wards, taunts and group healing. Terror, Soul Ward, Torment, Grim Vigil, Dread Bulwark.");
                yield return new AtlasTextSection("Souls and Corruption",
                    "Souls: up to 10. Each Soul you hold adds 2% Reaver damage; finishers spend them.",
                    "Corruption: up to 5 stacks per enemy. A corrupted enemy's death grants a Soul, and chaining arts from different families also grants one.");
                yield return new AtlasTextSection("Weapon styles",
                    "Every Reaver art works with any weapon; a matching style makes it stronger. Twenty arts favour each style.",
                    "Two-handed (Void and Blood): +20% damage. Void also costs 20% less mana; Blood's area strikes hit 2 more enemies.",
                    "One-handed with a shield or an off-hand weapon (Shadow and Dread): +10% damage. Shadow recharges 15% faster, and when dual-wielding your off-hand follows each strike for 25%. Dread's wards and taunts are 25% stronger.",
                    "A one-handed weapon with an empty off-hand matches neither style. Each node shows whether your equipped weapon matches its family.");
                break;
            default:
                yield return new AtlasTextSection("Druid families",
                    "Worldroot: Worldroot, Wildheart, Thornweaver, Ironbark, Eternal Grove.",
                    "Stormcaller: Stormcaller, Sunfire, Frostveil, Celestial Phoenix, Astral Serpent.",
                    "Spiritwalker: Spiritwalker, Beastlord, Bloodthorn, Earthshaper, Grovebinder.",
                    "Cosmic Sovereign: Moonwarden, Starweaver, Eclipse, Dreamwalker, Cosmic Sovereign.");
                yield return new AtlasTextSection("Pets",
                    "Wildheart, Beastlord and Grovebinder are the pet constellations. Completing all three (32 of 32 nodes each) unlocks a bonus summon.");
                yield return new AtlasTextSection("Keystones",
                    "Druid keystones are learned into your spellbook. \"Bind F9\" puts the selected keystone on a key, and \"Merge scrolls\" fuses its upgrade scrolls.",
                    "Classes without their own board use the Druid's constellations.");
                break;
        }
    }
}
