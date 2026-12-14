using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KeystoneVisuals
    {
        private static readonly Color TotemWood = new Color(.46f, .25f, .12f);
        private static readonly Color TotemEdge = new Color(.72f, .49f, .24f);
        private static readonly Color TotemStone = new Color(.25f, .31f, .29f);
        private static readonly Color TotemBinding = new Color(.59f, .32f, .11f);
        private static readonly Color TotemLight = new Color(.48f, .98f, .65f);
        private static Mesh totemMesh;
        private static Material totemMaterial;

        internal static GameObject AncientHealingTotem(Vector3 position, Quaternion rotation, float lifetime)
        {
            if (!PrepareMaterial()) return null;
            if (totemMaterial == null)
            {
                var shader = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? material.shader;
                totemMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (totemMesh == null) totemMesh = MakeTotemMesh();
            var root = new GameObject("Grand Atlas ancient healing totem") { hideFlags = HideFlags.DontSave };
            root.transform.SetPositionAndRotation(position, rotation);
            TotemPart(root, "Stone plinth", new Vector3(0, .13f, 0), new Vector3(.77f, .24f, .69f), TotemStone);
            TotemPart(root, "Carved timber", new Vector3(0, .79f, 0), new Vector3(.48f, 1.26f, .42f), TotemWood);
            TotemPart(root, "Upper cap", new Vector3(0, 1.43f, 0), new Vector3(.63f, .22f, .56f), TotemEdge);
            TotemPart(root, "Lower binding", new Vector3(0, .40f, 0), new Vector3(.56f, .12f, .5f), TotemBinding);
            TotemPart(root, "Upper binding", new Vector3(0, 1.32f, 0), new Vector3(.55f, .10f, .48f), TotemBinding);
            TotemPart(root, "Owl face", new Vector3(0, .97f, .23f), new Vector3(.49f, .49f, .17f), TotemEdge);
            TotemPart(root, "Carved beak", new Vector3(0, .91f, .33f), new Vector3(.11f, .18f, .16f), TotemBinding);
            for (int side = -1; side <= 1; side += 2)
            {
                TotemPart(root, "Carved feather", new Vector3(side * .31f, 1.12f, .12f),
                    new Vector3(.18f, .52f, .25f), TotemEdge, -side * 38f);
                TotemPart(root, "Owl eye", new Vector3(side * .13f, 1.04f, .32f),
                    new Vector3(.11f, .07f, .06f), TotemLight, side * 13f);
            }
            TotemPart(root, "Verdant gemstone", new Vector3(0, 1.67f, 0),
                new Vector3(.22f, .33f, .22f), TotemLight, 20f);
            var rune = new GameObject("Healing rune") { hideFlags = HideFlags.DontSave };
            rune.transform.SetParent(root.transform, false);
            var mark = new[] { new Vector3(0, .52f, .25f), new Vector3(-.12f, .67f, .25f),
                new Vector3(0, .81f, .25f), new Vector3(.12f, .67f, .25f), new Vector3(0, .52f, .25f) };
            rune.AddComponent<KeystoneTrace>().Initialize(MakeLine(rune), null, mark, TotemLight, .038f, lifetime, false);
            KeystoneParticles.Emit(position + Vector3.up * 1.55f, TotemLight, KeystoneParticles.Motion.Wisps, 24, .78f, 1.2f);
            Object.Destroy(root, lifetime);
            return root;
        }

        private static void TotemPart(GameObject root, string name, Vector3 position, Vector3 size, Color tint, float tilt = 0f)
        {
            var part = new GameObject(name) { hideFlags = HideFlags.DontSave };
            part.transform.SetParent(root.transform, false);
            part.transform.localPosition = position;
            part.transform.localScale = size;
            part.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
            part.AddComponent<MeshFilter>().sharedMesh = totemMesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = totemMaterial;
            var colors = new MaterialPropertyBlock();
            colors.SetColor("_Color", tint);
            renderer.SetPropertyBlock(colors);
        }

        private static Mesh MakeTotemMesh()
        {
            const int faces = 8;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 0; i < faces; i++)
            {
                Vector3 Edge(int index)
                {
                    float angle = (index + .5f) * 2f * Mathf.PI / faces;
                    return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * .54f;
                }
                var a = Edge(i);
                var b = Edge(i + 1);
                var top = Vector3.up * .5f;
                int start = vertices.Count;
                vertices.AddRange(new[] { a - top, a + top, b + top, b - top, top, -top });
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3,
                    start + 4, start + 2, start + 1, start + 5, start, start + 3 });
            }
            var mesh = new Mesh { name = "AscendantRealms carved octagonal totem", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        private static void DisposeTotemArt()
        {
            if (totemMesh != null) Object.Destroy(totemMesh);
            if (totemMaterial != null) Object.Destroy(totemMaterial);
            totemMesh = null;
            totemMaterial = null;
        }

        internal static void AncientTotemStream(Vector3 origin, Transform target)
        {
            if (!PrepareMaterial()) return;
            var root = new GameObject("Grand Atlas ancient totem healing stream") { hideFlags = HideFlags.DontSave };
            root.transform.position = origin;
            var line = MakeLine(root);
            line.positionCount = 13;
            root.AddComponent<TotemHealingStream>().Begin(line, target, TotemLight);
        }
    }

    internal sealed class TotemHealingStream : MonoBehaviour
    {
        private LineRenderer line;
        private Transform target;
        private Color tint;
        private float start;

        internal void Begin(LineRenderer renderer, Transform recipient, Color color)
        {
            line = renderer;
            target = recipient;
            tint = color;
            start = Time.time;
            LateUpdate();
        }

        private void LateUpdate()
        {
            float age = Time.time - start;
            if (target == null || !target.gameObject.activeInHierarchy || age > 1.06f)
            {
                Destroy(gameObject);
                return;
            }
            if (line == null) return;
            var targetPoint = target.position - transform.position + Vector3.up * .94f;
            var side = Vector3.Cross(targetPoint.normalized, Vector3.up);
            for (int i = 0; i < line.positionCount; i++)
            {
                float fraction = i / (line.positionCount - 1f);
                float wave = Mathf.Sin(fraction * Mathf.PI);
                line.SetPosition(i, targetPoint * fraction + Vector3.up * (wave * .36f)
                    + side * (.12f * wave * Mathf.Sin(age * 10f + fraction * 10f)));
            }
            var source = tint;
            source.a = Mathf.Clamp01((1.06f - age) * 7f) * .83f;
            line.startColor = source;
            line.endColor = Color.Lerp(source, Color.white, .34f);
            line.endColor = new Color(line.endColor.r, line.endColor.g, line.endColor.b, source.a);
            line.startWidth = .104f;
            line.endWidth = .052f;
        }
    }
}
