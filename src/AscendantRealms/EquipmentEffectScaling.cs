using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AscendantRealms
{
    internal static class EquipmentEffectScaling
    {
        internal static float TierMultiplier(int tier) => Mathf.Pow(1.2f, Mathf.Max(0, tier - 1));

        internal static float ProgressMultiplier(int rank, float mastery)
        {
            int advanced = Math.Max(0, rank - 5);
            return (1f + .05f * (rank + .05f * advanced * (advanced + 1))) * (1f + .01f * mastery);
        }

        internal static int Scale(int value, float multiplier) => value <= 0 ? value
            : (int)Math.Round(value * (double)multiplier, MidpointRounding.AwayFromZero);

        internal static Spell ScaleBuff(Spell spell, float factor)
        {
            spell.Str = Scale(spell.Str, factor);
            spell.End = Scale(spell.End, factor);
            spell.Dex = Scale(spell.Dex, factor);
            spell.Agi = Scale(spell.Agi, factor);
            spell.Int = Scale(spell.Int, factor);
            spell.Wis = Scale(spell.Wis, factor);
            spell.Cha = Scale(spell.Cha, factor);
            spell.AC = Scale(spell.AC, factor);
            spell.MR = Scale(spell.MR, factor);
            spell.ER = Scale(spell.ER, factor);
            spell.PR = Scale(spell.PR, factor);
            spell.VR = Scale(spell.VR, factor);
            spell.HP = Scale(spell.HP, factor);
            spell.Mana = Scale(spell.Mana, factor);
            spell.DamageShield = Scale(spell.DamageShield, factor);
            spell.AtkRollModifier = Scale(spell.AtkRollModifier, factor);
            spell.TargetHealing = Scale(spell.TargetHealing, factor);
            return spell;
        }
    }

    internal sealed partial class FusionGameplay
    {
        private sealed class EquipmentPowerSnapshot
        {
            internal readonly float Value;
            internal EquipmentPowerSnapshot(float value) { Value = value; }
        }

        private readonly ConditionalWeakTable<StatusEffect, EquipmentPowerSnapshot> periodicEquipmentPower =
            new ConditionalWeakTable<StatusEffect, EquipmentPowerSnapshot>();

        internal static int ItemEffectMasteryLevel(Spell spell, Stats owner) =>
            ItemEffectMasteryLevel(MasteryKey(spell), owner);

        internal static int ItemEffectMasteryLevel(string key, Stats owner) =>
            key != null && active?.GetLedger(owner) != null ? active.MasteryLevel(key) : 0;

        private static string EquipmentMasteryProgress(Spell spell, Stats owner)
        {
            string key = MasteryKey(spell);
            var book = active?.GetLedger(owner) != null ? active.currentMastery : null;
            var (level, experience, next) = book?.Progress(key) ?? SpellMasteryBook.ProgressAt(0);
            return next == 0 ? $"Mastery {level}/50 · Max level" : $"Mastery {level}/50 · {experience:N0}/{next:N0} XP";
        }

        internal static float ItemEffectMasteryPower(string key, Stats owner) =>
            key != null && active?.GetLedger(owner) != null ? active.currentMastery?.EquipmentEffectPower(key) ?? 0f : 0f;

        internal static int EquippedEffectRank(Spell spell, Stats owner)
        {
            if (owner?.MyInv?.EquipmentSlots == null || spell == null) return 0;
            return owner.MyInv.EquipmentSlots
                .Where(slot => slot?.MyItem != null && (ItemProcSpells(slot.MyItem).Contains(spell)
                    || slot.MyItem.ItemEffectOnClick == spell))
                .Select(slot => EquipmentFusion.RankOf(slot.Quantity)).DefaultIfEmpty(0).Max();
        }

        internal static float ItemEffectProgress(Spell spell, Stats owner, int rank = -1) =>
            EquipmentEffectScaling.ProgressMultiplier(rank < 0 ? EquippedEffectRank(spell, owner) : rank,
                ItemEffectMasteryPower(MasteryKey(spell), owner));

        internal static int ScaleItemSpellAmount(Spell spell, Stats owner, int amount, int rank = -1) =>
            DungeonLoot.IsProc(spell) || DungeonItemSpells.TryGet(spell, out _)
                ? EquipmentEffectScaling.Scale(amount, ItemEffectProgress(spell, owner, rank)) : amount;

        internal static void TrainItemEffect(Character owner, Spell spell) => AddMasteryExperience(owner, MasteryKey(spell));
        internal static void TrainItemEffect(Character owner, string key) => AddMasteryExperience(owner, key);

        internal static int EquipmentHealingTick(StatusEffect status, Stats owner, int amount)
        {
            var spell = active?.OriginOf(status, active.GetLedger(owner));
            return DungeonItemSpells.TryGet(spell, out var effect)
                ? EquipmentEffectScaling.Scale(amount, EquipmentEffectScaling.TierMultiplier(effect.Tier)
                    * (active.PeriodicEquipmentProgress(status) ?? ItemEffectProgress(spell, owner))) : amount;
        }

        private float? PeriodicEquipmentProgress(StatusEffect status) =>
            periodicEquipmentPower.TryGetValue(status, out var snapshot) ? snapshot.Value : (float?)null;

        private void RememberPeriodicEquipmentPower(StatusEffect effect, Spell spell, Stats owner)
        {
            periodicEquipmentPower.Remove(effect);
            if (DungeonLoot.IsProc(spell) || DungeonItemSpells.TryGet(spell, out _))
                periodicEquipmentPower.Add(effect, new EquipmentPowerSnapshot(ItemEffectProgress(spell, owner)));
        }
    }
}
