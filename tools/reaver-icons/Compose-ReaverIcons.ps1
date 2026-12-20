<#
Builds the Reaver icons from Erenshor's own icon art. Each icon starts from a painted vanilla spell
background, recoloured to the spell's family, with vanilla weapons, skulls and shields layered on top
(shadow, coloured glow) and a gold frame (spells) or gold ring (Atlas nodes).

Source: the AscendantRealms-icons folder the mod's icon export writes into the game folder.
Output: one PNG per icon in -Output, named for Assemble-ReaverSheets.ps1, plus preview.png.
#>
param(
    [Parameter(Mandatory = $true)][string]$Icons,
    [Parameter(Mandatory = $true)][string]$Output
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class ReaverCompose
{
    public const int Size = 256;

    static float[] Read(Bitmap source)
    {
        var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, 0, 0, Size, Size);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var raw = new byte[Size * Size * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);
        bmp.UnlockBits(data);
        bmp.Dispose();
        var px = new float[raw.Length];
        for (int i = 0; i < raw.Length; i += 4)
        {   // to RGBA floats
            px[i] = raw[i + 2] / 255f; px[i + 1] = raw[i + 1] / 255f; px[i + 2] = raw[i] / 255f; px[i + 3] = raw[i + 3] / 255f;
        }
        return px;
    }

    static Bitmap Write(float[] px)
    {
        var raw = new byte[px.Length];
        for (int i = 0; i < px.Length; i += 4)
        {
            raw[i + 2] = B(px[i]); raw[i + 1] = B(px[i + 1]); raw[i] = B(px[i + 2]); raw[i + 3] = B(px[i + 3]);
        }
        var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        System.Runtime.InteropServices.Marshal.Copy(raw, 0, data.Scan0, raw.Length);
        bmp.UnlockBits(data);
        return bmp;
    }

    static byte B(float v) { return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255))); }

    static void ToHsv(float r, float g, float b, out float h, out float s, out float v)
    {
        float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max; s = max <= 0 ? 0 : d / max; h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }

    static void ToRgb(float h, float s, float v, out float r, out float g, out float b)
    {
        float c = v * s, x = c * (1 - Math.Abs((h / 60f) % 2 - 1)), m = v - c;
        float rr, gg, bb;
        if (h < 60) { rr = c; gg = x; bb = 0; } else if (h < 120) { rr = x; gg = c; bb = 0; }
        else if (h < 180) { rr = 0; gg = c; bb = x; } else if (h < 240) { rr = 0; gg = x; bb = c; }
        else if (h < 300) { rr = x; gg = 0; bb = c; } else { rr = c; gg = 0; bb = x; }
        r = rr + m; g = gg + m; b = bb + m;
    }

    // Pull every hue toward the family hue; strength 0..1. Saturation is lifted a little so greys pick up the colour.
    static void Recolor(float[] px, float hue, float strength, float satFloor)
    {
        if (strength <= 0) return;
        for (int i = 0; i < px.Length; i += 4)
        {
            float h, s, v; ToHsv(px[i], px[i + 1], px[i + 2], out h, out s, out v);
            float delta = ((hue - h + 540) % 360) - 180;
            h = (h + delta * strength + 360) % 360;
            s = Math.Max(s, satFloor * strength);
            float r, g, b; ToRgb(h, s, v, out r, out g, out b);
            px[i] = r; px[i + 1] = g; px[i + 2] = b;
        }
    }

    static void Grade(float[] px, float brightness, float contrast, float vignette)
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = (y * Size + x) * 4;
                float dx = (x - Size / 2f) / (Size / 2f), dy = (y - Size / 2f) / (Size / 2f);
                float shade = 1 - vignette * Math.Min(1, (dx * dx + dy * dy) * .55f);
                for (int c = 0; c < 3; c++)
                    px[i + c] = Math.Max(0, Math.Min(1, ((px[i + c] - .5f) * contrast + .5f) * brightness * shade));
            }
    }

    static float[] Blur(float[] alpha, int radius)
    {
        var tmp = new float[alpha.Length]; var res = new float[alpha.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            var src = pass == 0 ? alpha : res;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float sum = 0; int n = 0;
                    for (int k = -radius; k <= radius; k++) { int xx = x + k; if (xx < 0 || xx >= Size) continue; sum += src[y * Size + xx]; n++; }
                    tmp[y * Size + x] = sum / n;
                }
            var dst = new float[alpha.Length];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float sum = 0; int n = 0;
                    for (int k = -radius; k <= radius; k++) { int yy = y + k; if (yy < 0 || yy >= Size) continue; sum += tmp[yy * Size + x]; n++; }
                    dst[y * Size + x] = sum / n;
                }
            res = dst;
        }
        return res;
    }

    // Draws an overlay (scaled, rotated, moved, optionally mirrored) into its own layer.
    static float[] Place(Bitmap source, float scale, float angle, float dx, float dy, bool mirror)
    {
        using (var layer = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(layer))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(Size / 2f + dx * Size, Size / 2f + dy * Size);
                g.RotateTransform(angle);
                if (mirror) g.ScaleTransform(-1, 1);
                float w = Size * scale;
                g.DrawImage(source, -w / 2, -w / 2, w, w);
            }
            return Read(layer);
        }
    }

    public static void Overlay(float[] baseLayer, Bitmap source, float scale, float angle, float dx, float dy, bool mirror,
        float hue, float hueStrength, Color glow, float glowStrength, float shadow, int echoes, float echoDx, float echoDy, bool screen)
    {
        var layer = Place(source, scale, angle, dx, dy, mirror);
        if (hueStrength > 0) Recolor(layer, hue, hueStrength, .35f);
        if (screen)
        {
            for (int i = 0; i < baseLayer.Length; i += 4)
            {
                float a = layer[i + 3];
                for (int c = 0; c < 3; c++) baseLayer[i + c] = 1 - (1 - baseLayer[i + c]) * (1 - layer[i + c] * a * glowStrength);
            }
            return;
        }
        var alpha = new float[Size * Size];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = layer[i * 4 + 3];
        if (shadow > 0)
        {
            var soft = Blur(alpha, 6);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int sx = x - 5, sy = y - 7; if (sx < 0 || sy < 0) continue;
                    float a = soft[sy * Size + sx] * shadow; int i = (y * Size + x) * 4;
                    for (int c = 0; c < 3; c++) baseLayer[i + c] *= 1 - a;
                }
        }
        if (glowStrength > 0)
        {
            var halo = Blur(alpha, 9);
            for (int i = 0; i < halo.Length; i++)
            {
                float a = Math.Min(1, halo[i] * 1.8f) * glowStrength; int p = i * 4;
                baseLayer[p] = 1 - (1 - baseLayer[p]) * (1 - glow.R / 255f * a);
                baseLayer[p + 1] = 1 - (1 - baseLayer[p + 1]) * (1 - glow.G / 255f * a);
                baseLayer[p + 2] = 1 - (1 - baseLayer[p + 2]) * (1 - glow.B / 255f * a);
            }
        }
        for (int e = echoes; e >= 0; e--)
        {
            float fade = e == 0 ? 1f : .38f / e;
            int ox = (int)(echoDx * e * Size), oy = (int)(echoDy * e * Size);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int sx = x - ox, sy = y - oy; if (sx < 0 || sy < 0 || sx >= Size || sy >= Size) continue;
                    int s = (sy * Size + sx) * 4, i = (y * Size + x) * 4;
                    float a = layer[s + 3] * fade;
                    for (int c = 0; c < 3; c++)
                    {
                        float col = e == 0 ? layer[s + c] : layer[s + c] * .4f + glow.GetComponent(c) * .6f;
                        baseLayer[i + c] = baseLayer[i + c] * (1 - a) + col * a;
                    }
                }
        }
    }

    static float GetComponent(this Color color, int c) { return (c == 0 ? color.R : c == 1 ? color.G : color.B) / 255f; }

    public static float[] Background(Bitmap source, float hue, float strength, float brightness, float contrast)
    {
        var px = Read(source);
        Recolor(px, hue, strength, .3f);
        Grade(px, brightness, contrast, .45f);
        for (int i = 3; i < px.Length; i += 4) px[i] = 1;
        return px;
    }

    // Gold bevelled frame: rounded square for spells, ring for Atlas nodes. Outside the frame is transparent.
    public static Bitmap Frame(float[] px, bool round)
    {
        float half = Size / 2f, radius = Size * .12f, border = Size * .055f;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float fx = x + .5f - half, fy = y + .5f - half, edge;
                if (round) edge = half - (float)Math.Sqrt(fx * fx + fy * fy);
                else
                {
                    float qx = Math.Abs(fx) - (half - radius), qy = Math.Abs(fy) - (half - radius);
                    float outside = (float)Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0));
                    edge = radius - (outside + Math.Min(Math.Max(qx, qy), 0));
                }
                int i = (y * Size + x) * 4;
                if (edge <= 0) { px[i + 3] = 0; continue; }
                float cover = Math.Min(1, edge);
                if (edge < border)
                {
                    // Light from the top left, dark edges at both sides of the band.
                    float t = edge / border, light = .5f - (fx + fy) / (Size * 2f);
                    float band = (float)Math.Sin(t * Math.PI);
                    float shine = .45f + .55f * band * (.6f + .8f * light);
                    px[i] = Math.Min(1, .98f * shine + .06f); px[i + 1] = Math.Min(1, .78f * shine + .03f); px[i + 2] = Math.Min(1, .36f * shine);
                    if (t < .18f || t > .86f) { px[i] *= .45f; px[i + 1] *= .4f; px[i + 2] *= .35f; }
                }
                else if (edge < border + 4)
                {
                    float a = 1 - (edge - border) / 4f;   // inner shadow under the frame
                    for (int c = 0; c < 3; c++) px[i + c] *= 1 - .55f * a;
                }
                px[i + 3] = cover;
            }
        return Write(px);
    }
}
'@

$families = @{
    void = @{ Hue = 276; Glow = [Drawing.Color]::FromArgb(178, 102, 255) }
    shadow = @{ Hue = 218; Glow = [Drawing.Color]::FromArgb(90, 160, 255) }
    blood = @{ Hue = 356; Glow = [Drawing.Color]::FromArgb(255, 60, 60) }
    dread = @{ Hue = 172; Glow = [Drawing.Color]::FromArgb(70, 240, 200) }
    poison = @{ Hue = 110; Glow = [Drawing.Color]::FromArgb(120, 255, 90) }
}

# File, family, background (amount of recolour 0..1), overlays, optional brightness. Overlays: icon, scale, angle, x, y, mirror, recolour, glow, shadow, echoes, screen.
function O($icon, $scale = .8, $angle = 0, $x = 0, $y = 0, [switch]$Mirror, $tint = 0, $glow = .75, $shadow = .7, $echoes = 0, [switch]$Screen) {
    @{ Icon = $icon; Scale = $scale; Angle = $angle; X = $x; Y = $y; Mirror = [bool]$Mirror; Tint = $tint; Glow = $glow; Shadow = $shadow; Echoes = $echoes; Screen = [bool]$Screen }
}
$spells = @(
    ,@('01-void-edge', 'void', 'spell_6014260', .55, @(O 'item_2919526' .95 0 0 .02))
    ,@('02-rift-cleave', 'void', 'spell_13866312', .35, @(O 'item_2277010' 1.05 0 0 0))
    ,@('03-veilstep', 'shadow', 'spell_1133865', .3, @())
    ,@('04-severing-ambush', 'shadow', 'spell_65359656', .5, @((O 'item_29356280' .78 0 -.1 .03), (O 'item_29356280' .78 0 .1 .03 -Mirror)))
    ,@('05-gorge', 'blood', 'spell_53516175', .4, @(O 'item_72779188' .9 0 0 .02))
    ,@('06-crimson-tide', 'blood', 'spell_22519770', .85, @(O 'skill_45445146' 1 0 0 0 -Screen -tint 1 -glow .5), .85)
    ,@('07-call-of-suffering', 'dread', 'spell_5998729', .4, @())
    ,@('08-shared-doom', 'dread', 'spell_46898055', .5, @(O 'item_47715794' .9 0 0 .1 -tint .6 -glow .5))
    ,@('09-hexing-strike', 'void', 'skill_15523758', .8, @(O 'item_36712923' .85 0 0 0))
    ,@('10-unmaking', 'void', 'spell_35843310', .6, @(O 'spell_67599726' .7 0 0 0 -Screen -glow .7))
    ,@('11-null-mantle', 'void', 'spell_15855356', .3, @())
    ,@('12-backlash', 'void', 'spell_17168100', .4, @(O 'item_32649840' .75 0 0 .03 -tint .5))
    ,@('13-weave-of-ruin', 'void', 'spell_6788096', .3, @())
    ,@('14-collapse', 'void', 'spell_51152210', .5, @())
    ,@('15-void-lance', 'void', 'spell_48295394', .8, @(O 'item_10972997' 1.0 0 0 0 -tint .8))
    ,@('16-event-horizon', 'void', 'spell_67599726', .4, @())
    ,@('17-reapers-mark', 'shadow', 'spell_2933490', .9, @())
    ,@('18-final-cut', 'shadow', 'skill_5668032', .3, @(O 'item_4801680' .95 0 0 0))
    ,@('19-twin-fangs', 'shadow', 'skill_4139520', .4, @((O 'item_29356280' .8 -18 -.08 .02), (O 'item_29356280' .8 18 .08 .02 -Mirror)))
    ,@('20-shroud', 'shadow', 'spell_3818637', .5, @(O 'item_8441796' .8 0 0 .08 -tint .7 -glow .5))
    ,@('21-atrophy-blade', 'poison', 'spell_2207876', .2, @(O 'item_23366313' .95 0 0 0))
    ,@('22-wither', 'poison', 'spell_11067367', .15, @())
    ,@('23-shadow-echo', 'shadow', 'spell_13758096', .45, @(O 'item_16938834' .85 0 .08 .04 -echoes 2))
    ,@('24-soul-rend', 'shadow', 'spell_10488989', .5, @(O 'item_20072394' .85 0 0 .06))
    ,@('25-reaving-arc', 'blood', 'spell_14392260', .3, @(O 'item_32152666' .95 0 0 0))
    ,@('26-grave-quake', 'blood', 'spell_7888320', .95, @(O 'spell_1607336' .9 0 0 .2 -Screen -glow .55))
    ,@('27-soul-brand', 'blood', 'spell_39318142', .2, @(O 'item_15981108' .6 0 0 .02 -tint .3 -glow .6))
    ,@('28-reapers-ascension', 'blood', 'spell_15277178', .4, @(O 'item_18459968' .85 0 0 .02))
    ,@('29-gravebreaker', 'blood', 'spell_1607336', .4, @(O 'item_15311340' 1.0 0 0 0 -tint .25))
    ,@('30-marrow-crush', 'blood', 'spell_41721290', .3, @(O 'item_15431397' .85 0 0 0))
    ,@('31-devour', 'blood', 'spell_8733214', .95, @(O 'item_45629948' .7 0 0 .05 -tint .3))
    ,@('32-blood-pact', 'blood', 'spell_6641664', .3, @(O 'item_12898074' .7 0 0 0))
    ,@('33-dread-howl', 'dread', 'spell_19519305', .85, @())
    ,@('34-instill-terror', 'dread', 'spell_45942378', .3, @())
    ,@('35-soul-barrier', 'dread', 'spell_30485955', .4, @(O 'item_6704400' .75 0 0 .02 -tint .5))
    ,@('36-undying', 'dread', 'skill_10823930', .7, @(O 'item_63850657' .6 0 0 .12 -tint .9))
    ,@('37-mutual-torment', 'dread', 'spell_337008', .85, @())
    ,@('38-atonia', 'dread', 'spell_49947232', .7, @())
    ,@('39-dark-ritual', 'dread', 'spell_8349960', .85, @(O 'item_47141402' .6 0 0 .1 -tint .7))
    ,@('40-emit-vitae', 'dread', 'spell_32664608', .9, @())
)
$nodes = @(
    ,@('node-00', 'void', 'spell_76077019', .4, @())
    ,@('node-01', 'shadow', 'spell_3690830', 0, @())
    ,@('node-02', 'blood', 'spell_1735287', 0, @())
    ,@('node-03', 'void', 'skill_51764531', .7, @())
    ,@('node-04', 'blood', 'skill_1361600', .3, @(O 'item_12795800' .65 -30 0 .05))
    ,@('node-05', 'void', 'spell_2596816', .6, @())
    ,@('node-06', 'void', 'spell_800160', .8, @())
    ,@('node-07', 'poison', 'spell_42586336', 0, @())
    ,@('node-08', 'shadow', 'spell_31392792', 0, @())
    ,@('node-09', 'shadow', 'spell_40764120', .2, @())
    ,@('node-10', 'dread', 'spell_28062972', .6, @())
    ,@('node-11', 'poison', 'spell_62662014', 0, @())
    ,@('node-12', 'poison', 'spell_17679396', 0, @())
    ,@('node-13', 'void', 'spell_16356933', 0, @())
    ,@('node-14', 'void', 'spell_21604437', .3, @(O 'item_4801680' .8 0 0 0))
    ,@('node-15', 'void', 'spell_1776360', .9, @())
    ,@('node-16', 'blood', 'spell_18174920', .2, @())
    ,@('node-17', 'shadow', 'spell_1605207', .3, @())
    ,@('node-18', 'shadow', 'spell_38953983', .2, @())
    ,@('node-19', 'dread', 'spell_48091315', .3, @())
)

New-Item -ItemType Directory -Force $Output | Out-Null
$cache = @{}
function Get-Icon($name) {
    if (-not $cache.ContainsKey($name)) {
        $file = Join-Path $Icons "$name.png"
        if (-not (Test-Path $file)) { throw "Missing exported icon $name" }
        $cache[$name] = New-Object Drawing.Bitmap $file
    }
    $cache[$name]
}

$built = @()
foreach ($set in @(@{ List = $spells; Round = $false }, @{ List = $nodes; Round = $true })) {
    foreach ($recipe in $set.List) {
        $file, $familyName, $background, $amount, $layers, $brightness = $recipe
        if ($null -eq $brightness) { $brightness = 1.02 }
        $family = $families[$familyName]
        $px = [ReaverCompose]::Background((Get-Icon $background), $family.Hue, $amount, $brightness, $(if ($brightness -lt 1) { 1.3 } else { 1.08 }))
        foreach ($layer in $layers) {
            [ReaverCompose]::Overlay($px, (Get-Icon $layer.Icon), $layer.Scale, $layer.Angle, $layer.X, $layer.Y, $layer.Mirror,
                $family.Hue, $layer.Tint, $family.Glow, $layer.Glow, $(if ($layer.Screen) { 0 } else { $layer.Shadow }),
                $layer.Echoes, -.045, .03, $layer.Screen)
        }
        $bitmap = [ReaverCompose]::Frame($px, $set.Round)
        $path = Join-Path $Output "$file.png"
        $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
        $built += $path
    }
}

# Preview: spells in 8 columns, then nodes.
$tile = 128; $columns = 8; $rows = [Math]::Ceiling($built.Count / $columns)
$preview = New-Object Drawing.Bitmap ($columns * $tile), ($rows * $tile)
$graphics = [Drawing.Graphics]::FromImage($preview)
$graphics.Clear([Drawing.Color]::FromArgb(22, 26, 40))
$graphics.InterpolationMode = 'HighQualityBicubic'
for ($i = 0; $i -lt $built.Count; $i++) {
    $image = [Drawing.Image]::FromFile($built[$i])
    $graphics.DrawImage($image, ($i % $columns) * $tile + 4, [Math]::Floor($i / $columns) * $tile + 4, $tile - 8, $tile - 8)
    $image.Dispose()
}
$graphics.Dispose()
$preview.Save((Join-Path $Output 'preview.png'), [Drawing.Imaging.ImageFormat]::Png)
$preview.Dispose()
$cache.Values | ForEach-Object { $_.Dispose() }
"{0} icons built in {1}" -f $built.Count, $Output
