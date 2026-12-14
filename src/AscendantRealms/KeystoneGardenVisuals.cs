using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static readonly Color BloomGold = new Color(1f, .87f, .50f);
        private static readonly Color BloomWhite = new Color(1f, .96f, .78f);

        internal static void ArrowHail(Vector3 center, Color color, float radius, bool bramble)
        {
            if (!PrepareMaterial()) return;
            var wave = new GameObject("Grand Atlas arrow hail") { hideFlags = HideFlags.DontSave };
            wave.transform.position = center;
            wave.AddComponent<KeystoneArrowHail>().Begin(material, color, radius, bramble ? 19 : 14);
        }

        internal static void StarlightArrowBurst(Vector3 center, Color tint, int count)
        {
            if (!PrepareMaterial()) return;
            var burst = NewEffect("Grand Atlas rising Starlight arrows", center);
            burst.AddComponent<KeystoneArrowHail>().Begin(material, tint, 2.3f, count, rise: true);
            KeystoneParticles.Emit(center, tint, KeystoneParticles.Motion.Stars, 14, .8f, .65f);
        }

        internal static void GraspingBramble(Transform target, Color tint, float duration)
        {
            if (!PrepareMaterial()) return;
            var roots = NewEffect("Grand Atlas bramble roots", target.position);
            roots.AddComponent<KeystoneVineGrowth>().Begin(material, tint, 5, .82f, 1.28f, duration, target, true);
            KeystoneParticles.Emit(target.position, new Color(.81f, .68f, .32f),
                KeystoneParticles.Motion.Dust, 15, 1.25f, .72f);
        }

        internal static void SpringRipple(Vector3 center, Color tint, float radius)
        {
            KeystoneAreaEffect.Spawn(center, radius, 1.28f, KeystoneAreaEffect.Form.Spring, tint);
            KeystoneParticles.Emit(center, tint, KeystoneParticles.Motion.Leaves, 24, radius * .8f, 1.3f);
        }

        internal static void SeedSprout(Vector3 center, Color tint, float duration)
        {
            if (!PrepareMaterial()) return;
            var garden = NewEffect("Grand Atlas seed of eternity", center);
            garden.AddComponent<KeystoneVineGrowth>().Begin(material, tint, 4, .72f, 1.4f, duration, null, false, .6f);
            KeystoneFloralBurst.Spawn(center, material, BloomGold, 6, .9f, duration, null);
            KeystoneParticles.Emit(center, BloomGold, KeystoneParticles.Motion.Wisps, 13, .92f, duration);
        }

        internal static void RecipientBloom(Transform recipient)
        {
            if (!PrepareMaterial()) return;
            KeystoneFloralBurst.Spawn(recipient.position, material, BloomWhite, 9, .88f, 1.1f, recipient);
            KeystoneParticles.Emit(recipient.position, BloomGold, KeystoneParticles.Motion.Wisps,
                16, .86f, 1f, recipient);
        }

        internal static void HealingWisp(Vector3 origin, Transform target, Color tint, float duration)
        {
            if (!PrepareMaterial()) return;
            var flight = NewEffect("Grand Atlas healing wisp", origin);
            flight.AddComponent<KeystoneWispFlight>().Begin(material, tint, target, duration);
        }

        internal static void ThunderOrb(Vector3 origin, Transform target, Color tint, float duration)
        {
            if (!PrepareMaterial()) return;
            var flight = NewEffect("Grand Atlas thunder orb", origin);
            flight.AddComponent<KeystoneWispFlight>().Begin(material, tint, target, duration);
            KeystoneParticles.Emit(origin, tint, KeystoneParticles.Motion.Stars, 8, .45f, duration);
        }

        private static GameObject NewEffect(string name, Vector3 position)
        {
            var effect = new GameObject(name) { hideFlags = HideFlags.DontSave };
            effect.transform.position = position;
            return effect;
        }
    }

    internal sealed class KeystoneVineGrowth : MonoBehaviour
    {
        private const int Segments = 18;
        private LineRenderer[] vines;
        private Vector3[][] paths;
        private Color tint;
        private float start, duration, grow;
        private Transform follow;

        internal void Begin(Material material, Color tint, int count, float radius, float height,
            float duration, Transform target, bool grasps, float growthFraction = .22f)
        {
            this.tint = tint;
            this.duration = duration;
            grow = Mathf.Max(.12f, duration * growthFraction);
            follow = target;
            start = Time.time;
            vines = new LineRenderer[count];
            paths = new Vector3[count][];
            for (int i = 0; i < count; i++)
            {
                float phase = i * 2.39996f;
                var radial = new Vector3(Mathf.Cos(phase), 0f, Mathf.Sin(phase));
                var branch = new GameObject("Tapered vine") { hideFlags = HideFlags.DontSave };
                branch.transform.SetParent(transform, false);
                var line = branch.AddComponent<LineRenderer>();
                Configure(line, material, grasps ? .13f : .092f);
                vines[i] = line;
                var points = paths[i] = new Vector3[Segments];
                for (int k = 0; k < Segments; k++)
                {
                    float t = k / (Segments - 1f);
                    if (grasps)
                    {
                        float wrap = phase + t * 1.55f;
                        var turns = new Vector3(Mathf.Cos(wrap), 0f, Mathf.Sin(wrap));
                        points[k] = Vector3.Lerp(radial * radius, turns * .48f, t)
                            + Vector3.up * (.09f + Mathf.Pow(t, 1.42f) * height);
                    }
                    else
                    {
                        var tangent = Vector3.Cross(Vector3.up, radial);
                        points[k] = radial * radius * (.26f + (i % 3) * .19f + .18f * t)
                            + tangent * (.19f * Mathf.Sin(t * Mathf.PI * 1.3f)) + Vector3.up * (.10f + t * height);
                    }
                }
            }
            LateUpdate();
        }

        internal static void Configure(LineRenderer line, Material material, float width)
        {
            line.sharedMaterial = material;
            line.useWorldSpace = false;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.widthCurve = new AnimationCurve(new Keyframe(0f, .8f), new Keyframe(.28f, 1f), new Keyframe(1f, .10f));
            line.widthMultiplier = width;
        }

        private void LateUpdate()
        {
            if (vines == null) return;
            float age = Time.time - start;
            if (age >= duration) { Destroy(gameObject); return; }
            if (follow != null) transform.position = follow.position;
            for (int i = 0; i < vines.Length; i++)
            {
                float progress = Mathf.Clamp01((age - .022f * i) / grow);
                var line = vines[i];
                var path = paths[i];
                int count = 2 + Mathf.FloorToInt(progress * (Segments - 2));
                line.positionCount = count;
                for (int p = 0; p < count - 1; p++) line.SetPosition(p, path[p]);
                line.SetPosition(count - 1, Vector3.Lerp(path[count - 2], path[count - 1],
                    Mathf.Clamp01(progress * (Segments - 1) - count + 2)));
                float alpha = Mathf.Min(Mathf.Clamp01(progress * 4f), Mathf.Clamp01((duration - age) / .30f));
                var startColor = Color.Lerp(tint, new Color(.22f, .29f, .06f), .52f);
                var endColor = Color.Lerp(tint, new Color(.92f, .90f, .40f), .37f);
                startColor.a = endColor.a = alpha;
                line.startColor = startColor;
                line.endColor = endColor;
            }
        }
    }
}
