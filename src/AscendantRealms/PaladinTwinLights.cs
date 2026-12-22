using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Twin Lights melee keystones. They keep the old enum slots (Syzygy = Solstice Whirl, BalancedOrbit = Eclipse Parry)
    // so existing atlas points, ranks and scrolls carry over. Every hit is split: half physical (armor), half Holy magic (resists).
    internal sealed partial class FusionGameplay
    {
        private const PaladinArt SolsticeWhirlArt = PaladinArt.Syzygy;
        private const PaladinArt EclipseParryArt = PaladinArt.BalancedOrbit;

        private static bool IsTwinLightsArt(PaladinArt art) => art is SolsticeWhirlArt or EclipseParryArt;

        // ---- numbers ----------------------------------------------------------------------------------------------
        private const float EclipseParrySeconds = 8f;
        private const int WhirlOrbPercent = 15;
        private const float WhirlOrbRadius = .5f;
        private static float WhirlRadius(int tier) => tier >= 1 ? 5.5f : 5f;
        private const int WhirlMaxTargets = 8;
        private static int ParryCharges(int tier) => tier >= 4 ? 4 : 3;
        private static int ParryBlockPercent(int tier) => 60 + 5 * tier;
        private static int ParryCounterPercent(int tier) => tier >= 3 ? 110 : 90;
        // Each half keeps most of its own school's stat scaling, so the hybrid rewards Strength and Intelligence alike.
        private const float HybridScalingShare = .75f;

        private (Character Owner, float Until, int Charges, int Rank) eclipseParry;

        private bool EclipseParryActive(Character owner) => owner != null && eclipseParry.Owner == owner
            && eclipseParry.Until > Time.time && eclipseParry.Charges > 0;

        private (int Physical, int Holy) TwinLightsDamage(Stats player, PaladinArt art, int rank, float share = 1f)
        {
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic: false);
            float level = Mathf.Clamp(player.Level, 1, 35) / 35f;
            float half = .5f * (PaladinRolePower(art) * level + MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: false));
            float common = share * PaladinPace(art) * (1f + general / 100f) * (1f + specific / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f);
            float physical = RankedDamage(half * 1.08f + HybridScalingShare * PhysicalSpellFlat(player, false), rank)
                * common * (1f + WorldrootGameplay.PhysicalDamagePercent(player) / 100f);
            float holy = RankedDamage(half + HybridScalingShare * PaladinIntelligenceDamage(player, GameData.DamageType.Magic), rank) * common;
            return (Mathf.Max(1, Mathf.RoundToInt(physical)), Mathf.Max(1, Mathf.RoundToInt(holy)));
        }

        // One hybrid strike: the physical half, then the Holy half. Returns the total landed.
        private int TwinLightsStrike(Stats player, Character enemy, PaladinArt art, (int Physical, int Holy) amount,
            KeystoneResonanceCast resonance, bool award, float bonusCritical = 0f)
        {
            if (!CanOpenAgainst(enemy, player.Myself) || !Visible(enemy)) return 0;
            int landed = ExpansionHit(player, enemy, art, amount.Physical, resonance, award: award,
                school: GameData.DamageType.Physical, bonusCritical: bonusCritical);
            if (enemy.Alive)
                landed += ExpansionHit(player, enemy, art, amount.Holy, resonance, award: award && landed <= 0,
                    school: GameData.DamageType.Magic, bonusCritical: bonusCritical);
            return landed;
        }

        private static bool TwinLightsTarget(Stats player, PaladinArt art, out Character target)
        {
            var caster = player.Myself;
            target = caster;
            return art == EclipseParryArt || EnemiesNear(caster, caster.transform.position, WhirlRadius(5) + WhirlOrbRadius * MaxConviction).Any();
        }

        private void ReleaseTwinLights(Stats player, PaladinArt art, int rank)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string name = PaladinArtName(art);
            if (art == EclipseParryArt)
            {
                eclipseParry = (caster, Time.time + EclipseParrySeconds, ParryCharges(tier), rank);
                KeystoneVisuals.PaladinImpact(art, caster.transform.position, .8f, secondary: false);
                ReportSpellResult(name, $"raises a guard for {EclipseParrySeconds:0}s ({ParryCharges(tier)} parries).");
                return;
            }

            int spent = SpendConviction(caster, art);
            float radius = WhirlRadius(tier) + WhirlOrbRadius * spent;
            var amount = TwinLightsDamage(player, art, rank, 1f + WhirlOrbPercent * spent / 100f);
            var resonance = BeginKeystoneResonance(player, PaladinKey(art), name);
            float bonusCritical = tier >= 5 ? .25f : 0f;
            KeystoneVisuals.PaladinPulse(art, caster.transform.position, radius, sound: true);
            var struck = EnemiesNear(caster, caster.transform.position, radius).Take(WhirlMaxTargets).ToArray();
            bool awarded = false;
            int shattered = 0;
            foreach (var enemy in struck)
            {
                // Moon finisher: Sunlit enemies take the opposite-mark bonus and extra crit, like Moonfall Cleave.
                bool opposed = OppositeCelestialMark(enemy, lunar: true);
                var hit = opposed ? Opposed(amount, OppositeMarkBonus(art, rank)) : amount;
                int landed = TwinLightsStrike(player, enemy, art, hit, resonance, award: !awarded, bonusCritical + (opposed ? .10f : 0f));
                if (landed <= 0) continue;
                if (opposed) shattered++;
                awarded = true;
                if (!PaladinTargetSurvives(enemy)) continue;
                if (tier >= 2) ApplyShortSlow(enemy, 20, 4f);
                if (tier >= 4) ArmorCrack(enemy, 6, 6f);
            }
            // Breaking Sunlit enemies leaves Moon orbs for the next opener.
            if (shattered > 0) Schedule(player, ConvictionGainInterval + .05f,
                () => GainConviction(caster, inCombat: true, CelestialMark.Moon, Math.Min(2, shattered)));
            if (tier >= 3 && spent >= 3 && struck.Length > 0)
                Schedule(player, .5f, () =>
                {
                    if (!caster.Alive || !OwnPaladinArt(art) || !HasPaladinMeleeWeapon) return;
                    KeystoneVisuals.PaladinPulse(art, caster.transform.position, radius);
                    var echo = TwinLightsDamage(player, art, rank, .5f * (1f + WhirlOrbPercent * spent / 100f));
                    foreach (var enemy in EnemiesNear(caster, caster.transform.position, radius).Take(WhirlMaxTargets).ToArray())
                        TwinLightsStrike(player, enemy, art, echo, resonance, award: false, bonusCritical);
                });
        }

        // Called for every incoming hit on the player while Paladin damage interception runs.
        private int ResolveEclipseParry(Character defender, Character attacker, int damage, bool physical)
        {
            if (!physical || damage <= 0 || periodicHitDepth != 0 || periodicKeystoneHit || !EclipseParryActive(defender)
                || attacker == null || !Near(defender, attacker, 6f) || !HasPaladinMeleeWeapon) return damage;
            var player = GameData.PlayerStats;
            int tier = PaladinTier(eclipseParry.Rank);
            int blocked = Pct(damage, ParryBlockPercent(tier));
            eclipseParry.Charges--;
            string name = PaladinArtName(EclipseParryArt);
            ReportSpellResult(name, $"parries {blocked} damage ({eclipseParry.Charges} left).");
            KeystoneVisuals.PaladinImpact(EclipseParryArt, defender.transform.position, .74f, secondary: false);
            AddMasteryExperience(player.Myself, PaladinKey(EclipseParryArt));
            int rank = eclipseParry.Rank;
            // Moon opener: one Moon orb per parry, two when the attacker is Sunlit (as other Moon arts do).
            bool opposed = OppositeCelestialMark(attacker, lunar: true);
            if (IsCombatNpc(attacker)) GainConviction(player.Myself, inCombat: true, CelestialMark.Moon, opposed ? 2 : 1);
            bool last = eclipseParry.Charges == 0;
            // Counter just after the blocked hit resolves, outside the damage pipeline.
            Schedule(player, .15f, () =>
            {
                if (!defender.Alive || !OwnPaladinArt(EclipseParryArt) || !PaladinTargetSurvives(attacker)
                    || !Near(defender, attacker, 7f) || !HasPaladinMeleeWeapon) return;
                KeystoneVisuals.PaladinTransfer(EclipseParryArt, defender.transform, attacker.transform);
                var counter = TwinLightsDamage(player, EclipseParryArt, rank, ParryCounterPercent(tier) / 100f);
                if (opposed) counter = Opposed(counter, OppositeMarkBonus(EclipseParryArt, rank));
                int landed = TwinLightsStrike(player, attacker, EclipseParryArt, counter, null, award: false);
                if (landed <= 0 || !PaladinTargetSurvives(attacker)) return;
                // The Opener role marks the attacker Moonlit when the counter lands.
                if (tier >= 2) ApplyShortSlow(attacker, 20, 4f);
                if (tier >= 5 && last && attacker.BossXp < 1f) Stun(defender, attacker, 1.2f);
            });
            if (tier >= 1 && last) FortifyRank(defender, 0, 6f, 12, armorMasteryKey: PaladinKey(EclipseParryArt));
            return damage - blocked;
        }

        private static (int Physical, int Holy) Opposed((int Physical, int Holy) amount, int percent) =>
            (Scale(amount.Physical, (float)percent), Scale(amount.Holy, (float)percent));

        private string TwinLightsDescription(PaladinArt art, int rank, Stats player)
        {
            int tier = PaladinTier(rank);
            if (art == EclipseParryArt)
            {
                var counter = TwinLightsDamage(player, art, rank, ParryCounterPercent(tier) / 100f);
                return $"Requires a melee weapon. Raise a guard for {EclipseParrySeconds:0}s that parries up to {ParryCharges(tier)} melee hits, blocking {ParryBlockPercent(tier)}% of each."
                    + $"\nEvery parry counterattacks for {counter.Physical:N0} physical and {counter.Holy:N0} Holy damage before mitigation (half melee, half magic) and builds a Moon orb. A landed counter marks the attacker Moonlit."
                    + $"\nAgainst a Sunlit attacker, the counter deals {OppositeMarkBonus(art, rank)}% more damage and the parry builds two Moon orbs.";
            }
            var whirl = TwinLightsDamage(player, art, rank);
            return $"Requires a melee weapon. Spin and strike every enemy within {WhirlRadius(tier):0.#}m (up to {WhirlMaxTargets}) for {whirl.Physical:N0} physical and {whirl.Holy:N0} Holy damage before mitigation (half melee, half magic)."
                + $"\nSpends your Sun and Moon orbs: each orb adds {WhirlOrbPercent}% damage and {WhirlOrbRadius:0.#}m radius, up to 5 orbs."
                + $"\nSunlit enemies take {OppositeMarkBonus(art, rank)}% more damage and +0.10× critical damage. Each Sunlit enemy struck leaves a Moon orb, up to 2.";
        }

        private static string[] TwinLightsMilestones(PaladinArt art) => art == EclipseParryArt
            ? new[] { "The last parry grants +12 base AC for 6s.", "Counters slow the attacker by 20% for 4s.", "Counters deal 110% damage.", "Parry a fourth hit.", "The last counter stuns a non-boss attacker for 1.2s." }
            : new[] { "The whirl reaches 5.5m.", "Struck enemies are slowed by 20% for 4s.", "Spending 3 or more orbs spins a second time after 0.5s for 50% damage.", "Struck enemies lose 6% armor for 6s.", "Critical hits gain +0.25× damage." };
    }
}
