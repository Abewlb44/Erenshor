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
        private static readonly Dictionary<(int Basis, int Tier, int Family, int Entry, bool Boss, int Style, int PowerTier), Sprite> gearIcons =
            new Dictionary<(int, int, int, int, bool, int, int), Sprite>();
        private static readonly int[] RowsFromTop = { 0, 320, 630, 931, 1247 };
        // Split at the transparent gutters so the bow tips and the long coat stay inside their icons.
        private static readonly int[,] Columns =
        {
            { 0, 315, 615, 937, 1261 },
            { 0, 315, 617, 945, 1261 },
            { 0, 315, 630, 937, 1261 },
            { 0, 315, 616, 937, 1261 }
        };

        internal static Sprite Gear(KrakengardRelicProfile profile, int powerTier = 0, int paintedStyle = -1)
        {
            if (profile.Basis < 0 || profile.Basis > 15) return null;
            int style = paintedStyle >= 0 ? paintedStyle : profile.ArtStyle;
            if (sprites[style] == null) sprites[style] = Load(style);
            var source = sprites[style][profile.Basis];
            if (source == null) return null;
            if (powerTier == 0) powerTier = profile.Tier;
            var key = (profile.Basis, profile.Tier, profile.Family, profile.Entry, profile.Boss, style, powerTier);
            if (!gearIcons.TryGetValue(key, out var icon))
                gearIcons[key] = icon = RenderItem(source, profile, powerTier);
            return icon;
        }

        private static Sprite RenderItem(Sprite source, KrakengardRelicProfile profile, int powerTier)
        {
            const int size = 96;
            const float picture = 90f;
            int design = profile.Family * 31 + profile.Tier * 17 + profile.Entry * 11 + profile.Basis * 7;
            var enamel = profile.Accent;
            var metal = Color.Lerp(enamel, new Color(.91f, .75f, .50f), profile.Boss ? .48f : .22f);
            float tintWeight = .12f + .012f * profile.Tier + .007f * (profile.Entry % 7);
            var pixels = new Color32[size * size];
            var art = source.rect;
            float scale = picture / Mathf.Max(art.width, art.height);
            float widthScale = scale * (.91f + (design % 5) * .0225f);
            float pictureWidth = art.width * widthScale, pictureHeight = art.height * scale;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float px = x + .5f - size * .5f, py = y + .5f - size * .5f;
                if (Mathf.Abs(px) >= pictureWidth / 2f || Mathf.Abs(py) >= pictureHeight / 2f) continue;
                float u = (art.center.x + (profile.Reverse ? -px : px) / widthScale) / source.texture.width;
                float v = (art.center.y + py / scale) / source.texture.height;
                var paint = source.texture.GetPixelBilinear(u, v);
                if (paint.a <= .01f) continue;
                // Tint the object's materials and preserve the original silhouette and highlights.
                Color.RGBToHSV(paint, out _, out float saturation, out float value);
                var material = (saturation >= .25f ? enamel : metal) * (.44f + value * .65f);
                var pixel = Color.Lerp(paint, material, tintWeight * (1f - .65f * value));
                pixel.a = paint.a;
                pixels[y * size + x] = pixel;
            }
            int motif = (profile.IslandTomb ? 2 : profile.Bonepits ? 4 : 0) + design % 2;
            AddMakerInlay(pixels, design, motif, metal, enamel, profile.Boss, powerTier > profile.Tier);
            return MakeIcon(pixels, $"{source.name} T{profile.Tier} F{profile.Family} E{profile.Entry} G{profile.Basis} P{powerTier}");
        }

        private static readonly Dictionary<(Sprite Source, int Tier, int Family, int Entry, int Basis, bool Boss, int Dungeon, int PowerTier), Sprite>
            vanillaIcons = new Dictionary<(Sprite, int, int, int, int, bool, int, int), Sprite>();

        // A vanilla item icon recoloured in the dungeon's palette, with the maker's inlay, for tiers without painted art.
        internal static Sprite Vanilla(Sprite source, KrakengardRelicProfile profile, int powerTier)
        {
            if (source == null) return null;
            if (powerTier == 0) powerTier = profile.Tier;
            int dungeon = profile.IslandTomb ? 1 : profile.Bonepits ? 2 : 0;
            var key = (source, profile.Tier, profile.Family, profile.Entry, profile.Basis, profile.Boss, dungeon, powerTier);
            if (vanillaIcons.TryGetValue(key, out var cached) && cached != null) return cached;
            var pixels = ReadSprite(source);
            if (pixels == null) return null;
            int design = profile.Family * 31 + profile.Tier * 17 + profile.Entry * 11 + profile.Basis * 7;
            var enamel = profile.Accent;
            var metal = Color.Lerp(enamel, new Color(.91f, .75f, .50f), profile.Boss ? .48f : .22f);
            float tintWeight = .22f + .015f * profile.Tier;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color paint = pixels[i];
                if (paint.a <= .01f) continue;
                Color.RGBToHSV(paint, out _, out float saturation, out float value);
                var material = (saturation >= .25f ? enamel : metal) * (.44f + value * .65f);
                var pixel = Color.Lerp(paint, material, tintWeight * (1f - .5f * value));
                pixel.a = paint.a;
                pixels[i] = pixel;
            }
            AddMakerInlay(pixels, design, dungeon * 2 + design % 2, metal, enamel, profile.Boss, powerTier > profile.Tier);
            return vanillaIcons[key] = MakeIcon(pixels, $"{source.name} T{profile.Tier} F{profile.Family} G{profile.Basis} D{dungeon} P{powerTier}");
        }

        // Vanilla sprites are not CPU-readable, so copy them through a render texture.
        private static readonly Dictionary<string, Sprite> fusedIcons = new Dictionary<string, Sprite>(System.StringComparer.Ordinal);

        // Its light and shade in two colours, with a little of its own left.
        private static Color Dye(Color paint, Color dark, Color light, float own)
        {
            float shade = Mathf.Min(1f, (paint.r * .35f + paint.g * .5f + paint.b * .15f) * 1.34f);
            var made = shade < .55f ? dark * (shade / .55f) : Color.Lerp(dark, light, (shade - .55f) / .45f);
            made = Color.Lerp(made, paint, own);
            made.a = paint.a;
            return made;
        }

        internal static Sprite Tinted(string key, Sprite source, Color dark, Color light, float own)
        {
            if (source == null) return null;
            if (fusedIcons.TryGetValue(key, out var cached) && cached != null) return cached;
            var pixels = ReadSprite(source);
            if (pixels == null) return null;
            for (int i = 0; i < pixels.Length; i++) { Color paint = pixels[i]; if (paint.a > .01f) pixels[i] = Dye(paint, dark, light, own); }
            return fusedIcons[key] = MakeIcon(pixels, key);
        }

        // The icon of a piece with a boss's mark: in the boss's colours, with a bright line of light around it.
        internal static Sprite Marked(string key, Sprite source, Color dark, Color light)
        {
            if (source == null) return null;
            if (fusedIcons.TryGetValue(key, out var cached) && cached != null) return cached;
            var pixels = ReadSprite(source);
            const int size = 96, reach = 4;
            if (pixels == null || pixels.Length != size * size) return null;
            var made = new Color32[pixels.Length];
            var glow = light; glow.a = 1f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Color paint = pixels[y * size + x];
                float near = 0f;
                for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int tx = x + dx, ty = y + dy;
                    if (tx < 0 || ty < 0 || tx >= size || ty >= size) continue;
                    float far = Mathf.Sqrt(dx * dx + dy * dy);
                    if (far <= reach) near = Mathf.Max(near, pixels[ty * size + tx].a / 255f * Mathf.Clamp01((reach + 1f - far) / 3f));
                }
                var own = paint.a > .01f ? Dye(paint, dark, light, .1f) : glow;
                float solid = paint.a;
                var pixel = Color.Lerp(glow, own, solid);
                pixel.a = Mathf.Max(solid, near);
                made[y * size + x] = pixel;
            }
            return fusedIcons[key] = MakeIcon(made, key);
        }

        // A vanilla item icon recoloured toward its dungeon's colour, with a second vanilla icon (a gem, skull or
        // trinket) set into its lower corner as a charm, so every dungeon tier gets a picture of its own.
        // The piece's own colour goes on its coloured parts and tints the dungeon's colour on its metal.
        internal static Sprite Fused(string key, Sprite source, Sprite charm, Color dungeon, Color piece, bool charmLeft,
            KrakengardRelicProfile profile, int powerTier, (Color Dark, Color Light)? set = null)
        {
            if (source == null) return null;
            if (fusedIcons.TryGetValue(key, out var cached) && cached != null) return cached;
            if (powerTier == 0) powerTier = profile.Tier;
            var pixels = ReadSprite(source);
            if (pixels == null) return null;
            const int size = 96;
            var enamel = piece;
            var metal = Color.Lerp(Color.Lerp(dungeon, piece, .55f), new Color(.91f, .75f, .50f), profile.Boss ? .25f : .12f);
            float tintWeight = .52f + .012f * profile.Tier;
            for (int i = 0; i < pixels.Length; i++)
            {
                Color paint = pixels[i];
                if (paint.a <= .01f) continue;
                if (set.HasValue) { pixels[i] = Dye(paint, set.Value.Dark, set.Value.Light, .14f); continue; }
                Color.RGBToHSV(paint, out _, out float saturation, out float value);
                var material = (saturation >= .25f ? enamel : metal) * (.44f + value * .65f);
                var pixel = Color.Lerp(paint, material, tintWeight * (1f - .45f * value));
                pixel.a = paint.a;
                pixels[i] = pixel;
            }
            var gem = charm != null ? ReadSprite(charm) : null;
            if (gem != null)
            {
                // Shrink the charm to 40% and set it in the lower right, or lower left, with a dark rim so it reads on any icon.
                const int charmSize = 38, bottom = 3;
                int left = charmLeft ? 3 : size - charmSize - 3;
                var placed = new Color[charmSize * charmSize];
                for (int y = 0; y < charmSize; y++)
                for (int x = 0; x < charmSize; x++)
                    placed[y * charmSize + x] = gem[(y * size / charmSize) * size + x * size / charmSize];
                for (int y = -2; y < charmSize + 2; y++)
                for (int x = -2; x < charmSize + 2; x++)
                {
                    int tx = left + x, ty = bottom + y;
                    if (tx < 0 || ty < 0 || tx >= size || ty >= size) continue;
                    float rim = 0f;
                    for (int oy = -2; oy <= 2; oy++)
                    for (int ox = -2; ox <= 2; ox++)
                    {
                        int sx = x + ox, sy = y + oy;
                        if (sx >= 0 && sy >= 0 && sx < charmSize && sy < charmSize) rim = Mathf.Max(rim, placed[sy * charmSize + sx].a);
                    }
                    Color under = pixels[ty * size + tx];
                    Color shaded = Color.Lerp(under, new Color(.05f, .04f, .06f, 1f), rim * .8f);
                    shaded.a = Mathf.Max(under.a, rim);
                    if (x >= 0 && y >= 0 && x < charmSize && y < charmSize)
                    {
                        Color top = placed[y * charmSize + x];
                        shaded = Color.Lerp(shaded, top, top.a);
                        shaded.a = Mathf.Max(shaded.a, top.a);
                    }
                    pixels[ty * size + tx] = shaded;
                }
            }
            if (powerTier > profile.Tier)
                AddMakerInlay(pixels, profile.Family * 31 + profile.Tier * 17, 1, metal, enamel, profile.Boss, true);
            return fusedIcons[key] = MakeIcon(pixels, key);
        }

        internal static Color32[] ReadSprite(Sprite source)
        {
            const int size = 96;
            var render = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var art = source.rect;
                if (source.packed)
                {
                    var coordinates = source.uv;
                    Vector2 min = coordinates[0], max = coordinates[0];
                    foreach (var uv in coordinates)
                    {
                        min = Vector2.Min(min, uv);
                        max = Vector2.Max(max, uv);
                    }
                    art = Rect.MinMaxRect(min.x * source.texture.width, min.y * source.texture.height,
                        max.x * source.texture.width, max.y * source.texture.height);
                }
                var scale = new Vector2(art.width / source.texture.width, art.height / source.texture.height);
                var offset = new Vector2(art.x / source.texture.width, art.y / source.texture.height);
                Graphics.Blit(source.texture, render, scale, offset);
                RenderTexture.active = render;
                copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(render);
                Object.Destroy(copy);
            }
        }

        internal static Sprite PromotedNormal(Sprite source, string nativeId, bool tomb, bool bonepits)
        {
            if (source == null) return null;
            const int size = 96;
            var render = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var art = source.rect;
                if (source.packed)
                {
                    var coordinates = source.uv;
                    Vector2 min = coordinates[0], max = coordinates[0];
                    foreach (var uv in coordinates)
                    {
                        min = Vector2.Min(min, uv);
                        max = Vector2.Max(max, uv);
                    }
                    art = Rect.MinMaxRect(min.x * source.texture.width, min.y * source.texture.height,
                        max.x * source.texture.width, max.y * source.texture.height);
                }
                var scale = new Vector2(art.width / source.texture.width, art.height / source.texture.height);
                var offset = new Vector2(art.x / source.texture.width, art.y / source.texture.height);
                Graphics.Blit(source.texture, render, scale, offset);
                RenderTexture.active = render;
                copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                var pixels = copy.GetPixels32();
                int design = 1;
                foreach (char character in nativeId) design = (design * 31 + character) & 0x7fff;
                var inset = new Color32[size * size];
                for (int y = 4; y < size - 4; y++)
                for (int x = 4; x < size - 4; x++)
                    inset[y * size + x] = pixels[((y - 4) * size / (size - 8)) * size
                        + (x - 4) * size / (size - 8)];
                AddMakerInlay(inset, design, tomb ? 2 : bonepits ? 4 : 0,
                    new Color(.86f, .66f, .39f), RareLootBeam.ColorFor(1), false, true);
                return MakeIcon(inset, $"{source.name} {nativeId} promoted T1");
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(render);
                Object.Destroy(copy);
            }
        }

        private static void AddMakerInlay(Color32[] pixels, int design, int motif, Color metal, Color enamel,
            bool boss, bool promoted)
        {
            const int size = 96;
            int centerX = 44 + design % 17 - 8;
            int centerY = 48 + design / 5 % 29 - 14;
            int best = int.MaxValue;
            int anchorX = centerX, anchorY = centerY;
            for (int y = 14; y < 82; y++)
            for (int x = 14; x < 82; x++)
            {
                if (pixels[y * size + x].a < 200) continue;
                int distance = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                if (distance >= best) continue;
                anchorX = x;
                anchorY = y;
                best = distance;
            }
            if (best == int.MaxValue) return;
            int radius = (boss ? 7 : 5) + design % 3;
            Color edge = Color.Lerp(metal, Color.black, .66f);
            Color gem = promoted ? Color.Lerp(enamel, new Color(.98f, .65f, .21f), .55f) : enamel;
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                int ax = Mathf.Abs(x), ay = Mathf.Abs(y);
                int outline = motif switch
                {
                    0 => ax + ay,
                    1 => Mathf.Max(ax, ay) + Mathf.Min(ax, ay) / 2,
                    2 => ax + (y > 0 ? ay / 2 : ay),
                    3 => Mathf.Max(ax + ay / 2, ay),
                    4 => ax + ay / 2,
                    _ => Mathf.Max(ax, ay) + ay / 3
                };
                if (outline > radius) continue;
                int index = (anchorY + y) * size + anchorX + x;
                Color original = pixels[index];
                Color inlay = outline == radius ? edge : outline >= radius - 2 ? metal
                    : Color.Lerp(gem * .6f, gem * 1.35f, (y + radius) / (2f * radius));
                bool cut = ((design >> (ay % 5)) & 1) != 0 && ax == ay / 2;
                if (cut && outline < radius - 2) inlay = Color.Lerp(inlay, metal, .8f);
                pixels[index] = Color.Lerp(original, inlay, original.a > .65f ? .86f : .98f);
            }
        }

        private static Sprite MakeIcon(Color32[] pixels, string name)
        {
            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false);
            var icon = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f));
            icon.name = name;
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
                    float lightest = Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
                    float shadow = Mathf.Clamp01((218f - darkest) / 21f);
                    float pigment = Mathf.Clamp01((lightest - darkest - 17f) / 25f);
                    float coverage = Mathf.Max(shadow, pigment);
                    // Strip the white backdrop and its gray shadow while retaining warm ivory and colored gems.
                    if (coverage <= 0f) { pixels[i] = default; continue; }
                    float matte = 247f * (1f - coverage);
                    pixel.r = (byte)Mathf.Clamp(Mathf.RoundToInt((pixel.r - matte) / coverage), 0, 255);
                    pixel.g = (byte)Mathf.Clamp(Mathf.RoundToInt((pixel.g - matte) / coverage), 0, 255);
                    pixel.b = (byte)Mathf.Clamp(Mathf.RoundToInt((pixel.b - matte) / coverage), 0, 255);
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
