using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static readonly Color CosmicViolet = new Color(.80f, .52f, 1f);
        private static readonly Color CosmicBlue = new Color(.40f, .80f, 1f);
        private static readonly Color StarGold = new Color(1f, .83f, .44f);

        internal static void StarOrrery(Vector3 center, Color tint, float duration)
        {
            if (!PrepareMaterial()) return;
            var orbit = NewEffect("Grand Atlas celestial orrery", center + Vector3.up * 1.1f);
            orbit.AddComponent<KeystoneOrrery>().Begin(material, tint, StarGold, 2.45f, duration, null);
            var dial = new Vector3[12];
            for (int i = 0; i < dial.Length; i++)
            {
                float a = i * 2f * Mathf.PI / (dial.Length - 1f);
                float r = i % 2 == 0 ? 2.65f : 1.85f;
                dial[i] = new Vector3(Mathf.Cos(a) * r, .13f, Mathf.Sin(a) * r);
            }
            Trace(center, dial, CosmicBlue, .075f, duration, expand: true);
            KeystoneParticles.Emit(center, CosmicViolet, KeystoneParticles.Motion.Stars, 25, 3.75f, duration);
        }

        internal static void CelestialOrbit(Transform target, float duration)
        {
            if (!PrepareMaterial()) return;
            var orbit = NewEffect("Grand Atlas mana constellation", target.position + Vector3.up * 1.1f);
            orbit.AddComponent<KeystoneOrrery>().Begin(material, CosmicViolet, CosmicBlue, 1.04f, duration, target);
        }

        internal static void ConvergingStars(Transform target, Color tint, float radius, float duration)
        {
            if (!PrepareMaterial()) return;
            var orbit = NewEffect("Grand Atlas converging stars", target.position + Vector3.up * 1.1f);
            orbit.AddComponent<KeystoneOrrery>().Begin(material, tint, CosmicViolet, radius, duration, target, collapse: true);
        }

        internal static void GatherDominion(Vector3 center, float core, float radius, float duration)
        {
            if (!PrepareMaterial()) return;
            DominionCircle(center, radius, CosmicViolet, .047f, duration);
            DominionCircle(center, core, StarGold, .075f, duration);
            var orbit = NewEffect("Grand Atlas Dominion converging constellation", center + Vector3.up * 1.8f);
            orbit.AddComponent<KeystoneOrrery>().Begin(material, CosmicBlue, StarGold, radius * .86f, duration,
                null, collapse: true);
            KeystoneAreaEffect.Spawn(center, radius / 1.30f, duration, KeystoneAreaEffect.Form.Dominion,
                CosmicViolet * .75f, pulse: false);
            KeystoneParticles.Emit(center + Vector3.up * 1.5f, CosmicViolet, KeystoneParticles.Motion.Stars, 18, radius * .75f, duration);
        }

        internal static void BurstDominion(Vector3 center, float core, float radius)
        {
            KeystoneImpactLight.At(center, CosmicBlue, radius, duration: .44f);
            KeystoneAreaEffect.Spawn(center, radius / 1.30f, 1.25f, KeystoneAreaEffect.Form.Dominion, CosmicBlue);
            KeystoneAreaEffect.Spawn(center, core * .78f, .8f, KeystoneAreaEffect.Form.Dominion, StarGold);
            Wave(center, radius, CosmicBlue, .14f, .66f);
            Wave(center + Vector3.up * .32f, radius * .85f, CosmicViolet, .095f, .88f);
            DominionCircle(center, core, StarGold, .10f, .58f);
            DominionCircle(center, radius, CosmicViolet, .055f, .9f);

            var crest = new Vector3[17];
            for (int i = 0; i < crest.Length; i++)
            {
                float angle = i * Mathf.PI / 8f;
                float distance = core * (i % 2 == 0 ? 1f : .32f);
                crest[i] = new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            }
            Trace(center + Vector3.up * .30f, crest, StarGold, .12f, .72f, expand: true);
            Trace(center + Vector3.up * .25f,
                new[] { Vector3.zero, Vector3.up * 2.4f, Vector3.up * 5.2f },
                Color.Lerp(CosmicBlue, Color.white, .65f), .19f, .45f);
            KeystoneParticles.Emit(center + Vector3.up * .45f, StarGold, KeystoneParticles.Motion.Stars, 28, core * 1.7f, 1.05f);
            KeystoneParticles.Emit(center, CosmicViolet, KeystoneParticles.Motion.Stars, 38, radius, 1.5f);
        }

        private static void DominionCircle(Vector3 center, float radius, Color tint, float width, float duration)
        {
            var ring = new Vector3[41];
            for (int i = 0; i < ring.Length; i++)
            {
                float angle = i * 2f * Mathf.PI / (ring.Length - 1);
                ring[i] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            }
            Trace(center + Vector3.up * .18f, ring, tint, width, duration);
        }

        internal static void ConstellationPulse(Vector3 center)
        {
            Wave(center, 2.3f, CosmicBlue, .075f, .76f);
            var points = new Vector3[9];
            for (int i = 0; i < points.Length; i++)
            {
                float angle = i * Mathf.PI / 4f;
                float radius = i % 2 == 0 ? 1.8f : .45f;
                points[i] = new Vector3(Mathf.Cos(angle), .25f, Mathf.Sin(angle)) * radius;
            }
            Trace(center + Vector3.up * .32f, points, StarGold, .075f, .7f, expand: true);
            KeystoneParticles.Emit(center, CosmicBlue, KeystoneParticles.Motion.Stars, 24, 2.45f, 1.05f);
        }
    }

    internal sealed class KeystoneOrrery : MonoBehaviour
    {
        private const int Samples = 32;
        private LineRenderer[] rings, moons;
        private float radius, duration, started;
        private Color primary, secondary;
        private Transform follow;
        private bool collapse;

        internal void Begin(Material material, Color tint, Color stars, float radius, float duration, Transform target, bool collapse = false)
        {
            this.radius = radius;
            this.duration = duration;
            follow = target;
            this.collapse = collapse;
            started = Time.time;
            primary = tint;
            secondary = stars;
            rings = new LineRenderer[3];
            moons = new LineRenderer[3];
            for (int i = 0; i < rings.Length; i++)
            {
                rings[i] = BuildLine(material, .05f + i * .012f, Samples + 1);
                moons[i] = BuildLine(material, .105f + i * .018f, 2);
            }
            LateUpdate();
        }

        private LineRenderer BuildLine(Material material, float width, int length)
        {
            var child = new GameObject("Orrery orbit and star") { hideFlags = HideFlags.DontSave };
            child.transform.SetParent(transform, false);
            var line = child.AddComponent<LineRenderer>();
            KeystoneVineGrowth.Configure(line, material, width);
            line.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
            line.positionCount = length;
            return line;
        }

        private void LateUpdate()
        {
            if (rings == null) return;
            float age = Time.time - started;
            if (age >= duration) { Destroy(gameObject); return; }
            if (follow != null) transform.position = follow.position + Vector3.up * 1.1f;
            float scale = collapse ? Mathf.SmoothStep(1f, .18f, Mathf.Clamp01(age / duration))
                : Mathf.SmoothStep(.35f, 1f, Mathf.Clamp01(age / .55f));
            float alpha = Mathf.Min(Mathf.Clamp01(age * 5f), Mathf.Clamp01((duration - age) / .55f));
            for (int i = 0; i < rings.Length; i++)
            {
                var plane = Quaternion.Euler(i * 35f + 12f, age * 29f + i * 61f, i * 41f + 16f);
                float size = scale * radius * (1f - .17f * i);
                var ring = rings[i];
                for (int k = 0; k <= Samples; k++)
                    ring.SetPosition(k, plane * OrbitPoint(k * 2f * Mathf.PI / Samples, size));
                var tint = Color.Lerp(primary, secondary, i * .32f);
                tint.a = alpha * (i == 0 ? .8f : .64f);
                ring.startColor = tint;
                ring.endColor = tint;
                var star = moons[i];
                float angle = age * (2.6f - i * .38f) + i * 1.9f;
                star.SetPosition(0, plane * OrbitPoint(angle, size));
                star.SetPosition(1, plane * OrbitPoint(angle - .18f, size));
                var glow = Color.Lerp(secondary, Color.white, .66f);
                glow.a = alpha;
                star.startColor = glow;
                star.endColor = tint;
            }
        }

        private static Vector3 OrbitPoint(float angle, float radius) =>
            new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius * .77f);
    }
}
