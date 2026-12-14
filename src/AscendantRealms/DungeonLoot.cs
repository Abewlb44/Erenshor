using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        private const string KrakengardPrefix = "ar_krk_";
        private const string TombPrefix = "ar_itb_";
        private static readonly string[] TierNames =
        {
            "Harborwatch", "Saltforged", "Tidewall", "Reefguard", "Deepwatch",
            "Stormbreak", "Dreadwake", "Trenchward", "Leviathan", "Thronebreaker"
        };
        private static readonly Color32[] Metals =
        {
            new Color32(148, 127, 95, 255), new Color32(132, 151, 158, 255),
            new Color32(94, 135, 140, 255), new Color32(92, 113, 92, 255),
            new Color32(79, 105, 133, 255), new Color32(155, 139, 103, 255),
            new Color32(124, 92, 96, 255), new Color32(72, 81, 115, 255),
            new Color32(105, 139, 130, 255), new Color32(164, 143, 107, 255)
        };

        private sealed class Family
        {
            internal readonly string Name;
            internal readonly string Title;
            internal readonly bool Boss;
            internal Family(string name, string title, bool boss = false)
            {
                Name = name;
                Title = title;
                Boss = boss;
            }
        }

        private sealed class DungeonTable
        {
            internal string Scene, Prefix, Name;
            internal Family[] Families;
            internal string[] Tiers, GearNames;
            internal Func<int, int, int, int> PreferredGear;
            internal float BudgetScale = 1f;
            internal int BaseItemLevel;
        }

        // Array positions are part of saved item IDs. Append future families and bases.
        private static readonly Family[] Families =
        {
            new Family("Overseer Orlok", "Overseer's", true),
            new Family("Molorai Captain Sigrid", "Captain's", true),
            new Family("Molorai Brewmistress", "Brewmistress's", true),
            new Family("Molorai Archivist", "Archive", true),
            new Family("Molorai Chef", "Galley", true),
            new Family("Molorai Jailor", "Gaoler's", true),
            new Family("Molorai Spiritist", "Spiritkeeper's", true),
            new Family("Molorai Archmage", "Arcanum"),
            new Family("Molorai Attack Dog", "Kennel"),
            new Family("Molorai Bodyguard", "Honor Guard"),
            new Family("Molorai Militia Arcanist", "Militia Arcanum"),
            new Family("Molorai Militia Druid", "Militia Grove"),
            new Family("Molorai Militia Warrior", "Militia Vanguard"),
            new Family("Molorai Veteran", "Veteran's"),
            new Family("Molorai Militia Archmage", "Militia Spellguard")
        };
        private static readonly DungeonTable Krakengard = new DungeonTable
        {
            Scene = "Krakengard", Prefix = KrakengardPrefix, Name = "Old Krakengard",
            Families = Families, Tiers = TierNames, PreferredGear = PreferredBaseIndex
        };
        private static readonly DungeonTable[] Tables = { Krakengard, CreateIslandTomb(), CreateBonepits() };

        private sealed class GearBase
        {
            internal readonly string Template;
            internal readonly string Name;
            internal readonly bool Universal;
            internal GearBase(string template, string name, bool universal = false)
            {
                Template = template;
                Name = name;
                Universal = universal;
            }
        }

        private static readonly GearBase[] Bases =
        {
            new GearBase("Anointed Sword", "Saber"),
            new GearBase("Wand of Air", "Stormglass Wand"),
            new GearBase("Molorai Bow", "Longbow"),
            new GearBase("Whipsword", "Chainblade"),
            new GearBase("Molorai Lute", "War Lute"),
            new GearBase("Pathfinder's Staff", "Rootwood Staff"),
            new GearBase("Shivering Leather Skullcap", "Cap", true),
            new GearBase("Muddy Jerkin", "Coat", true),
            new GearBase("Shivering Leather Boots", "Boots", true),
            new GearBase("Polished Steel Armguards", "Armguards", true),
            new GearBase("Shivering Leather Leggings", "Greaves", true),
            new GearBase("Obsidian Bracer", "Bracer", true),
            new GearBase("Vithean Sea Salt Ring", "Signet", true),
            new GearBase("Plain Necklace", "Pendant", true),
            new GearBase("Call To Arms", "Mantle", true),
            new GearBase("Molorai Utility Belt", "War Belt", true)
        };
        private static ItemDatabase currentDatabase;
        private static readonly System.Reflection.FieldInfo CompletionQuest = AccessTools.Field(typeof(Item), "CompleteQuestOnRead");
        private static Dictionary<string, Item> templates;
        private static readonly Dictionary<string, Item> Resolved = new Dictionary<string, Item>();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemDatabase), nameof(ItemDatabase.GetItemByID), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(DungeonLoot), nameof(ResolveSavedItem)));
            DungeonWornEffects.Install(harmony);
        }

        private static (DungeonTable Table, int Family) Find(LootTable loot)
        {
            if (loot == null) return (null, -1);
            var table = Array.Find(Tables, entry => entry.Scene == loot.gameObject.scene.name);
            if (table == null) return (null, -1);
            var npc = loot.GetComponent<NPC>();
            if (npc == null || npc.SimPlayer || npc.SummonedByPlayer || npc.MiningNode || npc.TreasureChest) return (null, -1);
            return (table, Array.FindIndex(table.Families, family => string.Equals(family.Name, npc.NPCName, StringComparison.Ordinal)));
        }

        internal static bool Handles(LootTable loot, int tier) => tier > 0 && tier <= TierNames.Length && Find(loot).Family >= 0;

        internal static bool Boss(string scene, string name) =>
            Array.Find(Tables, table => table.Scene == scene)?.Families.Any(family => family.Boss && family.Name == name) == true;

        private static bool GeneratedId(string id) => id != null
            && Array.Exists(Tables, table => id.StartsWith(table.Prefix, StringComparison.Ordinal));

        internal static bool IsDungeonGear(Item item) => item != null
            && Decode(EquipmentEnchantments.OriginalId(item), out _, out _, out _, out _, out _);

        internal static bool IsProc(Spell spell) => spell?.Id != null && GeneratedId(spell.Id)
            && spell.Id.EndsWith("_proc", StringComparison.Ordinal);

        private static bool Gear(Item item) => item != null && item.RequiredSlot != Item.SlotType.General
            && item.RequiredSlot != Item.SlotType.Aura && !item.Stackable && !item.Template
            && item.TeachSpell == null && item.TeachSkill == null && item.AssignQuestOnRead == null
            && (CompletionQuest?.GetValue(item) as UnityEngine.Object) == null && !string.IsNullOrEmpty(item.Id)
            && (item.ItemLevel > 0 || item.WeaponDmg > 0 || item.Instrument)
            && !GeneratedId(item.Id) && !ProtectedProgressionDrop(item) && !ProtectedBonepitsDrop(item);

        internal static Item[] Sources(LootTable loot) =>
            new[] { loot.GuaranteeOneDrop, loot.CommonDrop, loot.UncommonDrop, loot.RareDrop, loot.LegendaryDrop, loot.UltraRareDrop }
                .Where(pool => pool != null).SelectMany(pool => pool).Where(Gear)
                .GroupBy(item => item.Id, StringComparer.Ordinal).Select(group => group.First())
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();

        private static int BaseIndex(DungeonTable table, int family, int tier, int entry)
        {
            var used = new bool[Bases.Length];
            int choice = 0;
            for (int i = 0; i <= entry; i++)
            {
                choice = table.PreferredGear(family, tier, i);
                int start = choice < 6 ? 0 : choice < 12 ? 6 : 12;
                int length = start == 12 ? 4 : 6;
                for (int offset = 0; offset < length; offset++)
                {
                    int alternative = start + (choice - start + offset) % length;
                    if (used[alternative]) continue;
                    choice = alternative;
                    break;
                }
                used[choice] = true;
            }
            return choice;
        }

        private static int PreferredBaseIndex(int family, int tier, int entry)
        {
            if (entry == 0)
            {
                // Every tier has intentional weapon sources for each playstyle.
                switch (family)
                {
                    case 0: return tier % 2 == 1 ? 0 : 3;
                    case 1: return 6 + (tier - 1) % 6;
                    case 2: return tier % 2 == 1 ? 4 : 1;
                    case 7: return 1;
                    case 9: return 4;
                    case 10: return 1;
                    case 11: return 5;
                    case 12: return tier % 2 == 1 ? 3 : 0;
                    case 13: return 2;
                    case 14: return 1;
                }
            }
            if (family == 0 && entry == 1) return 6 + (tier - 1) % 6;
            if (family == 0 && entry == 2) return 12 + (tier - 1) % 4;
            if (family == 1 && entry == 1) return 12 + tier % 4;
            int position = entry + family + (tier - 1);
            int cycle = position / 3;
            switch (position % 3)
            {
                case 0: return (cycle + family + (tier - 1) / 3) % 6;
                case 1: return 6 + (cycle + family * 2 + tier - 1) % 6;
                default: return 12 + (cycle + family * 3 + tier - 1) % 4;
            }
        }

        internal static void ReplaceRolledGear(LootTable loot, int tier)
        {
            var (table, family) = Find(loot);
            if (family < 0 || tier < 1 || tier > table.Tiers.Length || loot.ActualDrops == null
                || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var sources = Sources(loot);
            bool wyland = table.Scene == IslandTombScene && table.Families[family].Name == "Ghost of Wyland Sercher";
            bool replaced = false;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                var native = loot.ActualDrops[i];
                if (!Gear(native)) continue;
                int entry = Array.FindIndex(sources, item => item.Id == native.Id);
                if (wyland && native.ItemName == "Ring of Magic Bolt") entry = 0;
                // Equipped weapons may drop outside the six native pools.
                if (entry < 0 && native.WeaponDmg > 0) entry = sources.Length;
                if (entry < 0) continue;
                var item = Drop(table, family, tier, entry);
                if (item == null) continue;
                loot.ActualDrops[i] = item;
                loot.ActualDropsQual[i] = 1;
                replaced = true;
            }
            // Wyland's registered gear pool can be empty because vanilla awards his ring outside that pool.
            if (wyland && !replaced && !loot.ActualDrops.Exists(item => item && item.Id.StartsWith(table.Prefix, StringComparison.Ordinal)))
            {
                var relic = Drop(table, family, tier, 0);
                if (relic != null)
                {
                    loot.ActualDrops.Add(relic);
                    loot.ActualDropsQual.Add(1);
                }
            }
        }

        internal static Item Drop(int family, int tier, int entry) => Drop(Krakengard, family, tier, entry);

        private static Item Drop(DungeonTable table, int family, int tier, int entry)
        {
            if (GameData.ItemDB == null) return null;
            int gear = BaseIndex(table, family, tier, entry);
            string id = FormattableString.Invariant($"{table.Prefix}{family}_{tier}_{entry}_{gear}");
            return Resolve(GameData.ItemDB, table, id, family, tier, entry, gear);
        }

        private static bool ResolveSavedItem(ItemDatabase __instance, string __0, ref Item __result)
        {
            if (!Decode(__0, out var table, out int family, out int tier, out int entry, out int gear)) return true;
            __result = Resolve(__instance, table, __0, family, tier, entry, gear);
            return __result == null;
        }

        private static bool Decode(string id, out DungeonTable table, out int family, out int tier, out int entry, out int gear)
        {
            family = tier = entry = gear = -1;
            table = id == null ? null : Array.Find(Tables, entryTable => id.StartsWith(entryTable.Prefix, StringComparison.Ordinal));
            if (table == null) return false;
            var parts = id.Substring(table.Prefix.Length).Split('_');
            return parts.Length == 4 && Read(parts[0], 0, table.Families.Length - 1, out family)
                && Read(parts[1], 1, table.Tiers.Length, out tier) && Read(parts[2], 0, 511, out entry)
                && Read(parts[3], 0, Bases.Length - 1, out gear);
        }

        internal static int Rarity(Item item) => item?.Id != null
            && Decode(EquipmentEnchantments.OriginalId(item), out var table, out int family, out int tier, out _, out _)
            ? tier + (table.Families[family].Boss ? 1 : 0) : 0;

        private static bool Read(string value, int min, int max, out int number) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= min && number <= max;

        internal static float Budget(int tier, bool boss) =>
            1.10f * Mathf.Pow((1f + 1.5f * tier) / 2.5f, .47f) * (boss ? 1.08f : 1f);

        private static Item Resolve(ItemDatabase database, DungeonTable table, string id, int familyIndex, int tier, int entry, int gear)
        {
            if (database != currentDatabase || templates == null)
            {
                if (database.ItemDB == null || database.ItemDB.Length == 0) return null;
                currentDatabase = database;
                templates = database.ItemDB.Where(item => item != null && item.ItemName != null)
                    .GroupBy(item => item.ItemName, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First());
                Resolved.Clear();
            }
            if (Resolved.TryGetValue(id, out Item existing) && existing != null)
            {
                if (!existing.WornEffect) DungeonWornEffects.Apply(existing, table.Scene, familyIndex, tier, gear);
                return existing;
            }
            var basis = Bases[gear];
            if (!templates.TryGetValue(basis.Template, out Item template)) return null;
            var family = table.Families[familyIndex];
            var profile = new KrakengardRelicProfile(familyIndex, tier, entry, gear, family.Boss,
                table.Scene == IslandTombScene, table.Scene == BonepitsScene);
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            var paintedIcon = KrakengardArt.Gear(profile);
            if (paintedIcon != null) item.ItemIcon = paintedIcon;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.ItemName = $"{table.Tiers[tier - 1]} {family.Title} {table.GearNames?[gear] ?? basis.Name}";
            if (Enumerable.Range(0, entry).Any(previous => BaseIndex(table, familyIndex, tier, previous) == gear))
                item.ItemName += $" {entry + 1}";
            item.name = item.ItemName;
            item.Lore = $"{table.Name} · Heroic Tier {tier} · {profile.Notes}";
            item.ItemMetalPrimary = Color.Lerp(Metals[tier - 1], profile.Accent, .24f);
            item.ItemMetalSecondary = Color.Lerp(Metals[tier - 1], Color.white, family.Boss ? .33f : .16f);
            item.ItemMetalDark = Color.Lerp(Metals[tier - 1], Color.black, .45f);
            item.ItemLeatherSecondary = Color.Lerp(Metals[tier - 1], template.ItemLeatherSecondary, .62f);
            item.Unique = false;
            item.NoTradeNoDestroy = false;
            item.PlayerCannotSell = false;
            item.SimPlayersCantGet = false;
            item.RareItem = family.Boss;
            if (basis.Universal && templates.TryGetValue("Vithean Sea Salt Ring", out Item universal))
                item.Classes = new List<Class>(universal.Classes);
            item.ItemEffectOnClick = item.WornEffect = item.Aura = null;
            item.ItemSkillUse = item.TeachSkill = null;
            item.TeachSpell = null;
            item.AssignQuestOnRead = null;
            CompletionQuest?.SetValue(item, null);
            item.Relic = false;

            float budget = Budget(tier, family.Boss) * table.BudgetScale;
            int Scale(int value) => Mathf.RoundToInt(value * budget);
            item.WeaponDmg = Scale(template.WeaponDmg);
            int vitality = basis.Universal ? 14 : 9;
            int defenseTier = Math.Max(0, tier - 2);
            bool armor = gear >= 6 && gear < 12;
            // Later dungeon tiers put pressure on survivability faster than weapon output.
            int tierVitality = armor ? defenseTier * (9 + 2 * defenseTier) : basis.Universal ? 4 * defenseTier : 0;
            item.HP = Scale(template.HP + vitality) + Mathf.RoundToInt(tierVitality * table.BudgetScale);
            item.Mana = Scale(template.Mana + (gear is 1 or 4 or 5 or 7 or 13 or 14 ? 19 : 6));
            int tierArmor = table.Scene == BonepitsScene ? 6 : 3;
            item.AC = Scale(template.AC + (basis.Universal ? 3 : 0))
                + (armor ? Mathf.RoundToInt(tierArmor * defenseTier * table.BudgetScale) : 0);
            if (armor && tier >= 9) item.AC += Mathf.RoundToInt((family.Boss ? 8 : 5) * table.BudgetScale);
            if (table.BaseItemLevel > 0) item.ItemLevel = table.BaseItemLevel + tier;
            item.Str = Scale(template.Str + (gear is 0 or 3 or 9 ? 2 : 0));
            item.End = Scale(template.End + (gear is 6 or 7 or 10 ? 2 : 0));
            item.Dex = Scale(template.Dex + (gear is 2 or 3 or 11 ? 2 : 0));
            item.Agi = Scale(template.Agi + (gear is 8 or 15 ? 2 : 0));
            item.Int = Scale(template.Int + (gear is 1 or 13 ? 2 : 0));
            item.Wis = Scale(template.Wis + (gear is 5 or 13 or 14 ? 2 : 0));
            item.Cha = Scale(template.Cha + (gear is 4 or 12 ? 2 : 0));
            item.Res = Scale(template.Res);
            item.MR = Scale(template.MR + (gear is 1 or 11 ? 2 : 0));
            item.ER = Scale(template.ER + (gear is 2 or 9 ? 2 : 0));
            item.PR = Scale(template.PR + (gear is 5 or 8 ? 2 : 0));
            item.VR = Scale(template.VR + (gear is 12 or 15 ? 2 : 0));
            item.ItemValue = Mathf.Max(1, Scale(template.ItemValue));
            if (item.Instrument)
            {
                item.HarmonyMod = template.HarmonyMod + .004f * tier + (family.Boss ? .005f : 0f);
                item.DissonanceMod = template.DissonanceMod + .003f * tier + (family.Boss ? .004f : 0f);
            }
            // Native wand and bow shot effects are part of those weapon types.
            item.WeaponProcOnHit = null;
            item.WeaponProcChance = 0;
            if (item.IsWand) item.WandBoltColor = Color.Lerp(template.WandBoltColor, profile.Accent, .46f);
            profile.Apply(item);
            profile.ApplyProc(item);
            DungeonWornEffects.Apply(item, table.Scene, familyIndex, tier, gear);
            return Resolved[id] = item;
        }
    }
}
