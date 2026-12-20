// Draws the 40 Reaver keystone icons into one 5 x 8 sheet (ReaverKeystoneIcons.png), in ReaverArt enum order.
// Run tools/reaver-icons/Generate-ReaverIcons.ps1. C# 5 / .NET Framework System.Drawing, so Windows PowerShell can compile it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class ReaverIconPainter
{
    const int Tile = 192, Scale = 2, S = Tile * Scale;   // drawn at 2x, then reduced for clean edges
    const float C = S / 2f;

    class Group
    {
        public readonly List<GraphicsPath> Paths = new List<GraphicsPath>();
        public Color Light, Base;
        public bool Glow = true;
        public float Outline = 7f;
    }

    class Palette { public Color Bg, Accent, Light; public Palette(Color bg, Color accent, Color light) { Bg = bg; Accent = accent; Light = light; } }

    static readonly Palette Void = new Palette(Color.FromArgb(64, 18, 104), Color.FromArgb(176, 92, 255), Color.FromArgb(240, 222, 255));
    static readonly Palette Shadow = new Palette(Color.FromArgb(18, 30, 78), Color.FromArgb(96, 150, 255), Color.FromArgb(218, 232, 255));
    static readonly Palette Venom = new Palette(Color.FromArgb(18, 62, 26), Color.FromArgb(128, 232, 84), Color.FromArgb(226, 255, 206));
    static readonly Palette Blood = new Palette(Color.FromArgb(96, 10, 22), Color.FromArgb(238, 44, 64), Color.FromArgb(255, 206, 206));
    static readonly Palette Dread = new Palette(Color.FromArgb(14, 58, 58), Color.FromArgb(104, 232, 204), Color.FromArgb(214, 255, 246));

    static readonly Color[] Steel = { Color.FromArgb(252, 252, 255), Color.FromArgb(118, 124, 146) };
    static readonly Color[] Bone = { Color.FromArgb(255, 247, 228), Color.FromArgb(172, 156, 120) };
    static readonly Color[] Wood = { Color.FromArgb(176, 124, 82), Color.FromArgb(78, 46, 26) };
    static readonly Color[] Gold = { Color.FromArgb(255, 222, 128), Color.FromArgb(150, 94, 28) };
    static readonly Color[] Gore = { Color.FromArgb(255, 120, 124), Color.FromArgb(150, 8, 24) };
    static readonly Color[] Ichor = { Color.FromArgb(214, 255, 150), Color.FromArgb(52, 150, 30) };
    static readonly Color[] Ink = { Color.FromArgb(70, 60, 90), Color.FromArgb(10, 6, 18) };

    public static void Paint(string output)
    {
        using (var sheet = new Bitmap(5 * Tile, 8 * Tile, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = 0; i < 40; i++)
                using (var icon = Icon(i))
                    g.DrawImage(icon, new Rectangle(i % 5 * Tile, i / 5 * Tile, Tile, Tile));
            sheet.Save(output, ImageFormat.Png);
        }
    }

    // ---------------------------------------------------------------- one icon

    static Bitmap Icon(int index)
    {
        var pal = PaletteOf(index);
        var groups = new List<Group>();
        Compose(index, pal, groups);
        return Render(index, pal, groups);
    }

    // Keystone spells: full-bleed square tiles with a thin dark bevel, like the Druid's spell icons.
    // Atlas nodes (round): a full-bleed disc with a transparent outside, like the Druid's talent icons.
    static Bitmap Render(int index, Palette pal, List<Group> groups, bool round = false)
    {
        var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var plate = new GraphicsPath();
            if (round) plate.AddEllipse(2, 2, S - 4, S - 4);
            else plate.AddRectangle(new RectangleF(0, 0, S, S));
            var rnd = new Random(index * 7919 + 17);
            using (var bg = new PathGradientBrush(plate))
            {
                bg.CenterPoint = new PointF(C, C * .9f);
                bg.CenterColor = Mix(pal.Bg, pal.Accent, .5f);
                bg.SurroundColors = new[] { Color.FromArgb(5, 3, 9) };
                g.FillPath(bg, plate);
            }
            g.SetClip(plate);
            for (int i = 0; i < 5; i++)
                SoftBlob(g, (float)rnd.NextDouble() * S, (float)rnd.NextDouble() * S, 90 + (float)rnd.NextDouble() * 110,
                    Color.FromArgb(50 + rnd.Next(40), Mix(pal.Bg, pal.Accent, .35f + (float)rnd.NextDouble() * .35f)));
            SoftBlob(g, C, C, 175, Color.FromArgb(150, pal.Accent));
            SoftBlob(g, C, C, 95, Color.FromArgb(60, pal.Light));
            for (int i = 0; i < 10; i++)
            {
                float x = (float)rnd.NextDouble() * S, y = (float)rnd.NextDouble() * S, r = 3f + (float)rnd.NextDouble() * 3f;
                SoftBlob(g, x, y, r * 3.5f, Color.FromArgb(90, pal.Accent));
                using (var b = new SolidBrush(Color.FromArgb(150 + rnd.Next(100), pal.Light))) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            }
            // The symbol fills more of the tile, so it stays readable at hotbar and Atlas sizes.
            float zoom = round ? 1.2f : 1.14f;
            g.TranslateTransform(C, C); g.ScaleTransform(zoom, zoom); g.TranslateTransform(-C, -C);
            int n = 0;
            foreach (var group in groups) Draw(g, group, pal, index * 101 + n++);
            g.ResetTransform();
            for (int k = 0; k < 8; k++)
                using (var pen = new Pen(Color.FromArgb(20, 0, 0, 0), 10 + k * 8)) g.DrawPath(pen, plate);
            g.ResetClip();
            if (round)
            {
                using (var rim = new Pen(Color.FromArgb(230, 6, 3, 10), 8)) g.DrawEllipse(rim, 6, 6, S - 12, S - 12);
                using (var lip = new Pen(Color.FromArgb(110, pal.Light), 2.5f)) g.DrawEllipse(lip, 11, 11, S - 22, S - 22);
            }
            else
            {
                using (var rim = new Pen(Color.FromArgb(240, 4, 2, 8), 10)) g.DrawRectangle(rim, 5, 5, S - 10, S - 10);
                using (var light = new Pen(Color.FromArgb(120, Mix(pal.Light, Color.White, .4f)), 3)) { g.DrawLine(light, 11, 11, S - 11, 11); g.DrawLine(light, 11, 11, 11, S - 11); }
                using (var dark = new Pen(Color.FromArgb(160, Mix(pal.Bg, Color.Black, .6f)), 3)) { g.DrawLine(dark, S - 11, 11, S - 11, S - 11); g.DrawLine(dark, 11, S - 11, S - 11, S - 11); }
            }
            plate.Dispose();
        }
        var small = new Bitmap(Tile, Tile, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(bmp, new Rectangle(0, 0, Tile, Tile));
        }
        bmp.Dispose();
        return small;
    }

    static void SoftBlob(Graphics g, float x, float y, float r, Color color)
    {
        using (var p = new GraphicsPath())
        {
            p.AddEllipse(x - r, y - r, 2 * r, 2 * r);
            using (var b = new PathGradientBrush(p)) { b.CenterColor = color; b.SurroundColors = new[] { Color.FromArgb(0, color) }; g.FillPath(b, p); }
        }
    }

    static void Draw(Graphics g, Group group, Palette pal, int seed)
    {
        var baseTransform = g.Transform;
        if (group.Paths.Count == 0) return;
        int alpha = group.Light.A;
        bool solid = group.Glow;
        RectangleF bounds = group.Paths[0].GetBounds();
        foreach (var p in group.Paths) bounds = RectangleF.Union(bounds, p.GetBounds());
        bounds.Inflate(2, 2);

        if (solid)
        {
            // Cast shadow down and to the right, softened with widening pens.
            g.TranslateTransform(9, 12);
            using (var b = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) foreach (var p in group.Paths) g.FillPath(b, p);
            for (int k = 0; k < 4; k++)
                using (var pen = new Pen(Color.FromArgb(26, 0, 0, 0), 6 + k * 8) { LineJoin = LineJoin.Round }) foreach (var p in group.Paths) g.DrawPath(pen, p);
            g.Transform = baseTransform;
            // Coloured aura with a hot core.
            for (int k = 0; k < 8; k++)
                using (var pen = new Pen(Color.FromArgb(k < 6 ? 26 : 70, k < 6 ? pal.Accent : pal.Light), 56 - k * 6) { LineJoin = LineJoin.Round })
                    foreach (var p in group.Paths) g.DrawPath(pen, p);
        }
        using (var pen = new Pen(Color.FromArgb(alpha, 8, 4, 14), group.Outline) { LineJoin = LineJoin.Round })
            foreach (var p in group.Paths) g.DrawPath(pen, p);
        using (var fill = new LinearGradientBrush(bounds, group.Light, group.Base, 70f))
        {
            var blend = new ColorBlend(3);
            blend.Colors = new[] { group.Light, Color.FromArgb(alpha, Mix(group.Light, group.Base, .45f)), group.Base };
            blend.Positions = new[] { 0f, .5f, 1f };
            fill.InterpolationColors = blend;
            foreach (var p in group.Paths) g.FillPath(fill, p);
        }
        if (!solid) return;

        // Paint inside the shape only: form shading, a soft key light, texture, rim light and a specular glint.
        var saved = g.Clip;
        using (var region = new Region(group.Paths[0]))
        {
            for (int i = 1; i < group.Paths.Count; i++) region.Union(group.Paths[i]);
            g.SetClip(region, CombineMode.Intersect);
            using (var shade = new LinearGradientBrush(bounds, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 10), 50f))
            {
                var blend = new Blend(3) { Factors = new[] { 0f, .15f, 1f }, Positions = new[] { 0f, .45f, 1f } };
                shade.Blend = blend;
                g.FillRectangle(shade, bounds);
            }
            float key = Math.Max(bounds.Width, bounds.Height) * .45f, thin = Math.Min(bounds.Width, bounds.Height);
            SoftBlob(g, bounds.Left + bounds.Width * .3f, bounds.Top + bounds.Height * .25f, key, Color.FromArgb(thin > 120 ? 45 : 20, 255, 255, 255));
            var rnd = new Random(seed);
            int specks = (int)(bounds.Width * bounds.Height / 400);
            for (int i = 0; i < specks; i++)
            {
                float x = bounds.Left + (float)rnd.NextDouble() * bounds.Width, y = bounds.Top + (float)rnd.NextDouble() * bounds.Height;
                float r = .8f + (float)rnd.NextDouble() * 2.2f;
                bool dark = rnd.Next(2) == 0;
                using (var b = new SolidBrush(dark ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255))) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            }
            for (int i = 0; i < 0; i++)
            {
                float x = bounds.Left + (float)rnd.NextDouble() * bounds.Width, y = bounds.Top + (float)rnd.NextDouble() * bounds.Height;
                using (var pen = new Pen(Color.FromArgb(20, rnd.Next(2) == 0 ? Color.Black : Color.White), 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawBezier(pen, x, y, x + 8, y - 6, x + 18, y + 4, x + 28, y - 2);
            }
            using (var rim = new Pen(Color.FromArgb(150, Mix(group.Light, Color.White, .5f)), 4.5f) { LineJoin = LineJoin.Round })
            {
                g.TranslateTransform(-2.5f, -3);
                foreach (var p in group.Paths) g.DrawPath(rim, p);
                g.Transform = baseTransform;
            }
            using (var rim = new Pen(Color.FromArgb(150, Mix(group.Base, Color.Black, .55f)), 8) { LineJoin = LineJoin.Round })
            {
                g.TranslateTransform(3, 4);
                foreach (var p in group.Paths) g.DrawPath(rim, p);
                g.Transform = baseTransform;
            }
            SoftBlob(g, bounds.Left + bounds.Width * .28f, bounds.Top + bounds.Height * .2f, Math.Min(bounds.Width, bounds.Height) * .12f + 4, Color.FromArgb(200, 255, 255, 255));
        }
        g.Clip = saved;
    }

    static void Frame(Graphics g, GraphicsPath plate)
    {
        using (var dark = new Pen(Color.FromArgb(18, 8, 2), 34) { LineJoin = LineJoin.Round }) g.DrawPath(dark, plate);
        using (var gold = new LinearGradientBrush(new RectangleF(0, 0, S, S), Color.FromArgb(255, 226, 140), Color.FromArgb(132, 78, 18), 60f))
        {
            var blend = new ColorBlend(6);
            blend.Colors = new[] { Color.FromArgb(255, 240, 170), Color.FromArgb(196, 128, 36), Color.FromArgb(255, 222, 120),
                Color.FromArgb(150, 90, 20), Color.FromArgb(240, 190, 90), Color.FromArgb(104, 58, 12) };
            blend.Positions = new[] { 0f, .22f, .45f, .62f, .8f, 1f };
            gold.InterpolationColors = blend;
            using (var pen = new Pen(gold, 22) { LineJoin = LineJoin.Round }) g.DrawPath(pen, plate);
        }
        // Bevel: bright upper-left edge, dark lower-right edge, a thin inner lip and fine scratches.
        using (var light = new Pen(Color.FromArgb(170, 255, 250, 215), 4)) { g.SetClip(new RectangleF(0, 0, S * .62f, S * .62f)); g.DrawPath(light, RoundRect(6, 6, S - 12, S - 12, 72)); g.ResetClip(); }
        using (var shadow = new Pen(Color.FromArgb(150, 60, 30, 4), 4)) { g.SetClip(new RectangleF(S * .38f, S * .38f, S, S)); g.DrawPath(shadow, RoundRect(6, 6, S - 12, S - 12, 72)); g.ResetClip(); }
        using (var inner = new Pen(Color.FromArgb(220, 28, 14, 2), 5)) g.DrawPath(inner, RoundRect(24, 24, S - 48, S - 48, 54));
        using (var lip = new Pen(Color.FromArgb(120, 255, 236, 170), 2)) g.DrawPath(lip, RoundRect(28, 28, S - 56, S - 56, 50));
        var rnd = new Random(5);
        using (var scratch = new Pen(Color.FromArgb(60, 90, 50, 10), 1.5f))
            for (int i = 0; i < 40; i++)
            {
                float t = (float)rnd.NextDouble() * 4, x, y;
                if (t < 1) { x = 20 + t * (S - 40); y = 12 + (float)rnd.NextDouble() * 14; }
                else if (t < 2) { x = 20 + (t - 1) * (S - 40); y = S - 26 + (float)rnd.NextDouble() * 14; }
                else if (t < 3) { y = 20 + (t - 2) * (S - 40); x = 12 + (float)rnd.NextDouble() * 14; }
                else { y = 20 + (t - 3) * (S - 40); x = S - 26 + (float)rnd.NextDouble() * 14; }
                g.DrawLine(scratch, x, y, x + 6, y + 2);
            }
        foreach (var corner in new[] { P(44, 44), P(S - 44, 44), P(44, S - 44), P(S - 44, S - 44) })
        {
            using (var b = new SolidBrush(Color.FromArgb(220, 60, 34, 6))) g.FillEllipse(b, corner.X - 9, corner.Y - 9, 18, 18);
            SoftBlob(g, corner.X - 2, corner.Y - 2, 8, Color.FromArgb(230, 255, 236, 160));
        }
    }

    // Major Atlas nodes: a 4 x 5 sheet, one icon per stat (see FusionGameplay.NodeIconIndex).
    public static void PaintNodes(string output)
    {
        using (var sheet = new Bitmap(4 * Tile, 5 * Tile, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = 0; i < 20; i++)
            {
                var pal = NodePalette(i);
                var groups = new List<Group>();
                ComposeNode(i, pal, groups);
                using (var icon = Render(100 + i, pal, groups, round: true))
                    g.DrawImage(icon, new Rectangle(i % 4 * Tile, i / 4 * Tile, Tile, Tile));
            }
            sheet.Save(output, ImageFormat.Png);
        }
    }

    // ---------------------------------------------------------------- what each icon shows (ReaverArt order)

    static Palette PaletteOf(int i)
    {
        if (i == 20 || i == 21) return Venom;
        int[] voidArts = { 0, 1, 8, 9, 10, 11, 12, 13, 14, 15 };
        int[] shadowArts = { 2, 3, 16, 17, 18, 19, 22, 23 };
        int[] bloodArts = { 4, 5, 24, 25, 26, 27, 28, 29, 30, 31 };
        if (Array.IndexOf(voidArts, i) >= 0) return Void;
        if (Array.IndexOf(shadowArts, i) >= 0) return Shadow;
        if (Array.IndexOf(bloodArts, i) >= 0) return Blood;
        return Dread;
    }

    static void Compose(int i, Palette pal, List<Group> o)
    {
        Color[] acc = { pal.Light, pal.Accent };
        Color[] deep = { pal.Accent, Mix(pal.Bg, Color.Black, .4f) };
        switch (i)
        {
            case 0: // Void Edge
                Add(o, acc, Crescent(C, C, 128, 30, 200, 120));
                Sword(o, P(300, 82), P(146, 236), 46);
                break;
            case 1: // Rift Cleave
                Add(o, acc, Rift(C, 56, 328, 86));
                Add(o, Ink, Rift(C, 92, 292, 40));
                Add(o, Steel, Crescent(C + 10, C + 30, 150, 22, 215, 95));
                break;
            case 2: // Veilstep
                Add(o, acc, Ring(C - 40, C + 30, 92, 70, 20, -20));
                Add(o, Ink, Ellipse(C - 40, C + 30, 66, 48, -20));
                Sword(o, P(306, 92), P(200, 200), 34, dagger: true);
                break;
            case 3: // Severing Ambush
                Add(o, Steel, Crescent(C - 130, C + 150, 250, 30, 272, 78));
                Add(o, Steel, Crescent(C + 130, C + 150, 250, 30, 190, 78));
                Add(o, Gore, Drop(150, 300, 18), Drop(208, 318, 13), Drop(250, 292, 10));
                break;
            case 4: // Gorge
                Add(o, Wood, Stroke(22, P(110, 334), P(250, 70)));
                Add(o, Steel, AxeHead(236, 110, 1f));
                Add(o, Gore, Drop(290, 230, 20), Drop(256, 280, 12));
                break;
            case 5: // Crimson Tide
                Add(o, deep, Wave(C, C + 20, 1.08f));
                Add(o, acc, Wave(C + 6, C + 4, .82f));
                Add(o, Gore, Drop(110, 110, 14), Drop(160, 84, 10), Drop(290, 120, 12));
                break;
            case 6: // Call of Suffering
                Add(o, acc, Arc(C, C, 150, 14, 200, 140), Arc(C, C, 150, 14, 20, 140), Arc(C, C, 120, 10, 210, 120), Arc(C, C, 120, 10, 30, 120));
                Add(o, Bone, Skull(C, C - 14, 70, open: false));
                break;
            case 7: // Shared Doom
                Add(o, Steel, Ring(C - 52, C, 78, 78, 24, 0), Ring(C + 52, C, 78, 78, 24, 0));
                Add(o, acc, Star(C, C, 34, 12, 4, 45));
                break;
            case 8: // Hexing Strike
                Add(o, acc, Ring(C, C, 132, 132, 12, 0), Stroke(8, Hex(C, C, 118, true)), Stroke(8, Hex(C, C, 118, false)));
                Sword(o, P(290, 96), P(150, 236), 38, dagger: true);
                break;
            case 9: // Unmaking
                Add(o, Ink, Circle(C, C, 56));
                Add(o, acc, Ring(C, C, 62, 62, 14, 0));
                Add(o, acc, Shards(C, C, 96, 150, 9, 7));
                break;
            case 10: // Null Mantle
                Add(o, acc, Circle(C, C - 6, 40));
                Add(o, Steel, WithHole(Shield(C, C, 210, 250), C, C - 6, 44));
                break;
            case 11: // Backlash
                Add(o, acc, Star(C, C, 170, 80, 12, 15));
                Add(o, Steel, Shield(C, C + 6, 170, 210));
                Add(o, acc, Star(C, C, 40, 14, 4, 0));
                break;
            case 12: // Weave of Ruin
                Add(o, deep, Wave3(C, C, 0f, 16));
                Add(o, acc, Wave3(C, C, (float)Math.PI * 2 / 3, 16));
                Add(o, Steel, Wave3(C, C, (float)Math.PI * 4 / 3, 12));
                break;
            case 13: // Collapse
                Add(o, acc, Inward(C, C, 160, 70, 8));
                Add(o, Ink, Circle(C, C, 46));
                Add(o, acc, Ring(C, C, 52, 52, 10, 0));
                break;
            case 14: // Void Lance
                Add(o, acc, Stroke(10, P(60, 324), P(150, 236)), Stroke(6, P(84, 346), P(160, 270)), Stroke(6, P(38, 300), P(120, 214)));
                Add(o, Steel, Stroke(30, P(96, 296), P(250, 142)));
                Add(o, acc, Diamond(P(310, 76), P(222, 166), 66));
                break;
            case 15: // Event Horizon
                Add(o, acc, Ring(C, C, 162, 56, 26, -18));
                Add(o, Ink, Circle(C, C, 66));
                Add(o, acc, Arc(C, C, 74, 8, 200, 150));
                break;
            case 16: // Reaper's Mark
                Add(o, Gore, Ring(C, C, 138, 138, 12, 0), Stroke(12, P(C, 30), P(C, 96)), Stroke(12, P(C, 288), P(C, 354)),
                    Stroke(12, P(30, C), P(96, C)), Stroke(12, P(288, C), P(354, C)));
                Add(o, acc, Eye(C, C, 116, 62));
                Add(o, Ink, Slit(C, C, 14, 46));
                break;
            case 17: // Final Cut
                Add(o, Wood, Stroke(20, P(104, 344), P(256, 70)));
                Add(o, Steel, ScytheBlade(252, 78));
                break;
            case 18: // Twin Fangs
                Sword(o, P(290, 86), P(150, 250), 36, dagger: true);
                Sword(o, P(94, 86), P(234, 250), 36, dagger: true);
                break;
            case 19: // Shroud
                Add(o, deep, Hood(C, C + 10));
                Add(o, Ink, Ellipse(C, C - 6, 52, 66, 0));
                Add(o, acc, Ellipse(C - 22, C - 6, 10, 6, 0), Ellipse(C + 22, C - 6, 10, 6, 0));
                break;
            case 20: // Atrophy Blade
                Sword(o, P(250, 70), P(170, 250), 40, dagger: true, flip: true);
                Add(o, Ichor, Drop(242, 160, 14), Drop(268, 214, 18), Drop(240, 290, 12));
                break;
            case 21: // Wither
                Add(o, Wood, Stroke(16, P(120, 330), P(178, 220), P(170, 130), P(210, 66)), Stroke(10, P(176, 214), P(246, 170), P(286, 178)),
                    Stroke(9, P(172, 150), P(116, 110)));
                Add(o, Ichor, Leaf(290, 230, 34, 40), Leaf(110, 168, 30, -50), Leaf(250, 312, 26, 110));
                Add(o, Ichor, Drop(220, 260, 10));
                break;
            case 22: // Shadow Echo
                AddA(o, acc, 90, Blade(P(222, 74), P(122, 274), 34));
                AddA(o, acc, 150, Blade(P(258, 74), P(158, 274), 34));
                Sword(o, P(296, 74), P(196, 274), 36, dagger: true);
                break;
            case 23: // Soul Rend
                Add(o, acc, Wisp(C - 18, C + 10, .9f, -6));
                Add(o, acc, Wisp(C + 24, C - 6, .9f, 8));
                Add(o, Steel, Stroke(10, P(96, 70), P(300, 320)), Stroke(10, P(126, 54), P(322, 296)), Stroke(10, P(70, 96), P(272, 340)));
                break;
            case 24: // Reaving Arc
                Add(o, Gore, Crescent(C, C + 60, 140, 56, 196, 148));
                Add(o, Steel, Crescent(C, C + 60, 136, 20, 206, 128));
                Add(o, Gore, Drop(120, 300, 16), Drop(C, 330, 12), Drop(264, 300, 14));
                break;
            case 25: // Grave Quake
                Add(o, Bone, WithCross(Tomb(C, C - 6, 120, 170), C, C - 30));
                Add(o, acc, Stroke(10, P(40, 320), P(110, 296), P(150, 330), P(196, 300), P(240, 336), P(286, 300), P(344, 324)),
                    Stroke(7, P(196, 300), P(186, 256)), Stroke(7, P(110, 296), P(100, 262)));
                Add(o, Ink, Rock(76, 250, 22), Rock(312, 244, 26), Rock(276, 340, 16));
                break;
            case 26: // Soul Brand
                Add(o, acc, Ring(C, C, 140, 140, 18, 0), Lines(12, Tri(C, C + 8, 112)), Circle(C, C + 8, 22));
                Add(o, Gold, Stroke(10, P(C, 32), P(C, 70)), Stroke(10, P(C, 314), P(C, 352)));
                break;
            case 27: // Reaper's Ascension
                Add(o, Gore, Wing(C - 30, C, -1), Wing(C + 30, C, 1));
                Add(o, Bone, Skull(C, C - 10, 58, open: false));
                Add(o, Gold, Stroke(8, P(150, 66), P(170, 90), P(C, 60), P(214, 90), P(234, 66)));
                break;
            case 28: // Gravebreaker
                Add(o, Bone, WithCrack(Tomb(C + 40, C + 70, 120, 150)));
                Add(o, Wood, Stroke(20, P(98, 322), P(214, 120)));
                Add(o, Steel, Rotated(Rect(214 - 72, 120 - 40, 144, 80, 10), 214, 120, -60));
                break;
            case 29: // Marrow Crush
                Add(o, Bone, BoneShape(P(80, 290), P(176, 206), 26), BoneShape(P(214, 172), P(308, 92), 26));
                Add(o, acc, Star(C - 2, C - 2, 70, 22, 8, 10));
                break;
            case 30: // Devour
                Add(o, Gore, Ellipse(C, C, 120, 92, 0));
                Add(o, Bone, Jaw(C, C - 16, true), Jaw(C, C + 16, false));
                break;
            case 31: // Blood Pact
                Add(o, acc, Ring(C, C, 140, 140, 12, 0), Lines(9, Pentagram(C, C, 132)));
                Add(o, Gore, Drop(C, C + 34, 50));
                break;
            case 32: // Dread Howl
                Add(o, acc, Arc(C - 30, C, 120, 14, 140, 80), Arc(C - 30, C, 156, 12, 145, 70), Arc(C + 30, C, 120, 14, -40, 80), Arc(C + 30, C, 156, 12, -35, 70));
                Add(o, Bone, Skull(C, C - 20, 62, open: true));
                break;
            case 33: // Instill Terror
                Add(o, deep, Star(C, C, 168, 70, 14, 0));
                Add(o, acc, Eye(C, C, 132, 76));
                Add(o, Ink, Circle(C, C, 26));
                break;
            case 34: // Soul Barrier
                Add(o, acc, Ring(C, C, 120, 140, 16, 0));
                for (int k = 0; k < 6; k++)
                {
                    double a = k * Math.PI / 3 + .3;
                    Add(o, acc, Wisp((float)(C + Math.Cos(a) * 130), (float)(C + Math.Sin(a) * 150), .34f, (float)(a * 180 / Math.PI + 90)));
                }
                Add(o, Steel, Shield(C, C + 6, 120, 150));
                break;
            case 35: // Undying
                Add(o, Gold, Ring(C, C - 76, 50, 66, 22, 0), Stroke(28, P(C, C - 10), P(C, 340)), Stroke(28, P(96, C + 4), P(288, C + 4)));
                Add(o, acc, Star(C, C - 76, 22, 8, 4, 0));
                break;
            case 36: // Mutual Torment
                Chain(o, P(70, 70), P(314, 314), 6);
                Chain(o, P(314, 70), P(70, 314), 6);
                Add(o, acc, Star(C, C, 44, 14, 6, 0));
                break;
            case 37: // Atonia
                Add(o, Steel, WithCrack(Shield(C - 14, C, 200, 240)));
                Add(o, Steel, Rotated(Shard(290, 120, 40), 290, 120, 25), Rotated(Shard(300, 270, 30), 300, 270, -40));
                Add(o, acc, Star(C - 4, C - 4, 40, 12, 6, 0));
                break;
            case 38: // Dark Ritual
                Add(o, acc, Ring(C, C + 70, 140, 52, 12, 0), Lines(7, Pentagram(C, C + 70, 130, .37f)));
                Add(o, Bone, Rect(C - 34, C - 30, 68, 150, 10));
                Add(o, acc, Wisp(C, C - 70, .62f, 0));
                break;
            case 39: // Emit Vitae
                Add(o, acc, Star(C, C, 170, 70, 16, 0));
                Add(o, Gore, Heart(C, C + 8, 92));
                Add(o, acc, Star(C - 26, C - 22, 20, 6, 4, 0));
                break;
        }
    }

    static Palette NodePalette(int i)
    {
        switch (i)
        {
            case 0: case 6: case 9: case 15: case 18: return Void;
            case 1: case 2: case 7: case 16: return Blood;
            case 3: case 5: case 8: case 19: return Shadow;
            case 4: case 11: case 12: return Venom;
            default: return Dread;
        }
    }

    static void ComposeNode(int i, Palette pal, List<Group> o)
    {
        Color[] acc = { pal.Light, pal.Accent };
        Color[] deep = { pal.Accent, Mix(pal.Bg, Color.Black, .4f) };
        switch (i)
        {
            case 0: // void spell damage
                Add(o, acc, Wisp(C, C - 6, 1.1f, 0));
                Add(o, Ink, Circle(C, C + 22, 50));
                Add(o, acc, Ring(C, C + 22, 56, 56, 10, 0));
                break;
            case 1: // physical damage
                Add(o, Gore, Crescent(C, C, 150, 34, 120, 130));
                Sword(o, P(C + 70, 56), P(C - 40, 240), 50);
                break;
            case 2: // maximum health
                Add(o, acc, Star(C, C, 156, 126, 22, 0));
                Add(o, Gore, Heart(C, C + 10, 104));
                break;
            case 3: // armor
                Add(o, Steel, Star(C, C - 40, 120, 70, 7, 0));
                Add(o, Steel, Shield(C, C + 12, 200, 236));
                Add(o, Gold, Lines(18, new[] { P(C, C - 96), P(C, C + 112) }), Lines(18, new[] { P(C - 92, C - 30), P(C + 92, C - 30) }));
                break;
            case 4: // damage over time
                Add(o, Gold, Rect(C - 90, 62, 180, 20, 8), Rect(C - 90, 302, 180, 20, 8));
                Add(o, Steel, Poly(P(C - 76, 82), P(C + 76, 82), P(C + 8, C), P(C + 76, 302), P(C - 76, 302), P(C - 8, C)));
                Add(o, Ichor, Poly(P(C - 44, 120), P(C + 44, 120), P(C, C - 6)), Poly(P(C - 60, 296), P(C + 60, 296), P(C, 240)), Drop(C, 226, 9));
                break;
            case 5: // magic resistance
                Add(o, acc, Ring(C, C, 150, 150, 12, 0), Lines(8, Pentagram(C, C, 140)));
                Add(o, Steel, Shield(C, C + 8, 120, 146));
                break;
            case 6: // void resistance
                Add(o, acc, Arc(C, C, 150, 16, 200, 140), Arc(C, C, 150, 16, 20, 140));
                Add(o, acc, Circle(C, C - 8, 34));
                Add(o, Steel, WithHole(Shield(C, C + 8, 196, 236), C, C - 8, 38));
                break;
            case 7: // health regeneration
                Add(o, Gore, Heart(C - 10, C + 30, 92));
                Add(o, acc, Rect(C + 78, 70, 30, 104, 8), Rect(C + 41, 107, 104, 30, 8));
                Add(o, Gore, Drop(80, 120, 14), Drop(110, 76, 10));
                break;
            case 8: // maximum mana
                Add(o, acc, Poly(P(C, 46), P(C + 84, C - 30), P(C + 52, 330), P(C - 52, 330), P(C - 84, C - 30)));
                Add(o, Steel, Lines(6, new[] { P(C, 46), P(C, 330) }), Lines(6, new[] { P(C - 84, C - 30), P(C, C + 10), P(C + 84, C - 30) }));
                o[o.Count - 1].Glow = false; o[o.Count - 1].Light = Color.FromArgb(170, 255, 255, 255); o[o.Count - 1].Base = Color.FromArgb(120, 200, 220, 255); o[o.Count - 1].Outline = .1f;
                break;
            case 9: // cast speed
                Add(o, acc, Arc(C - 30, C, 130, 12, 120, 120), Arc(C - 50, C, 160, 10, 135, 90));
                Add(o, Gold, Poly(P(C + 40, 46), P(C - 50, C + 16), P(C + 2, C + 16), P(C - 40, 338), P(C + 80, C - 26), P(C + 20, C - 26), P(C + 76, 46)));
                break;
            case 10: // buff potency
                Add(o, acc, Chevron(C, 260, 120, 40), Chevron(C, 190, 120, 40), Chevron(C, 120, 120, 40));
                Add(o, Gold, Star(C, 70, 26, 9, 4, 0));
                break;
            case 11: // poison spell damage
                Add(o, Steel, Rect(C - 26, 60, 52, 80, 10));
                Add(o, Ichor, Circle(C, C + 50, 104));
                Add(o, Bone, Skull(C, C + 34, 44, open: false));
                break;
            case 12: // poison resistance
                Add(o, Steel, Shield(C, C + 8, 210, 250));
                Add(o, Ichor, Leaf(C, C - 6, 70, 0));
                Add(o, Wood, Lines(6, new[] { P(C, C - 70), P(C, C + 70) }));
                break;
            case 13: // elemental resistance
                Add(o, Steel, Shield(C, C + 8, 210, 250));
                Add(o, Gold, Poly(P(C + 20, 80), P(C - 44, C + 14), P(C - 4, C + 14), P(C - 26, 300), P(C + 52, C - 20), P(C + 10, C - 20), P(C + 44, 80)));
                break;
            case 14: // soul (fallback)
                Add(o, acc, Wisp(C, C + 20, 1.2f, 0));
                Add(o, Ink, Ellipse(C - 22, C + 30, 10, 14, 0), Ellipse(C + 22, C + 30, 10, 14, 0));
                break;
            case 16: // strength
                Add(o, acc, Star(C, C, 160, 120, 10, 18));
                Add(o, Steel, Rect(C - 84, C - 30, 168, 140, 40), Rect(C - 120, C + 6, 70, 54, 24));
                Add(o, Steel, Rect(C - 84, C - 86, 40, 72, 18), Rect(C - 42, C - 96, 40, 82, 18), Rect(C, C - 96, 40, 82, 18), Rect(C + 42, C - 86, 40, 72, 18));
                Add(o, Gold, Rect(C - 70, C + 112, 140, 40, 10));
                break;
            case 17: // endurance
                Add(o, Ink, Poly(P(40, 320), P(130, 160), P(210, 320)));
                Add(o, Steel, Poly(P(90, 320), P(C + 20, 70), P(344, 320)));
                Add(o, Bone, Poly(P(C - 12, 132), P(C + 20, 70), P(C + 56, 134), P(C + 34, 122), P(C + 18, 146), P(C, 122)));
                Add(o, acc, Rect(30, 318, 324, 20, 8));
                break;
            case 18: // intelligence
                Add(o, acc, Wisp(C, C - 70, .5f, 0));
                Add(o, Bone, Poly(P(C, C - 6), P(C - 140, C - 40), P(C - 140, C + 110), P(C, C + 140)), Poly(P(C, C - 6), P(C + 140, C - 40), P(C + 140, C + 110), P(C, C + 140)));
                Add(o, Gold, Lines(10, new[] { P(C, C - 6), P(C, C + 140) }));
                Add(o, acc, Lines(5, new[] { P(C - 116, C - 4), P(C - 26, C + 20) }), Lines(5, new[] { P(C - 116, C + 30), P(C - 26, C + 54) }), Lines(5, new[] { P(C + 26, C + 20), P(C + 116, C - 4) }), Lines(5, new[] { P(C + 26, C + 54), P(C + 116, C + 30) }));
                break;
            case 19: // wisdom
                Add(o, acc, Crescent(C - 10, C + 6, 130, 70, 100, 200));
                Add(o, Gold, Star(C + 80, C - 80, 30, 11, 4, 0), Star(C + 110, C + 40, 20, 7, 4, 0), Star(C + 40, C - 10, 16, 6, 4, 0));
                break;
            default: // corruption sigil (fallback)
                Add(o, acc, Ring(C, C, 140, 140, 14, 0), Lines(10, Pentagram(C, C, 126)));
                Add(o, Ink, Circle(C, C, 30));
                break;
        }
    }

    static GraphicsPath Chevron(float cx, float cy, float w, float h)
    {
        return Poly(P(cx - w, cy + h * .6f), P(cx, cy - h * .9f), P(cx + w, cy + h * .6f), P(cx + w, cy + h * 1.4f), P(cx, cy - h * .1f), P(cx - w, cy + h * 1.4f));
    }

    // ---------------------------------------------------------------- building blocks

    static void Add(List<Group> o, Color[] c, params GraphicsPath[] paths)
    {
        var g = new Group { Light = c[0], Base = c[1] };
        g.Paths.AddRange(paths);
        o.Add(g);
    }

    static void AddA(List<Group> o, Color[] c, int alpha, params GraphicsPath[] paths)
    {
        var g = new Group { Light = Color.FromArgb(alpha, c[0]), Base = Color.FromArgb(alpha, c[1]), Glow = false, Outline = 4f };
        g.Paths.AddRange(paths);
        o.Add(g);
    }

    static PointF P(float x, float y) { return new PointF(x, y); }
    static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Rect(float x, float y, float w, float h, float r) { return RoundRect(x, y, w, h, r); }

    static GraphicsPath Stroke(float w, params PointF[] pts)
    {
        var p = new GraphicsPath();
        if (pts.Length == 2) p.AddLine(pts[0], pts[1]); else p.AddCurve(pts, .4f);
        using (var pen = new Pen(Color.Black, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) p.Widen(pen);
        return p;
    }

    static GraphicsPath Circle(float cx, float cy, float r) { var p = new GraphicsPath(); p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r); return p; }

    static GraphicsPath Ellipse(float cx, float cy, float rx, float ry, float deg)
    {
        var p = new GraphicsPath();
        p.AddEllipse(cx - rx, cy - ry, 2 * rx, 2 * ry);
        return Rotated(p, cx, cy, deg);
    }

    static GraphicsPath Ring(float cx, float cy, float rx, float ry, float thick, float deg)
    {
        var p = new GraphicsPath(FillMode.Alternate);
        p.AddEllipse(cx - rx, cy - ry, 2 * rx, 2 * ry);
        p.AddEllipse(cx - rx + thick, cy - ry + thick, 2 * (rx - thick), 2 * (ry - thick));
        return Rotated(p, cx, cy, deg);
    }

    static GraphicsPath Rotated(GraphicsPath p, float cx, float cy, float deg)
    {
        if (deg == 0) return p;
        using (var m = new Matrix()) { m.RotateAt(deg, new PointF(cx, cy)); p.Transform(m); }
        return p;
    }

    static GraphicsPath Arc(float cx, float cy, float r, float w, float start, float sweep)
    {
        var p = new GraphicsPath();
        p.AddArc(cx - r, cy - r, 2 * r, 2 * r, start, sweep);
        using (var pen = new Pen(Color.Black, w) { StartCap = LineCap.Round, EndCap = LineCap.Round }) p.Widen(pen);
        return p;
    }

    static GraphicsPath Crescent(float cx, float cy, float r, float thick, float start, float sweep)
    {
        var p = new GraphicsPath();
        double mid = (start + sweep / 2) * Math.PI / 180;
        float ox = (float)(Math.Cos(mid) * thick), oy = (float)(Math.Sin(mid) * thick);
        p.AddArc(cx - r, cy - r, 2 * r, 2 * r, start, sweep);
        p.AddArc(cx - ox - r, cy - oy - r, 2 * r, 2 * r, start + sweep, -sweep);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Poly(params PointF[] pts) { var p = new GraphicsPath(); p.AddPolygon(pts); return p; }

    static GraphicsPath Star(float cx, float cy, float ro, float ri, int n, float rot)
    {
        var pts = new PointF[n * 2];
        for (int k = 0; k < n * 2; k++)
        {
            double a = (rot - 90) * Math.PI / 180 + k * Math.PI / n;
            float r = k % 2 == 0 ? ro : ri;
            pts[k] = P(cx + (float)Math.Cos(a) * r, cy + (float)Math.Sin(a) * r);
        }
        return Poly(pts);
    }

    static GraphicsPath Drop(float cx, float cy, float r)
    {
        var p = new GraphicsPath();
        var top = P(cx, cy - 2.3f * r);
        p.AddBezier(top, P(cx + .25f * r, cy - 1.5f * r), P(cx + r, cy - .9f * r), P(cx + r, cy));
        p.AddArc(cx - r, cy - r, 2 * r, 2 * r, 0, 180);
        p.AddBezier(P(cx - r, cy), P(cx - r, cy - .9f * r), P(cx - .25f * r, cy - 1.5f * r), top);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Heart(float cx, float cy, float s)
    {
        var p = new GraphicsPath();
        var bottom = P(cx, cy + s);
        p.AddBezier(bottom, P(cx - 1.3f * s, cy + .1f * s), P(cx - 1.1f * s, cy - 1.1f * s), P(cx, cy - .5f * s));
        p.AddBezier(P(cx, cy - .5f * s), P(cx + 1.1f * s, cy - 1.1f * s), P(cx + 1.3f * s, cy + .1f * s), bottom);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Shield(float cx, float cy, float w, float h)
    {
        var p = new GraphicsPath(FillMode.Alternate);
        float l = cx - w / 2, r = cx + w / 2, t = cy - h / 2;
        p.AddLine(l, t + 16, cx, t);
        p.AddLine(cx, t, r, t + 16);
        p.AddBezier(P(r, t + 16), P(r, cy + h * .15f), P(cx + w * .3f, cy + h * .38f), P(cx, cy + h / 2));
        p.AddBezier(P(cx, cy + h / 2), P(cx - w * .3f, cy + h * .38f), P(l, cy + h * .15f), P(l, t + 16));
        p.CloseFigure();
        return p;
    }

    static GraphicsPath WithHole(GraphicsPath p, float cx, float cy, float r)
    {
        p.FillMode = FillMode.Alternate;
        p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
        return p;
    }

    static GraphicsPath WithCross(GraphicsPath p, float cx, float cy)
    {
        p.FillMode = FillMode.Alternate;
        p.AddRectangle(new RectangleF(cx - 8, cy - 34, 16, 70));
        p.AddRectangle(new RectangleF(cx - 28, cy - 16, 20, 14));
        p.AddRectangle(new RectangleF(cx + 8, cy - 16, 20, 14));
        return p;
    }

    static GraphicsPath WithCrack(GraphicsPath p)
    {
        var b = p.GetBounds();
        float cx = b.X + b.Width / 2;
        p.FillMode = FillMode.Alternate;
        p.AddPolygon(new[] { P(cx - 6, b.Top + 6), P(cx + 14, b.Top + b.Height * .3f), P(cx - 10, b.Top + b.Height * .52f),
            P(cx + 12, b.Top + b.Height * .78f), P(cx + 2, b.Top + b.Height * .8f), P(cx - 20, b.Top + b.Height * .52f),
            P(cx + 2, b.Top + b.Height * .3f), P(cx - 16, b.Top + 6) });
        return p;
    }

    static GraphicsPath Tomb(float cx, float cy, float w, float h)
    {
        var p = new GraphicsPath();
        float l = cx - w / 2, t = cy - h / 2;
        p.AddArc(l, t, w, w * .8f, 180, 180);
        p.AddLine(l + w, t + w * .4f, l + w, t + h);
        p.AddLine(l + w, t + h, l, t + h);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Rock(float cx, float cy, float r)
    {
        return Poly(P(cx - r, cy + r * .4f), P(cx - r * .5f, cy - r * .8f), P(cx + r * .6f, cy - r * .6f), P(cx + r, cy + r * .3f), P(cx + r * .2f, cy + r * .8f));
    }

    static GraphicsPath Shard(float cx, float cy, float r) { return Poly(P(cx, cy - r), P(cx + r * .5f, cy + r * .2f), P(cx - r * .1f, cy + r), P(cx - r * .55f, cy)); }

    static GraphicsPath Rift(float cx, float top, float bottom, float w)
    {
        float h = bottom - top;
        return Poly(P(cx, top), P(cx + w * .22f, top + h * .2f), P(cx + w * .5f, top + h * .38f), P(cx + w * .28f, top + h * .55f),
            P(cx + w * .42f, top + h * .74f), P(cx + w * .05f, bottom), P(cx - w * .3f, top + h * .78f), P(cx - w * .18f, top + h * .6f),
            P(cx - w * .5f, top + h * .42f), P(cx - w * .2f, top + h * .22f));
    }

    static GraphicsPath Diamond(PointF tip, PointF back, float w)
    {
        float dx = tip.X - back.X, dy = tip.Y - back.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
        float nx = -dy / len * w / 2, ny = dx / len * w / 2;
        var mid = P(back.X + dx * .38f, back.Y + dy * .38f);
        return Poly(tip, P(mid.X + nx, mid.Y + ny), back, P(mid.X - nx, mid.Y - ny));
    }

    // Blade body only (used for ghost echoes); Sword adds the hilt.
    static GraphicsPath Blade(PointF tip, PointF butt, float w)
    {
        float dx = tip.X - butt.X, dy = tip.Y - butt.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
        float ux = dx / len, uy = dy / len, nx = -uy, ny = ux;
        var shoulder = P(butt.X + ux * len * .82f, butt.Y + uy * len * .82f);
        return Poly(tip, P(shoulder.X + nx * w / 2, shoulder.Y + ny * w / 2), P(butt.X + nx * w / 2, butt.Y + ny * w / 2),
            P(butt.X - nx * w / 2, butt.Y - ny * w / 2), P(shoulder.X - nx * w / 2, shoulder.Y - ny * w / 2));
    }

    static void Sword(List<Group> o, PointF tip, PointF butt, float w, bool dagger = false, bool flip = false)
    {
        float dx = tip.X - butt.X, dy = tip.Y - butt.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
        float ux = dx / len, uy = dy / len, nx = -uy, ny = ux;
        float grip = len * (dagger ? .34f : .28f), guard = w * (dagger ? 1.15f : 1.4f);
        var end = P(butt.X - ux * grip, butt.Y - uy * grip);
        Add(o, Steel, Blade(tip, butt, w));
        Add(o, Steel, Stroke(4, P(butt.X + ux * 6, butt.Y + uy * 6), P(butt.X + ux * len * .8f, butt.Y + uy * len * .8f)));
        o[o.Count - 1].Light = Color.FromArgb(150, 90, 96, 120); o[o.Count - 1].Base = o[o.Count - 1].Light; o[o.Count - 1].Glow = false; o[o.Count - 1].Outline = 0.1f;
        Add(o, Gold, Stroke(w * .42f, P(butt.X + nx * guard, butt.Y + ny * guard), P(butt.X - nx * guard, butt.Y - ny * guard)),
            Stroke(w * .36f, butt, end), Circle(end.X, end.Y, w * .32f));
    }

    static GraphicsPath AxeHead(float cx, float cy, float s)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(cx - 30 * s, cy - 40 * s), P(cx + 10 * s, cy - 90 * s), P(cx + 90 * s, cy - 60 * s), P(cx + 100 * s, cy + 10 * s));
        p.AddBezier(P(cx + 100 * s, cy + 10 * s), P(cx + 60 * s, cy - 6 * s), P(cx + 30 * s, cy + 20 * s), P(cx + 10 * s, cy + 50 * s));
        p.AddLine(P(cx + 10 * s, cy + 50 * s), P(cx - 30 * s, cy - 40 * s));
        p.CloseFigure();
        return p;
    }

    static GraphicsPath ScytheBlade(float x, float y)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(x, y), P(x - 40, y - 52), P(x - 150, y - 46), P(x - 196, y + 46));
        p.AddBezier(P(x - 196, y + 46), P(x - 140, y + 2), P(x - 60, y + 4), P(x + 8, y + 34));
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Wave(float cx, float cy, float s)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(cx - 150 * s, cy + 100 * s), P(cx - 130 * s, cy - 30 * s), P(cx - 40 * s, cy - 140 * s), P(cx + 70 * s, cy - 110 * s));
        p.AddBezier(P(cx + 70 * s, cy - 110 * s), P(cx + 150 * s, cy - 90 * s), P(cx + 150 * s, cy - 10 * s), P(cx + 90 * s, cy - 10 * s));
        p.AddBezier(P(cx + 90 * s, cy - 10 * s), P(cx + 50 * s, cy - 10 * s), P(cx + 40 * s, cy - 60 * s), P(cx + 80 * s, cy - 70 * s));
        p.AddBezier(P(cx + 80 * s, cy - 70 * s), P(cx + 10 * s, cy - 80 * s), P(cx - 40 * s, cy + 10 * s), P(cx - 10 * s, cy + 100 * s));
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Wave3(float cx, float cy, float phase, float w)
    {
        var pts = new PointF[13];
        for (int k = 0; k < pts.Length; k++)
        {
            float t = k / 12f;
            pts[k] = P(60 + t * 264, cy + (float)Math.Sin(t * Math.PI * 3 + phase) * 80);
        }
        return Stroke(w, pts);
    }

    static GraphicsPath Hex(float cx, float cy, float r, bool up)
    {
        var p = new GraphicsPath();
        double a0 = up ? -Math.PI / 2 : Math.PI / 2;
        var pts = new PointF[4];
        for (int k = 0; k < 3; k++) pts[k] = P(cx + (float)Math.Cos(a0 + k * 2 * Math.PI / 3) * r, cy + (float)Math.Sin(a0 + k * 2 * Math.PI / 3) * r);
        pts[3] = pts[0];
        return Polyline(pts);
    }


    static GraphicsPath Lines(float w, PointF[] pts)
    {
        var p = new GraphicsPath();
        p.AddLines(pts);
        using (var pen = new Pen(Color.Black, w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) p.Widen(pen);
        return p;
    }

    static GraphicsPath Polyline(PointF[] pts) { var p = new GraphicsPath(); p.AddLines(pts); return p; }

    static PointF[] Tri(float cx, float cy, float r)
    {
        var pts = new PointF[4];
        for (int k = 0; k < 3; k++) pts[k] = P(cx + (float)Math.Cos(-Math.PI / 2 + k * 2 * Math.PI / 3) * r, cy + (float)Math.Sin(-Math.PI / 2 + k * 2 * Math.PI / 3) * r);
        pts[3] = pts[0];
        return pts;
    }

    static PointF[] Pentagram(float cx, float cy, float r, float squash = 1f)
    {
        var pts = new PointF[6];
        for (int k = 0; k < 6; k++)
        {
            double a = -Math.PI / 2 + k * 4 * Math.PI / 5;
            pts[k] = P(cx + (float)Math.Cos(a) * r, cy + (float)Math.Sin(a) * r * squash);
        }
        return pts;
    }

    static GraphicsPath Stroke(float w, GraphicsPath shape)
    {
        using (var pen = new Pen(Color.Black, w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) shape.Widen(pen);
        return shape;
    }

    static GraphicsPath Shards(float cx, float cy, float r0, float r1, int n, int seed)
    {
        var p = new GraphicsPath();
        var rnd = new Random(seed);
        for (int k = 0; k < n; k++)
        {
            double a = k * 2 * Math.PI / n + rnd.NextDouble() * .3;
            float r = r0 + (float)rnd.NextDouble() * (r1 - r0), s = 16 + (float)rnd.NextDouble() * 14;
            float x = cx + (float)Math.Cos(a) * r, y = cy + (float)Math.Sin(a) * r;
            float ux = (float)Math.Cos(a), uy = (float)Math.Sin(a);
            p.AddPolygon(new[] { P(x + ux * s * 1.6f, y + uy * s * 1.6f), P(x - uy * s * .6f, y + ux * s * .6f), P(x - ux * s, y - uy * s), P(x + uy * s * .7f, y - ux * s * .7f) });
        }
        return p;
    }

    static GraphicsPath Inward(float cx, float cy, float r0, float r1, int n)
    {
        var p = new GraphicsPath();
        for (int k = 0; k < n; k++)
        {
            double a = k * 2 * Math.PI / n;
            float ux = (float)Math.Cos(a), uy = (float)Math.Sin(a);
            p.AddPolygon(new[] { P(cx + ux * r1, cy + uy * r1), P(cx + ux * r0 - uy * 22, cy + uy * r0 + ux * 22), P(cx + ux * r0 + uy * 22, cy + uy * r0 - ux * 22) });
        }
        return p;
    }

    static GraphicsPath Eye(float cx, float cy, float w, float h)
    {
        var p = new GraphicsPath(FillMode.Alternate);
        p.AddBezier(P(cx - w, cy), P(cx - w * .4f, cy - h * 1.3f), P(cx + w * .4f, cy - h * 1.3f), P(cx + w, cy));
        p.AddBezier(P(cx + w, cy), P(cx + w * .4f, cy + h * 1.3f), P(cx - w * .4f, cy + h * 1.3f), P(cx - w, cy));
        p.CloseFigure();
        p.AddEllipse(cx - h * .75f, cy - h * .75f, h * 1.5f, h * 1.5f);
        return p;
    }

    static GraphicsPath Slit(float cx, float cy, float w, float h) { return Poly(P(cx, cy - h), P(cx + w, cy), P(cx, cy + h), P(cx - w, cy)); }

    static GraphicsPath Skull(float cx, float cy, float s, bool open)
    {
        var p = new GraphicsPath(FillMode.Alternate);
        p.AddArc(cx - s, cy - s * 1.05f, 2 * s, 2 * s, 150, 240);
        p.AddLine(cx + .87f * s, cy + .45f * s, cx + .55f * s, cy + .8f * s);
        p.AddLine(cx + .55f * s, cy + .8f * s, cx + .55f * s, cy + (open ? 1.5f : 1.15f) * s);
        p.AddLine(cx + .55f * s, cy + (open ? 1.5f : 1.15f) * s, cx - .55f * s, cy + (open ? 1.5f : 1.15f) * s);
        p.AddLine(cx - .55f * s, cy + (open ? 1.5f : 1.15f) * s, cx - .55f * s, cy + .8f * s);
        p.CloseFigure();
        p.AddEllipse(cx - .72f * s, cy - .12f * s, .52f * s, .55f * s);
        p.AddEllipse(cx + .2f * s, cy - .12f * s, .52f * s, .55f * s);
        p.AddPolygon(new[] { P(cx, cy + .45f * s), P(cx + .13f * s, cy + .68f * s), P(cx - .13f * s, cy + .68f * s) });
        if (open) p.AddEllipse(cx - .3f * s, cy + .82f * s, .6f * s, .58f * s);
        else for (int k = -1; k <= 1; k++) p.AddRectangle(new RectangleF(cx + k * .22f * s - .04f * s, cy + .86f * s, .08f * s, .22f * s));
        return p;
    }

    static GraphicsPath Hood(float cx, float cy)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(cx, cy - 140), P(cx + 90, cy - 130), P(cx + 110, cy - 20), P(cx + 96, cy + 60));
        p.AddBezier(P(cx + 96, cy + 60), P(cx + 150, cy + 90), P(cx + 160, cy + 140), P(cx + 160, cy + 150));
        p.AddLine(P(cx + 160, cy + 150), P(cx - 160, cy + 150));
        p.AddBezier(P(cx - 160, cy + 150), P(cx - 160, cy + 140), P(cx - 150, cy + 90), P(cx - 96, cy + 60));
        p.AddBezier(P(cx - 96, cy + 60), P(cx - 110, cy - 20), P(cx - 90, cy - 130), P(cx, cy - 140));
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Wisp(float cx, float cy, float s, float deg)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(cx, cy - 150 * s), P(cx + 40 * s, cy - 90 * s), P(cx + 100 * s, cy - 30 * s), P(cx + 80 * s, cy + 40 * s));
        p.AddBezier(P(cx + 80 * s, cy + 40 * s), P(cx + 60 * s, cy + 110 * s), P(cx - 60 * s, cy + 110 * s), P(cx - 80 * s, cy + 40 * s));
        p.AddBezier(P(cx - 80 * s, cy + 40 * s), P(cx - 96 * s, cy - 20 * s), P(cx - 20 * s, cy - 40 * s), P(cx, cy - 150 * s));
        p.CloseFigure();
        return Rotated(p, cx, cy, deg);
    }

    static GraphicsPath Leaf(float cx, float cy, float s, float deg)
    {
        var p = new GraphicsPath();
        p.AddBezier(P(cx, cy - s), P(cx + s * .8f, cy - s * .4f), P(cx + s * .7f, cy + s * .6f), P(cx, cy + s));
        p.AddBezier(P(cx, cy + s), P(cx - s * .7f, cy + s * .6f), P(cx - s * .8f, cy - s * .4f), P(cx, cy - s));
        p.CloseFigure();
        return Rotated(p, cx, cy, deg);
    }

    static GraphicsPath Wing(float x, float y, int side)
    {
        var p = new GraphicsPath();
        for (int k = 0; k < 5; k++)
        {
            float len = 150 - k * 18, deg = side * (-50 + k * 22);
            var f = new GraphicsPath();
            f.AddEllipse(x + side * (20 + k * 6) - len / 2 + side * len / 2, y - 20 - 14, len, 28);
            p.AddPath(Rotated(f, x, y, deg), false);
        }
        return p;
    }

    static GraphicsPath Jaw(float cx, float cy, bool upper) { return TeethOnly(cx, cy, upper, new GraphicsPath()); }

    static GraphicsPath TeethOnly(float cx, float cy, bool upper, GraphicsPath band)
    {
        // The arc band plus teeth; remove the arc's filled interior by using only the widened band and teeth.
        var p = new GraphicsPath(FillMode.Winding);
        var arc = new GraphicsPath();
        arc.AddArc(cx - 120, cy - 70, 240, 140, upper ? 180 : 0, 180);
        using (var pen = new Pen(Color.Black, 26)) arc.Widen(pen);
        p.AddPath(arc, false);
        float dir = upper ? -1 : 1;
        for (int k = 0; k < 6; k++)
        {
            float x0 = cx - 104 + k * 36;
            float edge = cy + dir * (float)(70 * Math.Sqrt(Math.Max(0, 1 - Math.Pow((x0 + 15 - cx) / 120.0, 2))));
            p.AddPolygon(new[] { P(x0, edge), P(x0 + 30, edge), P(x0 + 15, edge - dir * 50) });
        }
        band.Dispose();
        return p;
    }

    static GraphicsPath BoneShape(PointF a, PointF b, float w)
    {
        var p = new GraphicsPath(FillMode.Winding);
        p.AddPath(Stroke(w, a, b), false);
        float dx = b.X - a.X, dy = b.Y - a.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
        float nx = -dy / len * w * .55f, ny = dx / len * w * .55f;
        p.AddEllipse(a.X + nx - w * .62f, a.Y + ny - w * .62f, w * 1.24f, w * 1.24f);
        p.AddEllipse(a.X - nx - w * .62f, a.Y - ny - w * .62f, w * 1.24f, w * 1.24f);
        p.AddEllipse(b.X + nx - w * .62f, b.Y + ny - w * .62f, w * 1.24f, w * 1.24f);
        p.AddEllipse(b.X - nx - w * .62f, b.Y - ny - w * .62f, w * 1.24f, w * 1.24f);
        return p;
    }

    static void Chain(List<Group> o, PointF a, PointF b, int links)
    {
        float dx = (b.X - a.X) / links, dy = (b.Y - a.Y) / links;
        double deg = Math.Atan2(dy, dx) * 180 / Math.PI;
        for (int k = 0; k < links; k++)
        {
            float x = a.X + dx * (k + .5f), y = a.Y + dy * (k + .5f);
            var link = new GraphicsPath(FillMode.Alternate);
            link.AddPath(RoundRect(x - 34, y - 18, 68, 36, 18), false);
            link.AddPath(RoundRect(x - 22, y - 7, 44, 14, 7), false);
            Add(o, Steel, Rotated(link, x, y, (float)deg + (k % 2 == 0 ? 0 : 0)));
            if (k % 2 == 1) o[o.Count - 1].Light = Color.FromArgb(255, 205, 210, 230);
        }
    }
}
