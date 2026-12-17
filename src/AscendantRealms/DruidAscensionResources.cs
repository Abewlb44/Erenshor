using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum AscensionResource { Essence, Solar, Lunar, Instinct, Bond, Memory }
        private static readonly AscensionResource[] AscensionResources =
            (AscensionResource[])Enum.GetValues(typeof(AscensionResource));
        private const int AscensionChargeCap = 5;
        private static readonly Texture2D[] AscensionIcons = new Texture2D[AscensionResources.Length];
        private readonly float[] nextNativeAscensionCharge = new float[AscensionResources.Length];
        private const float NativeGeneratorInterval = 4f;

        private static AscensionResource? NativeDruidResource(Spell spell) => SpellKey(spell) switch
        {
            "spell_4259300" or "spell_1802112" or "spell_2207876" or "spell_21434260" => AscensionResource.Essence,
            "spell_81868324" or "spell_70424464" or "spell_55369075" or "spell_24045294" => AscensionResource.Solar,
            "spell_27243775" or "spell_63831558" or "spell_10488989" or "spell_14066106" => AscensionResource.Lunar,
            "spell_49478191" or "spell_38914191" or "spell_9592596" or "spell_29935488" => AscensionResource.Instinct,
            "spell_3393636" or "spell_11510184" or "spell_12752526" or "spell_18272240" => AscensionResource.Bond,
            "spell_15096861" or "spell_22661712" or "spell_9265597" or "spell_7779982" or "spell_61800508" => AscensionResource.Memory,
            _ => null
        };

        private void ObserveNativeDruidResource(ResolveFrame frame, SpellEvent result)
        {
            var player = GameData.PlayerStats;
            if (!WorldrootGameplay.IsDruid(player) || frame.Caster != player.Myself || frame.Spell.WornEffect
                || frame.ItemProc || frame.IsResonance || result == null
                || NativeDruidResource(frame.Spell) is not { } resource || !ResourceUnlocked(resource)) return;
            ResetDruidAscensionResources(player);
            int index = (int)resource;
            if (Time.time < nextNativeAscensionCharge[index]) return;
            nextNativeAscensionCharge[index] = Time.time + NativeGeneratorInterval;
            AddAscensionResource(player, resource, frame.Spell.SpellName);
        }

        private static AscensionResource BranchResource(int branch) => branch switch
        {
            5 or 16 => AscensionResource.Solar,
            4 or 8 or 10 or 15 or 19 => AscensionResource.Lunar,
            2 or 13 or 14 => AscensionResource.Instinct,
            9 or 18 => AscensionResource.Bond,
            6 or 7 or 11 => AscensionResource.Memory,
            _ => AscensionResource.Essence
        };

        private static string ResourceName(AscensionResource resource) => resource switch
        {
            AscensionResource.Essence => "Primal Essence",
            AscensionResource.Solar => "Solar Energy",
            AscensionResource.Lunar => "Lunar Energy",
            AscensionResource.Instinct => "Predatory Instinct",
            AscensionResource.Bond => "Pack Bond",
            _ => "Nature’s Memory"
        };

        private bool ResourceUnlocked(AscensionResource resource)
        {
            var atlas = worldroot.CurrentAtlas;
            return atlas.Allocations.Any(entry => GrandAtlas.IsKeystone(entry.Node)
                && BranchResource(entry.Branch) == resource);
        }

        private static int NatureMemoryCap(Stats player) => Mathf.Max(1, Pct(player.CurrentMaxHP, 20));

        private ref int ResourceValue(AscensionResource resource)
        {
            switch (resource)
            {
                case AscensionResource.Essence: return ref primalEssence;
                case AscensionResource.Solar: return ref solarEnergy;
                case AscensionResource.Lunar: return ref lunarEnergy;
                case AscensionResource.Instinct: return ref predatoryInstinct;
                case AscensionResource.Bond: return ref ascensionPackBond;
                default: return ref natureMemory;
            }
        }

        private static string AscensionResourceDescription(int branch, int node)
        {
            var resource = BranchResource(branch);
            string name = ResourceName(resource);
            if (node == 19)
                return resource == AscensionResource.Memory
                    ? $"Banks 4% of your maximum HP as {name} per completed cast, up to 20%."
                    : $"Generates 1 {name} per completed cast, up to 5.";
            if (branch == 16) return "The automatic rescue spends Solar Energy to strengthen its fire damage.";
            if (branch is 10 or 19) return "Spends Solar and Lunar Energy to strengthen the signature damage.";
            if (resource == AscensionResource.Memory)
                return branch == 6 ? $"Spends {name} to strengthen your ward." : $"Spends {name} to strengthen the signature heal.";
            return $"Spends {name} to strengthen the signature effect.";
        }

        private void GenerateAscensionResource(Stats player, int branch)
        {
            if (!WorldrootGameplay.IsDruid(player) || !worldroot.CurrentAtlas.Owned[branch, 19]) return;
            ResetDruidAscensionResources(player);
            AddAscensionResource(player, BranchResource(branch), GrandAtlas.Name(branch, 19));
        }

        private void AddAscensionResource(Stats player, AscensionResource resource, string source)
        {
            ref int value = ref ResourceValue(resource);
            int before = value;
            bool memory = resource == AscensionResource.Memory;
            int cap = memory ? NatureMemoryCap(player) : AscensionChargeCap;
            value = Math.Min(cap, value + (memory ? Pct(player.CurrentMaxHP, 4) : 1));
            if (value > before)
                ReportSpellResult(source, $"builds {ResourceName(resource)} ({value}/{cap}{(memory ? " HP" : "")}).");
        }

        private int SpendAscensionResource(AscensionResource resource, string spell, int limit = int.MaxValue)
        {
            ref int value = ref ResourceValue(resource);
            int spent = Math.Min(value, limit);
            if (spent <= 0) return 0;
            value -= spent;
            string suffix = resource == AscensionResource.Memory ? " HP from" : "";
            ReportSpellResult(spell, $"spends {spent}{suffix} {ResourceName(resource)}.");
            return spent;
        }

        private string DrawAscensionResources(Stats player, AscensionResource[] rows, Rect hp, float statusBottom, float scale, Vector2 mouse)
        {
            convictionLabel ??= new GUIStyle(GUI.skin.label)
                { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            convictionLabel.fontSize = Mathf.Max(8, Mathf.RoundToInt(11f * scale));
            const float width = 207f;
            float left = Mathf.Clamp(hp.x, 0f, Mathf.Max(0f, Screen.width - width * scale));
            float rowHeight = 19f * scale;
            float top = statusBottom + 3f * scale;
            if (top + rowHeight * rows.Length > Screen.height)
                top = Mathf.Max(0f, hp.y - rowHeight * rows.Length - 3f * scale);

            var oldColor = GUI.color;
            string tooltip = null;
            foreach (var resource in rows)
            {
                bool memory = resource == AscensionResource.Memory;
                int cap = memory ? NatureMemoryCap(player) : AscensionChargeCap;
                int value = Mathf.Clamp(ResourceValue(resource), 0, cap);
                var tint = resource switch
                {
                    AscensionResource.Essence => new Color(.55f, 1f, .52f),
                    AscensionResource.Solar => new Color(1f, .81f, .42f),
                    AscensionResource.Lunar => new Color(.71f, .86f, 1f),
                    AscensionResource.Instinct => new Color(1f, .59f, .43f),
                    AscensionResource.Bond => new Color(.89f, .72f, .47f),
                    _ => new Color(.55f, .97f, .88f)
                };
                var row = new Rect(left, top, width * scale, rowHeight - scale);
                AtlasBoardSkin.Fill(row, new Color(.055f, .065f, .095f, .92f));
                GUI.color = Color.white;
                convictionLabel.normal.textColor = tint;
                string label = ResourceName(resource);
                var icon = AscensionIcons[(int)resource];
                if (!icon) AscensionIcons[(int)resource] = icon = CreateAscensionIcon(resource);
                GUI.Label(new Rect(left + 4f * scale, top, 116f * scale, row.height), label, convictionLabel);
                float meterX = left + 118f * scale;
                if (memory)
                {
                    GUI.DrawTexture(new Rect(meterX, top, 16f * scale, 16f * scale), icon);
                    meterX += 18f * scale;
                    float meterWidth = 66f * scale;
                    AtlasBoardSkin.Fill(new Rect(meterX, top + 13f * scale, meterWidth, 3f * scale),
                        new Color(.19f, .24f, .27f));
                    AtlasBoardSkin.Fill(new Rect(meterX, top + 13f * scale, meterWidth * value / cap, 3f * scale), tint);
                    GUI.Label(new Rect(meterX, top - scale, meterWidth, 14f * scale), $"{value:N0}/{cap:N0} HP", convictionLabel);
                }
                else
                {
                    for (int orb = 0; orb < AscensionChargeCap; orb++)
                    {
                        GUI.color = orb < value ? tint : new Color(.53f, .54f, .59f, .39f);
                        GUI.DrawTexture(new Rect(meterX + orb * 17f * scale, top, 16f * scale, 16f * scale),
                            icon);
                    }
                }
                if (row.Contains(mouse))
                    tooltip = $"{label} · {value:N0}/{cap:N0}{(memory ? " HP" : "")}\nAlternate keystones and certain native spells build it. Primary keystones spend it."
                        + (memory ? "\nExcess healing also contributes." : resource == AscensionResource.Bond ? "\nCompanion hits also build charges." : "");
                top += rowHeight;
            }
            GUI.color = oldColor;
            return tooltip;
        }

        private static Texture2D CreateAscensionIcon(AscensionResource resource)
        {
            if (resource is AscensionResource.Solar or AscensionResource.Lunar)
                return CreateConvictionIcon(resource == AscensionResource.Lunar);
            const int size = 48;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = ResourceName(resource), hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) / size - .5f, (y + .5f) / size - .5f);
                float Disk(float cx, float cy, float radius) => radius - (p - new Vector2(cx, cy)).magnitude;
                float silhouette, mark;
                switch (resource)
                {
                    case AscensionResource.Essence:
                        silhouette = .52f - Mathf.Abs(p.x) - Mathf.Abs(p.y) * 1.10f;
                        mark = Mathf.Min(.32f - p.magnitude, .045f - Mathf.Abs(p.x + p.y * .28f));
                        break;
                    case AscensionResource.Instinct:
                        silhouette = .47f - p.magnitude;
                        float slash = Mathf.Abs(p.x - p.y * .42f);
                        mark = Mathf.Min(.32f - p.magnitude, .041f - Mathf.Min(slash, Mathf.Abs(slash - .16f)));
                        break;
                    case AscensionResource.Bond:
                        silhouette = .47f - p.magnitude;
                        mark = Mathf.Max(Disk(0f, -.10f, .16f), Mathf.Max(Disk(0f, .22f, .085f),
                            Mathf.Max(Disk(-.20f, .10f, .076f), Disk(.20f, .10f, .076f))));
                        break;
                    default:
                        silhouette = Mathf.Max(Disk(0f, -.10f, .31f),
                            Mathf.Min(.45f - p.y, .26f - Mathf.Abs(p.x) - p.y * .55f));
                        mark = Disk(-.08f, -.03f, .083f);
                        break;
                }
                float rim = Mathf.Clamp01(1f - silhouette * 27f);
                float shine = Mathf.Clamp01(.74f + p.y * 1.6f);
                float light = Mathf.Max(rim * shine, Mathf.Clamp01(.5f + mark * size));
                var color = Color.Lerp(new Color(.35f, .43f, .47f), Color.white, light);
                color.a = Mathf.Clamp01(.5f + silhouette * size);
                pixels[y * size + x] = color;
            }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static void DisposeAscensionIcons()
        {
            for (int i = 0; i < AscensionIcons.Length; i++)
            {
                if (AscensionIcons[i]) UnityEngine.Object.Destroy(AscensionIcons[i]);
                AscensionIcons[i] = null;
            }
        }
    }
}
