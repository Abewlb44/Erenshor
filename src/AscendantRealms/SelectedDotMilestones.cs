using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int PoisonEchoRank = 6;
        private const int TickLeechRank = 8;
        private const float PoisonEchoCooldown = 6f;
        private float nextPoisonEcho;
        private int tickLeechRemainder;

        private static int PoisonEchoShare(Spell spell) => spell?.Id switch
        {
            "4259300" => 25, // Weak Poison
            "1802112" => 35, // Toxicity
            "18271806" => 45, // Melting Bones
            _ => 0
        };

        private static int PoisonEchoTargets(Spell spell, int rank) =>
            rank >= 10 && PoisonEchoShare(spell) > 25 ? 3 : 2;

        private static int TickLeechPercent(Spell spell) => spell?.Id switch
        {
            "41995980" => 3, // Arterial Decay
            "1519210" => 5, // Internal Rot
            _ => 0
        };

        private const int ToxicityResistanceLoss = 4;
        private const int MeltingBonesResistanceLoss = 6;

        private static float PoisonExposureDuration(int rank) => rank >= 8 ? 8f : 5f;

        private static string SelectedDotMilestoneText(Spell spell, int rank)
        {
            int echo = PoisonEchoShare(spell);
            int leech = TickLeechPercent(spell);
            if (echo > 25 && (rank == 4 || rank == 8))
            {
                int loss = echo == 35 ? ToxicityResistanceLoss : MeltingBonesResistanceLoss;
                return $" Poison ticks reduce poison resistance by up to {loss} points for {PoisonExposureDuration(rank):0}s. Only the strongest poison exposure applies.";
            }
            if (rank == PoisonEchoRank && echo > 0)
                return $" Poison ticks can echo to up to two other engaged enemies within 6m for {echo}% of actual tick damage each, once every {PoisonEchoCooldown:0}s.";
            if (rank == 10 && echo > 25)
                return " The poison echo can hit a third nearby enemy.";
            if (rank == TickLeechRank && leech > 0)
                return $" The DoT restores health equal to {leech}% of actual tick damage. Fractions carry to the next tick.";
            return "";
        }

        internal static void ApplySelectedDotMilestones(StatusEffect status, Character caster, Stats target, int dealt)
        {
            var game = active;
            if (game == null || game.addedDamage || dealt <= 0 || target?.Myself == null
                || caster != GameData.PlayerStats?.Myself || caster == null || !caster.Alive || status?.Effect == null) return;
            var save = game.GetLedger(caster.MyStats);
            if (save == null) return;
            var spell = game.OriginOf(status, save);
            int echo = PoisonEchoShare(spell);
            int leech = TickLeechPercent(spell);
            if ((echo == 0 && leech == 0) || !HasSpellTierNode(spell)) return;
            int rank = save.Rank(SpellKey(spell));
            if (echo > 0)
            {
                if (rank >= 4 && echo > 25)
                    game.MarkEnemyDebuff(target.Myself, echo == 35 ? EnemyDebuff.ToxicityResistance : EnemyDebuff.MeltingBonesResistance,
                        PoisonExposureDuration(rank), spell.SpellName);
                if (rank < PoisonEchoRank || Time.time < game.nextPoisonEcho) return;
                var center = target.transform.position;
                var others = TierEnemies(caster, center, target.Myself, PoisonEchoTargets(spell, rank));
                int damage = (int)((long)dealt * echo / 100);
                if (damage == 0 || others.Length == 0) return;
                game.nextPoisonEcho = Time.time + PoisonEchoCooldown;
                foreach (var other in others)
                {
                    if (game.Hit(caster, other, damage, type: status.Effect.MyDamageType,
                        spellName: spell.SpellName + " echo", periodic: true, masteryScaled: false) > 0)
                        KeystoneVisuals.Bolt(center + Vector3.up, Elevated(other), KeystoneVisuals.ColorFor("Spores"), .08f);
                }
                return;
            }
            if (rank < TickLeechRank) return;
            if (caster.MyStats.CurrentHP >= caster.MyStats.CurrentMaxHP)
            {
                game.tickLeechRemainder = 0;
                return;
            }
            long total = (long)dealt * leech + game.tickLeechRemainder;
            game.tickLeechRemainder = (int)(total % 100);
            int before = caster.MyStats.CurrentHP;
            if (Heal(caster, (int)(total / 100), periodic: true, fromDamage: true))
                UpdateSocialLog.LogAdd(new ChatLogLine(
                    $"{spell.SpellName} leeches {caster.MyStats.CurrentHP - before} health.",
                    ChatLogLine.LogType.PlayerSpellResults, "green"));
        }
    }
}
