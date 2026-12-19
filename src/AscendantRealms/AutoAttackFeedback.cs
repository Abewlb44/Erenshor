using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Auto-attack hit feel for the local player.
    // - Melee: the game applies damage in the same frame the swing animation starts. The hit is held back until the
    //   weapon visually connects, then resolved through the normal (patched) HandleDamageResult, so damage numbers,
    //   hit sounds, procs-on-hit and screen shake all land on impact. Extra swings in one round land in rhythm.
    // - Every weapon type gets its own impact: particles, a light flash, a short flinch on the target's model,
    //   a synthesized contact sound (three variations each) and a heavier layer on critical hits.
    // - Arrows and wand bolts get a tinted trail in flight.
    internal sealed partial class FusionGameplay
    {
        // The first three keep their original order for the impact fixture.
        private enum AutoImpact { Melee, Arrow, Wand, Blunt, Shield }

        private sealed class AutoProjectile
        {
            internal AutoImpact Kind;
        }

        private const int AutoImpactVariants = 3;
        private const float MeleeImpactDelay = .19f, OffhandImpactDelay = .27f, ExtraSwingDelay = .15f, MaxImpactDelay = .55f;

        private readonly ConditionalWeakTable<WandBolt, AutoProjectile> autoProjectiles =
            new ConditionalWeakTable<WandBolt, AutoProjectile>();
        private readonly AudioClip[] autoImpactAudio = new AudioClip[5 * AutoImpactVariants * 2];
        private bool autoAttack;
        private bool autoMeleeMainHand = true;
        private int autoSwingIndex;
        private AutoImpact? autoProjectileImpact;
        private float nextAutoImpactSound;
        private int nextAutoImpactVariant;

        private static readonly MethodInfo HandleDamageResultMethod = AccessTools.DeclaredMethod(typeof(PlayerCombat), "HandleDamageResult",
            new[] { typeof(Character), typeof(int).MakeByRefType(), typeof(bool), typeof(bool) });
        private static readonly AccessTools.FieldRef<WandBolt, float> BoltLaunchDelay = AccessTools.FieldRefAccess<WandBolt, float>("moveDel");

#if KRAKENGARD_FIXTURE
        internal static Action<string, Character> AutoImpactObserved;
#endif

        private void InstallAutoAttackFeedback()
        {
            var performAttacks = AccessTools.DeclaredMethod(typeof(PlayerCombat), "PerformAttacks");
            harmony.Patch(performAttacks, prefix: PatchMethod(nameof(EnterAutoAttack)), finalizer: PatchMethod(nameof(LeaveAutoAttack)));
            if (HandleDamageResultMethod != null)
                harmony.Patch(performAttacks, transpiler: PatchMethod(nameof(DeferMeleeHitsToImpact)));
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

        // ---------- Melee timing ----------

        private static IEnumerable<CodeInstruction> DeferMeleeHitsToImpact(IEnumerable<CodeInstruction> code)
        {
            var queue = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(QueueMeleeHit));
            foreach (var instruction in code)
            {
                if (instruction.Calls(HandleDamageResultMethod))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = queue;
                }
                yield return instruction;
            }
        }

        private static void QueueMeleeHit(PlayerCombat combat, Character target, ref int dmg, bool mainHand, bool canCrit)
        {
            var game = active;
            bool defer = game != null && game.autoAttack && combat != null && target != null && !FusionTestSession.IsTestInstall
                && combat.isActiveAndEnabled;
            if (!defer)
            {
                dmg = ResolveMeleeHit(combat, target, dmg, mainHand, canCrit);
                return;
            }
            float delay = Mathf.Min(MaxImpactDelay, (mainHand ? MeleeImpactDelay : OffhandImpactDelay) + game.autoSwingIndex * ExtraSwingDelay);
            game.autoSwingIndex++;
            combat.StartCoroutine(LandMeleeHit(combat, target, dmg, mainHand, canCrit, delay));
        }

        private static IEnumerator LandMeleeHit(PlayerCombat combat, Character target, int dmg, bool mainHand, bool canCrit, float delay)
        {
            yield return new WaitForSeconds(delay);
            var game = active;
            var player = GameData.PlayerStats?.Myself;
            if (game == null || combat == null || target == null || !target.Alive || player == null || !player.Alive) yield break;
            bool previous = game.autoAttack;
            game.autoAttack = true;
            try { ResolveMeleeHit(combat, target, dmg, mainHand, canCrit); }
            catch (Exception exception) { Debug.LogError("[AscendantRealms] A delayed melee hit failed. " + exception); }
            finally { game.autoAttack = previous; }
        }

        // Flat damage on every melee hit: about +3 at level 1, +9 at 10, +12 at 20, then levelling off near +15, so it
        // matters early on and fades into the background as weapon damage grows.
        private static readonly AccessTools.FieldRef<PlayerCombat, Stats> CombatStats = AccessTools.FieldRefAccess<PlayerCombat, Stats>("myStats");

        internal static int FlatMeleeBonus(int level) =>
            Mathf.RoundToInt(2f + 13f * (1f - Mathf.Exp(-Mathf.Max(1, level) / 15f)));

        private static int ResolveMeleeHit(PlayerCombat combat, Character target, int dmg, bool mainHand, bool canCrit)
        {
            var game = active;
            bool previousHand = game?.autoMeleeMainHand ?? true;
            if (game != null) game.autoMeleeMainHand = mainHand;
            try
            {
                if (dmg > 0 && combat != null && GameData.PlayerStats != null && CombatStats(combat) == GameData.PlayerStats)
                    dmg += FlatMeleeBonus(GameData.PlayerStats.Level);
                var args = new object[] { target, dmg, mainHand, canCrit };
                HandleDamageResultMethod.Invoke(combat, args);
                return (int)args[1];
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw exception.InnerException;
            }
            finally { if (game != null) game.autoMeleeMainHand = previousHand; }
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
            {
                var style = MeleeStyle(GameData.PlayerStats, game.autoMeleeMainHand, out bool heavy);
                game.PresentAutoImpact(target, source, style, critical, heavy);
            }
            return result;
        }

        private static AutoImpact MeleeStyle(Stats player, bool mainHand, out bool heavy)
        {
            heavy = false;
            var inventory = player?.MyInv;
            var item = (mainHand ? inventory?.MH : inventory?.OH)?.MyItem;
            if (item == null || item == inventory?.Empty) return AutoImpact.Blunt;
            if (item.Shield) return AutoImpact.Shield;
            heavy = item.ThisWeaponType == Item.WeaponType.TwoHandMelee || item.ThisWeaponType == Item.WeaponType.TwoHandStaff;
            if (item.ThisWeaponType == Item.WeaponType.TwoHandStaff || IsBluntName(item.ItemName)) return AutoImpact.Blunt;
            return AutoImpact.Melee;
        }

        private static readonly string[] BluntWords = { "mace", "hammer", "maul", "club", "cudgel", "flail", "staff", "morningstar", "scepter", "sceptre", "fist", "knuckle" };

        private static bool IsBluntName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (string word in BluntWords)
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void EnterAutoAttack(Stats ___myStats, out (bool Auto, int Swing) __state)
        {
            var game = active;
            __state = (game?.autoAttack ?? false, game?.autoSwingIndex ?? 0);
            if (game == null) return;
            game.autoAttack = ___myStats != null && ___myStats == GameData.PlayerStats;
            game.autoSwingIndex = 0;
        }

        private static void LeaveAutoAttack((bool Auto, int Swing) __state)
        {
            if (active == null) return;
            active.autoAttack = __state.Auto;
            active.autoSwingIndex = __state.Swing;
        }

        // ---------- Projectiles ----------

        private static void TrackAutoProjectile(WandBolt __instance, Character ___SourceChar, MethodBase __originalMethod)
        {
            var game = active;
            if (game == null) return;
            bool armed = game.autoAttack && ___SourceChar != null && ___SourceChar == GameData.PlayerStats?.Myself;
            if (!armed)
            {
                game.autoProjectiles.Remove(__instance);
                return;
            }
            var kind = __originalMethod.Name == "LoadArrow" ? AutoImpact.Arrow : AutoImpact.Wand;
            game.autoProjectiles.GetValue(__instance, _ => new AutoProjectile()).Kind = kind;
            AutoProjectileTrail.Attach(__instance, ProjectileTint(__instance, kind), kind == AutoImpact.Arrow);
        }

        private static Color ProjectileTint(WandBolt bolt, AutoImpact kind)
        {
            if (kind == AutoImpact.Wand && bolt.MyParticle != null)
            {
                var color = bolt.MyParticle.main.startColor.color;
                if (color.maxColorComponent > .05f) return new Color(color.r, color.g, color.b, 1f);
            }
            return ImpactTint(kind);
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

        private static void PresentAutoProjectile(Character target, Character source, int before, bool critical = false)
        {
            var game = active;
            if (game?.autoProjectileImpact is AutoImpact kind && before > Math.Max(0, target.MyStats.CurrentHP))
                game.PresentAutoImpact(target, source, kind, critical, heavy: false);
        }

        // ---------- Presentation ----------

        private static Color ImpactTint(AutoImpact kind) => kind switch
        {
            AutoImpact.Wand => new Color(.53f, .81f, 1f),
            AutoImpact.Arrow => new Color(.96f, .87f, .64f),
            AutoImpact.Blunt => new Color(1f, .62f, .32f),
            AutoImpact.Shield => new Color(.84f, .9f, 1f),
            _ => new Color(1f, .76f, .43f)
        };

        private void PresentAutoImpact(Character target, Character source, AutoImpact kind, bool critical, bool heavy)
        {
            if (source == null || source != GameData.PlayerStats?.Myself || target == null || Friendly(target, source)
                || target.MyNPC?.MiningNode == true || target.MyNPC?.TreasureChest == true) return;

            var tint = ImpactTint(kind);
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
            Vector3 contact = center + facing * surface;
            bool weighty = heavy || kind == AutoImpact.Blunt || kind == AutoImpact.Shield;

            int sparks = (kind == AutoImpact.Wand ? 10 : 12) + (weighty ? 5 : 0) + (critical ? 10 : 0);
            float radius = (kind == AutoImpact.Arrow ? .34f : .46f) * (weighty ? 1.25f : 1f) * (critical ? 1.45f : 1f);
            KeystoneParticles.Emit(contact, tint, KeystoneParticles.Motion.Impact, sparks, radius, critical ? .3f : .22f);
            if (weighty) KeystoneParticles.Emit(contact - Vector3.up * .25f, new Color(.78f, .7f, .58f), KeystoneParticles.Motion.Dust, 7, .42f, .34f);
            if (kind == AutoImpact.Wand) KeystoneParticles.Emit(contact, Color.Lerp(tint, Color.white, .45f), KeystoneParticles.Motion.Wisps, 6, .3f, .3f);
            if (critical) KeystoneParticles.Emit(contact, new Color(1f, .86f, .42f), KeystoneParticles.Motion.Stars, 9, .62f, .38f);

            AutoImpactFlash.Spawn(contact + facing * .18f, tint, critical ? 3.4f : weighty ? 2.5f : 1.9f, critical ? 5.5f : 3.6f, critical ? .2f : .13f);

            float punch = kind switch
            {
                AutoImpact.Wand => .045f,
                AutoImpact.Arrow => .055f,
                AutoImpact.Shield => .11f,
                AutoImpact.Blunt => .095f,
                _ => heavy ? .09f : .065f
            } * (critical ? 1.6f : 1f);
            AutoImpactPunch.Hit(target, -facing, punch);

            if (weighty && !critical) GameData.CamControl?.ShakeScreen(heavy || kind == AutoImpact.Shield ? .065f : .05f, 3f);
            else if (critical && kind != AutoImpact.Melee) GameData.CamControl?.ShakeScreen(.085f, 3f);
#if KRAKENGARD_FIXTURE
            AutoImpactObserved?.Invoke(kind.ToString(), target);
#endif
            PlayAutoImpactSound(kind, critical, weighty);
        }

        private void PlayAutoImpactSound(AutoImpact kind, bool critical, bool weighty)
        {
            float now = Time.unscaledTime;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * (critical ? .58f : weighty ? .5f : .44f));
            if (now < nextAutoImpactSound || volume <= .001f || GameData.PlayerAud == null) return;
            nextAutoImpactSound = now + .05f;
            int variant = nextAutoImpactVariant = (nextAutoImpactVariant + 1) % AutoImpactVariants;
            int index = (((int)kind * AutoImpactVariants) + variant) * 2 + (critical ? 1 : 0);
            if (autoImpactAudio[index] == null)
            {
                var samples = RenderAutoImpact(kind, variant, critical);
                var clip = AudioClip.Create($"Grand Atlas {kind} contact {variant}{(critical ? " critical" : "")}", samples.Length, 1, SoundSampleRate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                autoImpactAudio[index] = clip;
            }
            GameData.PlayerAud.PlayOneShot(autoImpactAudio[index], volume);
        }

        private static float[] RenderAutoImpact(AutoImpact kind) => RenderAutoImpact(kind, 0, critical: false);

        // Short synthesized contact sounds. Each weapon type has its own character; variants shift pitch and noise so
        // repeated swings do not sound identical. Critical hits add a sub-bass boom and a bright ring.
        private static float[] RenderAutoImpact(AutoImpact kind, int variant, bool critical)
        {
            double length = critical ? .24 : .16;
            var samples = new float[(int)(length * SoundSampleRate)];
            double pitch = variant == 1 ? .93 : variant == 2 ? 1.08 : 1d;
            uint noise = (uint)(901 + (int)kind * 877 + variant * 3301 + (critical ? 7919 : 0));
            double low = 0d, band = 0d;
            double p1 = 0d, p2 = 0d, p3 = 0d, sub = 0d, ring = 0d;
            for (int i = 0; i < samples.Length; i++)
            {
                double t = i / (double)SoundSampleRate;
                noise = unchecked(1664525u * noise + 1013904223u);
                double white = (noise >> 8) / 8388608.0 - 1d;
                low += .24 * (white - low);
                band += .55 * ((white - low) - band);
                double bright = white - .6 * low;
                double s;
                switch (kind)
                {
                    case AutoImpact.Arrow:
                    {
                        p1 += 2d * Math.PI * pitch * (118 + 150 * Math.Exp(-t * 55)) / SoundSampleRate;
                        s = Math.Sin(p1) * .78 * Math.Exp(-t * 42) + band * .62 * Math.Exp(-t * 120) + bright * .18 * Math.Exp(-t * 60);
                        break;
                    }
                    case AutoImpact.Wand:
                    {
                        p1 += 2d * Math.PI * pitch * (480 + 1050 * Math.Exp(-t * 30)) / SoundSampleRate;
                        p2 += 2d * Math.PI * pitch * 2310 / SoundSampleRate;
                        s = Math.Sin(p1 + 1.8 * Math.Sin(p2) * Math.Exp(-t * 40)) * .55 * Math.Exp(-t * 24)
                            + bright * .24 * Math.Exp(-t * 70) + Math.Sin(p2 * 1.5) * .12 * Math.Exp(-t * 34);
                        break;
                    }
                    case AutoImpact.Blunt:
                    {
                        p1 += 2d * Math.PI * pitch * (62 + 70 * Math.Exp(-t * 30)) / SoundSampleRate;
                        s = Math.Sin(p1) * .95 * Math.Exp(-t * 22) + low * 1.4 * Math.Exp(-t * 45) + bright * .2 * Math.Exp(-t * 110);
                        break;
                    }
                    case AutoImpact.Shield:
                    {
                        p1 += 2d * Math.PI * pitch * 418 / SoundSampleRate;
                        p2 += 2d * Math.PI * pitch * 607 / SoundSampleRate;
                        p3 += 2d * Math.PI * pitch * (88 + 50 * Math.Exp(-t * 35)) / SoundSampleRate;
                        s = (Math.Sin(p1) * .3 + Math.Sin(p2) * .26 + Math.Sin(p2 * 1.49) * .18) * Math.Exp(-t * 16)
                            + Math.Sin(p3) * .7 * Math.Exp(-t * 28) + bright * .35 * Math.Exp(-t * 95);
                        break;
                    }
                    default:
                    {
                        p1 += 2d * Math.PI * pitch * (110 + 90 * Math.Exp(-t * 40)) / SoundSampleRate;
                        p2 += 2d * Math.PI * pitch * 1180 / SoundSampleRate;
                        p3 += 2d * Math.PI * pitch * 1733 / SoundSampleRate;
                        s = Math.Sin(p1) * .6 * Math.Exp(-t * 36) + bright * .58 * Math.Exp(-t * 64)
                            + (Math.Sin(p2) * .16 + Math.Sin(p3) * .11) * Math.Exp(-t * 24);
                        break;
                    }
                }
                if (critical)
                {
                    sub += 2d * Math.PI * (52 + 40 * Math.Exp(-t * 18)) / SoundSampleRate;
                    ring += 2d * Math.PI * 2637 * pitch / SoundSampleRate;
                    s += Math.Sin(sub) * .62 * Math.Exp(-t * 11) + Math.Sin(ring) * .1 * Math.Exp(-t * 14);
                }
                double envelope = Math.Min(1d, t / .0025) * Math.Pow(1d - t / length, 1.6);
                samples[i] = (float)Math.Tanh(s * 1.15 * envelope);
            }
            samples[0] = 0f;
            samples[samples.Length - 1] = 0f;
            return samples;
        }

        private void DisposeAutoImpactAudio()
        {
            foreach (var clip in autoImpactAudio)
                if (clip != null) UnityEngine.Object.Destroy(clip);
        }

        // ---------- Visual helpers ----------

        private sealed class AutoImpactFlash : MonoBehaviour
        {
            private static int live;
            private Light glow;
            private float peak, life, age;

            internal static void Spawn(Vector3 position, Color color, float intensity, float range, float duration)
            {
                if (live >= 8) return;
                var host = new GameObject("Grand Atlas impact flash") { hideFlags = HideFlags.DontSave };
                host.transform.position = position;
                var light = host.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = Color.Lerp(color, Color.white, .25f);
                light.range = range;
                light.intensity = intensity;
                light.shadows = LightShadows.None;
                var flash = host.AddComponent<AutoImpactFlash>();
                flash.glow = light;
                flash.peak = intensity;
                flash.life = Mathf.Max(.05f, duration);
                live++;
            }

            private void Update()
            {
                age += Time.deltaTime;
                float k = 1f - Mathf.Clamp01(age / life);
                if (glow != null) glow.intensity = peak * k * k;
                if (age >= life) Destroy(gameObject);
            }

            private void OnDestroy() => live = Mathf.Max(0, live - 1);
        }

        // A short knock-back and squash on the target's animated model (never its root, which the navigation drives).
        private sealed class AutoImpactPunch : MonoBehaviour
        {
            private const float Duration = .17f;
            private Vector3 restPosition, restScale, push;
            private float strength, age = Duration;
            private bool resting = true;

            internal static void Hit(Character target, Vector3 direction, float strength)
            {
                var model = target.GetMyAnim()?.transform;
                if (model == null || model == target.transform || model.parent == null) return;
                var punch = model.GetComponent<AutoImpactPunch>() ?? model.gameObject.AddComponent<AutoImpactPunch>();
                punch.Begin(direction, strength);
            }

            private void Begin(Vector3 worldDirection, float amount)
            {
                if (resting)
                {
                    restPosition = transform.localPosition;
                    restScale = transform.localScale;
                }
                push = transform.parent.InverseTransformVector(worldDirection.normalized * amount);
                strength = Mathf.Clamp(amount * 1.4f, 0f, .2f);
                age = 0f;
                resting = false;
                enabled = true;
            }

            private void LateUpdate()
            {
                if (resting) { enabled = false; return; }
                age += Time.deltaTime;
                float t = Mathf.Clamp01(age / Duration);
                float k = t < .22f ? t / .22f : Mathf.Pow(1f - (t - .22f) / .78f, 2f);
                transform.localPosition = restPosition + push * k;
                transform.localScale = Vector3.Scale(restScale, new Vector3(1f + strength * k, 1f - strength * .75f * k, 1f + strength * k));
                if (t >= 1f) Rest();
            }

            private void Rest()
            {
                transform.localPosition = restPosition;
                transform.localScale = restScale;
                resting = true;
                enabled = false;
            }

            private void OnDisable()
            {
                if (!resting) Rest();
            }
        }

        // A fading trail behind auto-attack arrows and wand bolts. It starts once the bolt leaves the caster's hand,
        // so it never draws a streak from where the bolt was spawned.
        private sealed class AutoProjectileTrail : MonoBehaviour
        {
            private static Material material;
            private WandBolt bolt;
            private TrailRenderer trail;
            private float age;

            internal static void Attach(WandBolt bolt, Color tint, bool arrow)
            {
                if (bolt == null || bolt.GetComponent<AutoProjectileTrail>() != null || !PrepareMaterial()) return;
                var trail = bolt.gameObject.AddComponent<TrailRenderer>();
                trail.material = material;
                trail.time = arrow ? .16f : .24f;
                trail.minVertexDistance = .04f;
                trail.widthCurve = AnimationCurve.EaseInOut(0f, arrow ? .055f : .13f, 1f, 0f);
                trail.startColor = new Color(tint.r, tint.g, tint.b, arrow ? .7f : .9f);
                trail.endColor = new Color(tint.r, tint.g, tint.b, 0f);
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.receiveShadows = false;
                trail.emitting = false;
                var owner = bolt.gameObject.AddComponent<AutoProjectileTrail>();
                owner.bolt = bolt;
                owner.trail = trail;
            }

            private static bool PrepareMaterial()
            {
                if (material != null) return true;
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return false;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                return true;
            }

            private void LateUpdate()
            {
                if (trail == null || bolt == null) { enabled = false; return; }
                if (trail.emitting) { enabled = false; return; }
                age += Time.deltaTime;
                if (BoltLaunchDelay(bolt) > 0f && age < .6f) { trail.Clear(); return; }
                trail.Clear();
                trail.emitting = true;
            }
        }
    }
}
