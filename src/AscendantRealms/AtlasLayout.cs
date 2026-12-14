using UnityEngine;

namespace AscendantRealms
{
    internal static class AtlasLayout
    {
        internal const int Width = 1200;
        internal const int Height = 740;
        internal static readonly Rect Board = new Rect(18, 99, 795, 622);
        internal static readonly Rect Sidebar = new Rect(827, 99, 355, 622);
        internal static readonly Vector2 Center = new Vector2(Board.width / 2f, Board.height / 2f);

        private static readonly Vector2[] Constellations =
        {
            new Vector2(198, 151), new Vector2(589, 151), new Vector2(84, 77), new Vector2(83, 221),
            new Vector2(480, 367), new Vector2(479, 76), new Vector2(306, 208), new Vector2(202, 435),
            new Vector2(699, 369), new Vector2(86, 365), new Vector2(700, 523), new Vector2(301, 74),
            new Vector2(479, 217), new Vector2(300, 523), new Vector2(307, 366), new Vector2(479, 520),
            new Vector2(701, 75), new Vector2(698, 223), new Vector2(85, 515), new Vector2(588, 438)
        };
        private static readonly float[] LaneOffsets = { 0, 132, 190, 231, 227, 188, 157, 157, 186, 218, 233 };

        internal static Vector2 Constellation(int branch) => Constellations[branch];
        internal static int ClusterParent(int branch) => GrandAtlas.MotherOf(branch) == branch ? -1 : GrandAtlas.MotherOf(branch);
        internal static Vector2 Node(int node, int branch)
        {
            if (node == GrandAtlas.LowerNear || node == GrandAtlas.LowerFar)
                return Vector2.Lerp(Node(0, branch), Node(node == GrandAtlas.LowerNear ? 7 : 5, branch), 2f / 3f);
            int bridgePosition = GrandAtlas.BridgePosition(node);
            if (bridgePosition > 0 && bridgePosition < GrandAtlas.BridgeSegments)
                return Vector2.Lerp(Node(GrandAtlas.BridgeNear, branch), Node(GrandAtlas.BridgeFar, branch),
                    bridgePosition / (float)GrandAtlas.BridgeSegments);
            int step = GrandAtlas.Step(node == GrandAtlas.FirstLink || node == GrandAtlas.HealthSecondary ? 5 : node);
            int side = GrandAtlas.Lane(node);
            float offset = LaneOffsets[step - 1];
            if (GrandAtlas.IsExtraSecondary(node) || GrandAtlas.IsLink(node))
            {
                bool inward = node == GrandAtlas.HealingSecondary || node == GrandAtlas.FirstLink + 2;
                float distance = GrandAtlas.IsLink(node) ? 58 : 112;
                offset += inward ? -distance : distance;
            }
            else if (GrandAtlas.IsSecondary(node)) offset += 117;
            // Alternating constellations follow the same prerequisites from the opposite side.
            if ((branch & 1) != 0) side = -side;
            return new Vector2(Center.x + side * offset, 573 - (step - 1) * 51);
        }
    }

    internal sealed class AtlasBoardSkin
    {
        internal static readonly Color Ink = new Color(.075f, .084f, .139f);
        internal static readonly Color Gold = new Color(.99f, .79f, .43f);
        internal static readonly Color Bronze = new Color(.58f, .44f, .27f);
        internal static readonly Color Light = new Color(.95f, .94f, .91f);
        internal static readonly Color Muted = new Color(.74f, .77f, .84f);
        private Texture2D board;
        private Texture2D paper;

        internal static void Fill(Rect area, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        internal void Panel(Rect area, bool isMap = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            Fill(area, new Color(.079f, .076f, .11f));
            Fill(new Rect(area.x + 1, area.y + 1, area.width - 2, area.height - 2), Bronze);
            Fill(new Rect(area.x + 3, area.y + 3, area.width - 6, area.height - 6), Ink);
            var inner = new Rect(area.x + 5, area.y + 5, area.width - 10, area.height - 10);
            if (isMap)
            {
                if (board == null) board = BuildTexture(800, 624, true);
                GUI.DrawTexture(inner, board);
            }
            else
            {
                GUI.DrawTexture(inner, PanelTexture);
            }
            Pin(area.x + 5, area.y + 5);
            Pin(area.xMax - 5, area.y + 5);
            Pin(area.x + 5, area.yMax - 5);
            Pin(area.xMax - 5, area.yMax - 5);
        }

        internal Texture2D PanelTexture => paper ??= BuildTexture(192, 192, false);

        private static void Pin(float x, float y)
        {
            Fill(new Rect(x - 3, y - 3, 6, 6), Bronze);
            Fill(new Rect(x - 1, y - 2, 2, 4), Gold);
            Fill(new Rect(x - 2, y - 1, 4, 2), Gold);
        }

        internal static void Rule(float x, float y, float width) =>
            Fill(new Rect(x, y, width, 1), new Color(.67f, .52f, .31f, .55f));

        internal static void Header(Rect bounds)
        {
            if (Event.current.type != EventType.Repaint) return;
            Fill(bounds, new Color(.12f, .137f, .205f));
            Fill(new Rect(bounds.x, bounds.y, bounds.width, 3), new Color(.23f, .25f, .34f));
            Rule(bounds.x, bounds.yMax - 1, bounds.width);
        }

        internal static void Line(Vector2 start, Vector2 end, Color color, float width = 1.5f)
        {
            if (Event.current.type != EventType.Repaint) return;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end)));
            var previous = GUI.color;
            GUI.color = color;
            var pixel = Texture2D.whiteTexture;
            for (int step = 0; step <= steps; step++)
            {
                Vector2 point = Vector2.Lerp(start, end, step / (float)steps);
                GUI.DrawTexture(new Rect(point.x - width / 2f, point.y - width / 2f, width, width), pixel);
            }
            GUI.color = previous;
        }

        private static Texture2D BuildTexture(int width, int height, bool isMap)
        {
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = (x + .5f) / width;
                float v = (y + .5f) / height;
                float dx = u - .50f, dy = v - .49f;
                float radius = Mathf.Sqrt(dx * dx + dy * dy * .66f);
                float clouds = Mathf.PerlinNoise(u * 6f + 12f, v * 7f + 8f) * .028f;
                float grain = Mathf.PerlinNoise(u * 128f + 20f, v * 120f + 8f) * .035f;
                float light = clouds + grain + .025f * Mathf.Clamp01(1f - radius * 2f);
                Color color = isMap ? new Color(.031f + light, .050f + light, .10f + light * 1.27f)
                    : new Color(.104f + light * .65f, .120f + light * .73f, .185f + light * .90f);
                if (isMap)
                {
                    float galacticPlane = dy + dx * .41f + .035f;
                    float haze = Mathf.Exp(-galacticPlane * galacticPlane * 43f);
                    float wisps = Mathf.PerlinNoise(u * 7f + 32f, v * 6f + 19f);
                    color += new Color(.055f, .052f, .113f) * haze * wisps;
                    color *= 1f - .42f * Mathf.SmoothStep(0f, 1f, (radius - .21f) * 2.8f);

                    // Measure the brass circles in screen space so the reticle stays round.
                    float chartY = dy * height / width;
                    float chartRadius = Mathf.Sqrt(dx * dx + chartY * chartY);
                    float rim = Mathf.Max(Etching(chartRadius - .335f, width),
                        Etching(chartRadius - .350f, width)) * .39f;
                    float innerRing = Etching(chartRadius - .244f, width) * .25f;
                    float angle = Mathf.Atan2(chartY, dx);
                    float tick = Mathf.Abs(Mathf.Sin(angle * 24f)) < .105f &&
                        chartRadius > .337f && chartRadius < .348f ? .34f : 0f;
                    float axis = Etching(Mathf.Min(Mathf.Abs(dx), Mathf.Abs(chartY)), width) *
                        (chartRadius < .35f ? .10f : .03f);
                    float compass = Etching(Mathf.Abs(dx) * .73f + Mathf.Abs(chartY) - .025f, width) * .50f;
                    float line = Mathf.Max(Mathf.Max(rim, innerRing), Mathf.Max(Mathf.Max(tick, axis), compass));
                    color = Color.Lerp(color, new Color(.45f, .33f, .20f), line);
                }
                pixels[y * width + x] = color;
            }
            if (isMap) AddChartStars(pixels, width, height);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = isMap ? "Grand Atlas star chart" : "Grand Atlas slate panel",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static float Etching(float distance, int width) => Mathf.Clamp01(1.25f - Mathf.Abs(distance) * width);

        private static void AddChartStars(Color32[] pixels, int width, int height)
        {
            var random = new System.Random(147);
            for (int i = 0; i < 215; i++)
            {
                int x = random.Next(8, width - 8), y = random.Next(8, height - 8);
                bool bright = i % 17 == 0;
                float glow = (float)random.NextDouble();
                float strength = bright ? .58f + glow * .13f : .15f + glow * .24f;
                Color tint = i % 3 == 0 ? new Color(.87f, .71f, .46f) : new Color(.65f, .75f, .94f);
                int radius = bright ? 4 : 1;
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float halo = strength * Mathf.Exp(-distance * (bright ? 1.05f : 2.5f));
                    if (bright && (dx == 0 || dy == 0)) halo += .14f * Mathf.Clamp01(1f - distance / 4f);
                    int index = (y + dy) * width + x + dx;
                    pixels[index] = Color.Lerp(pixels[index], tint, halo);
                }
            }
        }

        internal void Dispose()
        {
            if (board != null) Object.Destroy(board);
            if (paper != null) Object.Destroy(paper);
        }
    }
}
