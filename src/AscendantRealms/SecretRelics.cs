using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // Each zone's secret boss carries a relic of its own: a piece of jewelry or armor every class can wear, with four affixes.
    // In normal mode it is a vanilla item of the zone's level made much stronger; on Heroic Tiers it is a little better than a
    // boss's tiered piece.
    internal static partial class DungeonLoot
    {
        private const string SecretPrefix = "ar_secret_";
        private const float SecretBudget = 1.4f, SecretTierBudget = 1.1f, KeepsakeBudget = 1.15f;
        // A zone journal's keepsake is made like the zone's relic, but is another kind of item, stronger, and has a fifth affix.
        private const string KeepsakeMark = "_k";
        // What the story ends with is made the same way, but belongs to no zone.
        private const string StoryPlace = "KingsLamp";
        private const int StoryLevel = 35;
        internal static Item KingsLamp(int tier) => MakeSecretRelic(StoryPlace, tier, false);
        private static bool IsKeepsake(string id) => id.EndsWith(KeepsakeMark, StringComparison.Ordinal);
        // Ring, neck, back, waist, bracer and feet.
        private static readonly int[] SecretKinds = { 12, 13, 14, 15, 11, 8 };

        internal static bool IsSecretId(string id) => id != null && id.StartsWith(SecretPrefix, StringComparison.Ordinal);

        private static bool DecodeSecret(string id, out string scene, out int tier, out string templateId)
        {
            scene = templateId = null; tier = -1;
            if (!IsSecretId(id)) return false;
            if (IsKeepsake(id)) id = id.Substring(0, id.Length - KeepsakeMark.Length);
            var parts = id.Substring(SecretPrefix.Length).Split('_');
            if (parts.Length != 3 || parts[0] != StoryPlace && SecretBosses.In(parts[0]) == null || !Read(parts[1], 0, TierNames.Length, out tier)) return false;
            try { templateId = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])); }
            catch (FormatException) { return false; }
            scene = parts[0];
            return true;
        }

        // The place decides what kind of item it is, so later additions go to the end: relics already found must not change.
        private static int SecretPlace(string scene) => scene == StoryPlace ? 41 : SecretBosses.Scenes.OrderBy(name => DungeonClear.IsRaid(name)).ThenBy(name => name, StringComparer.Ordinal).ToList().IndexOf(scene);
        private static int SecretKind(string scene, bool keepsake) => scene == StoryPlace ? 13 : SecretKinds[(SecretPlace(scene) + (keepsake ? 3 : 0)) % SecretKinds.Length];

        private static readonly Dictionary<(string Scene, int Tier), Item> secretRelics = new Dictionary<(string, int), Item>();

        internal static Item SecretRelic(string scene, int tier)
        {
            if (secretRelics.TryGetValue((scene, tier), out var known) && known != null) return known;
            return secretRelics[(scene, tier)] = MakeSecretRelic(scene, tier, false);
        }

        private static readonly Dictionary<(string Scene, int Tier), Item> keepsakes = new Dictionary<(string, int), Item>();

        internal static Item Keepsake(string scene, int tier)
        {
            if (keepsakes.TryGetValue((scene, tier), out var known) && known != null) return known;
            return keepsakes[(scene, tier)] = MakeSecretRelic(scene, tier, true);
        }

        private static Item MakeSecretRelic(string scene, int tier, bool keepsake)
        {
            if (scene != StoryPlace && SecretBosses.In(scene) == null || !LoadTemplates(GameData.ItemDB)) return null;
            var kind = TemplateFor(SecretKind(scene, keepsake));
            if (kind == null) return null;
            var template = kind;
            if (tier <= 0) template = NormalTemplate(kind, scene);
            return ResolveSecret(GameData.ItemDB, FormattableString.Invariant(
                $"{SecretPrefix}{scene}_{Mathf.Clamp(tier, 0, TierNames.Length)}_{Convert.ToBase64String(Encoding.UTF8.GetBytes(template.Id))}{(keepsake ? KeepsakeMark : "")}"));
        }

        // The game's own item of this kind nearest the zone's level.
        private static Item NormalTemplate(Item kind, string scene)
        {
            if (kind == null) return null;
            int level = LevelOf(scene);
            return currentDatabase.ItemDB.Where(item => Gear(item) && item.ItemIcon != null && item.ItemLevel > 0 && !item.Unique && !item.Relic && SameKind(item, kind))
                .OrderBy(item => Math.Abs(item.ItemLevel - level)).ThenBy(item => item.Id, StringComparer.Ordinal).FirstOrDefault() ?? kind;
        }

        private static Item ResolveSecret(ItemDatabase database, string id)
        {
            if (!DecodeSecret(id, out string scene, out int tier, out string templateId) || !LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var template = database.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == templateId);
            if (!Gear(template)) return null;
            var secret = SecretBosses.In(scene);
            bool keepsake = IsKeepsake(id), story = scene == StoryPlace;
            int gear = SecretKind(scene, keepsake), place = SecretPlace(scene) + (keepsake ? 17 : 0);
            string zone = TravelZones.Find(scene)?.Name ?? scene;
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = story ? "The Lamplighter's Last Lamp" : keepsake ? $"Keepsake of {zone}" : $"{secret.Relic} {Bases[gear].Name}";
            float hue = Mathf.Repeat(place * .381966f, 1f);
            Color main = Color.HSVToRGB(hue, .75f, .95f), second = Color.HSVToRGB(Mathf.Repeat(hue + .45f, 1f), .6f, .9f);
            var charmPool = Charms();
            var charm = charmPool.Length == 0 ? null : charmPool[(place * 11 + 5) % charmPool.Length];
            var model = tier > 0 && HeldKind(template) ? HeldModelAt(template, tier, place, 3) : HeldModel(template, place, 3);
            if (HeldKind(template)) SetHeldTint(id, main, second, .15f, .5f);
            item.EquipmentToActivate = model.EquipmentToActivate;
            item.ItemIcon = KrakengardArt.Fused($"{id}_icon", model.ItemIcon, charm, main, second, place % 2 == 0,
                new KrakengardRelicProfile(0, Math.Max(1, tier), 0, gear, true), Math.Max(1, tier)) ?? template.ItemIcon;
            item.Lore = story ? "Aldermere\nIt was carried through nine worlds without a flame. It burns now." : $"{zone} · {(tier > 0 ? $"Dungeon Tier {tier} · " : "")}" + (keepsake ? "Zone keepsake\nGiven once, to those who finished its journal" : $"Secret relic\nCarried only by {secret.Full}");
            DressRelic(item, template, gear, tier, Array.Find(Tables, table => table.Scene == scene)?.BudgetScale ?? .45f + .046f * (story ? StoryLevel : LevelOf(scene)), keepsake || story ? KeepsakeBudget : 1f);
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        // Stats, price and who may wear it, the same way for relics, keepsakes and trophies.
        private const float TrophyAttributes = .55f;
        private static void DressRelic(Item item, Item template, int gear, int tier, float zoneScale, float share)
        {
            item.Unique = item.Relic = item.NoTradeNoDestroy = item.PlayerCannotSell = item.SimPlayersCantGet = false;
            item.RareItem = true;
            if (templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone)) item.Classes = everyone.Classes.ToList();
            item.ItemEffectOnClick = item.WornEffect = item.Aura = null;
            item.ItemSkillUse = null;
            float budget = (tier > 0 ? Budget(tier, true) * SecretTierBudget * zoneScale : SecretBudget) * share;
            int Scale(int value) => value <= 0 ? value : Math.Max(value + 1, Mathf.RoundToInt(value * budget));
            int Resist(int value) => tier > 0 ? ResistBudget(value, tier, true, zoneScale) : Scale(value);
            int defense = Math.Max(0, tier - 2);
            item.HP = tier > 0 ? Scale(template.HP + 14) + Mathf.RoundToInt((Defensive(gear) ? defense * (9 + 2 * defense) : 4 * defense) * zoneScale)
                : Scale(template.HP) + 5 + template.ItemLevel;
            item.Mana = tier > 0 ? Scale(template.Mana + 12) : Scale(template.Mana) + 5 + template.ItemLevel;
            item.AC = tier > 0 ? Scale(template.AC + 3) + (Defensive(gear) ? Mathf.RoundToInt(3 * defense * zoneScale) : 0) : Scale(template.AC);
            // Every attribute a little, so the relic serves any class.
            int extra = tier > 0 ? 2 : 1 + template.ItemLevel / 12;
            int Attribute(int value) => tier > 0 ? Scale(value + extra) : Scale(value) + extra;
            item.Str = Attribute(template.Str);
            item.End = Attribute(template.End);
            item.Dex = Attribute(template.Dex);
            item.Agi = Attribute(template.Agi);
            item.Int = Attribute(template.Int);
            item.Wis = Attribute(template.Wis);
            item.Cha = Attribute(template.Cha);
            item.Res = Scale(template.Res);
            item.MR = Resist(template.MR);
            item.ER = Resist(template.ER);
            item.PR = Resist(template.PR);
            item.VR = Resist(template.VR);
            item.ItemValue = Mathf.Max(1, Mathf.RoundToInt(template.ItemValue * (tier > 0 ? PriceBudget(tier, true) * zoneScale : SecretBudget * 2f)));
        }

        // Four different affixes, the same for a zone at every tier.
        private static (Affix Affix, float Amount)[] SecretAffixes(string id)
        {
            if (!DecodeSecret(id, out string scene, out int tier, out _)) return Array.Empty<(Affix, float)>();
            bool keepsake = IsKeepsake(id);
            var random = new System.Random(DungeonContracts.StableHash((keepsake ? "keepsake " : "relic ") + scene));
            // Life steal and pets do not suit everyone.
            return AffixPool.Where(affix => affix.Hook != AffixHook.Pet && !(affix.Hook == AffixHook.Enchant && affix.Enchant == EquipmentEnchantments.Kind.Vampiric))
                .OrderBy(_ => random.Next()).Take(keepsake ? 5 : 4).Select(affix => (affix, AffixAmount(affix, tier, true))).ToArray();
        }

        private static int SecretRarity(Item item) => item?.Id != null && DecodeSecret(EquipmentEnchantments.OriginalId(item), out _, out int tier, out _) ? Math.Max(3, tier + 1) : 0;
        private static int SecretTier(Item item) => DecodeSecret(EquipmentEnchantments.OriginalId(item), out _, out int tier, out _) ? tier : 0;
    }
}
