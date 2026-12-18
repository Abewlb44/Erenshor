using System.IO;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Sprite[] paladinIcons = new Sprite[9];
        private Texture2D paladinIconSheet;
        private readonly Sprite[] paladinExpansionIcons = new Sprite[16];
        private Texture2D paladinExpansionSheet;
        private readonly Sprite[] paladinKeystoneIcons = new Sprite[PaladinArts.Length];
        private Texture2D paladinKeystoneSheet;

        private Sprite PaladinKeystoneIcon(PaladinArt art)
        {
            int index = (int)art;
            if (paladinKeystoneIcons[index] != null) return paladinKeystoneIcons[index];
            if (paladinKeystoneSheet == null)
                paladinKeystoneSheet = LoadPaladinIconSheet("AscendantRealms.PaladinKeystoneIcons.png");
            if (paladinKeystoneSheet == null) return null;

            const int columns = 5, rows = 8, inset = 1;
            float width = paladinKeystoneSheet.width / (float)columns;
            float height = paladinKeystoneSheet.height / (float)rows;
            var tile = Rect.MinMaxRect(Mathf.RoundToInt(index % columns * width) + inset,
                Mathf.RoundToInt((rows - 1 - index / columns) * height) + inset,
                Mathf.RoundToInt((index % columns + 1) * width) - inset,
                Mathf.RoundToInt((rows - index / columns) * height) - inset);
            var icon = Sprite.Create(paladinKeystoneSheet, tile, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            icon.name = PaladinArtName(art);
            icon.hideFlags = HideFlags.HideAndDontSave;
            return paladinKeystoneIcons[index] = icon;
        }

        private Sprite PaladinExpansionIcon(PaladinArt art)
        {
            int index = (int)art - (int)PaladinArt.IronVigil;
            if (paladinExpansionIcons[index] != null) return paladinExpansionIcons[index];
            if (paladinExpansionSheet == null)
                paladinExpansionSheet = LoadPaladinIconSheet("AscendantRealms.PaladinExpansionIcons.png");
            if (paladinExpansionSheet == null) return null;
            int column = index % 4, row = index / 4;
            float width = paladinExpansionSheet.width / 4f, height = paladinExpansionSheet.height / 4f;
            const float gutter = 3f;
            var tile = new Rect(column * width + gutter, (3 - row) * height + gutter, width - gutter * 2f, height - gutter * 2f);
            var icon = Sprite.Create(paladinExpansionSheet, tile, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            icon.name = PaladinArtName(art);
            icon.hideFlags = HideFlags.HideAndDontSave;
            return paladinExpansionIcons[index] = icon;
        }

        internal Sprite PaladinTalentIcon(PaladinArt art, int node)
        {
            int branch = PaladinConstellations.ArtBranch(art);
            // The two "Greater" stat nodes get their own art instead of repeating the constellation's keystone icon.
            if (node == GrandAtlas.HealthSecondary || node == GrandAtlas.HealingSecondary)
            {
                bool health = node == GrandAtlas.HealthSecondary;
                return PaladinExpansionIcon(GrandAtlas.MotherOf(branch) switch
                {
                    0 => health ? PaladinArt.EnduringWard : PaladinArt.GraceUnderPressure,
                    1 => health ? PaladinArt.UnyieldingSentence : PaladinArt.Judgment,
                    7 => health ? PaladinArt.HallowedChalice : PaladinArt.Consecration,
                    _ => health ? PaladinArt.EclipseFocus : PaladinArt.SlashAndBash
                });
            }
            var school = GrandAtlas.MotherOf(branch) switch
            {
                0 => node % 2 == 0 ? PaladinArt.IronVigil : PaladinArt.FaithAegis,
                1 => node % 2 == 0 ? PaladinArt.Daybreak : PaladinArt.SealOfDawn,
                7 => node % 2 == 0 ? PaladinArt.MeasuredMercy : PaladinArt.DawnsBlessing,
                _ => node % 2 == 0 ? PaladinArt.MoonlitReach : PaladinArt.AstralOrder
            };
            return PaladinExpansionIcon(school);
        }

        private static Texture2D LoadPaladinIconSheet(string file)
        {
            using var input = typeof(FusionGameplay).Assembly.GetManifestResourceStream(file);
            if (input == null) return null;
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            var sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (ImageConversion.LoadImage(sheet, bytes.ToArray(), true)) return sheet;
            Object.Destroy(sheet);
            return null;
        }

        internal Sprite PaladinIcon(int index)
        {
            if (paladinIcons[index] != null) return paladinIcons[index];
            if (paladinIconSheet == null) paladinIconSheet = LoadPaladinIconSheet("AscendantRealms.PaladinIcons.png");
            if (paladinIconSheet == null) return null;

            var column = index % 3;
            var row = index / 3;
            // Authored cell boundaries in the source sheet, measured from its top edge.
            int[] horizontal = { 0, 418, 835, 1254 };
            int[] vertical = { 0, 398, 791, 1241 };
            const int inset = 3;
            var cell = new Rect(horizontal[column] + inset, paladinIconSheet.height - vertical[row + 1] + inset,
                horizontal[column + 1] - horizontal[column] - 2 * inset, vertical[row + 1] - vertical[row] - 2 * inset);
            var icon = Sprite.Create(paladinIconSheet, cell, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            icon.name = "Paladin Atlas icon " + index;
            icon.hideFlags = HideFlags.HideAndDontSave;
            return paladinIcons[index] = icon;
        }

        private void DisposePaladinIcons()
        {
            foreach (var icon in paladinIcons)
                if (icon != null) Object.Destroy(icon);
            foreach (var icon in paladinExpansionIcons)
                if (icon != null) Object.Destroy(icon);
            foreach (var icon in paladinKeystoneIcons)
                if (icon != null) Object.Destroy(icon);
            if (paladinIconSheet != null) Object.Destroy(paladinIconSheet);
            if (paladinExpansionSheet != null) Object.Destroy(paladinExpansionSheet);
            if (paladinKeystoneSheet != null) Object.Destroy(paladinKeystoneSheet);
        }
    }
}
