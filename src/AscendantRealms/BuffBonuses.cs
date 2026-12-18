using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class WorldrootGameplay
    {
        private static readonly string[] BuffOnlyAttributes =
        {
            nameof(Spell.MR), nameof(Spell.ER), nameof(Spell.PR), nameof(Spell.VR),
            nameof(Spell.AtkRollModifier), nameof(Spell.DamageShield)
        };

        internal static float BuffPotency(Stats caster) =>
            CombinedBonus(caster, AtlasStat.BuffPotency, EquipmentEnchantments.Kind.Spellwoven);

        internal static float BuffDuration(Stats caster) =>
            CombinedBonus(caster, AtlasStat.BuffDuration, EquipmentEnchantments.Kind.Lingering);

        internal static int StrengthenBuff(int amount, Stats caster) => amount <= 0 ? amount
            : amount + Mathf.RoundToInt(amount * BuffPotency(caster) / 100f);

        private static int StrengthenRankedBuff(Spell spell, int amount, Stats caster, int? rank = null)
        {
            if (amount <= 0) return amount;
            int fusionRank = rank ?? FusionGameplay.CastingRank(spell, caster);
            return amount + Mathf.RoundToInt(amount * (BuffPotency(caster) + FusionGameplay.BuffStatMasteryPercent(spell)
                + 2 * fusionRank + SpellLineProgression.BuffPotency(spell, fusionRank)) / 100f);
        }

        internal static float ExtendBuff(float seconds, Stats caster) => seconds * (1f + BuffDuration(caster) / 100f);

        internal static bool IsTimedStatBuff(Spell spell) => spell != null && !spell.WornEffect
            && spell.SpellDurationInTicks > 0 && spell.TargetDamage <= 0
            && !spell.RootTarget && !spell.StunTarget && !spell.FearTarget && !spell.CharmTarget
            && !spell.CrowdControlSpell && !spell.BreakOnDamage && !spell.GrantInvisibility && spell.PetToSummon == null
            && (spell.Type == Spell.SpellType.Beneficial || spell.HP > 0 || spell.Mana > 0 || spell.AC > 0
                || spell.Str > 0 || spell.End > 0 || spell.Dex > 0 || spell.Agi > 0
                || spell.Int > 0 || spell.Wis > 0 || spell.Cha > 0
                || spell.MR > 0 || spell.ER > 0 || spell.PR > 0 || spell.VR > 0
                || spell.AtkRollModifier > 0 || spell.DamageShield > 0 || spell.TargetHealing > 0);

        internal static bool HasRankedStatBuff(Spell spell) => IsTimedStatBuff(spell)
            && (spell.Type != Spell.SpellType.Heal && (spell.HP > 0 || spell.Mana > 0)
                || spell.AC > 0 || spell.Str > 0 || spell.End > 0 || spell.Dex > 0 || spell.Agi > 0
                || spell.Wis > 0 || spell.Int > 0 || spell.Cha > 0 || spell.MR > 0 || spell.ER > 0
                || spell.PR > 0 || spell.VR > 0 || spell.AtkRollModifier > 0 || spell.DamageShield > 0);

        private static IEnumerable<CodeInstruction> PatchAuraStats(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var effect = AccessTools.Field(typeof(StatusEffect), nameof(StatusEffect.Effect));
            foreach (string name in AuraAttributes.Concat(BuffOnlyAttributes))
            {
                var field = AccessTools.Field(typeof(Spell), name);
                if (field?.FieldType != typeof(int))
                    throw new InvalidOperationException("Unexpected spell stat field " + name + ".");
                var reads = Enumerable.Range(2, code.Count - 2)
                    .Where(i => code[i].LoadsField(field) && code[i - 1].LoadsField(effect)
                        && code[i - 2].opcode == OpCodes.Ldloc_0).Reverse().ToArray();
                if (reads.Length == 0) throw new InvalidOperationException("Could not locate spell stat " + name + ".");
                var helper = OwnMethod(name == nameof(Spell.AC) ? nameof(ApplySpellArmor)
                    : nameof(ApplyAuraAndBuffStat));
                foreach (int read in reads)
                    code.InsertRange(read + 1, new[] { new CodeInstruction(OpCodes.Ldloc_0),
                        new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, helper) });
            }
            var rate = OwnMethod(nameof(ApplyAuraRate));
            foreach (string name in new[] { nameof(Spell.Haste), nameof(Spell.percentLifesteal) })
            {
                var field = AccessTools.Field(typeof(Spell), name);
                if (field?.FieldType != typeof(float)) throw new InvalidOperationException("Unexpected spell stat field " + name + ".");
                var reads = Enumerable.Range(2, code.Count - 2)
                    .Where(i => code[i].LoadsField(field) && code[i - 1].LoadsField(effect)
                        && code[i - 2].opcode == OpCodes.Ldloc_0).Reverse().ToArray();
                if (reads.Length == 0) throw new InvalidOperationException("Could not locate spell stat " + name + ".");
                foreach (int read in reads)
                    code.InsertRange(read + 1, new[] { new CodeInstruction(OpCodes.Ldloc_0),
                        new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, rate) });
            }
            return code;
        }

        private static int ApplySpellArmor(int amount, StatusEffect status, Stats recipient)
        {
            if (amount > 0 && !FusionGameplay.HasEquipmentStatusMastery(status) && !IsEquippedAura(status?.Effect, recipient))
                amount += FusionGameplay.NativeFlatArmorMastery(status, recipient, IsEquippedAura(status?.Effect, recipient));
            return ApplyAuraAndBuffStat(amount, status, recipient);
        }

        private static int ApplyAuraAndBuffStat(int amount, StatusEffect status, Stats recipient) =>
            FusionGameplay.LinkedBuff(status, out _, out _, out _) ? ApplyLinkedStat(amount, status)
            : status != null && IsEquippedAura(status.Effect, recipient)
                ? ApplyAuraStat(status.Effect, amount, recipient)
                : ApplyBuffStat(FusionGameplay.ScaleEquipmentStatusStat(amount, status), status, recipient);

        private static int ApplyBuffStat(int amount, StatusEffect status, Stats recipient)
        {
            var player = GameData.PlayerStats;
            if (amount <= 0 || player == null || status == null || status.Duration <= 0 || status.Owner != player.Myself
                || !IsTimedStatBuff(status.Effect) || IsEquippedAura(status.Effect, recipient)
                || !FusionGameplay.Friendly(recipient.Myself, player.Myself)) return amount;
            return StrengthenRankedBuff(FusionGameplay.NativeBuffOrigin(status, player), amount, player);
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static Spell NativeBuffOrigin(StatusEffect status, Stats caster)
        {
            var game = active;
            if (game?.GetLedger(caster) is not { } save) return status.Effect;
            var source = game.resolver?.Caster == caster.Myself ? game.resolver.Spell : null;
            return source != null && (status.Effect == source || status.Effect == source.StatusEffectToApply)
                ? source : game.OriginOf(status, save);
        }

        private static int DefensiveRankArmor(int early, int endgame)
        {
            float progress = Mathf.Clamp01(((GameData.PlayerStats?.Level ?? 1) - 1) / 34f);
            return Mathf.RoundToInt(Mathf.Lerp(early, endgame, progress));
        }

        private static int StrengthenBuff(int amount) => WorldrootGameplay.StrengthenBuff(amount, GameData.PlayerStats);
        private static float ExtendBuff(float seconds) => WorldrootGameplay.ExtendBuff(seconds, GameData.PlayerStats);

        private static bool CanExtendNativeBuff(Stats recipient, Spell effect, Character caster) =>
            caster != null && caster == GameData.PlayerStats?.Myself && Friendly(recipient.Myself, caster)
                && WorldrootGameplay.IsTimedStatBuff(effect);

        private static void ExtendNativeBuff(Stats target, StatusEffect effect,
            (StatusEffect Effect, float Remaining) before, Character caster)
        {
            if (!CanExtendNativeBuff(target, effect.Effect, caster) || effect.Owner != caster || effect.Duration <= 0f
                || float.IsNaN(effect.Duration) || float.IsInfinity(effect.Duration)
                || ReferenceEquals(effect, before.Effect) && effect.Duration <= before.Remaining) return;
            float extended = WorldrootGameplay.ExtendBuff(effect.Duration, caster.MyStats);
            if (extended > effect.Duration)
                effect.Duration = Mathf.Max(effect.Duration, Mathf.Round(extended));
        }

        private static AtlasTextSection BuffModifierSection()
        {
            var player = GameData.PlayerStats;
            float potency = WorldrootGameplay.BuffPotency(player);
            float duration = WorldrootGameplay.BuffDuration(player);
            return potency > 0 || duration > 0 ? new AtlasTextSection("Buff modifiers",
                $"Eligible buffs you cast gain +{potency:0.#}% potency and +{duration:0.#}% duration.") : null;
        }
    }
}
