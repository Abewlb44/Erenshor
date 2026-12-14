using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum FireStyle { None, Solar, Crown }

        private sealed class FlameCrownCharge
        {
            internal readonly Character Caster, MarkedEnemy;
            internal readonly int Percent, Cap, Rank;
            internal object Source;

            internal FlameCrownCharge(Character caster, Character markedEnemy, int percent, int cap, int rank)
            {
                Caster = caster;
                MarkedEnemy = markedEnemy;
                Percent = percent;
                Cap = cap;
                Rank = rank;
            }
        }

        private const float SolarRadius = 4.5f;
        private const int SolarTargets = 3;
        private const int CrownImpact = 54;
        private const int CrownCap = 30;
        private FlameCrownCharge flameCrown;
        private readonly ConditionalWeakTable<StatusEffect, ResolveFrame> crownTicks =
            new ConditionalWeakTable<StatusEffect, ResolveFrame>();

        private static FireStyle KeystoneFireStyle(int branch, int node)
        {
            if (branch != 5) return FireStyle.None;
            return node == 18 ? FireStyle.Solar : FireStyle.Crown;
        }

        private static float FireKeystoneDamageMultiplier(int branch, int node) =>
            KeystoneFireStyle(branch, node) != FireStyle.None || KeystoneImpactStyle(branch, node) == ImpactStyle.Phoenix ? 2f : 1f;

        private const int SolarEmber = 22;
        private static int SolarFlare(int rank) => rank >= 8 ? 48 : rank >= 5 ? 45 : 42;
        private static int CrownBonus(int rank) => rank >= 8 ? 30 : rank >= 4 ? 25 : 20;
        private static int CrownWindow(int rank) => rank >= 8 ? 10 : rank >= 4 ? 9 : 8;

        private static string FireHeadline(FireStyle style, Func<int, int> hit, Func<int, int> tick, int rank) => style == FireStyle.Solar
            ? $"{tick(SolarEmber)} fire damage per pulse · {hit(SolarFlare(rank))} final flare"
            : $"{hit(CrownImpact)} fire damage · primes one follow-up flare";

        private static string DescribeFire(FireStyle style, int rank, (int Direct, int Periodic) power,
            Func<int, int> hit, Func<int, int> tick)
        {
            hit ??= percent => Pct(power.Direct, percent);
            tick ??= percent => Pct(power.Periodic, percent);
            if (style == FireStyle.Solar)
                return $"Place a fixed {SolarRadius:0.0}m ember field. Three pulses each deal {tick(SolarEmber)} fire damage to up to {SolarTargets} enemies. At 5.15s, one enemy that was hit by the first pulse and stayed in the field takes a {hit(SolarFlare(rank))}-damage flare.";
            return $"Strike one enemy for {hit(CrownImpact)} fire damage and prime one flare for {CrownWindow(rank)}s. The flare deals {CrownBonus(rank) * NativeCrownFlareMultiplier():0.#}% of a native fire hit or {CrownBonus(rank)}% of an eligible keystone hit, capped at {Pct(power.Direct, CrownCap)}. The struck enemy displays the mark while the flare is armed. A newly applied burn can trigger the flare on one tick. Solar Ascendance and Phoenix Flame also qualify.";
        }

        private static float NativeCrownFlareMultiplier() => FireKeystoneDamageMultiplier(5, 19) * KeystoneDamageScale(5, 19) * ConstellationDamageMultiplier(5);

        private void ReleaseFire(Stats player, FireStyle style, Character enemy, int rank, int damage)
        {
            if (style == FireStyle.Solar)
            {
                OpenSolarAscendance(player, enemy, rank, damage);
                return;
            }

            var caster = player.Myself;
            KeystoneVisuals.FlameCrownBurst(enemy.transform);
            int dealt = Hit(caster, enemy, Pct(damage, CrownImpact), canOpen: true, type: GameData.DamageType.Elemental);
            int cap = Pct(EffectiveKeystoneDamage(5, 19, player, rank).Direct, CrownCap);
            ClearFlameCrownMark();
            var markedEnemy = dealt > 0 && enemy.Alive && enemy.MyStats.CurrentHP > 0 ? enemy : null;
            int window = CrownWindow(rank);
            flameCrown = new FlameCrownCharge(caster, markedEnemy, CrownBonus(rank), cap, rank);
            if (markedEnemy != null) MarkEnemyDebuff(markedEnemy, EnemyDebuff.FlameCrown, window);
            Grant(caster, Boon.Sun, window);
        }

        private void ClearFlameCrownMark()
        {
            if (flameCrown?.MarkedEnemy != null) ClearEnemyDebuff(flameCrown.MarkedEnemy, EnemyDebuff.FlameCrown);
        }

        private static bool IsNativeFire(Spell spell)
        {
            if (!IsDamageSpell(spell) || IsNativeSummon(spell)) return false;
            int branch = SpellConstellations.For(spell).Branch;
            return IsFireElement(spell, branch) && !IsColdElement(spell, branch);
        }

        private FlameCrownCharge AvailableFlameCrown(Character caster)
        {
            var charge = flameCrown;
            return charge != null && charge.Source == null && charge.Caster == caster && HasBoon(caster, Boon.Sun) ? charge : null;
        }

        private bool ReserveFlameCrown(FlameCrownCharge charge, object source)
        {
            if (charge == null || !ReferenceEquals(flameCrown, charge) || !HasBoon(charge.Caster, Boon.Sun)
                || charge.Source != null && !ReferenceEquals(charge.Source, source)) return false;
            charge.Source = source;
            return true;
        }

        private void RememberFlameCrownTick(ResolveFrame frame, Stats recipient, StatusEffect effect)
        {
            crownTicks.Remove(effect);
            if (frame.FlameCrown == null || effect.Duration <= 0f || !CanOpenAgainst(recipient.Myself, frame.Caster)
                || !ReserveFlameCrown(frame.FlameCrown, frame)) return;
            crownTicks.Add(effect, frame);
        }

        private void QueueFlameCrownTick(StatusEffect status, Stats recipient, int amount)
        {
            if (!crownTicks.TryGetValue(status, out var frame)
                || !ReferenceEquals(frame.FlameCrown, flameCrown) || !HasBoon(frame.Caster, Boon.Sun)) return;
            int health = recipient.CurrentHP;
            if (amount >= health) return;
            Schedule(frame.Caster.MyStats, 0f, () =>
            {
                int lost = Math.Min(amount, health - recipient.CurrentHP);
                SpendFlameCrown(frame.FlameCrown, frame, recipient.Myself, lost);
            });
        }

        private void SpendFlameCrown(FlameCrownCharge charge, object source, Character target, int dealt)
        {
            if (charge == null || dealt <= 0 || !CanOpenAgainst(target, charge.Caster)
                || target.MyStats.CurrentHP <= 0 || !ReserveFlameCrown(charge, source)) return;
            // Keystone hits already carry the fire bonus; a native fire spell has not received it.
            float multiplier = source is ResolveFrame ? NativeCrownFlareMultiplier() : 1f;
            int bonus = Math.Min(Pct(Mathf.RoundToInt(dealt * multiplier), charge.Percent), charge.Cap);
            ClearFlameCrownMark();
            flameCrown = null;
            boons.Remove((charge.Caster, Boon.Sun));
            Schedule(charge.Caster.MyStats, 0f, () =>
            {
                if (!charge.Caster.Alive || !CanOpenAgainst(target, charge.Caster) || !Near(charge.Caster, target, KeystoneEffectReach(charge.Caster))
                    || !Visible(target)) return;
                KeystoneVisuals.FlameCrownBurst(target.transform, followUp: true);
                PlayKeystoneAccent(Technique.Sunburst, target.transform.position, gain: .85f);
                Hit(charge.Caster, target, bonus, canOpen: true, type: GameData.DamageType.Elemental, spellName: "Flame Crown flare",
                    masteryScaled: false);
            }, origin: (5, 19, charge.Rank));
        }

        private void OpenSolarAscendance(Stats player, Character selected, int rank, int damage)
        {
            var caster = player.Myself;
            var center = selected.transform.position;
            var tint = KeystoneVisuals.ColorFor("Ash");
            var residents = new HashSet<Character>();
            var charge = AvailableFlameCrown(caster);
            object source = charge == null ? null : new object();
            if (charge != null) ReserveFlameCrown(charge, source);
            KeystoneAreaEffect.Spawn(center, SolarRadius, 5.8f, KeystoneAreaEffect.Form.Ash, tint, pulse: false);

            bool InSolarField(Character enemy) => enemy != null && enemy.Alive
                && (enemy.transform.position - center).sqrMagnitude <= SolarRadius * SolarRadius;
            bool finished = false;
            void CheckSolarResidents()
            {
                if (finished || !NearField(caster, center)) return;
                residents.RemoveWhere(enemy => !InSolarField(enemy));
                if (residents.Count > 0) Schedule(player, .25f, CheckSolarResidents);
            }

            for (int wave = 0; wave < 3; wave++)
            {
                bool first = wave == 0;
                Schedule(player, .35f + wave * 1.6f, () =>
                {
                    if (!NearField(caster, center)) return;
                    KeystoneAreaEffect.Spawn(center, SolarRadius, 1f, KeystoneAreaEffect.Form.Ash, tint);
                    PlayKeystoneAccent(Technique.Ash, center, gain: .60f);
                    var targets = EnemiesNear(caster, center, SolarRadius).OrderByDescending(enemy => enemy == selected).Take(SolarTargets);
                    foreach (var target in targets.ToArray())
                    {
                        int dealt = Hit(caster, target, Pct(damage, SolarEmber), canOpen: true, type: GameData.DamageType.Elemental,
                            periodic: true);
                        if (first && dealt > 0 && target.Alive) residents.Add(target);
                        SpendFlameCrown(charge, source, target, dealt);
                    }
                    if (first) CheckSolarResidents();
                });
            }

            Schedule(player, 5.15f, () =>
            {
                finished = true;
                if (!NearField(caster, center)) return;
                var target = residents.Where(enemy => InSolarField(enemy) && Engaged(enemy, caster)
                    && Near(caster, enemy, KeystoneEffectReach(caster)) && Visible(enemy))
                    .OrderByDescending(enemy => enemy == selected)
                    .ThenBy(enemy => (enemy.transform.position - center).sqrMagnitude).FirstOrDefault();
                if (target == null) return;
                KeystoneVisuals.GroundPulse(target.transform.position, tint, 2.4f, KeystoneParticles.Motion.Embers);
                PlayKeystoneAccent(Technique.Sunburst, target.transform.position, gain: .7f);
                int dealt = Hit(caster, target, Pct(damage, SolarFlare(rank)), type: GameData.DamageType.Elemental,
                    spellName: "Solar Ascendance flare");
                SpendFlameCrown(charge, source, target, dealt);
            });
        }
    }
}
