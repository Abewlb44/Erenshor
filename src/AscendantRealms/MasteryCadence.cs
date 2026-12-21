using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal readonly struct MasteryCadence
    {
        internal readonly float Seconds;
        internal readonly int Credits;
        internal readonly bool FrontLoaded;

        internal MasteryCadence(float seconds, int credits = 1, bool frontLoaded = false)
        {
            Seconds = Mathf.Max(3f, seconds);
            Credits = Math.Max(1, credits);
            FrontLoaded = frontLoaded;
        }
    }

    internal struct MasteryCreditWindow
    {
        private double end, nextCredit;
        private int budget, spent, used;
        private MasteryCadence cadence;

        internal bool Expired(double now) => now >= end;

        internal MasteryCreditWindow(double now, MasteryCadence cadence, int budget)
        {
            this.cadence = cadence;
            this.budget = budget;
            end = now + cadence.Seconds - Math.Min(.15d, cadence.Seconds * .025d);
            nextCredit = now;
            spent = used = 0;
        }

        internal int Claim(double now)
        {
            if (used >= cadence.Credits || now < nextCredit) return 0;
            int amount = used == 0 && cadence.FrontLoaded && cadence.Credits > 1
                ? budget / 2 + budget % 2 : (budget - spent) / (cadence.Credits - used);
            spent += amount;
            used++;
            nextCredit = now + .5d;
            return amount;
        }
    }

    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<string, MasteryCreditWindow> masteryCreditWindows = new Dictionary<string, MasteryCreditWindow>(StringComparer.Ordinal);

        private readonly static MasteryCadence DefaultMasteryCadence = new MasteryCadence(3f);

        private static bool MasteryOnKeystoneCast(int branch, int node)
        {
            if (!IsUtilityKeystone(branch, node) || IsDefensiveKeystone(branch, node) || AbilityKey(branch, node) == CosmicBalanceMasteryKey
                || KeystoneControlStyle(branch, node) == ControlStyle.Prison) return false;
            var (hit, ticks, directHeal, healTicks) = MasteryEffects(null, true, branch, node);
            return !hit && !ticks && !directHeal && !healTicks;
        }

        private MasteryCadence GetMasteryCadence(string key, Stats player)
        {
            if (PaladinNativeSkillFromKey(key) is Skill stance && IsStanceSkill(stance)) return new MasteryCadence(6f);
            // Reaver keystones credit once per cast; a longer recharge earns more for that cast.
            if (TryReaverMasteryKey(key, out var reaverArt)) return new MasteryCadence(Mathf.Max(.5f, ReaverRecharge(reaverArt)));
            if (PaladinNativeSkillFromKey(key) is Skill skill)
                return new MasteryCadence(Mathf.Clamp(skill.Cooldown * player.seCDR / 60f, 3f, 90f));
            if (DecodePaladin(key, "paladin_", out var art))
            {
                int rank = PaladinRank(art);
                int events = art switch
                {
                    PaladinArt.Consecration => ConsecrationPulses(rank),
                    PaladinArt.CircleOfStone => PaladinRolePulseCount(art, PaladinTier(rank)),
                    PaladinArt.KeepTheCandle => SunspirePulses(rank),
                    PaladinArt.EverlastingLight => 3,
                    PaladinArt.SealOfDawn or PaladinArt.HallowedChalice => 3,
                    PaladinArt.GuardiansResolve when rank >= 8 => 2,
                    PaladinArt.MeasuredMercy => rank >= 8 ? 5 : rank >= 2 ? 4 : 3,
                    PaladinArt.RadiantArsenal when capstoneStance.Art == art
                        => capstoneStance.Charges + 1,
                    _ => 1
                };
                return new MasteryCadence(PaladinCastTime(art, player) + Mathf.Max(.5f, PaladinRecharge(art, player)),
                    events, frontLoaded: true);
            }
            if (TryKeystoneMasteryKey(key, out int branch, out int node))
            {
                if (EndStars[branch, node - 18] == Ability.Summon) return DefaultMasteryCadence;
                int rank = AbilityRank(branch, node);
                float cadence = EffectiveKeystoneCastTime(branch, node, rank, player)
                    + Mathf.Max(.5f, EffectiveKeystoneRecharge(branch, node, rank));
                if (key == CosmicBalanceMasteryKey) return new MasteryCadence(cadence, CosmicPulses(rank));
                if (KeystoneHealingStyle(branch, node) == HealingStyle.Spring) return new MasteryCadence(cadence, SpringPulses, frontLoaded: true);
                if (IsAncientTotem(branch, node)) return new MasteryCadence(cadence, TotemPulses, frontLoaded: true);
                if (IsRebirthRescue(branch, node)) return new MasteryCadence(cadence, RebirthPulses, frontLoaded: true);
                if (KeystoneControlStyle(branch, node) == ControlStyle.Bramble)
                    return new MasteryCadence(cadence, BrambleVolleys(rank), frontLoaded: true);
                var (_, damageTicks, _, healTicks) = MasteryEffects(null, true, branch, node);
                return new MasteryCadence(cadence, damageTicks || healTicks ? 3 : 1, frontLoaded: true);
            }
            var spell = SpellConstellations.FromKey(key);
            if (spell == null || IsNativeSummon(spell)) return DefaultMasteryCadence;
            // Invoke Storm keeps striking after the cast: one credit for the cast and one for each lightning strike.
            if (spell.Id == InvokeStormSpellId)
                return new MasteryCadence(StormStrikes * StormStrikeInterval + 1f, StormStrikes + 1);
            float cast = Mathf.Max(0f, spell.SpellChargeTime / 60f);
            float adjusted = CastTime(cast, spell, player) - cast * WorldrootGameplay.CastSpeedReduction(player) / 100f;
            float interval = WorldrootGameplay.ApplyTimingCurve(cast, adjusted, AtlasStat.CastSpeed, player)
                + Mathf.Max(.5f, UtilityIndividualRecovery(spell.Cooldown, spell, player));
            if (IsTravelSpell(spell)) return new MasteryCadence(Mathf.Max(12f, interval));
            var (_, dot, _, hot) = MasteryEffects(spell, false, 0, 0);
            if (!dot && !hot) return new MasteryCadence(interval);
            interval = Mathf.Max(6f, interval);
            return new MasteryCadence(interval, Mathf.Clamp(Mathf.CeilToInt(interval / 6f), 1, 6), frontLoaded: true);
        }

        private static int MasteryWindowBudget(Character caster, MasteryCadence cadence)
        {
            double normal = 7.8d * SpellMasteryBook.ExperiencePrecision * cadence.Seconds / 3d;
            return (int)Math.Min(int.MaxValue, Math.Round(normal * (1d + HeroicCombatCaps.MasteryExperienceBonus(caster) / 100d)
                * HeroicRewards.SpellExperienceMultiplier(HeroicRewards.ActiveTier, caster.MyStats)));
        }

        private int ClaimMasteryExperience(Character caster, string key)
        {
            double now = Time.timeAsDouble;
            if (!masteryCreditWindows.TryGetValue(key, out var window) || window.Expired(now))
            {
                var cadence = GetMasteryCadence(key, caster.MyStats);
                window = new MasteryCreditWindow(now, cadence, MasteryWindowBudget(caster, cadence));
            }
            int award = window.Claim(now);
            masteryCreditWindows[key] = window;
            return award;
        }

#if PALADIN_FIXTURE
        private static int EventExperience(Character caster, string key, int events)
        {
            if (events <= 0 || active == null) return 0;
            var cadence = active.GetMasteryCadence(key, caster.MyStats);
            var window = new MasteryCreditWindow(0d, cadence, MasteryWindowBudget(caster, cadence));
            return window.Claim(0d);
        }
#endif
    }
}
