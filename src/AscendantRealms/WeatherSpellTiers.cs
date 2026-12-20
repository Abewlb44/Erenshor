using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string InvokeStormId = "5279617", DissipateStormId = "1776360", LightningId = "55369075";
        private const float StormRadius = 4f;
        private (Stats Player, Spell Source, int Scene, float Expires, int Damage) stormLightning;

        internal static bool IsWeatherTierSpell(Spell spell) =>
            spell != null && (spell.Id == InvokeStormId || spell.Id == DissipateStormId);

        // This runs only after the native weather action resolves, after the game's normal cast checks.
        private static void AfterNativeWeatherSpell()
        {
            var game = active;
            var frame = game?.resolver;
            if (frame == null || !frame.IsPlayerCast || !frame.UsesMana || frame.ItemProc || frame.IsResonance
                || !IsWeatherTierSpell(frame.Spell) || frame.Caster != GameData.PlayerStats?.Myself
                || GameData.Zoning
                || !HasSpellTierNode(frame.Spell)) return;

            var player = frame.Caster.MyStats;
            int rank = game.Rank(SpellKey(frame.Spell));
            if (rank < 2) return;
            var target = GameData.PlayerControl?.CurrentTarget;
            if (!Near(target, frame.Caster, 22f) || !Visible(target) || !CanOpenAgainst(target, frame.Caster)) target = null;
            if (frame.Spell.Id == InvokeStormId)
                game.InvokeStormTier(player, frame.Spell, target, rank);
            else
                game.DissipateStormTier(player, frame.Spell, target, rank);
        }

        private void InvokeStormTier(Stats player, Spell spell, Character target, int rank)
        {
            var caster = player.Myself;
            Vector3 site = target != null ? target.transform.position : caster.transform.position;
            int damage = StormPerkDamage(player, spell, rank);
            KeystoneVisuals.GroundPulse(site, KeystoneVisuals.ColorFor("Thunder"), StormRadius, KeystoneParticles.Motion.Stars);
            if (target != null) StormPerkImpact(caster, target, spell, damage, "first strike", canOpen: true);
            if (rank < 4) return;

            ScheduleTier(player, spell, 3f, () =>
            {
                KeystoneVisuals.GroundPulse(site, KeystoneVisuals.ColorFor("Thunder"), StormRadius, KeystoneParticles.Motion.Stars);
                var nearby = TierEnemies(caster, site, null, rank >= 6 ? 4 : 1, StormRadius);
                var primary = nearby.Contains(target) ? target : nearby.FirstOrDefault();
                if (primary != null)
                {
                    StormPerkImpact(caster, primary, spell, damage, "final strike");
                    var others = nearby.Where(enemy => enemy != primary).ToArray();
                    foreach (var enemy in others)
                        StormPerkImpact(caster, enemy, spell, Mathf.Max(1, damage / (2 * others.Length)), "shared strike");
                    return;
                }

                if (rank < 8) return;
                bool bossFight = TierEnemies(caster, caster.transform.position, null, int.MaxValue, 22f)
                    .Any(enemy => enemy.BossXp >= 1f);
                if (rank >= 10 && bossFight)
                    stormLightning = (player, spell, player.gameObject.scene.handle, Time.time + 15f, damage);
                else
                    RestoreMana(player, Mathf.Max(1, spell.ManaCost / 10), spell.SpellName);
            });
        }

        private void DissipateStormTier(Stats player, Spell spell, Character target, int rank)
        {
            var caster = player.Myself;
            Vector3 site = target != null ? target.transform.position : caster.transform.position;
            KeystoneVisuals.GroundPulse(site, KeystoneVisuals.ColorFor("Frost"), StormRadius, KeystoneParticles.Motion.Ice);
            if (rank < 4) return;

            var slowed = new HashSet<Character>();
            var warded = new HashSet<Character>();
            bool primaryStayed = target != null;
            float previousDistance = 0f;
            for (int step = 1; step <= 16; step++)
            {
                bool final = step == 16;
                ScheduleTier(player, spell, step * .25f, () =>
                {
                    primaryStayed &= target != null && target.Alive
                        && (target.transform.position - site).sqrMagnitude <= StormRadius * StormRadius;
                    foreach (var enemy in TierEnemies(caster, site, null, int.MaxValue, StormRadius))
                    {
                        if (enemy == target && rank >= 6 && slowed.Count == 0 && !final)
                        {
                            float distance = (enemy.transform.position - site).sqrMagnitude;
                            if (previousDistance == 0f)
                            {
                                previousDistance = Mathf.Max(.001f, distance);
                                continue;
                            }
                            if (slowed.Add(enemy)) ApplyShortSlow(enemy, distance > previousDistance + .04f ? 18f : 10f, 3f);
                        }
                        else if (slowed.Add(enemy)) ApplyShortSlow(enemy, 10f, 3f);
                    }
                    if (rank >= 8)
                        foreach (var ally in Allies(caster).Distinct())
                            if (ally != null && ally.Alive && (ally.transform.position - site).sqrMagnitude <= StormRadius * StormRadius
                                && warded.Add(ally))
                            {
                                GrantTierWard(ally, 3, 4f);
                                GrantRankResists(ally, 0, 8, 0, 4f, spell.SpellName);
                            }
                    if (final && rank >= 10 && primaryStayed && Engaged(target, caster))
                        StormPerkImpact(caster, target, spell, StormPerkDamage(player, spell, rank) / 2, "frost pulse");
                });
            }
        }

        private static AtlasTextSection WeatherTierText(Spell spell, Stats player, int rank, bool nodeOwned)
        {
            string DamageAt(int milestone) => player == null ? "level-scaled" :
                StormPerkDamage(player, spell, Mathf.Max(rank, milestone)).ToString();
            string[] milestones = spell.Id == InvokeStormId ? new[]
            {
                $"Strike a selected enemy for {DamageAt(2)} base elemental damage and mark its location.",
                "After 3s, strike at the marked location even if the original target moved away.",
                "Up to three additional engaged enemies share half the final strike's damage.",
                $"Restore {spell.ManaCost / 10} mana if the marked location is empty when the storm ends.",
                "If the marked location is empty during a boss fight, charge your next landed Lightning for 15s instead."
            } : new[]
            {
                "Leave a 4m frost patch for 4s at the target, or at your feet without an engaged target.",
                "Engaged enemies in the patch are slowed by 10% for 3s, once each.",
                "The first slow can reach 18% if the primary target is moving away.",
                "Allies in the patch gain a 3% max HP ward and +8 elemental resistance for 4s, once each.",
                "Deal a final elemental pulse for half frost perk damage if the primary target stayed in the patch."
            };
            return KeystoneMilestoneRows(milestones, rank, nodeOwned);
        }

        private static int StormPerkDamage(Stats player, Spell spell, int rank) =>
            Mathf.RoundToInt((10 + 3 * player.Level) * (1f + SpellLineProgression.DamagePercent(spell, rank) / 100f));

        private void StormPerkImpact(Character caster, Character target, Spell spell, int damage, string label, bool canOpen = false)
        {
            if (target == null) return;
            Hit(caster, target, damage, canOpen: canOpen, type: GameData.DamageType.Elemental, spellName: spell.SpellName + " " + label);
        }

        private void ConsumeStormLightning(ResolveFrame frame, SpellEvent result)
        {
            var charge = stormLightning;
            var player = frame.Caster.MyStats;
            if (charge.Player != player || charge.Scene != player.gameObject.scene.handle || charge.Expires <= Time.time
                || frame.Spell.Id != LightningId || result == null || result.Healing || result.Amount <= 0
                || !OwnTierSource(charge.Source)) return;
            stormLightning = default;
            StormPerkImpact(frame.Caster, result.Target.Myself, charge.Source, charge.Damage, "charged Lightning");
        }
    }
}
