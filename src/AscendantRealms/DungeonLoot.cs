using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
            // Painted sheet per tier (-1: a vanilla icon of the same item kind instead).
            internal int[] PaintedStyles;
            // No hand-made enemy list: enemies join loot groups by name.
            internal bool Generic;
            // The step after the dungeons: stronger pieces with stronger affixes.
            internal bool Raid;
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
            Families = Families, Tiers = TierNames, PreferredGear = PreferredBaseIndex,
            // Relics at Harborwatch, Reef at Reefguard, Storm at Stormbreak, Abyss at Trenchward.
            PaintedStyles = new[] { 0, -1, -1, 1, -1, 2, -1, 3, -1, -1 }
        };
        private static readonly DungeonTable[] Tables = new[] { Krakengard, CreateIslandTomb(), CreateBonepits() }
            .Concat(CreateGenericTables()).Concat(CreateRaidTables()).ToArray();

        private sealed class GearBase
        {
            internal readonly string Template;
            internal readonly string Name;
            internal readonly bool ArmorOrAccessory;
            // Bases without a named template take the closest-level vanilla item of this kind.
            internal readonly Func<Item, bool> Kind;
            internal GearBase(string template, string name, bool armorOrAccessory = false, Func<Item, bool> kind = null)
            {
                Template = template;
                Name = name;
                ArmorOrAccessory = armorOrAccessory;
                Kind = kind;
            }
        }

        internal const int ShieldBase = 16, TwoHandedBase = 17, DaggerBase = 18, GlovesBase = 19, ShoulderBase = 20;
        // Shields sit with the weapons so every boss weapon roll can offer one.
        private static readonly int[] WeaponBases = { 0, 1, 2, 3, 4, 5, ShieldBase, TwoHandedBase, DaggerBase };
        private static readonly int[] ArmorBases = { 6, 7, 8, 9, 10, 11, GlovesBase, ShoulderBase };
        private static readonly int[] JewelryBases = { 12, 13, 14, 15 };
        private static readonly int[][] GearGroups = { WeaponBases, ArmorBases, JewelryBases };

        internal static int Category(int gear) =>
            Array.IndexOf(WeaponBases, gear) >= 0 ? 0 : Array.IndexOf(ArmorBases, gear) >= 0 ? 1 : 2;

        internal static bool IsAttackWeapon(int gear) => Category(gear) == 0 && gear != ShieldBase;

        private static bool Defensive(int gear) => Category(gear) == 1 || gear == ShieldBase;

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
            new GearBase("Molorai Utility Belt", "War Belt", true),
            // Appended: saved item IDs store these positions.
            new GearBase(null, "Kite Shield", true, item => item.Shield),
            new GearBase(null, "Greatblade", false, item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee
                && !item.IsBow && !item.IsWand && !item.Instrument && !item.Shield),
            new GearBase(null, "Dirk", false, item => item.ThisWeaponType == Item.WeaponType.OneHandDagger && !item.Shield),
            new GearBase(null, "Gauntlets", true, item => item.RequiredSlot == Item.SlotType.Hand),
            new GearBase(null, "Pauldrons/Cloak", true, item => item.RequiredSlot == ShoulderSlot())
        };

        // The mantle base already covers one of the shoulder and back slots; this base fills the other.
        // Pauldrons where the game has shoulder gear; otherwise (vanilla has none) a cloak, a second back-slot design.
        private static Item.SlotType? shoulderSlot;
        private static Item.SlotType ShoulderSlot()
        {
            if (shoulderSlot.HasValue) return shoulderSlot.Value;
            if (templates == null || currentDatabase == null) return Item.SlotType.Back;
            bool mantleOnShoulder = templates.TryGetValue("Call To Arms", out var mantle) && mantle.RequiredSlot == Item.SlotType.Shoulder;
            bool vanillaShoulders = currentDatabase.ItemDB.Any(item => item != null && !string.IsNullOrEmpty(item.Id)
                && !GeneratedId(item.Id) && item.RequiredSlot == Item.SlotType.Shoulder);
            return (shoulderSlot = !mantleOnShoulder && vanillaShoulders ? Item.SlotType.Shoulder : Item.SlotType.Back).Value;
        }

        private static readonly Dictionary<int, Item> PickedTemplates = new Dictionary<int, Item>();
        private static readonly Dictionary<int, Sprite[]> IconPools = new Dictionary<int, Sprite[]>();

        private static Item TemplateFor(int gear)
        {
            var basis = Bases[gear];
            if (basis.Kind == null) return templates.TryGetValue(basis.Template, out var named) ? named : null;
            if (PickedTemplates.TryGetValue(gear, out var picked)) return picked;
            var levels = Bases.Where(entry => entry.Template != null && templates.ContainsKey(entry.Template))
                .Select(entry => templates[entry.Template].ItemLevel).ToArray();
            int target = levels.Length == 0 ? 10 : Mathf.RoundToInt((float)levels.Average());
            var namedTemplates = new HashSet<Item>(Bases.Where(entry => entry.Template != null && templates.ContainsKey(entry.Template))
                .Select(entry => templates[entry.Template]));
            var kinds = currentDatabase.ItemDB.Where(item => Gear(item) && item.ItemIcon != null && basis.Kind(item) && !namedTemplates.Contains(item)).ToArray();
            var plain = kinds.Where(item => !item.Unique && !item.Relic && !item.RareItem).ToArray();
            return PickedTemplates[gear] = (plain.Length > 0 ? plain : kinds)
                .OrderBy(item => Math.Abs(item.ItemLevel - target)).ThenBy(item => item.Id, StringComparer.Ordinal).FirstOrDefault();
        }

        private static bool SameKind(Item item, Item template) => item.RequiredSlot == template.RequiredSlot
            && item.ThisWeaponType == template.ThisWeaponType && item.IsBow == template.IsBow && item.IsWand == template.IsWand
            && item.Instrument == template.Instrument && item.Shield == template.Shield;

        // Vanilla icons of the same item kind, so tiers without painted art still get a picture of their own.
        private static Sprite[] IconPool(int gear, Item template)
        {
            if (IconPools.TryGetValue(gear, out var pool)) return pool;
            return IconPools[gear] = currentDatabase.ItemDB
                .Where(item => item != null && item.ItemIcon != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id)
                    && !item.Stackable && SameKind(item, template))
                .OrderBy(item => item.Id, StringComparer.Ordinal).Select(item => item.ItemIcon).Distinct().ToArray();
        }

        private static string GearName(DungeonTable table, int gear, Item template)
        {
            var names = (table.GearNames != null && gear < table.GearNames.Length ? table.GearNames[gear] : Bases[gear].Name).Split('/');
            return names.Length > 1 && template.RequiredSlot == Item.SlotType.Back ? names[1] : names[0];
        }
        private static ItemDatabase currentDatabase;
        private static readonly System.Reflection.FieldInfo CompletionQuest = AccessTools.Field(typeof(Item), "CompleteQuestOnRead");
        private static Dictionary<string, Item> templates;
        private static readonly Dictionary<string, Item> Resolved = new Dictionary<string, Item>();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemDatabase), nameof(ItemDatabase.GetItemByID), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(DungeonLoot), nameof(ResolveSavedItem)));
            DungeonWornEffects.Install(harmony);
            DungeonWeaponProcs.Install(harmony);
            InstallAffixes(harmony);
            InstallRelics(harmony);
            DungeonItemSpells.Install(harmony);
            DungeonGearBonuses.Install(harmony);
        }

        private static (DungeonTable Table, int Family) Find(LootTable loot)
        {
            if (loot == null) return (null, -1);
            var table = Array.Find(Tables, entry => entry.Scene == loot.gameObject.scene.name);
            if (table == null) return (null, -1);
            var npc = loot.GetComponent<NPC>();
            if (npc == null || npc.SimPlayer || npc.SummonedByPlayer || npc.MiningNode || npc.TreasureChest) return (null, -1);
            if (table.Generic) return (table, GenericFamily(table, npc));
            return (table, Array.FindIndex(table.Families, family => string.Equals(family.Name, npc.NPCName, StringComparison.Ordinal)));
        }

        internal static bool Handles(LootTable loot, int tier) => tier > 0 && tier <= TierNames.Length && Find(loot).Family >= 0;

        internal static bool Boss(string scene, string name) =>
            Array.Find(Tables, table => table.Scene == scene)?.Families.Any(family => family.Boss && family.Name == name) == true;

        private static bool GeneratedId(string id) => id != null
            && (IsLevelId(id) || IsSecretId(id) || IsAreaId(id) || IsRaidRelicId(id) || IsTrophyId(id) || Array.Exists(Tables, table => id.StartsWith(table.Prefix, StringComparison.Ordinal)));

        // The bosses contracts can send players to hunt, with their dungeon's scene and name.
        // Dungeons without a hand-made table list the bosses this computer has met there.
        internal static IEnumerable<(string Scene, string Dungeon, string Boss)> ContractBosses() =>
            Tables.SelectMany(table => table.Generic
                ? BossBook.Seen(table.Scene).Select(boss => (table.Scene, table.Name, boss))
                : table.Families.Where(family => family.Boss).Select(family => (table.Scene, table.Name, family.Name)));

        // Ordinary Erenshor equipment: not generated by this mod, not quest or progression items.
        internal static bool VanillaGear(Item item) => Gear(item);

        internal static bool IsDungeonGear(Item item) => item != null && IsGearId(EquipmentEnchantments.OriginalId(item));

        internal static bool IsGearId(string id) => IsLevelId(id) || IsSecretId(id) || IsAreaId(id) || IsRaidRelicId(id) || IsTrophyId(id) || Decode(id, out _, out _, out _, out _, out _);

        internal static bool IsProc(Spell spell) => spell?.Id != null && GeneratedId(spell.Id)
            && spell.Id.EndsWith("_proc", StringComparison.Ordinal);

        internal static string ProcMasteryKey(Spell spell)
        {
            const string suffix = "_proc";
            if (!IsProc(spell) || !Decode(spell.Id.Substring(0, spell.Id.Length - suffix.Length),
                out var table, out int family, out _, out _, out _)) return null;
            string effect = spell.Type == Spell.SpellType.Heal ? "mending" : "strike";
            return FormattableString.Invariant($"spell_{table.Prefix}{family}_{effect}_proc");
        }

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

        // Every tier of every dungeon must offer each of these kinds (one-handers count as one kind).
        private static readonly int[][] RequiredKinds =
        {
            new[] { 0, 3 }, new[] { 1 }, new[] { 2 }, new[] { 4 }, new[] { 5 }, new[] { ShieldBase },
            new[] { TwoHandedBase }, new[] { DaggerBase }, new[] { GlovesBase }, new[] { ShoulderBase }
        };
        private static readonly Dictionary<(DungeonTable Table, int Tier), int[]> SecondPicks =
            new Dictionary<(DungeonTable, int), int[]>();

        private static int Preferred(DungeonTable table, int family, int tier, int entry)
        {
            if (entry == 1 && tier >= 1 && tier <= table.Tiers.Length)
            {
                int pick = SecondPicksFor(table, tier)[family];
                if (pick >= 0) return pick;
            }
            return table.PreferredGear(family, tier, entry);
        }

        // Fill the tier's missing kinds through second drops whose own kind another family already covers.
        private static int[] SecondPicksFor(DungeonTable table, int tier)
        {
            if (SecondPicks.TryGetValue((table, tier), out var cached)) return cached;
            int count = table.Families.Length;
            var picks = Enumerable.Repeat(-1, count).ToArray();
            var gear = new int[count, 2];
            int KindOf(int basis) => Array.FindIndex(RequiredKinds, kind => Array.IndexOf(kind, basis) >= 0);
            var uses = new int[RequiredKinds.Length];
            for (int family = 0; family < count; family++)
                for (int entry = 0; entry < 2; entry++)
                {
                    gear[family, entry] = BaseIndex(table, family, tier, entry, table.PreferredGear);
                    int kind = KindOf(gear[family, entry]);
                    if (kind >= 0) uses[kind]++;
                }
            for (int missing = 0; missing < RequiredKinds.Length; missing++)
            {
                if (uses[missing] > 0) continue;
                for (int step = 0; step < count; step++)
                {
                    int family = (tier * 3 + missing + step) % count;
                    int current = KindOf(gear[family, 1]);
                    if (picks[family] >= 0 || current >= 0 && uses[current] <= 1
                        || Array.IndexOf(RequiredKinds[missing], gear[family, 0]) >= 0) continue;
                    if (current >= 0) uses[current]--;
                    picks[family] = gear[family, 1] = RequiredKinds[missing][0];
                    uses[missing]++;
                    break;
                }
            }
            return SecondPicks[(table, tier)] = picks;
        }

        private static int BaseIndex(DungeonTable table, int family, int tier, int entry) =>
            BaseIndex(table, family, tier, entry, (f, t, e) => Preferred(table, f, t, e));

        private static int BaseIndex(DungeonTable table, int family, int tier, int entry, Func<int, int, int, int> preferred)
        {
            if (IsAttuned(entry)) return AttunedGear(table, family, tier, entry);
            if (IsSignature(entry)) return SignatureGear(table, tier, entry);
            if (IsPetGear(entry)) return PetGearBase(table, family, tier);
            var used = new bool[Bases.Length];
            int choice = 0;
            for (int i = 0; i <= entry; i++)
            {
                choice = preferred(family, tier, i);
                var group = GearGroups[Category(choice)];
                int start = Array.IndexOf(group, choice);
                for (int offset = 0; offset < group.Length; offset++)
                {
                    int alternative = group[(start + offset) % group.Length];
                    if (used[alternative]) continue;
                    choice = alternative;
                    break;
                }
                used[choice] = true;
            }
            return choice;
        }

        private static int Weapon(int index) => WeaponBases[index % WeaponBases.Length];
        private static int Armor(int index) => ArmorBases[index % ArmorBases.Length];

        private static int PreferredBaseIndex(int family, int tier, int entry)
        {
            if (entry == 0)
            {
                // Every tier offers one-handers, two-handers, shields, daggers, bows, wands, staves and lutes.
                switch (family)
                {
                    case 0: return tier % 2 == 1 ? 0 : 3;
                    case 1: return Armor(tier - 1);
                    case 2: return tier % 2 == 1 ? 4 : 1;
                    case 5: return TwoHandedBase;
                    case 7: return 1;
                    case 8: return DaggerBase;
                    case 9: return ShieldBase;
                    case 10: return 4;
                    case 11: return 5;
                    case 12: return tier % 2 == 1 ? 3 : 0;
                    case 13: return 2;
                    case 14: return 1;
                }
            }
            if (family == 0 && entry == 1) return Armor(tier - 1);
            if (family == 0 && entry == 2) return 12 + (tier - 1) % 4;
            if (family == 1 && entry == 1) return 12 + tier % 4;
            int position = entry + family + (tier - 1);
            int cycle = position / 3;
            switch (position % 3)
            {
                case 0: return Weapon(cycle + family + (tier - 1) / 3);
                case 1: return Armor(cycle + family * 2 + tier - 1);
                default: return 12 + (cycle + family * 3 + tier - 1) % 4;
            }
        }

        internal static float TrashTieredChance(int tier) => tier <= 0 ? 0f : Mathf.Lerp(.07f, .10f, (tier - 1) / 9f);
        internal const float PreviousTrashTableChance = .10f, BossSecondRank = .25f;
        // Per kill, for trash that rolled no vanilla gear: a quarter of the gear-promotion chance (1.75% at T1 to 2.5% at T10).
        internal static float GearlessTrashChance(int tier) => TrashTieredChance(tier) * .25f;
        private const int GearlessTrashKinds = 6;

        private static int[] BossEntries(DungeonTable table, int family, int tier, int nativeCount)
        {
            var entries = Enumerable.Range(0, Math.Max(1, nativeCount)).ToList();
            int EntryCategory(int entry) => Category(BaseIndex(table, family, tier, entry));
            for (int category = 0; category < 3; category++)
            {
                if (entries.Any(entry => EntryCategory(entry) == category)) continue;
                int extra = Enumerable.Range(0, Bases.Length).First(entry => EntryCategory(entry) == category);
                entries.Add(extra);
            }
            return entries.ToArray();
        }

        internal static void ReplaceRolledGear(LootTable loot, int tier)
        {
            ReplaceRolledGear(loot, tier, catalog: false);
            SuitSyncedGear(loot, tier);
            SuitRaidGear(loot, tier, GameData.PlayerStats?.CharacterClass);
            if (tier > 0) MarkDrops(loot);
        }

        // Most raid bosses have only a few pieces to choose from, often none the player can wear. What does not suit the class usually
        // becomes a piece of the same raid that does: for the same slot, or another if the class has nothing there.
        internal static void SuitRaidGear(LootTable loot, int tier, Class who)
        {
            if (tier < 1 || who == null || loot?.ActualDrops == null) return;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                var had = loot.ActualDrops[i];
                if (UsableBy(had, who) || !Decode(had?.Id, out var table, out int family, out _, out int entry, out _) || !table.Raid) continue;
                // Signature and companion pieces have their own rules.
                bool attuned = IsAttuned(entry);
                if (entry >= AttunedEntry && !attuned || UnityEngine.Random.value >= OwnClassSignatureShare) continue;
                var kind = attuned ? PieceKind.Attuned : table.Families[family].Boss ? PieceKind.Boss : PieceKind.Trash;
                for (int turn = 0; turn < 8; turn++)
                {
                    var slot = turn < 4 ? had.RequiredSlot : SetSlots[UnityEngine.Random.Range(0, SetSlots.Length)];
                    var suited = ContractPiece(table.Scene, slot, Math.Min(tier, 10), who, UnityEngine.Random.Range(1, 100000), kind);
                    if (suited == null || loot.ActualDrops.Any(one => one != null && one.Id == suited.Id)) continue;
                    loot.ActualDrops[i] = suited;
                    break;
                }
            }
        }

        // With level sync, an outgrown dungeon's tiered pieces come from the dungeon nearest the player's level instead.
        // Signature and pet pieces stay the dungeon's own.
        private static void SuitSyncedGear(LootTable loot, int tier)
        {
            string here = loot?.gameObject.scene.name, scene = LevelSync.GearScene(here);
            var player = GameData.PlayerStats;
            if (tier < 1 || scene == here || player == null || loot.ActualDrops == null) return;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                if (!Decode(loot.ActualDrops[i]?.Id, out var table, out int family, out _, out int entry, out _) || table.Scene != here) continue;
                bool attuned = IsAttuned(entry);
                if (entry >= AttunedEntry && !attuned) continue;
                var suited = ContractPiece(scene, loot.ActualDrops[i].RequiredSlot, Math.Min(tier, 10), player.CharacterClass, UnityEngine.Random.Range(1, 100000),
                    attuned ? PieceKind.Attuned : table.Families[family].Boss ? PieceKind.Boss : PieceKind.Trash);
                if (suited != null) loot.ActualDrops[i] = suited;
            }
        }

#if KRAKENGARD_FIXTURE
        internal static void PreviewRolledGearCatalog(LootTable loot, int tier) => ReplaceRolledGear(loot, tier, catalog: true);
#endif

        private static void ReplaceRolledGear(LootTable loot, int tier, bool catalog)
        {
            var (table, family) = Find(loot);
            if (family >= 0 && tier == 0 && !catalog) AddLevelGear(loot, table, table.Families[family].Boss);
            if (family < 0 || tier < 1 || tier > table.Tiers.Length || loot.ActualDrops == null
                || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            bool boss = table.Families[family].Boss;
            bool limitTrash = !boss && !catalog;
            var sources = Sources(loot);
            var bossPool = boss && !catalog ? BossEntries(table, family, tier, sources.Length).ToList() : null;
            bool wyland = table.Scene == IslandTombScene && table.Families[family].Name == "Ghost of Wyland Sercher";
            bool replaced = false;
            var extra = new List<int>();
            var candidates = limitTrash ? new List<(int Slot, int Entry)>() : null;

            void Replace(int slot, int entry, bool previous = false)
            {
                var item = Drop(table, family, tier, entry, previous, loot.ActualDrops[slot]);
                if (item == null) return;
                loot.ActualDrops[slot] = item;
                loot.ActualDropsQual[slot] = 1;
                replaced = true;
            }

            int PickBossEntry(int fallback)
            {
                if (bossPool == null || bossPool.Count == 0) return fallback;
                // Choose among represented gear types first, so a large jewelry pool cannot hide weapon or armor drops.
                // Usually something the player's class can use.
                var suited = UnityEngine.Random.value < OwnClassSignatureShare ? bossPool.Where(entry => UsableBy(Drop(table, family, tier, entry), GameData.PlayerStats?.CharacterClass)).ToArray() : bossPool.ToArray();
                if (suited.Length == 0) suited = bossPool.ToArray();
                var categories = suited.GroupBy(entry => Category(BaseIndex(table, family, tier, entry))).ToArray();
                var choices = categories[UnityEngine.Random.Range(0, categories.Length)].ToArray();
                int result = choices[UnityEngine.Random.Range(0, choices.Length)];
                bossPool.Remove(result);
                return result;
            }

            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                var native = loot.ActualDrops[i];
                if (!Gear(native)) continue;
                int entry = Array.FindIndex(sources, item => item.Id == native.Id);
                if (wyland && native.ItemName == "Ring of Magic Bolt") entry = 0;
                // Equipped gear can roll outside the native pools. Trash must never retain eligible Normal gear.
                if (entry < 0 && (limitTrash || native.WeaponDmg > 0)) entry = sources.Length;
                if (entry < 0) continue;
                // Regular drops stay below the attuned range, whatever the size of the native pool.
                entry = Math.Min(entry, AttunedEntry - 1);
                if (limitTrash) candidates.Add((i, entry));
                else if (catalog) Replace(i, PickBossEntry(entry));
                else if (replaced) { extra.Add(i); }
                else Replace(i, PickBossEntry(entry));
            }
            // A boss leaves one good piece of its own, not one for every item the game would have given.
            for (int i = extra.Count - 1; i >= 0; i--)
            {
                loot.ActualDrops.RemoveAt(extra[i]);
                loot.ActualDropsQual.RemoveAt(extra[i]);
            }
            if (candidates != null)
            {
                int keptSlot = -1;
                if (candidates.Count > 0 && !loot.ActualDrops.Any(IsDungeonGear)
                    && UnityEngine.Random.value < DungeonTwists.GearChance(Champions.DropChance(loot, TrashTieredChance(tier))))
                {
                    var (slot, entry) = candidates[UnityEngine.Random.Range(0, candidates.Count)];
                    Replace(slot, entry, UnityEngine.Random.value < PreviousTrashTableChance);
                    if (replaced) keptSlot = slot;
                }
                // Trash that rolled no vanilla gear this kill (most never do, or only from rare pools) has its own, smaller chance.
                else if (candidates.Count == 0 && !loot.ActualDrops.Any(IsDungeonGear)
                    && UnityEngine.Random.value < DungeonTwists.GearChance(Champions.DropChance(loot, GearlessTrashChance(tier))))
                {
                    // Tier 1 has no earlier designs, and its tier-0 fallback needs a vanilla item to copy.
                    var piece = Drop(table, family, tier, UnityEngine.Random.Range(0, GearlessTrashKinds),
                        tier > 1 && UnityEngine.Random.value < PreviousTrashTableChance, null);
                    if (piece != null)
                    {
                        loot.ActualDrops.Add(piece);
                        loot.ActualDropsQual.Add(1);
                    }
                }
                for (int i = candidates.Count - 1; i >= 0; i--)
                {
                    int slot = candidates[i].Slot;
                    if (slot == keptSlot) continue;
                    loot.ActualDrops.RemoveAt(slot);
                    loot.ActualDropsQual.RemoveAt(slot);
                }
                return;
            }
            // Wyland's registered gear pool can be empty because vanilla awards his ring outside that pool.
            if (wyland && !replaced && !loot.ActualDrops.Exists(item => item && item.Id.StartsWith(table.Prefix, StringComparison.Ordinal)))
            {
                var relic = Drop(table, family, tier, PickBossEntry(0));
                if (relic != null)
                {
                    loot.ActualDrops.Add(relic);
                    loot.ActualDropsQual.Add(1);
                }
            }
            if (boss && !catalog) FillBossDrops(loot, table, family, tier, bossPool);
            // Bosses also have a chance at one of their three attuned pieces for this tier.
            if (boss && !catalog && UnityEngine.Random.value < AttunedDropChance)
            {
                var choices = AttunedEntries(table, family, tier);
                var suited = UnityEngine.Random.value < OwnClassSignatureShare ? choices.Where(entry => UsableBy(Drop(table, family, tier, entry), GameData.PlayerStats?.CharacterClass)).ToArray() : choices;
                if (suited.Length > 0) choices = suited;
                var attuned = Drop(table, family, tier, choices[UnityEngine.Random.Range(0, choices.Length)]);
                if (attuned != null)
                {
                    loot.ActualDrops.Add(attuned);
                    loot.ActualDropsQual.Add(1);
                }
            }
            if (boss && !catalog && RollSignature(table, tier, GameData.PlayerStats) is Item signature)
            {
                loot.ActualDrops.Add(signature);
                loot.ActualDropsQual.Add(1);
            }
            if (boss && !catalog && RollPetGear(table, family, tier, GameData.PlayerStats) is Item petPiece)
            {
                loot.ActualDrops.Add(petPiece);
                loot.ActualDropsQual.Add(1);
            }
            // Fewer pieces than before, so each comes a little stronger.
            if (boss && !catalog)
                for (int i = 0; i < loot.ActualDrops.Count; i++)
                    if (IsDungeonGear(loot.ActualDrops[i]) && EquipmentFusion.CanFuse(loot.ActualDrops[i]) && EquipmentFusion.RankOf(loot.ActualDropsQual[i]) < 1)
                        loot.ActualDropsQual[i] = EquipmentFusion.StandardQuality(UnityEngine.Random.value < BossSecondRank ? 2 : 1);
        }

        internal static Item Drop(int family, int tier, int entry) => Drop(Krakengard, family, tier, entry);

        internal static bool HasTable(string scene) => Array.Exists(Tables, table => table.Scene == scene);

        // What a contract can pay, worst first: a trash piece, a boss piece, a boss's attuned piece, and the finest, which
        // adds the class's own signature piece.
        internal enum PieceKind { Trash, Boss, Attuned, Finest }

        // A dungeon's own tiered piece for one equipment slot that the class can use (contract rewards and the seal shop).
        // The seed picks where the search starts, and the first piece that fits is made. A slot with no piece of the kind
        // asked for gets the next kind down, and if those have none either, the next kind up. Null if the dungeon has none.
        internal static Item ContractPiece(string scene, Item.SlotType slot, int tier, Class playerClass, long seed, PieceKind kind = PieceKind.Trash)
        {
            var table = Array.Find(Tables, entry => entry.Scene == scene);
            if (table == null || tier < 1 || tier > table.Tiers.Length || GameData.ItemDB == null) return null;
            var families = Enumerable.Range(0, table.Families.Length).ToArray();
            var trash = families.Where(index => !table.Families[index].Boss).ToArray();
            var bosses = families.Where(index => table.Families[index].Boss).ToArray();
            if (trash.Length == 0) trash = bosses;
            // Making one piece loads the vanilla items the others are built from.
            if (Drop(table, trash.Concat(bosses).First(), tier, 0) == null) return null;
            var asked = kind;
            foreach (var next in Enumerable.Range(0, (int)asked + 1).Reverse().Concat(Enumerable.Range((int)asked + 1, Math.Max(0, (int)PieceKind.Attuned - (int)asked))))
            {
                kind = (PieceKind)next;
                var plain = Enumerable.Range(0, Bases.Length);
                var choices = kind == PieceKind.Trash ? trash.SelectMany(family => plain.Select(entry => (family, entry)))
                    : kind == PieceKind.Boss ? bosses.SelectMany(family => plain.Select(entry => (family, entry)))
                    : bosses.SelectMany(family => AttunedEntries(table, family, tier).Select(entry => (family, entry)));
                if (kind == PieceKind.Finest)
                    choices = choices.Concat(AllSignatureEntries.Select(entry => (SignatureFamily(table), entry)));
                var fitting = choices.Where(choice => TemplateFor(BaseIndex(table, choice.Item1, tier, choice.Item2)) is Item template
                    && SlotFits(template.RequiredSlot, slot)).ToArray();
                for (int i = 0; i < fitting.Length; i++)
                {
                    var (family, entry) = fitting[(int)((Math.Abs(seed) + i) % fitting.Length)];
                    var piece = Drop(table, family, tier, entry);
                    if (piece != null && SlotFits(piece.RequiredSlot, slot)
                        && (piece.Classes == null || piece.Classes.Count == 0 || playerClass == null || piece.Classes.Contains(playerClass))) return piece;
                }
            }
            return null;
        }
        internal static bool SlotFits(Item.SlotType itemSlot, Item.SlotType slot) => itemSlot == slot
            || itemSlot == Item.SlotType.PrimaryOrSecondary && (slot == Item.SlotType.Primary || slot == Item.SlotType.Secondary);

        private static Item Drop(DungeonTable table, int family, int tier, int entry, bool previous = false, Item native = null)
        {
            if (GameData.ItemDB == null) return null;
            int visualTier = previous ? tier - 1 : tier;
            if (visualTier == 0)
            {
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(native.Id));
                int trashFamily = Array.FindIndex(table.Families, source => !source.Boss);
                string normalId = FormattableString.Invariant($"{table.Prefix}{trashFamily}_1_0_0_n{encoded}");
                return Resolve(GameData.ItemDB, table, normalId, trashFamily, tier, 0, 0, visualTier, native);
            }
            int gear = BaseIndex(table, family, Math.Max(1, visualTier), entry);
            string id = FormattableString.Invariant($"{table.Prefix}{family}_{tier}_{entry}_{gear}");
            if (previous) id += "_p";
            return Resolve(GameData.ItemDB, table, id, family, tier, entry, gear, visualTier, null);
        }

        private static bool ResolveSavedItem(ItemDatabase __instance, string __0, ref Item __result)
        {
            if (DungeonMaps.TryItem(__0, out var map)) { __result = map; return false; }
            if (IsLevelId(__0)) return (__result = ResolveLevelGear(__instance, __0)) == null;
            if (IsSecretId(__0)) return (__result = ResolveSecret(__instance, __0)) == null;
            if (IsAreaId(__0)) return (__result = ResolveArea(__instance, __0)) == null;
            if (IsTrophyId(__0)) return (__result = ResolveTrophy(__instance, __0)) == null;
            if (IsRaidRelicId(__0)) return (__result = ResolveRelic(__instance, __0)) == null;
            if (SplitMark(__0, out string plain, out int mark)) return (__result = ResolveMarked(__instance, __0, plain, mark)) == null;
            if (!Decode(__0, out var table, out int family, out int tier, out int entry, out int gear)) return true;
            var variant = __0.Substring(table.Prefix.Length).Split('_');
            int visualTier = variant.Length == 5 ? tier - 1 : tier;
            Item native = null;
            if (visualTier == 0)
            {
                string nativeId;
                try { nativeId = Encoding.UTF8.GetString(Convert.FromBase64String(variant[4].Substring(1))); }
                catch (FormatException) { return true; }
                native = __instance.ItemDB?.FirstOrDefault(item => item != null && item.Id == nativeId);
                if (!Gear(native)) return true;
            }
            __result = Resolve(__instance, table, __0, family, tier, entry, gear, visualTier, native);
            return __result == null;
        }

        private static bool Decode(string id, out DungeonTable table, out int family, out int tier, out int entry, out int gear)
        {
            family = tier = entry = gear = -1;
            if (SplitMark(id, out string plain, out _)) id = plain;
            table = id == null ? null : Array.Find(Tables, entryTable => id.StartsWith(entryTable.Prefix, StringComparison.Ordinal));
            if (table == null) return false;
            var parts = id.Substring(table.Prefix.Length).Split('_');
            return (parts.Length == 4 || parts.Length == 5) && Read(parts[0], 0, table.Families.Length - 1, out family)
                && Read(parts[1], 1, table.Tiers.Length, out tier) && Read(parts[2], 0, 511, out entry)
                && Read(parts[3], 0, Bases.Length - 1, out gear)
                && (parts.Length == 4 || !table.Families[family].Boss
                    && (tier == 1 ? parts[4].Length > 1 && parts[4][0] == 'n' : parts[4] == "p"));
        }

        // For tests: a dozen designs from every source of every dungeon at one tier.
        internal static IEnumerable<Item> SamplePieces(int tier) => Tables.SelectMany(table => Enumerable.Range(0, table.Families.Length)
            .SelectMany(family => Enumerable.Range(0, 12).Select(entry =>
                GameData.ItemDB.GetItemByID($"{table.Prefix}{family}_{tier}_{entry}_{(family * 5 + entry) % Bases.Length}"))))
            .Where(IsDungeonGear);

        internal static int Rarity(Item item) => item?.Id != null
            && Decode(EquipmentEnchantments.OriginalId(item), out var table, out int family, out int tier, out _, out _)
            ? tier + (table.Families[family].Boss ? 1 : 0) : Math.Max(Math.Max(LevelGearRarity(item), SecretRarity(item)), item?.Id == null ? 0 : Math.Max(Math.Max(AreaTier(item), TrophyTier(item) >= 0 ? Math.Max(5, TrophyTier(item) + 2) : 0), RelicTier(item) > 0 ? RelicTier(item) + 2 : 0));

        internal static int ItemTier(Item item) => item?.Id != null
            && Decode(EquipmentEnchantments.OriginalId(item), out _, out _, out int tier, out _, out _) ? tier : item?.Id != null ? Math.Max(Math.Max(SecretTier(item), AreaTier(item)), Math.Max(RelicTier(item), TrophyTier(item))) : 0;

        // The gear a boss can drop at a Heroic Tier, for the boss journal.
        internal static IEnumerable<Item> BossDrops(string scene, string boss, int tier)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            if (table != null && tier == 0)
                foreach (var piece in LevelPieces(table, GameData.PlayerStats)) yield return piece;
            if (table == null || tier < 1 || tier > table.Tiers.Length) yield break;
            int family = table.Generic ? GroupOf(true, boss)
                : Array.FindIndex(table.Families, candidate => candidate.Boss && candidate.Name == boss);
            if (family < 0) yield break;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int own = Array.IndexOf(SignatureClasses, GameData.PlayerStats?.CharacterClass?.DisplayName);
            var signatures = own >= 0 ? SignatureEntries(own) : Array.Empty<int>();
            foreach (int entry in BossEntries(table, family, tier, 1).Distinct().Concat(AttunedEntries(table, family, tier)).Concat(signatures)
                .Concat(new[] { PetEntryOf(table, family, tier) }))
            {
                Item item;
                try { item = Drop(table, IsSignature(entry) ? SignatureFamily(table) : family, tier, entry); }
                catch (Exception) { continue; }
                if (item != null && seen.Add(item.ItemName)) yield return item;
            }
        }

        // Pieces of one tier the class can wear, each for another slot and from any dungeon but the raids. One in four is a
        // boss's; what only bosses attune or sign is not for sale.
        internal static IEnumerable<Item> AuctionStock(int tier, int count, Class playerClass, System.Random random)
        {
            if (tier < 1 || tier > TierNames.Length) yield break;
            var scenes = Tables.Where(table => !table.Raid).Select(table => table.Scene).Distinct().ToArray();
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).Distinct().OrderBy(_ => random.Next()).ToArray();
            var sold = new HashSet<string>(StringComparer.Ordinal);
            for (int pass = 0; pass < 3 && sold.Count < count; pass++)
                foreach (var slot in slots)
                {
                    if (sold.Count >= count) break;
                    var kind = random.Next(4) == 0 ? PieceKind.Boss : PieceKind.Trash;
                    // Rather one that costs what its tier and slot say: a few are worth more than that to a vendor.
                    Item item = null;
                    for (int tries = 0; tries < 8; tries++)
                    {
                        var next = ContractPiece(scenes[random.Next(scenes.Length)], slot, tier, playerClass, random.Next(), kind);
                        if (next == null || next.ItemValue <= 0 || sold.Contains(next.Id)) continue;
                        if (item == null || next.ItemValue < item.ItemValue) item = next;
                        if (!DungeonAuction.WorthMore(next, tier)) { item = next; break; }
                    }
                    if (item != null && sold.Add(item.Id)) yield return item;
                }
        }

        private static bool Read(string value, int min, int max, out int number) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= min && number <= max;

        private static decimal StatBudget(int tier, bool boss) =>
            (1 + 4 * Mathf.Clamp(tier, 0, TierNames.Length)) * (tier > 0 && boss ? 1.15m : 1m);

        internal static float Budget(int tier, bool boss) => (float)StatBudget(tier, boss);

        // A swing multiplies weapon damage by Strength, which already grows with the budget above. So weapons take the same first
        // step at Tier 1 and then a small one a tier; on StatBudget a Tier 5 weapon killed ordinary enemies in one hit.
        private static decimal WeaponBudget(int tier, bool boss) =>
            tier <= 0 ? 1m : (5m + .4m * (Mathf.Min(tier, TierNames.Length) - 1)) * (boss ? 1.15m : 1m);

        internal static float WeaponBudgetOf(int tier, bool boss) => (float)WeaponBudget(tier, boss);

        // The greatblade's vanilla pattern is weaker than the one-handed sword's, and it costs the shield: it hits harder for that.
        private static decimal GripBonus(int gear) => gear == TwoHandedBase ? 1.4m : 1m;

        // Resistance is a percentage with a cap, so on StatBudget one piece would max it. It grows by a fifth of the item's own
        // value a tier instead, slightly slower than enemies push through it (DefensePressure), and the part of an item's own
        // resistance above 12 counts 40%. It takes several pieces at every tier to reach the cap.
        internal static int ResistBudget(int value, int tier, bool boss, float scale = 1f)
        {
            if (value <= 0) return value;
            float own = value <= 12 ? value : 12f + .4f * (value - 12);
            return Mathf.Max(1, Mathf.RoundToInt(own * (1f + .2f * Mathf.Clamp(tier, 0, TierNames.Length)) * (tier > 0 && boss ? 1.15f : 1f) * scale));
        }

        private static float PriceBudget(int tier, bool boss) =>
            1.10f * Mathf.Pow((1f + 1.5f * tier) / 2.5f, .47f) * (boss ? 1.15f : 1f);

        // Vanilla items by name, read again whenever the game loads a new item database.
        private static bool LoadTemplates(ItemDatabase database)
        {
            if (database == currentDatabase && templates != null) return true;
            if (database?.ItemDB == null || database.ItemDB.Length == 0) return false;
            currentDatabase = database;
            templates = database.ItemDB.Where(item => item != null && item.ItemName != null)
                .GroupBy(item => item.ItemName, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First());
            Resolved.Clear();
            PickedTemplates.Clear();
            shoulderSlot = null;
            IconPools.Clear();
            LookDonors.Clear();
            HeldPools.Clear();
            HeldTints.Clear();
            ModelOwners.Clear();
            Themed.Clear();
            GarbCopies.Clear();
            TrimDonorCache.Clear();
            charms = null;
            return true;
        }

        private static Item Resolve(ItemDatabase database, DungeonTable table, string id, int familyIndex, int tier, int entry, int gear,
            int visualTier, Item native)
        {
            if (!LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out Item existing) && existing != null)
            {
                if (table.Families[familyIndex].Boss && !existing.WornEffect)
                    DungeonWornEffects.Apply(existing, table.Scene, familyIndex, tier, gear, RaidTurn(table, BossMark(existing)));
                return existing;
            }
            if (native != null)
                return Resolved[id] = PromoteNormalGear(native, table, id);
            var basis = Bases[gear];
            var template = TemplateFor(gear);
            if (template == null) return null;
            var family = table.Families[familyIndex];
            var profile = new KrakengardRelicProfile(familyIndex, tier, entry, gear, family.Boss,
                table.Scene == IslandTombScene, table.Scene == BonepitsScene);
            var appearance = visualTier == tier ? profile : new KrakengardRelicProfile(familyIndex, visualTier, entry, gear, family.Boss,
                table.Scene == IslandTombScene, table.Scene == BonepitsScene);
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            var tierIcon = PieceIcon(table, visualTier, gear, template, appearance, tier);
            if (tierIcon != null) item.ItemIcon = tierIcon;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.ItemName = PieceName(table, familyIndex, tier, visualTier, entry, gear, template);
            item.name = item.ItemName;
            string source = family.Boss ? $"\nBoss drop · {family.Name}" : $"\nDrops from {family.Name}";
            string origin = visualTier != tier ? $" · Tier {visualTier} design" : "";
            string notes = table.Generic ? $"{GenericMakers[familyIndex]} · {profile.RoleTitle}" : profile.Notes;
            item.Lore = $"{table.Name} · Dungeon Tier {tier}{origin} · {notes}{source}";
            item.ItemMetalPrimary = Color.Lerp(Metals[visualTier - 1], appearance.Accent, .24f);
            item.ItemMetalSecondary = Color.Lerp(Metals[visualTier - 1], Color.white, family.Boss ? .33f : .16f);
            item.ItemMetalDark = Color.Lerp(Metals[visualTier - 1], Color.black, .45f);
            item.ItemLeatherSecondary = Color.Lerp(Metals[visualTier - 1], template.ItemLeatherSecondary, .62f);
            ApplyLook(item, table, visualTier, gear, template, familyIndex, entry);
            item.Unique = false;
            item.NoTradeNoDestroy = false;
            item.PlayerCannotSell = false;
            item.SimPlayersCantGet = false;
            item.RareItem = family.Boss;
            if (basis.ArmorOrAccessory && templates.TryGetValue("Vithean Sea Salt Ring", out Item universal))
                item.Classes = profile.EquipmentClasses(universal.Classes);
            item.ItemEffectOnClick = item.WornEffect = item.Aura = null;
            item.ItemSkillUse = item.TeachSkill = null;
            item.TeachSpell = null;
            item.AssignQuestOnRead = null;
            CompletionQuest?.SetValue(item, null);
            item.Relic = false;

            decimal budget = StatBudget(tier, family.Boss) * (decimal)table.BudgetScale;
            int Scale(int value) => decimal.ToInt32(Math.Round(value * budget, MidpointRounding.ToEven));
            item.WeaponDmg = decimal.ToInt32(Math.Round(template.WeaponDmg * WeaponBudget(tier, family.Boss) * GripBonus(gear) * (decimal)table.BudgetScale, MidpointRounding.ToEven));
            int vitality = basis.ArmorOrAccessory ? 14 : 9;
            int defenseTier = Math.Max(0, tier - 2);
            bool armor = Defensive(gear);
            // Later dungeon tiers put pressure on survivability faster than weapon output.
            int tierVitality = armor ? defenseTier * (9 + 2 * defenseTier) : basis.ArmorOrAccessory ? 4 * defenseTier : 0;
            item.HP = Scale(template.HP + vitality) + Mathf.RoundToInt(tierVitality * table.BudgetScale);
            item.Mana = Scale(template.Mana + (gear is 1 or 4 or 5 or 7 or 13 or 14 ? 19 : 6));
            int tierArmor = table.Scene == BonepitsScene ? 6 : 3;
            item.AC = Scale(template.AC + (basis.ArmorOrAccessory ? 3 : 0))
                + (armor ? Mathf.RoundToInt(tierArmor * defenseTier * table.BudgetScale) : 0);
            if (armor && tier >= 9) item.AC += Mathf.RoundToInt((family.Boss ? 8 : 5) * table.BudgetScale);
            if (table.BaseItemLevel > 0) item.ItemLevel = table.BaseItemLevel + tier;
            item.Str = Scale(template.Str + (gear is 0 or 3 or 9 or TwoHandedBase ? 2 : 0));
            item.End = Scale(template.End + (gear is 6 or 7 or 10 or ShieldBase or ShoulderBase ? 2 : 0));
            item.Dex = Scale(template.Dex + (gear is 2 or 3 or 11 or DaggerBase or GlovesBase ? 2 : 0));
            item.Agi = Scale(template.Agi + (gear is 8 or 15 or DaggerBase ? 2 : 0));
            item.Int = Scale(template.Int + (gear is 1 or 13 ? 2 : 0));
            item.Wis = Scale(template.Wis + (gear is 5 or 13 or 14 ? 2 : 0));
            item.Cha = Scale(template.Cha + (gear is 4 or 12 ? 2 : 0));
            item.Res = Scale(template.Res);
            int Resist(int value) => ResistBudget(value, tier, family.Boss, table.BudgetScale);
            item.MR = Resist(template.MR + (gear is 1 or 11 ? 2 : 0));
            item.ER = Resist(template.ER + (gear is 2 or 9 or ShieldBase ? 2 : 0));
            item.PR = Resist(template.PR + (gear is 5 or 8 ? 2 : 0));
            item.VR = Resist(template.VR + (gear is 12 or 15 ? 2 : 0));
            item.ItemValue = Mathf.Max(1, Mathf.RoundToInt(template.ItemValue * PriceBudget(tier, family.Boss) * table.BudgetScale));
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
            int turn = RaidTurn(table, BossMark(item));
            if (family.Boss) DungeonWornEffects.Apply(item, table.Scene, familyIndex, tier, gear, turn);
            DungeonItemSpells.Apply(item, profile, turn);
            DungeonGearBonuses.Apply(item, profile);
            if (Focused(table, familyIndex, item)) ApplyFocus(item, table, familyIndex, tier, BossMark(item));
            if (IsAttuned(entry))
            {
                ApplyAttunement(item, entry, tier);
                if (templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone)) item.Classes = AttunedClasses(entry, everyone.Classes);
            }
            if (IsSignature(entry)) ApplySignature(item, table, tier, visualTier, entry, gear, template);
            if (IsPetGear(entry)) ApplyPetGear(item, table, familyIndex, tier, entry, gear, template);
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        private static Item PromoteNormalGear(Item template, DungeonTable table, string id)
        {
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = PromotedName(table, template);
            if (HeldKind(template))
            {
                int rank = PromotedRank(template);
                item.EquipmentToActivate = HeldModelAt(template, 1, Array.IndexOf(Tables, table), rank).EquipmentToActivate;
                SetHeldTint(id, table, 1, 0, rank);
            }
            item.ItemIcon = PromotedIcon(table, template) ?? KrakengardArt.PromotedNormal(template.ItemIcon, template.Id,
                table.Scene == IslandTombScene, table.Scene == BonepitsScene) ?? template.ItemIcon;
            item.Lore = $"{table.Name} · Dungeon Tier 1 · Normal design\n{template.Lore}";
            item.RareItem = false;
            // Use the same dungeon scale as generated Tier 1 drops, so a promoted Normal item never outclasses them.
            float budget = Budget(1, false) * table.BudgetScale;
            int Scale(int value) => Mathf.RoundToInt(value * budget);
            item.WeaponDmg = Scale(template.WeaponDmg);
            item.HP = Scale(template.HP) + Mathf.RoundToInt(9 * table.BudgetScale);
            item.Mana = Scale(template.Mana);
            item.AC = Scale(template.AC);
            item.Str = Scale(template.Str);
            item.End = Scale(template.End);
            item.Dex = Scale(template.Dex);
            item.Agi = Scale(template.Agi);
            item.Int = Scale(template.Int);
            item.Wis = Scale(template.Wis);
            item.Cha = Scale(template.Cha);
            item.Res = Scale(template.Res);
            item.MR = ResistBudget(template.MR, 1, false, table.BudgetScale);
            item.ER = ResistBudget(template.ER, 1, false, table.BudgetScale);
            item.PR = ResistBudget(template.PR, 1, false, table.BudgetScale);
            item.VR = ResistBudget(template.VR, 1, false, table.BudgetScale);
            if (table.BaseItemLevel > 0) item.ItemLevel = table.BaseItemLevel + 1;
            ApplyAffixes(item);
            return item;
        }
    }
}
