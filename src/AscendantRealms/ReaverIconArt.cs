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
            if (reaverIconSheet == null) reaverIconSheet = LoadReaverSheet("AscendantRealms.ReaverKeystoneIcons.png");
            if (reaverIconSheet == null) return null;
            const int columns = 5, rows = 8, inset = 1;
            float width = reaverIconSheet.width / (float)columns, height = reaverIconSheet.height / (float)rows;
            var tile = Rect.MinMaxRect(Mathf.RoundToInt(index % columns * width) + inset,
                Mathf.RoundToInt((rows - 1 - index / columns) * height) + inset,
                Mathf.RoundToInt((index % columns + 1) * width) - inset,
                Mathf.RoundToInt((rows - index / columns) * height) - inset);
            return reaverIcons[index] = CutReaverIcon(reaverIconSheet, tile, ReaverArtName(art));
        }

        private readonly Sprite[] reaverNodeIcons = new Sprite[20];
        private Texture2D reaverNodeSheet;

        // Major Atlas nodes (Greater, bridge and attribute nodes): one icon per stat, from a 4 x 5 sheet.
        internal Sprite ReaverNodeIcon(int branch, int node)
        {
            var rewards = ReaverConstellations.Rewards(branch, node);
            int index = rewards.Length == 0 ? 15 : NodeIconIndex(rewards[0].Stat);
            if (reaverNodeIcons[index] != null) return reaverNodeIcons[index];
            if (reaverNodeSheet == null) reaverNodeSheet = LoadReaverSheet("AscendantRealms.ReaverNodeIcons.png");
            if (reaverNodeSheet == null) return null;
            float size = reaverNodeSheet.width / 4f;
            int rows = Mathf.RoundToInt(reaverNodeSheet.height / size);
            if (index / 4 >= rows) index = 14;
            var tile = Rect.MinMaxRect(Mathf.RoundToInt(index % 4 * size) + 1, Mathf.RoundToInt((rows - 1 - index / 4) * size) + 1,
                Mathf.RoundToInt((index % 4 + 1) * size) - 1, Mathf.RoundToInt((rows - index / 4) * size) - 1);
            return reaverNodeIcons[index] = CutReaverIcon(reaverNodeSheet, tile, "Reaver node " + index);
        }

        // Kept readable so each icon can be copied into its own texture.
        private static Texture2D LoadReaverSheet(string file)
        {
            using var input = typeof(FusionGameplay).Assembly.GetManifestResourceStream(file);
            if (input == null) return null;
            using var bytes = new System.IO.MemoryStream();
            input.CopyTo(bytes);
            var sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            if (ImageConversion.LoadImage(sheet, bytes.ToArray(), false)) return sheet;
            Object.Destroy(sheet);
            return null;
        }

        // Each icon gets its own mipmapped texture, so it shrinks cleanly to hotbar and Atlas sizes
        // without the shimmer of sampling a large sheet, and without bleeding into its neighbours.
        private static Sprite CutReaverIcon(Texture2D sheet, Rect tile, string name)
        {
            int x = Mathf.RoundToInt(tile.x), y = Mathf.RoundToInt(tile.y), w = Mathf.RoundToInt(tile.width), h = Mathf.RoundToInt(tile.height);
            Sprite icon;
            try
            {
                var texture = new Texture2D(w, h, TextureFormat.RGBA32, true)
                {
                    name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear, anisoLevel = 4, mipMapBias = -.3f
                };
                texture.SetPixels(sheet.GetPixels(x, y, w, h));
                texture.Apply(true, true);
                icon = Sprite.Create(texture, new Rect(0, 0, w, h), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            }
            catch (UnityException) { icon = Sprite.Create(sheet, tile, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect); }
            icon.name = name;
            icon.hideFlags = HideFlags.HideAndDontSave;
            return icon;
        }

        // Matches the tile order drawn by tools/reaver-icons (PaintNodes).
        internal static int NodeIconIndex(AtlasStat stat) => stat switch
        {
            AtlasStat.VoidDamage => 0,
            AtlasStat.MeleeDamage => 1,
            AtlasStat.Health => 2,
            AtlasStat.Armor => 3,
            AtlasStat.PeriodicDamage => 4,
            AtlasStat.MagicResistance => 5,
            AtlasStat.VoidResistance => 6,
            AtlasStat.Regeneration => 7,
            AtlasStat.Mana => 8,
            AtlasStat.CastSpeed => 9,
            AtlasStat.BuffPotency => 10,
            AtlasStat.PoisonDamage => 11,
            AtlasStat.PoisonResistance => 12,
            AtlasStat.ElementalResistance => 13,
            AtlasStat.Strength => 16,
            AtlasStat.Endurance => 17,
            AtlasStat.Intelligence => 18,
            AtlasStat.Wisdom => 19,
            _ => 14
        };
    }
}
