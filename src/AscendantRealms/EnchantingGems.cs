using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class EquipmentEnchantments
    {
        internal const string RunedGemId = "ar_enchanting_runed_gem";
        internal const string PrismaticGemId = "ar_enchanting_prismatic_gem";
        // One kind for every rarity of equipment. The first, plain one is from before there were kinds: it still works on anything.
        internal const string ShardId = "ar_fusion_shard";
        private static readonly string[] ShardIds = { "ar_shard_normal", "ar_shard_uncommon", "ar_shard_rare", "ar_shard_epic", "ar_shard_legendary", "ar_shard_mythic", "ar_shard_ascendant" };
        internal static int ShardKinds => ShardIds.Length;
        internal static string ShardOf(int kind) => ShardIds[kind];
        internal static string ShardName(int kind) => kind == 0 ? "Normal" : RareLootBeam.NameFor(kind * 2);
        private static readonly Dictionary<string, Item> Gems = new Dictionary<string, Item>(StringComparer.Ordinal);
        private static readonly (string Id, string Name, float Hue, int MinTier, int MinLevel, float Chance)[] AdvancedEssences =
        {
            ("ar_enchanting_tempered_essence", "Tempered Essence", .10f, 1, 20, .09f),
            ("ar_enchanting_imbued_essence", "Imbued Essence", .31f, 3, 23, .055f),
            ("ar_enchanting_exalted_essence", "Exalted Essence", .48f, 5, 26, .03f),
            ("ar_enchanting_sovereign_essence", "Sovereign Essence", .69f, 7, 29, .014f),
            ("ar_enchanting_ascendant_essence", "Ascendant Essence", .94f, 9, 31, .006f)
        };

        internal static string UpgradeGem(int tier) => tier == 3 ? RunedGemId : tier == 5 ? PrismaticGemId
            : tier >= 6 && tier <= MaxTier ? AdvancedEssences[tier - 6].Id : null;

        // Choosing another effect costs all that this tier took to reach, gems included.
        internal static int ReplaceEssence(int tier) => Enumerable.Range(1, tier).Sum(EssenceCost);
        internal static int ReplaceGold(int tier) => Enumerable.Range(1, tier).Sum(GoldCost);
        internal static string[] ReplaceGems(int tier) => Enumerable.Range(1, tier).Select(UpgradeGem).Where(gem => gem != null).ToArray();
        internal static bool OwnsGems(Inventory inventory, string[] gems) => gems.All(gem => CountMaterial(inventory, gem) > 0);

        // The enchanting material contracts pay: the advanced essence of the Heroic Tier's band (Tempered at Tiers 1-2,
        // Imbued at 3-4, Exalted at 5-6, Sovereign at 7-8, Ascendant at 9-10); a Runed Gem in normal mode.
        internal static string ContractMaterial(int tier) => tier <= 0 ? RunedGemId
            : AdvancedEssences[Math.Min(AdvancedEssences.Length - 1, (tier - 1) / 2)].Id;

        private static int AdvancedIndex(string id) => Array.FindIndex(AdvancedEssences, essence => essence.Id == id);

        internal static bool IsMaterial(string id) => id == EssenceId || id == RunedGemId || id == PrismaticGemId || id == ShardId
            || AdvancedIndex(id) >= 0 || Array.IndexOf(ShardIds, id) >= 0;

        internal static string GemName(string id) => id == ShardId ? "Old Fusion Shard" : Array.IndexOf(ShardIds, id) is int kind && kind >= 0 ? $"{ShardName(kind)} Shard" : id == RunedGemId ? "Runed Gem" : id == PrismaticGemId ? "Prismatic Gem"
            : AdvancedEssences[AdvancedIndex(id)].Name;

        internal static Item Material(string id)
        {
            if (id == EssenceId) return Essence();
            if (!IsMaterial(id)) return null;
            if (Gems.TryGetValue(id, out var item) && item != null) return item;
            int advanced = AdvancedIndex(id);
            int tier = advanced >= 0 ? advanced + 6 : id == PrismaticGemId ? 5 : 3;
            float hue = advanced >= 0 ? AdvancedEssences[advanced].Hue : id == ShardId ? .13f : tier == 5 ? .79f : .58f;
            int shard = Array.IndexOf(ShardIds, id);
            float saturation = .95f;
            if (shard == 0) saturation = .08f;
            else if (shard > 0) Color.RGBToHSV(RareLootBeam.ColorFor(shard * 2), out hue, out saturation, out _);
            item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = GemName(id);
            item.Id = id;
            item.ItemIcon = LoadGemIcon(item.ItemName, hue, saturation);
            item.Classes = new List<Class>();
            item.Stackable = true;
            item.PlayerCannotSell = true;
            item.Lore = id == ShardId ? "From before shards had kinds. Use it on the Equipment page of the fusion window, on equipment of any rarity."
                : shard >= 0 ? $"From {ShardName(shard)} dungeon gear that was broken down. Use it on the Equipment page of the fusion window to fuse {(shard == 0 ? "the game's own equipment and gear of Normal difficulty" : ShardName(shard) + " equipment")}, and nothing else." : $"Used to unlock Tier {Roman(tier)} enchantments."
                + (advanced >= 0 ? $" Drops from level {AdvancedEssences[advanced].MinLevel}+ enemies on Heroic Tier {AdvancedEssences[advanced].MinTier} or higher." : "");
            Gems[id] = item;
            return item;
        }

        private static Sprite LoadGemIcon(string name, float hue, float strength = .95f)
        {
            // Reuse the essence crystal silhouette in separate rarity colors.
            using (var stream = typeof(EquipmentEnchantments).Assembly.GetManifestResourceStream("AscendantRealms.EnchantingEssence.png"))
            using (var bytes = new MemoryStream())
            {
                if (stream == null) throw new InvalidOperationException("The enchanting crystal icon is missing.");
                stream.CopyTo(bytes);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (!ImageConversion.LoadImage(texture, bytes.ToArray()))
                {
                    UnityEngine.Object.Destroy(texture);
                    throw new InvalidOperationException("The enchanting crystal icon could not be decoded.");
                }
                var pixels = texture.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].a == 0) continue;
                    Color.RGBToHSV(pixels[i], out _, out float saturation, out float value);
                    var tint = Color.HSVToRGB(hue, saturation * strength, value);
                    tint.a = pixels[i].a / 255f;
                    pixels[i] = tint;
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f),
                    64f, 0, SpriteMeshType.FullRect);
                sprite.name = name;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                return sprite;
            }
        }

        internal static string GemDrop(int enemyLevel, bool group, bool named, bool raid, float roll)
        {
            float epic = enemyLevel < 25 ? 0f : raid ? .35f : named ? .10f : group ? .04f : .012f;
            if (roll < epic) return PrismaticGemId;
            float rare = enemyLevel < 8 ? 0f : raid ? .50f : named ? .30f : group ? .15f : .06f;
            return roll < epic + rare ? RunedGemId : null;
        }

        internal static string AdvancedEssenceDrop(int difficulty, int enemyLevel, bool group, bool named, bool raid, float roll)
        {
            float multiplier = raid ? 2f : named ? 1.5f : group ? 1.25f : 1f;
            for (int i = AdvancedEssences.Length - 1; i >= 0; i--)
            {
                var essence = AdvancedEssences[i];
                if (difficulty < essence.MinTier || enemyLevel < essence.MinLevel) continue;
                roll -= essence.Chance * multiplier;
                if (roll < 0f) return essence.Id;
            }
            return null;
        }

        private static void DisposeGems()
        {
            foreach (var item in Gems.Values)
            {
                if (item == null) continue;
                if (item.ItemIcon != null)
                {
                    UnityEngine.Object.Destroy(item.ItemIcon.texture);
                    UnityEngine.Object.Destroy(item.ItemIcon);
                }
                UnityEngine.Object.Destroy(item);
            }
            Gems.Clear();
        }
    }
}
