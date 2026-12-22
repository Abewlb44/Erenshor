using UnityEngine;

namespace AscendantRealms
{
    // Keystone pacing across the classes, set against the Reaver's 8–29s arts.
    //
    // Paladin: damage arts that recharged in 30s or more now recharge in 60% of the time, and each hit is scaled by the
    // same ratio, so their damage over time is unchanged. Heals and wards recharge in 70% of the time at full strength.
    // Arts already at 8–24s, auras, the banner and the vigil keep their timing.
    //
    // Druid (Atlas keystones): their hits already matched the Reaver's payoffs but came every 45s, so damage keystones
    // now recharge in half the time, companion keystones in 60% and support and control keystones in two thirds,
    // with the same power per cast. Summons and the automatic rescue keep their timing.
    internal sealed partial class FusionGameplay
    {
        private enum PaladinPacing { Keep, Damage, Support }

        private static PaladinPacing PacingOf(PaladinArt art) => art switch
        {
            PaladinArt.Rampart or PaladinArt.Dawnseal or PaladinArt.GuardiansResolve or PaladinArt.RestoringVow
                or PaladinArt.SharedSanctuary or PaladinArt.EverlastingLight => PaladinPacing.Support,
            PaladinArt.Verdict or PaladinArt.IronVigil or PaladinArt.SlashAndBash or PaladinArt.Judgment or PaladinArt.FaithAegis
                or PaladinArt.MeasuredMercy or PaladinArt.Consecration or PaladinArt.EnduringWard or PaladinArt.DawnsBlessing
                or PaladinArt.Daybreak or PaladinArt.CrescentRiposte or PaladinArt.MoonfallCleave or PaladinArt.PatientOrbit
                or PaladinArt.VowOfSteel or PaladinArt.KeepTheCandle or PaladinArt.SilverSanctuary or PaladinArt.CircleOfStone
                or PaladinArt.PiercingLight or PaladinArt.LightForTheWounded or PaladinArt.MindOfTheFirmament
                or PaladinArt.RadiantArsenal => PaladinPacing.Damage,
            _ => PaladinPacing.Keep
        };

        internal static float PaladinPacedRecharge(PaladinArt art)
        {
            float original = PaladinArts[(int)art].Recharge;
            return PacingOf(art) switch
            {
                PaladinPacing.Damage when original >= 30f => Mathf.Round(original * .6f),
                PaladinPacing.Support => Mathf.Round(original * .7f),
                _ => original
            };
        }

        // The share of its old per-hit damage a paced damage art deals, so damage over time is unchanged.
        internal static float PaladinPace(PaladinArt art) =>
            PacingOf(art) == PaladinPacing.Damage ? PaladinPacedRecharge(art) / PaladinArts[(int)art].Recharge : 1f;

        private static float KeystonePacedRecharge(int branch, int node, float original)
        {
            if (IsRebirthRescue(branch, node)) return original;
            return EndStars[branch, node - 18] switch
            {
                Ability.Summon => original,
                Ability.Strike or Ability.Field or Ability.Siphon => Mathf.Round(original * .5f),
                Ability.Companion => Mathf.Round(original * .6f),
                _ => Mathf.Round(original * 2f / 3f)
            };
        }
    }
}
