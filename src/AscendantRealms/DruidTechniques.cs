using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static string DescribeDruidTechnique(Technique technique, int damage, int rank)
        {
            switch (technique)
            {
                case Technique.Bark: return $"Grants Barkskin for {ExtendBuff(10f + BuffDurationBonus(rank)):0.#} seconds. Adds {StrengthenBuff(10)} points of damage reduction with diminishing returns above {AtlasPassives.SoftLimit(AtlasStat.Guard).Start:0}%.";
                default: return "";
            }
        }

        private void ApplyDruidTechnique(Technique technique, int branch, int node, Stats player, Character ally, Character enemy,
            Character pet, Vector3 center, int damage, int rank, GameData.DamageType type, KeystoneAreaEffect.Form? form)
        {
            var caster = player.Myself;
            Color color = KeystoneVisuals.ColorFor(technique.ToString());
            float duration = ExtendBuff(10f + BuffDurationBonus(rank));
            switch (technique)
            {
                case Technique.Bark:
                    Grant(ally, Boon.Barkskin, duration);
                    KeystoneVisuals.GroundPulse(ally.transform.position, color, 1.65f, KeystoneParticles.Motion.Leaves);
                    break;
            }
        }

        private static bool NearField(Character caster, Vector3 center)
        {
            if (caster == null || !caster.Alive) return false;
            float range = KeystoneEffectReach(caster);
            return (caster.transform.position - center).sqrMagnitude <= range * range;
        }
    }
}
