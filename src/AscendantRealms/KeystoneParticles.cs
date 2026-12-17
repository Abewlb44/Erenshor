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
        private static Material originalMaterial;
        private static Texture2D originalTexture;
        private static int active;
        private static int signatureActive;
        private Mesh mesh;
        private Particle[] particles;
        private Vector3[] vertices;
        private Color32[] colors;
        private Color tint;
        private Motion motion;
        private float start, radius, duration;
        private Transform follow;
        private Vector3 followOffset;
        private bool signature;
        private Camera view;
        private const int TextureCell = 48;
        private const int TextureColumns = 3;

        internal static void Emit(Vector3 origin, Color color, Motion kind, int count,
            float radius, float duration, Transform follow = null, bool signature = false)
        {
            if (signature ? signatureActive >= 24 || !PrepareMaterial() : active >= 36 || !PrepareOriginalMaterial()) return;
            var effect = new GameObject("Grand Atlas keystone particles") { hideFlags = HideFlags.DontSave };
            effect.transform.position = origin;
            effect.AddComponent<KeystoneParticles>().Begin(color, kind, count, radius, duration, follow, signature);
        }

        private static bool PrepareOriginalMaterial()
        {
            if (originalMaterial != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return false;
            originalMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            const int size = 32;
            originalTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) * 2f / size - 1f, (y + .5f) * 2f / size - 1f);
                float core = Mathf.Clamp01(1f - p.magnitude);
                float cross = Mathf.Clamp01(1f - Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y)) * 9f) * Mathf.Pow(core, 1.7f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(core * core + .6f * cross));
            }
            originalTexture.SetPixels32(pixels);
            originalTexture.Apply(false, true);
            originalMaterial.mainTexture = originalTexture;
            return true;
        }

        private static bool PrepareMaterial()
        {
            if (material != null) return true;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            const int size = TextureColumns * TextureCell;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x % TextureCell + .5f) * 2f / TextureCell - 1f,
                    (y % TextureCell + .5f) * 2f / TextureCell - 1f);
                var kind = (Motion)(x / TextureCell + TextureColumns * (y / TextureCell));
                pixels[y * size + x] = new Color(1f, 1f, 1f, ShapeOpacity(kind, p));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            material.mainTexture = texture;
            return true;
        }

        private static float ShapeOpacity(Motion kind, Vector2 p)
        {
            float x = Mathf.Abs(p.x), y = Mathf.Abs(p.y);
            float disk = Mathf.Clamp01(1f - p.magnitude);
            float alpha = kind switch
            {
                Motion.Embers => Mathf.Clamp01((.80f - (x * (1.45f + p.y * .48f) + y * .74f)) * 3f) * (.8f + .2f * -p.y),
                Motion.Dust => Mathf.Pow(disk, 2.8f) * .68f,
                Motion.Leaves => Mathf.Clamp01((.87f - (x * 1.48f + y * .93f)) * 5f) * (.60f + .40f * (1f - x)),
                Motion.Ice => Mathf.Clamp01((.83f - (x * 2.3f + y * .83f)) * 9f) * (.55f + .45f * (1f - p.x)),
                Motion.Spores => disk * disk + .27f * Mathf.Clamp01(1f - Mathf.Abs(p.magnitude - .52f) * 11f),
                Motion.Stars => disk * disk + .65f * Mathf.Clamp01(1f - Mathf.Min(x, y) * 10f) * Mathf.Pow(disk, 1.55f),
                Motion.Wisps => Mathf.Clamp01(1f - Mathf.Abs(p.x - .28f * Mathf.Sin(p.y * 3.2f)) * 3.4f - y * .72f) * disk,
                Motion.Water => Mathf.Clamp01((.93f - (x * (1.3f + p.y * .62f) + y * .95f)) * 5f) * (.60f + .40f * (1f - x)),
                _ => Mathf.Clamp01((.9f - (x * 3.8f + y)) * 5f)
            };
            return Mathf.Clamp01(alpha * Mathf.Clamp01((1f - Mathf.Max(x, y)) * 8f));
        }

        private void Begin(Color color, Motion kind, int count, float spread, float length, Transform target, bool signature)
        {
            this.signature = signature;
            if (signature) signatureActive++;
            else active++;
            tint = color;
            motion = kind;
            radius = spread;
            duration = length;
            follow = target;
            if (signature && follow != null) followOffset = transform.position - follow.position;
            start = Time.time;
            view = Camera.main ?? FindObjectOfType<Camera>();
            mesh = new Mesh { name = "Keystone particle quads", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = signature ? material : originalMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            particles = new Particle[count];
            vertices = new Vector3[count * 4];
            colors = new Color32[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var indices = new int[count * 6];
            float cell = 1f / TextureColumns;
            float padding = .5f / (TextureColumns * TextureCell);
            var uvStart = signature ? new Vector2((int)motion % TextureColumns, (int)motion / TextureColumns) * cell + Vector2.one * padding : Vector2.zero;
            float uvSize = signature ? cell - 2f * padding : 1f;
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
                uv[v] = uvStart;
                uv[v + 1] = uvStart + Vector2.right * uvSize;
                uv[v + 2] = uvStart + Vector2.one * uvSize;
                uv[v + 3] = uvStart + Vector2.up * uvSize;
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
            if (follow != null) transform.position = follow.position + followOffset;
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
            if (signature) signatureActive--;
            else active--;
            Destroy(mesh);
        }

        internal static void Dispose()
        {
            if (material != null) Destroy(material);
            if (texture != null) Destroy(texture);
            if (originalMaterial != null) Destroy(originalMaterial);
            if (originalTexture != null) Destroy(originalTexture);
            material = null;
            texture = null;
            originalMaterial = null;
            originalTexture = null;
        }
    }
}
