using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AscendantRealms
{
    internal static class KrakengardArt
    {
        private static readonly string[] Sheets =
        {
            "KrakengardRelics.png", "KrakengardReef.png", "KrakengardStorm.png", "KrakengardAbyss.png",
            "IslandTombVigil.png", "IslandTombOssuary.png", "BonepitsDelver.png", "BonepitsSovereign.png"
        };
        private static readonly Sprite[][] sprites = new Sprite[Sheets.Length][];
        private static readonly Dictionary<(int Basis, int Tier, int Family, int Entry, bool Boss, int Style), Sprite> gearIcons =
            new Dictionary<(int, int, int, int, bool, int), Sprite>();
        private static readonly int[] RowsFromTop = { 0, 320, 630, 931, 1247 };
        // Split at the transparent gutters so the bow tips and the long coat stay inside their icons.
        private static readonly int[,] Columns =
        {
            { 0, 315, 615, 937, 1261 },
            { 0, 315, 617, 945, 1261 },
            { 0, 315, 630, 937, 1261 },
            { 0, 315, 616, 937, 1261 }
        };

        internal static Sprite Gear(KrakengardRelicProfile profile)
        {
            if (profile.Basis < 0 || profile.Basis > 15) return null;
            int style = profile.ArtStyle;
            if (sprites[style] == null) sprites[style] = Load(style);
            var source = sprites[style][profile.Basis];
            if (source == null) return null;
            var key = (profile.Basis, profile.Tier, profile.Family, profile.Entry, profile.Boss, style);
            if (!gearIcons.TryGetValue(key, out var icon))
                gearIcons[key] = icon = Frame(source, profile);
            return icon;
        }

        private static Sprite Frame(Sprite source, KrakengardRelicProfile profile)
        {
            const int size = 96;
            const float picture = 78f;
            int tier = profile.Tier;
            bool boss = profile.Boss;
            var trim = (Color)RareLootBeam.ColorFor(tier + (boss ? 1 : 0));
            var enamel = profile.Accent;
            var gold = new Color(1f, .74f, .36f);
            var dark = new Color(.033f, .044f, .060f);
            var pixels = new Color32[size * size];
            var art = source.rect;
            float scale = picture / Mathf.Max(art.width, art.height);
            float pictureWidth = art.width * scale, pictureHeight = art.height * scale;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float px = x + .5f - size * .5f, py = y + .5f - size * .5f;
                float ax = Mathf.Abs(px), ay = Mathf.Abs(py);
                float edge = Mathf.Max(Mathf.Max(ax, ay), (ax + ay) * .59f);
                if (edge > 47f) continue;

                float halo = Mathf.Clamp01(1f - (px * px + py * py) / 2700f);
                Color pixel = Color.Lerp(dark, trim, halo * (.10f + .023f * tier));
                if (ax < pictureWidth / 2f && ay < pictureHeight / 2f)
                {
                    float u = (art.center.x + px / scale) / source.texture.width;
                    float v = (art.center.y + py / scale) / source.texture.height;
                    if (profile.Reverse) u = (2 * art.center.x) / source.texture.width - u;
                    var paint = source.texture.GetPixelBilinear(u, v);
                    float alpha = paint.a;
                    Color.RGBToHSV(paint, out float hue, out float saturation, out float value);
                    // Retain gems and highlights while reworking the body metal or cloth with the maker's enamel.
                    if (saturation > .25f && value < .80f && (profile.Bonepits || hue >= .29f && hue <= .68f))
                        paint = Color.Lerp(paint, enamel * (.5f + value * .6f), .38f);
                    if (tier >= 5)
                    {
                        float du = 1f / (scale * source.texture.width);
                        float dv = 1f / (scale * source.texture.height);
                        float rim = Mathf.Max(source.texture.GetPixelBilinear(u - du, v).a,
                            source.texture.GetPixelBilinear(u, v + dv).a);
                        Color glow = boss && tier >= 8 ? Color.Lerp(trim, gold, .35f) : trim;
                        pixel = Color.Lerp(pixel, glow, rim * (.10f + .035f * (tier - 5)));
                        paint = Color.Lerp(paint, glow, paint.a * paint.grayscale * (.08f + .025f * (tier - 5)));
                    }
                    pixel = Color.Lerp(pixel, paint, alpha);
                }

                if (edge > 44.8f) pixel = Color.Lerp(dark, trim, .48f);
                else if (edge > 42.6f - tier * .13f) pixel = trim;
                else if (tier >= 6 && edge > 40.1f && edge < 41.3f)
                    pixel = Color.Lerp(dark, trim, .45f);

                int marks = (tier + 1) / 2;
                for (int mark = 0; mark < marks; mark++)
                    if (Mathf.Abs(px - (mark - (marks - 1) / 2f) * 7f) + Mathf.Abs(py + 43f) <= 2.8f)
                        pixel = Color.Lerp(trim, Color.white, .45f);
                if (boss && Mathf.Abs(ax - 36f) + Mathf.Abs(ay - 39f) < 5f)
                    pixel = Color.Lerp(gold, Color.white, ay > 39f ? .5f : .10f);
                if (boss && tier >= 8 && Mathf.Abs(px) + Mathf.Abs(py - 43f) < 4.5f)
                    pixel = Color.Lerp(trim, gold, .55f);
                // Each named drop carries its maker's stamped pattern, including repeated slots in a single loot table.
                int stampX = Mathf.FloorToInt((px + 39f) / 2f), stampY = Mathf.FloorToInt((py - 25f) / 2f);
                if (stampX >= 0 && stampX < 4 && stampY >= 0 && stampY < 4)
                    pixel = (profile.Mark & (1 << (stampY * 4 + stampX))) != 0
                        ? Color.Lerp(enamel, Color.white, .35f) : dark;
                pixels[y * size + x] = new Color(pixel.r, pixel.g, pixel.b, 1f);
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false);
            var icon = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f));
            icon.name = $"{source.name} T{tier} F{profile.Family} E{profile.Entry}";
            icon.hideFlags = HideFlags.HideAndDontSave;
            return icon;
        }

        private static Sprite[] Load(int style)
        {
            var result = new Sprite[16];
            var atlas = ReadTexture(Sheets[style]);
            if (atlas == null) return style == 0 ? result : sprites[0] ?? (sprites[0] = Load(0));
            var pixels = atlas.GetPixels32();
            if (style >= 6)
            {
                // Clear the pale matte in these sheets before finding the sprite gutters.
                for (int i = 0; i < pixels.Length; i++)
                {
                    var pixel = pixels[i];
                    float darkest = Mathf.Min(pixel.r, Mathf.Min(pixel.g, pixel.b));
                    float coverage = Mathf.Clamp01((247f - darkest) / 18f);
                    pixel.a = (byte)Mathf.RoundToInt(pixel.a * coverage);
                    pixels[i] = pixel;
                }
                atlas.SetPixels32(pixels);
                atlas.Apply(false);
            }
            int width = atlas.width, height = atlas.height;
            var rows = new int[5];
            rows[4] = height;
            for (int row = 1; row < 4; row++)
                rows[row] = style == 0 ? RowsFromTop[row]
                    : Gutter(height, row, y => CountRow(pixels, width, height - 1 - y));
            for (int row = 0; row < 4; row++)
            {
                int bottom = height - rows[row + 1], top = height - rows[row];
                var columns = new int[5];
                columns[4] = width;
                for (int col = 1; col < 4; col++)
                    columns[col] = style == 0 ? Columns[row, col]
                        : Gutter(width, col, x => CountColumn(pixels, width, x, bottom, top));
                for (int col = 0; col < 4; col++)
                {
                    int index = row * 4 + col;
                    var bounds = Rect.MinMaxRect(columns[col], bottom, columns[col + 1], top);
                    var sprite = Sprite.Create(atlas, bounds, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                    string dungeon = style >= 6 ? "The Bonepits" : style >= 4 ? "Island Tomb" : "Krakengard";
                    sprite.name = $"{dungeon} artwork {style}/{index}";
                    sprite.hideFlags = HideFlags.HideAndDontSave;
                    result[index] = sprite;
                }
            }
            return result;
        }

        private static int Gutter(int size, int quarter, System.Func<int, int> coverage)
        {
            int center = size * quarter / 4, best = center, least = coverage(center);
            for (int distance = 1; distance <= size / 23 && least > 0; distance++)
            {
                foreach (int candidate in new[] { center - distance, center + distance })
                {
                    int count = coverage(candidate);
                    if (count < least) { best = candidate; least = count; }
                }
            }
            return best;
        }

        private static int CountRow(Color32[] pixels, int width, int y)
        {
            int count = 0;
            for (int x = 0; x < width; x++) if (pixels[y * width + x].a > 90) count++;
            return count;
        }

        private static int CountColumn(Color32[] pixels, int width, int x, int bottom, int top)
        {
            int count = 0;
            for (int y = bottom; y < top; y++) if (pixels[y * width + x].a > 90) count++;
            return count;
        }

        private static Texture2D ReadTexture(string file)
        {
            using (var stream = typeof(KrakengardArt).Assembly.GetManifestResourceStream("AscendantRealms." + file))
            {
                if (stream == null) return null;
                using (var bytes = new MemoryStream())
                {
                    stream.CopyTo(bytes);
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        name = "Krakengard loot artwork",
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false))
                    {
                        Object.Destroy(texture);
                        return null;
                    }
                    return texture;
                }
            }
        }
    }

}
