using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string TangleId = "21999831";
        private const int TangleResistanceLoss = 8;
        private const float TangleSpreadRadius = 6f;
        private const float TangleSpreadRoot = 2.5f;

        private static bool IsTangle(Spell spell) => SpellKey(spell) == "spell_" + TangleId;
        private static int TangleExtraTargets(int rank) => rank >= 10 ? 3 : rank >= 6 ? 2 : rank >= 2 ? 1 : 0;
        private static float TangleResistanceSeconds(int rank) => rank >= 8 ? 9f : 6f;

        private void ApplyTangleTier(Stats player, Character primary, int rank)
        {
            var caster = player.Myself;
            if (!Engaged(primary, caster) || primary.Invulnerable || !primary.MyStats.Rooted) return;
            if (rank >= 4) MarkEnemyDebuff(primary, EnemyDebuff.TangleResistance, TangleResistanceSeconds(rank), "Tangle");
            int remaining = TangleExtraTargets(rank);
            foreach (var target in TierEnemies(caster, primary.transform.position, primary, int.MaxValue, TangleSpreadRadius))
            {
                if (target.Invulnerable || !TryKeystoneRoot(caster, target, TangleSpreadRoot, EnemyDebuff.Root)) continue;
                KeystoneVisuals.GraspingBramble(target.transform, KeystoneVisuals.ColorFor("Bramble"), TangleSpreadRoot);
                if (rank >= 4) MarkEnemyDebuff(target, EnemyDebuff.TangleResistance, TangleResistanceSeconds(rank), "Tangle");
                if (--remaining == 0) break;
            }
        }

        private static AtlasTextSection TangleMilestones(int rank, bool nodeOwned) => KeystoneMilestoneRows(new[]
        {
            $"When your root lands, also root one engaged enemy within {TangleSpreadRadius:0}m of the target for {TangleSpreadRoot:0.#}s.",
            $"Tangled targets lose up to {TangleResistanceLoss} points of poison resistance for {TangleResistanceSeconds(4):0}s.",
            $"Root up to {TangleExtraTargets(6)} additional engaged enemies.",
            $"Poison resistance stays reduced for {TangleResistanceSeconds(8):0}s.",
            $"Root up to {TangleExtraTargets(10)} additional engaged enemies."
        }, rank, nodeOwned);
    }
}
