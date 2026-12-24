using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Every value the equipment panel does not show. Each line reads the same calculation the game itself uses for a hit, a cast
    // or a heal, so the sheet cannot say one thing and combat do another.
    internal static class StatSheet
    {
        internal readonly struct Row
        {
            internal readonly string Name, Value, Detail;
            internal readonly bool Idle;
            internal readonly Color? Tint;
            internal Row(string name, string value, bool idle, string detail, Color? tint = null) { Name = name; Value = value; Idle = idle; Detail = detail; Tint = tint; }
        }

        internal sealed class Group
        {
            internal string Title;
            internal readonly List<Row> Rows = new List<Row>();

            internal void Percent(string name, float value, string detail, Color? tint = null, bool signed = true) =>
                Rows.Add(new Row(name, (signed && value > 0f ? "+" : "") + value.ToString("0.#") + "%", Mathf.Abs(value) < .05f, detail, tint));
            internal void Flat(string name, float value, string detail, string unit = "", bool signed = true) =>
                Rows.Add(new Row(name, (signed && value > 0f ? "+" : "") + value.ToString("#,0.#") + unit, Mathf.Abs(value) < .05f, detail));
            internal void Line(string name, string value, string detail, bool idle = false) => Rows.Add(new Row(name, value, idle, detail));
        }

        private static readonly (AtlasStat Stat, string Name, string Hue)[] Schools =
        {
            (AtlasStat.FireDamage, "Fire", "#FF8A4A"), (AtlasStat.FrostDamage, "Frost", "#8FD8FF"), (AtlasStat.LightningDamage, "Lightning", "#FFE36B"),
            (AtlasStat.WaterDamage, "Water", "#5FB4FF"), (AtlasStat.PoisonDamage, "Poison", "#9BE05A"), (AtlasStat.ArcaneDamage, "Arcane", "#E08CFF"),
            (AtlasStat.MagicDamage, "Magic", "#B9A2FF"), (AtlasStat.VoidDamage, "Void", "#A277F0"), (AtlasStat.BloodDamage, "Blood", "#FF6B78")
        };
        private static readonly AccessTools.FieldRef<Stats, float> RunSpeed = AccessTools.FieldRefAccess<Stats, float>("actualRunSpeed");
        private static readonly AccessTools.FieldRef<Stats, float> WeaponHaste = AccessTools.FieldRefAccess<Stats, float>("seWeapHaste");

        internal const string SingleSpells = "Damage by spell";

        internal static List<Group> Read(Stats player, GrandAtlas atlas, FusionGameplay fusion)
        {
            var groups = new List<Group>();
            if (player?.Myself == null || atlas == null || !FusionTestSession.IsActive(player)) return groups;
            Group Add(string title) { var group = new Group { Title = title }; groups.Add(group); return group; }
            float Worn(EquipmentEnchantments.Kind kind) => EquipmentEnchantments.Bonus(player, kind);
            float Raw(EquipmentEnchantments.Kind kind) => EquipmentEnchantments.RawBonus(player, kind);
            float Aura(FusionGameplay.AuraStat stat) => FusionGameplay.AuraStatFor(player, stat);
            float progress = RebirthBonuses.Progress(player);
            var caster = player.Myself;
            int tier = HeroicRewards.ActiveTier;

            var all = Add("All damage");
            all.Percent("All damage", RebirthBonuses.DamagePercent(player), "Raises every hit you and your pets land, on top of the bonuses below. From rebirths and enchantments.");
            all.Percent("Damage to your target", Worn(EquipmentEnchantments.Kind.Focused), "From Focused gear.");
            all.Percent("Proc chance", 10f * (DungeonGearBonuses.AdjustProcChance(10f, player) - 10f), "How much more often weapon and gear effects trigger. A 10% proc with +50% here triggers 15% of the time.");

            var physical = Add("Physical");
            physical.Percent("Physical damage", WorldrootGameplay.PhysicalDamagePercent(player) + SquiresDiscipline.MeleeDamagePercent(player) + AdventurersGrit.MeleeDamagePercent(player),
                "Raises weapon hits, and the skills and spells that deal physical damage.");
            physical.Flat("Weapon damage", Worn(EquipmentEnchantments.Kind.Striking) + atlas.WorldrootMeleeDamage(), "Added to every weapon hit.");
            physical.Percent("Critical chance", CriticalChanceSheet.Melee(player), "Chance for a weapon hit to be critical: Dexterity, class, gear and rebirths together. Limit 90%.", signed: false);
            physical.Percent("Critical damage", 100f * (RebirthBonuses.MeleeCriticalMultiplier(player) * (1f + Aura(FusionGameplay.AuraStat.CritDamage) / 100f)), "What a critical weapon hit deals, compared with a normal one.", signed: false);
            physical.Percent("Attack speed", WeaponHaste(player), "Weapon haste after diminishing returns.");
            physical.Percent("Armor penetration", player.ArmorPenPercentage, "The share of an enemy's armor your physical hits ignore.");
            physical.Percent("Extra strike", Worn(EquipmentEnchantments.Kind.Flurry), "Added to your class's own chance to strike again.");
            physical.Percent("Holy strike", Worn(EquipmentEnchantments.Kind.Holy), "Share of each weapon hit dealt again as holy damage.");
            physical.Percent("Slow on hit", Worn(EquipmentEnchantments.Kind.Hamstring), "Weapon hits slow the enemy by this much for 3 seconds. Bosses are immune.");

            var spells = Add("Spells");
            float spellPower = WorldrootGameplay.StackedSpellDamage(player, "-", false);
            spells.Percent("Spell damage", spellPower, "Raises every spell, whatever its school.");
            spells.Percent("Damage over time", WorldrootGameplay.StackedSpellDamage(player, "-", true), "Raises burns, poisons, bleeds and other lasting damage. A third of your spell damage is already counted in it.");
            spells.Percent("Critical chance", CriticalChanceSheet.DirectSpell(player), "Chance for a direct spell to be critical. Limit 75%.", signed: false);
            spells.Percent("Critical damage", 100f * RebirthBonuses.CriticalMultiplier(1.5f, player), "What a critical spell deals, compared with a normal one.", signed: false);
            spells.Percent("Spell penetration", RebirthBonuses.SpellPenetration(player), "The share of an enemy's resistance your spells ignore.");
            spells.Percent("Cast speed", WorldrootGameplay.CastSpeed(player), "How much shorter your casts are, after diminishing returns.");
            float pause = 100f - 100f * WorldrootGameplay.ApplyTimingCurve(1f, 1f - (atlas.RawPassive(AtlasStat.Recovery) + 2f * progress) / 100f, AtlasStat.Recovery, player);
            spells.Percent("Shared cooldown", -pause, "How much shorter the pause between two abilities is.");
            spells.Percent("Spell range", Worn(EquipmentEnchantments.Kind.Farcast) + RebirthBonuses.RangePercent(player), "Added range on targeted spells.");
            spells.Percent("Mana cost", -100f + WorldrootGameplay.DiscountedManaPercent(player), "What your spells cost, compared with their listed price.");

            var schools = Add("Spell schools");
            foreach (var (stat, name, hue) in Schools)
            {
                ColorUtility.TryParseHtmlString(hue, out var tint);
                schools.Percent(name, WorldrootGameplay.StackedSpellDamage(player, "-", false, stat), $"{name} spells deal this much more: your spell damage ({spellPower:0.#}%) plus the {name.ToLowerInvariant()} bonus ({WorldrootGameplay.SpellSchoolDamage(player, stat)}%).", tint);
            }
            schools.Percent("Elemental spells", Worn(EquipmentEnchantments.Kind.Primal), "On top of the school, for every spell of the elemental damage type.");

            var single = Add(SingleSpells);
            if (fusion != null)
                foreach (var raise in fusion.SpellRaises(player)) single.Percent(raise.Name, raise.Percent, raise.Detail);
            if (single.Rows.Count == 0) single.Line("No bonus found yet", "", "a spell is listed here once gear, a class signature, your Atlas or a fusion rank raises its damage.", idle: true);

            var defence = Add("Defence");
            float guard = atlas.Passive(AtlasStat.Guard) + Raw(EquipmentEnchantments.Kind.Guardian);
            defence.Percent("Damage taken", -RebirthBonuses.SharedGuard(guard, progress), "Everything that hits you deals this much less, before armor and resistances.");
            defence.Percent("Block chance", DungeonLoot.BlockChance(), "Chance to halve a physical hit.");
            defence.Percent("Dodge", Worn(EquipmentEnchantments.Kind.Elusive), "Added to the chance your Agility gives.");
            defence.Percent("Armor bonus", atlas.Passive(AtlasStat.Armor), "Already part of the armor on the equipment panel.");
            defence.Percent("Stun resistance", Worn(EquipmentEnchantments.Kind.Steadfast), "Chance to shrug off a stun.");
            defence.Flat("Damage returned", player.GetCurrentDS(), "Dealt to an enemy each time it hits you in melee.");
            defence.Percent("Threat", Worn(EquipmentEnchantments.Kind.Defiant), "How much more your attacks and heals hold an enemy's attention.");

            var resist = Add("Resistance in practice");
            string where = tier > 0 ? $"an enemy of your level on Tier {tier}" : "an enemy of your level";
            void Resist(string name, int total) => resist.Percent(name, DefensePressure.EffectiveResistPercent(total, player.Level, tier, progress),
                $"What {total} resistance takes off a {name.ToLowerInvariant()} hit from {where}. Limit {RebirthBonuses.ResistanceCap(progress):0.#}%.", signed: false);
            Resist("Magic", player.GetCurrentMR());
            Resist("Elemental", player.GetCurrentER());
            Resist("Poison", player.GetCurrentPR());
            Resist("Void", player.GetCurrentVR());

            var healing = Add("Healing");
            var (healCritical, exceptional) = HealingCriticals.Chances(caster, false);
            healing.Percent("Healing", WorldrootGameplay.SpellHealingPercent(caster.MyStats, 0), "Raises every heal you cast. A third of your spell damage is already counted in it.");
            healing.Percent("Healing critical", healCritical, "Chance for a heal to be critical.", signed: false);
            healing.Percent("Exceptional heal", exceptional, "Chance for a heal far above a critical one.", signed: false);
            healing.Percent("Life steal", progress > 0f ? RebirthBonuses.LifeSteal(Raw(EquipmentEnchantments.Kind.Vampiric), progress) : Worn(EquipmentEnchantments.Kind.Vampiric), "Share of weapon damage returned to you as health.");
            healing.Flat("Health per hit", progress > 0f ? RebirthBonuses.HealthOnHit(Raw(EquipmentEnchantments.Kind.Restoring), progress) : Worn(EquipmentEnchantments.Kind.Restoring), "Restored by each weapon hit that deals damage.");
            healing.Flat("Mana per hit", progress > 0f ? RebirthBonuses.ManaOnHit(Raw(EquipmentEnchantments.Kind.Siphoning), progress) : Worn(EquipmentEnchantments.Kind.Siphoning), "Restored by each weapon hit that deals damage.");

            var vitals = Add("Health, mana and movement");
            vitals.Percent("Maximum health", WorldrootGameplay.CombinedBonus(player, AtlasStat.Health, EquipmentEnchantments.Kind.Fortified), "Already part of your health.");
            vitals.Percent("Maximum mana", WorldrootGameplay.CombinedBonus(player, AtlasStat.Mana, EquipmentEnchantments.Kind.Mindful), "Already part of your mana.");
            vitals.Percent("Health regeneration", WorldrootGameplay.RegenBonus(player, AtlasStat.Regeneration), "Already part of the regeneration on the equipment panel.");
            vitals.Percent("Mana regeneration", WorldrootGameplay.RegenBonus(player, AtlasStat.ManaRegeneration), "Already part of the regeneration on the equipment panel.");
            vitals.Flat("Stamina", player.CurrentMaxStamina, "How long you can sprint and jump.", signed: false);
            vitals.Percent("Movement speed", player.RunSpeed > 0f ? 100f * RunSpeed(player) / player.RunSpeed : 100f, "Compared with your normal running speed.", signed: false);
            vitals.Percent("Experience", 100f * (RebirthBonuses.XpMultiplier(player) - 1f), "Extra experience from kills.");

            var buffs = Add("Buffs and auras");
            buffs.Percent("Buff strength", WorldrootGameplay.CombinedBonus(player, AtlasStat.BuffPotency, EquipmentEnchantments.Kind.Spellwoven), "How much stronger the buffs you cast are.");
            buffs.Percent("Buff duration", WorldrootGameplay.CombinedBonus(player, AtlasStat.BuffDuration, EquipmentEnchantments.Kind.Lingering), "How much longer the buffs you cast last.");
            buffs.Percent("Aura strength", atlas.Passive(AtlasStat.AuraPotency) + Mathf.RoundToInt(3f * progress), "How much stronger your auras are.");

            var pets = Add("Pets");
            pets.Percent("Pet damage", WorldrootGameplay.CombinedBonus(player, AtlasStat.CompanionDamage, EquipmentEnchantments.Kind.Beastmaster) + FusionGameplay.PetLevelDamage(player), "Raises what your pets deal, spells included.");
            pets.Percent("Pet damage taken", -RebirthBonuses.SharedGuard(atlas.Passive(AtlasStat.CompanionGuard) + Raw(EquipmentEnchantments.Kind.Guardian), progress), "Everything that hits your pets deals this much less.");
            pets.Percent("Pet health", DungeonLoot.PetBonus(DungeonLoot.PetStat.Health), "From gear.");
            pets.Percent("Pet speed", DungeonLoot.PetBonus(DungeonLoot.PetStat.Haste), "Attack and cast speed.");
            float petCritical = DungeonLoot.PetBonus(DungeonLoot.PetStat.Critical);
            pets.Percent("Pet critical chance", petCritical, "Chance for a pet's hit to be critical.");
            pets.Percent("Pet critical damage", 150f + DungeonLoot.PetBonus(DungeonLoot.PetStat.CriticalDamage), "What a pet's critical hit deals, compared with a normal one.", signed: false);
            pets.Percent("Pet life steal", DungeonLoot.PetBonus(DungeonLoot.PetStat.Leech), "Share of a pet's damage that heals it.");

            var role = Add(player.CharacterClass != null ? $"{player.CharacterClass.DisplayName} bonuses" : "Class bonuses");
            foreach (var (name, value) in new[] { ("Strength", player.StrScaleMod), ("Dexterity", player.DexScaleMod), ("Agility", player.AgiScaleMod), ("Endurance", player.EndScaleMod),
                ("Intelligence", player.IntScaleMod), ("Wisdom", player.WisScaleMod), ("Charisma", player.ChaScaleMod) }.OrderByDescending(entry => entry.Item2))
                role.Percent(name + " scaling", value, $"How much of your {name} your class turns into power. The highest is what your class wants most."
                    + (name is "Strength" or "Dexterity" ? $" In weapon swings, the part above {FusionGameplay.SwingFullValue:0} counts less and less." : ""), signed: false);
            if (atlas.IsReaver && fusion != null)
            {
                role.Percent("Reaver damage", fusion.ReaverDamagePercent, "Raises every Reaver art: Souls held, Blood Pact and Reaper's Ascension together. A matching weapon style adds to it for its own arts.");
                role.Percent("Soul bonus", FusionGameplay.HeldSoulPercent * fusion.ReaverSouls, $"{fusion.ReaverSouls} of {FusionGameplay.MaxSouls} Souls held. Each one raises Reaver spells by {FusionGameplay.HeldSoulPercent:0.#}%.");
            }
            foreach (var (stat, name) in new[] { (FusionGameplay.AuraStat.Damage, "holy, fire and physical damage"), (FusionGameplay.AuraStat.Healing, "healing"), (FusionGameplay.AuraStat.CastHaste, "cast speed"), (FusionGameplay.AuraStat.AttackHaste, "attack speed"),
                (FusionGameplay.AuraStat.AttackBonus, "attack"), (FusionGameplay.AuraStat.SpellCrit, "spell critical"), (FusionGameplay.AuraStat.CritChance, "critical chance"), (FusionGameplay.AuraStat.Resonance, "resonance") })
                if (Aura(stat) > 0f) role.Flat("Aura: " + name, Aura(stat), "From the Paladin aura you stand in.");
            var signatures = DungeonLoot.ActiveSignatureLines(player).ToArray();
            foreach (var (name, value) in signatures) role.Percent(name, value, "From the class signature on your gear.");
            return groups;
        }
    }
}

// The "Stats" page of the Ascendant window, also opened from the inventory.
public partial class AscendantRealmsPlugin
{
    private bool showStatSheet, statsHideIdle;
    private List<StatSheet.Group> statGroups;
    private float statsReadAt;
    private Vector2 statsScroll;
    private GUIStyle statName, statValue;

    internal void ShowStatSheetForTest(bool show, float scroll = 0f)
    {
        open = false;
        if (!show) return;
        OpenInventoryWorkspace(StatsPage);
        statsReadAt = 0f;
        statsScroll = new Vector2(0f, scroll);
    }

    private void DrawStatSheet()
    {
        var player = GameData.PlayerStats;
        statName ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleLeft, wordWrap = false };
        statValue ??= new GUIStyle(theme.ResourceAmount) { alignment = TextAnchor.MiddleRight };
        if (statGroups == null || Time.unscaledTime >= statsReadAt)
        {
            statsReadAt = Time.unscaledTime + .5f;
            statGroups = StatSheet.Read(player, atlas, fusion);
        }
        skin.Panel(new Rect(18, 68, 1164, 653));
        AtlasBoardSkin.Header(new Rect(21, 71, 1158, 41));
        Text(new Rect(40, 73, 700, 37), player != null ? $"{player.MyName} · level {player.Level} {player.CharacterClass?.DisplayName}" : "Stats", heading, AtlasBoardSkin.Light);
        if (GUI.Button(new Rect(980, 78, 182, 26), statsHideIdle ? "Show every stat" : "Hide unused stats", theme.Tab)) { statsHideIdle = !statsHideIdle; statsScroll = Vector2.zero; }

        // Three columns, each group going to the shortest one so far.
        const float width = 366f, gap = 12f, row = 23f;
        var heights = new float[3];
        var placed = new List<(StatSheet.Group Group, StatSheet.Row[] Rows, Rect Area)>();
        foreach (var group in statGroups)
        {
            var rows = statsHideIdle ? group.Rows.Where(entry => !entry.Idle).ToArray() : group.Rows.ToArray();
            if (rows.Length == 0) continue;
            int column = Array.IndexOf(heights, heights.Min());
            float height = 38f + rows.Length * row;
            placed.Add((group, rows, new Rect(column * (width + gap), heights[column], width, height)));
            heights[column] += height + 10f;
        }
        string explain = null;
        var view = new Rect(32, 120, 1140, 548);
        float total = Mathf.Max(view.height, heights.Max());
        statsScroll = GUI.BeginScrollView(view, statsScroll, new Rect(0, 0, view.width - 18f, total));
        try
        {
            foreach (var (group, rows, area) in placed)
            {
                skin.Panel(area);
                Text(new Rect(area.x + 13, area.y + 5, width - 26, 24), group.Title, theme.RowName, AtlasBoardSkin.Gold);
                AtlasBoardSkin.Rule(area.x + 10, area.y + 29, width - 20);
                for (int i = 0; i < rows.Length; i++)
                {
                    var line = new Rect(area.x + 8, area.y + 32 + i * row, width - 16, row);
                    if (line.Contains(Event.current.mousePosition))
                    {
                        explain = $"{rows[i].Name}: {rows[i].Detail}";
                        AtlasBoardSkin.Fill(line, new Color(1f, .8f, .4f, .10f));
                    }
                    Text(new Rect(line.x + 6, line.y, 236, row), rows[i].Name, statName, rows[i].Idle ? AtlasBoardSkin.Muted : rows[i].Tint ?? AtlasBoardSkin.Light);
                    Text(new Rect(line.x + 214, line.y, line.width - 220, row), rows[i].Value, statValue, rows[i].Idle ? AtlasBoardSkin.Muted : rows[i].Tint ?? AtlasBoardSkin.Gold);
                }
            }
        }
        finally { GUI.EndScrollView(); }
        AtlasBoardSkin.Rule(32, 673, 1136);
        Text(new Rect(40, 678, 1120, 38), explain ?? "Point at a stat to see what it does and where it comes from. The numbers are the ones your hits, casts and heals use right now.", journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft }, explain == null ? AtlasBoardSkin.Muted : AtlasBoardSkin.Light);
    }
}
