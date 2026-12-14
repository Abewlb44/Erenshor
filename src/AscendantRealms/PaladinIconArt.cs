using System.IO;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Sprite[] paladinIcons = new Sprite[9];
        private Texture2D paladinIconSheet;

        internal Sprite PaladinIcon(int index)
        {
            if (paladinIcons[index] != null) return paladinIcons[index];
            if (paladinIconSheet == null)
            {
                using var input = typeof(FusionGameplay).Assembly.GetManifestResourceStream("AscendantRealms.PaladinIcons.png");
                if (input == null) return null;
                using var bytes = new MemoryStream();
                input.CopyTo(bytes);
                var sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (!ImageConversion.LoadImage(sheet, bytes.ToArray(), true))
                {
                    Object.Destroy(sheet);
                    return null;
                }
                paladinIconSheet = sheet;
            }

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
            if (paladinIconSheet != null) Object.Destroy(paladinIconSheet);
        }
    }
}
