using UnityEngine;
using UnityEngine.Rendering;

namespace AscendantRealms
{
    internal sealed class KeystoneArrowHail : MonoBehaviour
    {
        private struct Arrow
        {
            public Vector3 Landing;
            public float Delay, Travel, Height;
        }

        private Mesh mesh;
        private Arrow[] arrows;
        private Vector3[] vertices;
        private Color32[] colors;
        private Color tint;
        private float start;
        private bool rising;

        internal void Begin(Material material, Color tint, float radius, int count, bool rise = false)
        {
            this.tint = tint;
            rising = rise;
            start = Time.time;
            mesh = KeystoneFloralBurst.AttachMesh(gameObject, material, "Nature arrow shafts and broadheads");
            vertices = new Vector3[count * 10];
            colors = new Color32[vertices.Length];
            arrows = new Arrow[count];
            var triangles = new int[count * 12];
            for (int i = 0; i < count; i++)
            {
                float phase = i * 2.39996f + Time.frameCount * .19f;
                float distance = radius * .85f * Mathf.Sqrt((i + .4f) / count);
                arrows[i] = new Arrow
                {
                    Landing = new Vector3(Mathf.Cos(phase) * distance, .23f, Mathf.Sin(phase) * distance),
                    Delay = (i * 13 % 17) * .0075f,
                    Travel = .29f + (i % 3) * .027f,
                    Height = 3.8f + (i % 4) * .32f
                };
                int v = i * 10, t = i * 12;
                triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
                triangles[t + 6] = v + 4; triangles[t + 7] = v + 5; triangles[t + 8] = v + 6;
                triangles[t + 9] = v + 7; triangles[t + 10] = v + 8; triangles[t + 11] = v + 9;
            }
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.up * 2.5f, new Vector3(14f, 12f, 14f));
            Update();
        }

        private void Update()
        {
            if (mesh == null) return;
            float age = Time.time - start;
            if (age >= .88f) { Destroy(gameObject); return; }
            for (int i = 0; i < arrows.Length; i++)
            {
                var arrow = arrows[i];
                float elapsed = age - arrow.Delay;
                float t = Mathf.Clamp01(elapsed / arrow.Travel);
                Vector3 upwardEnd = arrow.Landing + Vector3.up * (arrow.Height * .72f);
                Vector3 launchOffset = rising ? -upwardEnd : new Vector3(-1.75f, arrow.Height, .68f);
                Vector3 backward = launchOffset.normalized;
                Vector3 side = Quaternion.AngleAxis(i * 43f, backward) * Vector3.Cross(backward, Vector3.forward).normalized;
                Vector3 tip = rising ? upwardEnd * (t * (2f - t)) : arrow.Landing + launchOffset * (1f - t * t);
                float size = rising ? .45f : 1f;
                side *= size;
                Vector3 neck = tip + backward * (.22f * size);
                Vector3 end = tip + backward * (1.02f * size);
                float alpha = elapsed < 0f ? 0f : Mathf.Clamp01((.8f - age) / .23f);
                Color shaft = rising ? tint : Color.Lerp(tint, new Color(.65f, .43f, .16f), .45f);
                shaft.a = alpha;
                Color head = Color.Lerp(tint, Color.white, .65f);
                head.a = alpha;
                int v = i * 10;
                vertices[v] = neck - side * .04f; vertices[v + 1] = neck + side * .04f;
                vertices[v + 2] = end - side * .04f; vertices[v + 3] = end + side * .04f;
                vertices[v + 4] = tip; vertices[v + 5] = neck + side * .145f; vertices[v + 6] = neck - side * .145f;
                vertices[v + 7] = end + side * .145f; vertices[v + 8] = end - side * .145f;
                vertices[v + 9] = end - backward * (.32f * size);
                for (int k = 0; k < 10; k++) colors[v + k] = k < 4 ? shaft : head;
            }
            mesh.vertices = vertices;
            mesh.colors32 = colors;
        }

        private void OnDestroy() { if (mesh != null) Destroy(mesh); }
    }

    internal sealed class KeystoneFloralBurst : MonoBehaviour
    {
        private const int Petals = 5;
        private Mesh mesh;
        private Vector3[] vertices;
        private Color32[] colors;
        private Color tint;
        private float start, duration, radius;
        private int count;
        private Transform follow;

        internal static Mesh AttachMesh(GameObject obj, Material material, string name)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveShadows = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return mesh;
        }

        internal static void Spawn(Vector3 center, Material material, Color tint, int count, float radius,
            float duration, Transform follow)
        {
            var effect = new GameObject("Grand Atlas unfolding blossoms") { hideFlags = HideFlags.DontSave };
            effect.transform.position = center;
            var bloom = effect.AddComponent<KeystoneFloralBurst>();
            bloom.Initialize(material, tint, count, radius, duration, follow);
        }

        private void Initialize(Material material, Color tint, int count, float radius, float duration, Transform follow)
        {
            this.tint = tint;
            this.count = count;
            this.radius = radius;
            this.duration = duration;
            this.follow = follow;
            start = Time.time;
            mesh = AttachMesh(gameObject, material, "Living Spring petals");
            vertices = new Vector3[count * Petals * 4];
            colors = new Color32[vertices.Length];
            var triangles = new int[count * Petals * 6];
            for (int i = 0; i < count * Petals; i++)
            {
                int v = i * 4, t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                triangles[t + 3] = v; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.up, Vector3.one * Mathf.Max(7f, radius * 2.8f));
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (mesh == null) return;
            float age = Time.time - start;
            if (age >= duration) { Destroy(gameObject); return; }
            if (follow != null) transform.position = follow.position;
            for (int i = 0; i < count; i++)
            {
                float unfold = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - .034f * i) / .44f));
                float alpha = Mathf.Min(unfold * 1.25f, Mathf.Clamp01((duration - age) / .46f));
                float phase = i * 2.39996f;
                Vector3 radial = new Vector3(Mathf.Cos(phase), 0f, Mathf.Sin(phase));
                Vector3 center = radial * radius * (.26f + .64f * Mathf.Sqrt((i + .4f) / count))
                    + Vector3.up * (follow == null ? .16f + .6f * unfold : .12f + age * 1.6f);
                float petalSize = (.15f + .024f * (i % 4)) * unfold;
                for (int petal = 0; petal < Petals; petal++)
                {
                    float angle = phase + petal * Mathf.PI * 2f / Petals + age * .38f;
                    var direction = new Vector3(Mathf.Cos(angle), .28f * Mathf.Sin(phase), Mathf.Sin(angle));
                    var wide = Vector3.Cross(direction, Vector3.up).normalized;
                    var midpoint = direction * (petalSize * .65f) + Vector3.up * petalSize * .26f;
                    int v = (i * Petals + petal) * 4;
                    vertices[v] = center; vertices[v + 1] = center + midpoint + wide * petalSize * .38f;
                    vertices[v + 2] = center + direction * petalSize * 1.22f + Vector3.up * petalSize * .42f;
                    vertices[v + 3] = center + midpoint - wide * petalSize * .38f;
                    colors[v] = new Color(1f, .97f, .65f, alpha);
                    colors[v + 1] = colors[v + 3] = new Color(tint.r, tint.g, tint.b, alpha * .79f);
                    colors[v + 2] = new Color(tint.r, tint.g, tint.b, alpha * .23f);
                }
            }
            mesh.vertices = vertices;
            mesh.colors32 = colors;
        }

        private void OnDestroy() { if (mesh != null) Destroy(mesh); }
    }

    internal sealed class KeystoneWispFlight : MonoBehaviour
    {
        private Vector3 origin;
        private Transform recipient;
        private float start, duration, curve;
        private TrailRenderer ribbon;
        private LineRenderer core;

        internal void Begin(Material material, Color tint, Transform target, float flight)
        {
            origin = transform.position;
            recipient = target;
            duration = flight;
            start = Time.time;
            curve = GetInstanceID() % 2 == 0 ? 1f : -1f;
            ribbon = gameObject.AddComponent<TrailRenderer>();
            ribbon.sharedMaterial = material;
            ribbon.startWidth = .26f;
            ribbon.endWidth = .015f;
            ribbon.time = .25f;
            ribbon.minVertexDistance = .025f;
            ribbon.startColor = Color.Lerp(tint, Color.white, .65f);
            ribbon.endColor = new Color(tint.r, tint.g, tint.b, .12f);
            var head = new GameObject("Wisp core") { hideFlags = HideFlags.DontSave };
            head.transform.SetParent(transform, false);
            core = head.AddComponent<LineRenderer>();
            KeystoneVineGrowth.Configure(core, material, .18f);
            core.startColor = Color.white;
            core.endColor = tint;
            core.positionCount = 2;
            core.SetPosition(0, Vector3.up * .16f);
            core.SetPosition(1, Vector3.down * .16f);
        }

        private void LateUpdate()
        {
            if (recipient == null) { Destroy(gameObject); return; }
            float t = Mathf.Clamp01((Time.time - start) / duration);
            var goal = recipient.position + Vector3.up * 1.05f;
            var side = Vector3.Cross(Vector3.up, (goal - origin).normalized);
            transform.position = Vector3.Lerp(origin, goal, t)
                + (Vector3.up * .68f + side * curve * .52f) * Mathf.Sin(t * Mathf.PI);
            if (t >= 1f)
            {
                ribbon.emitting = false;
                core.enabled = false;
                Destroy(this);
                Destroy(gameObject, .22f);
            }
        }
    }
}
