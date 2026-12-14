using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum WoundStyle { None, Blight, Twin, Harvest, Pact }

        private static readonly AccessTools.FieldRef<Stats, float> NativeLifesteal =
            AccessTools.FieldRefAccess<Stats, float>("PercentLifesteal");
        private const float BlightInterval = 2f;
        private const int BlightWaves = 4;
        private const int BlightBurstRank = 10;
        private const float BlightBurstRadius = 7f;
        private const int BlightBurstTargets = 3;
        private readonly Dictionary<Character, BlightApplication> blightApplications = new Dictionary<Character, BlightApplication>();
        private bool blightBurstInProgress;

        private sealed class BlightApplication
        {
            internal Character Caster;
            internal int Rank;
            internal float Ends;
            internal long Damage;
            internal bool Armed, Rupturing, Finished, LethalPending, DeathQueued, BurstLethalPending;
        }
        private const float TwinMarkRange = 7f;
        private const int TwinImpact = 54;
        private const int TwinPrimary = 12;
        private const float TwinWindow = 8f;
        private const float TwinInterval = 1.25f;
        private const int HarvestImpact = 70;
        private const int HarvestBleed = 18;
        private const float HarvestLeechRange = 7f;
        private const int HarvestTickCap = 3;
        private const int HarvestPoolCap = 9;
        private const int PactHealCap = 7;
        private const int PactAllyCap = 9;
        private const int PactThreshold = 60;
        private const float PactWardDuration = 4f;
        private const float PactBurstRadius = 5f;
        private const int PactBurstTargets = 3;
        private const int PactBaseLifesteal = 15;
        private const int PactLifestealMilestone = 5;
        private const int PactDamagePerMastery = 3;
        private const int PactHealPerMastery = 1;
        private const string BloodPactKey = "ability_13_19";
        private int twinVenomCast;
        private TwinLink twinTether;
        private (Character Ally, int Rank) bloodPact;
        private int bloodPactWardRank;

        private static WoundStyle KeystoneWoundStyle(int branch, int node)
        {
            if ((branch, node) == (3, 18)) return WoundStyle.Blight;
            if ((branch, node) == (17, 18)) return WoundStyle.Twin;
            if ((branch, node) == (13, 18)) return WoundStyle.Harvest;
            if ((branch, node) == (13, 19)) return WoundStyle.Pact;
            return WoundStyle.None;
        }

        private static int BlightImpact(int rank) => rank >= 8 ? 34 : rank >= 5 ? 38 : 42;
        private static int BlightTick(int rank, int buildup)
        {
            int start = rank >= 8 ? 8 : rank >= 5 ? 9 : 10;
            int increment = rank >= 8 ? 7 : rank >= 5 ? 6 : 4;
            return start + buildup * increment;
        }
        private static int BlightFinal(int rank) => 117 - BlightImpact(rank) - 3 * BlightTick(rank, 1);
        private static int TwinSecondary(int rank) => rank >= 8 ? 18 : rank >= 5 ? 17 : 16;
        private static int TwinCharges(int rank) => rank >= 8 ? 3 : 2;
        private static float TwinLinkRange(int rank) => rank >= 8 ? 9f : TwinMarkRange;
        private static int HarvestReturn(int rank) => rank >= 8 ? 42 : rank >= 5 ? 37 : 32;
        private static int PactReturn(int rank) => rank >= 8 ? 28 : rank >= 4 ? 24 : 20;
        private const string BloodPactBurstName = "Blood Pact burst";
        private static int PactSpellLifesteal(int rank) => PactBaseLifesteal
            + PactLifestealMilestone * (rank >= 10 ? 2 : rank >= 6 ? 1 : 0);
        private static int PactWindow(int rank) => rank >= 8 ? 10 : rank >= 4 ? 9 : 8;

        private static string WoundTitle(WoundStyle style)
        {
            switch (style)
            {
                case WoundStyle.Blight: return "Ramping single-target poison";
                case WoundStyle.Twin: return "Direct-hit poison tether";
                case WoundStyle.Harvest: return "Close-range bleed recovery";
                default: return "Damage-funded ward and burst";
            }
        }

        private (int Opening, int First, int Second, int Third, int Rupture) BlightDamage(int rank, Stats player, bool againstTarget = false)
        {
            int power = KeystoneDamageForRecharge(3, 18, player.Level, 0);
            var target = againstTarget ? DamagePreviewTarget(player) : null;
            int Amount(int percent, bool periodic = false) => PreviewKeystoneDamage(
                KeystoneHitDamage(Pct(power, percent), 3, 18, rank, player, periodic), target, GameData.DamageType.Poison);
            return (Amount(BlightImpact(rank)), Amount(BlightTick(rank, 0), true),
                Amount(BlightTick(rank, 1), true), Amount(BlightTick(rank, 2), true), Amount(BlightFinal(rank)));
        }

        private static string WoundHeadline(WoundStyle style, Func<int, int> hit, Func<int, int> tick, int rank)
        {
            switch (style)
            {
                case WoundStyle.Blight: return $"{hit(BlightFinal(rank))} poison damage on rupture";
                case WoundStyle.Twin: return $"{hit(TwinImpact)} poison damage · {tick(TwinPrimary)} per primary tick";
                case WoundStyle.Harvest: return $"{hit(HarvestImpact)} physical damage · {tick(HarvestBleed)} per bleed tick";
                default: return "Damage-funded ward · burst on expiry";
            }
        }

        private static string DescribeWound(WoundStyle style, (int Direct, int Periodic) power, int rank,
            (int Opening, int First, int Second, int Third, int Rupture) blight, Func<int, int> hit, Func<int, int> tick)
        {
            hit ??= percent => Pct(power.Direct, percent);
            tick ??= percent => Pct(power.Periodic, percent);
            switch (style)
            {
                case WoundStyle.Blight:
                    if (blight.Opening == 0)
                        blight = (Pct(power.Direct, BlightImpact(rank)), Pct(power.Periodic, BlightTick(rank, 0)),
                            Pct(power.Periodic, BlightTick(rank, 1)), Pct(power.Periodic, BlightTick(rank, 2)),
                            Pct(power.Direct, BlightFinal(rank)));
                    return $"Opening hit deals {blight.Opening} poison damage. "
                        + $"Poison ticks deal {blight.First}, {blight.Second}, and {blight.Third} damage at 2s, 4s, and 6s when all ticks land. "
                        + "A missed tick resets the buildup. "
                        + $"The rupture deals {blight.Rupture} poison damage at 8s if all ticks land and the enemy is still engaged, visible, and within casting range. "
                        + "Damage shown is before resistances and temporary combat effects. "
                        + (rank >= BlightBurstRank
                            ? $"+10 · If the enemy dies while marked or is killed by the rupture, it bursts for half the health this cast removed, including any killing rupture damage. The burst deals poison damage to up to {BlightBurstTargets} engaged enemies within {BlightBurstRadius:0}m. Bursts don’t chain."
                            : "");
                case WoundStyle.Twin:
                    return $"Strike the selected enemy for {hit(TwinImpact)} poison damage and apply three {tick(TwinPrimary)}-damage ticks. Link it to one engaged enemy within {TwinMarkRange:0}m for {TwinWindow:0}s. Your direct spells or weapon hits on either marked enemy send {hit(TwinSecondary(rank))} poison damage to the other, up to {TwinCharges(rank)} times per cast and once every {TwinInterval:0.00}s. Both targets must still be engaged, visible, and within {TwinLinkRange(rank):0}m of each other.";
                case WoundStyle.Harvest:
                    return $"Cut one enemy for {hit(HarvestImpact)} physical damage. The wound bleeds for {tick(HarvestBleed)} physical damage at 2s, 4s and 6s. When a tick lands within {HarvestLeechRange:0}m of you, it heals you for {HarvestReturn(rank)}% of health actually removed, up to {HarvestTickCap}% of your max health per tick and {HarvestPoolCap}% total.";
                default:
                    return $"Self-cast grants {PactSpellLifesteal(rank)}% lifesteal for {PactWindow(rank)}s from your spell hits and damage-over-time ticks, including physical damage."
                        + $" At full HP, the same amount instead builds a {PactWardDuration:0.#}s ward capped at your maximum HP."
                        + $" When the ward expires with HP left, that remainder is the base damage of a burst to up to {PactBurstTargets} engaged enemies within {PactBurstRadius:0}m. The burst restores as much HP as it actually removes, plus flat mastery healing."
                        + $" Casting on an ally preserves the direct-hit rescue below {PactThreshold}% health at {PactReturn(rank)}% of damage dealt, capped at {PactHealCap}% of your max HP and {PactAllyCap}% of theirs.";
            }
        }

        private static bool WoundTickEligible(Character caster, Character enemy, int branch) =>
            caster.Alive && Engaged(enemy, caster) && enemy.MyStats.CurrentHP > 0
            && Near(caster, enemy, KeystoneTargetRange(branch, 18, caster.MyStats)) && Visible(enemy);

        private void ReleaseWound(Stats player, WoundStyle style, Character enemy, Character ally, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            switch (style)
            {
                case WoundStyle.Blight:
                    StartEndlessBlight(player, enemy, rank, power);
                    break;
                case WoundStyle.Twin:
                    StartTwinVenom(player, enemy, rank, power);
                    break;
                case WoundStyle.Harvest:
                    StartCrimsonHarvest(player, enemy, rank, power);
                    break;
                default:
                    bloodPact = (ally, rank);
                    Grant(caster, Boon.Blood, PactWindow(rank));
                    KeystoneVisuals.GroundPulse(caster.transform.position, KeystoneVisuals.ColorFor("Blood"), 1.65f,
                        KeystoneParticles.Motion.Spores);
                    break;
            }
        }

        private void StartEndlessBlight(Stats player, Character enemy, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Spores");
            int opening = Hit(caster, enemy, Pct(power.Direct, BlightImpact(rank)), canOpen: true, type: GameData.DamageType.Poison,
                spellName: "Endless Blight opening");
            KeystoneVisuals.GroundPulse(enemy.transform.position, tint, 1.2f, KeystoneParticles.Motion.Spores);
            if (!enemy.Alive || enemy.MyStats.CurrentHP <= 0) return;
            var marker = new StatusEffect(KeystoneSpell(3, 18), true, true, caster);
            float expiration = Time.time + BlightInterval * BlightWaves;
            var application = new BlightApplication { Caster = caster, Rank = rank, Ends = expiration, Damage = opening, Armed = opening > 0 };
            blightApplications[enemy] = application;
            void ShowDebuff()
            {
                blightDebuffs[enemy] = (marker, expiration);
                ReportSpellResult("Endless Blight", $"afflicts {enemy.MyStats.MyName} with poison for {expiration - Time.time:0.##}s.");
                RefreshBlightDebuff(enemy);
            }
            if (opening > 0) ShowDebuff();
            int buildup = 0;
            for (int tick = 1; tick <= BlightWaves; tick++)
            {
                bool final = tick == BlightWaves;
                Schedule(player, tick * BlightInterval, () =>
                {
                    if (!blightApplications.TryGetValue(enemy, out var latest) || latest != application || application.DeathQueued) return;
                    if (final && blightDebuffs.TryGetValue(enemy, out var current) && current.Effect == marker)
                    {
                        blightDebuffs.Remove(enemy);
                        RefreshBlightDebuff(enemy);
                    }
                    if (enemy.MyStats.CurrentHP <= 0 && (application.LethalPending || final && application.Armed))
                    {
                        application.LethalPending = true;
                        if (final) application.Finished = true;
                        return;
                    }
                    if (!WoundTickEligible(caster, enemy, 3))
                    {
                        buildup = 0;
                        if (final) blightApplications.Remove(enemy);
                        return;
                    }
                    if (final && buildup != 3)
                    {
                        blightApplications.Remove(enemy);
                        return;
                    }
                    var site = enemy.transform.position;
                    if (final)
                    {
                        KeystoneVisuals.GroundPulse(site, tint, 1.8f, KeystoneParticles.Motion.Spores);
                        PlayKeystoneAccent(Technique.Briars, site);
                    }
                    else KeystoneParticles.Emit(site, tint, KeystoneParticles.Motion.Spores, 8 + 5 * buildup, 1.25f, .65f);
                    application.Rupturing = final;
                    int dealt;
                    try
                    {
                        dealt = Hit(caster, enemy, final ? Pct(power.Direct, BlightFinal(rank)) : Pct(power.Periodic, BlightTick(rank, buildup)),
                            type: GameData.DamageType.Poison, spellName: final ? "Endless Blight rupture" : "Endless Blight poison tick", periodic: !final);
                    }
                    finally { application.Rupturing = false; }
                    application.Damage += dealt;
                    if (final)
                    {
                        application.Finished = true;
                        if (!application.LethalPending) blightApplications.Remove(enemy);
                    }
                    if (!final)
                    {
                        if (dealt > 0 && enemy.Alive && !application.Armed)
                        {
                            application.Armed = true;
                            ShowDebuff();
                        }
                        buildup = dealt > 0 ? buildup + 1 : 0;
                    }
                });
            }
        }

        internal static void ObserveBlightLethalHit(Character target)
        {
            var game = active;
            if (game == null || !game.blightApplications.TryGetValue(target, out var blight) || !blight.Armed
                || !blight.Rupturing && Time.time > blight.Ends) return;
            blight.LethalPending = true;
            if (game.blightBurstInProgress) blight.BurstLethalPending = true;
        }

        private void TrimUnconfirmedBlightDeaths()
        {
            if (blightApplications.Count == 0) return;
            List<Character> cleared = null;
            foreach (var entry in blightApplications)
            {
                if (entry.Key == null || entry.Value.Finished && entry.Key.MyStats.CurrentHP > 0)
                    (cleared ?? (cleared = new List<Character>())).Add(entry.Key);
                else if (entry.Value.LethalPending && entry.Key.MyStats.CurrentHP > 0)
                {
                    entry.Value.LethalPending = false;
                    entry.Value.BurstLethalPending = false;
                }
            }
            if (cleared != null)
                foreach (var target in cleared) blightApplications.Remove(target);
        }

        private static void QueueBlightDeathBurst(Character __instance)
        {
            var game = active;
            if (game == null || __instance == null || __instance.Alive
                || !game.blightApplications.TryGetValue(__instance, out var blight) || blight.DeathQueued) return;
            blight.DeathQueued = true;
            game.blightApplications.Remove(__instance);
            if (!blight.Armed || blight.Rank < BlightBurstRank || (!blight.LethalPending && !blight.Rupturing && Time.time > blight.Ends)
                || game.blightBurstInProgress || blight.BurstLethalPending || !game.OwnAbility(3, 18)) return;
            var caster = blight.Caster;
            if (caster == null || !caster.Alive || caster.MyStats != GameData.PlayerStats) return;
            var origin = __instance.transform.position;
            // Apply after the triggering damage method returns so the killing tick is included in the running total.
            game.Schedule(caster.MyStats, 0f, () => game.ReleaseBlightDeathBurst(blight, origin, __instance), origin: (3, 18, blight.Rank));
        }

        private void ReleaseBlightDeathBurst(BlightApplication blight, Vector3 origin, Character defeated)
        {
            var caster = blight.Caster;
            if (caster == null || !caster.Alive || !OwnAbility(3, 18)) return;
            int amount = (int)Math.Min(int.MaxValue, blight.Damage / 2);
            if (amount <= 0) return;
            var victims = TierEnemies(caster, origin, defeated, BlightBurstTargets, BlightBurstRadius);
            if (victims.Length == 0) return;
            KeystoneVisuals.GroundPulse(origin, KeystoneVisuals.ColorFor("Spores"), BlightBurstRadius, KeystoneParticles.Motion.Spores);
            PlayKeystoneAccent(Technique.Briars, origin);
            blightBurstInProgress = true;
            try
            {
                foreach (var target in victims)
                {
                    int dealt = Hit(caster, target, amount, type: GameData.DamageType.Poison,
                        spellName: "Endless Blight death burst", periodic: true, masteryScaled: false);
                    // The native actor update can confirm a lethal hit after the burst returns.
                    if (dealt > 0 && target != null && target.Alive && target.MyStats.CurrentHP <= 0
                        && blightApplications.TryGetValue(target, out var marked))
                        marked.BurstLethalPending = true;
                }
            }
            finally { blightBurstInProgress = false; }
        }

        private void StartCrimsonHarvest(Stats player, Character enemy, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Blood");
            HarvestHit(caster, enemy, Pct(power.Direct, HarvestImpact), canOpen: true);
            KeystoneVisuals.GroundPulse(enemy.transform.position, tint, 1.25f, KeystoneParticles.Motion.Spores);
            MarkEnemyDebuff(enemy, EnemyDebuff.Bleed, 6.2f);
            int budget = Pct(player.CurrentMaxHP, HarvestPoolCap);
            for (int tick = 1; tick <= 3; tick++)
                Schedule(player, tick * 2f, () =>
                {
                    if (!WoundTickEligible(caster, enemy, 13)) return;
                    var site = enemy.transform.position;
                    bool close = Near(caster, enemy, HarvestLeechRange);
                    KeystoneParticles.Emit(site, tint, KeystoneParticles.Motion.Spores, 14, 1.25f, .72f);
                    int lost = HarvestHit(caster, enemy, Pct(power.Periodic, HarvestBleed), canOpen: false);
                    if (lost <= 0 || !close) return;
                    int amount = Pct(lost, HarvestReturn(rank));
                    int cap = Math.Min(budget, Pct(player.CurrentMaxHP, HarvestTickCap));
                    int before = player.CurrentHP;
                    if (!Heal(caster, amount, periodic: true, cap: cap, fromDamage: true)) return;
                    budget -= player.CurrentHP - before;
                    KeystoneVisuals.Bolt(site + Vector3.up * 1.2f, Elevated(caster), tint, .08f);
                });
        }

        private int HarvestHit(Character caster, Character enemy, int damage, bool canOpen)
        {
            ref float lifesteal = ref NativeLifesteal(caster.MyStats);
            float native = lifesteal;
            // Melee normally leeches per hit, but Harvest settles its own capped recovery from actual damage.
            lifesteal = 0f;
            try { return Hit(caster, enemy, damage, canOpen: canOpen, spellName: canOpen ? "Crimson Harvest" : "Crimson Harvest bleed", periodic: !canOpen); }
            finally { lifesteal = native; }
        }

        internal static void ApplyBloodPactSpellTick(StatusEffect status, Character caster, Character enemy, int damage)
        {
            if (status.Effect != null && !status.Effect.WornEffect)
                active?.ApplyBloodPactSpellLifesteal(caster, enemy, damage);
        }

        private void ApplyBloodPactSpellLifesteal(Character caster, Character enemy, int damage)
        {
            if (damage <= 0 || caster == null || caster != GameData.PlayerStats?.Myself || !caster.Alive
                || bloodPact.Ally != caster || !HasBoon(caster, Boon.Blood)
                || !IsCombatNpc(enemy) || Friendly(enemy, caster)) return;

            var stats = caster.MyStats;
            int amount = Pct(damage, PactSpellLifesteal(bloodPact.Rank));
            if (stats.CurrentHP < stats.CurrentMaxHP)
            {
                Heal(caster, amount, masteryKey: BloodPactKey, fromDamage: true);
                return;
            }

            int remaining = barriers.TryGetValue(caster, out var current)
                && current.DefenseKey == BloodPactKey && current.Expires > Time.time ? current.Amount : 0;
            int ward = (int)Math.Min(stats.CurrentMaxHP, (long)remaining + amount);
            if (Ward(caster, ward, PactWardDuration, scaleBuff: false, defenseKey: BloodPactKey))
                bloodPactWardRank = bloodPact.Rank;
        }

        private void SpendBloodPact(Character caster, int damage)
        {
            if (damage <= 0 || !HasBoon(caster, Boon.Blood)) return;
            var pact = bloodPact;
            var ally = pact.Ally;
            if (ally == caster || !Friendly(ally, caster)
                || !Near(ally, caster, KeystoneTargetRange(13, 19, caster.MyStats))) return;
            int amount = Pct(damage, PactReturn(pact.Rank));
            var recipient = ally.MyStats;
            if (recipient.CurrentHP * 100L >= recipient.CurrentMaxHP * (long)PactThreshold) return;
            int cap = Mathf.Min(Pct(caster.MyStats.CurrentMaxHP, PactHealCap), Pct(recipient.CurrentMaxHP, PactAllyCap));
            if (!Heal(ally, amount, masteryKey: BloodPactKey, cap: cap, fromDamage: true)) return;
            KeystoneVisuals.Bolt(Elevated(caster), Elevated(ally), KeystoneVisuals.ColorFor("Blood"), .08f);
            KeystoneVisuals.RecipientBloom(ally.transform);
            bloodPact = default;
            boons.Remove((caster, Boon.Blood));
        }

        private void BurstBloodPactWard(Stats player, int remaining, int rank)
        {
            var caster = player.Myself;
            if (!caster.Alive || player.CurrentHP <= 0) return;
            var center = caster.transform.position;
            KeystoneVisuals.GroundPulse(center, KeystoneVisuals.ColorFor("Blood"), PactBurstRadius, KeystoneParticles.Motion.Spores);
            PlayKeystoneAccent(Technique.Blood, center, gain: .85f);
            ReportSpellResult("Blood Pact", $"bursts from {remaining} remaining ward HP.");
            long dealt = 0;
            int hits = 0;
            var (current, permanent) = LinearSpellMastery(BloodPactKey);
            var targets = EnemiesNear(caster, center, PactBurstRadius).Where(enemy => Engaged(enemy, caster))
                .Take(PactBurstTargets).ToArray();
            foreach (var target in targets)
            {
                int damage = Hit(caster, target, remaining, type: KeystoneElement(13, 19), spellName: BloodPactBurstName);
                if (damage <= 0) continue;
                dealt += damage;
                hits++;
            }

            if (dealt <= 0) return;
            int heal = (int)Math.Min(int.MaxValue, dealt + Mathf.RoundToInt((current + permanent) * PactHealPerMastery));
            if (Heal(caster, heal, masteryKey: BloodPactKey, fromDamage: true))
                KeystoneVisuals.RecipientBloom(caster.transform);
            AddMasteryExperience(caster, BloodPactKey, hits);
        }

        private string BloodPactHint() => bloodPact.Ally != null && bloodPact.Ally != GameData.PlayerStats?.Myself
            ? $"Blood Pact · Your next direct hit can rescue {bloodPact.Ally.MyStats.MyName} below {PactThreshold}% health."
            : $"Blood Pact · {PactSpellLifesteal(bloodPact.Rank)}% spell lifesteal. At full HP it builds a ward.";
    }
}
