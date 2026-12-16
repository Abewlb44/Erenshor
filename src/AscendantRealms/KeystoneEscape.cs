using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float EclipseRadius = 5f;
        private const int EclipseThreshold = 30;
        private const int EclipseAbsorbPercent = 35;
        private const int EclipseCounterMultiplier = 15;
        private const int EclipseBaseCounterCap = 1650;
        private const int EclipseDamagePerFusionRank = 10;
        private const int EclipseBranch = 10;
        private const int EclipseNode = 18;
        private const int HorizonNode = 19;
        private Character veilAlly;
        internal const string VeilMasteryKey = "ability_7_18";
        private bool veilPhaseReady;
        private const int VeilPhaseThreshold = 8;
        private const int VeilPhaseAbsorb = 60;
        private const int VeilPhaseHealthCap = 18;
        private const int SpiritPhaseAbsorb = 75;
        private const int SpiritPhaseHealthCap = 24;
        private int veilSpeed, veilGuard, veilDodge;
        private int periodicHitDepth;
        private bool periodicKeystoneHit;
        private (Vector3 Center, float End, float Duration, int CounterCap, int Rank, int Threshold, long IncomingDamage, KeystoneAreaEffect Visual) eclipse;

        private static bool IsVeil(int branch, int node) => (branch, node) == (7, 18);
        private static bool IsTotalEclipse(int branch, int node) => (branch, node) == (EclipseBranch, EclipseNode);
        private static bool IsDarkHorizon(int branch, int node) => (branch, node) == (EclipseBranch, HorizonNode);
        private static float EclipseDamageMultiplier(int branch, int node) =>
            IsDarkHorizon(branch, node) ? 1.5f : 1f;

        private static int PreviewEclipseFlatDamage(int branch, int node, int rank) =>
            Mathf.RoundToInt(EclipseDamagePerFusionRank * rank * (1f + KeystonePotencyPercent(branch, node) / 100f)
                * (1f + DamagePercent(rank) / 100f) * ConstellationDamageMultiplier(branch) * EclipseDamageMultiplier(branch, node)
                * KeystoneDamageScale(branch, node));

        private static int EclipseCounterCap(int rank) => Scale(EclipseBaseCounterCap, DamagePercent(rank));
        private static int CurrentEclipseCounterCap(Stats player, int rank) =>
            Scale(EclipseCounterCap(rank), WorldrootGameplay.SpellSchoolDamage(player, AtlasStat.VoidDamage));
        private static int VeilSpeed(int rank) => rank >= 10 ? 58 : rank >= 6 ? 52 : rank >= 2 ? 46 : 40;
        private static int VeilGuard(int rank) => rank >= 10 ? 42 : rank >= 6 ? 38 : rank >= 2 ? 33 : 29;
        private static int VeilDodge(int rank) => rank >= 10 ? 22 : rank >= 6 ? 18 : rank >= 2 ? 15 : 12;
        private static float VeilDuration(int rank) => rank >= 8 ? 16f : rank >= 4 ? 14f : 12f;
        private static int VeilArmorPreview() => ArmorBuffPreview(0, VeilMasteryKey);
        private int VeilArmor(Character ally) => HasBoon(ally, Boon.Veil) ? boons[(ally, Boon.Veil)].Potency : 0;
        private static int EclipseDuration(int rank) => rank >= 8 ? 6 : 5;

        private static string DescribeEscape(int branch, int node, int rank, int counterCap)
        {
            if (IsVeil(branch, node))
                return $"Give the selected ally +{StrengthenBuff(VeilSpeed(rank))}% movement speed, +{StrengthenBuff(VeilGuard(rank))} guard points, and +{StrengthenBuff(VeilDodge(rank))} dodge points for {ExtendBuff(VeilDuration(rank)):0.#}s."
                    + $" The first hostile direct hit that would remove at least {VeilPhaseThreshold}% of maximum HP is reduced by {VeilPhaseAbsorb}%, up to {VeilPhaseHealthCap}% of maximum HP prevented."
                    + $" With Spirit Return active, this rises to {SpiritPhaseAbsorb}% of the hit, up to {SpiritPhaseHealthCap}% of maximum HP."
                    + $" Each direct enemy hit on the buffed ally grants mastery XP. Each earned mastery level adds 1 base AC for the duration. Current bonus: +{VeilArmorPreview()} AC.";
            return $"Place a fixed {EclipseRadius:0}m field at the selected ally's position for {EclipseDuration(rank)}s. It absorbs {EclipseAbsorbPercent}% of each hostile direct hit on allies inside, after other wards."
                + $" When those hits total {EclipseThreshold}% of your maximum HP before Eclipse absorbs damage, the field ends and counters for {EclipseCounterMultiplier} times their combined damage, up to {counterCap:N0} total Void damage."
                + " The counter is divided evenly among engaged enemies within the field, including the attacker if they are inside.";
        }

        private void InstallEscapeHooks()
        {
            foreach (string method in new[] { "LandMovement", "WaterMovement" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerControl), method, System.Type.EmptyTypes),
                    transpiler: PatchMethod(nameof(ApplyCombatMovementSpeed)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.TickEffects), new[] { typeof(bool) }),
                prefix: PatchMethod(nameof(EnterPeriodicHits)), finalizer: PatchMethod(nameof(LeavePeriodicHits)));
        }

        private static void EnterPeriodicHits(out FusionGameplay __state)
        {
            __state = active;
            if (__state != null) __state.periodicHitDepth++;
        }

        private static void LeavePeriodicHits(FusionGameplay __state)
        {
            if (__state != null) __state.periodicHitDepth--;
        }

        private void ReleaseVeil(Character ally, int rank)
        {
            if (veilAlly != null) boons.Remove((veilAlly, Boon.Veil));
            veilAlly = ally;
            veilPhaseReady = true;
            veilSpeed = StrengthenBuff(VeilSpeed(rank));
            veilGuard = StrengthenBuff(VeilGuard(rank));
            veilDodge = StrengthenBuff(VeilDodge(rank));
            float duration = ExtendBuff(VeilDuration(rank));
            Grant(ally, Boon.Veil, duration, VeilArmorPreview());
            KeystoneVisuals.GroundPulse(ally.transform.position, KeystoneVisuals.ColorFor("Drowse"), 1.65f,
                KeystoneParticles.Motion.Stars);
        }

        private int InterceptVeil(Character recipient, Character enemy, int damage)
        {
            if (!veilPhaseReady || recipient != veilAlly || !HasBoon(recipient, Boon.Veil)
                || recipient.Invulnerable || !IsCombatNpc(enemy)
                || damage < Pct(recipient.MyStats.CurrentMaxHP, VeilPhaseThreshold)) return damage;
            bool spirit = HasBoon(recipient, Boon.SpiritReturn);
            int stopped = Mathf.Min(Pct(damage, spirit ? SpiritPhaseAbsorb : VeilPhaseAbsorb),
                Pct(recipient.MyStats.CurrentMaxHP, spirit ? SpiritPhaseHealthCap : VeilPhaseHealthCap));
            veilPhaseReady = false;
            KeystoneVisuals.GroundPulse(recipient.transform.position, KeystoneVisuals.ColorFor("Drowse"), 2.1f,
                KeystoneParticles.Motion.Stars);
            ReportSpellResult("Beyond the Veil", $"phases out {stopped} incoming damage for {recipient.MyStats.MyName}"
                + (spirit ? " with Spirit Return." : "."));
            return damage - stopped;
        }

        private void OpenEclipse(Stats player, Character ally, int rank)
        {
            ClearEclipse();
            var center = ally.transform.position;
            int duration = EclipseDuration(rank);
            var visual = KeystoneAreaEffect.Spawn(center, EclipseRadius, duration,
                KeystoneAreaEffect.Form.Eclipse, KeystoneVisuals.ColorFor("Comet"), pulse: false);
            int threshold = (int)(((long)player.CurrentMaxHP * EclipseThreshold + 99) / 100);
            eclipse = (center, Time.time + duration, duration, EclipseCounterCap(rank), rank, threshold, 0, visual);
            GrantDefensiveMasteryWard(ally, AbilityKey(EclipseBranch, EclipseNode), duration);
        }

        private bool InEclipse(Character target) => eclipse.End > Time.time && target != null
            && (target.transform.position - eclipse.Center).sqrMagnitude <= EclipseRadius * EclipseRadius;

        private void ClearEclipse()
        {
            if (eclipse.Visual != null) Object.Destroy(eclipse.Visual.gameObject);
            eclipse = default;
        }

        private int InterceptEclipse(Stats player, Character recipient, Character enemy, int damage)
        {
            var caster = player.Myself;
            if (!InEclipse(recipient) || recipient.Invulnerable || !Friendly(recipient, caster)
                || damage <= 0 || !CanOpenAgainst(enemy, caster))
                return damage;

            int absorbed = Pct(damage, EclipseAbsorbPercent);
            eclipse.IncomingDamage += damage;
            ReportSpellResult("Total Eclipse", $"intercepts {absorbed} damage for {recipient.MyStats.MyName}.");
            if (eclipse.IncomingDamage < eclipse.Threshold) return damage - absorbed;

            int counter = Scale((int)System.Math.Min(eclipse.IncomingDamage * EclipseCounterMultiplier, eclipse.CounterCap),
                WorldrootGameplay.SpellSchoolDamage(player, AtlasStat.VoidDamage));
            var center = eclipse.Center;
            int rank = eclipse.Rank;
            ClearEclipse();
            KeystoneVisuals.GroundPulse(center, KeystoneVisuals.ColorFor("Comet"), EclipseRadius,
                KeystoneParticles.Motion.Stars);
            PlayKeystoneAccent(Technique.Spores, center);

            Schedule(player, 0f, () =>
            {
                if (!caster.Alive) return;
                var targets = EnemiesNear(caster, center, EclipseRadius)
                    .Where(target => target == enemy || Engaged(target, caster))
                    .OrderByDescending(target => target == enemy).ToArray();
                if (targets.Length == 0) return;
                int share = counter / targets.Length;
                int remainder = counter % targets.Length;
                for (int i = 0; i < targets.Length; i++)
                    Hit(caster, targets[i], share + (i < remainder ? 1 : 0), canOpen: targets[i] == enemy,
                        type: GameData.DamageType.Void, spellName: "Total Eclipse counter", masteryScaled: false);
            }, origin: (EclipseBranch, EclipseNode, rank));
            return damage - absorbed;
        }
    }
}
