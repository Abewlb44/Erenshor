using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    // The reward chests. Five grades, each larger, richer and with more treasure around it than the last: an oak chest with a
    // few coins, silver, gold, royal lacquer, and an obsidian chest buried in a glowing hoard.
    internal sealed class ClearanceCoffer : MonoBehaviour
    {
        internal const int Best = 4;
        internal static readonly string[] Names = { "Oak chest", "Silver chest", "Golden chest", "Royal chest", "Ascendant chest" };
        internal static readonly Color[] Shine =
        {
            new Color(.95f, .72f, .42f), new Color(.75f, .87f, 1f), new Color(1f, .80f, .32f), new Color(.82f, .46f, 1f), new Color(1f, .52f, .24f)
        };

        // Frame: feet, corners and bands. Trim: rim, lock and studs.
        private enum Finish { Dark, Panel, PanelLight, Frame, Trim, Velvet, Gold, GoldLight, Silver, Ruby, Sapphire, Emerald, Amethyst, Diamond, Count }
        private static readonly Color Gold = new Color(1f, .72f, .20f), GoldLight = new Color(1f, .86f, .42f), Silver = new Color(.80f, .85f, .92f);
        private static readonly (Color Dark, Color Panel, Color Light, Color Frame, Color Trim, Color Velvet)[] Looks =
        {
            (new Color(.22f, .13f, .08f), new Color(.40f, .25f, .14f), new Color(.50f, .33f, .19f), new Color(.52f, .37f, .20f), new Color(.80f, .56f, .28f), new Color(.45f, .10f, .09f)),
            (new Color(.13f, .16f, .22f), new Color(.24f, .31f, .43f), new Color(.31f, .40f, .54f), new Color(.66f, .72f, .80f), new Color(.88f, .92f, .98f), new Color(.12f, .20f, .50f)),
            (new Color(.27f, .09f, .06f), new Color(.52f, .15f, .10f), new Color(.63f, .21f, .13f), new Color(.93f, .66f, .20f), new Color(1f, .84f, .38f), new Color(.50f, .06f, .10f)),
            (new Color(.17f, .07f, .28f), new Color(.34f, .13f, .54f), new Color(.43f, .19f, .66f), new Color(.98f, .72f, .24f), new Color(1f, .88f, .46f), new Color(.60f, .08f, .30f)),
            (new Color(.045f, .04f, .07f), new Color(.10f, .085f, .15f), new Color(.17f, .13f, .24f), new Color(1f, .74f, .24f), new Color(1f, .90f, .52f), new Color(.70f, .16f, .05f))
        };
        private static readonly float[] Sizes = { .95f, 1.08f, 1.22f, 1.40f, 1.62f };
        private static readonly int[] Coins = { 16, 46, 95, 160, 250 }, Jewels = { 2, 6, 14, 26, 44 }, Bars = { 0, 1, 4, 8, 14 }, Cups = { 0, 0, 1, 2, 4 };
        private static readonly Mesh[] bases = new Mesh[Best + 1], lids = new Mesh[Best + 1], hoards = new Mesh[Best + 1];
        private static readonly Material[][] materials = new Material[Best + 1][];
        private Transform lid;
        private Light glow;
        private ParticleSystem motes;
        private float angle, wanted, shine;
        internal int Grade { get; private set; }
        internal bool Opened { get; private set; }

        internal static void Attach(GameObject root, int grade)
        {
            grade = Mathf.Clamp(grade, 0, Best);
            if (bases[grade] == null)
            {
                bases[grade] = BuildBase(grade);
                lids[grade] = BuildLid(grade);
                hoards[grade] = BuildHoard(grade);
            }
            var surface = materials[grade] ?? (materials[grade] = MakeMaterials(grade));
            root.transform.localScale = Vector3.one * Sizes[grade];
            var coffer = root.AddComponent<ClearanceCoffer>();
            coffer.Grade = grade;
            coffer.Part("Coffer body", bases[grade], Vector3.zero, surface);
            coffer.Part("Treasure", hoards[grade], Vector3.zero, surface);
            coffer.lid = coffer.Part("Hinged lid", lids[grade], new Vector3(0, .48f, -.34f), surface);
            // The richer chests cannot close over what is in them.
            coffer.wanted = coffer.angle = new[] { 0f, 4f, 12f, 20f, 28f }[grade];
            coffer.lid.localRotation = Quaternion.Euler(-coffer.angle, 0, 0);
            coffer.Light();
        }

        private void Light()
        {
            var lamp = new GameObject("Coffer glow");
            lamp.transform.SetParent(transform, false);
            lamp.transform.localPosition = new Vector3(0, 1.25f, .8f);
            glow = lamp.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = Shine[Grade];
            glow.range = 2.6f + 1.1f * Grade;
            glow.shadows = LightShadows.None;
            shine = .35f + .13f * Grade;
            glow.intensity = shine;

            // The game's own sparkle, from its loot beam, drifting up out of the chest.
            var source = GameData.GM?.SpecialLootBeam != null ? GameData.GM.SpecialLootBeam.GetComponentInChildren<ParticleSystemRenderer>(true) : null;
            if (Grade == 0 || source == null) return;
            var dust = new GameObject("Coffer sparkles");
            dust.transform.SetParent(transform, false);
            dust.transform.localPosition = new Vector3(0, .5f, .05f);
            motes = dust.AddComponent<ParticleSystem>();
            motes.Stop();
            var main = motes.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(.12f, .42f);
            main.startSize = new ParticleSystem.MinMaxCurve(.02f, .055f);
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white, Shine[Grade]);
            main.maxParticles = 220;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var rate = motes.emission;
            rate.rateOverTime = 5f + 9f * Grade;
            var shape = motes.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(1.2f + .25f * Grade, .35f, .9f + .2f * Grade);
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var fade = motes.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .25f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var look = dust.GetComponent<ParticleSystemRenderer>();
            look.sharedMaterial = SoftDot();
            motes.Play();
        }

        private static Material dot;
        private static Material SoftDot()
        {
            if (dot != null) return dot;
            const int size = 32;
            var picture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float far = new Vector2((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f).magnitude;
                    picture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - far), 1.6f)));
                }
            picture.Apply();
            return dot = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = picture };
        }

        internal void Open()
        {
            if (Opened) return;
            Opened = true;
            wanted = 82f;
            shine *= 1.8f;
            if (motes != null) motes.Emit(25 + 35 * Grade);
            for (int ring = 0; ring <= Grade / 2; ring++)
                KeystoneVisuals.GroundPulse(transform.position, Shine[Grade], 2f + 1.3f * ring + .5f * Grade, KeystoneParticles.Motion.Impact);
        }

        private void Update()
        {
            if (glow != null) glow.intensity = shine * (.88f + .12f * Mathf.Sin(Time.time * 2.6f));
            if (Mathf.Approximately(angle, wanted)) return;
            angle = Mathf.MoveTowards(angle, wanted, 160f * Time.deltaTime);
            lid.localRotation = Quaternion.Euler(-angle, 0, 0);
        }

        private static Material[] MakeMaterials(int grade)
        {
            var look = Looks[grade];
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Diffuse");
            Material Make(Color color, float metal, float gloss, float light)
            {
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = color };
                if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", gloss);
                if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metal);
                if (light > 0f && material.HasProperty("_EmissionColor"))
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", color * light);
                }
                return material;
            }
            float rich = .06f * grade;
            var made = new Material[(int)Finish.Count];
            made[(int)Finish.Dark] = Make(look.Dark, 0f, .25f + rich, 0f);
            made[(int)Finish.Panel] = Make(look.Panel, 0f, .35f + rich, .04f * grade);
            made[(int)Finish.PanelLight] = Make(look.Light, 0f, .35f + rich, .04f * grade);
            made[(int)Finish.Frame] = Make(look.Frame, .35f, .6f, .10f + rich);
            made[(int)Finish.Trim] = Make(look.Trim, .35f, .75f, .16f + rich);
            made[(int)Finish.Velvet] = Make(look.Velvet, 0f, .05f, .05f);
            made[(int)Finish.Gold] = Make(Gold, .35f, .75f, .28f);
            made[(int)Finish.GoldLight] = Make(GoldLight, .3f, .85f, .38f);
            made[(int)Finish.Silver] = Make(Silver, .35f, .8f, .22f);
            made[(int)Finish.Ruby] = Make(new Color(.95f, .08f, .16f), .1f, .95f, .75f);
            made[(int)Finish.Sapphire] = Make(new Color(.12f, .38f, 1f), .1f, .95f, .75f);
            made[(int)Finish.Emerald] = Make(new Color(.08f, .85f, .36f), .1f, .95f, .65f);
            made[(int)Finish.Amethyst] = Make(new Color(.68f, .22f, 1f), .1f, .95f, .75f);
            made[(int)Finish.Diamond] = Make(new Color(.86f, .97f, 1f), .1f, 1f, .60f);
            return made;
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

        private static readonly Finish[] Stones = { Finish.Ruby, Finish.Sapphire, Finish.Emerald, Finish.Amethyst, Finish.Diamond };

        private static Mesh BuildBase(int grade)
        {
            var mesh = new Facets();
            mesh.Box(new Vector3(0, .10f, 0), new Vector3(1.21f, .14f, .67f), Finish.Dark);
            foreach (float end in new[] { -1f, 1f })
            {
                for (int row = 0; row < 3; row++)
                {
                    var finish = row == 1 ? Finish.PanelLight : Finish.Panel;
                    float height = .216f + row * .097f;
                    mesh.Box(new Vector3(0, height, end * .308f), new Vector3(1.18f, .091f, .07f), finish);
                    mesh.Box(new Vector3(end * .558f, height, 0), new Vector3(.075f, .091f, .57f), finish);
                }
                foreach (float x in new[] { -.48f, .48f })
                {
                    mesh.Box(new Vector3(x, .054f, end * .235f), new Vector3(.22f, .16f, .20f), Finish.Frame);
                    mesh.Box(new Vector3(x, .28f, end * .351f), new Vector3(.106f, .33f, .038f), Finish.Frame);
                    mesh.Box(new Vector3(x, .33f, end * .375f), new Vector3(.04f, .04f, .018f), Finish.Trim);
                    mesh.Box(new Vector3(x, .19f, end * .375f), new Vector3(.04f, .04f, .018f), Finish.Trim);
                }
                mesh.Box(new Vector3(0, .419f, end * .32f), new Vector3(1.26f, .055f, .072f), Finish.Trim);
                mesh.Box(new Vector3(0, .165f, end * .345f), new Vector3(1.22f, .035f, .03f), Finish.Frame);
                mesh.Box(new Vector3(end * .592f, .419f, 0), new Vector3(.076f, .055f, .575f), Finish.Trim);
                mesh.Box(new Vector3(end * .618f, .317f, 0), new Vector3(.080f, .050f, .225f), Finish.Frame);
                mesh.Box(new Vector3(end * .644f, .268f, -.091f), new Vector3(.035f, .095f, .043f), Finish.Frame);
                mesh.Box(new Vector3(end * .644f, .268f, .091f), new Vector3(.035f, .095f, .043f), Finish.Frame);
                // Stones along the front and back.
                for (int i = 0; i < grade; i++)
                    mesh.Gem(new Vector3((i - (grade - 1) / 2f) * .2f, .265f, end * .352f), .046f + .004f * grade, Stones[(i + grade) % Stones.Length], Quaternion.Euler(0, 0, 0));
            }
            mesh.Box(new Vector3(0, .437f, .356f), new Vector3(.17f, .11f, .052f), Finish.Trim);
            mesh.Box(new Vector3(0, .185f, 0), new Vector3(1.05f, .04f, .55f), Finish.Velvet);
            return mesh.Bake("Reward chest body " + grade);
        }

        private static Mesh BuildLid(int grade)
        {
            var mesh = new Facets();
            float[] z = { -.025f, .045f, .18f, .34f, .50f, .635f, .705f };
            float[] y = { .005f, .116f, .183f, .200f, .183f, .116f, .005f };
            for (int i = 0; i < z.Length - 1; i++)
            {
                var back = new Vector3(0, y[i], z[i]);
                var front = new Vector3(0, y[i + 1], z[i + 1]);
                Vector3 Across(float x, Vector3 point) => point + new Vector3(x, 0, 0);
                mesh.Quad(Across(-.626f, back), Across(-.626f, front), Across(.626f, front), Across(.626f, back), i % 2 == 0 ? Finish.Panel : Finish.PanelLight);
                // The underside, seen once it is open.
                var down = Vector3.down * .012f;
                mesh.Quad(Across(.62f, back) + down, Across(.62f, front) + down, Across(-.62f, front) + down, Across(-.62f, back) + down, Finish.Velvet);
                foreach (float side in new[] { -1f, 1f })
                {
                    float edge = side * .626f;
                    var capBack = Across(edge, back);
                    var capFront = Across(edge, front);
                    var bottomBack = new Vector3(edge, -.008f, back.z);
                    var bottomFront = new Vector3(edge, -.008f, front.z);
                    if (side > 0) mesh.Quad(capFront, bottomFront, bottomBack, capBack, Finish.Dark);
                    else mesh.Quad(capBack, bottomBack, bottomFront, capFront, Finish.Dark);
                    foreach (float at in grade >= 2 ? new[] { .48f, .17f } : new[] { .48f })
                    {
                        float x = side * at, half = at > .3f ? .056f : .03f;
                        var ridge = Vector3.up * .016f;
                        mesh.Quad(Across(x - half, back) + ridge, Across(x - half, front) + ridge, Across(x + half, front) + ridge, Across(x + half, back) + ridge, Finish.Frame);
                    }
                }
            }
            foreach (float side in new[] { -1f, 1f }) mesh.Box(new Vector3(side * .6f, -.006f, .34f), new Vector3(.06f, .05f, .74f), Finish.Trim);
            foreach (float end in new[] { -.005f, .69f }) mesh.Box(new Vector3(0, -.006f, end), new Vector3(1.26f, .05f, .05f), Finish.Trim);
            mesh.Box(new Vector3(0, .04f, .721f), new Vector3(.155f, .14f, .042f), Finish.Trim);
            mesh.Gem(new Vector3(0, .051f, .752f), .05f + .008f * grade, Stones[grade], Quaternion.identity);
            if (grade >= 2)
                for (int i = -1; i <= 1; i++)
                    mesh.Gem(new Vector3(i * .32f, .215f, .34f), .045f + .01f * grade * (i == 0 ? 1.4f : 1f), Stones[(i + 4 + grade) % Stones.Length], Quaternion.identity);
            return mesh.Bake("Reward chest lid " + grade);
        }

        // Treasure heaped inside the chest and spilling over the ground around it.
        private static Mesh BuildHoard(int grade)
        {
            var mesh = new Facets();
            var random = new System.Random(4711 + grade);
            float Next(float low, float high) => low + (float)random.NextDouble() * (high - low);
            float full = .22f + .055f * grade;
            Vector3 Inside(out Quaternion tilt)
            {
                float x = Next(-.48f, .48f), z = Next(-.22f, .22f);
                tilt = Quaternion.Euler(Next(-35f, 35f), Next(0f, 360f), Next(-35f, 35f));
                return new Vector3(x, .21f + full * (1f - x * x * 2.2f - z * z * 6f) * Next(.72f, 1f), z);
            }
            Vector3 Around(out Quaternion tilt)
            {
                // Mostly in front and at the sides, thinning out with the distance; heaps lean on the richer chests.
                float turn = Next(-125f, 125f) * Mathf.Deg2Rad, far = Mathf.Pow(Next(0f, 1f), 1.7f) * (.20f + .16f * grade);
                var way = new Vector3(Mathf.Sin(turn), 0, Mathf.Cos(turn));
                float edge = Mathf.Min(.66f / Mathf.Max(.01f, Mathf.Abs(way.x)), .40f / Mathf.Max(.01f, Mathf.Abs(way.z)));
                float heap = Mathf.Max(0f, .085f * grade * (1f - far / (.12f + .11f * grade)));
                tilt = Quaternion.Euler(Next(-14f, 14f) * (1f + grade * .5f), Next(0f, 360f), Next(-14f, 14f) * (1f + grade * .5f));
                return way * (edge + far) + Vector3.up * (.016f + heap * Next(.35f, 1f));
            }
            for (int heap = 0; heap < 9; heap++)
            {
                // A solid bed under the coins, so the chest looks full.
                float x = (heap - 4) * .115f;
                mesh.Box(new Vector3(x, .205f + full * .32f * (1f - x * x * 2f), 0), new Vector3(.118f, full * .66f * (1f - x * x * 2f), .42f), heap % 2 == 0 ? Finish.Gold : Finish.GoldLight);
            }
            for (int i = 0; i < Coins[grade]; i++)
            {
                var at = i % 5 < 2 ? Inside(out var tilt) : Around(out tilt);
                mesh.Disc(at, Next(.034f, .047f), .010f, i % 9 == 0 ? Finish.Silver : i % 3 == 0 ? Finish.GoldLight : Finish.Gold, tilt);
            }
            for (int i = 0; i < Jewels[grade]; i++)
            {
                var at = i % 2 == 0 ? Inside(out var tilt) : Around(out tilt);
                mesh.Gem(at + Vector3.up * .03f, Next(.032f, .052f + .006f * grade), Stones[i % Stones.Length], tilt);
            }
            for (int i = 0; i < Bars[grade]; i++)
            {
                var at = i % 3 == 0 ? Inside(out var tilt) : Around(out tilt);
                mesh.Bar(at + Vector3.up * .02f, new Vector3(.17f, .05f, .075f), i % 4 == 3 ? Finish.Silver : Finish.Gold, tilt);
            }
            for (int i = 0; i < Cups[grade]; i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                var foot = new Vector3(side * (.80f + .14f * (i / 2)), .02f + .03f * grade, .30f - .42f * (i / 2));
                mesh.Disc(foot, .058f, .016f, Finish.Gold, Quaternion.identity);
                mesh.Disc(foot + Vector3.up * .055f, .016f, .10f, Finish.GoldLight, Quaternion.identity);
                mesh.Disc(foot + Vector3.up * .145f, .062f, .09f, Finish.Gold, Quaternion.identity);
                mesh.Gem(foot + new Vector3(0, .145f, .06f), .022f, Stones[(i + 1) % Stones.Length], Quaternion.identity);
            }
            return mesh.Bake("Reward chest treasure " + grade);
        }

        private sealed class Facets
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int>[] indices = Array.ConvertAll(new int[(int)Finish.Count], _ => new List<int>());

            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Finish finish)
            {
                Triangle(a, b, c, finish);
                Triangle(a, c, d, finish);
            }

            private void Triangle(Vector3 a, Vector3 b, Vector3 c, Finish finish)
            {
                int start = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                indices[(int)finish].AddRange(new[] { start, start + 1, start + 2 });
            }

            internal void Box(Vector3 center, Vector3 size, Finish finish) => Bar(center, size, finish, Quaternion.identity, 1f);

            // A box, narrower at the top when it is an ingot.
            internal void Bar(Vector3 center, Vector3 size, Finish finish, Quaternion turn, float top = .72f)
            {
                Vector3 At(float x, float y, float z) => center + turn * new Vector3(x * size.x * .5f * (y > 0 ? top : 1f), y * size.y * .5f, z * size.z * .5f * (y > 0 ? top : 1f));
                var a = At(-1, -1, -1);
                var b = At(1, -1, -1);
                var c = At(1, 1, -1);
                var d = At(-1, 1, -1);
                var e = At(-1, -1, 1);
                var f = At(1, -1, 1);
                var g = At(1, 1, 1);
                var h = At(-1, 1, 1);
                Quad(a, d, c, b, finish);
                Quad(e, f, g, h, finish);
                Quad(a, e, h, d, finish);
                Quad(b, c, g, f, finish);
                Quad(a, b, f, e, finish);
                Quad(d, h, g, c, finish);
            }

            // Coins, and the parts of a goblet.
            internal void Disc(Vector3 center, float radius, float height, Finish finish, Quaternion turn)
            {
                const int sides = 8;
                var up = turn * Vector3.up * (height * .5f);
                for (int i = 0; i < sides; i++)
                {
                    Vector3 Rim(int k) { float way = k * 2f * Mathf.PI / sides; return center + turn * new Vector3(Mathf.Sin(way), 0, Mathf.Cos(way)) * radius; }
                    var one = Rim(i);
                    var two = Rim(i + 1);
                    Triangle(center + up, one + up, two + up, finish);
                    Quad(one + up, one - up, two - up, two + up, finish);
                }
            }

            // A cut stone: a flat crown above a point.
            internal void Gem(Vector3 center, float radius, Finish finish, Quaternion turn)
            {
                const int sides = 6;
                Vector3 Ring(int k, float wide, float high) { float way = k * 2f * Mathf.PI / sides; return center + turn * new Vector3(Mathf.Sin(way) * wide, high, Mathf.Cos(way) * wide) * radius; }
                var crown = center + turn * Vector3.up * (radius * .55f);
                var tip = center + turn * Vector3.down * radius;
                for (int i = 0; i < sides; i++)
                {
                    Triangle(crown, Ring(i, .55f, .55f), Ring(i + 1, .55f, .55f), finish);
                    Quad(Ring(i, .55f, .55f), Ring(i, 1f, 0f), Ring(i + 1, 1f, 0f), Ring(i + 1, .55f, .55f), finish);
                    Triangle(Ring(i + 1, 1f, 0f), Ring(i, 1f, 0f), tip, finish);
                }
            }

            internal Mesh Bake(string name)
            {
                var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(vertices);
                // After the index format: changing that drops every sub-mesh but the first.
                mesh.subMeshCount = indices.Length;
                for (int i = 0; i < indices.Length; i++) mesh.SetTriangles(indices[i], i, false);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
