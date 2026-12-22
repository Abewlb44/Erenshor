using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Every tiered piece carries its own mix of extra stats on top of its base stats: two on pieces from ordinary enemies,
    // three from bosses and four from bosses at Tier 6 and up. The pool holds every stat the game and the mod know:
    // resists and Resonance (on the item itself), the enchantment stats (crit, haste, lifesteal, mana regeneration...),
    // the constellation stats (school damage, healing, regeneration, cooldown recovery...) and block chance.
    //
    // The mix is a fixed function of the piece's place in its dungeon tier, so it never changes between sessions, and
    // that function gives every piece in a dungeon tier a different combination.
    internal static partial class DungeonLoot
    {
        internal enum AffixHook { Native, Atlas, Enchant, Block }

        internal readonly struct Affix
        {
            internal readonly AffixHook Hook;
            internal readonly AtlasStat Atlas;
            internal readonly EquipmentEnchantments.Kind Enchant;
            internal Affix(AffixHook hook, AtlasStat atlas = default, EquipmentEnchantments.Kind enchant = default)
            {
                Hook = hook; Atlas = atlas; Enchant = enchant;
            }
        }

        // Append only: a piece's mix is derived from positions in this list.
        internal static readonly Affix[] AffixPool = BuildAffixPool();

        private static Affix[] BuildAffixPool()
        {
            var pool = new List<Affix>();
            // On the item: Resonance, the four resists, HP, mana and AC.
            foreach (var kind in new[]
            {
                EquipmentEnchantments.Kind.Resonant, EquipmentEnchantments.Kind.Spellward, EquipmentEnchantments.Kind.Elementward,
                EquipmentEnchantments.Kind.Antivenom, EquipmentEnchantments.Kind.Voidward, EquipmentEnchantments.Kind.Vitality,
                EquipmentEnchantments.Kind.Reservoir, EquipmentEnchantments.Kind.Plated
            }) pool.Add(new Affix(AffixHook.Native, enchant: kind));
            // Enchantment stats.
            foreach (var kind in new[]
            {
                EquipmentEnchantments.Kind.Arcane, EquipmentEnchantments.Kind.Rejuvenating, EquipmentEnchantments.Kind.Vampiric,
                EquipmentEnchantments.Kind.Swiftcast, EquipmentEnchantments.Kind.Guardian, EquipmentEnchantments.Kind.Beastmaster,
                EquipmentEnchantments.Kind.Precise, EquipmentEnchantments.Kind.Spiritual, EquipmentEnchantments.Kind.Quickstrike,
                EquipmentEnchantments.Kind.Vicious, EquipmentEnchantments.Kind.Fleet, EquipmentEnchantments.Kind.Siphoning,
                EquipmentEnchantments.Kind.Restoring, EquipmentEnchantments.Kind.Hamstring, EquipmentEnchantments.Kind.Steadfast,
                EquipmentEnchantments.Kind.Farcast, EquipmentEnchantments.Kind.Assault, EquipmentEnchantments.Kind.Withering,
                EquipmentEnchantments.Kind.SpellPrecision, EquipmentEnchantments.Kind.SpellFerocity, EquipmentEnchantments.Kind.Holy,
                EquipmentEnchantments.Kind.Haste
            }) pool.Add(new Affix(AffixHook.Enchant, enchant: kind));
            // Constellation stats.
            foreach (var stat in new[]
            {
                AtlasStat.Regeneration, AtlasStat.ManaRegeneration, AtlasStat.Healing, AtlasStat.PeriodicDamage, AtlasStat.MeleeDamage,
                AtlasStat.CastSpeed, AtlasStat.Recovery, AtlasStat.Guard, AtlasStat.CompanionDamage, AtlasStat.CompanionGuard,
                AtlasStat.ManaEfficiency, AtlasStat.AuraPotency, AtlasStat.BuffPotency, AtlasStat.BuffDuration,
                AtlasStat.LightningDamage, AtlasStat.PoisonDamage, AtlasStat.FireDamage, AtlasStat.FrostDamage, AtlasStat.ArcaneDamage,
                AtlasStat.MagicDamage, AtlasStat.VoidDamage, AtlasStat.BloodDamage, AtlasStat.WaterDamage
            }) pool.Add(new Affix(AffixHook.Atlas, atlas: stat));
            pool.Add(new Affix(AffixHook.Block));
            return pool.ToArray();
        }

        internal const float BlockReduction = .5f;
        private const float BlockCap = 35f;

        private static readonly Dictionary<string, (int Index, int Amount)[]> AffixCache =
            new Dictionary<string, (int, int)[]>(StringComparer.Ordinal);

        internal static int AffixCount(int tier, bool boss) => !boss ? 2 : tier >= 6 ? 4 : 3;

        // The enchantment tier whose strength one affix has: about half the dungeon tier, a step more from bosses.
        private static int AffixTier(int tier, bool boss) => Mathf.Clamp((tier + 1) / 2 + (boss ? 1 : 0), 1, 6);

        internal static int AffixAmount(Affix affix, int tier, bool boss) => affix.Hook switch
        {
            AffixHook.Atlas => Math.Max(1, Mathf.RoundToInt(AttunedSecondary(tier) * (boss ? 1.25f : 1f))),
            AffixHook.Block => 2 + tier / 2 + (boss ? 1 : 0),
            _ => Math.Max(1, Mathf.RoundToInt(EquipmentEnchantments.Percent(affix.Enchant, AffixTier(tier, boss))))
        };

        // A piece's place among the pieces of its dungeon tier: family and a compact form of its entry.
        private static int PieceIndex(int family, int entry)
        {
            int compact = entry < AttunedEntry ? Math.Min(entry, 39)
                : entry < SignatureEntry ? 40 + Math.Min(entry - AttunedEntry, 55)
                : 96 + Math.Min(entry - SignatureEntry, 15);
            return family * 112 + compact;
        }

        private static long Choose(int n, int k)
        {
            if (k < 0 || k > n) return 0;
            long result = 1;
            for (int i = 1; i <= k; i++) result = result * (n - k + i) / i;
            return result;
        }

        private static long Gcd(long a, long b) { while (b != 0) (a, b) = (b, a % b); return a; }

        // The combination with this rank, in the combinatorial number system.
        private static int[] Unrank(long rank, int n, int k)
        {
            var picks = new int[k];
            int top = n;
            for (int slot = k; slot >= 1; slot--)
            {
                int c = slot - 1;
                while (Choose(c + 1, slot) <= rank) c++;
                picks[slot - 1] = c;
                rank -= Choose(c, slot);
                top = c;
            }
            return picks;
        }

        // Distinct pieces of one dungeon tier map to distinct ranks: rank = index × step + offset (mod the number of
        // combinations), with a step that shares no factor with it.
        internal static int[] AffixIndices(int tableIndex, int tier, int family, int entry, bool boss)
        {
            int n = AffixPool.Length, k = AffixCount(tier, boss);
            long combinations = Choose(n, k);
            long step = new long[] { 7919, 7927, 7933, 7937, 104729 }.First(prime => Gcd(prime, combinations) == 1);
            long offset = (tableIndex * 7919L + tier * 104729L) % combinations;
            long rank = (PieceIndex(family, entry) * step + offset) % combinations;
            return Unrank(rank, n, k);
        }

        private static (int Index, int Amount)[] AffixesOf(DungeonTable table, int family, int tier, int entry)
        {
            string key = table.Prefix + family + "_" + tier + "_" + entry;
            if (AffixCache.TryGetValue(key, out var cached)) return cached;
            bool boss = table.Families[family].Boss;
            var rolled = AffixIndices(Array.IndexOf(Tables, table), tier, family, entry, boss)
                .Select(index => (index, AffixAmount(AffixPool[index], tier, boss))).ToArray();
            return AffixCache[key] = rolled;
        }

        internal static IReadOnlyList<(Affix Affix, int Amount)> ItemAffixes(Item item)
        {
            if (item?.Id == null || !Decode(EquipmentEnchantments.OriginalId(item), out var table, out int family, out int tier, out int entry, out _))
                return Array.Empty<(Affix, int)>();
            return AffixesOf(table, family, tier, entry).Select(entry2 => (AffixPool[entry2.Index], entry2.Amount)).ToArray();
        }

        private static void ApplyAffixes(Item item, DungeonTable table, int family, int tier, int entry)
        {
            var lines = new List<string>();
            foreach (var (index, amount) in AffixesOf(table, family, tier, entry))
            {
                var affix = AffixPool[index];
                if (affix.Hook == AffixHook.Native)
                    switch (affix.Enchant)
                    {
                        case EquipmentEnchantments.Kind.Resonant: item.Res += amount; break;
                        case EquipmentEnchantments.Kind.Spellward: item.MR += amount; break;
                        case EquipmentEnchantments.Kind.Elementward: item.ER += amount; break;
                        case EquipmentEnchantments.Kind.Antivenom: item.PR += amount; break;
                        case EquipmentEnchantments.Kind.Voidward: item.VR += amount; break;
                        case EquipmentEnchantments.Kind.Vitality: item.HP += amount; break;
                        case EquipmentEnchantments.Kind.Reservoir: item.Mana += amount; break;
                        case EquipmentEnchantments.Kind.Plated: item.AC += amount; break;
                    }
                lines.Add(AffixText(affix, amount));
            }
            item.Lore += "\nAffixes · " + string.Join(" · ", lines);
        }

        internal static string AffixText(Affix affix, int amount) => affix.Hook switch
        {
            AffixHook.Atlas => $"+{amount}% {StatName(affix.Atlas)}",
            AffixHook.Block => $"+{amount}% block chance (blocks halve a physical hit)",
            AffixHook.Native => affix.Enchant switch
            {
                EquipmentEnchantments.Kind.Resonant => $"+{amount} Resonance",
                EquipmentEnchantments.Kind.Spellward => $"+{amount} magic resist",
                EquipmentEnchantments.Kind.Elementward => $"+{amount} elemental resist",
                EquipmentEnchantments.Kind.Antivenom => $"+{amount} poison resist",
                EquipmentEnchantments.Kind.Voidward => $"+{amount} void resist",
                EquipmentEnchantments.Kind.Vitality => $"+{amount} HP",
                EquipmentEnchantments.Kind.Reservoir => $"+{amount} mana",
                _ => $"+{amount} AC"
            },
            _ => EquipmentEnchantments.AffixSummary(affix.Enchant, amount)
        };

        // What the player's equipped tiered gear adds: constellation stats, enchantment stats and block chance.
        private static int affixFrame = -1;
        private static readonly int[] AffixAtlasTotals = new int[AtlasPassives.Count];
        private static readonly float[] AffixEnchantTotals = new float[Enum.GetValues(typeof(EquipmentEnchantments.Kind)).Length];
        private static float affixBlock;

        private static void RefreshAffixes()
        {
            if (affixFrame == Time.frameCount) return;
            affixFrame = Time.frameCount;
            Array.Clear(AffixAtlasTotals, 0, AffixAtlasTotals.Length);
            Array.Clear(AffixEnchantTotals, 0, AffixEnchantTotals.Length);
            affixBlock = 0f;
            RefreshSignatures();
            var slots = GameData.PlayerStats?.MyInv?.EquipmentSlots;
            if (slots == null) return;
            foreach (var slot in slots)
                foreach (var (affix, amount) in ItemAffixes(slot?.MyItem))
                    switch (affix.Hook)
                    {
                        case AffixHook.Atlas: AffixAtlasTotals[(int)affix.Atlas] += amount; break;
                        case AffixHook.Enchant: AffixEnchantTotals[(int)affix.Enchant] += amount; break;
                        case AffixHook.Block: affixBlock += amount; break;
                    }
        }

        internal static int AffixAtlasBonus(AtlasStat stat)
        {
            RefreshAffixes();
            return AffixAtlasTotals[(int)stat] + SignatureAtlasBonus(stat);
        }

        internal static void AddAffixEnchantTotals(float[] totals)
        {
            RefreshAffixes();
            for (int i = 0; i < totals.Length && i < AffixEnchantTotals.Length; i++) totals[i] += AffixEnchantTotals[i];
        }

        internal static float BlockChance()
        {
            RefreshAffixes();
            return AtlasPassives.Taper(affixBlock, 15f, BlockCap - 15f);
        }

        internal static void InstallAffixes(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: new HarmonyMethod(typeof(DungeonLoot), nameof(BlockHit)) { priority = Priority.HigherThanNormal });
        }

        internal static int LastBlocked;

        // A physical hit from an enemy on the player can be blocked, halving it.
        private static void BlockHit(Character __instance, ref int __0, GameData.DamageType __2, Character __3)
        {
            if (__0 <= 1 || __2 != GameData.DamageType.Physical || __3 == null || __3 == __instance) return;
            var player = GameData.PlayerStats;
            if (player == null || __instance != player.Myself || !FusionTestSession.IsActive(player)) return;
            float chance = BlockChance();
            if (chance <= 0f || UnityEngine.Random.value * 100f >= chance) return;
            int blocked = Mathf.RoundToInt(__0 * BlockReduction);
            __0 -= blocked;
            LastBlocked = blocked;
            UpdateSocialLog.LogAdd($"You block {blocked} damage.", "lightblue");
        }
    }
}
