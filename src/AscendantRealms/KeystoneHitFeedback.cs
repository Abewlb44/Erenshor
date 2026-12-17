using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum HitAccent { Stone, Lightning, Frost, Flame, Venom, Celestial, Nature, Arcane, Blood }
        private readonly AudioClip[] hitClips = new AudioClip[Enum.GetValues(typeof(HitAccent)).Length];
        private readonly Dictionary<Character, float> nextHitVisual = new Dictionary<Character, float>();
        private float nextHitSound;

        private static HitAccent AccentForHit(int branch, Technique technique, GameData.DamageType element)
        {
            if (element == GameData.DamageType.Poison) return HitAccent.Venom;
            if (branch == 1 || technique is Technique.Arc or Technique.Spear or Technique.SpiritMage) return HitAccent.Lightning;
            if (branch == 12) return HitAccent.Frost;
            if (branch is 5 or 16) return HitAccent.Flame;
            if (technique is Technique.Comet or Technique.Cosmic || element == GameData.DamageType.Void) return HitAccent.Celestial;
            if (branch == 13) return HitAccent.Blood;
            if (technique is Technique.Arrow or Technique.Pounce or Technique.Bramble or Technique.Volley
                or Technique.Briars or Technique.Guardian or Technique.Hunt) return HitAccent.Nature;
            return element == GameData.DamageType.Physical ? HitAccent.Stone : HitAccent.Arcane;
        }

        private static (Color Tint, KeystoneParticles.Motion Motion) HitPalette(HitAccent accent) => accent switch
        {
            HitAccent.Stone => (new Color(.98f, .72f, .42f), KeystoneParticles.Motion.Dust),
            HitAccent.Lightning => (new Color(.40f, .68f, 1f), KeystoneParticles.Motion.Stars),
            HitAccent.Frost => (new Color(.58f, .89f, 1f), KeystoneParticles.Motion.Ice),
            HitAccent.Flame => (new Color(1f, .37f, .10f), KeystoneParticles.Motion.Embers),
            HitAccent.Venom => (new Color(.67f, .96f, .19f), KeystoneParticles.Motion.Spores),
            HitAccent.Celestial => (new Color(.76f, .49f, 1f), KeystoneParticles.Motion.Stars),
            HitAccent.Nature => (new Color(.67f, .89f, .34f), KeystoneParticles.Motion.Leaves),
            HitAccent.Blood => (new Color(.97f, .24f, .34f), KeystoneParticles.Motion.Embers),
            _ => (new Color(.34f, .84f, 1f), KeystoneParticles.Motion.Water)
        };

        private void PresentKeystoneHit(Character target, HitAccent accent, bool periodic, bool critical,
            KeystoneSpellEffects.Family? family = null)
        {
            if (target == null) return;
            float now = Time.unscaledTime;
            if (nextHitVisual.TryGetValue(target, out float ready) && ready > now && !critical) return;
            if (nextHitVisual.Count >= 64 && !nextHitVisual.ContainsKey(target))
                nextHitVisual.Remove(nextHitVisual.OrderBy(entry => entry.Value).First().Key);
            nextHitVisual[target] = now + (periodic ? .22f : .07f);

            var (tint, motion) = HitPalette(accent);
            var center = target.transform.position;
            float radius = critical ? 1.65f : periodic ? .68f : 1.15f;
            if (family is { } visualFamily)
            {
                if (!periodic)
                    KeystoneSpellEffects.Impact(visualFamily, center, Vector3.up, critical ? 1.15f : .91f, light: false);
                else
                    KeystoneSpellEffects.Spray(center + Vector3.up * .32f, Vector3.up, KeystoneSpellEffects.Tint(visualFamily),
                        critical ? 16 : 9, radius, .54f, 1.7f, .16f,
                        soft: visualFamily is KeystoneSpellEffects.Family.Venom or KeystoneSpellEffects.Family.Shadow);
            }
            KeystoneParticles.Emit(center + Vector3.up * .74f, tint, motion,
                critical ? 22 : periodic ? 8 : 15, radius, critical ? .51f : .37f);
            bool foreground = now >= nextHitSound;
            if (!periodic || critical)
            {
                KeystoneVisuals.Wave(center, radius, tint, critical ? .095f : .07f, .31f);
                if (foreground || critical)
                    KeystoneImpactLight.At(center, tint, radius, critical ? 3f : 1.85f, .19f);
            }
            if (!foreground || GameData.PlayerAud == null) return;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * (critical ? .46f : periodic ? .14f : .33f));
            if (volume <= .001f) return;
            nextHitSound = now + (periodic ? .26f : .12f);

            int kind = (int)accent;
            var clip = hitClips[kind];
            if (clip == null)
            {
                float[] samples = RenderLandedImpact(accent);
                clip = AudioClip.Create($"Grand Atlas {accent} hit", samples.Length, 1, SoundSampleRate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                hitClips[kind] = clip;
            }
            AudioSource.PlayClipAtPoint(clip, center + Vector3.up * .8f, volume);
        }

        private static float[] RenderLandedImpact(HitAccent accent)
        {
            (double length, double pitch, double noiseGain, double thump) = accent switch
            {
                HitAccent.Stone => (.30, 104, .31, .76),
                HitAccent.Lightning => (.25, 370, .72, .36),
                HitAccent.Frost => (.27, 530, .48, .25),
                HitAccent.Flame => (.33, 166, .57, .53),
                HitAccent.Venom => (.23, 205, .46, .22),
                HitAccent.Celestial => (.34, 248, .29, .59),
                HitAccent.Nature => (.23, 140, .42, .41),
                HitAccent.Blood => (.23, 117, .37, .49),
                _ => (.28, 330, .39, .37)
            };
            var samples = new float[(int)(length * SoundSampleRate)];
            uint noise = (uint)(8317 + (int)accent * 9719);
            double phase = 0, bassPhase = 0, low = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double time = i / (double)SoundSampleRate;
                noise = unchecked(1664525u * noise + 1013904223u);
                double white = (noise >> 8) / 8388608.0 - 1.0;
                low += .24 * (white - low);
                phase += 2 * Math.PI * pitch * (.5 + .83 * Math.Exp(-time * 26)) / SoundSampleRate;
                bassPhase += 2 * Math.PI * (54 + 74 * Math.Exp(-time * 35)) / SoundSampleRate;
                double grit = accent is HitAccent.Lightning or HitAccent.Frost ? white - low : low;
                double leadingCrack = grit * noiseGain * Math.Exp(-time * 29);
                double strike = Math.Sin(bassPhase) * thump * Math.Exp(-time * 14);
                double resonance = (.27 * Math.Sin(phase) + .11 * Math.Sin(phase * 2.45)) * Math.Exp(-time * 10);
                double envelope = Math.Min(1, time / .003) * Math.Pow(1 - time / length, 1.4);
                samples[i] = (float)Math.Tanh((leadingCrack + strike + resonance) * envelope);
            }
            return samples;
        }
    }
}
