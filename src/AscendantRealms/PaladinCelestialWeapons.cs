using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static bool IsCelestialWeaponArt(PaladinArt art) =>
            art is PaladinArt.SlashAndBash or PaladinArt.CrescentRiposte or PaladinArt.Daybreak or PaladinArt.MoonfallCleave;

        private static bool IsCelestialCleave(PaladinArt art) => art is PaladinArt.Daybreak or PaladinArt.MoonfallCleave;
        private static bool IsLunarWeapon(PaladinArt art) => art is PaladinArt.CrescentRiposte or PaladinArt.MoonfallCleave;

        private static int CelestialWeaponBudget(PaladinArt art) => art switch
        {
            PaladinArt.SlashAndBash => 3150,
            PaladinArt.CrescentRiposte => 3500,
            PaladinArt.Daybreak => 2850,
            PaladinArt.MoonfallCleave => 2950,
            _ => 0
        };

        // Openers and Builders hit a Sundered enemy harder; Finishers rely on their orbs.
        private static int SunderedBonus(PaladinArt art, int rank) =>
            KeystoneJobs[(int)art].Role == PaladinRole.Finisher ? 0 : 12 + 2 * PaladinTier(rank) + (rank >= 4 ? 6 : 0);
        private static int CelestialCleaveTargets(int rank) => rank >= 8 ? 4 : rank >= 4 ? 3 : 2;
        private static float CelestialCleaveRadius(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 5.2f : 4.6f) + (rank >= 2 ? .6f : 0f);
        private static int CelestialCleaveShare(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 52 : 60) + (rank >= 8 ? 8 : 0);
        private static float CelestialCleaveCriticalBonus(PaladinArt art, int rank) =>
            (art == PaladinArt.Daybreak ? .20f : .12f) + (rank >= 6 ? .12f : 0f);
        private static float CelestialCleaveStun(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 1.25f : .85f) + (rank >= 6 ? .35f : 0f);
        private static int BashArmorBreak(int rank, bool sundered) => (rank >= 2 ? 8 : 5) + (sundered ? rank >= 6 ? 6 : 4 : 0);
        private static int CrescentArmorBreak(int rank) => rank >= 2 ? 6 : 4;
        private static int CrescentSlow(int rank) => rank >= 6 ? 32 : 22;

        private void ReleaseCelestialWeaponArt(Stats player, Character mainTarget, PaladinArt art, int rank)
        {
            if (!HasPaladinWeaponFor(art)) return;
            var caster = player.Myself;
            bool cleave = IsCelestialCleave(art);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            int power = ExpansionDamage(player, art, rank);
            bool awarded = false, secondaryControl = false;

            void Strike(Character enemy, bool primary)
            {
                if (!CanOpenAgainst(enemy, caster) || !Visible(enemy)) return;
                bool sundered = HasSunder(enemy);
                int amount = primary ? power : Pct(power, CelestialCleaveShare(art, rank));
                if (sundered) amount = Scale(amount, SunderedBonus(art, rank));
                float bonusCritical = cleave ? CelestialCleaveCriticalBonus(art, rank) + (sundered ? .10f : 0f) : 0f;
                int damage = ExpansionHit(player, enemy, art, amount, resonance, award: !awarded, bonusCritical: bonusCritical);
                if (damage <= 0) return;
                awarded = true;
                CreditWeaponSealStrike(caster, enemy, damage);
                if (!PaladinTargetSurvives(enemy)) return;
                if (cleave)
                {
                    if (sundered && enemy.BossXp < 1f && (primary || rank >= 10 && !secondaryControl))
                    {
                        if (Stun(caster, enemy, CelestialCleaveStun(art, rank)) && !primary) secondaryControl = true;
                    }
                }
                else
                {
                    ArmorCrack(enemy, CrescentArmorBreak(rank), 5f);
                    ApplyShortSlow(enemy, CrescentSlow(rank), 4f);
                    if (sundered && rank >= 8) MarkTierExposure(enemy, rank >= 10 ? 8 : 5);
                }
            }

            if (art == PaladinArt.SlashAndBash)
            {
                bool sundered = HasSunder(mainTarget);
                int total = sundered ? Scale(power, SunderedBonus(art, rank)) : power;
                int slash = Pct(total, 60);
                int opening = ExpansionHit(player, mainTarget, art, slash, resonance);
                if (opening > 0) CreditWeaponSealStrike(caster, mainTarget, opening);
                if (PaladinTargetSurvives(mainTarget))
                    Schedule(player, .23f, () =>
                    {
                        if (!caster.Alive || !HasPaladinWeaponFor(art) || !OwnPaladinArt(art)
                            || !PaladinTargetSurvives(mainTarget) || !Near(caster, mainTarget, PaladinRange(art, player))
                            || !Visible(mainTarget)) return;
                        KeystoneVisuals.PaladinBashFollowThrough(caster);
                        int landed = ExpansionHit(player, mainTarget, art, total - slash, resonance, award: opening <= 0);
                        if (landed <= 0) return;
                        TriggerSlashAndBashShieldProc(caster, mainTarget);
                        CreditWeaponSealStrike(caster, mainTarget, landed);
                        if (PaladinTargetSurvives(mainTarget))
                        {
                            ArmorCrack(mainTarget, BashArmorBreak(rank, sundered), rank >= 8 ? 8f : 6f);
                            if (sundered && rank >= 10) TryTierInterrupt(caster, mainTarget);
                        }
                    });
                return;
            }

            Strike(mainTarget, primary: true);
            if (cleave)
            {
                float radius = CelestialCleaveRadius(art, rank);
                foreach (var enemy in TierEnemies(caster, mainTarget.transform.position, mainTarget, CelestialCleaveTargets(rank) - 1, radius))
                    Strike(enemy, primary: false);
            }
        }

        private static void TriggerSlashAndBashShieldProc(Character caster, Character target)
        {
            var shield = caster.MyStats.MyInv?.OH?.MyItem;
            if (shield == null || !shield.Shield || shield.WeaponProcOnHit == null || target == null || target.MyStats == null) return;
            bool started = caster.MySpells.StartSpellFromProc(shield.WeaponProcOnHit, target.MyStats, .1f, false, 1f);
#if PALADIN_FIXTURE
            observeSlashAndBashProc?.Invoke(shield.WeaponProcOnHit, target, started);
#endif
        }

        private string CelestialWeaponDescription(PaladinArt art, int rank, Stats player)
        {
            bool lunar = IsLunarWeapon(art), cleave = IsCelestialCleave(art);
            int damage = ExpansionDamage(player, art, rank);
            string text = $"Requires {PaladinWeaponRequirement(art)}. "
                + (art == PaladinArt.SlashAndBash
                    ? $"Slash for {Pct(damage, 60):N0}, then bash for {damage - Pct(damage, 60):N0} physical damage before armor."
                    : $"Strike for {damage:N0} physical damage before armor.")
                + (cleave ? "" : $" Deals {SunderedBonus(art, rank)}% more to a Sundered enemy.");
            if (cleave)
                return text + $"\nCleave up to {CelestialCleaveTargets(rank) - 1} engaged neighbors within {CelestialCleaveRadius(art, rank):0.#}m for {CelestialCleaveShare(art, rank)}% damage. "
                    + $"Critical hits gain +{CelestialCleaveCriticalBonus(art, rank):0.00}× damage, with another +0.10× against Sundered enemies. "
                    + $"Stuns an eligible primary target that was already Sundered for {CelestialCleaveStun(art, rank):0.##}s."
                    + (rank >= 10 ? "\nCan also stun one Sundered enemy caught in the cleave." : "");
            if (lunar)
                return text + $"\nReduces armor by {CrescentArmorBreak(rank)}% for 5s and movement by {CrescentSlow(rank)}% for 4s."
                    + (rank >= 8 ? $" A Sundered enemy is also exposed: the next group hit deals {(rank >= 10 ? 8 : 5)}% more." : "");
            return text + $"\nThe bash always triggers the equipped shield’s bash proc and reduces armor by {BashArmorBreak(rank, false)}% for {(rank >= 8 ? 8 : 6)}s, or {BashArmorBreak(rank, true)}% on a Sundered enemy."
                + (rank >= 10 ? " It also interrupts a Sundered enemy’s eligible casts." : "");
        }

        private static string[] CelestialWeaponMilestones(PaladinArt art) => art switch
        {
            PaladinArt.SlashAndBash => new[] { "Raise the bash’s armor break to 8%.", "Deal 6 percentage points more to Sundered enemies.", "Break 6 extra armor percent on a Sundered enemy.", "Armor break lasts 8s.", "The bash interrupts a Sundered enemy’s eligible casts." },
            PaladinArt.CrescentRiposte => new[] { "Raise the armor break to 6%.", "Deal 6 percentage points more to Sundered enemies.", "The movement slow rises to 32%.", "Expose a Sundered enemy to 5% more damage on the next group hit.", "The exposure rises to 8%." },
            _ => new[] { "Widen the cleave by 0.6m.", "Cleave a third enemy.", "Gain another +0.12× critical damage and 0.35s of stun duration.", "Cleave a fourth enemy and raise secondary damage by 8 percentage points.", "Also stun one Sundered enemy caught in the cleave." }
        };
    }
}
