using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float LunarWindow = 12f;
        private const int LunarInitialMana = 14;
        private const int CosmicInitialMana = 15;
        private const int FullRestorePool = 3000;
        private const int ReducedRestorePool = 8000;
        private const float LucidWindow = 10f;
        private const int LucidDamageBonus = 10;
        private const float LucidEchoRange = 5f;
        private const float CosmicRange = 8f;
        internal const string CosmicBalanceMasteryKey = "ability_19_19";

        private enum ManaSupport { None, Lunar, Lucid, Cosmic }

        private (Character Target, int Rank) lunarCycle;
        private (Character Owner, Character Target, int Rank, bool EchoReady) lucidMind;

        private static ManaSupport ManaSupportStyle(int branch, int node)
        {
            if (branch == 4 && node == 18) return ManaSupport.Lunar;
            if (branch == 15 && node == 19) return ManaSupport.Lucid;
            if (branch == 19 && node == 19) return ManaSupport.Cosmic;
            return ManaSupport.None;
        }

        private static int LunarRefund(int rank) => rank >= 8 ? 30 : rank >= 4 ? 25 : 20;
        private static int LucidHaste(int rank) => rank >= 8 ? 32 : rank >= 4 ? 27 : 22;
        private static int LucidEchoPower(int rank) => 42 + 2 * rank;
        private static int LucidEchoTargets(int rank) => rank >= 10 ? 3 : rank >= 4 ? 2 : 1;
        private static int LucidEchoShare(int hop) => hop == 0 ? 100 : hop == 1 ? 65 : 40;
        private static string LucidEchoMilestone(int rank) => rank == 4
            ? $"Arcane Echo can chain to a second engaged enemy within {LucidEchoRange:0}m for {LucidEchoShare(1)}% of its damage."
            : $"Arcane Echo can chain to a third engaged enemy within {LucidEchoRange:0}m of the second for {LucidEchoShare(2)}% of its damage.";
        private static int CosmicPulses(int rank) => rank >= 8 ? 4 : 3;
        private static int CosmicPulse(int rank) => rank >= 5 ? 5 : 4;
        private static int CosmicTransfer(int rank) => rank >= 8 ? 75 : rank >= 4 ? 65 : 55;

        private int CosmicCastMasteryMana()
        {
            var (current, permanent) = CosmicManaMastery();
            return current + Mathf.RoundToInt(permanent);
        }

        private static int CosmicPulseMasteryShare(int castBonus, int pulseCount, int pulseIndex) =>
            castBonus / pulseCount + (pulseIndex < castBonus % pulseCount ? 1 : 0);

        internal static int ManaSupportRestore(int capacity, int percent)
        {
            if (capacity <= 0) return 0;
            int full = Math.Min(capacity, FullRestorePool);
            int reduced = Math.Max(0, Math.Min(capacity, ReducedRestorePool) - FullRestorePool);
            int tail = Math.Max(0, capacity - ReducedRestorePool);
            return Math.Max(1, Mathf.RoundToInt((full + .30f * reduced + .08f * tail) * percent / 100f));
        }

        private const string ManaRestoreScaling = "The percentage restore scales fully through 3,000 max mana, at 30% strength on the next 5,000, and at 8% strength above that.";

        private string CosmicManaPreview(int capacity, int rank)
        {
            int pulses = CosmicPulses(rank);
            int bonus = CosmicCastMasteryMana();
            int basePulse = ManaSupportRestore(capacity, CosmicPulse(rank));
            int low = basePulse + CosmicPulseMasteryShare(bonus, pulses, pulses - 1);
            int high = basePulse + CosmicPulseMasteryShare(bonus, pulses, 0);
            return low == high ? $"{low} per pulse × {pulses}" : $"{low}–{high} per pulse · {pulses} pulses";
        }

        private (int Current, float Permanent) CosmicManaMastery() => currentMastery?.CosmicManaBonuses() ?? (0, 0f);

        private static string DescribeManaSupport(ManaSupport style, int rank, int lucidEcho)
        {
            switch (style)
            {
                case ManaSupport.Lunar:
                    return $"Restore up to {LunarInitialMana}% maximum mana to the selected ally. {ManaRestoreScaling} For {LunarWindow:0}s, their next completed mana-spending damage or healing spell refunds {LunarRefund(rank)}% of its actual cost, up to 5% of their maximum mana.";
                case ManaSupport.Lucid:
                    return $"For {LucidWindow:0}s, the selected ally deals {LucidDamageBonus}% more damage. Until their first landed direct spell hit, they cast offensive spells up to {LucidHaste(rank)}% faster (up to 0.6s saved on casts of at least 0.5s). That hit releases an Arcane Echo for {lucidEcho} magic damage. If the original target dies, the echo can strike a nearby engaged enemy instead."
                        + (rank >= 4 ? " " + LucidEchoMilestone(4) : "")
                        + (rank >= 10 ? " " + LucidEchoMilestone(10) : "");
                default:
                    return $"Restore up to {CosmicInitialMana}% maximum mana to the selected ally, then pulse up to {CosmicPulse(rank)}% every 2s for {CosmicPulses(rank)} pulses. {ManaRestoreScaling} Link the lowest-mana ally within {CosmicRange:0}m when cast. The partner receives {CosmicTransfer(rank)}% of each pulse's unused mana while both allies stay in range of one another. The pulses share the cast's mastery XP, even at full mana. Each mastery level adds 1 flat mana per cast, split across the pulses.";
            }
        }

        private void ReleaseManaSupport(Stats player, ManaSupport style, Character ally, int rank)
        {
            if (style == ManaSupport.Lunar)
            {
                if (lunarCycle.Target != null) boons.Remove((lunarCycle.Target, Boon.Lunar));
                lunarCycle = (ally, rank);
                RestoreMana(ally.MyStats, ManaSupportRestore(ally.MyStats.GetCurrentMaxMana(), LunarInitialMana));
                Grant(ally, Boon.Lunar, LunarWindow);
                KeystoneVisuals.SpringRipple(ally.transform.position, KeystoneVisuals.ColorFor("Moonwell"), 1.8f);
                return;
            }
            if (style == ManaSupport.Lucid)
            {
                if (lucidMind.Target != null) boons.Remove((lucidMind.Target, Boon.Lucid));
                lucidMind = (player.Myself, ally, rank, true);
                Grant(ally, Boon.Lucid, LucidWindow);
                KeystoneParticles.Emit(ally.transform.position, AtlasNodeArt.Tint(15),
                    KeystoneParticles.Motion.Wisps, 24, 1.6f, 1.2f, ally.transform);
                return;
            }

            var caster = player.Myself;
            var partner = Allies(caster).Distinct().Where(candidate => candidate != ally && Friendly(candidate, caster)
                && Near(ally, candidate, CosmicRange) && candidate.MyStats.GetCurrentMaxMana() > 0)
                .OrderBy(candidate => candidate.MyStats.CurrentMana / (float)candidate.MyStats.GetCurrentMaxMana()).FirstOrDefault();
            RestoreMana(ally.MyStats, ManaSupportRestore(ally.MyStats.GetCurrentMaxMana(), CosmicInitialMana));
            int pulses = CosmicPulses(rank);
            int masteryMana = CosmicCastMasteryMana();
            float duration = pulses * 2f + .3f;
            Grant(ally, Boon.Cosmic, duration);
            if (partner != null) Grant(partner, Boon.CosmicPartner, duration);
            float end = boons[(ally, Boon.Cosmic)].End;
            KeystoneVisuals.CelestialOrbit(ally.transform, duration);
            for (int tick = 0; tick < pulses; tick++)
            {
                int masteryShare = CosmicPulseMasteryShare(masteryMana, pulses, tick);
                Schedule(player, (tick + 1) * 2f, () =>
                {
                    if (!Friendly(ally, caster) || !HasBoon(ally, Boon.Cosmic) || boons[(ally, Boon.Cosmic)].End != end) return;
                    int capacity = ally.MyStats.GetCurrentMaxMana();
                    int budget = capacity > 0 ? ManaSupportRestore(capacity, CosmicPulse(rank)) + masteryShare : 0;
                    int used = Math.Min(budget, Math.Max(0, capacity - ally.MyStats.CurrentMana));
                    RestoreMana(ally.MyStats, used);
                    KeystoneVisuals.ConstellationPulse(ally.transform.position);
                    if (used < budget && Friendly(partner, caster) && Near(ally, partner, CosmicRange)
                        && HasBoon(partner, Boon.CosmicPartner) && boons[(partner, Boon.CosmicPartner)].End == end)
                    {
                        int shared = Mathf.FloorToInt((budget - used) * (CosmicTransfer(rank) / 100f));
                        if (shared > 0 && partner.MyStats.CurrentMana < partner.MyStats.GetCurrentMaxMana())
                        {
                            if (RestoreMana(partner.MyStats, shared) > 0)
                                KeystoneVisuals.Bolt(ally.transform.position + Vector3.up, partner.transform.position + Vector3.up,
                                    KeystoneVisuals.ColorFor("Cosmic"), .055f);
                        }
                    }
                    AddMasteryExperience(caster, CosmicBalanceMasteryKey);
                });
            }
        }

        private static bool IsManaSupportHeal(Spell spell)
        {
            var nature = SpellConstellations.For(spell).Nature;
            return nature == SpellNature.Heal || nature == SpellNature.GroupHeal;
        }

        private bool CanRefundLunar(Character caster, Spell spell) => caster == lunarCycle.Target
            && HasBoon(caster, Boon.Lunar) && !spell.WornEffect && spell.ManaCost > 0
            && (IsDamageSpell(spell) || IsManaSupportHeal(spell) || SpellConstellations.For(spell).Nature == SpellNature.Regenerate);

        private void RefundLunar(ResolveFrame frame)
        {
            var recipient = frame.Caster.MyStats;
            int spent = frame.StartingCasterMana - recipient.CurrentMana;
            if (spent <= 0 || !boons.Remove((frame.Caster, Boon.Lunar))) return;
            int refund = Math.Min(Mathf.FloorToInt(spent * (LunarRefund(lunarCycle.Rank) / 100f)),
                Pct(recipient.GetCurrentMaxMana(), 5));
            lunarCycle = default;
            RestoreMana(recipient, refund, "Lunar Cycle");
            KeystoneVisuals.SpringRipple(frame.Caster.transform.position, KeystoneVisuals.ColorFor("Moonwell"), 1.2f);
        }

        private bool CanEchoLucid(Character caster) => caster != null && caster == lucidMind.Target
            && lucidMind.EchoReady && HasBoon(caster, Boon.Lucid);

        internal static float ApplyLucidMind(float original, float adjusted, Spell spell, Stats stats) =>
            spell != null && !spell.WornEffect && IsDamageSpell(spell) && active != null
                ? active.LucidCastTime(original, adjusted, stats?.Myself, 60f) : adjusted;

        private float LucidCastTime(float original, float adjusted, Character caster, float unitsPerSecond)
        {
            if (original < .5f * unitsPerSecond || adjusted <= 0f || !CanEchoLucid(caster)) return adjusted;
            return adjusted - Math.Min(.6f * unitsPerSecond, original * LucidHaste(lucidMind.Rank) / 100f);
        }

        private void SpendLucidEcho(Character caster, Character enemy)
        {
            if (!CanEchoLucid(caster) || !IsCombatNpc(enemy)) return;
            var charge = lucidMind;
            if (!Friendly(caster, charge.Owner)) return;
            lucidMind.EchoReady = false;
            var owner = charge.Owner;
            var player = owner.MyStats;
            int raw = Pct(KeystoneDamageForRecharge(15, 19, player.Level, 0), LucidEchoPower(charge.Rank));
            var center = enemy.transform.position;
            var struck = new System.Collections.Generic.HashSet<Character>();
            bool Eligible(Character candidate) => candidate != null && candidate.Alive && !candidate.Invulnerable
                && candidate.MyStats.CurrentHP > 0 && Near(owner, candidate, KeystoneEffectReach(owner)) && Visible(candidate);
            Character NextEchoTarget(Vector3 from) => EnemiesNear(owner, from, LucidEchoRange)
                .Where(candidate => !struck.Contains(candidate) && Engaged(candidate, owner) && Eligible(candidate))
                .OrderBy(candidate => (candidate.transform.position - from).sqrMagnitude).FirstOrDefault();

            void Echo(Character target, Vector3 from, int hop)
            {
                if (!owner.Alive || !Eligible(target) || !struck.Add(target)) return;
                var impact = Elevated(target);
                KeystoneVisuals.Bolt(from, impact, KeystoneVisuals.ColorFor("Cosmic"), .075f);
                int dealt = Hit(owner, target, Pct(raw, LucidEchoShare(hop)), canOpen: true,
                    type: GameData.DamageType.Magic, spellName: "Lucid Mind Arcane Echo");
#if PALADIN_FIXTURE
                liveLucidEcho?.Invoke(target, hop, dealt);
#endif
                if (hop + 1 >= LucidEchoTargets(charge.Rank)) return;
                var lastPosition = target.transform.position;
                Schedule(player, .12f, () => Echo(NextEchoTarget(lastPosition), impact, hop + 1), origin: (15, 19, charge.Rank));
            }

            Schedule(player, .16f, () =>
            {
                var target = Eligible(enemy) ? enemy : NextEchoTarget(center);
                Echo(target, center + Vector3.up * 2.4f, 0);
            }, origin: (15, 19, charge.Rank));
        }
    }
}
