using UnityEngine;

namespace AscendantRealms
{
    internal sealed class AtlasTalentIcons
    {
        private Texture2D sheet;
        private Texture2D minor;
        private Texture2D constellations;
        private bool loaded;
        private bool loadedMinor;
        private bool loadedConstellations;

        internal bool Draw(Vector2 point, float size, int branch, int node, bool owned, bool ready, bool selected)
        {
            if (!loaded)
            {
                loaded = true;
                sheet = LoadSheet("AtlasTalentIcons.png");
            }
            return DrawTile(sheet, point, size, IconIndex(branch, node), 4, owned || selected ? 1f : ready ? .95f : .76f);
        }

        internal bool DrawConstellation(Vector2 point, float size, int branch, bool highlighted)
        {
            if (!loadedConstellations)
            {
                loadedConstellations = true;
                constellations = LoadSheet("AtlasConstellationIcons.png");
            }
            return DrawTile(constellations, point, size, branch, 5, highlighted ? 1f : .91f);
        }

        internal bool DrawMinor(Vector2 point, float size, AtlasStat stat, bool owned, bool ready, bool selected)
        {
            if (!loadedMinor)
            {
                loadedMinor = true;
                minor = LoadSheet("AtlasMinorIcons.png");
            }
            return DrawTile(minor, point, size, (int)stat, 8, owned || selected ? 1f : ready ? .92f : .67f, rows: 5);
        }

        private static Texture2D LoadSheet(string name)
        {
            using (var stream = typeof(AtlasTalentIcons).Assembly.GetManifestResourceStream("AscendantRealms." + name))
            {
                if (stream == null) return null;
                using (var data = new System.IO.MemoryStream())
                {
                    stream.CopyTo(data);
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        name = name,
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    if (ImageConversion.LoadImage(texture, data.ToArray(), true)) return texture;
                    Object.Destroy(texture);
                    return null;
                }
            }
        }

        private static bool DrawTile(Texture2D texture, Vector2 point, float size, int icon, int columns, float brightness, int rows = 4)
        {
            if (texture == null || icon < 0 || icon >= columns * rows) return false;
            var previous = GUI.color;
            GUI.color = new Color(brightness, brightness, brightness);
            GUI.DrawTextureWithTexCoords(new Rect(point.x - size / 2f, point.y - size / 2f, size, size),
                texture, new Rect((icon % columns) / (float)columns, (rows - 1 - icon / columns) / (float)rows,
                    1f / columns, 1f / rows));
            GUI.color = previous;
            return true;
        }

        internal static int IconIndex(int branch, int node)
        {
            var rewards = AtlasPassives.For(branch, node);
            if (rewards[0].Stat == AtlasStat.Guard) return 7;
            if (node == GrandAtlas.ManaSecondary) return rewards[1].Stat == AtlasStat.AuraPotency ? 15 : 8;
            if (node == 13 || node == 16) return 11;
            if (node == GrandAtlas.HealthSecondary) return 0;
            if (node == GrandAtlas.HealingSecondary) return 2;
            switch (rewards[0].Stat)
            {
                case AtlasStat.Health: return 0;
                case AtlasStat.Mana: return 1;
                case AtlasStat.Healing: return 2;
                case AtlasStat.Regeneration: return 3;
                case AtlasStat.SpellDamage:
                case AtlasStat.SpellCriticalChance: return 4;
                case AtlasStat.ArcaneDamage:
                case AtlasStat.MagicDamage: return 4;
                case AtlasStat.BloodDamage: return 5;
                case AtlasStat.FireDamage:
                case AtlasStat.FrostDamage:
                case AtlasStat.LightningDamage:
                case AtlasStat.WaterDamage: return 12;
                case AtlasStat.VoidDamage: return 13;
                case AtlasStat.PoisonDamage: return 14;
                case AtlasStat.PeriodicDamage: return 5;
                case AtlasStat.MeleeDamage: return 6;
                case AtlasStat.Armor:
                case AtlasStat.Endurance: return 7;
                case AtlasStat.ManaEfficiency:
                case AtlasStat.ManaRegeneration: return 8;
                case AtlasStat.CastSpeed:
                case AtlasStat.Recovery: return 9;
                case AtlasStat.CompanionGuard:
                case AtlasStat.CompanionDamage: return 10;
                case AtlasStat.MagicResistance: return 7;
                case AtlasStat.ElementalResistance: return 12;
                case AtlasStat.VoidResistance: return 13;
                case AtlasStat.PoisonResistance: return 14;
                case AtlasStat.AuraPotency: return 15;
                default: return 11;
            }
        }

        internal void Dispose()
        {
            if (sheet != null) Object.Destroy(sheet);
            if (minor != null) Object.Destroy(minor);
            if (constellations != null) Object.Destroy(constellations);
        }
    }
}
