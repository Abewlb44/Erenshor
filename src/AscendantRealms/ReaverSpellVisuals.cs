using System;
using System.Collections.Generic;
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
        // Animation, wind-up, trail or missile and ground circle at the moment of casting; returns how long until a
        // thrown missile lands, so the impact follows it.
        internal static float ReaverCast(ReaverArt art, Character caster, Character target, Spell source, Color tint)
        {
            if (!caster) return 0f;
            try
            {
                var look = LookOf(art);
                var self = caster.transform;
                float amount = look.TintAmount;
                Animate(caster, look.Anim);
                if (look.WindUp != null)
                    Tint(DrawPaladinEffect(PaladinNativePrefab(look.WindUp), self.position, self.rotation, .75f, .55f, self), tint, amount);
                PlayReaverSound(look.ChargeSound, self.position, charge: true, gain: .5f);
                if (look.Trail != null)
                    Tint(DrawPaladinEffect(PaladinNativePrefab(look.Trail), Chest(self), self.rotation, 1.1f, .7f), tint, amount);
                if (look.Echo != null)
                    KeystoneSpellEffects.After(.32f, self, actor =>
                    {
                        var echo = actor ? actor.GetComponent<Character>() : null;
                        if (!echo) return;
                        Animate(echo, look.Echo);
                        if (look.Trail != null)
                            Tint(DrawPaladinEffect(PaladinNativePrefab(look.Trail), Chest(actor), actor.rotation * Quaternion.Euler(0f, 0f, 180f),
                                1f, .6f), tint, amount * .7f);
                    });
                var groundAt = target ? target.transform : self;
                if (look.Ground != null)
                    Tint(DrawPaladinEffect(PaladinNativePrefab(look.Ground), groundAt.position + Vector3.up * .05f, Quaternion.identity,
                        look.GroundScale, 1.8f), tint, amount);
                if (look.Aura != null)
                    Tint(DrawPaladinEffect(PaladinNativePrefab(look.Aura), self.position, Quaternion.identity, .95f, 2.4f, self), tint, amount);
                float travel = 0f;
                if (look.Missile != null && target)
                {
                    travel = TravelTime(self, target.transform);
                    Tint(FlyPaladinEffect(PaladinNativePrefab(look.Missile), Chest(self), target.transform, travel, .35f, .5f), tint, amount);
                }
                if (target && look.Shape == ReaverShapeKind.Lance)
                {
                    travel = TravelTime(self, target.transform) + .12f;
                    ReaverLance(Chest(self) + self.forward * .4f, target.transform, travel, tint);
                }
                else if (target && look.Shape == ReaverShapeKind.Maw)
                {
                    ReaverMaw(target.transform, tint);
                    travel = global::AscendantRealms.ReaverMaw.Open + global::AscendantRealms.ReaverMaw.Snap;
                }
                if (look.Drain != null && target)
                    Tint(FlyPaladinEffect(PaladinNativePrefab(look.Drain), Chest(target.transform), self, TravelTime(target.transform, self),
                        .3f, .45f, delay: travel + .2f), tint, amount);
                return travel;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Reaver cast visual: " + exception.Message);
                return 0f;
            }
        }

        private static readonly Dictionary<string, (AudioClip Charge, AudioClip Impact)> reaverSounds =
            new Dictionary<string, (AudioClip, AudioClip)>(StringComparer.Ordinal);
        private static readonly Dictionary<ReaverArt, float> nextReaverImpactSound = new Dictionary<ReaverArt, float>();

        // A vanilla spell's wind-up or impact sound, from whichever copy of that spell carries it.
        private static void PlayReaverSound(string spellName, Vector3 point, bool charge, float gain)
        {
            if (spellName == null) return;
            if (!reaverSounds.TryGetValue(spellName, out var clips) || (charge ? clips.Charge : clips.Impact) == null)
            {
                var copies = GameData.SpellDatabase?.SpellDatabase?.Where(spell => spell && spell.SpellName == spellName).ToArray();
                if (copies == null) return;
                clips = (copies.Select(spell => spell.ChargeSound).FirstOrDefault(clip => clip),
                    copies.Select(spell => spell.CompleteSound).FirstOrDefault(clip => clip));
                reaverSounds[spellName] = clips;
            }
            KeystoneSpellEffects.PlayNativeSound(charge ? clips.Charge : clips.Impact, point, gain);
        }

        // The landed effect of a Reaver art: its impact layers and its own impact sound.
        internal static void ReaverImpact(ReaverArt art, Vector3 position, float scale, Color tint)
        {
            var look = LookOf(art);
            foreach (string name in look.Impact)
            {
                bool grounded = name.StartsWith("Magic circle", StringComparison.Ordinal) || name == "FX_ArtilleryStrike_01"
                    || name == "DeadExplode" || name == "PlanarHeal" || name == "Wind" || name == "FX_Water_Splash_Cast";
                var at = grounded ? position + Vector3.up * .05f : position + Vector3.up * 1.05f;
                Tint(DrawPaladinEffect(PaladinNativePrefab(name), at, Quaternion.identity, scale, 2.5f), tint, look.TintAmount);
            }
            if (!nextReaverImpactSound.TryGetValue(art, out float next) || Time.unscaledTime >= next)
            {
                nextReaverImpactSound[art] = Time.unscaledTime + .13f;
                PlayReaverSound(look.ImpactSound, position, charge: false, gain: .7f);
            }
            Ring(position, .9f * scale, tint);
        }

        private static void Animate(Character caster, string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return;
            if (trigger == "Cast") { Cast(caster); return; }
            var animator = caster.GetMyAnim();
            if (animator == null) return;
            if (!animator.parameters.Any(parameter => parameter.name == trigger && parameter.type == AnimatorControllerParameterType.Trigger))
                trigger = "MeleeSwing";
            if (animator.parameters.Any(parameter => parameter.name == trigger)) animator.SetTrigger(trigger);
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
