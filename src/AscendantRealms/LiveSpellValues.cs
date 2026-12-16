using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static int SpellHealingValue(int amount, float mastery, int rank, Stats caster, bool periodic, Spell spell = null) =>
            WorldrootGameplay.ScaleSpellHealing(amount, MasteryBonus(mastery, healing: true, periodic: periodic),
                caster, SpellLineProgression.HealingPercent(spell, rank));

        private static (int Amount, float Seconds) WardValues(int amount, float seconds) =>
            (StrengthenBuff(amount), ExtendBuff(seconds));

        private static Stats PreviewRecipient(Stats caster, float range)
        {
            var target = GameData.PlayerControl?.CurrentTarget;
            return caster?.Myself != null && Friendly(target, caster.Myself) && Near(target, caster.Myself, range)
                ? target.MyStats : caster;
        }

        private static IEnumerable<string> NativeSpellValues(Spell spell, int rank, Stats caster, bool compact = false)
        {
            if (DungeonLoot.IsProc(spell))
            {
                foreach (string value in ItemProcValues(spell, caster)) yield return value;
                yield break;
            }
            if (IsDamageSpell(spell))
            {
                string damage = DescribeDamage(spell, rank, caster, compact);
                if (damage.Length > 0) yield return damage;
            }
            if (spell.Lifetap) yield return "Heals for damage dealt";

            float mastery = active?.MasteryPower(MasteryKey(spell)) ?? 0f;
            bool direct = NativeDirectHealing(spell) > 0;
            if (direct)
            {
                string directHeal = $"Healing {SpellHealingValue(NativeHealBeforeAtlas(spell, caster), mastery, rank, caster, false, spell)}";
                yield return directHeal;
            }
            var ticks = NativeHealingTicks(spell).Distinct().ToArray();
            foreach (int tick in ticks)
            {
                int bonus = NativeHealingTickWisdom(caster);
                yield return $"Healing {SpellHealingValue(tick + bonus + NativeRankHealingPerTick(spell, rank), mastery, rank, caster, true, spell)} per tick";
            }
            if (direct || ticks.Length > 0)
            {
                string critical = HealingCriticals.Describe(caster?.Myself, nativeHealingAscension: direct);
                if (critical.Length > 0) yield return critical;
            }
            if (spell.Type == Spell.SpellType.Heal && spell.MyDamageType == GameData.DamageType.Magic && caster != null)
            {
                int maxMana = PreviewRecipient(caster, EnchantRange(spell.SpellRange, caster)).GetCurrentMaxMana();
                int mana = spell.PercentManaRestoration > 0 ? (int)(spell.PercentManaRestoration / 100f * maxMana) : spell.Mana;
                if (mana > 0) yield return $"Restores {RankedNativeManaRestore(mana, rank)} mana";
            }

            var attached = AttachedEffect(spell);
            if (IsDefensiveSpell(spell) && active?.DefensiveMasteryShield(MasteryKey(spell)) is int shield && shield > 0)
                yield return $"Mastery overshield {shield} HP";
            foreach (var effect in new[] { spell, attached }.Where(effect => effect != null))
            {
                bool aura = WorldrootGameplay.IsEquippedAura(effect, caster);
                if (!aura && effect.WornEffect) continue;
                if (effect.ShieldingAmt > 0) yield return $"Ward {effect.ShieldingAmt} HP";
                if (!aura && !WorldrootGameplay.IsTimedStatBuff(effect)) continue;
                string[] buffs = NativeBuffValues(spell, effect, caster, rank).ToArray();
                if (buffs.Length > 0) yield return string.Join(" · ", compact ? buffs.Take(3) : buffs);
                if (effect.AddProc != null && effect.AddProcChance > 0)
                    yield return $"{WorldrootGameplay.PreviewStatusProc(effect, caster)}% proc chance";
                if (effect.ChannelingFocus > 0f) yield return $"+{effect.ChannelingFocus:P0} Spell Focus";
                if (effect.MovementSpeed > 0f) yield return $"+{effect.MovementSpeed:P0} movement";
                float bonus = WorldrootGameplay.BuffDuration(caster);
                if (!aura && bonus > 0f) yield return $"Buff duration +{bonus:0.#}%";
            }
        }

        private static int NativeHealingTickWisdom(Stats caster)
        {
            if (caster == null) return 0;
            int wisdom = caster.GetCurrentWis();
            return Mathf.RoundToInt((caster.WisScaleMod / 100f) * wisdom * 10f)
                + (WorldrootGameplay.IsDruid(caster) ? wisdom : 0);
        }

        private static int NativeHealBeforeAtlas(Spell spell, Stats caster)
        {
            if (caster == null) return spell.HP;
            float wisdom = Mathf.Max(1f, 1f + caster.WisScaleMod / 45f * caster.GetCurrentWis());
            float classMultiplier = WorldrootGameplay.IsDruid(caster) ? 1.1f : 1f;
            int heal = Mathf.Min(Mathf.RoundToInt((spell.HP + 4f * wisdom) * classMultiplier), spell.HP * 3);
            int ascension = caster.Myself?.MySkills?.GetAscensionRank("1625336") ?? 0;
            return heal + Mathf.RoundToInt(heal * ascension * .05f);
        }

        private static IEnumerable<string> NativeBuffValues(Spell spell, Spell effect, Stats caster, int rank)
        {
            foreach (var (amount, label) in new[]
            {
                (effect.Type == Spell.SpellType.Heal ? 0 : effect.HP, "max HP"),
                (effect.Type == Spell.SpellType.Heal ? 0 : effect.Mana, "mana regeneration"),
                (effect.AC > 0 ? active?.FlatArmorWithMastery(effect.AC, MasteryKey(spell)) ?? effect.AC : 0, "AC"), (effect.Str, "Str"), (effect.End, "End"),
                (effect.Dex, "Dex"), (effect.Agi, "Agi"), (effect.Wis, "Wis"), (effect.Int, "Int"),
                (effect.Cha, "Cha"), (effect.MR, "magic resist"), (effect.ER, "elemental resist"),
                (effect.PR, "poison resist"), (effect.VR, "void resist"),
                (effect.AtkRollModifier, "attack"), (effect.DamageShield, "thorns")
            })
                if (amount > 0) yield return $"+{WorldrootGameplay.PreviewStatusStat(spell, effect, amount, caster, rank)} {label}";
        }
    }
}
