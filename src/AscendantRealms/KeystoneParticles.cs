using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal sealed class KeystoneParticles : MonoBehaviour
    {
        internal enum Motion { Embers, Dust, Leaves, Ice, Spores, Stars, Wisps, Water, Impact }

        private struct Particle
        {
            public Vector3 Direction;
            public float Angle, Speed, Size, Delay, Life, Hue;
        }

        private static Material material;
        private static Texture2D texture;
        private static int active;
        private Mesh mesh;
        private Particle[] particles;
        private Vector3[] vertices;
        private Color32[] colors;
        private Color tint;
        private Motion motion;
        private float start, radius, duration;
        private Transform follow;
        private Camera view;

        internal static void Emit(Vector3 origin, Color color, Motion kind, int count,
            float radius, float duration, Transform follow = null)
        {
            if (active >= 36 || !PrepareMaterial()) return;
            var effect = new GameObject("Grand Atlas keystone particles") { hideFlags = HideFlags.DontSave };
            effect.transform.position = origin;
            effect.AddComponent<KeystoneParticles>().Begin(color, kind, count, radius, duration, follow);
        }

        private static bool PrepareMaterial()
        {
            if (material != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            const int size = 32;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) * 2f / size - 1f, (y + .5f) * 2f / size - 1f);
                float core = Mathf.Clamp01(1f - p.magnitude);
                float cross = Mathf.Clamp01(1f - Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y)) * 9f)
                    * Mathf.Pow(core, 1.7f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(core * core + .6f * cross));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            material.mainTexture = texture;
            return true;
        }

        private void Begin(Color color, Motion kind, int count, float spread, float length, Transform target)
        {
            active++;
            tint = color;
            motion = kind;
            radius = spread;
            duration = length;
            follow = target;
            start = Time.time;
            view = Camera.main ?? FindObjectOfType<Camera>();
            mesh = new Mesh { name = "Keystone particle quads", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            particles = new Particle[count];
            vertices = new Vector3[count * 4];
            colors = new Color32[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var indices = new int[count * 6];
            var random = new System.Random(GetInstanceID());
            for (int i = 0; i < count; i++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                particles[i] = new Particle
                {
                    Direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)),
                    Angle = angle,
                    Speed = .35f + .65f * (float)random.NextDouble(),
                    Size = .22f + .32f * (float)random.NextDouble(),
                    Delay = .24f * (float)random.NextDouble(),
                    Life = .52f + .48f * (float)random.NextDouble(),
                    Hue = (float)random.NextDouble()
                };
                int v = 4 * i, t = 6 * i;
                uv[v] = Vector2.zero; uv[v + 1] = Vector2.right; uv[v + 2] = Vector2.one; uv[v + 3] = Vector2.up;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = indices;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * Mathf.Max(12f, spread * 4f));
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (mesh == null) return;
            float age = (Time.time - start) / duration;
            if (age >= 1.28f) { Destroy(gameObject); return; }
            if (follow != null) transform.position = follow.position;
            Vector3 right = view != null ? view.transform.right : Vector3.right;
            Vector3 up = view != null ? view.transform.up : Vector3.up;
            float particleScale = ParticleScale(motion);
            for (int i = 0; i < particles.Length; i++)
            {
                var p = particles[i];
                float t = Mathf.Clamp01((age - p.Delay) / p.Life);
                float glide = 1f - (1f - t) * (1f - t);
                float spread = radius * p.Speed;
                Vector3 center;
                float aspect;
                switch (motion)
                {
                    case Motion.Leaves:
                    case Motion.Wisps:
                        float angle = p.Angle + t * (motion == Motion.Wisps ? 4.2f : 2.4f);
                        center = new Vector3(Mathf.Cos(angle) * spread, .14f + t * (1.3f + p.Speed), Mathf.Sin(angle) * spread);
                        aspect = .7f;
                        break;
                    case Motion.Spores:
                        center = p.Direction * spread * (.28f + t * .6f) + Vector3.up * (.16f + .95f * t * p.Speed);
                        aspect = 1f;
                        break;
                    case Motion.Ice:
                        center = p.Direction * spread * (.32f + glide * .62f)
                            + Vector3.up * Mathf.Max(.12f, (2.5f + 2.4f * p.Speed) * (1f - t));
                        aspect = 2.9f;
                        break;
                    case Motion.Water:
                        center = p.Direction * spread * t * t
                            + Vector3.up * (.15f + Mathf.Sin(t * Mathf.PI) * (1.3f + 2.7f * p.Speed));
                        aspect = 2.3f;
                        break;
                    case Motion.Impact:
                        center = p.Direction * spread * (.15f + glide) + Vector3.up * (.16f * glide);
                        aspect = 1.6f;
                        break;
                    default:
                        float rise = motion == Motion.Dust ? .48f : motion == Motion.Stars ? 1.8f : 1.25f;
                        center = p.Direction * spread * glide + Vector3.up * (.18f + Mathf.Sin(t * Mathf.PI) * p.Speed * rise);
                        aspect = motion == Motion.Dust ? .75f : 1.55f;
                        break;
                }
                float flicker = .78f + .22f * Mathf.Cos(p.Angle * 2f + t * 26f);
                float opacity = Mathf.SmoothStep(0f, 1f, t * 12f) * (1f - t) * flicker;
                float size = p.Size * particleScale * (1f - t * .45f);
                float rotation = p.Angle + t * 2f;
                Vector3 x = (Mathf.Cos(rotation) * right + Mathf.Sin(rotation) * up) * size;
                Vector3 y = (Mathf.Cos(rotation) * up - Mathf.Sin(rotation) * right) * size * aspect;
                Color color = Color.Lerp(tint, Color.white, .10f + p.Hue * .64f);
                color.a = opacity;
                int v = i * 4;
                vertices[v] = center - x - y; vertices[v + 1] = center + x - y;
                vertices[v + 2] = center + x + y; vertices[v + 3] = center - x + y;
                colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = color;
            }
            mesh.vertices = vertices;
            mesh.colors32 = colors;
        }

        private static float ParticleScale(Motion motion)
        {
            switch (motion)
            {
                case Motion.Ice:
                case Motion.Water: return .43f;
                case Motion.Dust: return .80f;
                case Motion.Embers:
                case Motion.Stars: return .59f;
                case Motion.Impact: return .22f;
                default: return .85f;
            }
        }

        private void OnDestroy()
        {
            if (mesh == null) return;
            active--;
            Destroy(mesh);
        }

        internal static void Dispose()
        {
            if (material != null) Destroy(material);
            if (texture != null) Destroy(texture);
            material = null;
            texture = null;
        }
    }
}
