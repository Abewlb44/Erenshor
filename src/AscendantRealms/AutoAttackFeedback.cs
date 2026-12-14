using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum AutoImpact { Melee, Arrow, Wand }

        private sealed class AutoProjectile
        {
            internal AutoImpact Kind;
        }

        private readonly ConditionalWeakTable<WandBolt, AutoProjectile> autoProjectiles =
            new ConditionalWeakTable<WandBolt, AutoProjectile>();
        private readonly AudioClip[] autoImpactAudio = new AudioClip[3];
        private bool autoAttack;
        private AutoImpact? autoProjectileImpact;
        private float nextAutoImpactSound;

#if KRAKENGARD_FIXTURE
        internal static Action<string, Character> AutoImpactObserved;
#endif

        private void InstallAutoAttackFeedback()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "PerformAttacks"),
                prefix: PatchMethod(nameof(EnterAutoAttack)), finalizer: PatchMethod(nameof(LeaveAutoAttack)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "HandleDamageResult"),
                transpiler: PatchMethod(nameof(ObserveAutoMeleeDamage)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(WandBolt)))
            {
                if (method.Name == "LoadArrow" || method.Name == "LoadWandBolt")
                    harmony.Patch(method, postfix: PatchMethod(nameof(TrackAutoProjectile)));
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WandBolt), "DeliverDamage"),
                prefix: PatchMethod(nameof(EnterAutoProjectile)), finalizer: PatchMethod(nameof(LeaveAutoProjectile)));
        }

        private static IEnumerable<CodeInstruction> ObserveAutoMeleeDamage(IEnumerable<CodeInstruction> code)
        {
            var native = AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe));
            var observer = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(DealAutoMeleeDamage));
            foreach (var instruction in code)
            {
                if (instruction.Calls(native))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = observer;
                }
                yield return instruction;
            }
        }

        private static int DealAutoMeleeDamage(Character target, int amount, bool fromPlayer, GameData.DamageType element,
            Character source, bool animate, bool critical, int bonus)
        {
            int before = target.MyStats.CurrentHP;
            int result = target.DamageMe(amount, fromPlayer, element, source, animate, critical, bonus);
            var game = active;
            if (game?.autoAttack == true && before > Math.Max(0, target.MyStats.CurrentHP))
                game.PresentAutoImpact(target, source, AutoImpact.Melee);
            return result;
        }

        private static void EnterAutoAttack(Stats ___myStats, out bool __state)
        {
            var game = active;
            __state = game?.autoAttack ?? false;
            if (game != null) game.autoAttack = ___myStats != null && ___myStats == GameData.PlayerStats;
        }

        private static void LeaveAutoAttack(bool __state)
        {
            if (active != null) active.autoAttack = __state;
        }

        private static void TrackAutoProjectile(WandBolt __instance, Character ___SourceChar, MethodBase __originalMethod)
        {
            var game = active;
            if (game == null) return;
            bool armed = game.autoAttack && ___SourceChar != null && ___SourceChar == GameData.PlayerStats?.Myself;
            if (armed)
                game.autoProjectiles.GetValue(__instance, _ => new AutoProjectile()).Kind =
                    __originalMethod.Name == "LoadArrow" ? AutoImpact.Arrow : AutoImpact.Wand;
            else
                game.autoProjectiles.Remove(__instance);
        }

        private static void EnterAutoProjectile(WandBolt __instance, out AutoImpact? __state)
        {
            var game = active;
            __state = game?.autoProjectileImpact;
            if (game == null) return;
            game.autoProjectileImpact = game.autoProjectiles.TryGetValue(__instance, out var projectile) ? projectile.Kind : null;
            game.autoProjectiles.Remove(__instance);
        }

        private static void LeaveAutoProjectile(AutoImpact? __state)
        {
            if (active != null) active.autoProjectileImpact = __state;
        }

        private static void PresentAutoProjectile(Character target, Character source, int before)
        {
            var game = active;
            if (game?.autoProjectileImpact is AutoImpact kind && before > Math.Max(0, target.MyStats.CurrentHP))
                game.PresentAutoImpact(target, source, kind);
        }

        private void PresentAutoImpact(Character target, Character source, AutoImpact kind)
        {
            if (source == null || source != GameData.PlayerStats?.Myself || target == null || Friendly(target, source)
                || target.MyNPC?.MiningNode == true || target.MyNPC?.TreasureChest == true) return;

            var tint = kind == AutoImpact.Wand ? new Color(.53f, .81f, 1f)
                : kind == AutoImpact.Arrow ? new Color(.96f, .87f, .64f) : new Color(1f, .76f, .43f);
            Vector3 center = target.transform.position + Vector3.up * .86f;
            Vector3 facing = Vector3.ProjectOnPlane(source.transform.position - target.transform.position, Vector3.up).normalized;
            float surface = .26f;
            if (target.TryGetComponent<Collider>(out var collider) && collider.bounds.size.y > 0f)
            {
                center.y = Mathf.Clamp(collider.bounds.center.y, target.transform.position.y + .28f,
                    target.transform.position.y + 1.65f);
                var extents = collider.bounds.extents;
                surface = Mathf.Clamp(Mathf.Abs(facing.x) * extents.x + Mathf.Abs(facing.z) * extents.z, .2f, .9f);
            }
            KeystoneParticles.Emit(center + facing * surface, tint, KeystoneParticles.Motion.Impact, 6, .38f, .19f);
#if KRAKENGARD_FIXTURE
            AutoImpactObserved?.Invoke(kind.ToString(), target);
#endif
            float now = Time.unscaledTime;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * .29f);
            if (now < nextAutoImpactSound || volume <= .001f || GameData.PlayerAud == null) return;
            nextAutoImpactSound = now + .075f;
            int index = (int)kind;
            if (autoImpactAudio[index] == null)
            {
                var samples = RenderAutoImpact(kind);
                var clip = AudioClip.Create($"Grand Atlas {kind} contact", samples.Length, 1, SoundSampleRate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                autoImpactAudio[index] = clip;
            }
            GameData.PlayerAud.PlayOneShot(autoImpactAudio[index], volume);
        }

        private static float[] RenderAutoImpact(AutoImpact kind)
        {
            const double length = .145;
            var samples = new float[(int)(length * SoundSampleRate)];
            double frequency = kind == AutoImpact.Wand ? 640 : kind == AutoImpact.Arrow ? 280 : 148;
            double phase = 0d, low = 0d;
            uint noise = (uint)(901 + (int)kind * 877);
            for (int i = 0; i < samples.Length; i++)
            {
                double t = i / (double)SoundSampleRate;
                noise = unchecked(1664525u * noise + 1013904223u);
                double white = (noise >> 8) / 8388608.0 - 1d;
                low += .24 * (white - low);
                phase += 2d * Math.PI * frequency * (.66 + .7 * Math.Exp(-t * 42)) / SoundSampleRate;
                double click = (white - .6 * low) * (kind == AutoImpact.Arrow ? .62 : .46) * Math.Exp(-t * 86);
                double body = Math.Sin(phase) * .63 * Math.Exp(-t * (kind == AutoImpact.Wand ? 29 : 40));
                double envelope = Math.Min(1d, t / .002) * Math.Pow(1d - t / length, 1.6);
                samples[i] = (float)Math.Tanh((click + body) * envelope);
            }
            return samples;
        }

        private void DisposeAutoImpactAudio()
        {
            foreach (var clip in autoImpactAudio)
                if (clip != null) UnityEngine.Object.Destroy(clip);
        }
    }
}
