using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum HealingStyle { None, Spring, Spirit, Rebirth }

        private const float SpringRadius = 6f;
        private const int SpringInterval = 2;
        private const int SpringPulses = 7;
        private const int SpringHeal = 150;
        private const int SpringSustainedBonus = 25;
        private const float SpiritDelay = 3f;
        private static readonly string SpiritReturnMasteryKey = AbilityKey(7, 19);

        private const float SpiritRedirectRadius = 8f;
        private const int VeiledWispHealing = 150;
        private const int VeiledWispWard = 10;
        private const float VeiledWispWardDuration = 10f;
        private const int RebirthThreshold = 35;
        private const int RebirthHealthPercent = 14;
        private const int RebirthFlatHealing = 50;
        private const int RebirthDuration = 6;
        private const int RebirthPulses = 4;
        private const int RebirthBranch = 16;
        private const int RebirthNode = 18;
        private static readonly string RebirthRescueKey = AbilityKey(RebirthBranch, RebirthNode);
        private Stats rebirthObservedPlayer;
        private int rebirthObservedHealth;
        private int rebirthRescueSequence;

        internal static bool IsRebirthRescue(int branch, int node) => (branch, node) == (RebirthBranch, RebirthNode);

        private static HealingStyle KeystoneHealingStyle(int branch, int node)
        {
            if ((branch, node) == (0, 19)) return HealingStyle.Spring;
            if ((branch, node) == (7, 19)) return HealingStyle.Spirit;
            if (IsRebirthRescue(branch, node)) return HealingStyle.Rebirth;
            return HealingStyle.None;
        }

        private static bool SpringRewardsStaying(int rank) => rank >= 8;
        private static int SpringPulseHealing(bool sustained = false) => sustained ? Scale(SpringHeal, SpringSustainedBonus) : SpringHeal;
        private static int SpiritInitial(int rank) => 29 + rank / 2;
        private static int SpiritDelayed(int rank) => 45 + rank;
        private static int SpiritResistance(int rank) => 26 + rank;
        private static float SpiritBuffDuration(int rank) => rank >= 8 ? 18f : rank >= 4 ? 16f : 14f;
        private static int SpiritMana(int rank) => rank >= 10 ? 16 : rank >= 6 ? 12 : 8;
        private static int SpiritRedirect(int rank) => rank >= 8 ? 85 : rank >= 4 ? 75 : 60;
        private static int RebirthRescueArmor(int rank) => rank >= 8 ? DefensiveRankArmor(12, 32) : DefensiveRankArmor(6, 24);

        private static string HealingHeadline(HealingStyle style)
        {
            switch (style)
            {
                case HealingStyle.Spring: return "Stationary group healing";
                case HealingStyle.Spirit: return "Delayed single-target healing";
                default: return "Automatic critical rescue";
            }
        }

        private static string DescribeHealing(HealingStyle style, int rank)
        {
            switch (style)
            {
                case HealingStyle.Spring:
                    string circle = $"Place a fixed {SpringRadius:0}m circle at the selected ally's position. {SpringPulses} pulses heal up to two injured allies inside it for {SpringHeal} base HP each, starting at cast completion and repeating every {SpringInterval}s. Companions can receive the healing. Each pulse that restores HP earns part of the cast's mastery XP.";
                    return !SpringRewardsStaying(rank) ? circle : circle
                        + $" Each pulse grants {SpringSustainedBonus}% more base healing to allies who were inside for the two preceding pulses.";
                case HealingStyle.Spirit:
                    return $"Heal the selected ally for {SpiritInitial(rank)}% of maximum health now. After {SpiritDelay:0}s, a wisp can heal for another {SpiritDelayed(rank)}% of maximum health and restore {SpiritMana(rank)}% maximum mana."
                        + $" Casting and the wisp grant +{StrengthenBuff(SpiritResistance(rank))} magic and elemental resistance for {ExtendBuff(SpiritBuffDuration(rank)):0.#}s."
                        + $" If the original ally cannot receive healing, the wisp can redirect up to {SpiritRedirect(rank)}% of the delayed heal to one injured ally within {SpiritRedirectRadius:0}m. With nobody to redirect to, it returns to the original ally if in range."
                        + $" On an ally under Beyond the Veil, the wisp skips redirection, heals for {VeiledWispHealing - 100}% more, and grants a {VeiledWispWard}% maximum-HP ward for {VeiledWispWardDuration:0}s, even at full health. Beyond the Veil stays active for its remaining duration."
                        + " Each direct enemy hit on the ally while the resistance buff is active grants mastery XP. Each mastery level adds 1 base HP to both the immediate and delayed heal.";
                default:
                    return $"Automatically triggers a critical rescue when you drop below {RebirthThreshold}% health and survive the hit. Restores {RebirthHealthPercent}% of your maximum HP plus {RebirthFlatHealing} base healing in four pulses: immediately and after 2s, 4s and {RebirthDuration}s. Each mastery level adds 1 to the flat total. The rescue costs no mana and has a {AbilityRecharge(RebirthBranch, RebirthNode):0}s base recharge.";
            }
        }

        private void ReleaseKeystoneHealing(Stats player, HealingStyle style, Character ally, int rank)
        {
            switch (style)
            {
                case HealingStyle.Spring:
                    OpenLivingSpring(player, ally.transform.position, rank);
                    break;
                case HealingStyle.Spirit:
                    SendSpiritReturn(player, ally, rank);
                    break;
                case HealingStyle.Rebirth:
                    StartRebirthRescue(player, rank);
                    break;
            }
        }

        private void ObserveRebirthHealth(Stats player, int previousHealth = -1)
        {
            if (!FusionTestSession.IsActive(player) || GameData.Zoning) return;
            if (previousHealth < 0 && rebirthObservedPlayer == player) previousHealth = rebirthObservedHealth;
            int health = player.CurrentHP;
            rebirthObservedPlayer = player;
            rebirthObservedHealth = health;
            long threshold = (long)player.CurrentMaxHP * RebirthThreshold;
            if (!player.Myself.Alive || health <= 0 || previousHealth <= health
                || previousHealth * 100L < threshold || health * 100L >= threshold
                || !OwnAbility(RebirthBranch, RebirthNode)
                || (abilityCooldown.TryGetValue(RebirthRescueKey, out float ready) && ready > Time.time)) return;

            ReleaseKeystone(player, RebirthBranch, RebirthNode, AbilityRank(RebirthBranch, RebirthNode),
                0, null, player.Myself, null);
        }

        private int RebirthHealingBudget(Stats player, int rank)
        {
            var (current, permanent) = LinearSpellMastery(RebirthRescueKey);
            return SpellHealingValue(Pct(player.CurrentMaxHP, RebirthHealthPercent) + RebirthFlatHealing,
                current + permanent, rank, player, periodic: true);
        }

        private void StartRebirthRescue(Stats player, int rank)
        {
            var caster = player.Myself;
            int budget = RebirthHealingBudget(player, rank);
            int sequence = ++rebirthRescueSequence;
            ReportSpellResult("Rebirth", $"triggers a critical rescue for {player.MyName}, restoring up to {budget} HP over {RebirthDuration}s.");
            Grant(caster, Boon.RebirthRecovery, RebirthDuration);
            StartAscensionForm(player, DruidAscensionForm.Phoenix, rank);
            KeystoneVisuals.DruidKeystoneRelease(RebirthBranch, RebirthNode, caster, caster);
            PlayKeystoneAudio(RebirthBranch, RebirthNode);
            KeystoneVisuals.GroundPulse(caster.transform.position, AtlasNodeArt.Tint(RebirthBranch), 1.65f, KeystoneParticles.Motion.Embers);
            int phoenixDamage = KeystoneDamageForRecharge(RebirthBranch, RebirthNode, player.Level, rank);
            var phoenixTargets = EnemiesNear(caster, caster.transform.position, 5f).Take(rank >= 8 ? 4 : 2).ToArray();
            if (phoenixTargets.Length > 0 && WorldrootGameplay.IsDruid(player))
            {
                ResetDruidAscensionResources(player);
                phoenixDamage = Scale(phoenixDamage,
                    6 * SpendAscensionResource(AscensionResource.Solar, "Phoenix Ascension", AscensionChargeCap));
            }
            foreach (var enemy in phoenixTargets)
            {
                KeystoneVisuals.FlameCrownBurst(enemy.transform, followUp: true);
                int flare = Mathf.Max(1, Pct(phoenixDamage, rank >= 10 ? 22 : rank >= 4 ? 16 : 12));
                Hit(caster, enemy, flare, canOpen: true, type: GameData.DamageType.Elemental,
                    spellName: "Phoenix Ascension");
                MarkEnemyDebuff(enemy, EnemyDebuff.Ignition, 5f, "Phoenix Ascension");
                if (rank >= 4)
                    for (int tick = 1; tick <= (rank >= 10 ? 3 : 2); tick++)
                    {
                        int index = tick;
                        Schedule(player, tick * 1.25f, () =>
                        {
                            if (enemy != null && enemy.Alive)
                                Hit(caster, enemy, Mathf.Max(1, flare / 2), canOpen: true,
                                    type: GameData.DamageType.Elemental, periodic: true,
                                    spellName: "Phoenix Ascension ember");
                        });
                    }
            }
            if (rank >= 2) FortifyRank(caster, 0, rank >= 6 ? 13f : 10f, RebirthRescueArmor(rank));
            if (rank >= 4) GrantTierWard(caster, rank >= 10 ? 6 : 3, 10f);
            else GrantDefensiveMasteryWard(caster, RebirthRescueKey, ExtendBuff(rank >= 6 ? 13f : 10f));

            for (int pulse = 0; pulse < RebirthPulses; pulse++)
            {
                int amount = budget / RebirthPulses + (pulse < budget % RebirthPulses ? 1 : 0);
                Schedule(player, pulse * 2f, () =>
                {
                    if (sequence == rebirthRescueSequence && caster.Alive && player.CurrentHP > 0)
                        HealKeystone(caster, amount, periodic: true);
                });
            }
        }

        private static bool HealKeystone(Character target, int amount, bool periodic = false, int effectivenessPercent = 100)
        {
            if (!Heal(target, amount, periodic, effectivenessPercent: effectivenessPercent)) return false;
            KeystoneVisuals.RecipientBloom(target.transform);
            return true;
        }

        private static bool InjuredForKeystone(Character target) => target.MyStats.CurrentMaxHP > 0
            && target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP;

        private static float HealthFraction(Character target) => target.MyStats.CurrentHP / (float)target.MyStats.CurrentMaxHP;

        private void OpenLivingSpring(Stats player, Vector3 center, int rank)
        {
            var caster = player.Myself;
            var tint = KeystoneVisuals.ColorFor("Grove");
            HashSet<Character> previous = null, earlier = null;
            bool rewardsStaying = SpringRewardsStaying(rank);
            KeystoneAreaEffect.Spawn(center, SpringRadius, (SpringPulses - 1) * SpringInterval + .65f,
                KeystoneAreaEffect.Form.Spring, tint, pulse: false);
            for (int i = 0; i < SpringPulses; i++)
            {
                bool final = i == SpringPulses - 1;
                Schedule(player, i * SpringInterval, () =>
                {
                    if (!caster.Alive) return;
                    var inside = Allies(caster).Distinct().Where(target => Friendly(target, caster)
                        && (target.transform.position - center).sqrMagnitude <= SpringRadius * SpringRadius).ToArray();
                    KeystoneVisuals.SpringRipple(center, tint, SpringRadius);
                    PlayKeystoneAccent(Technique.Grove, center, gain: .60f);
                    foreach (var target in inside.Where(InjuredForKeystone).OrderBy(HealthFraction).Take(2))
                    {
                        bool sustained = earlier != null && earlier.Contains(target) && previous.Contains(target);
                        if (!HealKeystone(target, SpringPulseHealing(sustained), periodic: true)) continue;
                        if (rank >= 2) GrantRankResists(target, 0, 0, 8, rank >= 4 ? 12f : 10f);
                        if (final && rank >= 6) GrantTierWard(target, rank >= 10 ? 4 : 2, 10f);
                    }
                    if (rewardsStaying)
                    {
                        earlier = previous;
                        previous = new HashSet<Character>(inside);
                    }
                });
            }
        }

        private void SendSpiritReturn(Stats player, Character ally, int rank)
        {
            var caster = player.Myself;
            Vector3 origin = ally.transform.position;
            int percent = SpiritDelayed(rank);
            int budget = Pct(ally.MyStats.CurrentMaxHP, percent);
            int share = SpiritRedirect(rank);
            var tint = KeystoneVisuals.ColorFor("Wisps");
            HealKeystone(ally, Pct(ally.MyStats.CurrentMaxHP, SpiritInitial(rank)));
            GrantSpiritReturn(ally, rank);
            KeystoneVisuals.HealingWisp(Elevated(caster), ally.transform, tint, .5f);
            Schedule(player, SpiritDelay, () =>
            {
                float reach = KeystoneTargetRange(7, 19, caster.MyStats);
                bool inReach = Friendly(ally, caster) && Near(ally, caster, reach);
                bool veiled = inReach && HasBoon(ally, Boon.Veil);
                if (inReach && (veiled || InjuredForKeystone(ally)))
                {
                    FinishSpiritWisp(caster, ally, rank, budget, 100, Elevated(caster), tint);
                    return;
                }
                Vector3 center = inReach ? ally.transform.position : origin;
                var recipient = Allies(caster).Distinct().Where(target => target != ally && Friendly(target, caster)
                    && Near(caster, target, reach) && InjuredForKeystone(target)
                    && (target.transform.position - center).sqrMagnitude <= SpiritRedirectRadius * SpiritRedirectRadius)
                    .OrderBy(HealthFraction).FirstOrDefault();
                if (recipient != null)
                {
                    int shared = Math.Min(budget, Pct(recipient.MyStats.CurrentMaxHP, percent));
                    FinishSpiritWisp(caster, recipient, rank, shared, share, center + Vector3.up * 1.25f, tint);
                }
                else if (inReach) FinishSpiritWisp(caster, ally, rank, budget, 100, Elevated(caster), tint);
            });
        }

        private void GrantSpiritReturn(Character recipient, int rank)
        {
            int resistance = StrengthenBuff(SpiritResistance(rank));
            float duration = ExtendBuff(SpiritBuffDuration(rank));
            if (boons.TryGetValue((recipient, Boon.SpiritReturn), out var current) && current.End > Time.time && current.Potency > resistance) return;
            Grant(recipient, Boon.SpiritReturn, duration, resistance);
            recipient.MyStats.CalcStats();
        }

        private int SpiritReturnHealValue(int amount, int rank, Stats caster)
        {
            var (current, permanent) = LinearSpellMastery(SpiritReturnMasteryKey);
            return WorldrootGameplay.ScaleSpellHealing(amount, current + permanent,
                caster, FusionLedger.HealingPercent(rank));
        }

        private void FinishSpiritWisp(Character caster, Character recipient, int rank, int heal, int effectiveness, Vector3 origin, Color tint)
        {
            if (!Friendly(recipient, caster)) return;
            bool veiled = HasBoon(recipient, Boon.Veil);
            if (veiled) effectiveness = effectiveness * VeiledWispHealing / 100;
            bool healed = HealKeystone(recipient, heal, effectivenessPercent: effectiveness);
            GrantSpiritReturn(recipient, rank);
            RestoreMana(recipient.MyStats, Pct(recipient.MyStats.GetCurrentMaxMana(), SpiritMana(rank)));
            KeystoneVisuals.HealingWisp(origin, recipient.transform, tint, .5f);
            if (veiled)
            {
                GrantTierWard(recipient, VeiledWispWard, VeiledWispWardDuration);
                ReportSpellResult("Spirit Return", $"returns through the Veil to empower its healing and ward {recipient.MyStats.MyName}.");
            }
            else if (rank >= 10 && healed && effectiveness < 100) GrantTierWard(recipient, 3, 10f);
        }

        private static string[] KeystoneHealingMilestones(HealingStyle style)
        {
            switch (style)
            {
                case HealingStyle.Spring: return new[] { "Useful pulses grant +8 poison resistance for 10s.",
                    "Poison resistance lasts 12s.", "The final useful pulse also wards its recipients for 2% of maximum health.",
                    $"A pulse gains {SpringSustainedBonus}% base healing for an ally who was inside for the two preceding pulses.",
                    "The final ward rises to 4%." };
                case HealingStyle.Spirit: return new[] { $"Resistance rises to +{SpiritResistance(2)} before buff potency.",
                    $"A redirected wisp can heal for up to {SpiritRedirect(4)}% of its delayed heal.",
                    $"The wisp's mana recovery rises to {SpiritMana(6)}% maximum mana.",
                    $"The delayed heal can redirect up to {SpiritRedirect(8)}%, and the resistance buff lasts {SpiritBuffDuration(8):0}s before duration bonuses.",
                    $"Wisp mana restoration rises to {SpiritMana(10)}%. A redirected heal also wards its new target for 3% of maximum health for 10s." };
                default: return new[] { $"A critical rescue grants +{ArmorBuffPreview(RebirthRescueArmor(2), AbilityKey(16, 18))} AC for 10s.", "A critical rescue also wards for 3% of maximum health for 10s.",
                    "The AC bonus lasts 13s.", $"The bonus rises to +{ArmorBuffPreview(RebirthRescueArmor(8), AbilityKey(16, 18))} AC.", "The rescue ward rises to 6%." };
            }
        }
    }
}
