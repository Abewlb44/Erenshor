using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly AudioClip[,] keystoneAudio = new AudioClip[GrandAtlas.Specs.Length, 2];
        private readonly AudioClip[,] keystoneSFX = new AudioClip[Enum.GetValues(typeof(Technique)).Length, 2];
        private const int SoundSampleRate = 32000;

        private void PlayKeystoneAudio(int branch, int node)
        {
            if (GameData.PlayerAud == null) return;
            bool druid = WorldrootGameplay.IsDruid(GameData.PlayerStats);
            if (druid)
            {
                var source = KeystoneSpellEffects.NativeSource(branch, node);
                if (source) KeystoneSpellEffects.PlayNativeSound(source.CompleteSound,
                    GameData.PlayerStats.Myself.transform.position, .24f);
            }
            int slot = node - 18;
            var clip = keystoneAudio[branch, slot];
            if (clip == null)
            {
                var samples = RenderKeystoneSound((int)KeystoneTechniques[branch, slot], branch, slot);
                clip = AudioClip.Create(GrandAtlas.Name(branch, node) + " release", samples.Length, 1, SoundSampleRate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                keystoneAudio[branch, slot] = clip;
            }
            GameData.PlayerAud.PlayOneShot(clip, Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * (druid ? .38f : .50f)));
        }

        private void PlayKeystoneAccent(Technique technique, Vector3 position, bool charge = false, float gain = 1f)
        {
            if (GameData.PlayerAud == null) return;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * gain * (charge ? .21f : .65f));
            if (volume <= .001f) return;
            int kind = (int)technique;
            int phase = charge ? 0 : 1;
            var clip = keystoneSFX[kind, phase];
            if (clip == null)
            {
                var samples = RenderAccent(technique, charge);
                clip = AudioClip.Create(technique + (charge ? " windup" : " impact"), samples.Length, 1, SoundSampleRate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                keystoneSFX[kind, phase] = clip;
            }
            if (charge) GameData.PlayerAud.PlayOneShot(clip, volume);
            else AudioSource.PlayClipAtPoint(clip, position, volume);
        }

        private static float[] RenderAccent(Technique technique, bool charge)
        {
            int kind = (int)technique;
            bool tonal = technique == Technique.Grove || technique == Technique.Seed || technique == Technique.Wisps
                || technique == Technique.Moonwell || technique == Technique.Drowse;
            bool electrical = technique == Technique.Arc || technique == Technique.Spear || technique == Technique.Cloud;
            bool heavy = technique == Technique.Quake || technique == Technique.Comet || technique == Technique.Sunburst || technique == Technique.Geyser;
            bool crystalline = technique == Technique.Hail || technique == Technique.Wisps
                || technique == Technique.Moonwell || technique == Technique.Cosmic;
            double duration = charge ? .48 : tonal ? 1.0 : heavy ? .85 : .55;
            var samples = new float[(int)(duration * SoundSampleRate)];
            double pitch = tonal ? 261.63 * Math.Pow(2, (kind % 5) / 12d) : crystalline ? 466.16 : 94 + kind * 6;
            double bassPhase = 0, leadPhase = 0, slowNoise = 0, previous = 0;
            uint noise = (uint)(7817 + kind * 78913);
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (double)i / SoundSampleRate, life = t / duration;
                noise = unchecked(1664525u * noise + 1013904223u);
                double white = (noise >> 8) / 8388608.0 - 1.0;
                slowNoise += .11 * (white - slowNoise);
                double crackle = white - previous;
                previous = white;
                double tail = Math.Pow(1 - life, 1.8);
                double swell = charge ? Math.Sin(Math.PI * life) : Math.Min(1, t / .008) * tail;
                bassPhase += 2 * Math.PI * (49 + (heavy ? 58 : 77) * Math.Exp(-t * 15)) / SoundSampleRate;
                leadPhase += 2 * Math.PI * pitch * (charge ? .62 + life * .86 : tonal ? 1 : .65 + Math.Exp(-t * 13)) / SoundSampleRate;
                double body = Math.Sin(leadPhase) * (tonal ? .25 : .16);
                double air = (electrical ? crackle * .29 : slowNoise * (heavy ? .55 : .32));
                if (technique == Technique.Geyser) air = slowNoise * .85 * (.60 + .40 * Math.Sin(t * 67));
                if (technique == Technique.Arrow || technique == Technique.Volley) air += crackle * .22 * Math.Exp(-t * 13);
                double echo = Math.Max(0, t - .11);
                double overtone = Math.Sin(leadPhase * (tonal ? 1.498 : 2.67)) * .13 * Math.Exp(-echo * 5);
                double bell = crystalline || tonal ? Math.Sin(leadPhase * 2.012) * .12 * Math.Exp(-t * 5) : 0;
                double attack = charge ? 0 : Math.Sin(bassPhase) * (heavy ? .44 : electrical ? .29 : .12) * Math.Exp(-t * 8);
                double burst = air * (electrical ? .35 + .65 * Math.Pow(Math.Sin(t * 173), 2) : 1) * Math.Exp(-t * 7);
                samples[i] = (float)Math.Tanh((body + burst + overtone + bell + attack) * swell);
            }
            return samples;
        }

        private static float[] RenderKeystoneSound(int style, int branch, int slot)
        {
            var type = (Technique)style;
            bool spark = type == Technique.Arc || type == Technique.Spear || type == Technique.Sunburst || type == Technique.Comet;
            bool earth = type == Technique.Quake || type == Technique.Briars || type == Technique.Pounce;
            bool air = type == Technique.Hail || type == Technique.Wisps || type == Technique.Moonwell || type == Technique.Cosmic;
            bool rough = type == Technique.Spores || type == Technique.Ash || type == Technique.Drowse;
            float duration = spark ? .44f : earth ? .54f : air ? .70f : .62f;
            double root = (earth ? 92.0 : spark ? 162.0 : air ? 301.0 : 210.0)
                * Math.Pow(2, ((branch % 7) - 3 + slot * .6 + style * .27) / 12.0);
            var samples = new float[(int)(duration * SoundSampleRate)];
            uint noise = (uint)(45231 + branch * 937 + slot * 2437 + style * 613);
            double previousNoise = 0;
            double phase = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (double)i / SoundSampleRate;
                double progress = t / duration;
                noise = unchecked(1664525u * noise + 1013904223u);
                double rawNoise = (noise >> 8) / 8388608.0 - 1.0;
                previousNoise += .21 * (rawNoise - previousNoise);
                phase += 2.0 * Math.PI * root * (earth ? 1.7 * Math.Exp(-9 * t) + .55
                    : spark ? 1.6 * Math.Exp(-7 * t) + .75 : 1 + .21 * progress) / SoundSampleRate;
                double edge = Math.Min(1, t / .012) * Math.Pow(1 - progress, 1.45);
                double body = Math.Sin(phase) * (earth ? .48 : .30)
                    + Math.Sin(phase * (air ? 2.01 : rough ? 1.34 : 1.5)) * .13;
                double shimmer = Math.Sin(phase * (air ? 3.03 : 2.82)) * (air ? .12 : .08);
                double texture = (spark ? rawNoise - previousNoise : previousNoise) * (spark ? .45 : rough ? .32 : .18)
                    * Math.Exp(-(spark ? 6 : 2) * t);
                double lowerImpact = (spark || earth || rough) ? .24 * Math.Sin(2 * Math.PI * (earth ? 57 : 78) * t)
                    * Math.Exp(-15 * t) : .035 * Math.Sin(2 * Math.PI * root * .5 * t) * Math.Exp(-7 * t);
                double pulse = spark ? .68 + .32 * Math.Sin(2 * Math.PI * (22 - style * .5) * t)
                    : .85 + .15 * Math.Cos(2 * Math.PI * (3 + style * .4) * t);
                samples[i] = (float)((body + shimmer + texture + lowerImpact) * edge * pulse);
            }
            return samples;
        }

        private void DisposeKeystoneAudio()
        {
            foreach (var clip in keystoneAudio)
                if (clip != null) UnityEngine.Object.Destroy(clip);
            foreach (var clip in keystoneSFX)
                if (clip != null) UnityEngine.Object.Destroy(clip);
            foreach (var clip in hitClips)
                if (clip != null) UnityEngine.Object.Destroy(clip);
        }
    }
}
