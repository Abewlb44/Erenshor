using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int PoisonEchoRank = 6;
        private const int TickLeechRank = 8;
        private const int TickLeechPercent = 3;
        private const float PoisonEchoCooldown = 6f;
        private const int PoisonEchoShare = 25;
        private float nextPoisonEcho;
        private int tickLeechRemainder;

        private static bool IsPoisonEcho(Spell spell) =>
            string.Equals(spell?.SpellName, "Weak Poison", StringComparison.OrdinalIgnoreCase);
        private static bool IsTickLeech(Spell spell) =>
            string.Equals(spell?.SpellName, "Arterial Decay", StringComparison.OrdinalIgnoreCase);

        private static string SelectedDotMilestoneText(Spell spell, int rank)
        {
            if (rank == PoisonEchoRank && IsPoisonEcho(spell))
                return $" Poison ticks can echo to up to two other engaged enemies within 6m for {PoisonEchoShare}% of actual tick damage each, once every {PoisonEchoCooldown:0}s.";
            if (rank == TickLeechRank && IsTickLeech(spell))
                return $" The DoT restores health equal to {TickLeechPercent}% of actual tick damage. Fractions carry to the next tick.";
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
            bool echo = IsPoisonEcho(spell);
            if (!echo && !IsTickLeech(spell) || !HasSpellTierNode(spell)) return;
            int rank = save.Rank(SpellKey(spell));
            if (echo)
            {
                if (rank < PoisonEchoRank || Time.time < game.nextPoisonEcho) return;
                var center = target.transform.position;
                var others = TierEnemies(caster, center, target.Myself, 2);
                int damage = (int)((long)dealt * PoisonEchoShare / 100);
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
            long total = (long)dealt * TickLeechPercent + game.tickLeechRemainder;
            game.tickLeechRemainder = (int)(total % 100);
            int before = caster.MyStats.CurrentHP;
            if (Heal(caster, (int)(total / 100), periodic: true, fromDamage: true))
                UpdateSocialLog.LogAdd(new ChatLogLine(
                    $"{spell.SpellName} leeches {caster.MyStats.CurrentHP - before} health.",
                    ChatLogLine.LogType.PlayerSpellResults, "green"));
        }
    }
}
