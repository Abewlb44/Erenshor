using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // Levelling gear: in normal mode every dungeon has seven pieces of its own (two weapons, three armor, two jewelry or a
    // shield) and one signature piece for each class. A piece is a vanilla item of the dungeon's level made a little
    // stronger, with a light version of the tiered affixes; signature pieces also strengthen one part of their class's kit.
    // Heroic Tiers drop the tiered pieces instead.
    internal static partial class DungeonLoot
    {
        private const string LevelPrefix = "ar_lv_";
        // Saved item IDs hold these positions: append only.
        private static readonly string[] LevelTitles = { "Explorer's", "Delver's", "Seeker's", "Pathfinder's", "Scout's", "Wayfarer's", "Adventurer's" };
        private const int LevelSignatures = 10;
        internal const float LevelBossChance = .35f, LevelSignatureChance = .12f, LevelTrashChance = .015f, LevelChampionChance = .3f;
        private const float LevelBudget = 1.15f, LevelSignatureBudget = 1.25f;

        internal static bool IsLevelId(string id) => id != null && id.StartsWith(LevelPrefix, StringComparison.Ordinal);

        private static bool DecodeLevel(string id, out DungeonTable table, out int piece, out string templateId)
        {
            table = null; piece = -1; templateId = null;
            if (!IsLevelId(id)) return false;
            string rest = id.Substring(LevelPrefix.Length);
            table = Array.Find(Tables, entry => rest.StartsWith(entry.Prefix, StringComparison.Ordinal));
            if (table == null) return false;
            var parts = rest.Substring(table.Prefix.Length).Split('_');
            if (parts.Length != 2 || !Read(parts[0], 0, LevelSignatures + SignatureClasses.Length - 1, out piece)
                || piece >= LevelTitles.Length && piece < LevelSignatures) return false;
            try { templateId = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1])); }
            catch (FormatException) { return false; }
            return true;
        }

        // The one-handed blade and the back slot each have a second design here, so only the first of each is listed.
        private static readonly int[] LevelMelee = { 0, TwoHandedBase, DaggerBase }, LevelCaster = { 1, 5, 2, 4 },
            LevelArmor = { 6, 7, 8, 9, 10, 11, GlovesBase }, LevelTrinkets = { 12, 13, 14, 15, ShieldBase };

        // The kinds of gear a piece can be, the preferred one first: the next is used when vanilla has nothing near the
        // dungeon's level. The dungeon's place in the list spreads the kinds over the dungeons.
        private static IEnumerable<int> LevelGearKinds(DungeonTable table, int piece)
        {
            int place = Array.IndexOf(Tables, table);
            IEnumerable<int> From(int[] kinds, int start) => Enumerable.Range(0, kinds.Length).Select(step => kinds[(start + step) % kinds.Length]);
            if (piece >= LevelSignatures)
            {
                int classIndex = piece - LevelSignatures;
                var weapons = From(SignatureWeapons[classIndex], place / 2 + classIndex);
                var armor = From(LevelArmor, place + classIndex);
                var trinkets = From(LevelTrinkets, place / 4 + classIndex);
                return place % 2 == 0 ? weapons.Concat(armor).Concat(trinkets) : place % 4 == 1 ? armor.Concat(trinkets) : trinkets.Concat(armor);
            }
            switch (piece)
            {
                case 0: return From(LevelMelee, place);
                case 1: return From(LevelCaster, place);
                // Every other armor kind, so the three pieces differ.
                case 2:
                case 3:
                case 4: return From(LevelArmor, place * 3 + (piece - 2) * 2).Concat(From(LevelTrinkets, place));
                default: return From(LevelTrinkets, place + (piece - 5) * 2).Concat(From(LevelArmor, place * 3 + 1 + (piece - 5) * 2));
            }
        }

        internal static int LevelOf(string scene)
        {
            var area = TravelZones.Find(scene);
            return area == null ? 0 : (area.MinLevel + area.MaxLevel + 1) / 2;
        }

        // The vanilla item a piece is made from: the right kind, as close to the dungeon's level as there is.
        private static Item LevelTemplate(DungeonTable table, int piece)
        {
            int level = LevelOf(table.Scene);
            string className = piece >= LevelSignatures ? SignatureClasses[piece - LevelSignatures] : null;
            Item best = null;
            int bestGap = int.MaxValue;
            foreach (int gear in LevelGearKinds(table, piece))
            {
                var found = Nearest(gear);
                if (found == null) continue;
                int gap = Math.Abs(found.ItemLevel - level);
                if (gap < bestGap) { best = found; bestGap = gap; }
                if (bestGap <= 4) break;
            }
            return best;

            Item Nearest(int gear)
            {
                var kind = TemplateFor(gear);
                if (kind == null) return null;
                var pool = currentDatabase.ItemDB.Where(item => Gear(item) && item.ItemIcon != null && item.ItemLevel > 0 && !item.Unique && !item.Relic
                    && SameKind(item, kind)).GroupBy(item => item.Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
                var fitting = className == null ? pool
                    : pool.Where(item => item.Classes == null || item.Classes.Count == 0 || item.Classes.Any(cls => cls != null && cls.DisplayName == className)).ToArray();
                if (fitting.Length == 0) return null;
                int nearest = fitting.Min(item => Math.Abs(item.ItemLevel - level));
                var near = fitting.Where(item => Math.Abs(item.ItemLevel - level) <= Math.Max(2, nearest)).OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
                return near[(Array.IndexOf(Tables, table) * 5 + piece * 3) % near.Length];
            }
        }

        // The gear kind of a vanilla item, for names and icons.
        private static int LevelKindOf(Item template)
        {
            for (int gear = 0; gear < Bases.Length; gear++)
                if (TemplateFor(gear) is Item kind && SameKind(template, kind)) return gear;
            return 0;
        }

        private static Item LevelPiece(DungeonTable table, int piece)
        {
            if (!LoadTemplates(GameData.ItemDB)) return null;
            var template = LevelTemplate(table, piece);
            return template == null ? null : ResolveLevelGear(GameData.ItemDB,
                FormattableString.Invariant($"{LevelPrefix}{table.Prefix}{piece}_{Convert.ToBase64String(Encoding.UTF8.GetBytes(template.Id))}"));
        }

        private static Signature LevelSignatureOf(DungeonTable table, int classIndex) => SignatureOf(table, 0, classIndex);

        private static string PlaceName(DungeonTable table) => table.Name.StartsWith("The ", StringComparison.Ordinal) ? "the " + table.Name.Substring(4) : table.Name;

        private static Item ResolveLevelGear(ItemDatabase database, string id)
        {
            if (!DecodeLevel(id, out var table, out int piece, out string templateId) || !LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var template = database.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == templateId);
            if (!Gear(template)) return null;
            bool signature = piece >= LevelSignatures;
            int classIndex = piece - LevelSignatures, gear = LevelKindOf(template);
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            string title = signature ? LevelSignatureOf(table, classIndex).Title : LevelTitles[piece];
            item.name = item.ItemName = $"{title} {GearName(table, gear, template)} of {PlaceName(table)}";
            int rank = 170 + piece;
            var charmPool = Charms();
            var charm = charmPool.Length == 0 ? null : charmPool[(Array.IndexOf(Tables, table) * 7 + piece * 3) % charmPool.Length];
            var model = HeldModel(template, Array.IndexOf(Tables, table), piece);
            if (HeldKind(template)) SetHeldTint(id, ThemeOf(table)?.Energy ?? DungeonColor(table, 1), PieceColor(table, 1, rank), .35f, .38f);
            item.EquipmentToActivate = model.EquipmentToActivate;
            item.ItemIcon = KrakengardArt.Fused($"{id}_icon", model.ItemIcon, charm, DungeonColor(table, 1), PieceColor(table, 1, rank), rank % 4 >= 2,
                new KrakengardRelicProfile(0, 1, 0, gear, signature), 1) ?? template.ItemIcon;
            item.Lore = $"{table.Name} · Levelling gear"
                + (signature ? $"\nBoss drop · any boss of {table.Name}" : $"\nDrops from the bosses, champions and, rarely, the enemies of {table.Name}")
                + (string.IsNullOrWhiteSpace(template.Lore) || model != template ? "" : "\n" + template.Lore.Trim());
            item.Unique = item.Relic = item.NoTradeNoDestroy = item.PlayerCannotSell = item.SimPlayersCantGet = false;
            item.RareItem = signature;
            float budget = signature ? LevelSignatureBudget : LevelBudget;
            // Small numbers still grow by one, so the piece is always better than the item it came from.
            int Scale(int value) => value <= 0 ? value : Math.Max(value + 1, Mathf.RoundToInt(value * budget));
            item.WeaponDmg = Scale(template.WeaponDmg);
            item.HP = Scale(template.HP) + 2 + template.ItemLevel / 2;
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
            // Resistances stay the template's own: they come from every slot and add up fast enough.
            item.ItemValue = Mathf.Max(1, Mathf.RoundToInt(template.ItemValue * budget));
            if (signature)
            {
                var effect = LevelSignatureOf(table, classIndex);
                string className = SignatureClasses[classIndex];
                if (templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone))
                    item.Classes = everyone.Classes.Where(kind => kind != null && kind.DisplayName == className).ToList();
                var stats = SignatureStats[classIndex];
                item.Lore += $"\n{className} signature · +{SignaturePercent(effect, 0)}% damage with {effect.Covers}"
                    + $" · +{SignatureStatAmount(0)}% {StatName(stats[0])} · +{SignatureStatAmount(0)}% {StatName(stats[1])}";
            }
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        // One light affix, two on signature pieces: about half of what a Tier 1 piece carries.
        private static (Affix Affix, float Amount)[] LevelAffixes(string id)
        {
            if (!DecodeLevel(id, out var table, out int piece, out _)) return Array.Empty<(Affix, float)>();
            int first = (Array.IndexOf(Tables, table) * 37 + piece * 11) % AffixPool.Length;
            int second = (first + 17 + Array.IndexOf(Tables, table)) % AffixPool.Length;
            return (piece >= LevelSignatures ? new[] { first, second } : new[] { first })
                .Select(index => (AffixPool[index], AffixAmount(AffixPool[index], 0, false))).ToArray();
        }

        private static bool LevelSignature(Item item, out int classIndex, out Signature signature)
        {
            classIndex = -1; signature = null;
            if (!DecodeLevel(EquipmentEnchantments.OriginalId(item), out var table, out int piece, out _) || piece < LevelSignatures) return false;
            classIndex = piece - LevelSignatures;
            signature = LevelSignatureOf(table, classIndex);
            return true;
        }

        // For the loot beam and the chest's colours: green for a dungeon piece, the next colour for a signature.
        private static int LevelGearRarity(Item item) => item?.Id != null && DecodeLevel(EquipmentEnchantments.OriginalId(item), out _, out int piece, out _)
            ? piece >= LevelSignatures ? 2 : 1 : 0;

        // The pieces a dungeon offers a player, their class's signature first.
        private static IEnumerable<Item> LevelPieces(DungeonTable table, Stats player)
        {
            int own = Array.IndexOf(SignatureClasses, player?.CharacterClass?.DisplayName);
            var pieces = Enumerable.Range(0, LevelTitles.Length);
            if (own >= 0) pieces = new[] { LevelSignatures + own }.Concat(pieces);
            return pieces.Select(piece => LevelPiece(table, piece)).Where(item => item != null);
        }

        internal static IEnumerable<Item> AllLevelPieces(string scene)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            return table == null ? Enumerable.Empty<Item>() : Enumerable.Range(0, LevelTitles.Length)
                .Concat(Enumerable.Range(LevelSignatures, SignatureClasses.Length)).Select(piece => LevelPiece(table, piece));
        }

        internal static IEnumerable<string> LootScenes => Tables.Select(table => table.Scene);

        internal static Item LevelTemplateOf(Item item) => DecodeLevel(item?.Id, out _, out _, out string id)
            ? currentDatabase.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == id) : null;

        // One of the dungeon's ordinary pieces, usually something the player's class can use.
        internal static Item RandomLevelPiece(string scene, Stats player)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            if (table == null) return null;
            var pieces = Enumerable.Range(0, LevelTitles.Length).Select(piece => LevelPiece(table, piece)).Where(item => item != null).ToArray();
            var usable = pieces.Where(item => item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player?.CharacterClass)).ToArray();
            if (usable.Length > 0 && UnityEngine.Random.value < OwnClassSignatureShare) pieces = usable;
            return pieces.Length > 0 ? pieces[UnityEngine.Random.Range(0, pieces.Length)] : null;
        }

        // Normal mode: a boss, a champion and now and then an ordinary enemy add one of the dungeon's pieces to their usual loot.
        private static void AddLevelGear(LootTable loot, DungeonTable table, bool boss)
        {
            if (loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var player = GameData.PlayerStats;
            // With level sync, an outgrown dungeon drops the pieces of the one nearest the player's level.
            string scene = LevelSync.GearScene(table.Scene);
            if (scene != table.Scene) table = Array.Find(Tables, candidate => candidate.Scene == scene) ?? table;
            void Add(Item item)
            {
                if (item == null) return;
                loot.ActualDrops.Add(item);
                loot.ActualDropsQual.Add(1);
            }
            float chance = boss ? LevelBossChance : Champions.IsChampion(loot) ? LevelChampionChance : LevelTrashChance;
            if (UnityEngine.Random.value < DungeonTwists.GearChance(chance)) Add(RandomLevelPiece(table.Scene, player));
            if (boss && UnityEngine.Random.value < DungeonTwists.SignatureChance(LevelSignatureChance))
            {
                int own = Array.IndexOf(SignatureClasses, player?.CharacterClass?.DisplayName);
                Add(LevelPiece(table, LevelSignatures + (own >= 0 && UnityEngine.Random.value < OwnClassSignatureShare ? own
                    : UnityEngine.Random.Range(0, SignatureClasses.Length))));
            }
        }
    }
}
