using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed class ClearanceCoffer : MonoBehaviour
    {
        private enum Finish { DarkWood, Wood, WarmWood, Iron, Bronze, Patina, Inlay, Cloth, Treasure, Count }
        private static readonly Color[] Colors =
        {
            new Color(.21f, .13f, .087f), new Color(.35f, .23f, .15f), new Color(.43f, .30f, .20f),
            new Color(.23f, .27f, .29f), new Color(.48f, .40f, .27f), new Color(.28f, .35f, .31f),
            new Color(.22f, .44f, .42f), new Color(.10f, .21f, .225f), new Color(.65f, .48f, .22f)
        };
        private static readonly Color[] TombColors =
        {
            new Color(.21f, .22f, .25f), new Color(.34f, .35f, .39f), new Color(.42f, .42f, .47f),
            new Color(.27f, .24f, .32f), new Color(.55f, .51f, .40f), new Color(.46f, .43f, .53f),
            new Color(.65f, .47f, .80f), new Color(.22f, .13f, .30f), new Color(.58f, .58f, .61f)
        };
        private static Mesh baseMesh, lidMesh;
        private static readonly Color[] BonepitsColors =
        {
            new Color(.16f, .12f, .10f), new Color(.29f, .22f, .16f), new Color(.42f, .33f, .22f),
            new Color(.22f, .23f, .25f), new Color(.63f, .48f, .28f), new Color(.51f, .43f, .31f),
            new Color(.75f, .65f, .45f), new Color(.34f, .14f, .10f), new Color(.81f, .54f, .16f)
        };
        private static Material[] materials, tombMaterials, bonepitsMaterials;
        private Transform lid;
        private bool opened;
        private float angle;

        internal static void Attach(GameObject root, string scene)
        {
            if (baseMesh == null)
            {
                baseMesh = BuildBase();
                lidMesh = BuildLid();
            }
            var surface = scene switch
            {
                DungeonLoot.IslandTombScene => tombMaterials ?? (tombMaterials = MakeMaterials(TombColors)),
                DungeonLoot.BonepitsScene => bonepitsMaterials ?? (bonepitsMaterials = MakeMaterials(BonepitsColors)),
                _ => materials ?? (materials = MakeMaterials(Colors))
            };
            if (scene == DungeonLoot.IslandTombScene) root.transform.localScale = new Vector3(1.08f, .86f, 1.14f);
            if (scene == DungeonLoot.BonepitsScene) root.transform.localScale = new Vector3(1.14f, .92f, 1.02f);
            var coffer = root.AddComponent<ClearanceCoffer>();
            coffer.Part("Coffer body", baseMesh, Vector3.zero, surface);
            coffer.lid = coffer.Part("Hinged lid", lidMesh, new Vector3(0, .48f, -.34f), surface);
        }

        internal void Open() => opened = true;

        private void Update()
        {
            if (!opened || angle >= 68f) return;
            angle = Mathf.MoveTowards(angle, 68f, 160f * Time.deltaTime);
            lid.localRotation = Quaternion.Euler(-angle, 0, 0);
        }

        private static Material[] MakeMaterials(Color[] colors)
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Diffuse");
            return Array.ConvertAll(colors, color =>
            {
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                material.color = color;
                if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .13f);
                return material;
            });
        }

        private Transform Part(string name, Mesh mesh, Vector3 position, Material[] surface)
        {
            var part = new GameObject(name);
            part.transform.SetParent(transform, false);
            part.transform.localPosition = position;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = surface;
            return part.transform;
        }

        private static Mesh BuildBase()
        {
            var mesh = new Facets();
            mesh.Box(new Vector3(0, .10f, 0), new Vector3(1.21f, .14f, .67f), Finish.DarkWood);
            foreach (float end in new[] { -1f, 1f })
            {
                for (int row = 0; row < 3; row++)
                {
                    var finish = row == 1 ? Finish.WarmWood : Finish.Wood;
                    float height = .216f + row * .097f;
                    mesh.Box(new Vector3(0, height, end * .308f), new Vector3(1.18f, .091f, .07f), finish);
                    mesh.Box(new Vector3(end * .558f, height, 0), new Vector3(.075f, .091f, .57f), finish);
                }
                foreach (float x in new[] { -.48f, .48f })
                {
                    mesh.Box(new Vector3(x, .054f, end * .235f), new Vector3(.22f, .16f, .20f), Finish.Iron);
                    mesh.Box(new Vector3(x, .28f, end * .351f), new Vector3(.106f, .33f, .038f), Finish.Iron);
                    mesh.Box(new Vector3(x, .27f, end * .375f), new Vector3(.038f, .038f, .017f), Finish.Bronze);
                }
                mesh.Box(new Vector3(0, .419f, end * .32f), new Vector3(1.26f, .055f, .072f), Finish.Iron);
                mesh.Box(new Vector3(end * .592f, .419f, 0), new Vector3(.076f, .055f, .575f), Finish.Iron);
                mesh.Box(new Vector3(end * .618f, .317f, 0), new Vector3(.080f, .050f, .225f), Finish.Patina);
                mesh.Box(new Vector3(end * .644f, .268f, -.091f), new Vector3(.035f, .095f, .043f), Finish.Patina);
                mesh.Box(new Vector3(end * .644f, .268f, .091f), new Vector3(.035f, .095f, .043f), Finish.Patina);
            }
            mesh.Box(new Vector3(0, .437f, .356f), new Vector3(.17f, .11f, .052f), Finish.Bronze);
            mesh.Box(new Vector3(0, .185f, 0), new Vector3(1.05f, .04f, .55f), Finish.Cloth);
            mesh.Box(new Vector3(-.25f, .234f, .012f), new Vector3(.30f, .06f, .15f), Finish.Treasure);
            mesh.Box(new Vector3(-.20f, .286f, .035f), new Vector3(.23f, .045f, .115f), Finish.Bronze);
            mesh.Box(new Vector3(.25f, .243f, -.06f), new Vector3(.21f, .08f, .22f), Finish.Treasure);
            mesh.Box(new Vector3(.27f, .298f, -.06f), new Vector3(.11f, .034f, .12f), Finish.Inlay);
            mesh.Box(new Vector3(.04f, .23f, .12f), new Vector3(.10f, .046f, .10f), Finish.Treasure);
            return mesh.Bake("Krakengard coffer body");
        }

        private static Mesh BuildLid()
        {
            var mesh = new Facets();
            float[] z = { -.025f, .045f, .18f, .34f, .50f, .635f, .705f };
            float[] y = { .005f, .116f, .183f, .200f, .183f, .116f, .005f };
            for (int i = 0; i < z.Length - 1; i++)
            {
                var back = new Vector3(0, y[i], z[i]);
                var front = new Vector3(0, y[i + 1], z[i + 1]);
                Vector3 Across(float x, Vector3 point) => point + new Vector3(x, 0, 0);
                mesh.Quad(Across(-.626f, back), Across(-.626f, front), Across(.626f, front), Across(.626f, back),
                    i % 2 == 0 ? Finish.Wood : Finish.WarmWood);
                foreach (float side in new[] { -1f, 1f })
                {
                    float edge = side * .626f;
                    var capBack = Across(edge, back);
                    var capFront = Across(edge, front);
                    var bottomBack = new Vector3(edge, -.008f, back.z);
                    var bottomFront = new Vector3(edge, -.008f, front.z);
                    if (side > 0) mesh.Quad(capFront, bottomFront, bottomBack, capBack, Finish.DarkWood);
                    else mesh.Quad(capBack, bottomBack, bottomFront, capFront, Finish.DarkWood);
                    float x = side * .48f;
                    var ridge = Vector3.up * .016f;
                    mesh.Quad(Across(x - .056f, back) + ridge, Across(x - .056f, front) + ridge,
                        Across(x + .056f, front) + ridge, Across(x + .056f, back) + ridge, Finish.Iron);
                }
            }
            mesh.Box(new Vector3(0, -.006f, .34f), new Vector3(1.26f, .05f, .74f), Finish.Bronze);
            mesh.Box(new Vector3(0, .04f, .721f), new Vector3(.155f, .14f, .042f), Finish.Bronze);
            mesh.Box(new Vector3(0, .051f, .747f), new Vector3(.075f, .075f, .028f), Finish.Inlay);
            return mesh.Bake("Krakengard coffer lid");
        }

        private sealed class Facets
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int>[] indices = Array.ConvertAll(new int[(int)Finish.Count], _ => new List<int>());

            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Finish finish)
            {
                int start = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                vertices.Add(d);
                var face = indices[(int)finish];
                face.Add(start);
                face.Add(start + 1);
                face.Add(start + 2);
                face.Add(start);
                face.Add(start + 2);
                face.Add(start + 3);
            }

            internal void Box(Vector3 center, Vector3 size, Finish finish)
            {
                Vector3 lo = center - size * .5f, hi = center + size * .5f;
                var a = new Vector3(lo.x, lo.y, lo.z);
                var b = new Vector3(hi.x, lo.y, lo.z);
                var c = new Vector3(hi.x, hi.y, lo.z);
                var d = new Vector3(lo.x, hi.y, lo.z);
                var e = new Vector3(lo.x, lo.y, hi.z);
                var f = new Vector3(hi.x, lo.y, hi.z);
                var g = new Vector3(hi.x, hi.y, hi.z);
                var h = new Vector3(lo.x, hi.y, hi.z);
                Quad(a, d, c, b, finish);
                Quad(e, f, g, h, finish);
                Quad(a, e, h, d, finish);
                Quad(b, c, g, f, finish);
                Quad(a, b, f, e, finish);
                Quad(d, h, g, c, finish);
            }

            internal Mesh Bake(string name)
            {
                var mesh = new Mesh { name = name, subMeshCount = indices.Length, hideFlags = HideFlags.HideAndDontSave };
                mesh.SetVertices(vertices);
                for (int i = 0; i < indices.Length; i++) mesh.SetTriangles(indices[i], i, false);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
