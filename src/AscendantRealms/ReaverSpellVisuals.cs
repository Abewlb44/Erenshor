using System;
using System.Linq;
using UnityEngine;
using ReaverArt = AscendantRealms.FusionGameplay.ReaverArt;

namespace AscendantRealms
{
    // Reaver spell presentation, built like the Paladin's: a wind-up, a weapon swing or a thrown bolt, then the impact,
    // all recoloured to the spell family (void violet, shadow blue, venom green, crimson). Souls gained and spent show
    // as small orbiting lights on the Reaver.
    internal static partial class KeystoneVisuals
    {
        internal enum ReaverMotion { Slash, Heavy, Bolt, Field, Nova, Ward }

        internal static ReaverMotion MotionOf(ReaverArt art) => art switch
        {
            ReaverArt.Gorge or ReaverArt.Gravebreaker or ReaverArt.MarrowCrush or ReaverArt.RiftCleave => ReaverMotion.Heavy,
            ReaverArt.VoidLance or ReaverArt.WeaveOfRuin or ReaverArt.Collapse or ReaverArt.Wither or ReaverArt.SharedDoom
                or ReaverArt.InstillTerror or ReaverArt.MutualTorment or ReaverArt.ReapersMark => ReaverMotion.Bolt,
            ReaverArt.EventHorizon => ReaverMotion.Field,
            ReaverArt.Backlash or ReaverArt.CrimsonTide or ReaverArt.ReavingArc or ReaverArt.GraveQuake or ReaverArt.CallOfSuffering
                or ReaverArt.DreadHowl or ReaverArt.Atonia => ReaverMotion.Nova,
            ReaverArt.NullMantle or ReaverArt.Shroud or ReaverArt.SoulBarrier or ReaverArt.Undying or ReaverArt.BloodPact
                or ReaverArt.DarkRitual or ReaverArt.EmitVitae or ReaverArt.ReapersAscension => ReaverMotion.Ward,
            _ => ReaverMotion.Slash
        };

        // Swing, throw or channel; returns how long until the hit lands, so the impact can follow it.
        internal static float ReaverCast(ReaverArt art, Character caster, Character target, Spell source, Color tint)
        {
            if (!caster) return 0f;
            try
            {
                var motion = MotionOf(art);
                var self = caster.transform;
                // Wind-up: the borrowed Reaver spell's charge effect, briefly, at the caster.
                Tint(DrawPaladinEffect(PaladinNativePrefab(source, charge: true), self.position, self.rotation, .7f, .45f, self), tint);
                PlayPaladinSound(source, self.position, charge: true, gain: .5f);
                switch (motion)
                {
                    case ReaverMotion.Slash:
                    case ReaverMotion.Heavy:
                    {
                        bool heavy = motion == ReaverMotion.Heavy;
                        Swing(caster, heavy ? "Stunning Strike" : "Sever");
                        var slash = PaladinNativeSkill(heavy ? "Stunning Strike" : "Sever")?.SpawnOnUse ?? PaladinNativePrefab("FX_SwordSlash_01");
                        Tint(DrawPaladinEffect(slash, Chest(self), self.rotation, heavy ? 1.25f : 1.05f, .7f), tint);
                        if (heavy && target)
                            Tint(DrawPaladinEffect(PaladinNativePrefab("FX_ArtilleryStrike_01"), target.transform.position, Quaternion.identity, .7f, 1.1f), tint);
                        else if (target)
                            Tint(DrawPaladinEffect(PaladinNativePrefab("Hit Sparks"), Chest(target.transform), Quaternion.identity, .8f, .8f), tint);
                        return 0f;
                    }
                    case ReaverMotion.Bolt:
                    {
                        Cast(caster);
                        if (!target) return 0f;
                        float travel = TravelTime(self, target.transform);
                        var orb = PaladinNativePrefab(source, charge: true) ?? PaladinNativePrefab("BlueOrbit");
                        Tint(FlyPaladinEffect(orb, Chest(self), target.transform, travel, .35f, .5f), tint);
                        return travel;
                    }
                    case ReaverMotion.Field:
                        Cast(caster);
                        if (target)
                            Tint(DrawPaladinEffect(PaladinNativePrefab("Magic circle Runes"), target.transform.position + Vector3.up * .05f,
                                Quaternion.identity, 1.3f, 2.6f), tint);
                        return 0f;
                    case ReaverMotion.Nova:
                        Swing(caster, "Stunning Strike");
                        Tint(DrawPaladinEffect(PaladinNativePrefab("Magic circle Runes"), self.position + Vector3.up * .05f,
                            Quaternion.identity, 1.1f, 1.2f), tint);
                        return 0f;
                    default:
                        Cast(caster);
                        Tint(DrawPaladinEffect(PaladinNativePrefab("MagicShield"), self.position, Quaternion.identity, .95f, 1.6f, self), tint);
                        return 0f;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Reaver cast visual: " + exception.Message);
                return 0f;
            }
        }

        private static float nextSoulVisual;

        internal static void ReaverSouls(Character caster, bool gained, Color tint)
        {
            if (!caster || Time.unscaledTime < nextSoulVisual) return;
            nextSoulVisual = Time.unscaledTime + .25f;
            try
            {
                var prefab = PaladinNativePrefab(gained ? "FX_Sparkle_Orbit_01_Blue" : "FX_Absorb") ?? PaladinNativePrefab("BlueOrbit");
                Tint(DrawPaladinEffect(prefab, Chest(caster.transform), Quaternion.identity, gained ? .55f : .7f, gained ? 1f : .8f,
                    caster.transform), tint);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Reaver soul visual: " + exception.Message); }
        }

        private static void Swing(Character caster, string skillName)
        {
            var animator = caster.GetMyAnim();
            if (animator == null) return;
            string trigger = PaladinNativeSkill(skillName)?.SkillAnimName;
            if (string.IsNullOrEmpty(trigger) || !animator.parameters.Any(parameter => parameter.name == trigger
                && parameter.type == AnimatorControllerParameterType.Trigger))
                trigger = "MeleeSwing";
            if (animator.parameters.Any(parameter => parameter.name == trigger)) animator.SetTrigger(trigger);
        }

        private static void Cast(Character caster)
        {
            var animator = caster.GetMyAnim();
            if (animator == null) return;
            animator.ResetTrigger("CastAtkEnd");
            animator.SetTrigger("CastAtk");
            KeystoneSpellEffects.After(.35f, caster.transform, actor =>
            {
                var current = actor ? actor.GetComponent<Character>()?.GetMyAnim() : null;
                current?.SetTrigger("CastAtkEnd");
            });
        }

        internal static GameObject Tint(GameObject visual, Color tint, float amount = .6f)
        {
            if (!visual) return visual;
            foreach (var system in visual.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = system.main;
                var color = main.startColor.color;
                main.startColor = new ParticleSystem.MinMaxGradient(Color.Lerp(color, new Color(tint.r, tint.g, tint.b, color.a), amount));
            }
            foreach (var trail in visual.GetComponentsInChildren<TrailRenderer>(true))
            {
                trail.startColor = Color.Lerp(trail.startColor, tint, amount);
                trail.endColor = Color.Lerp(trail.endColor, tint, amount);
            }
            return visual;
        }
    }
}
