using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static Material material;

        internal static Color ColorFor(string technique)
        {
            switch (technique)
            {
                case "Arc": return new Color(.30f, .73f, 1f);
                case "Spear": return new Color(.72f, .91f, 1f);
                case "Grove":
                case "Seed": return new Color(.55f, .92f, .34f);
                case "Briars":
                case "Spores": return new Color(.72f, .86f, .20f);
                case "Moonwell":
                case "Wisps": return new Color(.53f, .92f, .86f);
                case "Ash":
                case "Sunburst": return new Color(1f, .52f, .16f);
                case "Quake": return new Color(.99f, .69f, .38f);
                case "Comet":
                case "Drowse": return new Color(.77f, .55f, 1f);
                case "Hail": return new Color(.61f, .91f, 1f);
                case "Arrow":
                case "Volley":
                case "Bramble":
                case "Hunt":
                case "Bark": return new Color(.56f, .91f, .32f);
                case "Cloud": return new Color(.45f, .64f, 1f);
                case "Geyser": return new Color(.22f, .89f, 1f);
                case "Blood": return new Color(.99f, .28f, .37f);
                case "Sun": return new Color(1f, .65f, .22f);
                case "Cosmic": return new Color(.68f, .58f, 1f);
                default: return new Color(.89f, .76f, .50f);
            }
        }

        internal static void Bolt(Vector3 start, Vector3 end, Color color, float width)
        {
            var path = new Vector3[9];
            var direction = end - start;
            Vector3 cross = Vector3.Cross(direction, Vector3.up).normalized;
            if (cross.sqrMagnitude < .01f) cross = Vector3.right;
            float spread = Mathf.Min(.45f, direction.magnitude * .1f);
            for (int i = 0; i < path.Length; i++)
            {
                float fraction = i / (path.Length - 1f);
                path[i] = direction * fraction + cross * (Mathf.Sin(fraction * Mathf.PI) * Mathf.Sin(i * 6.7f) * spread);
            }
            Trace(start, path, color, width, .45f, lightning: true);
        }

        internal static void Ring(Vector3 center, float radius, Color color)
            => Wave(center, radius, color, .10f, .75f);

        internal static void PaladinGroundSeal(Vector3 center, float radius, Color color, float duration)
        {
            var ring = new Vector3[49];
            for (int i = 0; i < ring.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / (ring.Length - 1);
                ring[i] = new Vector3(Mathf.Cos(angle), .12f, Mathf.Sin(angle)) * radius;
            }
            Trace(center, ring, color, .12f, duration);
            var rays = new Vector3[17];
            for (int i = 0; i < rays.Length; i++)
            {
                float angle = Mathf.PI * i / 8f;
                float length = radius * (i % 2 == 0 ? .77f : .27f);
                rays[i] = new Vector3(Mathf.Cos(angle) * length, .22f, Mathf.Sin(angle) * length);
            }
            Trace(center, rays, color, .09f, duration);
        }

        internal static void ArcaneFragment(Vector3 origin, Vector3 end, int index)
        {
            var color = Color.Lerp(new Color(.45f, .71f, 1f), new Color(.90f, .66f, 1f), index * .35f);
            var delta = end - origin;
            var side = Vector3.Cross(delta, Vector3.up).normalized * (index % 2 == 0 ? .27f : -.27f);
            var path = new[]
            {
                Vector3.zero,
                delta * .33f + side + Vector3.up * (.18f + index * .08f),
                delta * .72f + side * .45f + Vector3.up * .12f,
                delta
            };
            Trace(origin, path, color, .032f, .38f);
            KeystoneParticles.Emit(origin, color, KeystoneParticles.Motion.Stars, 4, .45f, .48f);
        }

        internal static void Wave(Vector3 center, float radius, Color color, float width, float duration)
        {
            var path = new Vector3[41];
            for (int i = 0; i < path.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / (path.Length - 1f);
                path[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            }
            Trace(center + Vector3.up * .24f, path, color, width, duration, expand: true);
        }

        internal static void StarlightTrail(Vector3 start, Vector3 end, Color tint, bool ricochet = false, bool returnFlow = false)
        {
            Vector3 travel = end - start;
            if (travel.sqrMagnitude < .01f) return;
            Vector3 side = Vector3.Cross(Vector3.up, travel).normalized;
            float arc = Mathf.Clamp(travel.magnitude * .09f, .22f, 1.05f);
            var path = new Vector3[11];
            for (int i = 0; i < path.Length; i++)
            {
                float t = i / (path.Length - 1f);
                float bow = Mathf.Sin(t * Mathf.PI);
                path[i] = travel * t + Vector3.up * (arc * bow)
                    + side * (ricochet || returnFlow ? .28f * bow : 0f);
            }
            Trace(start, path, tint, returnFlow ? .027f : .054f, returnFlow ? .44f : .40f, lightning: true);
            if (!returnFlow)
            {
                Vector3 tip = path[path.Length - 1], heading = (tip - path[path.Length - 2]).normalized;
                var feathers = new[] { tip - heading * .33f + side * .14f, tip, tip - heading * .33f - side * .14f };
                Trace(start, feathers, Color.Lerp(tint, Color.white, .34f), .04f, .36f);
            }
            KeystoneParticles.Emit(end, tint, KeystoneParticles.Motion.Stars, returnFlow ? 4 : 7, .45f, .45f);
        }

        internal static void FallingStar(Vector3 center, Color color, float duration)
        {
            if (PrepareMaterial()) KeystoneMeteor.Launch(center, color, duration, material);
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Stars, 16, 2.8f, duration);
        }

        internal static void StarImpact(Vector3 center, Color color, float radius)
        {
            Color hot = new Color(1f, .77f, .42f);
            KeystoneImpactLight.At(center, color, radius);
            KeystoneParticles.Emit(center, hot, KeystoneParticles.Motion.Embers, 46, radius * 1.15f, 1.1f);
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Stars, 28, radius * .86f, 1.4f);
            KeystoneParticles.Emit(center, color * .65f, KeystoneParticles.Motion.Dust, 19, radius * 1.25f, 1.6f);
        }

        internal static void FlameCrownBurst(Transform target, bool followUp = false)
        {
            var vermilion = new Color(1f, .19f, .035f);
            var amber = new Color(1f, .50f, .075f);
            var core = new Color(1f, .89f, .51f);
            var ground = target.position;
            float radius = followUp ? 2f : 2.7f;
            KeystoneAreaEffect.Spawn(ground, radius, 1.35f, KeystoneAreaEffect.Form.Solar, vermilion);
            KeystoneImpactLight.At(ground, amber, radius * 1.55f);
            Wave(ground, radius, vermilion, .16f, .6f);
            Wave(ground + Vector3.up * .32f, radius * .62f, core, .08f, .48f);
            KeystoneParticles.Emit(ground + Vector3.up * .2f, vermilion, KeystoneParticles.Motion.Embers,
                44, radius, 1.35f, target);
            KeystoneParticles.Emit(ground + Vector3.up * .7f, amber, KeystoneParticles.Motion.Embers,
                36, radius * .72f, 1.08f);
            KeystoneParticles.Emit(ground + Vector3.up * 1.25f, core, KeystoneParticles.Motion.Stars,
                14, radius * .5f, .7f);
        }

        internal static void GroundPulse(Vector3 center, Color color, float radius, KeystoneParticles.Motion motion)
        {
            Wave(center, radius, color, .06f, .72f);
            if (motion != KeystoneParticles.Motion.Ice)
                Wave(center, radius * .72f, Color.Lerp(color, Color.white, .4f), .045f, .44f);
            KeystoneParticles.Emit(center, color, motion, 25, radius * .92f, 1.06f);
        }

        internal static void NatureArrow(Vector3 start, Vector3 hit, Color color)
        {
            var travel = hit - start;
            if (travel.sqrMagnitude < .01f) return;
            var perpendicular = Vector3.Cross(travel.normalized, Vector3.up);
            if (perpendicular.sqrMagnitude < .01f) perpendicular = Vector3.right;
            var head = travel - travel.normalized * .45f;
            Trace(start, new[] { Vector3.zero, travel * .22f, travel * .55f, head,
                head + perpendicular * .16f, travel, head - perpendicular * .16f, head },
                color, .073f, .36f, lightning: true);
            KeystoneParticles.Emit(hit, color, KeystoneParticles.Motion.Leaves, 8, .65f, .56f);
        }

        internal static void StormStrike(Vector3 center, Color color, float radius)
        {
            KeystoneAreaEffect.Spawn(center, radius, .92f, KeystoneAreaEffect.Form.Thunder, color);
            for (int i = 0; i < 3; i++)
            {
                float theta = (Time.frameCount % 19) * .33f + i * 2.1f;
                var hit = center + new Vector3(Mathf.Cos(theta) * 2f, .25f, Mathf.Sin(theta) * 2f);
                Bolt(hit + new Vector3(.35f, 3.5f, .2f), hit, color, .075f);
            }
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Stars, 22, 3.4f, .74f);
        }

        internal static void WaterEruption(Vector3 center, Color color)
        {
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Water, 54, 2.3f, 1.05f);
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Dust, 17, 3.6f, .85f);
        }

        internal static void Spear(Vector3 center, Color color)
        {
            var impact = center + Vector3.up * .45f;
            var shaft = new Vector3(1.25f, 7.5f, -.80f);
            var cross = Vector3.Cross(shaft, Vector3.up).normalized;
            var path = new[]
            {
                shaft, shaft * .72f, shaft * .45f, shaft * .15f,
                shaft * .20f + cross * .32f, Vector3.zero, shaft * .20f - cross * .32f,
                shaft * .15f
            };
            Trace(impact, path, color, .20f, .49f, lightning: true);
            Ring(center, 2.1f, color);
            Spikes(center, color, 1.4f);
            KeystoneImpactLight.At(center, color, 3f);
            KeystoneParticles.Emit(center, color, KeystoneParticles.Motion.Stars, 29, 2.4f, .64f);
        }

        internal static void Spikes(Vector3 center, Color color, float radius)
        {
            for (int i = 0; i < 6; i++)
            {
                float angle = i * 2f * Mathf.PI / 6f;
                var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var origin = center + radial * radius * .55f + Vector3.up * .25f;
                var path = new[] { Vector3.zero, radial * .18f + Vector3.up * .9f, radial * radius * .54f };
                Trace(origin, path, color, .10f, .55f, expand: true);
            }
        }

        private static void Trace(Vector3 origin, Vector3[] points, Color color, float width, float duration,
            bool expand = false, bool lightning = false)
        {
            if (!PrepareMaterial()) return;

            var effect = new GameObject("Grand Atlas keystone effect") { hideFlags = HideFlags.DontSave };
            effect.transform.position = origin;
            var line = MakeLine(effect);
            LineRenderer glow = null;
            if (lightning)
            {
                var halo = new GameObject("Keystone glow") { hideFlags = HideFlags.DontSave };
                halo.transform.SetParent(effect.transform, false);
                glow = MakeLine(halo);
            }
            effect.AddComponent<KeystoneTrace>().Initialize(line, glow, points, color, width, duration, expand);
        }

        private static bool PrepareMaterial()
        {
            if (material != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("UI/Default");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        private static LineRenderer MakeLine(GameObject effect)
        {
            var line = effect.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = false;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        internal static void Dispose()
        {
            if (material != null) Object.Destroy(material);
            material = null;
            DisposeTotemArt();
            KeystoneAreaEffect.Dispose();
            KeystoneParticles.Dispose();
        }
    }

    internal sealed class KeystoneTrace : MonoBehaviour
    {
        private LineRenderer line, glow;
        private Vector3[] points;
        private Color color;
        private float width, duration, start;
        private bool expand;

        internal void Initialize(LineRenderer line, LineRenderer glow, Vector3[] points, Color color,
            float width, float duration, bool expand)
        {
            this.line = line;
            this.glow = glow;
            this.points = points;
            this.color = color;
            this.width = width;
            this.duration = duration;
            this.expand = expand;
            start = Time.time;
            Update();
        }

        private void Update()
        {
            if (line == null) return;
            float age = Time.time - start;
            if (age >= duration) { Destroy(gameObject); return; }
            float fade = 1f - age / duration;
            if (expand) transform.localScale = Vector3.one * Mathf.Lerp(.35f, 1f, Mathf.Clamp01(age / .35f));
            int visible = glow == null ? points.Length : Mathf.Min(points.Length, 2 + Mathf.FloorToInt(age / .018f));
            Color tint = glow == null ? color : Color.Lerp(color, Color.white, .65f);
            float impactWidth = width * Mathf.Lerp(.55f, 1.5f, fade * fade);
            Paint(line, tint, impactWidth, fade, visible);
            if (glow != null) Paint(glow, color, width * 2.8f, fade * .28f, visible);
        }

        private void Paint(LineRenderer renderer, Color tint, float thickness, float alpha, int visible)
        {
            tint.a = alpha;
            renderer.startColor = tint;
            renderer.endColor = tint;
            renderer.startWidth = thickness;
            renderer.endWidth = thickness * .75f;
            renderer.positionCount = visible;
            for (int i = 0; i < visible; i++) renderer.SetPosition(i, points[i]);
        }
    }
}
