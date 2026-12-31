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
        internal enum AffixHook { Native, Atlas, Enchant, Block, Pet }

        internal readonly struct Affix
        {
            internal readonly AffixHook Hook;
            internal readonly AtlasStat Atlas;
            internal readonly EquipmentEnchantments.Kind Enchant;
            internal readonly PetStat Pet;
            internal Affix(AffixHook hook, AtlasStat atlas = default, EquipmentEnchantments.Kind enchant = default, PetStat pet = default)
            {
                Hook = hook; Atlas = atlas; Enchant = enchant; Pet = pet;
            }
        }

        // Fixed: a piece's mix is derived from positions in this list and its length, so any change rerolls every piece.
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
            foreach (PetStat stat in Enum.GetValues(typeof(PetStat))) pool.Add(new Affix(AffixHook.Pet, pet: stat));
            return pool.ToArray();
        }

        internal const float BlockReduction = .5f;
        private const float BlockCap = 35f;

        private static readonly Dictionary<string, (Affix Affix, float Amount)[]> AffixCache =
            new Dictionary<string, (Affix, float)[]>(StringComparer.Ordinal);

        internal static int AffixCount(int tier, bool boss) => !boss ? 2 : tier >= 6 ? 4 : 3;

        // Every slot can carry an affix, while an enchantment only fits a few, so percentages have their own scale here: 3 at
        // Tier 0 and (8 × share) at Tier 10, a quarter more from bosses. Every tier is a step up.
        private static float AffixPercent(int tier, bool boss, float share = 1f) =>
            Tenths((3f + (.8f * share - .3f) * tier) * (boss ? 1.25f : 1f));

        private static float Tenths(float value) => (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);

        // How strong an enchantment stat is next to the constellation stats. Stats that multiply every hit get less.
        private static float AffixShare(EquipmentEnchantments.Kind kind) => kind switch
        {
            EquipmentEnchantments.Kind.Arcane => .8f,           // every school at once
            EquipmentEnchantments.Kind.Vicious => .8f,          // weapon and spell criticals
            EquipmentEnchantments.Kind.Holy => .6f,
            EquipmentEnchantments.Kind.Quickstrike => .6f,
            EquipmentEnchantments.Kind.Haste => .5f,            // attacks and casts
            EquipmentEnchantments.Kind.Precise => .5f,
            EquipmentEnchantments.Kind.SpellPrecision => .5f,
            EquipmentEnchantments.Kind.Guardian => GuardShare,
            _ => EquipmentEnchantments.IsFlat(kind) ? 0f : 1f
        };
        private const float GuardShare = 1.2f;

        // Stats of the item itself (resists, HP, mana, AC, Resonance) and other flat amounts keep the enchantment's
        // strength: tier 1 to 5 of it from ordinary enemies, 2 to 6 from bosses, moving a little with every dungeon tier.
        private static float EnchantStrength(EquipmentEnchantments.Kind kind, int tier, bool boss)
        {
            float at = tier < 1 ? 1f : (boss ? 2f : 1f) + (tier - 1) * 4f / 9f;
            int low = Mathf.Clamp(Mathf.FloorToInt(at + .001f), 1, 6), high = Math.Min(6, low + 1);
            return Mathf.Lerp(EquipmentEnchantments.Percent(kind, low), EquipmentEnchantments.Percent(kind, high), at - low);
        }

        // A worthwhile start: percentages begin at 3 (pets at 2). Tier 0 is levelling gear.
        internal static float AffixAmount(Affix affix, int tier, bool boss)
        {
            switch (affix.Hook)
            {
                case AffixHook.Atlas: return AffixPercent(tier, boss, affix.Atlas == AtlasStat.Guard ? GuardShare : 1f);
                case AffixHook.Block: return Mathf.RoundToInt(3f + .5f * tier) + (boss ? 1 : 0);
                case AffixHook.Pet: return Math.Max(affix.Pet == PetStat.Leech ? 1 : 2, PetStatAmount(affix.Pet, tier, boss ? .95f : .75f));
            }
            // Life steal heals from every hit, so it is the smallest.
            if (affix.Enchant == EquipmentEnchantments.Kind.Vampiric) return Math.Max(1f, Tenths((1f + .3f * tier) * (boss ? 1.25f : 1f)));
            float share = affix.Hook == AffixHook.Enchant ? AffixShare(affix.Enchant) : 0f;
            if (share > 0f) return AffixPercent(tier, boss, share);
            return Math.Max(affix.Enchant == EquipmentEnchantments.Kind.Siphoning ? 1 : 3, Mathf.RoundToInt(EnchantStrength(affix.Enchant, tier, boss)));
        }

        // The most a full set's affixes add of the stats that multiply every hit: full value up to Start, then less and less.
        private static readonly (EquipmentEnchantments.Kind Kind, float Start, float Headroom)[] AffixLimits =
        {
            (EquipmentEnchantments.Kind.Vampiric, 8f, 4f),
            (EquipmentEnchantments.Kind.Holy, 25f, 35f),
            (EquipmentEnchantments.Kind.Vicious, 30f, 45f),
            (EquipmentEnchantments.Kind.SpellFerocity, 30f, 45f),
            (EquipmentEnchantments.Kind.Arcane, 60f, 60f)
        };

        // Affixes gain more from fusion than the item's own stats: 2.5 times their start at +10. The ones that are part of the
        // item (resists, HP, mana, AC, Resonance) grow with those stats.
        internal static float AffixPower(int rank) => 1f + (EquipmentFusion.Power(rank) - 1f) * (1.5f / (EquipmentFusion.Power(EquipmentFusion.MaxRank) - 1f));

        // The entries of ordinary enemies' pieces that are guaranteed their own mix; far more than any enemy's gear pool.
        internal const int TrashEntries = 100;

        // A piece's place among the pieces of its dungeon tier. Bosses and ordinary enemies are numbered apart, because their
        // pieces carry different numbers of affixes. An ordinary enemy's piece can also have the previous tier's design, or
        // at Tier 1 be a promoted vanilla item, which is placed by its ID.
        private static long PieceIndex(DungeonTable table, int family, int entry, string variant, long combinations)
        {
            bool boss = table.Families[family].Boss;
            int rank = 0;
            for (int i = 0; i < family; i++) if (table.Families[i].Boss == boss) rank++;
            if (boss) return rank * 512 + entry;
            int designs = table.Families.Count(source => !source.Boss) * TrashEntries;
            if (variant.StartsWith("n", StringComparison.Ordinal))
            {
                uint hash = 2166136261;
                foreach (char character in variant) hash = unchecked((hash ^ character) * 16777619);
                return designs + hash % (combinations - designs);
            }
            return rank * TrashEntries + entry % TrashEntries + (variant == "p" ? designs : 0);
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
        private static int[] AffixIndices(DungeonTable table, int tier, int family, int entry, string variant)
        {
            int n = AffixPool.Length, k = AffixCount(tier, table.Families[family].Boss);
            long combinations = Choose(n, k);
            long step = new long[] { 7919, 7927, 7933, 7937, 104729 }.First(prime => Gcd(prime, combinations) == 1);
            long offset = (Array.IndexOf(Tables, table) * 7919L + tier * 104729L) % combinations;
            return Unrank((PieceIndex(table, family, entry, variant, combinations) * step + offset) % combinations, n, k);
        }

        // The affixes of a dungeon item, from its original (not enchanted) ID.
        private static (Affix Affix, float Amount)[] AffixesOf(string id)
        {
            if (AffixCache.TryGetValue(id, out var cached)) return cached;
            SplitMark(id, out _, out int mark);
            if (IsLevelId(id)) return AffixCache[id] = LevelAffixes(id);
            if (IsSecretId(id)) return AffixCache[id] = SecretAffixes(id);
            if (IsAreaId(id)) return AffixCache[id] = AreaAffixes(id);
            if (IsTrophyId(id)) return AffixCache[id] = TrophyAffixes(id);
            if (IsRaidRelicId(id)) return AffixCache[id] = RelicAffixes(id);
            if (!Decode(id, out var table, out int family, out int tier, out int entry, out _))
                return AffixCache[id] = Array.Empty<(Affix, float)>();
            var parts = id.Substring(table.Prefix.Length).Split('_');
            bool boss = table.Families[family].Boss;
            // The slot is read off the vanilla item it is made from.
            if (table.Raid && !LoadTemplates(GameData.ItemDB)) return Array.Empty<(Affix, float)>();
            bool focused = table.Raid && boss && Decode(id, out _, out _, out _, out _, out int gear) && TemplateFor(gear) is Item basis && Array.IndexOf(SetSlots, basis.RequiredSlot) >= 0;
            return AffixCache[id] = (focused ? FocusAffixes(table, tier, family, entry, mark) : AffixIndices(table, tier, family, entry, mark < 0 && parts.Length == 5 ? parts[4] : ""))
                .Select(index => (AffixPool[index], RaidStrength(table, AffixAmount(AffixPool[index], tier, boss)))).ToArray();
        }

        internal static IReadOnlyList<(Affix Affix, float Amount)> ItemAffixes(Item item) =>
            item?.Id == null ? Array.Empty<(Affix, float)>() : AffixesOf(EquipmentEnchantments.OriginalId(item));

        private static void ApplyAffixes(Item item)
        {
            var lines = new List<string>();
            foreach (var (affix, amount) in AffixesOf(item.Id))
            {
                int whole = Mathf.RoundToInt(amount);
                if (affix.Hook == AffixHook.Native)
                    switch (affix.Enchant)
                    {
                        case EquipmentEnchantments.Kind.Resonant: item.Res += whole; break;
                        case EquipmentEnchantments.Kind.Spellward: item.MR += whole; break;
                        case EquipmentEnchantments.Kind.Elementward: item.ER += whole; break;
                        case EquipmentEnchantments.Kind.Antivenom: item.PR += whole; break;
                        case EquipmentEnchantments.Kind.Voidward: item.VR += whole; break;
                        case EquipmentEnchantments.Kind.Vitality: item.HP += whole; break;
                        case EquipmentEnchantments.Kind.Reservoir: item.Mana += whole; break;
                        case EquipmentEnchantments.Kind.Plated: item.AC += whole; break;
                    }
                lines.Add(AffixText(affix, amount));
            }
            item.Lore += "\nAffixes · " + string.Join(" · ", lines);
        }
        // Always with a point: fused tooltips read these numbers back.
        private static string Shown(float amount) => amount.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        internal static string AffixText(Affix affix, float amount) => affix.Hook switch
        {
            AffixHook.Atlas => $"+{Shown(amount)}% {StatName(affix.Atlas)}",
            AffixHook.Pet => PetStatText(affix.Pet, Mathf.RoundToInt(amount)),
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

        private static readonly System.Text.RegularExpressions.Regex LoreAmount =
            new System.Text.RegularExpressions.Regex(@"(\+|heal for |· )(\d+(?:\.\d+)?)(?=%| )", System.Text.RegularExpressions.RegexOptions.Compiled);

        // An item's affixes, attunement, signature and pet bonuses as they are at its fusion rank.
        internal static string RankedLore(string lore, int rank)
        {
            if (rank <= 0 || string.IsNullOrEmpty(lore)) return lore;
            string Grown(string text, float power) => LoreAmount.Replace(text, match => match.Groups[1].Value
                + (float.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * power)
                    .ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            float basic = EquipmentFusion.Power(rank), affixes = AffixPower(rank);
            var lines = lore.Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].StartsWith("Affixes · ", StringComparison.Ordinal))
                    lines[i] = string.Join(" · ", lines[i].Split(new[] { " · " }, StringSplitOptions.None)
                        .Select(part => Grown(part, NativeAffixText.IsMatch(part) ? basic : affixes)));
                else if (lines[i].StartsWith("Attuned · ", StringComparison.Ordinal)
                    || lines[i].StartsWith("Packmaster · ", StringComparison.Ordinal) || lines[i].Contains(" signature · ") || lines[i].Contains("% chance when your pet "))
                    lines[i] = Grown(lines[i], basic);
            return string.Join("\n", lines);
        }

        private static readonly System.Text.RegularExpressions.Regex NativeAffixText = new System.Text.RegularExpressions.Regex(
            @"^\+\d+ (Resonance|(magic|elemental|poison|void) resist|HP|mana|AC)$", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static float SlotPower(ItemIcon slot) => EquipmentFusion.Power(Math.Max(0, EquipmentFusion.RankOf(slot.Quantity)));

        // What the player's equipped tiered gear adds: constellation stats, enchantment stats and block chance.
        private static int affixFrame = -1;
        private static readonly float[] AffixAtlasTotals = new float[AtlasPassives.Count];
        private static readonly float[] AffixEnchantTotals = new float[Enum.GetValues(typeof(EquipmentEnchantments.Kind)).Length];
        private static float affixBlock;

        private static void RefreshAffixes()
        {
            if (affixFrame == Time.frameCount) return;
            affixFrame = Time.frameCount;
            Array.Clear(AffixAtlasTotals, 0, AffixAtlasTotals.Length);
            Array.Clear(AffixEnchantTotals, 0, AffixEnchantTotals.Length);
            affixBlock = 0f;
            ClearPetTotals();
            RefreshSignatures();
            var slots = GameData.PlayerStats?.MyInv?.EquipmentSlots;
            if (slots == null) return;
            foreach (var slot in slots)
                foreach (var (affix, basic) in ItemAffixes(slot?.MyItem))
                {
                    float amount = basic * AffixPower(Math.Max(0, EquipmentFusion.RankOf(slot.Quantity)));
                    switch (affix.Hook)
                    {
                        case AffixHook.Atlas: AffixAtlasTotals[(int)affix.Atlas] += amount; break;
                        case AffixHook.Enchant: AffixEnchantTotals[(int)affix.Enchant] += amount; break;
                        case AffixHook.Block: affixBlock += amount; break;
                        case AffixHook.Pet: PetStatTotals[(int)affix.Pet] += amount; break;
                    }
                }
            foreach (var (kind, start, headroom) in AffixLimits)
                AffixEnchantTotals[(int)kind] = AtlasPassives.Taper(AffixEnchantTotals[(int)kind], start, headroom);
            AddPetSetBonus();
            RaidSets.AddTotals(AffixAtlasTotals, AffixEnchantTotals);
        }

        internal static float AffixAtlasBonus(AtlasStat stat)
        {
            RefreshAffixes();
            return AffixAtlasTotals[(int)stat] + SignatureAtlasBonus(stat) + EquipmentEnchantments.AtlasBonus(stat);
        }

        internal static void AddAffixEnchantTotals(float[] totals)
        {
            RefreshAffixes();
            for (int i = 0; i < totals.Length && i < AffixEnchantTotals.Length; i++) totals[i] += AffixEnchantTotals[i];
        }

        internal static float BlockChance()
        {
            RefreshAffixes();
            return AtlasPassives.Taper(affixBlock + EquipmentEnchantments.RawBonus(GameData.PlayerStats, EquipmentEnchantments.Kind.Bulwark), 15f, BlockCap - 15f);
        }

        internal static void InstallAffixes(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: new HarmonyMethod(typeof(DungeonLoot), nameof(BlockHit)) { priority = Priority.HigherThanNormal });
            FusionGameplay.InstallPetGear(harmony);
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
