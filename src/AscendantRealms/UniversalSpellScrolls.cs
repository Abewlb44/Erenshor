using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal const float UniversalScrollBaseChance = .028f;

        private static ItemDatabase universalScrollDatabase;
        private static Item[] universalScrollPool;
        private static HashSet<string> nativeScrollKeys;
        private const string NativeFusionScrollPrefix = "ar_native_fusion_scroll_";
        private readonly Dictionary<string, Item> nativeFusionScrolls = new Dictionary<string, Item>(StringComparer.Ordinal);

        internal static Item[] NativeSpellScrolls()
        {
            var database = GameData.ItemDB;
            if (database == null) return System.Array.Empty<Item>();
            if (universalScrollDatabase != database || universalScrollPool == null || universalScrollPool.Length == 0)
            {
                universalScrollPool = (database.ItemDB ?? System.Array.Empty<Item>())
                    .Concat(new[] { active?.MinorRegenerationScroll() }).Where(IsNativeSpellScroll).ToArray();
                nativeScrollKeys = new HashSet<string>(universalScrollPool.Where(item => !item.TeachSpell.WornEffect)
                    .Select(item => SpellKey(item.TeachSpell)), StringComparer.Ordinal);
                universalScrollDatabase = database;
            }
            return universalScrollPool;
        }

        private static bool CanHaveNativeFusionScroll(Spell spell) =>
            spell != null && !spell.WornEffect && !string.IsNullOrEmpty(spell.Id) && spell.Id.All(char.IsDigit)
            && !string.IsNullOrEmpty(spell.SpellName) && !spell.SpellName.StartsWith("Aura:", StringComparison.OrdinalIgnoreCase);

        private Item NativeFusionScroll(Spell spell)
        {
            if (!CanHaveNativeFusionScroll(spell)) return null;
            if (nativeFusionScrolls.TryGetValue(spell.Id, out var item)) return item;
            item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.Id = NativeFusionScrollPrefix + spell.Id;
            item.name = item.ItemName = "Spell Scroll: " + spell.SpellName;
            item.ItemIcon = NativeScrollIcon();
            item.Classes = spell.UsedBy == null ? new List<Class>() : new List<Class>(spell.UsedBy);
            item.RequiredSlot = Item.SlotType.General;
            item.TeachSpell = spell;
            item.Stackable = true;
            item.PlayerCannotSell = true;
            nativeFusionScrolls.Add(spell.Id, item);
            return item;
        }

        private static IEnumerable<Item> LearnedSpellsWithoutScrolls()
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game?.GetLedger(player) == null || nativeScrollKeys == null) yield break;
            foreach (var spell in game.LearnedSpells())
                if (CanHaveNativeFusionScroll(spell) && !nativeScrollKeys.Contains(SpellKey(spell)))
                    yield return game.NativeFusionScroll(spell);
        }

        private void DisposeNativeFusionScrolls()
        {
            foreach (var item in nativeFusionScrolls.Values) UnityEngine.Object.Destroy(item);
            nativeFusionScrolls.Clear();
            universalScrollDatabase = null;
            universalScrollPool = null;
            nativeScrollKeys = null;
        }

        private static bool SpellScrollMatchesLevel(Item item, int mobLevel) =>
            !IsNativeSpellScroll(item) || item.TeachSpell.RequiredLevel <= mobLevel;

        private static void RemoveOverLevelSpellScrolls(LootTable loot, int mobLevel)
        {
            for (int i = loot.ActualDrops.Count - 1; i >= 0; i--)
            {
                if (SpellScrollMatchesLevel(loot.ActualDrops[i], mobLevel)) continue;
                loot.ActualDrops.RemoveAt(i);
                loot.ActualDropsQual.RemoveAt(i);
            }
        }

        internal static bool TryDropUniversalSpellScroll(LootTable loot, Inventory inventory, int lootSlots, int mobLevel, int tier, float roll)
        {
            if (roll >= HeroicRewards.BoostDropChance(UniversalScrollBaseChance, tier)
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return false;

            var existingSpells = new System.Collections.Generic.HashSet<string>(new[]
            {
                loot.GuaranteeOneDrop, loot.CommonDrop, loot.UncommonDrop, loot.RareDrop,
                loot.LegendaryDrop, loot.UltraRareDrop, loot.ActualDrops
            }.Where(table => table != null).SelectMany(table => table)
                .Where(IsNativeSpellScroll).Select(scroll => scroll.TeachSpell.Id));
            var eligible = NativeSpellScrolls().Concat(LearnedSpellsWithoutScrolls()).Where(scroll => SpellScrollMatchesLevel(scroll, mobLevel)
                && !existingSpells.Contains(scroll.TeachSpell.Id)
                && (!scroll.Unique || inventory != null && !inventory.HasItem(scroll, false)))
                .GroupBy(scroll => scroll.TeachSpell.Id).Select(spell => spell.First()).ToArray();
            if (eligible.Length == 0) return false;
            var item = eligible[UnityEngine.Random.Range(0, eligible.Length)];
            if (loot.ActualDrops.Count < lootSlots)
            {
                AddLoot(loot, item);
                return true;
            }

            if (inventory?.AddItemToInv(item, 1) != true) return false;
            LogSpellProgress($"{item.ItemName} was added to your Spells bag.");
            return true;
        }
    }
}
