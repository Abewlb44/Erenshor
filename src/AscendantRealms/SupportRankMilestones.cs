using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Stats, (float End, int Percent, int Flat, string DefenseKey, float Duration)> rankArmor =
            new Dictionary<Stats, (float, int, int, string, float)>();
        private readonly Dictionary<Stats, (float End, int Magic, int Elemental, int Poison)> rankResists =
            new Dictionary<Stats, (float, int, int, int)>();
        private readonly Dictionary<Stats, (float End, int Percent)> rankCountercast =
            new Dictionary<Stats, (float, int)>();
        private readonly Dictionary<Character, (Spell Spell, float End)> rankThorns =
            new Dictionary<Character, (Spell, float)>();
        private (Spell Source, float End) quickcast;

        private bool FortifyRank(Character target, int percent, float duration, int flat = 0, string defenseKey = null, string armorMasteryKey = null)
        {
            if (target == null || !target.Alive || target.MyStats == null) return false;
            var stats = target.MyStats;
            percent = StrengthenBuff(percent);
            if (flat > 0) flat = FlatArmorWithMastery(flat, armorMasteryKey ?? defenseKey ?? ActiveDefensiveKeystoneKey());
            flat = StrengthenBuff(flat);
            duration = ExtendBuff(duration);
            float end = Time.time + duration;
            if (rankArmor.TryGetValue(stats, out var current) && current.End > Time.time
                && (Scale(stats.CurrentAC, current.Percent) + current.Flat > Scale(stats.CurrentAC, percent) + flat
                    || current.Percent == percent && current.Flat == flat && current.End >= end)) return false;
            rankArmor[stats] = (end, percent, flat, defenseKey ?? ActiveDefensiveKeystoneKey(), duration);
            string armor = percent == 0 ? $"+{flat} AC" : flat == 0 ? $"+{percent}% AC" : $"+{percent}% and +{flat} AC";
            ReportSpellResult(CombatSpellName(armorMasteryKey ?? defenseKey), $"grants {stats.MyName} {armor} for {end - Time.time:0.##}s.");
            return true;
        }

        private (int Percent, int Flat) RankArmor(Stats target) =>
            target != null && rankArmor.TryGetValue(target, out var entry) && entry.End > Time.time
                ? (entry.Percent, entry.Flat) : (0, 0);

        private void GrantRankResists(Character target, int magic, int elemental, int poison, float duration, string spellName = null)
        {
            var stats = target.MyStats;
            magic = StrengthenBuff(magic);
            elemental = StrengthenBuff(elemental);
            poison = StrengthenBuff(poison);
            if (rankResists.TryGetValue(stats, out var current) && current.End > Time.time
                && current.Magic + current.Elemental + current.Poison > magic + elemental + poison) return;
            rankResists[stats] = (Time.time + ExtendBuff(duration), magic, elemental, poison);
            stats.CalcStats();
            ReportSpellResult(spellName ?? CombatSpellName(),
                $"grants {stats.MyName} +{magic} magic, +{elemental} elemental, and +{poison} poison resistance for {ExtendBuff(duration):0.##}s.");
        }

        internal static void ApplyRankResists(Stats stats, ref int magic, ref int elemental, ref int poison)
        {
            var game = active;
            if (game == null) return;
            if (game.rankResists.TryGetValue(stats, out var entry) && entry.End > Time.time)
            {
                magic += entry.Magic;
                elemental += entry.Elemental;
                poison += entry.Poison;
            }
            if (game.boons.TryGetValue((stats.Myself, Boon.SpiritReturn), out var spirit) && spirit.End > Time.time)
            {
                magic += spirit.Potency;
                elemental += spirit.Potency;
            }
            ApplyAuraResists(stats, ref magic, ref elemental, ref poison);
        }

        private void TrimRankResists(bool clear = false)
        {
            foreach (var target in rankResists.Where(e => clear || e.Value.End <= Time.time || e.Key == null
                || e.Key.Myself == null || !e.Key.Myself.Alive).Select(e => e.Key).ToArray())
            {
                rankResists.Remove(target);
                if (target != null && target.Myself?.Alive == true) target.CalcStats();
            }
        }

        internal static int RankCountercastBonus(Stats caster) => caster != null && active != null
            && active.rankCountercast.TryGetValue(caster, out var buff) && buff.End > Time.time ? buff.Percent : 0;

        private static bool IsRetaliatoryDefence(Spell spell) => spell.DamageShield > 0
            || (spell.StatusEffectToApply != null && spell.StatusEffectToApply.DamageShield > 0)
            || HasTierName(spell.SpellName, "thorn", "spike", "barb", "bramble", "heart of the ancient");

        private static bool PrimesQuickcast(Spell spell) => spell != null
            && (spell.PercentManaRestoration > 0 || spell.Mana > 0
                || HasTierName(spell.SpellName, "lunar cycle", "moonwell geyser", "lucid mind"));

        private static bool IsMysticMend(Spell spell) => spell != null
            && HasTierName(spell.SpellName, "planar", "astral", "spirit", "lunar", "mystic");

        internal static float SpendRankQuickcast(float original, float adjusted, Spell spell, Stats caster)
        {
            var game = active;
            if (game == null || caster == null || caster != GameData.PlayerStats || spell == null || original <= 0f || original > 2f
                || !IsDamageSpell(spell) && !IsHealingSpell(spell) || game.quickcast.End <= Time.time
                || SpellKey(spell) == SpellKey(game.quickcast.Source) || !game.OwnTierSource(game.quickcast.Source))
                return adjusted;
            game.quickcast = default;
            return 0f;
        }

        private void SpendRankThorns(Character defender, Character attacker)
        {
            var player = GameData.PlayerStats;
            if (player == null || !Friendly(defender, player.Myself) || !Engaged(attacker, player.Myself)
                || !Near(defender, attacker, 5f) || !rankThorns.TryGetValue(defender, out var charge)
                || charge.End <= Time.time || !OwnTierSource(charge.Spell)) return;
            rankThorns.Remove(defender);
            var (bonus, specific) = WorldrootGameplay.SpellDamageModifiers(player, charge.Spell, periodic: true);
            int amount = Scale(Math.Min(5 + player.Level / 2, 2 + player.Level / 3), bonus + specific);
            ScheduleTier(player, charge.Spell, 0f, () =>
                Hit(player.Myself, attacker, amount, type: GameData.DamageType.Poison,
                    spellName: charge.Spell.SpellName + " Poison Thorns", periodic: true));
        }

        private static bool BelowHalfBeforeHeal(SpellEvent effect) =>
            (effect.Target.CurrentHP - effect.Amount) * 2L <= effect.Target.CurrentMaxHP;

        private static bool SupportRankStyle(TierStyle style) => style == TierStyle.Mend || style == TierStyle.Group
            || style == TierStyle.Renewal || style == TierStyle.Ward || style == TierStyle.Companion;

        private bool ApplySupportRank(Stats player, SpellEvent effect, TierStyle style, int rank, int payload)
        {
            var caster = player.Myself;
            var target = effect.Target.Myself;
            if (style == TierStyle.Companion) target = ActiveCompanion(caster);
            if (!Friendly(target, caster) || !Near(target, caster, 22f)) return false;
            int succession = SpellLineProgression.PerkStrength(effect.Spell);
            switch (style)
            {
                case TierStyle.Mend:
                    if (IsMysticMend(effect.Spell))
                        GrantRankResists(target, (rank >= 8 ? 12 : 8) + succession, 0, 0, rank >= 6 ? 13f : 10f);
                    else
                        FortifyRank(target, (rank >= 8 ? 12 : 8) + succession, rank >= 6 ? 13f : 10f);
                    if (rank >= 4 && BelowHalfBeforeHeal(effect))
                        GrantTierWard(target, rank >= 10 ? 5 : 3, 10f);
                    return true;
                case TierStyle.Group:
                    var guard = InjuredTierAllies(caster, target, 1).FirstOrDefault() ?? target;
                    GrantTierWard(guard, rank >= 6 ? 3 : 2, (rank >= 4 ? 12f : 10f) + succession);
                    if (rank >= 8) GrantRankResists(guard, 0, 8 + succession, 0, 12f);
                    if (rank >= 10 && guard != target) GrantTierWard(target, 2, 12f);
                    return true;
                case TierStyle.Renewal:
                    ScheduleTier(player, effect.Spell, rank >= 4 ? 2f : 3f, () =>
                    {
                        if (!Friendly(target, caster) || !Near(target, caster, 22f)) return;
                        if (rank >= 6 && !InjuredForKeystone(target))
                        {
                            RestoreMana(target.MyStats, Pct(target.MyStats.GetCurrentMaxMana(), rank >= 10 ? 2 : 1));
                            return;
                        }
                        if (TierHeal(target, payload, rank >= 8 ? 3 : 2) && rank >= 8)
                            FortifyRank(target, 8 + succession, 10f);
                    });
                    return true;
                case TierStyle.Companion:
                    FortifyRank(target, rank >= 6 ? 10 : 6, rank >= 4 ? 12f : 10f);
                    if (rank >= 8) companionSurge = (target, effect.Spell, Time.time + ExtendBuff(10f), StrengthenBuff(rank >= 10 ? 8 : 5));
                    return true;
                default:
                    FortifyRank(target, 0, rank >= 4 ? 12f : 10f,
                        (rank >= 8 ? DefensiveRankArmor(6, 18) : DefensiveRankArmor(3, 14)) + succession * 2,
                        armorMasteryKey: MasteryKey(effect.Spell));
                    bool thorns = rank >= 10 && IsRetaliatoryDefence(effect.Spell);
                    if (rank >= 6 && MasteryKey(effect.Spell) != BloodPactKey)
                        GrantTierWard(target, rank >= 10 && !thorns ? 4 : 2, 10f);
                    if (thorns) rankThorns[target] = (effect.Spell, Time.time + ExtendBuff(12f));
                    return true;
            }
        }

        private static string[] SupportMilestoneText(TierStyle style, Spell spell)
        {
            int succession = SpellLineProgression.PerkStrength(spell);
            switch (style)
            {
                case TierStyle.Mend:
                    bool mystic = IsMysticMend(spell);
                    return new[] { mystic ? $"A useful heal grants +{8 + succession} magic resistance for 10s." : $"A useful heal grants its target +{8 + succession}% armor for 10s.",
                        "If the target started at half health or lower, also ward for 3% of maximum health for 10s.",
                        "The protection lasts 13s.", mystic ? $"The bonus rises to +{12 + succession} magic resistance." : $"The armor bonus rises to {12 + succession}%.",
                        "The emergency ward rises to 5%." };
                case TierStyle.Group: return new[] { $"Ward a nearby injured ally for 2% of maximum health for {10 + succession}s. With no other injured ally, ward the healed target.",
                    $"The ward lasts {12 + succession}s.", "The ward absorbs 3% of maximum health.",
                    $"The warded ally gains +{8 + succession} elemental resistance for 12s.", "When the ward goes to another ally, also ward the healed target for 2%." };
                case TierStyle.Renewal: return new[] { "A useful tick plants a seed that delivers one small follow-up heal after 3s.",
                    "The seed matures after 2s.", "If the target is full when the seed matures, restore 1% of its maximum mana instead.",
                    $"When the seed heals, it also grants +{8 + succession}% armor for 10s.", "The seed restores 2% maximum mana when the target is full." };
                case TierStyle.Companion: return new[] { "Grant your companion +6% armor for 10s.", "The armor bonus lasts 12s.",
                    "The armor bonus rises to 10%.", "The companion's next attack within 10s gains 5% damage.", "That attack gains 8% damage." };
                default: return new[] { $"Grant the recipient +{ArmorBuffPreview(DefensiveRankArmor(3, 14) + succession * 2, spell)} AC for 10s.", "The AC bonus lasts 12s.",
                    "Also ward the recipient for 2% of maximum health for 10s.", $"The bonus rises to +{ArmorBuffPreview(DefensiveRankArmor(6, 18) + succession * 2, spell)} AC.",
                    spell != null && IsRetaliatoryDefence(spell)
                        ? "The next close-range physical hit within 12s retaliates with Poison Thorns. Poison resistance and your damage-over-time bonuses affect the hit."
                        : "The ward rises to 4%." };
            }
        }
    }
}
