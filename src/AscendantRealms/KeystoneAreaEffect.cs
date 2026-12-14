using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal sealed partial class KeystoneAreaEffect : MonoBehaviour
    {
        internal enum Form
        {
            Spring, Seed, Moon, Dream, Spores, Blight, Venom, Ash, PhoenixAsh, Solar,
            Quake, Mountain, Hail, MoonGeyser, IceGeyser, StoneGeyser, Bramble, Canopy,
            Cloud, Thunder, Crater, Eclipse, Convergence, Dominion, Cosmic, Briars, Phoenix, Fortress
        }

        private struct Grain
        {
            internal float Angle, Spread, Height, Turn, Delay;
        }

        private static Material shared;
        private static Texture2D texture;
        private static int active;
        private static readonly Vector2 SolidUv = new Vector2(.88f, .88f);
        private static readonly Vector2 SoftMin = new Vector2(.015f, .015f);
        private static readonly Vector2 SoftMax = new Vector2(.735f, .735f);
        private readonly List<Vector3> vertices = new List<Vector3>(1152);
        private readonly List<Vector2> uvs = new List<Vector2>(1152);
        private readonly List<Color32> colors = new List<Color32>(1152);
        private readonly List<int> indices = new List<int>(1152);
        private Grain[] grains;
        private Mesh mesh;
        private Camera view;
        private Form form;
        private Color tint;
        private float radius, duration, started;
        private bool pulse;
        private PhoenixTrajectory phoenixFlight;
        private Vector3 slideOrigin, slideDisplacement;
        private float slideTime;

        internal static KeystoneAreaEffect Spawn(Vector3 center, float radius, float duration, Form form, Color tint, bool pulse = true)
        {
            if (active >= 22 || !Prepare()) return null;
            var origin = center + Vector3.up * .19f;
            // NPC pivots can sit below the floor or above it during knock-ups.
            if (Physics.Raycast(center + Vector3.up * .9f, Vector3.down, out var floor, 2.3f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && floor.collider.GetComponentInParent<Character>() == null && floor.normal.y > .45f)
                origin.y = floor.point.y + .12f;
            var effect = new GameObject("Grand Atlas " + form) { hideFlags = HideFlags.DontSave };
            effect.transform.position = origin;
            var area = effect.AddComponent<KeystoneAreaEffect>();
            area.Begin(radius, duration, form, tint, pulse);
            return area;
        }

        internal static void LaunchPhoenix(PhoenixTrajectory flight, Color tint)
        {
            if (active >= 22 || !Prepare()) return;
            var effect = new GameObject("Grand Atlas Phoenix Flame projectile") { hideFlags = HideFlags.DontSave };
            effect.transform.position = flight.Start + Vector3.up * 1.2f;
            var bird = effect.AddComponent<KeystoneAreaEffect>();
            bird.phoenixFlight = flight;
            bird.Begin(24f, PhoenixTrajectory.Duration, Form.Phoenix, tint, true);
        }

        internal void SlideBy(Vector3 displacement, float seconds)
        {
            slideOrigin = transform.position;
            slideDisplacement = displacement;
            slideTime = seconds;
        }

        private static bool Prepare()
        {
            if (shared != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return false;
            shared = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3005 };
            const int size = 64;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var plane = new Vector2((x - 24f) / 22.8f, (y - 24f) / 22.8f);
                float fade = Mathf.Pow(Mathf.Max(0f, 1f - plane.sqrMagnitude), 2f);
                if (x >= 51 && y >= 51) fade = 1f;
                pixels[y * size + x] = new Color(1f, 1f, 1f, fade);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            shared.mainTexture = texture;
            return true;
        }

        private void Begin(float spread, float length, Form style, Color color, bool impact)
        {
            active++;
            form = style;
            radius = spread;
            duration = length;
            tint = color;
            pulse = impact;
            started = Time.time;
            view = Camera.main;
            var random = new System.Random(GetInstanceID());
            grains = new Grain[32];
            for (int i = 0; i < grains.Length; i++)
                grains[i] = new Grain
                {
                    Angle = i * 2.399963f + (float)random.NextDouble() * .28f,
                    Spread = .28f + (float)random.NextDouble() * .72f,
                    Height = .45f + (float)random.NextDouble() * .55f,
                    Turn = (float)random.NextDouble() * 6.28f,
                    Delay = (float)random.NextDouble() * .27f
                };
            mesh = new Mesh { name = "Animated keystone area geometry", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shared;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            LateUpdate();
        }

        private void LateUpdate()
        {
            float age = Mathf.Clamp01((Time.time - started) / duration);
            if (age >= 1f) { Destroy(gameObject); return; }
            if (slideTime > 0f) transform.position = slideOrigin + slideDisplacement * Mathf.Clamp01((Time.time - started) / slideTime);
            vertices.Clear();
            uvs.Clear();
            colors.Clear();
            indices.Clear();
            Render(age);
            mesh.Clear(false);
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * Mathf.Max(20f, radius * 2.8f));
        }

        private void OnDestroy()
        {
            active--;
            if (mesh != null) Destroy(mesh);
        }

        internal static void Dispose()
        {
            if (shared != null) Destroy(shared);
            if (texture != null) Destroy(texture);
            shared = null;
            texture = null;
        }

        private static Vector3 Radial(float angle) => new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        private static Color Alpha(Color color, float alpha) => new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha));
        private static Color Light(Color color, float strength) => Color.Lerp(color, new Color(1f, .96f, .72f), strength);
        private static float Rise(float t) => 1f - (1f - t) * (1f - t);
        private static float Envelope(float t, float fadeIn = .12f) =>
            Mathf.SmoothStep(0f, 1f, t / fadeIn) * Mathf.SmoothStep(0f, 1f, (1f - t) / .32f);

        private void Vertex(Vector3 point, Vector2 uv, Color color)
        {
            indices.Add(vertices.Count);
            vertices.Add(point);
            uvs.Add(uv);
            colors.Add(color);
        }

        private void Face(Vector3 a, Vector3 b, Vector3 c, Color color) => Face(a, b, c, color, color, color);

        private void Face(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
        {
            Vertex(a, SolidUv, ca);
            Vertex(b, SolidUv, cb);
            Vertex(c, SolidUv, cc);
        }

        private void Soft(Vector3 point, Vector3 side, Vector3 up, Color color)
        {
            Vector3 a = point - side - up, b = point + side - up, c = point + side + up, d = point - side + up;
            var bottomRight = new Vector2(SoftMax.x, SoftMin.y);
            var topLeft = new Vector2(SoftMin.x, SoftMax.y);
            Vertex(a, SoftMin, color); Vertex(b, bottomRight, color); Vertex(c, SoftMax, color);
            Vertex(a, SoftMin, color); Vertex(c, SoftMax, color); Vertex(d, topLeft, color);
        }

        private void Glow(Vector3 point, float width, float height, Color color)
        {
            var camera = view != null ? view.transform : null;
            Soft(point, (camera != null ? camera.right : Vector3.right) * width,
                (camera != null ? camera.up : Vector3.up) * height, color);
        }

        private void Surface(float spread, Color color) =>
            Soft(Vector3.up * .035f, Vector3.right * spread, Vector3.forward * spread, color);

        private void FieldBoundary(float age)
        {
            float opacity = Mathf.SmoothStep(0f, 1f, age / .04f) * Mathf.SmoothStep(0f, 1f, (1f - age) / .16f);
            Color border = Alpha(new Color(.07f, .09f, .13f), opacity * .67f);
            Color edge = Alpha(Light(tint, .36f), opacity * .73f);
            Vector3 height = Vector3.up * .085f;
            const int segments = 48;
            float thickness = Mathf.Clamp(radius * .014f, .035f, .08f);
            for (int i = 0; i < segments; i++)
            {
                var leading = Radial(i * Mathf.PI * 2f / segments);
                var trailing = Radial((i + 1) * Mathf.PI * 2f / segments);
                var outerA = leading * radius + height;
                var outerB = trailing * radius + height;
                var innerA = leading * (radius - thickness) + height;
                var innerB = trailing * (radius - thickness) + height;
                var shadeA = leading * (radius - 2f * thickness) + height;
                var shadeB = trailing * (radius - 2f * thickness) + height;
                Face(shadeA, shadeB, innerB, border);
                Face(shadeA, innerB, innerA, border);
                Face(innerA, innerB, outerB, edge);
                Face(innerA, outerB, outerA, edge);
            }
        }

        private void Breaker(float spread, float halfWidth, float relief, float time, Color color)
        {
            const int count = 32;
            Color clear = Alpha(color, 0f);
            for (int i = 0; i < count; i++)
            {
                Vector3 Point(int index, float offset, float raise)
                {
                    float angle = index * Mathf.PI * 2f / count;
                    float wave = Mathf.Sin(angle * 7f + time * 8f) * halfWidth * .42f;
                    return Radial(angle) * (Mathf.Max(.08f, spread + offset + wave))
                        + Vector3.up * (.055f + relief * raise * (.8f + .2f * Mathf.Cos(angle * 5f)));
                }
                var innerA = Point(i, -halfWidth, 0f); var innerB = Point(i + 1, -halfWidth, 0f);
                var crestA = Point(i, 0f, 1f); var crestB = Point(i + 1, 0f, 1f);
                var outerA = Point(i, halfWidth, 0f); var outerB = Point(i + 1, halfWidth, 0f);
                Face(innerA, innerB, crestB, clear, clear, color);
                Face(innerA, crestB, crestA, clear, color, color);
                Face(crestA, crestB, outerB, color, color, clear);
                Face(crestA, outerB, outerA, color, clear, clear);
            }
        }

        private void Shard(Vector3 point, Vector3 axis, float width, Color color)
        {
            var side = Vector3.Cross(axis.normalized, Vector3.forward);
            if (side.sqrMagnitude < .1f) side = Vector3.Cross(axis.normalized, Vector3.right);
            side = side.normalized * width;
            var other = Vector3.Cross(axis.normalized, side);
            var mid = point + axis * .29f;
            var tip = point + axis;
            Face(mid + side, mid + other, tip, color);
            Face(mid + other, mid - side, tip, Light(color, .35f));
            Face(mid - side, mid - other, tip, Alpha(color * .68f, color.a));
            Face(mid - other, mid + side, tip, Alpha(color * .46f, color.a));
            Face(point, mid + other, mid + side, Alpha(color * .65f, color.a));
            Face(point, mid - side, mid + other, color);
        }

        private void Leaf(Vector3 point, Vector3 length, Vector3 side, Color color)
        {
            var middle = point + length * .53f;
            var rib = middle + Vector3.up * side.magnitude * .27f;
            var tip = point + length;
            Face(point, middle + side, rib, color);
            Face(rib, middle + side, tip, Light(color, .37f));
            Face(point, rib, middle - side, Alpha(color * .68f, color.a));
            Face(rib, tip, middle - side, color);
        }
    }
}
