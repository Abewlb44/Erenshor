using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Reflection;
using HarmonyLib;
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

        internal static int ScaleStatusStat(int value, int rank, float mastery)
        {
            if (value == 0) return 0;
            int magnitude = Math.Abs(value);
            int scaled = Scale(magnitude, ProgressMultiplier(rank, mastery));
            int minimumGain = mastery >= 1f ? Mathf.CeilToInt(mastery / 10f) : 0;
            return Math.Sign(value) * Math.Max(scaled, magnitude + minimumGain);
        }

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
        private readonly struct EquipmentStatusSource
        {
            internal readonly Spell Spell;
            internal readonly int Rank;
            internal EquipmentStatusSource(Spell spell, int rank) { Spell = spell; Rank = rank; }
        }

        private sealed class EquipmentStatus
        {
            internal readonly EquipmentStatusSource Source;
            internal EquipmentStatus(EquipmentStatusSource source) { Source = source; }
        }

        private static readonly FieldInfo CurrentItemVessel = AccessTools.Field(typeof(CastSpell), "CurrentVessel");
        private readonly ConditionalWeakTable<SpellVessel, EquipmentStatus> itemClickVessels = new();
        private readonly ConditionalWeakTable<StatusEffect, EquipmentStatus> itemStatuses = new();
        private Stats passiveItemOwner;
        private float nextPassiveItemCredit;
        private const float PassiveItemInterval = 6f;

        private void InstallNativeEquipmentMastery()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), "UseConsumable"),
                prefix: PatchMethod(nameof(BeforeNativeItemClick)), postfix: PatchMethod(nameof(AfterNativeItemClick)));
        }

        private static void BeforeNativeItemClick(ItemIcon __instance,
            out (EquipmentStatusSource Source, SpellVessel Before) __state)
        {
            __state = default;
            var spell = __instance.MyItem?.ItemEffectOnClick;
            var casting = GameData.PlayerControl?.GetComponent<CastSpell>();
            if (!spell || casting == null || casting.isCasting()) return;
            int rank = __instance.MyItem.Stackable ? 0 : Math.Max(0, EquipmentFusion.RankOf(__instance.Quantity));
            __state = (new EquipmentStatusSource(spell, rank),
                CurrentItemVessel?.GetValue(casting) as SpellVessel);
        }

        private static void AfterNativeItemClick((EquipmentStatusSource Source, SpellVessel Before) __state)
        {
            var game = active;
            var casting = GameData.PlayerControl?.GetComponent<CastSpell>();
            if (game == null || !__state.Source.Spell || casting == null
                || !ReferenceEquals(CastingSpellField?.GetValue(casting), __state.Source.Spell)
                || CurrentItemVessel?.GetValue(casting) is not SpellVessel vessel || vessel == __state.Before) return;
            game.itemClickVessels.Remove(vessel);
            game.itemClickVessels.Add(vessel, new EquipmentStatus(__state.Source));
        }

        private static bool IsPassiveItemStatus(Spell spell) =>
            spell != null && !spell.WornEffect
            && (string.Equals(spell.SpellName, "Hydrated", StringComparison.OrdinalIgnoreCase)
                || string.Equals(spell.SpellName, "Nourished", StringComparison.OrdinalIgnoreCase));

        private static EquipmentStatusSource? EquipmentStatusFor(StatusEffect status, Stats owner)
        {
            if (active == null || owner == null || owner != GameData.PlayerStats || status?.Effect == null || status.Duration <= 0f) return null;
            if (status.Owner == owner.Myself && active.itemStatuses.TryGetValue(status, out var item)) return item.Source;
            // These native self-buffs can be restored by the game from just a spell ID.
            if (IsPassiveItemStatus(status.Effect) && (status.Owner == owner.Myself || status.Owner == null))
                return new EquipmentStatusSource(status.Effect, 0);
            return null;
        }

        internal static int ScaleEquipmentStatusStat(int amount, StatusEffect status)
        {
            if (amount == 0 || EquipmentStatusFor(status, GameData.PlayerStats) is not { } item) return amount;
            return EquipmentStatusStat(item.Spell, GameData.PlayerStats, item.Rank, amount);
        }

        internal static bool HasEquipmentStatusMastery(StatusEffect status) =>
            EquipmentStatusFor(status, GameData.PlayerStats).HasValue;

        private static int EquipmentStatusStat(Spell spell, Stats owner, int rank, int amount) =>
            EquipmentEffectScaling.ScaleStatusStat(amount, rank, ItemEffectMasteryPower(MasteryKey(spell), owner));

        private void TrainPassiveItemStatuses(Stats player)
        {
            float now = Time.time;
            if (passiveItemOwner != player)
            {
                passiveItemOwner = player;
                nextPassiveItemCredit = now + PassiveItemInterval;
            }
            if (now < nextPassiveItemCredit || GameData.Zoning) return;
            nextPassiveItemCredit = now + PassiveItemInterval;
            if (player.StatusEffects == null) return;
            var keys = player.StatusEffects.Select(status => EquipmentStatusFor(status, player))
                .Where(source => source.HasValue && IsPassiveItemStatus(source.Value.Spell))
                .Select(source => MasteryKey(source.Value.Spell)).Distinct();
            bool levelChanged = false;
            foreach (string key in keys)
            {
                int before = MasteryLevel(key);
                AddMasteryExperience(player.Myself, key);
                levelChanged |= MasteryLevel(key) != before;
            }
            if (levelChanged) recalculateStatusEffects(player);
        }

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
            ItemSpellProgress(spell, owner, rank) is float progress ? EquipmentEffectScaling.Scale(amount, progress) : amount;

        private static float? ItemSpellProgress(Spell spell, Stats owner, int rank = -1)
        {
            var frame = active?.resolver;
            if (frame?.Spell == spell && frame?.Caster.MyStats == owner && frame.EquipmentSource is { } source)
                return ItemEffectProgress(spell, owner, rank < 0 ? source.Rank : rank);
            return DungeonLoot.IsProc(spell) || DungeonItemSpells.TryGet(spell, out _) || rank >= 0
                ? ItemEffectProgress(spell, owner, rank) : null;
        }

        // Equipped auras level through spell mastery like other item effects. Their stats grow 5% per point of
        // mastery power (current level plus the permanent bank from rebirths) and their proc chance 0.5% per point.
        private const float AuraStatPercentPerPoint = 5f;
        internal static int AuraMasteryStat(Spell aura, int amount, Stats owner) => aura == null ? amount
            : EquipmentEffectScaling.ScaleStatusStat(amount, 0, ItemEffectMasteryPower(MasteryKey(aura), owner) * AuraStatPercentPerPoint);

        // Haste and lifesteal on an aura grow more slowly than its flat stats: +2% of the base value per mastery point.
        private const float AuraRatePercentPerPoint = 2f;

        internal static float AuraMasteryRate(Spell aura, float amount, Stats owner) => aura == null || amount <= 0f ? amount
            : amount * (1f + ItemEffectMasteryPower(MasteryKey(aura), owner) * AuraRatePercentPerPoint / 100f);

        internal static int AuraMasteryProcPotency(Spell aura, Stats owner) => aura == null ? 0
            : Mathf.RoundToInt(ItemEffectMasteryPower(MasteryKey(aura), owner) * .5f);

        private float nextAuraTraining;
        private const float AuraTrainingInterval = 6f;

        private void TrainEquippedAura(Stats player)
        {
            var aura = WorldrootGameplay.EquippedAura(player);
            if (aura == null || Time.time < nextAuraTraining || GameData.Zoning) return;
            nextAuraTraining = Time.time + AuraTrainingInterval;
            string key = MasteryKey(aura);
            int before = MasteryLevel(key);
            AddMasteryExperience(player.Myself, key);
            if (MasteryLevel(key) != before) recalculateStatusEffects(player);
        }

        private static string AuraMasteryLine(Item item, Stats player)
        {
            if (item?.Aura == null) return null;
            float power = ItemEffectMasteryPower(MasteryKey(item.Aura), player);
            var book = active?.GetLedger(player) != null ? active.currentMastery : null;
            float current = book == null ? 0f : book.Progress(MasteryKey(item.Aura)).Level;
            float run = Mathf.Min(power, current);
            return $"Aura · {item.Aura.SpellName}\n+{power * AuraStatPercentPerPoint:0.#}% aura stats (current +{run * AuraStatPercentPerPoint:0.#}%, permanent +{(power - run) * AuraStatPercentPerPoint:0.#}%)"
                + $" · +{Mathf.RoundToInt(power * .5f)}% proc chance"
                + $"\nTrains while you fight with it equipped · {EquipmentMasteryProgress(item.Aura, player)}";
        }

        internal static void TrainItemEffect(Character owner, Spell spell) => AddMasteryExperience(owner, MasteryKey(spell));
        internal static void TrainItemEffect(Character owner, string key) => AddMasteryExperience(owner, key);

        internal static int EquipmentHealingTick(StatusEffect status, Stats owner, int amount)
        {
            var spell = active?.OriginOf(status, active.GetLedger(owner));
            float? snapshot = active?.PeriodicEquipmentProgress(status);
            if (snapshot == null && !DungeonItemSpells.TryGet(spell, out _)) return amount;
            float progress = snapshot ?? ItemEffectProgress(spell, owner);
            return EquipmentEffectScaling.Scale(amount, DungeonItemSpells.TryGet(spell, out var effect)
                ? EquipmentEffectScaling.TierMultiplier(effect.Tier) * progress : progress);
        }

        private float? PeriodicEquipmentProgress(StatusEffect status) =>
            periodicEquipmentPower.TryGetValue(status, out var snapshot) ? snapshot.Value : (float?)null;

        private void RememberPeriodicEquipmentPower(StatusEffect effect, Spell spell, Stats owner)
        {
            periodicEquipmentPower.Remove(effect);
            if (ItemSpellProgress(spell, owner) is float progress)
                periodicEquipmentPower.Add(effect, new EquipmentPowerSnapshot(progress));
        }
    }
}
