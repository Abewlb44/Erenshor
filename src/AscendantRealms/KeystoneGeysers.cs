using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int MoonwellBranch = 4;
        private const int GlacialBranch = 12;
        private const int StonebreakBranch = 14;
        private const float GeyserRadius = 3.75f;
        private const float GeyserDelay = .5f;
        private const float StonebreakKnockup = 1f;
        private const int GlacialImpactPower = 65;
        private const int StonebreakImpactPower = 180;
        private const int MoonwellImpactPower = 132;
        private const int MoonwellMilestoneImpactPower = 5;
        private const float MoonwellRadius = 5f;
        private const float MoonwellCheckInterval = .5f;
        private const int MoonwellManaThreshold = 70;
        private const int MoonwellArmorCrack = 5;
        private const float MoonwellArmorCrackDuration = 6f;
        private (Character Caster, Vector3 Center, float End, int Slow, HashSet<Stats> Exposed) glacialField;
        private Stats stonebreakPierceTarget;
        private (Stats Caster, float End) stonebreakMomentum;
        private const int StonebreakMomentumBonus = 10;
        private const int StonebreakMomentumDuration = 8;

        private static bool IsStonebreak(int branch, int node) => (branch, node) == (StonebreakBranch, 19);
        private static int GeyserImpactPower(int branch, int rank) => branch == MoonwellBranch
            ? MoonwellImpactPower + MoonwellMilestoneImpactPower * (rank / 2)
            : branch == GlacialBranch ? GlacialImpactPower : StonebreakImpactPower;
        private static bool IsMoonwellGeyser(int branch, int node) => (branch, node) == (MoonwellBranch, 19);
        private static int MoonwellTargets(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : 1;
        private static int GlacialTargets(int rank) => rank >= 8 ? 3 : 2;
        private static int MoonwellManaPercent(int rank) => rank >= 10 ? 20 : rank >= 6 ? 16 : rank >= 2 ? 14 : 12;
        private static int MoonwellPoolDuration(int rank) => rank >= 6 ? 7 : 5;
        private static int MoonwellAllyClaims(int rank) => rank >= 6 ? 2 : 1;
        private static int GlacialSlow(int rank) => rank >= 8 ? 18 : rank >= 5 ? 15 : 12;
        private static int GlacialDuration(int rank) => rank >= 8 ? 5 : 4;
        private static int StonebreakCrack(int rank) => rank >= 8 ? 23 : rank >= 2 ? 17 : 13;
        private static int StonebreakDuration(int rank) => rank >= 6 ? 8 : rank >= 2 ? 6 : 5;
        private static int StonebreakFracturedBonus(int rank) => rank >= 8 ? 20 : rank >= 4 ? 15 : 0;

        private int StonebreakImpactAgainst(int amount, Character target, int rank) =>
            ArmorCrackPercent(target?.MyStats) > 0 ? Scale(amount, StonebreakFracturedBonus(rank)) : amount;

        internal static int StonebreakPhysicalBonus(Stats player) =>
            active != null && active.stonebreakMomentum.Caster == player && active.stonebreakMomentum.End > Time.time
                ? StrengthenBuff(StonebreakMomentumBonus) : 0;

        private static string GeyserTitle(int branch) => branch == MoonwellBranch ? "Mana recovery pool"
            : branch == GlacialBranch ? "Anti-caster field" : "Single-target armor breach";

        private static string GeyserHeadline(int branch, int hit, int rank)
        {
            return branch == StonebreakBranch ? $"{hit} physical damage · armor breach"
                : branch == GlacialBranch ? $"{hit} area damage · slows new casts"
                : $"{hit} water damage · {MoonwellManaPercent(rank)}% mana pool";
        }

        private static string DescribeGeyser(int branch, int damage, int rank, int? liveHit = null)
        {
            int hit = liveHit ?? TechniqueDamage(damage, GeyserImpactPower(branch, rank), rank);
            if (branch == StonebreakBranch)
                return $"After half a second, follow the selected enemy and strike them for {hit} direct physical damage that bypasses armor. The impact knocks a susceptible enemy up for {StonebreakKnockup:0}s and reduces the survivor’s armor by {StonebreakCrack(rank)}% for {StonebreakDuration(rank)}s."
                    + (rank >= 4 ? $" It deals {StonebreakFracturedBonus(rank)}% more damage to an enemy that already has reduced armor, including from Mountain Heart." : "")
                    + (rank >= 10 ? $" Landing a hit grants +{StrengthenBuff(StonebreakMomentumBonus)}% physical damage for {ExtendBuff(StonebreakMomentumDuration):0.#}s." : "");
            if (branch == GlacialBranch)
                return $"After half a second, erupt for {hit} elemental damage to up to {GlacialTargets(rank)} enemies within {GeyserRadius:0.00}m. The icy field lasts {GlacialDuration(rank)}s. New casts started inside by enemies damaged by the eruption take {GlacialSlow(rank)}% longer. Leaving the field restores normal timing for their next cast.";
            string targets = MoonwellTargets(rank) == 1 ? "one enemy" : $"up to {MoonwellTargets(rank)} enemies";
            string recipients = MoonwellAllyClaims(rank) == 1 ? "one other ally" : $"up to {MoonwellAllyClaims(rank)} other allies";
            return $"Erupts after half a second for {hit} water damage per enemy, hitting {targets} within {MoonwellRadius:0}m. "
                + (rank >= 10 ? $"Reduces the armor of enemies hit by {MoonwellArmorCrack}% for {MoonwellArmorCrackDuration:0}s. " : "")
                + $"Leaves a {MoonwellPoolDuration(rank)}s pool that restores {MoonwellManaPercent(rank)}% of maximum mana once each to {recipients} inside, prioritizing the lowest mana percentage. Only allies below {MoonwellManaThreshold}% mana qualify."
                + $" If the eruption deals damage, you can separately reclaim up to the mana spent on the cast when below {MoonwellManaThreshold}% mana, even outside the pool.";
        }

        private int GlacialCastSlow(Stats target)
        {
            var field = glacialField;
            return target != null && field.End > Time.time && field.Exposed.Contains(target)
                && NearField(field.Caster, field.Center) && Engaged(target.Myself, field.Caster)
                && (target.transform.position - field.Center).sqrMagnitude <= GeyserRadius * GeyserRadius ? field.Slow : 0;
        }

        private void EruptGeyser(Stats player, int branch, int rank, int manaSpent, Character enemy, int damage)
        {
            var caster = player.Myself;
            var center = enemy.transform.position;
            int hit = TechniqueDamage(damage, GeyserImpactPower(branch, rank), rank);
            if (branch == StonebreakBranch)
            {
                var earth = KeystoneVisuals.ColorFor("Quake");
                KeystoneVisuals.Ring(center, 1.0f, earth);
                Schedule(player, GeyserDelay, () =>
                {
                    if (!caster.Alive || !CanOpenAgainst(enemy, caster) || enemy.Invulnerable || !Near(caster, enemy, KeystoneEffectReach(caster)) || !Visible(enemy))
                        return;
                    var site = enemy.transform.position;
                    KeystoneAreaEffect.Spawn(site, 1.9f, 1.3f, KeystoneAreaEffect.Form.StoneGeyser, earth);
                    KeystoneVisuals.GroundPulse(site, earth, 1.85f, KeystoneParticles.Motion.Dust);
                    PlayKeystoneAccent(Technique.Quake, site);
                    if (Hit(caster, enemy, hit, canOpen: true, type: GameData.DamageType.Physical, pierceArmor: true) <= 0) return;
                    if (rank >= 10)
                    {
                        float duration = ExtendBuff(StonebreakMomentumDuration);
                        stonebreakMomentum = (player, Time.time + duration);
                        ReportSpellResult("Stonebreak Geyser", $"grants {StrengthenBuff(StonebreakMomentumBonus)}% physical damage for {duration:0.#}s.");
                    }
                    if (!enemy.Alive) return;
                    ArmorCrack(enemy, StonebreakCrack(rank), StonebreakDuration(rank));
                    if (enemy.BossXp < 1f && Stun(caster, enemy, StonebreakKnockup, showMarker: false))
                    {
                        enemy.MyNPC.ApplyForce(Vector3.up * 27f);
                        MarkEnemyDebuff(enemy, EnemyDebuff.Airborne, StonebreakKnockup);
                    }
                    KeystoneVisuals.Ring(site, .82f, earth);
                });
                return;
            }

            bool moonwell = branch == MoonwellBranch;
            float radius = moonwell ? MoonwellRadius : GeyserRadius;
            var form = moonwell ? KeystoneAreaEffect.Form.MoonGeyser : KeystoneAreaEffect.Form.IceGeyser;
            var tint = moonwell ? KeystoneVisuals.ColorFor("Geyser") : new Color(.26f, .67f, .96f);
            KeystoneAreaEffect.Spawn(center, radius, .55f, form, pulse: false, tint: tint);
            Schedule(player, GeyserDelay, () =>
            {
                if (!NearField(caster, center)) return;
                KeystoneAreaEffect.Spawn(center, radius, 1.55f, form, tint);
                if (moonwell)
                {
                    KeystoneVisuals.WaterEruption(center, tint);
                    PlayKeystoneAccent(Technique.Geyser, center);
                    bool landed = false;
                    AreaHit(caster, center, radius, MoonwellTargets(rank), hit, GameData.DamageType.Elemental, enemy,
                        afterHit: target =>
                        {
                            landed = true;
                            if (rank >= 10) ArmorCrack(target, MoonwellArmorCrack, MoonwellArmorCrackDuration);
                        });
                    OpenMoonwellPool(player, center, rank, landed ? manaSpent : 0, tint);
                    return;
                }

                KeystoneSpellEffects.Spray(center, Vector3.up, tint, 38, .72f, .72f, 6.1f, .22f, gravity: .55f);
                KeystoneImpactLight.At(center, tint, 2.5f);
                var exposed = new HashSet<Stats>();
                var targets = EnemiesNear(caster, center, GeyserRadius).OrderByDescending(target => target == enemy)
                    .Take(GlacialTargets(rank)).ToArray();
                foreach (var target in targets)
                    if (Hit(caster, target, hit, canOpen: true, type: GameData.DamageType.Elemental) > 0 && target.Alive)
                        exposed.Add(target.MyStats);
                int duration = GlacialDuration(rank);
                glacialField = (caster, center, Time.time + duration, GlacialSlow(rank), exposed);
                foreach (var target in exposed)
                    ReportSpellResult("Glacial Geyser", $"slows {target.MyName}'s casts by {GlacialSlow(rank)}% while they stay in the field.");
                KeystoneAreaEffect.Spawn(center, GeyserRadius, duration, KeystoneAreaEffect.Form.IceGeyser, tint, pulse: false);
            });
        }

        private void OpenMoonwellPool(Stats player, Vector3 center, int rank, int manaSpent, Color tint)
        {
            int duration = MoonwellPoolDuration(rank);
            float expires = Time.time + duration;
            KeystoneAreaEffect.Spawn(center, MoonwellRadius, duration, KeystoneAreaEffect.Form.Moon, tint, pulse: false);
            bool casterClaimed = manaSpent <= 0;
            var alliesClaimed = new HashSet<Character>();
            int allyLimit = MoonwellAllyClaims(rank);
            int percent = MoonwellManaPercent(rank);
            void OfferMana()
            {
                if (Time.time >= expires || !NearField(player.Myself, center)) return;
                var caster = player.Myself;
                int casterMax = player.GetCurrentMaxMana();
                if (!casterClaimed && MoonwellNeedsMana(player, casterMax))
                {
                    casterClaimed = RestoreMana(player, Math.Min(manaSpent, Pct(casterMax, percent)), "Moonwell Geyser") > 0;
                    if (casterClaimed) KeystoneVisuals.Ring(caster.transform.position, .9f, tint);
                }
                if (alliesClaimed.Count >= allyLimit) return;
                var recipients = Allies(caster).Distinct()
                    .Where(ally => ally != caster && !alliesClaimed.Contains(ally) && Friendly(ally, caster)
                        && (ally.transform.position - center).sqrMagnitude <= MoonwellRadius * MoonwellRadius)
                    .Select(ally => (Ally: ally, Max: ally.MyStats.GetCurrentMaxMana()))
                    .Where(entry => MoonwellNeedsMana(entry.Ally.MyStats, entry.Max))
                    .OrderBy(entry => entry.Ally.MyStats.CurrentMana / (float)entry.Max)
                    .Take(allyLimit - alliesClaimed.Count).ToArray();
                foreach (var recipient in recipients)
                {
                    if (RestoreMana(recipient.Ally.MyStats, Pct(recipient.Max, percent), "Moonwell Geyser") <= 0) continue;
                    alliesClaimed.Add(recipient.Ally);
                    KeystoneVisuals.Ring(recipient.Ally.transform.position, .9f, tint);
                }
            }
            OfferMana();
            for (float delay = MoonwellCheckInterval; delay < duration && (!casterClaimed || alliesClaimed.Count < allyLimit); delay += MoonwellCheckInterval)
                Schedule(player, delay, OfferMana);
        }

        private static bool MoonwellNeedsMana(Stats stats, int maximum) =>
            maximum > 0 && stats.CurrentMana < maximum * (MoonwellManaThreshold / 100f);
    }
}
