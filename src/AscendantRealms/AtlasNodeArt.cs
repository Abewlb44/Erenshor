using UnityEngine;

namespace AscendantRealms
{
    internal sealed class AtlasNodeArt
    {
        private const int Resolution = 96;
        private static readonly Color32[] Palette =
        {
            new Color32(150, 203, 91, 255), new Color32(243, 181, 75, 255),
            new Color32(226, 177, 105, 255), new Color32(155, 201, 88, 255),
            new Color32(148, 181, 245, 255), new Color32(245, 121, 65, 255),
            new Color32(117, 184, 159, 255), new Color32(100, 210, 206, 255),
            new Color32(176, 150, 248, 255), new Color32(230, 178, 107, 255),
            new Color32(171, 126, 223, 255), new Color32(134, 220, 147, 255),
            new Color32(116, 203, 250, 255), new Color32(230, 100, 126, 255),
            new Color32(213, 163, 103, 255), new Color32(201, 149, 226, 255),
            new Color32(250, 154, 78, 255), new Color32(140, 207, 220, 255),
            new Color32(222, 187, 116, 255), new Color32(169, 173, 255, 255)
        };
        private readonly Texture2D[,] frames = new Texture2D[Palette.Length, 3];
        private Texture2D selection, halo, veil, ring;
        private static readonly Color OwnedGold = new Color(1f, .82f, .36f);

        internal static Color Tint(int branch) => Palette[branch];
        internal static int Tier(int node) => GrandAtlas.NodeTier(node);
        internal static string TierName(int tier) => tier == 0 ? "Minor" : tier == 1 ? "Major" : "Keystone";
        internal static float Size(int tier) => tier == 0 ? 23 : tier == 1 ? 49 : 70;

        internal void Draw(Vector2 point, float size, int branch, int tier, bool owned, bool ready, bool selected, bool drawFrame = true)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (selected)
            {
                if (selection == null) selection = Texture("Atlas node selection", SampleSelection);
                DrawCentered(point, size + 8, selection, Color.white);
            }

            if (drawFrame)
            {
                var frame = frames[branch, tier];
                if (frame == null)
                    frames[branch, tier] = frame = Texture("Atlas " + TierName(tier), (x, y) => Sample(x, y, Tint(branch), tier));
                var shade = owned || selected ? Color.white : ready ? new Color(.92f, .92f, .92f) : new Color(.67f, .67f, .67f, .96f);
                DrawCentered(point, size, frame, shade);
            }
            if (owned)
            {
                var jewel = frames[branch, 0];
                if (jewel == null)
                    frames[branch, 0] = jewel = Texture("Atlas owned jewel", (x, y) => Sample(x, y, Tint(branch), 0));
                DrawCentered(point + new Vector2(0f, size * .40f), tier == 0 ? 7 : 12, jewel, new Color(1f, .95f, .74f));
            }
        }

        // Drawn under a node with a point in it: a glow in the constellation's colour, warmed with gold.
        internal void DrawOwnedGlow(Vector2 point, float size, int branch, float strength = 1f)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (halo == null) halo = Texture("Atlas owned glow", (x, y) =>
            {
                float fall = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y));
                return new Color(1f, 1f, 1f, Mathf.Clamp01(fall * 1.9f) * fall);
            });
            var hue = Color.Lerp(Tint(branch), OwnedGold, .45f);
            hue.a = strength;
            DrawCentered(point, size * 1.95f, halo, hue);
        }

        // Drawn over a node: a gold ring when it is owned, a shadow when it is still out of reach.
        internal void DrawOwnership(Vector2 point, float size, bool owned, bool ready, bool selected)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (owned)
            {
                if (ring == null) ring = Texture("Atlas owned ring", (x, y) =>
                    new Color(1f, 1f, 1f, Mathf.Clamp01(1f - Mathf.Abs(Mathf.Sqrt(x * x + y * y) - .9f) * 16f)));
                DrawCentered(point, size + 9f, ring, OwnedGold);
            }
            else if (!selected)
            {
                if (veil == null) veil = Texture("Atlas unowned shadow", (x, y) =>
                    new Color(.02f, .024f, .045f, Mathf.Clamp01((1f - Mathf.Sqrt(x * x + y * y)) * 7f)));
                DrawCentered(point, size, veil, new Color(1f, 1f, 1f, ready ? .30f : .58f));
            }
        }

        // Around an invested constellation: one mark for each of its nodes, lit for those with a point.
        internal static void DrawProgress(Vector2 point, float radius, int owned, int total, int branch)
        {
            if (Event.current.type != EventType.Repaint) return;
            var lit = Color.Lerp(Tint(branch), OwnedGold, owned >= total ? 1f : .55f);
            for (int i = 0; i < total; i++)
            {
                float angle = (i / (float)total) * 2f * Mathf.PI - Mathf.PI / 2f;
                var at = point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                float half = i < owned ? 2.1f : 1.1f;
                AtlasBoardSkin.Fill(new Rect(at.x - half, at.y - half, half * 2f, half * 2f), i < owned ? lit : new Color(.55f, .58f, .68f, .5f));
            }
        }

        internal static void DrawCentered(Vector2 point, float size, Texture2D texture, Color tint)
        {
            var previous = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(new Rect(point.x - size / 2f, point.y - size / 2f, size, size), texture);
            GUI.color = previous;
        }

        private static Texture2D Texture(string name, System.Func<float, float, Color> sample)
        {
            var pixels = new Color32[Resolution * Resolution];
            for (int y = 0; y < Resolution; y++)
                for (int x = 0; x < Resolution; x++)
                    pixels[y * Resolution + x] = sample((x + .5f) * 2f / Resolution - 1f, (y + .5f) * 2f / Resolution - 1f);
            var texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        internal static Color Sample(float x, float y, Color tint, int tier)
        {
            float radius = Mathf.Sqrt(x * x + y * y);
            float outer;
            float inset;
            float point = 0f;
            if (tier == 0)
            {
                outer = (Mathf.Abs(x) + Mathf.Abs(y)) * .707107f - .62f;
                inset = outer + .15f;
            }
            else if (tier == 1)
            {
                float straight = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                float diagonal = (Mathf.Abs(x) + Mathf.Abs(y)) * .707107f;
                outer = Mathf.Max(Mathf.Lerp(radius, straight, .33f), diagonal) - .84f;
                inset = outer + .17f;
            }
            else
            {
                float majorAxis = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                float crossAxis = Mathf.Min(Mathf.Abs(x), Mathf.Abs(y));
                point = majorAxis - (Mathf.Sqrt(x * x + y * y) * .70f);
                outer = Mathf.Min(radius - .74f, Mathf.Max(majorAxis - .98f, majorAxis + crossAxis * 2.45f - 1.02f));
                inset = radius - .55f;
            }

            float alpha = Mathf.Clamp01(.5f - outer * Resolution * .45f);
            if (alpha <= 0f) return Color.clear;
            Color color;
            if (inset <= 0f)
            {
                color = Color.Lerp(new Color(.014f, .023f, .034f), tint * .42f, Mathf.Clamp01(.41f + y * .44f + (1f - radius) * .28f));
                if (tier == 0)
                {
                    float facet = y > Mathf.Abs(x) * .55f ? .86f : x < 0f ? .51f : .34f;
                    float rays = Mathf.Min(Mathf.Abs(x), Mathf.Abs(y));
                    float sparkle = Mathf.Clamp01(1f - rays * 8f - radius * 2.7f);
                    float reflection = Mathf.Clamp01(1f - Mathf.Abs(y - x * .45f - .18f) * 9f) * .35f;
                    color = Color.Lerp(tint * facet, new Color(1f, .97f, .83f), Mathf.Max(sparkle, reflection));
                }
                else if (tier == 2 && inset > -.035f)
                    color = Color.Lerp(color, new Color(.56f, .39f, .15f), .45f);
            }
            else
            {
                float rim = Mathf.Clamp01(outer / -.12f);
                float grain = Mathf.PerlinNoise(x * 29f + 36f, y * 29f + 36f) * .13f;
                float highlight = Mathf.Clamp01(.50f + y * .35f - x * .26f + grain + point * .35f);
                var shadow = tier == 2 ? new Color(.24f, .125f, .043f) : new Color(.24f, .16f, .085f);
                var metal = tier == 2 ? new Color(.98f, .77f, .40f) : new Color(.94f, .79f, .52f);
                color = Color.Lerp(shadow, metal, Mathf.Clamp01(highlight + Mathf.Sin(rim * 8.5f) * .29f));
            }
            color.a = alpha;
            return color;
        }

        private static Color SampleSelection(float x, float y)
        {
            float distance = Mathf.Abs(Mathf.Sqrt(x * x + y * y) - .88f);
            return new Color(1f, .81f, .40f, Mathf.Clamp01(1f - distance * 19f) * .75f);
        }

        internal void Dispose()
        {
            foreach (var frame in frames)
                if (frame != null) Object.Destroy(frame);
            foreach (var texture in new[] { selection, halo, veil, ring })
                if (texture != null) Object.Destroy(texture);
        }
    }
}
