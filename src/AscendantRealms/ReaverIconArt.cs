using UnityEngine;

namespace AscendantRealms
{
    // Custom Reaver keystone icons: a 5 x 8 sheet in ReaverArt order, drawn by tools/reaver-icons.
    // Falls back to the borrowed vanilla Reaver icon if the sheet is missing.
    internal sealed partial class FusionGameplay
    {
        private readonly Sprite[] reaverIcons = new Sprite[ReaverArts.Length];
        private Texture2D reaverIconSheet;

        private Sprite ReaverKeystoneIcon(ReaverArt art)
        {
            int index = (int)art;
            if (reaverIcons[index] != null) return reaverIcons[index];
            if (reaverIconSheet == null) reaverIconSheet = LoadPaladinIconSheet("AscendantRealms.ReaverKeystoneIcons.png");
            if (reaverIconSheet == null) return null;
            const int columns = 5, rows = 8, inset = 1;
            float width = reaverIconSheet.width / (float)columns, height = reaverIconSheet.height / (float)rows;
            var tile = Rect.MinMaxRect(Mathf.RoundToInt(index % columns * width) + inset,
                Mathf.RoundToInt((rows - 1 - index / columns) * height) + inset,
                Mathf.RoundToInt((index % columns + 1) * width) - inset,
                Mathf.RoundToInt((rows - index / columns) * height) - inset);
            var icon = Sprite.Create(reaverIconSheet, tile, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            icon.name = ReaverArtName(art);
            icon.hideFlags = HideFlags.HideAndDontSave;
            return reaverIcons[index] = icon;
        }
    }
}
