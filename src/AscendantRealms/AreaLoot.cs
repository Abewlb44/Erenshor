using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // What an area's own enemies can drop, read from their loot tables on every visit and kept for every character on this
    // computer. Contracts and the other rewards of an area pay from it.
    internal static class AreaLoot
    {
        private static readonly Dictionary<string, HashSet<string>> drops = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private static string path;
        private static int scanned;
        private static float scanAt;
        // Changes when an area turns out to drop something new.
        internal static int Version { get; private set; }

        internal static void Tick()
        {
            if (Time.unscaledTime < scanAt || GameData.Zoning || GameData.PlayerStats == null || GameData.ItemDB == null) return;
            scanAt = Time.unscaledTime + 3f;
            var scene = SceneManager.GetActiveScene();
            if (scanned == scene.handle) return;
            if (Read(scene)) scanned = scene.handle;
        }

        // False while the area's enemies are not there yet.
        internal static bool Read(Scene scene)
        {
            if (!DungeonClear.IsDungeon(scene.name) && !DungeonClear.IsOutdoor(scene.name) && !DungeonClear.IsRaid(scene.name)) return true;
            EnsureLoaded();
            var tables = DungeonClear.DropTables(scene);
            if (tables.Count == 0) return false;
            if (!drops.TryGetValue(scene.name, out var known)) drops[scene.name] = known = new HashSet<string>(StringComparer.Ordinal);
            int before = known.Count;
            known.UnionWith(tables.SelectMany(DungeonLoot.Sources).Select(item => item.Id));
            if (known.Count > before) { Version++; Save(); }
            return true;
        }

        internal static IEnumerable<Item> Items(string scene)
        {
            EnsureLoaded();
            if (scene == null || !drops.TryGetValue(scene, out var known) || GameData.ItemDB?.ItemDB == null) return Enumerable.Empty<Item>();
            return GameData.ItemDB.ItemDB.Where(item => item != null && item.Id != null && known.Contains(item.Id));
        }

        // Something this area drops for one slot that the character's class can use: a dungeon's own tiered piece on a Heroic
        // Tier, elsewhere on a Heroic Tier the area's item made as strong as that tier. Null when it drops nothing for the slot.
        internal static Item Piece(string scene, Item.SlotType slot, int tier, Stats player, long seed, int level, DungeonContracts.Grade grade)
        {
            if (scene == null || player == null) return null;
            if (tier >= 1 && DungeonLoot.HasTable(scene)) return DungeonLoot.ContractPiece(scene, slot, Math.Min(tier, 10), player.CharacterClass, seed, DungeonContracts.PieceFor(grade));
            var pool = Items(scene).Concat(tier < 1 ? DungeonLoot.AllLevelPieces(scene) : Enumerable.Empty<Item>())
                .Where(item => item != null && !item.Relic && !item.NoTradeNoDestroy && DungeonLoot.SlotFits(item.RequiredSlot, slot)
                    // Plumage and the like are held in the main hand but are no weapon.
                    && (slot != Item.SlotType.Primary || item.WeaponDmg > 0)
                    && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass)))
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            if (pool.Length == 0) return null;
            // Nothing far above the character while the area has something nearer, and not its leftovers.
            level = Math.Max(1, level);
            var near = pool.Where(item => item.ItemLevel <= level + 3).ToArray();
            if (near.Length == 0) { int lowest = pool.Min(item => item.ItemLevel); near = pool.Where(item => item.ItemLevel == lowest).ToArray(); }
            int best = near.Max(item => item.ItemLevel);
            near = near.Where(item => item.ItemLevel >= (grade >= DungeonContracts.Grade.Veteran ? best : best - 6)).ToArray();
            var found = near[(int)(Math.Abs(seed * 7919 + level) % near.Length)];
            return tier < 1 ? found : DungeonLoot.AreaPiece(scene, found, Math.Min(tier, 10), level);
        }

        // For a reward that names no slot: any slot the area has something for.
        internal static Item Any(string scene, int tier, Stats player, long seed, int level, DungeonContracts.Grade grade)
        {
            var slots = DungeonContracts.RewardSlots;
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[(int)((Math.Abs(seed) + i) % slots.Length)];
                if (slot != Item.SlotType.Aura && slot != Item.SlotType.Charm && Piece(scene, slot, tier, player, seed, level, grade) is Item item) return item;
            }
            return null;
        }

        // Several different pieces, as many as the area has; whatever is missing comes from the dungeons around it.
        internal static List<Item> Pieces(string scene, int count, int tier, Stats player, int level, DungeonContracts.Grade grade, Func<long> seed)
        {
            var items = new List<Item>();
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm)
                .Select(slot => (Slot: slot, Seed: seed())).OrderBy(entry => entry.Seed).ToArray();
            void Add(Item item) { if (item != null && items.Count < count && items.All(other => other.Id != item.Id)) items.Add(item); }
            for (int pass = 0; pass < 3 && items.Count < count; pass++)
                foreach (var entry in slots) Add(Piece(scene, entry.Slot, tier, player, entry.Seed + pass, level, grade));
            foreach (var entry in slots) Add(items.Count >= count ? null : DungeonContracts.RewardFor(scene, entry.Slot, tier, player, entry.Seed, level, grade));
            return items;
        }

        private static void EnsureLoaded()
        {
            string profile = FusionTestSession.StoragePath(GameData.PlayerStats);
            string file = profile == null ? null : Path.Combine(Path.GetDirectoryName(profile) ?? "", "area-loot-v1.txt");
            if (file == null || file == path) return;
            path = file;
            drops.Clear();
            scanned = 0;
            Version++;
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    if (fields.Length != 2 || fields[0].Length == 0 || fields[1].Length == 0) continue;
                    if (!drops.TryGetValue(fields[0], out var known)) drops[fields[0]] = known = new HashSet<string>(StringComparer.Ordinal);
                    known.Add(fields[1]);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Area loot. " + ex.Message); }
        }

        private static void Save()
        {
            if (path == null) return;
            try
            {
                var text = new StringBuilder();
                foreach (var entry in drops.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    foreach (string id in entry.Value.OrderBy(id => id, StringComparer.Ordinal)) text.Append(entry.Key).Append('|').Append(id).Append('\n');
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Area loot. " + ex.Message); }
        }
    }

    internal static partial class DungeonLoot
    {
        private const string AreaPrefix = "ar_area_";
        internal static bool IsAreaId(string id) => id != null && id.StartsWith(AreaPrefix, StringComparison.Ordinal);

        private static bool DecodeArea(string id, out string scene, out int tier, out int level, out string sourceId)
        {
            scene = sourceId = null; tier = level = -1;
            if (!IsAreaId(id)) return false;
            var parts = id.Substring(AreaPrefix.Length).Split('_');
            if (parts.Length != 4 || TravelZones.Find(parts[0]) == null || !Read(parts[1], 1, TierNames.Length, out tier) || !Read(parts[2], 1, 99, out level)) return false;
            try { sourceId = Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])); }
            catch (FormatException) { return false; }
            scene = parts[0];
            return true;
        }

        // The level its strength goes by: the area's own, less for a character below it, more only for one who outgrew the area
        // and is paid for their own level.
        private static int AreaStrength(string scene, int level)
        {
            int usual = LevelOf(scene), top = TravelZones.Find(scene)?.MaxLevel ?? 0;
            return Mathf.Clamp(level > top + 3 ? level : Math.Min(level, Math.Max(1, usual)), 1, 99);
        }

        // An open-world area's own item, as strong as a dungeon's piece of that Heroic Tier.
        internal static Item AreaPiece(string scene, Item source, int tier, int level) => source == null || tier < 1 ? source
            : ResolveArea(GameData.ItemDB, FormattableString.Invariant(
                $"{AreaPrefix}{scene}_{Math.Min(tier, TierNames.Length)}_{AreaStrength(scene, level)}_{Convert.ToBase64String(Encoding.UTF8.GetBytes(source.Id))}")) ?? source;

        private static int GearLike(Item source)
        {
            int[] all = Enumerable.Range(0, Bases.Length).Where(index => TemplateFor(index) != null).ToArray();
            var same = all.Where(index => SameKind(source, TemplateFor(index))).ToArray();
            if (same.Length > 0) return same[0];
            // A weapon kind without a pattern, such as a one-hander for either hand.
            bool Weapon(Item item) => item.WeaponDmg > 0;
            var close = all.Where(index => Weapon(TemplateFor(index)) == Weapon(source) && (SlotFits(source.RequiredSlot, TemplateFor(index).RequiredSlot) || SlotFits(TemplateFor(index).RequiredSlot, source.RequiredSlot))).ToArray();
            return close.Length > 0 ? close[0] : -1;
        }

        private static Item ResolveArea(ItemDatabase database, string id)
        {
            if (!DecodeArea(id, out string scene, out int tier, out int level, out string sourceId) || !LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var source = database.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == sourceId);
            if (!Gear(source)) return null;
            int gear = GearLike(source);
            if (gear < 0) return null;
            var pattern = TemplateFor(gear);
            var item = UnityEngine.Object.Instantiate(source);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = $"{TierNames[tier - 1]} {source.ItemName}";
            item.Lore = $"{TravelZones.Find(scene)?.Name ?? scene} · Heroic Tier {tier}\n{source.Lore}";
            if (HeldKind(source))
            {
                int place = DungeonContracts.StableHash(scene) & 1023, rank = DungeonContracts.StableHash(sourceId) & 4095;
                var model = HeldModelAt(source, tier, place, rank);
                Color light = Color.HSVToRGB((place & 255) / 256f, .6f, .95f), piece = Color.HSVToRGB(Mathf.Repeat(rank * .618034f + tier * .137f, 1f), .75f, .95f);
                var charmPool = Charms();
                item.EquipmentToActivate = model.EquipmentToActivate;
                item.ItemIcon = KrakengardArt.Fused($"{id}_icon", model.ItemIcon, charmPool.Length == 0 ? null : charmPool[(place + rank) % charmPool.Length], light, piece, rank % 4 >= 2,
                    new KrakengardRelicProfile(0, tier, 0, gear, false), tier) ?? source.ItemIcon;
                SetHeldTint(id, light, piece, .6f, .42f + .02f * tier);
            }
            item.RareItem = true;
            float scale = .45f + .046f * level, budget = Budget(tier, false) * scale;
            bool armor = Defensive(gear), worn = Bases[gear].ArmorOrAccessory;
            int defense = Math.Max(0, tier - 2);
            int Scale(float value) => Mathf.RoundToInt(value * budget);
            // The same total a dungeon's piece of this kind has, shared out the way the area's own item shares it.
            if (pattern.WeaponDmg > 0 && source.WeaponDmg > 0)
                item.WeaponDmg = Math.Max(source.WeaponDmg, Mathf.RoundToInt(WeaponBudgetOf(tier, false) * (float)GripBonus(gear) * scale * pattern.WeaponDmg
                    * (pattern.WeaponDly > 0f && source.WeaponDly > 0f ? source.WeaponDly / pattern.WeaponDly : 1f)));
            item.HP = Math.Max(source.HP, Scale(pattern.HP + (worn ? 14 : 9)) + Mathf.RoundToInt((armor ? defense * (9 + 2 * defense) : worn ? 4 * defense : 0) * scale));
            item.Mana = Math.Max(source.Mana, Scale(pattern.Mana + 10));
            item.AC = Math.Max(source.AC, Scale(pattern.AC + (worn ? 3 : 0)) + (armor ? Mathf.RoundToInt(3 * defense * scale) : 0));
            int[] own = { source.Str, source.End, source.Dex, source.Agi, source.Int, source.Wis, source.Cha };
            int[] theirs = { pattern.Str, pattern.End, pattern.Dex, pattern.Agi, pattern.Int, pattern.Wis, pattern.Cha };
            var shape = own.Any(value => value > 0) ? own : theirs.Any(value => value > 0) ? theirs : new[] { 0, 1, 0, 0, 0, 0, 0 };
            float total = Math.Max(4, theirs.Sum(value => Math.Max(0, value)) + 2), whole = shape.Sum(value => Math.Max(0, value));
            int Attribute(int index) => Math.Max(own[index], shape[index] <= 0 ? own[index] : Mathf.Max(1, Scale(total * shape[index] / whole)));
            (item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha) = (Attribute(0), Attribute(1), Attribute(2), Attribute(3), Attribute(4), Attribute(5), Attribute(6));
            item.Res = Math.Max(source.Res, Scale(pattern.Res));
            int Resist(int value, int usual) => Math.Max(value, ResistBudget(value > 0 ? Math.Min(value, Math.Max(3, usual + 2)) : usual, tier, false, scale));
            item.MR = Resist(source.MR, pattern.MR);
            item.ER = Resist(source.ER, pattern.ER);
            item.PR = Resist(source.PR, pattern.PR);
            item.VR = Resist(source.VR, pattern.VR);
            item.ItemValue = Mathf.Max(source.ItemValue, Mathf.RoundToInt(source.ItemValue * PriceBudget(tier, false)));
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        private static (Affix Affix, float Amount)[] AreaAffixes(string id)
        {
            if (!DecodeArea(id, out _, out int tier, out _, out _)) return Array.Empty<(Affix, float)>();
            var random = new System.Random(DungeonContracts.StableHash(id));
            return AffixPool.OrderBy(_ => random.Next()).Take(AffixCount(tier, false)).Select(affix => (affix, AffixAmount(affix, tier, false))).ToArray();
        }

        internal static bool AreaSource(Item item, out string scene, out string sourceId) => DecodeArea(EquipmentEnchantments.OriginalId(item), out scene, out _, out _, out sourceId);
        // The dungeon a tiered piece belongs to.
        internal static string SceneOf(Item item) => Decode(EquipmentEnchantments.OriginalId(item), out var table, out _, out _, out _, out _) ? table.Scene : null;

        private static int AreaTier(Item item) => DecodeArea(EquipmentEnchantments.OriginalId(item), out _, out int tier, out _, out _) ? tier : 0;
    }
}
