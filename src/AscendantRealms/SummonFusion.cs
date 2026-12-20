using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class SummonRank
        {
            internal readonly int Rank;
            internal readonly Character Owner;
            internal readonly Spell Spell;
            internal (int Health, int Armor, int Mana, int Magic, int Elemental, int Poison, int Void) UnfusedStats;

            internal SummonRank(int rank, Character owner, Spell spell)
            {
                Rank = rank;
                Owner = owner;
                Spell = spell;
            }
        }

        private readonly ConditionalWeakTable<Stats, SummonRank> nativeSummonRanks = new ConditionalWeakTable<Stats, SummonRank>();
        private readonly Dictionary<Stats, (float Current, float Permanent)> appliedSummonMastery =
            new Dictionary<Stats, (float, float)>();

        internal static bool IsNativeSummon(Spell spell) =>
            spell != null && !spell.WornEffect && !spell.CharmTarget && spell.PetToSummon != null;

        internal static (int Rank, bool NodeOwned)? SummonRebirthBaseline(string key)
        {
            if (TryKeystoneMasteryKey(key, out int branch, out int node))
                return EndStars[branch, node - 18] == Ability.Summon ? (active?.Rank(key) ?? 0, true) : ((int, bool)?)null;
            if (key?.StartsWith("spell_", System.StringComparison.Ordinal) != true) return null;
            var spell = GameData.SpellDatabase?.GetSpellByID(key.Substring(6));
            return IsNativeSummon(spell) ? (active?.Rank(key) ?? 0, HasSpellTierNode(spell)) : ((int, bool)?)null;
        }

        private void RegisterNativeSummon(ResolveFrame frame)
        {
            if (!IsNativeSummon(frame.Spell)) return;
            var pet = frame.NewCompanion();
            if (!CurrentCompanion(pet, frame.Caster) || !frame.Caster.MyCharmedNPC.SummonedByPlayer) return;
            int rank = ledger.Rank(SpellKey(frame.Spell));
            if (nativeSummonRanks.TryGetValue(pet.MyStats, out _)) return;
            var tag = new SummonRank(rank, frame.Caster, frame.Spell);
            nativeSummonRanks.Add(pet.MyStats, tag);
            Schedule(frame.Caster.MyStats, .15f, () =>
            {
                if (!CurrentCompanion(pet, tag.Owner)) return;
                int previousHealth = pet.MyStats.CurrentMaxHP;
                pet.MyStats.CalcStats();
                pet.MyStats.CurrentHP = Mathf.Min(pet.MyStats.CurrentMaxHP,
                    pet.MyStats.CurrentHP + Mathf.Max(0, pet.MyStats.CurrentMaxHP - previousHealth));
            });
        }

        private SummonRank CompanionFusion(Stats stats) => stats != null
            && nativeSummonRanks.TryGetValue(stats, out var tag)
            && CurrentCompanion(stats.Myself, tag.Owner) ? tag : null;

        private int NativeSummonAttack(Stats pet)
        {
            var tag = CompanionFusion(pet);
            return tag == null ? 0 : FusionLedger.NativeSummonGrowth(tag.Rank, HasSpellTierNode(tag.Spell)).Attack;
        }

        internal static void ApplySummonRankStats(Stats stats, ref int armor, int mana, ref int magicResist, ref int elementalResist,
            int poisonResist, int voidResist)
        {
            var tag = active?.CompanionFusion(stats);
            if (tag == null) return;
            tag.UnfusedStats = (stats.CurrentMaxHP, armor, mana, magicResist, elementalResist, poisonResist, voidResist);
            bool nodeOwned = HasSpellTierNode(tag.Spell);
            var growth = FusionLedger.NativeSummonGrowth(tag.Rank, nodeOwned);
            stats.CurrentMaxHP = Scale(stats.CurrentMaxHP, growth.Health);
            armor = NativeRankArmor(armor, growth.Armor, tag.Rank, nodeOwned);
            magicResist += growth.Resistance;
            elementalResist += growth.Resistance;
        }

        private static int NativeRankArmor(int armor, int bonus, int rank, bool nodeOwned) =>
            nodeOwned ? Scale(armor + bonus, FusionLedger.SummonMilestoneArmor(rank)) : armor + bonus;

        private static bool UsesSummonMana(NPC pet) => pet?.MyAttackSpells?.Any(spell => spell != null && spell.ManaCost > 0) == true;

        [HarmonyPriority(Priority.Last)]
        [HarmonyAfter("com.sedating.erenshordifficulty", "com.abewlb44.ascendantrealms.worldroot")]
        private static void ApplySummonMasteryStats(Stats __instance, ref int ___CurrentAC, ref int ___CurrentMaxMana,
            ref int ___CurrentMR, ref int ___CurrentER, ref int ___CurrentPR, ref int ___CurrentVR)
        {
            var game = active;
            if (game == null) return;
            var summon = game.GroveState(__instance.Myself);
            if (summon != null)
            {
                int level = GroveSummonLevel(summon.Rank);
                __instance.Level = level;
                __instance.CurrentMaxHP = GroveSummonHealth(summon.Guardian, summon.Rank);
                ___CurrentAC = GroveSummonArmor(summon.Guardian, summon.Rank);
                ___CurrentMR = SummonBaseline(summon.Guardian ? 32 : 21, level);
                ___CurrentER = SummonBaseline(summon.Guardian ? 35 : 24, level);
                ___CurrentPR = SummonBaseline(summon.Guardian ? 25 : 17, level);
                ___CurrentVR = ___CurrentPR;
                ApplyRankResists(__instance, ref ___CurrentMR, ref ___CurrentER, ref ___CurrentPR);
            }
            ApplyPetLevelGrowth(__instance, ref ___CurrentAC);
            string key = game.CompanionMasteryKey(__instance.Myself);
            if (key == null || game.currentMastery == null) return;
            var (current, permanent) = game.currentMastery.SummonStatBonuses(key);
            if (current <= 0f && permanent <= 0f) return;
            int hp = __instance.CurrentMaxHP, armor = ___CurrentAC, mana = ___CurrentMaxMana;
            int magic = ___CurrentMR, elemental = ___CurrentER, poison = ___CurrentPR, voidResist = ___CurrentVR;
            if (game.currentMastery.OriginalSummonRank(key) is { } original)
            {
                if (summon != null)
                {
                    int level = GroveSummonLevel(original.Rank);
                    hp = GroveSummonHealth(summon.Guardian, original.Rank);
                    armor = GroveSummonArmor(summon.Guardian, original.Rank);
                    magic = SummonBaseline(summon.Guardian ? 32 : 21, level);
                    elemental = SummonBaseline(summon.Guardian ? 35 : 24, level);
                    voidResist = poison = SummonBaseline(summon.Guardian ? 25 : 17, level);
                }
                else if (game.CompanionFusion(__instance) is { } native && native.UnfusedStats.Health > 0)
                {
                    var growth = FusionLedger.NativeSummonGrowth(original.Rank, original.NodeOwned);
                    hp = Scale(native.UnfusedStats.Health, growth.Health);
                    armor = NativeRankArmor(native.UnfusedStats.Armor, growth.Armor, original.Rank, original.NodeOwned);
                    mana = native.UnfusedStats.Mana;
                    magic = native.UnfusedStats.Magic + growth.Resistance;
                    elemental = native.UnfusedStats.Elemental + growth.Resistance;
                    poison = native.UnfusedStats.Poison;
                    voidResist = native.UnfusedStats.Void;
                }
            }
            __instance.CurrentMaxHP = SummonMasteryStat(__instance.CurrentMaxHP, hp, current, permanent);
            ___CurrentAC = SummonMasteryStat(___CurrentAC, armor, current, permanent);
            if (UsesSummonMana(__instance.Myself.MyNPC))
                ___CurrentMaxMana = SummonMasteryStat(___CurrentMaxMana, mana, current, permanent);
            ___CurrentMR = SummonMasteryStat(___CurrentMR, magic, current, permanent);
            ___CurrentER = SummonMasteryStat(___CurrentER, elemental, current, permanent);
            ___CurrentPR = SummonMasteryStat(___CurrentPR, poison, current, permanent);
            ___CurrentVR = SummonMasteryStat(___CurrentVR, voidResist, current, permanent);
        }

        private static int SummonMasteryStat(int value, int original, float current, float permanent) =>
            value + Mathf.RoundToInt(Mathf.Max(0, value) * current / 100f)
                + Mathf.RoundToInt(Mathf.Max(0, original) * permanent / 100f);

        private void RefreshSummonMastery(Stats owner)
        {
            var primary = ActiveCompanion(owner.Myself);
            var bonus = ActiveBonusSummon(owner.Myself);
            if (appliedSummonMastery.Count > (primary != null ? 1 : 0) + (bonus != null ? 1 : 0)
                || appliedSummonMastery.Count > 0 && !appliedSummonMastery.ContainsKey(primary != null ? primary.MyStats : owner))
            {
                foreach (var old in appliedSummonMastery.Keys.Where(stats => stats == null
                    || stats != primary?.MyStats && stats != bonus?.MyStats).ToArray())
                    appliedSummonMastery.Remove(old);
            }
            RefreshCompanionMastery(primary);
            RefreshCompanionMastery(bonus);
        }

        private void RefreshCompanionMastery(Character pet)
        {
            string key = CompanionMasteryKey(pet);
            if (key == null || GroveState(pet)?.NeedsStats == true) return;
            var stats = pet.MyStats;
            var bonuses = currentMastery?.SummonStatBonuses(key) ?? (0f, 0f);
            if (appliedSummonMastery.TryGetValue(stats, out var applied) && applied == bonuses) return;
            appliedSummonMastery[stats] = bonuses;
            float hpFraction = (float)stats.CurrentHP / Mathf.Max(1, stats.CurrentMaxHP);
            float manaFraction = (float)stats.CurrentMana / Mathf.Max(1, stats.GetCurrentMaxMana());
            stats.CalcStats();
            stats.CurrentHP = Mathf.Clamp(Mathf.RoundToInt(stats.CurrentMaxHP * hpFraction), 1, stats.CurrentMaxHP);
            stats.CurrentMana = Mathf.Clamp(Mathf.RoundToInt(stats.GetCurrentMaxMana() * manaFraction), 0, stats.GetCurrentMaxMana());
        }
    }
}
