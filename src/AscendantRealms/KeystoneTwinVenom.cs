using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class TwinLink
        {
            internal readonly Character Primary, Secondary;
            internal readonly int Damage, Rank;
            internal readonly float Range;
            internal int Charges;
            internal float NextPulse;

            internal TwinLink(Character primary, Character secondary, int damage, float range, int charges, int rank)
            {
                Primary = primary;
                Secondary = secondary;
                Damage = damage;
                Range = range;
                Charges = charges;
                Rank = rank;
            }
        }

        private void StartTwinVenom(Stats player, Character primary, int rank, (int Direct, int Periodic) power)
        {
            var caster = player.Myself;
            int cast = ++twinVenomCast;
            var tint = KeystoneVisuals.ColorFor("Spores");
            twinTether = null;
            boons.Remove((caster, Boon.TwinTether));
            if (Hit(caster, primary, Pct(power.Direct, TwinImpact), canOpen: true, type: GameData.DamageType.Poison) <= 0
                || !primary.Alive) return;
            MarkEnemyDebuff(primary, EnemyDebuff.Venom, 6.2f);

            var secondary = EnemiesNear(caster, primary.transform.position, TwinMarkRange)
                .FirstOrDefault(candidate => candidate != primary && Engaged(candidate, caster) && ClearJump(primary, candidate));
            if (secondary != null)
            {
                twinTether = new TwinLink(primary, secondary, Pct(power.Direct, TwinSecondary(rank)),
                    TwinLinkRange(rank), TwinCharges(rank), rank);
                Grant(caster, Boon.TwinTether, TwinWindow);
                KeystoneVisuals.Bolt(Elevated(primary), Elevated(secondary), tint, .065f);
            }

            for (int tick = 1; tick <= 3; tick++)
                Schedule(player, tick * 2f, () =>
                {
                    if (cast != twinVenomCast || !WoundTickEligible(caster, primary, 17)) return;
                    KeystoneParticles.Emit(primary.transform.position, tint, KeystoneParticles.Motion.Spores, 12, 1.3f, .65f);
                    Hit(caster, primary, Pct(power.Periodic, TwinPrimary), type: GameData.DamageType.Poison, periodic: true);
                });
        }

        private static bool TwinLinkIntact(Character caster, TwinLink link) =>
            WoundTickEligible(caster, link.Primary, 17) && WoundTickEligible(caster, link.Secondary, 17)
            && Near(link.Primary, link.Secondary, link.Range) && ClearJump(link.Primary, link.Secondary);

        private void TriggerTwinVenom(Stats player, Character struck)
        {
            var link = twinTether;
            var caster = player.Myself;
            if (link == null || link.Charges <= 0 || !HasBoon(caster, Boon.TwinTether) || Time.time < link.NextPulse
                || (struck != link.Primary && struck != link.Secondary) || !TwinLinkIntact(caster, link)) return;

            var other = struck == link.Primary ? link.Secondary : link.Primary;
            link.NextPulse = Time.time + TwinInterval;
            if (--link.Charges == 0) boons.Remove((caster, Boon.TwinTether));
            Schedule(player, 0f, () =>
            {
                if (twinTether != link || !TwinLinkIntact(caster, link)) return;
                var tint = KeystoneVisuals.ColorFor("Spores");
                KeystoneVisuals.Bolt(Elevated(struck), Elevated(other), tint, .07f);
                KeystoneParticles.Emit(other.transform.position, tint, KeystoneParticles.Motion.Spores, 10, 1.1f, .65f);
                Hit(caster, other, link.Damage, type: GameData.DamageType.Poison, spellName: "Twin Venom link");
            }, origin: (17, 18, link.Rank));
        }

        private string TwinVenomHint() => twinTether == null ? "Twin Venom"
            : $"Twin Venom\n{twinTether.Charges} linked hits remaining. Hit either marked enemy to send poison across the link.";
    }
}
