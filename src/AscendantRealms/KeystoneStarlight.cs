using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int StarlightPower = 106;
        private const float StarlightWindow = 8f;
        private const float StarlightPinDuration = 1f;
        private const int StarlightFragmentCount = 10;
        private const int ConvergenceDrain = 40;
        private const int ConvergenceDrainCap = 60;
        private int starlightRefundRank;

        private static bool IsStarlightArrow(int branch, int node) => (branch, node) == (8, 19);
        private static int StarlightDrain(int rank) => 120 + 8 * rank;
        private static int StarlightDrainCap(int rank) => 120 + 8 * rank;
        private static int StarlightManaShare(int maxMana, int perThousand) =>
            (int)(Math.Max(0, maxMana) * (long)perThousand / 1000);
        private static int StarlightRefundPercent(int rank) => rank >= 8 ? 16 : 12;
        private static int StarlightRefundCap(int rank) => rank >= 8 ? 12 : 8;

        private static string DescribeStarlight(int rank, int impact)
        {
            string shot = $"Fire an arrow for {impact} magic damage. Each surviving enemy damaged by the arrow or a rank bounce loses up to {StarlightDrain(rank) / 10f:0.#}% of its maximum mana."
                + $" The drain per enemy is limited to {StarlightDrainCap(rank) / 10f:0.#}% of your maximum mana. You recover half the mana drained. The return arc on the original enemy adds only damage."
                + $" Start this cast while Grand Convergence binds the primary enemy to split the landed arrow into {StarlightFragmentCount} rising arrows. The volley pins a susceptible target for {StarlightPinDuration:0}s and drains an additional {ConvergenceDrain / 10f:0.#}% of its maximum mana once, capped at {ConvergenceDrainCap / 10f:0.#}% of your maximum mana.";
            return rank < 5 ? shot : shot +
                $" If the initial target has no mana, your next completed native Arcane damage spell within {StarlightWindow:0}s refunds {StarlightRefundPercent(rank)}% of its cost, up to {StarlightRefundCap(rank)} mana. A cast using Lunar Cycle saves this charge for later.";
        }

        private bool HasStarlightConvergence(Character caster, Character enemy) =>
            enemy != null && enemyDebuffs.TryGetValue((enemy, EnemyDebuff.ConvergenceBind), out var bind)
            && bind.Ends > Time.time && bind.Effect.Owner == caster;

        private void ReleaseStarlight(Stats player, Character enemy, int rank, int damage, bool convergenceCombo)
        {
            var caster = player.Myself;
            var tint = AtlasNodeArt.Tint(8);
            KeystoneVisuals.StarlightTrail(Elevated(caster), Elevated(enemy), tint);
            PlayKeystoneAccent(Technique.Arrow, enemy.transform.position);
            int dealt = Hit(caster, enemy, Pct(damage, StarlightPower), canOpen: true, type: GameData.DamageType.Magic);
            if (dealt <= 0) return;
            DrainStarlightMana(player, enemy, rank, primary: true);
            if (!convergenceCombo || !enemy.Alive) return;

            ClearEnemyDebuff(enemy, EnemyDebuff.ConvergenceBind);
            KeystoneVisuals.StarlightArrowBurst(Elevated(enemy), tint, StarlightFragmentCount);
            PlayKeystoneAccent(Technique.Comet, enemy.transform.position, gain: .54f);
            TryKeystoneRoot(caster, enemy, StarlightPinDuration, EnemyDebuff.StarlightPin);
            DrainStarlightMana(player, enemy, ConvergenceDrain, ConvergenceDrainCap, "Starlight Arrow · Convergence");
        }

        private void DrainStarlightMana(Stats player, Character enemy, int rank, bool primary = false)
        {
            if (!enemy.Alive) return;
            int drained = DrainStarlightMana(player, enemy, StarlightDrain(rank), StarlightDrainCap(rank), "Starlight Arrow");
            if (drained == 0 && primary && enemy.MyStats.CurrentMana <= 0 && rank >= 5)
            {
                starlightRefundRank = rank;
                Grant(player.Myself, Boon.Starlight, StarlightWindow);
            }
        }

        private static int DrainStarlightMana(Stats player, Character enemy, int perThousand, int capPerThousand, string source)
        {
            var caster = player.Myself;
            var tint = AtlasNodeArt.Tint(8);
            var target = enemy.MyStats;
            int drained = Math.Min(Math.Max(0, target.CurrentMana), Math.Min(StarlightManaShare(target.GetCurrentMaxMana(), perThousand),
                StarlightManaShare(player.GetCurrentMaxMana(), capPerThousand)));
            if (drained <= 0) return 0;
            target.CurrentMana -= drained;
            ReportSpellResult(source, $"drains {drained} mana from {target.MyName}.");
            RestoreMana(player, drained / 2, source);
            KeystoneVisuals.StarlightTrail(Elevated(enemy), Elevated(caster),
                Color.Lerp(tint, new Color(.56f, .94f, 1f), .55f), returnFlow: true);
            return drained;
        }

        private void RefundStarlight(ResolveFrame frame)
        {
            if (!HasBoon(frame.Caster, Boon.Starlight) || frame.Spell.WornEffect
                || !IsDamageSpell(frame.Spell) || SpellConstellations.For(frame.Spell).Branch != 8) return;
            var stats = frame.Caster.MyStats;
            int spent = frame.StartingCasterMana - stats.CurrentMana;
            if (spent <= 0) return;

            boons.Remove((frame.Caster, Boon.Starlight));
            int refund = Math.Min(StarlightRefundCap(starlightRefundRank),
                Mathf.FloorToInt(spent * (StarlightRefundPercent(starlightRefundRank) / 100f)));
            if (refund <= 0) return;
            RestoreMana(stats, refund, "Starlight Arrow");
            KeystoneVisuals.SpringRipple(frame.Caster.transform.position, AtlasNodeArt.Tint(8), 1.15f);
        }
    }
}
