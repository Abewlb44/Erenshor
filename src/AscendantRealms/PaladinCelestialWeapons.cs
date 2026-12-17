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

        private static int OppositeMarkBonus(PaladinArt art, int rank) =>
            (IsCelestialCleave(art) ? 16 : 24) + 2 * PaladinTier(rank);
        private static float CelestialMarkDuration(int rank) => rank >= 4 ? 10f : 8f;
        private static int CelestialCleaveTargets(int rank) => rank >= 8 ? 4 : rank >= 4 ? 3 : 2;
        private static float CelestialCleaveRadius(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 5.2f : 4.6f) + (rank >= 2 ? .6f : 0f);
        private static int CelestialCleaveShare(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 52 : 60) + (rank >= 8 ? 8 : 0);
        private static float CelestialCleaveCriticalBonus(PaladinArt art, int rank) =>
            (art == PaladinArt.Daybreak ? .20f : .12f) + (rank >= 6 ? .12f : 0f);
        private static float CelestialCleaveStun(PaladinArt art, int rank) =>
            (art == PaladinArt.MoonfallCleave ? 1.25f : .85f) + (rank >= 6 ? .35f : 0f);
        private static int BashArmorBreak(int rank, bool opposed) => (rank >= 2 ? 8 : 5) + (opposed ? rank >= 6 ? 6 : 4 : 0);
        private static int CrescentArmorBreak(int rank) => rank >= 2 ? 6 : 4;
        private static int CrescentSlow(int rank) => rank >= 6 ? 32 : 22;

        private bool OppositeCelestialMark(Character enemy, bool lunar) =>
            HasPaladinMark(enemy) && paladinMarks[enemy].Lunar != lunar;

        private void ReleaseCelestialWeaponArt(Stats player, Character mainTarget, PaladinArt art, int rank)
        {
            if (!HasPaladinWeaponFor(art)) return;
            var caster = player.Myself;
            bool lunar = IsLunarWeapon(art), cleave = IsCelestialCleave(art);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            int power = ExpansionDamage(player, art, rank);
            bool awarded = false, primaryLanded = false, alternated = false, secondaryControl = false;

            void Strike(Character enemy, bool primary)
            {
                if (!CanOpenAgainst(enemy, caster) || !Visible(enemy)) return;
                bool opposed = OppositeCelestialMark(enemy, lunar);
                int amount = primary ? power : Pct(power, CelestialCleaveShare(art, rank));
                if (opposed) amount = Scale(amount, OppositeMarkBonus(art, rank));
                float bonusCritical = cleave ? CelestialCleaveCriticalBonus(art, rank) + (opposed ? .10f : 0f) : 0f;
                int damage = ExpansionHit(player, enemy, art, amount, resonance, award: !awarded, bonusCritical: bonusCritical);
                if (damage <= 0) return;
                awarded = true;
                CreditWeaponSealStrike(caster, enemy, damage);
                if (primary)
                {
                    primaryLanded = true;
                    alternated = opposed;
                }
                if (!PaladinTargetSurvives(enemy)) return;
                if (cleave)
                {
                    if (opposed && enemy.BossXp < 1f && (primary || rank >= 10 && !secondaryControl))
                    {
                        if (Stun(caster, enemy, CelestialCleaveStun(art, rank)) && !primary) secondaryControl = true;
                    }
                }
                else
                {
                    ArmorCrack(enemy, CrescentArmorBreak(rank), 5f);
                    ApplyShortSlow(enemy, CrescentSlow(rank), 4f);
                    if (opposed && rank >= 8) MarkTierExposure(enemy, rank >= 10 ? 8 : 5);
                }
                if (primary || rank >= 10 && opposed)
                    ApplyPaladinMark(enemy, lunar, CelestialMarkDuration(rank), name);
            }

            if (art == PaladinArt.SlashAndBash)
            {
                bool opposed = OppositeCelestialMark(mainTarget, lunar: false);
                int total = opposed ? Scale(power, OppositeMarkBonus(art, rank)) : power;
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
                            ArmorCrack(mainTarget, BashArmorBreak(rank, opposed), rank >= 8 ? 8f : 6f);
                            if (opposed && rank >= 10) TryTierInterrupt(caster, mainTarget);
                            ApplyPaladinMark(mainTarget, lunar: false, CelestialMarkDuration(rank), name);
                        }
                        GainConviction(caster, inCombat: true, CelestialMark.Sun, opposed ? 2 : 1);
                    });
                else if (opening > 0) GainConviction(caster, inCombat: true, CelestialMark.Sun);
                return;
            }

            Strike(mainTarget, primary: true);
            if (cleave)
            {
                float radius = CelestialCleaveRadius(art, rank);
                foreach (var enemy in TierEnemies(caster, mainTarget.transform.position, mainTarget, CelestialCleaveTargets(rank) - 1, radius))
                    Strike(enemy, primary: false);
            }
            if (primaryLanded)
                GainConviction(caster, inCombat: true, lunar ? CelestialMark.Moon : CelestialMark.Sun, alternated ? 2 : 1);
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
            string mark = lunar ? "Moonlit" : "Sunlit", opposite = lunar ? "Sunlit" : "Moonlit";
            int damage = ExpansionDamage(player, art, rank);
            string text = $"Requires {PaladinWeaponRequirement(art)}. "
                + (art == PaladinArt.SlashAndBash
                    ? $"Slash for {Pct(damage, 60):N0}, then bash for {damage - Pct(damage, 60):N0} physical damage before armor. A landed bash"
                    : $"Strike for {damage:N0} physical damage before armor. A landed primary hit")
                + $" applies {mark} for {CelestialMarkDuration(rank):0}s and builds one {(lunar ? "Moon" : "Sun")} orb. "
                + $"Hitting a {opposite} primary target deals {OppositeMarkBonus(art, rank)}% more damage and builds two orbs total.";
            if (cleave)
                return text + $"\nCleave up to {CelestialCleaveTargets(rank) - 1} engaged neighbors within {CelestialCleaveRadius(art, rank):0.#}m for {CelestialCleaveShare(art, rank)}% damage. "
                    + $"Critical hits gain +{CelestialCleaveCriticalBonus(art, rank):0.00}× damage, with another +0.10× against {opposite} targets. "
                    + $"Stuns an eligible {opposite} primary target for {CelestialCleaveStun(art, rank):0.##}s."
                    + (rank >= 10 ? "\nAlso flips opposing marks on cleaved enemies and can stun one of them." : "");
            if (lunar)
                return text + $"\nReduces armor by {CrescentArmorBreak(rank)}% for 5s and movement by {CrescentSlow(rank)}% for 4s."
                    + (rank >= 8 ? $" Against Sunlit, also exposes the target to {(rank >= 10 ? 8 : 5)}% more damage on the next group hit." : "");
            return text + $"\nThe bash always triggers the equipped shield’s bash proc and reduces armor by {BashArmorBreak(rank, false)}% for {(rank >= 8 ? 8 : 6)}s, or {BashArmorBreak(rank, true)}% against Moonlit."
                + (rank >= 10 ? " Against Moonlit, the bash also interrupts eligible casts." : "");
        }

        private static string[] CelestialWeaponMilestones(PaladinArt art) => art switch
        {
            PaladinArt.SlashAndBash => new[] { "Raise the bash’s armor break to 8%.", "Sunlit lasts 10s.", "The Moonlit combo breaks 6 extra armor percent.", "Armor break lasts 8s.", "The bash interrupts eligible casts on a Moonlit target." },
            PaladinArt.CrescentRiposte => new[] { "Raise the armor break to 6%.", "Moonlit lasts 10s.", "The movement slow rises to 32%.", "The Sunlit combo exposes the target to 5% more damage on the next group hit.", "The exposure rises to 8%." },
            _ => new[] { "Widen the cleave by 0.6m.", "Cleave a third enemy. Your mark lasts 10s.", "Gain another +0.12× critical damage and 0.35s of stun duration.", "Cleave a fourth enemy and raise secondary damage by 8 percentage points.", "Flip opposing marks on cleaved enemies and stun one eligible secondary target." }
        };
    }
}
