using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum ImpactStyle { None, Convergence, Horizon, Dominion, Phoenix }

        private const float ConvergenceDelay = 1.6f;
        private const float HorizonRadius = 4f;
        private const float HorizonCollapseDelay = 2f;
        private const float DominionRadius = 4.2f;
        private const float DominionCoreRadius = 1.2f;
        private const int DominionOuterTargets = 3;
        private const int DominionFringe = 900;
        private const int DominionBaseFocus = 1535;
        private const int PhoenixTrailSamples = 12;
        private const float PhoenixFlareRadius = 2f;
        private const int HorizonImpact = 68;
        private const int HorizonCollapse = 34;
        private const int HorizonFinisher = 50;
        private const int HorizonOuterImpact = 23;
        private const string HorizonImpactName = "Dark Horizon impact";
        private const string HorizonCollapseName = "Dark Horizon collapse";

        private static int PhoenixBurnBase(int level) => Mathf.Max(1, (4 + level / 4) / 5);

        private const int PhoenixImpact = 88;
        private const int PhoenixTrail = 20;
        private const int PhoenixFlare = 15;

        private static ImpactStyle KeystoneImpactStyle(int branch, int node)
        {
            switch ((branch, node))
            {
                case (8, 18): return ImpactStyle.Convergence;
                case (10, 19): return ImpactStyle.Horizon;
                case (19, 18): return ImpactStyle.Dominion;
                case (16, 19): return ImpactStyle.Phoenix;
                default: return ImpactStyle.None;
            }
        }

        private static int HorizonFinisherThreshold(int rank) => rank >= 8 ? 40 : rank >= 5 ? 35 : 30;
        private static int ConvergenceExtras(int rank) => rank >= 8 ? 3 : 2;
        private static int ConvergenceSplash(int rank) => rank >= 8 ? 30 : 25;
        private static float ConvergenceRadius(int rank) => rank >= 6 ? 3.75f : rank >= 5 ? 3.5f : 3.25f;
        private const int ConvergenceSlow = 12;
        private const float ConvergenceSlowDuration = 3f;
        private const int ConvergenceManaRefund = 20;
        private const int ConvergenceCollapsePerSatellite = 9;

        private static int ConvergenceCore(int rank, int extras) => extras == 0
            ? rank >= 4 ? 123 : 109
            : 101 + (rank >= 10 && extras >= 2 ? extras * ConvergenceCollapsePerSatellite : 0);

        private static string[] ConvergenceMilestones() => new[]
        {
            $"The burst slows susceptible enemies by {ConvergenceSlow}% for {ConvergenceSlowDuration:0}s.",
            "When the target is alone, the stars focus into one stronger hit.",
            $"The cluster radius rises to {ConvergenceRadius(6):0.##}m. Landing splash damage on at least two other enemies refunds {ConvergenceManaRefund}% of the mana spent.",
            $"The outer burst can hit {ConvergenceExtras(8)} other enemies and deals more damage to each.",
            "When at least two enemies are caught in the outer burst, each one adds damage to the central hit."
        };
        private static bool IsCelestialDominion(int branch, int node) => (branch, node) == (19, 18);
        private static int DominionFocus(int rank) =>
            Mathf.RoundToInt(DominionBaseFocus * (rank >= 8 ? 138f : rank >= 5 ? 132f : 126f) / 126f);
        private static float PhoenixWidth(int rank) => rank >= 5 ? 1.2f : 1f;
        private static int PhoenixExtras(int rank) => rank >= 8 ? 3 : 2;

        private static string ImpactTitle(ImpactStyle style)
        {
            switch (style)
            {
                case ImpactStyle.Convergence: return "Target-bound cluster burst";
                case ImpactStyle.Horizon: return "Wounded-target collapse";
                case ImpactStyle.Dominion: return "Fixed-point precision impact";
                default: return "Homing fire strike and burn";
            }
        }

        private static string ImpactHeadline(ImpactStyle style, Func<int, int> hit, int rank)
        {
            switch (style)
            {
                case ImpactStyle.Convergence: return $"{hit(ConvergenceCore(rank, 0))} solo damage · follows selected enemy";
                case ImpactStyle.Horizon: return $"{hit(HorizonImpact)} impact damage · up to {hit(HorizonFinisher)} collapse damage";
                case ImpactStyle.Dominion:
                    return $"{hit(DominionFocus(rank))} center damage · {hit(DominionFringe)} outer damage per enemy";
                default: return $"{hit(PhoenixImpact)} homing impact damage · {hit(PhoenixTrail)} trail damage";
            }
        }

        private static string DescribeImpact(ImpactStyle style, int rank, int damage, Func<int, int> hit = null, int? phoenixBurn = null)
        {
            int Points(int percent) => hit?.Invoke(percent) ?? Pct(damage, percent);
            switch (style)
            {
                case ImpactStyle.Convergence:
                    string cluster = $"If other engaged enemies are within {ConvergenceRadius(rank):0.##}m at impact, the primary takes {Points(ConvergenceCore(rank, 1))} and up to {ConvergenceExtras(rank)} other enemies take {Points(ConvergenceSplash(rank))} each.";
                    if (rank >= 10)
                        cluster += $" With two satellites the central hit rises to {Points(ConvergenceCore(rank, 2))}, or {Points(ConvergenceCore(rank, 3))} with three.";
                    return $"Bind stars to the selected enemy for {ConvergenceDelay:0.0}s. The impact follows that enemy while it is visible and within range. A lone enemy takes {Points(ConvergenceCore(rank, 0))} magic damage. {cluster}"
                        + " Start Starlight Arrow on the bound enemy to trigger its pin and bonus mana drain."
                        + (rank >= 2 ? $" Damage slows susceptible targets by {ConvergenceSlow}% for {ConvergenceSlowDuration:0}s." : "")
                        + (rank >= 6 ? $" Damaging at least two satellites refunds {ConvergenceManaRefund}% of the mana you spent." : "");
                case ImpactStyle.Horizon:
                    return $"A meteor strikes after 1 second for {Points(HorizonImpact)} Void damage to its main target and {Points(HorizonOuterImpact)} to up to two others within {HorizonRadius:0}m. Two seconds later, the most wounded surviving enemy hit by the meteor takes a {Points(HorizonCollapse)}-damage Void collapse, or {Points(HorizonFinisher)} if at or below {HorizonFinisherThreshold(rank)}% health. It can follow that enemy outside the crater while they remain visible and within 18m.";
                case ImpactStyle.Dominion:
                    return $"Fix the impact point at the target position when casting completes. After 1.15s, one enemy in the {DominionCoreRadius:0.##}m center takes {Points(DominionFocus(rank))} magic damage. The selected enemy has priority in the center. If they move out, the nearest engaged enemy in the center can take the hit. Up to {DominionOuterTargets} other enemies within {DominionRadius:0.##}m each take {Points(DominionFringe)} magic damage.";
                default:
                    string burn = phoenixBurn.HasValue ? $"{phoenixBurn.Value} elemental damage each" : "elemental damage";
                    return $"Launch a phoenix that locks onto the selected enemy and follows them. It hits for {Points(PhoenixImpact)} elemental damage if they remain within range and line of sight. The trail can hit the primary target once for {Points(PhoenixTrail)}. Up to {PhoenixExtras(rank)} other enemies take {Points(PhoenixTrail)} from the trail or {Points(PhoenixFlare)} from the impact flare, once each. Ignited enemies take two burn ticks for {burn}. Burn ticks earn spell XP and benefit from mastery and fusion.";
            }
        }

        private void ReleaseImpact(Stats player, ImpactStyle style, Character selected, int rank, int damage, GameData.DamageType element, int manaSpent)
        {
            var caster = player.Myself;
            if (style == ImpactStyle.Phoenix)
            {
                ReleasePhoenix(player, selected, caster.transform.position, rank, damage, element);
                return;
            }
            if (style == ImpactStyle.Convergence)
            {
                ReleaseConvergence(player, selected, rank, damage, manaSpent);
                return;
            }
            if (style == ImpactStyle.Dominion)
            {
                ReleaseDominion(player, selected, rank);
                return;
            }

            var center = selected.transform.position;
            const float radius = HorizonRadius;
            const float flight = 1f;
            const KeystoneAreaEffect.Form form = KeystoneAreaEffect.Form.Eclipse;
            var tint = new Color(.49f, .29f, .80f);
            KeystoneVisuals.FallingStar(center, tint, flight);
            KeystoneAreaEffect.Spawn(center, radius, flight, form, tint, pulse: false);
            Schedule(player, flight, () =>
            {
                if (!NearField(caster, center)) return;
                KeystoneVisuals.StarImpact(center, tint, radius);
                KeystoneAreaEffect.Spawn(center, radius, 1.15f, form, tint);
                PlayKeystoneAccent(Technique.Comet, center, gain: .8f);
                var candidates = EnemiesNear(caster, center, radius).ToArray();
                var first = candidates.Contains(selected) ? selected : candidates.FirstOrDefault();
                if (first == null) return;
                var marked = new List<Character>(3);
                foreach (var enemy in candidates.Where(candidate => candidate != first).Take(2).Prepend(first))
                {
                    if (Hit(caster, enemy, Pct(damage, enemy == first ? HorizonImpact : HorizonOuterImpact), canOpen: true,
                        type: GameData.DamageType.Void, spellName: HorizonImpactName) <= 0
                        || !enemy.Alive) continue;
                    marked.Add(enemy);
                    KeystoneVisuals.Ring(enemy.transform.position, .8f, tint);
                }
                if (marked.Count == 0) return;

                float HealthFraction(Character target) => target.MyStats.CurrentHP / (float)Mathf.Max(1, target.MyStats.CurrentMaxHP);
                Schedule(player, HorizonCollapseDelay, () =>
                {
                    if (!caster.Alive) return;
                    var target = marked.Where(enemy => Engaged(enemy, caster) && !enemy.Invulnerable
                        && Near(enemy, caster, KeystoneEffectReach(caster)) && Visible(enemy)).OrderBy(HealthFraction).FirstOrDefault();
                    if (target == null) return;
                    var site = target.transform.position;
                    int power = HealthFraction(target) <= HorizonFinisherThreshold(rank) / 100f ? HorizonFinisher : HorizonCollapse;
                    KeystoneVisuals.Bolt(center + Vector3.up, Elevated(target), tint, .09f);
                    KeystoneVisuals.StarImpact(site, tint, 1.9f);
                    PlayKeystoneAccent(Technique.Comet, site, gain: .6f);
                    Hit(caster, target, Pct(damage, power), type: GameData.DamageType.Void, spellName: HorizonCollapseName);
                });
            });
        }

        private void ReleaseDominion(Stats player, Character selected, int rank)
        {
            const float delay = 1.15f;
            var caster = player.Myself;
            var center = selected.transform.position;
            KeystoneVisuals.GatherDominion(center, DominionCoreRadius, DominionRadius, delay);
            Schedule(player, delay, () =>
            {
                if (!NearField(caster, center)) return;
                KeystoneVisuals.BurstDominion(center, DominionCoreRadius, DominionRadius);
                PlayKeystoneAccent(Technique.Comet, center, gain: 1f);
                var candidates = EnemiesNear(caster, center, DominionRadius).ToArray();
                var focus = candidates.Where(enemy => (enemy.transform.position - center).sqrMagnitude <= DominionCoreRadius * DominionCoreRadius
                        && (enemy == selected || Engaged(enemy, caster)))
                    .OrderByDescending(enemy => enemy == selected).FirstOrDefault();
                if (focus != null)
                    Hit(caster, focus, DominionFocus(rank), canOpen: focus == selected,
                        type: GameData.DamageType.Magic, spellName: "Celestial Dominion center");
                foreach (var other in candidates.Where(enemy => enemy != focus).Take(DominionOuterTargets))
                    Hit(caster, other, DominionFringe, canOpen: true,
                        type: GameData.DamageType.Magic, spellName: "Celestial Dominion outer burst");
            });
        }

        private void ReleaseConvergence(Stats player, Character selected, int rank, int damage, int manaSpent)
        {
            var caster = player.Myself;
            var tint = new Color(.55f, .76f, 1f);
            float radius = ConvergenceRadius(rank);
            MarkEnemyDebuff(selected, EnemyDebuff.ConvergenceBind, ConvergenceDelay, "Grand Convergence", announce: false);
            KeystoneVisuals.ConvergingStars(selected.transform, tint, radius, ConvergenceDelay);
            Schedule(player, ConvergenceDelay, () =>
            {
                if (!caster.Alive || !CanOpenAgainst(selected, caster) || selected.Invulnerable || !Near(caster, selected, KeystoneEffectReach(caster))
                    || !Visible(selected)) return;
                var point = selected.transform.position;
                var cluster = EnemiesNear(caster, point, radius)
                    .Where(enemy => enemy != selected && Engaged(enemy, caster) && !enemy.Invulnerable && Visible(enemy))
                    .OrderBy(enemy => (enemy.transform.position - point).sqrMagnitude)
                    .Take(ConvergenceExtras(rank)).ToArray();
                KeystoneAreaEffect.Spawn(point, radius, 1.15f, KeystoneAreaEffect.Form.Convergence, tint);
                KeystoneVisuals.ConstellationPulse(point);
                PlayKeystoneAccent(Technique.Comet, point, gain: .72f);
                int central = Hit(caster, selected, Pct(damage, ConvergenceCore(rank, cluster.Length)),
                    canOpen: true, type: GameData.DamageType.Magic);
                if (rank >= 2 && central > 0 && selected.Alive) ApplyShortSlow(selected, ConvergenceSlow, ConvergenceSlowDuration);
                int landed = 0;
                foreach (var other in cluster)
                {
                    KeystoneVisuals.Bolt(point + Vector3.up, Elevated(other), tint, .065f);
                    if (Hit(caster, other, Pct(damage, ConvergenceSplash(rank)), type: GameData.DamageType.Magic) <= 0) continue;
                    landed++;
                    if (rank >= 2 && other.Alive) ApplyShortSlow(other, ConvergenceSlow, ConvergenceSlowDuration);
                }
                if (rank >= 6 && landed >= 2) RestoreMana(player, manaSpent * ConvergenceManaRefund / 100, "Grand Convergence");
            });
        }

        private void ReleasePhoenix(Stats player, Character selected, Vector3 start, int rank, int damage,
            GameData.DamageType element)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Ash");
            var charge = AvailableFlameCrown(caster);
            object source = charge == null ? null : new object();
            if (charge != null) ReserveFlameCrown(charge, source);
            var flight = new PhoenixTrajectory(start, selected);
            KeystoneAreaEffect.LaunchPhoenix(flight, tint);
            float widthSquared = PhoenixWidth(rank) * PhoenixWidth(rank);
            int primaryTrailDamage = 0;
            bool primaryTrailAttempted = false;

            bool TargetAvailable() => caster.Alive && CanOpenAgainst(selected, caster) && !selected.Invulnerable
                && Near(selected, caster, KeystoneEffectReach(caster)) && Visible(selected);

            void HitPrimaryTrail()
            {
                if (primaryTrailAttempted || !TargetAvailable()
                    || flight.FirstContact(selected.transform.position, widthSquared) < 0) return;
                primaryTrailAttempted = true;
                primaryTrailDamage = Hit(caster, selected, Pct(damage, PhoenixTrail), canOpen: true,
                    type: element, spellName: "Phoenix Flame trail");
            }

            for (int step = 1; step < PhoenixTrailSamples; step++)
                Schedule(player, PhoenixTrajectory.Duration * step / PhoenixTrailSamples, () =>
                {
                    flight.Advance();
                    HitPrimaryTrail();
                });

            Schedule(player, PhoenixTrajectory.Duration, () =>
            {
                try
                {
                    if (!TargetAvailable()) return;
                    var center = flight.Advance();
                    KeystoneAreaEffect.Spawn(center, PhoenixFlareRadius, 1.15f, KeystoneAreaEffect.Form.PhoenixAsh, tint);
                    KeystoneImpactLight.At(center, tint, PhoenixFlareRadius);
                    PlayKeystoneAccent(Technique.Ash, center, gain: .8f);
                    int impact = Hit(caster, selected, Pct(damage, PhoenixImpact), canOpen: true,
                        type: element, spellName: "Phoenix Flame impact");
                    HitPrimaryTrail();

                    SpendFlameCrown(charge, source, selected, impact > 0 ? impact : primaryTrailDamage);
                    var candidates = EnemiesNear(caster, caster.transform.position, KeystoneEffectReach(caster))
                        .Where(enemy => enemy != selected)
                        .Select(enemy => (Enemy: enemy,
                            Contact: flight.FirstContact(enemy.transform.position, widthSquared),
                            ImpactDistance: (enemy.transform.position - center).sqrMagnitude))
                        .Where(entry => entry.Contact >= 0 || entry.ImpactDistance <= PhoenixFlareRadius * PhoenixFlareRadius)
                        .OrderBy(entry => entry.Contact < 0)
                        .ThenBy(entry => entry.Contact >= 0 ? entry.Contact : entry.ImpactDistance)
                        .Take(PhoenixExtras(rank));
                    foreach (var other in candidates)
                    {
                        bool trail = other.Contact >= 0;
                        int dealt = Hit(caster, other.Enemy, Pct(damage, trail ? PhoenixTrail : PhoenixFlare), canOpen: true,
                            type: element, spellName: trail ? "Phoenix Flame trail" : "Phoenix Flame flare");
                        SpendFlameCrown(charge, source, other.Enemy, dealt);
                    }
                }
                finally
                {
                    if (charge != null && ReferenceEquals(flameCrown, charge) && ReferenceEquals(charge.Source, source))
                        charge.Source = null;
                }
            });
        }

    }
}
