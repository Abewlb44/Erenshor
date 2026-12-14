using UnityEngine;

namespace AscendantRealms
{
    internal static class AtlasGlyphArt
    {
        internal static bool Paint(int icon, Color32[] pixels)
        {
            switch (icon)
            {
                case 1:
                    Shape(pixels, false, 52,4, 17,55, 45,55, 35,96, 83,40, 54,40, 68,4);
                    return true;
                case 2:
                case 9:
                    Ellipse(pixels, 50, 67, 25, 16, 0f);
                    Ellipse(pixels, 29, 42, 10, 14, -.58f);
                    Ellipse(pixels, 44, 29, 10, 14, -.16f);
                    Ellipse(pixels, 62, 29, 10, 14, .16f);
                    Ellipse(pixels, 76, 43, 9, 13, .57f);
                    return true;
                case 4:
                case 10:
                    Ellipse(pixels, 46, 50, 36, 40, 0f);
                    Ellipse(pixels, 65, 41, 32, 35, -.15f, true);
                    return true;
                case 5:
                case 16:
                    Shape(pixels, false, 51,4, 55,22, 65,34, 69,47, 76,34, 87,56, 90,66, 83,82, 72,90,
                        53,94, 31,90, 17,81, 11,67, 22,48, 23,66, 33,55, 36,35);
                    Shape(pixels, true, 51,49, 62,65, 66,75, 58,87, 47,88, 39,80, 41,70);
                    return true;
                case 6:
                case 18:
                    Shape(pixels, false, 12,20, 32,17, 50,7, 68,17, 88,20, 86,55, 77,72, 50,94, 23,72, 14,55);
                    Shape(pixels, true, 21,30, 45,21, 45,78, 40,75, 24,57);
                    return true;
                case 8:
                case 15:
                    Spiral(pixels);
                    return true;
                case 12:
                    Shape(pixels, false, 51,3, 73,36, 80,58, 60,85, 49,95, 29,79, 20,56, 30,30);
                    Shape(pixels, true, 51,15, 50,53, 28,58, 42,57, 48,61, 43,85, 54,61, 71,58, 53,54);
                    return true;
                case 13:
                case 23:
                    Shape(pixels, false, 50,3, 59,22, 76,46, 84,62, 82,76, 69,90, 50,96, 30,90, 18,76, 16,62, 24,46, 40,22);
                    Shape(pixels, true, 28,67, 37,77, 52,83, 41,83, 32,78);
                    return true;
                case 19:
                    Shape(pixels, false, 50,2, 60,38, 95,49, 60,60, 50,98, 40,60, 5,49, 40,38);
                    return true;
                case 20:
                    Shape(pixels, false, 16,80, 22,48, 39,29, 62,17, 89,9, 80,41, 70,60, 50,76, 30,82, 15,95, 10,91);
                    Shape(pixels, true, 18,83, 43,56, 72,30, 49,59, 33,80);
                    return true;
                case 21:
                    Tree(pixels);
                    return true;
                case 22:
                    Shape(pixels, false, 5,19, 24,13, 46,21, 46,86, 24,76, 5,81);
                    Shape(pixels, false, 54,21, 76,13, 95,19, 95,81, 76,76, 54,86);
                    Shape(pixels, true, 12,32, 26,27, 38,32, 38,38, 25,33, 12,38);
                    Shape(pixels, true, 62,32, 75,27, 88,32, 88,38, 75,33, 62,38);
                    return true;
                default:
                    return false;
            }
        }

        private static void Tree(Color32[] pixels)
        {
            Shape(pixels, false, 25,94, 45,87, 46,65, 35,54, 18,49, 14,39, 39,45, 47,54, 47,39, 32,27, 37,22,
                49,31, 48,15, 54,15, 55,39, 65,29, 75,23, 80,29, 66,42, 55,59, 72,48, 90,41, 89,49,
                76,57, 56,72, 55,87, 77,94);
            foreach (var leaf in new[] { new Vector2(16, 30), new Vector2(29, 34), new Vector2(24, 15), new Vector2(41, 13),
                new Vector2(52, 7), new Vector2(65, 14), new Vector2(81, 16), new Vector2(89, 29), new Vector2(70, 38) })
                Ellipse(pixels, leaf.x, leaf.y, 4.7f, 7.3f, (leaf.x - 50) / 46f);
        }

        private static void Spiral(Color32[] pixels)
        {
            for (int step = 0; step < 115; step++)
            {
                float t = step / 114f;
                float angle = t * 9.7f;
                float radius = 4f + 36f * t;
                Ellipse(pixels, 50f + Mathf.Cos(angle) * radius, 48f + Mathf.Sin(angle) * radius, 3f + 4f * t, 3f + 4f * t, 0);
            }
        }

        private static void Shape(Color32[] pixels, bool cutout, params int[] contour)
        {
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float px = (x + .5f) * 100f / 64f;
                float py = (63.5f - y) * 100f / 64f;
                bool inside = false;
                for (int i = 0, prior = contour.Length - 2; i < contour.Length; prior = i, i += 2)
                {
                    if ((contour[i + 1] > py) != (contour[prior + 1] > py)
                        && px < (contour[prior] - contour[i]) * (py - contour[i + 1]) / (contour[prior + 1] - contour[i + 1]) + contour[i])
                        inside = !inside;
                }
                if (inside) Put(pixels, x, y, cutout);
            }
        }

        private static void Ellipse(Color32[] pixels, float cx, float cy, float rx, float ry, float angle, bool cutout = false)
        {
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float dx = (x + .5f) * 100f / 64f - cx;
                float dy = (63.5f - y) * 100f / 64f - cy;
                float u = (dx * cos + dy * sin) / rx;
                float v = (-dx * sin + dy * cos) / ry;
                if (u * u + v * v <= 1f) Put(pixels, x, y, cutout);
            }
        }

        private static void Put(Color32[] pixels, int x, int y, bool cutout)
        {
            byte shade = (byte)(184 + y);
            pixels[y * 64 + x] = cutout ? new Color32(0, 0, 0, 0) : new Color32(shade, shade, shade, 255);
        }
    }
}
