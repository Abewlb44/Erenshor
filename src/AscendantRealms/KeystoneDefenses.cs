using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float FortressRadius = 6f;
        private (Vector3 Center, Character Ally, float Ends, int Guard, int Dodge, int Resist, float Duration) livingFortress;
        private (Character Ally, float Ends, float ImmuneUntil, int Charges, int Rank, float Duration, GameObject Visual) mountainCover;

        private static bool IsLivingFortress(int branch, int node) => (branch, node) == (6, 18);
        private static bool IsMountainHeart(int branch, int node) => (branch, node) == (14, 18);
        private static int FortressGuard(int rank) => rank >= 8 ? 20 : rank >= 5 ? 18 : 16;
        private static int FortressDuration(int rank) => rank >= 8 ? 15 : rank >= 5 ? 12 : 10;
        private static int FortressDodge(int rank) => rank >= 8 ? 13 : rank >= 5 ? 11 : 9;
        private static int FortressResistance(int rank) => rank >= 8 ? 19 : rank >= 5 ? 16 : 13;
        private static int FortressTargets(int rank) => rank >= 8 ? 4 : 3;
        private static int FortressPulseDamage(int level) => Pct(35 + 3 * Math.Max(1, level), 135);

        private int CurrentFortressTick(Stats player, int rank) =>
            KeystoneHitDamage(FortressPulseDamage(player.Level), 6, 18, rank, player, periodic: true, damageType: GameData.DamageType.Physical);

        private static int PreviewFortressTick(int level, int rank) =>
            Mathf.RoundToInt(Scale(FortressPulseDamage(level), DamagePercent(rank)) * KeystoneDamageScale(6, 18));
        private static int MountainWindow(int rank) => rank >= 10 ? 16 : rank >= 6 ? 14 : 12;
        private static float MountainImmunity(int rank) => rank >= 8 ? 1.8f : rank >= 2 ? 1.45f : 1.15f;
        private static int MountainCharges(int rank) => rank >= 8 ? 4 : 3;
        private static int MountainBlock(int rank) => rank >= 10 ? 60 : 50;
        private const int MountainCrack = 10;
        private const int MountainCrackDuration = 6;
        private const int MountainFracturedReflection = 25;
        private const int MountainReflectRank = 4;
        private static float MountainReflectionRate() => .14f * KeystoneDamageScale(14, 18);

        private static string DescribeDedicatedDefense(int branch, int node, int rank, int fortressTick)
        {
            if (IsAncientTotem(branch, node) || IsSeedRescue(branch, node)) return DescribeGroveProtection(branch, node, rank);
            if (IsAncientShell(branch, node))
                return $"Ward the selected ally for {AncientWardPercent}% of maximum health before modifiers and grant armor."
                    + $" When the primary ward breaks or expires, it shatters once. It deals {AncientShellBurstPercent}% of its initial HP capacity as base physical damage to each enemy within {AncientShellBurstRadius:0}m of that ally.";
            if (IsLivingFortress(branch, node))
                return $"Hold a fixed {FortressRadius:0}m circle for {ExtendBuff(FortressDuration(rank)):0.#}s. You and one nearby ally gain {StrengthenBuff(FortressGuard(rank))} guard points, +{StrengthenBuff(FortressDodge(rank))} dodge points, and +{StrengthenBuff(FortressResistance(rank))} to magic, elemental, poison, and void resistance while inside."
                    + $" Each shockwave deals {fortressTick} physical damage before mitigation to up to {FortressTargets(rank)} engaged enemies inside the circle, once per second."
                    + " Each enemy damaged by a shockwave grants mastery XP. Every mastery level adds 1 base damage per tick.";
            if (IsMountainHeart(branch, node))
                return $"Become immune for {MountainImmunity(rank):0.##}s, then block {MountainBlock(rank)}% of the next {MountainCharges(rank)} direct physical hits within the {ExtendBuff(MountainWindow(rank)):0.#}s protection window."
                    + (rank >= MountainReflectRank ? $" While active, reflect {MountainReflectionRate():0.#%} of direct incoming damage plus flat damage from mastery, Strength, and weapon damage as a physical tick." : "")
                    + (rank >= 6 ? $" Blocking a direct physical hit reduces the attacker's armor by {MountainCrack}% for {MountainCrackDuration}s." : "")
                    + (rank >= 10 ? $" Reflection deals {MountainFracturedReflection}% more damage to enemies that already had reduced armor." : "");
            return null;
        }

        private void PlaceLivingFortress(Stats player, Character selected, int rank)
        {
            var caster = player.Myself;
            var center = caster.transform.position;
            var other = selected != caster && Friendly(selected, caster)
                && (selected.transform.position - center).sqrMagnitude <= FortressRadius * FortressRadius
                ? selected : LowestAlly(caster, center, caster, FortressRadius);
            float duration = ExtendBuff(FortressDuration(rank));
            float expiry = Time.time + duration;
            livingFortress = (center, other, expiry, StrengthenBuff(FortressGuard(rank)), StrengthenBuff(FortressDodge(rank)),
                StrengthenBuff(FortressResistance(rank)), duration);
            ReportSpellResult("Living Fortress",
                $"raises a {duration:0.##}s circle with +{livingFortress.Guard} guard, +{livingFortress.Dodge} dodge, and +{livingFortress.Resist} to all resistances.");
            var tint = new Color(.82f, .73f, .40f);
            KeystoneAreaEffect.Spawn(center, FortressRadius, duration, KeystoneAreaEffect.Form.Fortress, tint, pulse: false);
            int pulse = FortressPulseDamage(player.Level);
            for (int second = 1; second <= Mathf.FloorToInt(duration); second++)
                Schedule(player, second, () =>
                {
                    if (livingFortress.Ends != expiry || !NearField(caster, center)) return;
                    var targets = EnemiesNear(caster, center, FortressRadius).Where(enemy => Engaged(enemy, caster))
                        .Take(FortressTargets(rank)).ToArray();
                    if (targets.Length == 0) return;
                    KeystoneVisuals.Wave(center, FortressRadius, tint, .07f, .4f);
                    foreach (var target in targets)
                        Hit(caster, target, pulse, type: GameData.DamageType.Physical, periodic: true,
                            spellName: "Living Fortress shockwave");
                });
        }

        private bool InLivingFortress(Character target, Character caster)
        {
            var field = livingFortress;
            return field.Ends > Time.time && (target == caster || target == field.Ally) && Friendly(target, caster)
                && (target.transform.position - field.Center).sqrMagnitude <= FortressRadius * FortressRadius;
        }

        private int FortressGuardFor(Character target, Character caster) => InLivingFortress(target, caster) ? livingFortress.Guard : 0;
        private int FortressDodgeFor(Character target, Character caster) => InLivingFortress(target, caster) ? livingFortress.Dodge : 0;
        private int FortressResistanceFor(Character target, Character caster) => InLivingFortress(target, caster) ? livingFortress.Resist : 0;

        private void CoverWithMountain(Stats player, int rank)
        {
            ClearMountainCover();
            var target = player.Myself;
            float now = Time.time;
            float duration = ExtendBuff(MountainWindow(rank));
            float immunity = MountainImmunity(rank);
            float expiry = now + duration;
            mountainCover = (target, expiry, now + immunity, MountainCharges(rank), rank, duration,
                KeystoneVisuals.MountainRockShell(target.transform, duration, immunity));
            ReportSpellResult("Mountain Heart", $"makes {player.MyName} immune for {immunity:0.##}s and blocks {MountainBlock(rank)}% of the next {MountainCharges(rank)} direct physical hits.");
            GrantDefensiveMasteryWard(target, AbilityKey(14, 18), duration);
            Schedule(player, duration, () =>
            {
                if (mountainCover.Ends == expiry) ClearMountainCover();
            });
        }

        private bool MountainImmune(Character target) => mountainCover.Ally == target && mountainCover.ImmuneUntil > Time.time;

        private void ClearMountainCover()
        {
            if (mountainCover.Visual != null)
            {
                mountainCover.Visual.SetActive(false);
                UnityEngine.Object.Destroy(mountainCover.Visual);
            }
            mountainCover = default;
        }

        private int UseMountainCover(Stats player, Character ally, Character attacker, int amount, bool physical)
        {
            var cover = mountainCover;
            if (ally != cover.Ally || cover.Ends <= Time.time || amount <= 0) return amount;
            bool immune = cover.ImmuneUntil > Time.time;
            bool direct = periodicHitDepth == 0;
            if (direct && cover.Rank >= MountainReflectRank && IsCombatNpc(attacker))
            {
                var (current, permanent) = LinearSpellMastery(AbilityKey(14, 18));
                bool cracked = ArmorCrackPercent(attacker.MyStats) > 0;
                float flat = 1f + current + permanent + PhysicalSpellFlat(player, periodic: true);
                int reflected = Mathf.RoundToInt((amount * MountainReflectionRate() + flat * KeystoneDamageScale(14, 18))
                    * (1f + WorldrootGameplay.PhysicalDamagePercent(player) / 100f)
                    * (1f + KeystoneSpellDamageBonus(14, 18, player, periodic: true) / 100f)
                    * (1f + RebirthBonuses.DamagePercent(player) / 100f)
                    * (cover.Rank >= 10 && cracked ? 1f + MountainFracturedReflection / 100f : 1f));
                if (reflected > 0) Schedule(player, .16f, () => Hit(player.Myself, attacker, reflected, canOpen: true,
                    type: GameData.DamageType.Physical, spellName: "Mountain Heart reflection", periodic: true,
                    masteryScaled: false), origin: (14, 18, cover.Rank));
            }
            if (cover.Rank >= 6 && physical && direct && IsCombatNpc(attacker))
                ArmorCrack(attacker, MountainCrack, MountainCrackDuration);
            if (immune)
            {
                ReportSpellResult("Mountain Heart", $"blocks {amount} damage through immunity.");
                return 0;
            }
            if (!physical || !direct) return amount;
            mountainCover.Charges--;
            if (mountainCover.Charges <= 0) ClearMountainCover();
            KeystoneParticles.Emit(ally.transform.position + Vector3.up * .55f, new Color(.76f, .62f, .36f),
                KeystoneParticles.Motion.Dust, 10, .8f, .45f);
            int blocked = Mathf.RoundToInt(amount * (MountainBlock(cover.Rank) / 100f));
            ReportSpellResult("Mountain Heart", $"blocks {blocked} physical damage ({cover.Charges - 1} charges left).");
            return amount - blocked;
        }
    }
}
