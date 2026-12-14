using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum StormStyle { None, Sweep, Spear, Venom, Sprite }
        private const float ThunderheadRadius = 3.4f;
        private const float ThunderheadFirst = .25f;
        private const float ThunderheadInterval = 1.65f;
        private const float ThunderheadTravelTime = ThunderheadFirst + 2 * ThunderheadInterval;
        private const float ThunderheadDuration = 4.5f;
        private const int ThunderheadPulse = 24;
        private const string ThunderheadOrbName = "Thunderhead orb";
        private const string ThunderCrownOrbName = "Thunder Crown orb";
        private const int SpearImpact = 84;
        private const int ThunderVulnerability = 20;
        private const float ThunderMarkDuration = 8f;
        private const int ThunderOrbBounces = 3;
        private const float ThunderOrbRange = 7f;
        private const float ThunderOrbFlight = .24f;
        private const int SerpentImpact = 78;
        private const float HandoffRange = 7f;
        private const int SpriteRedirect = 30;

        private static StormStyle KeystoneStormStyle(int branch, int node)
        {
            switch ((branch, node))
            {
                case (1, 18): return StormStyle.Sweep;
                case (1, 19): return StormStyle.Spear;
                case (17, 19): return StormStyle.Venom;
                case (18, 19): return StormStyle.Sprite;
                default: return StormStyle.None;
            }
        }

        private static float ThunderheadReach(int rank) => rank >= 8 ? 6f : rank >= 5 ? 5f : 4f;
        private static int ThunderheadLimit(int rank) => rank >= 8 ? 2 : 1;
        private static int ThunderheadSlow(int rank) => rank >= 8 ? 16 : rank >= 5 ? 14 : 12;
        private static int ThunderheadSlowTime(int rank) => rank >= 8 ? 4 : 3;
        private static int ThunderOrbCount(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : 1;
        private static int ThunderOrbPower(StormStyle style) => style == StormStyle.Sweep ? 11 : 14;
        private static bool IsThunderOrbHit(string name) => name is ThunderheadOrbName or ThunderCrownOrbName;
        private static bool UsesThunderOrbMastery(int branch, int node, int coefficient)
        {
            var style = KeystoneStormStyle(branch, node);
            return (style is StormStyle.Sweep or StormStyle.Spear) && coefficient == ThunderOrbPower(style);
        }
        private static int ThunderOrbArmor(int rank) => rank >= 8 ? 10 : rank >= 4 ? 7 : 5;
        private static int VenomTick(int damage, int rank, int level) =>
            Math.Min(Pct(damage, rank >= 8 ? 11 : rank >= 5 ? 10 : 9), 20 + level);

        private static string StormTitle(StormStyle style)
        {
            switch (style)
            {
                case StormStyle.Sweep: return "Sweeping storm";
                case StormStyle.Spear: return "Single-target lightning setup";
                case StormStyle.Venom: return "Poison handoff";
                default: return "Ranged companion";
            }
        }

        private static string DescribeStorm(StormStyle style, (int Direct, int Periodic) power, int rank, int level,
            Func<int, int> hit, Func<int, int> tick, int? serpentTick)
        {
            hit ??= percent => Pct(power.Direct, percent);
            tick ??= percent => Pct(power.Periodic, percent);
            switch (style)
            {
                case StormStyle.Sweep:
                    return $"A {ThunderheadRadius:0.0}m storm sweeps up to {ThunderheadReach(rank):0}m from the selected enemy toward your cast position. It opens for {hit(ThunderheadPulse)} direct elemental damage, then pulses twice for {tick(ThunderheadPulse)} each. Each wave can hit up to three enemies. The first {ThunderheadLimit(rank)} eligible enemies hit are slowed by {ThunderheadSlow(rank)}% for {ThunderheadSlowTime(rank)}s, once each. "
                        + DescribeThunderOrbs(style, rank, hit);
                case StormStyle.Spear:
                    return $"Strike the selected enemy for {hit(SpearImpact)} elemental damage. " + DescribeThunderOrbs(style, rank, hit);
                default:
                    return $"Strike the selected enemy for {hit(SerpentImpact)} elemental damage. If any active poison afflicts it, including Weak Poison, the crown sends two poison ticks of up to {serpentTick ?? VenomTick(power.Periodic, rank, level)} damage to one unpoisoned engaged enemy within {HandoffRange:0}m. Poison from any caster counts. The source poison keeps its original duration.";
            }
        }

        private static string DescribeThunderOrbs(StormStyle style, int rank, Func<int, int> hit) =>
            $"Launch {ThunderOrbCount(rank)} {(ThunderOrbCount(rank) == 1 ? "orb" : "orbs")} for {hit(ThunderOrbPower(style))} elemental damage on its first impact with each enemy, using the damage-per-tick mastery bonus. Each orb can bounce up to {ThunderOrbBounces} times to engaged enemies within {ThunderOrbRange:0}m. A return hit from the same orb deals its base damage without another mastery bonus. The second orb unlocks at +4 and the third at +8. "
            + $"Hits mark enemies to take {ThunderVulnerability}% more lightning spell damage for {ThunderMarkDuration:0}s, with no damage cap. The mark refreshes without stacking. Each hit also reduces armor by {ThunderOrbArmor(rank)}% for {ThunderMarkDuration:0}s and slows susceptible enemies by {ThunderheadSlow(rank)}% for {ThunderheadSlowTime(rank)}s."
            + (rank >= 10 ? " The orbs can interrupt one susceptible enemy per cast." : "");

        private void ReleaseStorm(Stats player, StormStyle style, Character enemy, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            var center = enemy.transform.position;
            if (style == StormStyle.Sweep)
            {
                SweepThunderhead(player, enemy, center, rank, power.Periodic);
                LaunchThunderOrbs(player, enemy, center, style, rank, power.Direct);
                return;
            }
            if (style == StormStyle.Spear)
            {
                var tint = KeystoneVisuals.ColorFor("Spear");
                KeystoneVisuals.Spear(center, tint);
                PlayKeystoneAccent(Technique.Spear, center);
                Hit(caster, enemy, Pct(power.Direct, SpearImpact), canOpen: true, type: GameData.DamageType.Elemental);
                LaunchThunderOrbs(player, enemy, center, style, rank, power.Direct);
                return;
            }
            StrikeSerpentCrown(player, enemy, center, rank, power);
        }

        private void SweepThunderhead(Stats player, Character enemy, Vector3 start, int rank, int damage)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Cloud");
            var towardCaster = Vector3.ProjectOnPlane(caster.transform.position - start, Vector3.up);
            var travel = towardCaster.normalized * Mathf.Min(ThunderheadReach(rank), Mathf.Max(0f, towardCaster.magnitude - .9f));
            var cloud = KeystoneAreaEffect.Spawn(start, ThunderheadRadius, ThunderheadDuration,
                KeystoneAreaEffect.Form.Cloud, tint, pulse: false);
            var boundary = KeystoneAreaEffect.Spawn(start, ThunderheadRadius, ThunderheadDuration,
                KeystoneAreaEffect.Form.Fortress, tint, pulse: false);
            if (cloud != null) cloud.SlideBy(travel, ThunderheadTravelTime);
            if (boundary != null) boundary.SlideBy(travel, ThunderheadTravelTime);

            var slowed = new HashSet<Character>();
            int limit = ThunderheadLimit(rank);
            for (int wave = 0; wave < 3; wave++)
            {
                bool periodic = wave != 0;
                float delay = ThunderheadFirst + wave * ThunderheadInterval;
                Schedule(player, delay, () =>
                {
                    var center = start + travel * (delay / ThunderheadTravelTime);
                    if (!NearField(caster, center)) return;
                    KeystoneVisuals.StormStrike(center, tint, ThunderheadRadius);
                    PlayKeystoneAccent(Technique.Cloud, center, gain: .63f);
                    var targets = EnemiesNear(caster, center, ThunderheadRadius)
                        .Where(target => target == enemy || Engaged(target, caster))
                        .OrderByDescending(target => target == enemy).Take(3).ToArray();
                    foreach (var target in targets)
                    {
                        if (Hit(caster, target, Pct(damage, ThunderheadPulse), canOpen: target == enemy,
                                type: GameData.DamageType.Elemental, spellName: periodic ? "Thunderhead pulse" : "Thunderhead opening",
                                periodic: periodic) <= 0
                            || slowed.Count >= limit || !Engaged(target, caster) || target.BossXp >= 1f || target.MyStats.Rooted
                            || !slowed.Add(target)) continue;
                        ApplyShortSlow(target, ThunderheadSlow(rank), ThunderheadSlowTime(rank));
                        KeystoneVisuals.Ring(target.transform.position, .9f, tint);
                    }
                });
            }
        }

        private void LaunchThunderOrbs(Stats player, Character selected, Vector3 selectedPoint, StormStyle style, int rank, int damage)
        {
            var caster = player.Myself;
            string name = style == StormStyle.Sweep ? ThunderheadOrbName : ThunderCrownOrbName;
            var tint = KeystoneVisuals.ColorFor(style == StormStyle.Sweep ? "Cloud" : "Spear");
            int amount = Pct(damage, ThunderOrbPower(style));
            bool interrupted = false;
            bool Valid(Character target) => caster.Alive && target != null && target.Alive && !target.Invulnerable
                && target.MyStats.CurrentHP > 0 && Visible(target) && Near(caster, target, KeystoneEffectReach(caster))
                && (target == selected ? CanOpenAgainst(target, caster) : Engaged(target, caster));
            Character Next(Vector3 center, Character previous, HashSet<Character> visited) =>
                EnemiesNear(caster, center, ThunderOrbRange)
                    .Where(target => target != previous && Engaged(target, caster) && Valid(target)
                        && (previous == null || ClearJump(previous, target)))
                    .OrderBy(visited.Contains).FirstOrDefault();
            void Fly(Vector3 origin, Character target, int bounces, HashSet<Character> visited)
            {
                if (!Valid(target)) return;
                var location = target.transform.position;
                KeystoneVisuals.ThunderOrb(origin, target.transform, tint, ThunderOrbFlight);
                Schedule(player, ThunderOrbFlight, () =>
                {
                    if (!caster.Alive) return;
                    var impact = target != null ? target.transform.position : location;
                    if (Valid(target))
                    {
                        bool firstHit = visited.Add(target);
                        int landed = Hit(caster, target, amount, canOpen: target == selected,
                            type: GameData.DamageType.Elemental, spellName: name, grantDirectMastery: firstHit);
                        KeystoneVisuals.Bolt(origin, impact + Vector3.up, tint, .04f);
                        if (landed > 0 && target.Alive && target.MyStats.CurrentHP > 0)
                        {
                            MarkEnemyDebuff(target, EnemyDebuff.ThunderMark, ThunderMarkDuration, name);
                            ArmorCrack(target, ThunderOrbArmor(rank), ThunderMarkDuration);
                            ApplyShortSlow(target, ThunderheadSlow(rank), ThunderheadSlowTime(rank));
                            if (rank >= 10 && !interrupted) interrupted = TryTierInterrupt(caster, target);
                        }
                    }
                    if (bounces > 0) Fly(impact + Vector3.up, Next(impact, target, visited), bounces - 1, visited);
                });
            }

            for (int orb = 0; orb < ThunderOrbCount(rank); orb++)
                Schedule(player, .10f + orb * .16f, () =>
                {
                    var visited = new HashSet<Character>();
                    var target = Valid(selected) ? selected : Next(selectedPoint, selected, visited);
                    Fly(Elevated(caster), target, ThunderOrbBounces, visited);
                });
        }

        private static bool IsThunderSpell(Spell spell) => spell != null && SpellConstellations.For(spell).Branch == 1;

        private float ThunderDamageMultiplier(Character target) => target != null
            && enemyDebuffs.TryGetValue((target, EnemyDebuff.ThunderMark), out var mark) && mark.Ends > Time.time
                ? 1f + ThunderVulnerability / 100f : 1f;

        private int ThunderCrownBonus(Spell spell, Character target, int damage) => IsThunderSpell(spell)
            ? Mathf.RoundToInt(damage * (ThunderDamageMultiplier(target) - 1f)) : 0;

        private void StrikeSerpentCrown(Stats player, Character enemy, Vector3 center, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Spores");
            var recipient = HasActivePoison(enemy) ? EnemiesNear(caster, center, HandoffRange)
                .FirstOrDefault(candidate => candidate != enemy && Engaged(candidate, caster) && !HasActivePoison(candidate)
                    && ClearJump(enemy, candidate)) : null;
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(enemy), tint, .09f);
            PlayKeystoneAccent(Technique.Arc, center);
            Hit(caster, enemy, Pct(power.Direct, SerpentImpact), canOpen: true, type: GameData.DamageType.Elemental);
            if (recipient == null) return;
            KeystoneVisuals.Bolt(center + Vector3.up, Elevated(recipient), tint, .065f);
            MarkEnemyDebuff(recipient, EnemyDebuff.SerpentVenom, 3.2f);
            int tick = VenomTick(power.Periodic, rank, player.Level);
            for (int i = 1; i <= 2; i++)
                Schedule(player, i * 1.5f, () =>
                {
                    if (!Engaged(recipient, caster) || !Near(recipient, caster, KeystoneEffectReach(caster)) || !Visible(recipient)) return;
                    KeystoneParticles.Emit(recipient.transform.position + Vector3.up * .5f, tint, KeystoneParticles.Motion.Spores, 6, .6f, .5f);
                    Hit(caster, recipient, tick, type: GameData.DamageType.Poison, spellName: "Serpent Crown venom", periodic: true);
                });
        }

        private bool HasActivePoison(Character target) =>
            target.MyStats.StatusEffects?.Any(status =>
                status?.Duration > 0 && status.Effect != null
                && status.Effect.MyDamageType == GameData.DamageType.Poison
                && (status.Effect.TargetDamage > 0 || status.Effect.BleedDamagePercent > 0)) == true
            || blightDebuffs.TryGetValue(target, out var blight) && blight.Ends > Time.time
            || HasPoisonMarker(target, EnemyDebuff.Venom)
            || HasPoisonMarker(target, EnemyDebuff.SerpentVenom)
            || HasPoisonMarker(target, EnemyDebuff.BramblePoison)
            || HasPoisonMarker(target, EnemyDebuff.SpreadingPoison);

        private bool HasPoisonMarker(Character target, EnemyDebuff kind) =>
            enemyDebuffs.TryGetValue((target, kind), out var marker) && marker.Ends > Time.time;

        private Character SpriteRedirectTarget(Character caster, Character pet, Character primary)
        {
            return EnemiesNear(caster, primary.transform.position, 6f)
                .Where(enemy => enemy != primary && Engaged(enemy, caster) && Near(enemy, pet, 16f) && ClearJump(primary, enemy))
                .OrderByDescending(enemy => (enemy.MyStats.Stunned
                    || (gearSlows.TryGetValue(enemy.MyStats, out var slow) && slow.End > Time.time)
                    || GlacialCastSlow(enemy.MyStats) > 0))
                .FirstOrDefault();
        }
    }
}
