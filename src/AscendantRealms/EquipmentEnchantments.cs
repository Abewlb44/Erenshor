using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class EquipmentEnchantments
    {
        // Saved items encode the numeric position. Append new affixes to preserve existing IDs.
        internal enum Kind
        {
            Arcane, Rejuvenating, Fortified, Mindful, Vampiric, Swiftcast, Guardian, Beastmaster, Precise, Spiritual,
            Quickstrike, Vicious, Spellward, Elementward, Antivenom, Voidward, Fleet,
            Siphoning, Restoring, Hamstring, Steadfast, Farcast, Vitality, Reservoir,
            Striking, Plated, Resonant, Assault, Spellwoven, Lingering, Forceful, SpellPrecision, Withering, SpellFerocity,
            Holy, Haste,
            Stormbound, Blazing, Frostbound, Tidal, Venomous, Astral, Eldritch, Abyssal, Sanguine, Primal, Empowered, Focused,
            Piercing, Unravelling, Flurry, Fateful, Brisk, Ironclad, Bulwark, Elusive, Thorned, Prismatic,
            Renewing, Merciful, Thrifty, Packguard, Hearty, Feral, Savage, Rending, Leeching, Auric, Learned, Enduring, Defiant
        }
        internal const string EssenceId = "ar_enchanting_essence";
        internal const int MaxTier = 10;
        private const string Prefix = "ar_ench_";
        private static readonly string[] Effects = { "spell damage", "healing", "maximum HP", "maximum mana",
            "life steal on weapon hits", "cast speed", "damage reduction for you and your companion", "companion damage", "critical chance", "mana regeneration",
            "weapon haste", "critical damage", "magic resistance", "elemental resistance", "poison resistance",
            "void resistance", "movement speed", "mana per damaging weapon hit", "health per damaging melee hit",
            "movement slow for 3s on melee hit", "chance to resist stuns", "targeted spell range",
            "maximum health", "maximum mana", "flat weapon damage", "AC", "Resonance (RES)", "ATK",
            "buff potency", "buff duration", "physical damage", "spell critical chance", "damage over time", "spell critical damage",
            "of each weapon hit dealt again as holy damage", "attack and cast speed" };
        private static readonly Kind[] Kinds = (Kind[])Enum.GetValues(typeof(Kind));
        private static readonly Dictionary<string, Item> Variants = new Dictionary<string, Item>(StringComparer.Ordinal);
        private static Item essence;
        private static Sprite essenceIcon;
        private static readonly float[] Totals = new float[Kinds.Length];
        private static Inventory equippedInventory;
        private static int equippedFrame = -1;

        // Balance: every enchantment draws on one power curve per tier, scaled by what one point of its stat is worth
        // compared with one point of damage. A weight of 1 means "+1% damage"; haste and crit chance are capped stats
        // worth less per point than damage for most builds, and crit damage only pays off on the share of hits that
        // crit, so each gets the weight that makes a tier of it roughly as strong as a tier of Arcane or Forceful.
        // Values show before each stat's own diminishing returns. Saved items store only kind and tier, so changing
        // these numbers updates every enchanted item.
        private static readonly float[] Power = { 0, 6, 11, 17, 24, 34, 37, 42, 47, 53, 60 };

        internal static float Weight(Kind kind)
        {
            if (ExtraOf(kind) is Extra extra) return extra.Weight;
            switch (kind)
            {
                case Kind.Arcane:
                case Kind.Rejuvenating:
                case Kind.Fortified:
                case Kind.Mindful:
                case Kind.Beastmaster:
                case Kind.Withering:
                case Kind.Spellwoven:
                case Kind.Lingering: return 1f;
                case Kind.Vicious:
                case Kind.SpellFerocity: return 1f;   // crit damage, multiplies only critical hits
                case Kind.Forceful:
                case Kind.Holy: return .9f;
                case Kind.Spiritual: return .8f;
                case Kind.Vampiric: return .6f;
                case Kind.Quickstrike:
                case Kind.Swiftcast: return .4f;      // one speed, against a 45% soft cap
                case Kind.Haste: return .36f;         // both speeds, so a little less of each
                case Kind.Precise:
                case Kind.SpellPrecision:
                case Kind.Guardian: return .4f;
                case Kind.Spellward:
                case Kind.Elementward:
                case Kind.Antivenom:
                case Kind.Voidward: return .3f;       // resistances taper from the first point
                case Kind.Restoring: return .4f;
                case Kind.Striking:
                case Kind.Resonant:
                case Kind.Assault: return .33f;
                case Kind.Fleet:
                case Kind.Hamstring:
                case Kind.Steadfast:
                case Kind.Farcast: return .3f;
                case Kind.Siphoning: return .18f;
                case Kind.Plated: return .66f;
                case Kind.Vitality:
                case Kind.Reservoir: return 3.3f;
                default: return .4f;
            }
        }

        internal static float Percent(Kind kind, int tier)
        {
            if (tier < 1 || tier > MaxTier) return 0f;
            float value = Power[tier] * Weight(kind);
            switch (kind)
            {
                case Kind.Vitality:
                case Kind.Reservoir:
                case Kind.Plated:
                case Kind.Striking:
                case Kind.Resonant:
                case Kind.Assault:
                case Kind.Spellward:
                case Kind.Elementward:
                case Kind.Antivenom:
                case Kind.Voidward:
                case Kind.Restoring: return Mathf.Max(1f, Mathf.Round(value));
                case Kind.Siphoning: return Mathf.Round(value * 4f) / 4f;
                case Kind.Unravelling:
                case Kind.Thorned:
                case Kind.Prismatic: return Mathf.Max(1f, Mathf.Round(value));
                default: return Mathf.Round(value * 2f) / 2f;
            }
        }

        internal static string Name(Kind kind) => kind switch
        {
            Kind.SpellPrecision => "Spell Precision",
            Kind.SpellFerocity => "Spell Ferocity",
            _ => kind.ToString()
        };

        // What the enchantment gives on an item of this fusion rank.
        internal static float RankedPercent(Kind kind, int tier, int rank, int hands = 1) => Percent(kind, tier) * hands * EquipmentFusion.Power(rank);

        // A two-handed weapon takes both hands, so its enchantments count twice: as much as two enchanted one-handers.
        internal static int Hands(Item item) => item != null && (item.ThisWeaponType == Item.WeaponType.TwoHandMelee
            || item.ThisWeaponType == Item.WeaponType.TwoHandStaff || item.ThisWeaponType == Item.WeaponType.TwoHandBow) ? 2 : 1;

        internal static string Description(Kind kind, int tier, int rank = 0, int hands = 1)
        {
            bool flat = IsFlat(kind);
            string effect = EffectOf(kind);
            float amount = RankedPercent(kind, tier, rank, hands);
            if (kind == Kind.Siphoning && amount % 1f != 0f) effect += " on average";
            return $"{Name(kind)} {Roman(tier)} · +{amount:0.##}{(flat ? "" : "%")} {effect}";
        }

        // One stat line for a dungeon affix of this kind: the amount with its unit and what it does.
        internal static string AffixSummary(Kind kind, float amount)
        {
            return $"+{amount.ToString("0.##", CultureInfo.InvariantCulture)}{(IsFlat(kind) ? "" : "%")} {EffectOf(kind)}";
        }

        internal static string ItemStatClarification(Kind kind)
        {
            if (ExtraOf(kind) is Extra extra) return extra.Note;
            switch (kind)
            {
                case Kind.Arcane: return $"Damage over time uses {WorldrootGameplay.PeriodicSpellPowerPercent}% of this bonus. Direct heals and healing over time use one-third of this bonus.";
                case Kind.Rejuvenating: return "Applies to direct heals and healing-over-time ticks.";
                case Kind.Vampiric:
                case Kind.Siphoning: return "Triggers on damaging melee, bow, and wand hits.";
                case Kind.Precise: return "Healing critical chance uses one quarter of this bonus.";
                case Kind.SpellPrecision: return "Increases the chance for damaging spells and damage-over-time ticks to critically hit.";
                case Kind.SpellFerocity: return "Increases critical damage from direct spells and spell damage-over-time ticks.";
                case Kind.Withering: return "Adds its full bonus to damage-over-time ticks.";
                case Kind.Holy: return "Damaging melee and bow hits deal this share of the damage again as holy (magic) damage.";
                case Kind.Haste: return "Speeds up weapon swings and shortens spell cast times. Stacks with Quickstrike and Swiftcast.";
                case Kind.Vicious: return "Increases damage on weapon, spell, and damage-over-time critical hits.";
                case Kind.Hamstring: return "Applies to susceptible enemies.";
                case Kind.Striking: return "Adds weapon damage to successful melee and bow hits, and contributes to physical spells.";
                case Kind.Forceful: return "Increases physical damage dealt with weapons and physical spells.";
                case Kind.Plated:
                case Kind.Resonant: return "The amount in brackets is added when equipped.";
                case Kind.Assault: return "ATK reduces the target's armor mitigation. Equipped bonuses combine before diminishing returns.";
                case Kind.Quickstrike: return "Applies to weapon swing speed.";
                case Kind.Fleet:
                case Kind.Restoring:
                case Kind.Steadfast:
                case Kind.Farcast: return "Listed values are before diminishing returns. Equipped bonuses combine first.";
                case Kind.Spellwoven: return "Strengthens temporary stat buffs and protective effects you cast.";
                case Kind.Lingering: return "Extends temporary stat buffs and protective effects you cast.";
                default: return "";
            }
        }

        internal static string DescribeItemSecondary(Item item, int quality, Kind kind, int tier)
        {
            int rank = Math.Max(0, EquipmentFusion.RankOf(quality));
            var stat = SecondaryItemStat(item, quality, kind, tier);
            if (stat.Field != null)
                return $"{Name(kind)} {Roman(tier)} · {EffectOf(kind)} {BracketedStat(stat.Base, stat.Bonus, stat.Unit)}";
            if (kind == Kind.Assault)
            {
                float raw = RankedPercent(kind, tier, rank, Hands(item));
                int applied = Mathf.RoundToInt(StackedBonus(kind, raw));
                if (applied != Mathf.RoundToInt(raw))
                    return $"{Name(kind)} {Roman(tier)} · +{raw:0.##} base {EffectOf(kind)} (+{applied} worn alone)";
            }
            return Description(kind, tier, rank, Hands(item));
        }

        internal static string BracketedStat(int basis, int bonus, string unit = "")
        {
            string value = $"{(unit.Length > 0 && basis > 0 ? "+" : "")}{basis}{unit}";
            return bonus == 0 ? value : $"{value} ({(bonus > 0 ? "+" : "")}{bonus}{unit})";
        }

        internal static (string Field, int Base, int Bonus, string Unit) SecondaryItemStat(Item item, int quality, Kind kind, int tier)
        {
            int onItem = Mathf.RoundToInt(Percent(kind, tier)) * Hands(item);
            int bonus = Mathf.RoundToInt(RankedPercent(kind, tier, Math.Max(0, EquipmentFusion.RankOf(quality)), Hands(item)));
            switch (kind)
            {
                case Kind.Plated:
                    int ac = item.CalcAC(item.AC - onItem, quality);
                    return ("AC", ac, item.CalcAC(item.AC, quality) - ac, "");
                case Kind.Resonant:
                    int res = item.CalcRes(item.Res - onItem, quality);
                    return ("Res", res, item.CalcRes(item.Res, quality) - res, "");
                case Kind.Vitality: return ("HP", item.CalcACHPMC(item.HP, quality), bonus, "");
                case Kind.Reservoir: return ("Mana", item.CalcACHPMC(item.Mana, quality), bonus, "");
                case Kind.Striking: return ("DMGNum", item.CalcDmg(item.WeaponDmg, quality), bonus, "");
                case Kind.Spellward: return ("MR", item.CalcResists(item.MR, quality), bonus, "%");
                case Kind.Elementward: return ("ER", item.CalcResists(item.ER, quality), bonus, "%");
                case Kind.Antivenom: return ("PR", item.CalcResists(item.PR, quality), bonus, "%");
                case Kind.Voidward: return ("VR", item.CalcResists(item.VR, quality), bonus, "%");
                default: return default;
            }
        }

        private static readonly string[] TierNames = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };
        internal static string Roman(int tier) => TierNames[tier];
        private static readonly int[] EssenceByTier = { 1, 1, 2, 4, 8, 16, 20, 24, 28, 32, 36 };
        internal static int EssenceCost(int tier) => EssenceByTier[tier];
        private static readonly int[] GoldByTier = { 15, 25, 100, 250, 500, 1000, 1500, 2250, 3250, 4500, 6000 };
        internal static int GoldCost(int tier) => GoldByTier[tier];
        private static bool IsNativeId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 15 && id.All(ch => ch >= '0' && ch <= '9');

        // This mod's own gear has underscores in its ids, so an enchanted piece carries them encoded.
        private const char Encoded = 'x';
        private static readonly Dictionary<string, string> EncodedIds = new Dictionary<string, string>(StringComparer.Ordinal);

        private static string EncodeOriginal(string id) => IsNativeId(id) ? id : Encoded + Convert.ToBase64String(Encoding.UTF8.GetBytes(id));

        private static string DecodeOriginal(string text)
        {
            if (IsNativeId(text)) return text;
            if (text.Length < 2 || text[0] != Encoded) return null;
            if (EncodedIds.TryGetValue(text, out string known)) return known;
            string id = null;
            try { id = Encoding.UTF8.GetString(Convert.FromBase64String(text.Substring(1))); }
            catch (FormatException) { }
            return EncodedIds[text] = DungeonLoot.IsGearId(id) ? id : null;
        }

        internal static string VariantId(string original, Kind kind, int tier) =>
            FormattableString.Invariant($"{Prefix}{EncodeOriginal(original)}_{(int)kind}_{tier}");

        internal static string AffixId(string original, Kind kind, int tier, Primary primary, string spellId) =>
            FormattableString.Invariant($"{VariantId(original, kind, tier)}_{(int)primary}_{spellId}");

        internal static bool Decode(string id, out string original, out Kind kind, out int tier) =>
            ReadAffixes(id, out original, out kind, out tier, out _, out _);

        internal static bool ReadAffixes(string id, out string original, out Kind kind, out int tier,
            out Primary primary, out string spellId)
        {
            original = null;
            kind = default;
            tier = 0;
            primary = Primary.None;
            spellId = null;
            if (id == null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var parts = id.Substring(Prefix.Length).Split(new[] { '_' }, 5);
            string source = parts.Length == 3 || parts.Length == 5 ? DecodeOriginal(parts[0]) : null;
            if (source == null
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= Kinds.Length
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedTier)
                || parsedTier < 1 || parsedTier > MaxTier) return false;
            if (parts.Length == 5)
            {
                if (!int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int stat)
                    || stat > (int)Primary.Charisma || parts[4].Length != 0 && !ValidSpellId(parts[4])) return false;
                primary = (Primary)stat;
                if (parts[4].Length != 0) spellId = parts[4];
            }
            original = source;
            kind = (Kind)index;
            tier = parsedTier;
            return true;
        }

        internal static string OriginalId(Item item) => Decode(item.Id, out string id, out _, out _) ? id : item.Id;
        internal static bool IsEnchanted(Item item) => item != null && Decode(item.Id, out _, out _, out _);

        internal static bool Eligible(Item item)
        {
            if (item == null || item.Stackable) return false;
            string id = OriginalId(item);
            if (!IsNativeId(id) && !DungeonLoot.IsGearId(id)) return false;
            int slot = Convert.ToInt32(item.RequiredSlot);
            return slot >= 1 && slot <= 15 && Options(item).Any();
        }

        internal static IEnumerable<Kind> Options(Item item) => Kinds.Where(kind => CanApply(item, kind));

        private static bool CanApply(Item item, Kind kind)
        {
            if (ExtraOf(kind) is Extra extra) return Fits(extra, item);
            int slot = Convert.ToInt32(item.RequiredSlot);
            bool weapon = slot >= 13 && slot <= 15;
            var piece = (Item.SlotType)slot;
            switch (kind)
            {
                case Kind.Arcane: return weapon || slot == 1 || slot == 2;
                case Kind.Rejuvenating: return weapon || slot == 2 || slot == 7;
                case Kind.Fortified: return slot == 3 || slot == 10 || slot == 12 || piece == Item.SlotType.Arm;
                case Kind.Mindful: return slot == 1 || slot == 2 || slot == 7 || piece == Item.SlotType.Arm;
                case Kind.Vampiric: return weapon;
                case Kind.Swiftcast: return weapon || slot == 5 || slot == 8;
                case Kind.Guardian: return slot == 3 || slot == 4 || slot == 10 || slot == 11 || slot == 14;
                case Kind.Beastmaster: return weapon || slot == 2 || slot == 4;
                case Kind.Precise: return weapon || slot == 8 || slot == 6;
                case Kind.Spiritual: return slot == 6 || slot == 7 || slot == 9 || slot == 11 || slot == 12;
                case Kind.Quickstrike: return weapon || piece == Item.SlotType.Hand;
                case Kind.Vicious: return piece == Item.SlotType.Primary || piece == Item.SlotType.PrimaryOrSecondary;
                case Kind.Spellward: return piece == Item.SlotType.Head || piece == Item.SlotType.Chest || piece == Item.SlotType.Arm;
                case Kind.Elementward: return piece == Item.SlotType.Shoulder || piece == Item.SlotType.Back || piece == Item.SlotType.Arm;
                case Kind.Antivenom: return piece == Item.SlotType.Bracer || piece == Item.SlotType.Foot || piece == Item.SlotType.Arm;
                case Kind.Voidward: return piece == Item.SlotType.Neck || piece == Item.SlotType.Waist || piece == Item.SlotType.Arm;
                case Kind.Fleet: return piece == Item.SlotType.Foot;
                case Kind.Siphoning: return piece == Item.SlotType.Primary || piece == Item.SlotType.PrimaryOrSecondary;
                case Kind.Restoring: return piece == Item.SlotType.Secondary || piece == Item.SlotType.Ring;
                case Kind.Hamstring: return weapon;
                case Kind.Steadfast: return piece == Item.SlotType.Chest || piece == Item.SlotType.Leg;
                case Kind.Farcast: return piece == Item.SlotType.Head || piece == Item.SlotType.Neck;
                case Kind.Vitality: return piece == Item.SlotType.Chest || piece == Item.SlotType.Leg || piece == Item.SlotType.Waist;
                case Kind.Reservoir: return piece == Item.SlotType.Head || piece == Item.SlotType.Neck || piece == Item.SlotType.Ring;
                case Kind.Striking: return weapon && item.WeaponDmg > 0 && !item.Shield && !item.IsWand;
                case Kind.Forceful: return piece == Item.SlotType.Hand || weapon && item.WeaponDmg > 0 && !item.Shield && !item.IsWand;
                case Kind.Plated: return piece == Item.SlotType.Chest || piece == Item.SlotType.Leg || weapon && item.Shield;
                case Kind.Resonant: return piece == Item.SlotType.Neck || piece == Item.SlotType.Primary || piece == Item.SlotType.PrimaryOrSecondary;
                case Kind.Assault: return piece == Item.SlotType.Hand || weapon && item.WeaponDmg > 0 && !item.Shield;
                case Kind.Spellwoven: return piece == Item.SlotType.Neck || piece == Item.SlotType.Shoulder;
                case Kind.Lingering: return piece == Item.SlotType.Back || piece == Item.SlotType.Waist;
                case Kind.SpellPrecision: return piece == Item.SlotType.Head || piece == Item.SlotType.Neck;
                case Kind.SpellFerocity: return piece == Item.SlotType.Head || piece == Item.SlotType.Neck;
                case Kind.Withering: return piece == Item.SlotType.Back || piece == Item.SlotType.Bracer;
                case Kind.Holy: return weapon && item.WeaponDmg > 0 && !item.Shield && !item.IsWand || piece == Item.SlotType.Hand || piece == Item.SlotType.Ring;
                case Kind.Haste: return piece == Item.SlotType.Hand || piece == Item.SlotType.Bracer || piece == Item.SlotType.Ring || piece == Item.SlotType.Neck;
                default: return false;
            }
        }

        internal static Item Essence()
        {
            if (essence != null) return essence;
            if (essenceIcon == null) essenceIcon = LoadEssenceIcon();
            essence = ScriptableObject.CreateInstance<Item>();
            essence.hideFlags = HideFlags.HideAndDontSave;
            essence.name = essence.ItemName = "Enchanting Essence";
            essence.Id = EssenceId;
            essence.ItemIcon = essenceIcon;
            // Native inventory placement checks Classes even when the destination is a backpack slot.
            essence.Classes = new List<Class>();
            essence.Stackable = true;
            essence.PlayerCannotSell = true;
            essence.Lore = "Spent with gold at the Enchanter’s Altar.";
            return essence;
        }

        private static Sprite LoadEssenceIcon()
        {
            using (var stream = typeof(EquipmentEnchantments).Assembly.GetManifestResourceStream("AscendantRealms.EnchantingEssence.png"))
            using (var bytes = new MemoryStream())
            {
                if (stream == null) throw new InvalidOperationException("The Enchanting Essence icon is missing.");
                stream.CopyTo(bytes);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    { name = "Enchanting Essence", hideFlags = HideFlags.HideAndDontSave };
                if (!ImageConversion.LoadImage(texture, bytes.ToArray(), true))
                {
                    UnityEngine.Object.Destroy(texture);
                    throw new InvalidOperationException("The Enchanting Essence icon could not be decoded.");
                }
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Bilinear;
                var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f),
                    64f, 0, SpriteMeshType.FullRect);
                sprite.name = "Enchanting Essence";
                sprite.hideFlags = HideFlags.HideAndDontSave;
                return sprite;
            }
        }

        internal static bool TryResolve(ItemDatabase database, string id, out Item result)
        {
            result = null;
            if (!ReadAffixes(id, out string original, out var kind, out int tier, out var primary, out string spellId)) return false;
            if (Variants.TryGetValue(id, out result) && result != null) return true;
            var template = database.GetItemByID(original);
            if (template == null || template.Id != original || !Eligible(template)
                || !CanApply(template, kind)) return false;
            result = UnityEngine.Object.Instantiate(template);
            result.Id = id;
            result.hideFlags = HideFlags.HideAndDontSave;
            int hands = Hands(template);
            ApplyPrimary(result, primary, tier, hands);
            int points = Mathf.RoundToInt(Percent(kind, tier)) * hands;
            if (kind == Kind.Plated) result.AC += points;
            if (kind == Kind.Resonant) result.Res += points;
            result.name = result.ItemName = template.ItemName + EnchantedNameSuffix(kind, tier);
            result.Lore = (template.Lore + "\n\n" + AffixLore(kind, tier, primary, spellId, hands)).Trim();
            Variants[id] = result;
            return true;
        }

        internal static IEnumerable<ItemIcon> Gear(Inventory inventory) => inventory == null ? Enumerable.Empty<ItemIcon>()
            : inventory.StoredSlots.Concat(inventory.EquipmentSlots)
                .Where(slot => slot != null && slot != GameData.ItemOnCursor && Eligible(slot.MyItem)).Distinct();

        private static IEnumerable<ItemIcon> MaterialStacks(Inventory inventory, string id) => inventory == null ? Enumerable.Empty<ItemIcon>()
            : inventory.StoredSlots.Where(slot => slot != null && slot != GameData.ItemOnCursor && slot.MyItem != null
                && slot.MyItem.Id == id && slot.Quantity > 0);

        internal static int CountEssence(Inventory inventory) => CountMaterial(inventory, EssenceId);

        internal static bool SpendEssence(Inventory inventory, int amount) => SpendMaterial(inventory, EssenceId, amount);

        internal static bool SpendMaterial(Inventory inventory, string id, int amount)
        {
            if (inventory == null || CountMaterial(inventory, id) < amount) return false;
            foreach (var slot in MaterialStacks(inventory, id).ToArray())
            {
                int spent = Math.Min(amount, slot.Quantity);
                amount -= spent;
                if (slot.Quantity > spent) slot.Quantity -= spent;
                else { slot.MyItem = inventory.Empty; slot.Quantity = 1; }
                if (amount == 0) break;
            }
            inventory.UpdatePlayerInventory();
            return true;
        }

        internal static int CountMaterial(Inventory inventory, string id) => MaterialStacks(inventory, id).Sum(slot => slot.Quantity);

        internal static bool Change(Inventory inventory, ItemIcon slot, Kind kind, int tier, out string message, bool random = false)
            => ChangeAffixes(inventory, slot, kind, tier, Primary.None, false, out message, random);

        internal static bool Reroll(Inventory inventory, ItemIcon slot, bool tertiary, out string message)
        {
            message = "Select enchanted equipment.";
            return slot != null && slot.MyItem != null
                && ReadAffixes(slot.MyItem.Id, out _, out var kind, out int tier, out var primary, out _)
                && ChangeAffixes(inventory, slot, kind, tier, tertiary ? Primary.None : RollPrimary(primary), tertiary, out message);
        }

        private static bool ChangeAffixes(Inventory inventory, ItemIcon slot, Kind kind, int tier,
            Primary rolledPrimary, bool rerollSpell, out string message, bool random = false)
        {
            message = "Choose an eligible piece of equipment.";
            if (!FusionTestSession.IsActive(GameData.PlayerStats) || inventory == null || inventory != GameData.PlayerInv
                || slot == null || !Gear(inventory).Contains(slot)) return false;
            if (GameData.InCombat && inventory.EquipmentSlots.Contains(slot))
            {
                message = "Leave combat before enchanting equipped gear.";
                return false;
            }
            Item before = slot.MyItem;
            bool enchanted = ReadAffixes(before.Id, out string original, out var current, out int oldTier, out var primary, out string spellId);
            message = "That enchantment is unavailable for this slot.";
            bool upgrade = enchanted && kind == current && tier == oldTier + 1;
            bool reroll = enchanted && tier == oldTier && (kind != current || rolledPrimary != Primary.None || rerollSpell);
            if (!(tier == 0 ? enchanted : tier >= 1 && tier <= MaxTier && CanApply(before, kind)
                && (upgrade || reroll || (!enchanted && tier == 1)))) return false;
            bool replace = reroll && kind != current && !random;
            int essenceCost = replace ? ReplaceEssence(tier) : EssenceCost(tier);
            int goldCost = replace ? ReplaceGold(tier) : GoldCost(tier);
            string[] gems = replace ? ReplaceGems(tier) : upgrade && UpgradeGem(tier) is string needed ? new[] { needed } : Array.Empty<string>();
            var stacks = MaterialStacks(inventory, EssenceId).Select(part => (Slot: part, Item: part.MyItem, Before: part.Quantity)).ToArray();
            var gemStacks = gems.Select(gem => MaterialStacks(inventory, gem).FirstOrDefault()).Where(part => part != null)
                .Select(part => (Slot: part, Item: part.MyItem, Before: part.Quantity)).ToArray();
            message = $"Requires {essenceCost:N0} essence and {goldCost:N0} gold" + (gems.Length == 0 ? "." : $" plus one each of {string.Join(", ", gems.Select(GemName))}.");
            if (inventory.Gold < goldCost || stacks.Sum(part => part.Before) < essenceCost || gemStacks.Length < gems.Length) return false;
            var database = GameData.ItemDB;
            string id = original ?? before.Id;
            if (tier != 0)
            {
                if (rolledPrimary != Primary.None) primary = rolledPrimary;
                else if (primary == Primary.None && (!enchanted || upgrade)) primary = RollPrimary(Primary.None);
                if (rerollSpell || spellId == null && (!enchanted || upgrade))
                {
                    string rolled = RollSpell(spellId);
                    if (rerollSpell && rolled == spellId)
                    {
                        message = "No other eligible spell is available for this affix.";
                        return false;
                    }
                    spellId = rolled;
                }
            }
            string afterId = tier == 0 ? id : AffixId(id, kind, tier, primary, spellId);
            Item after = database.GetItemByID(afterId);
            if (after == null || after == inventory.Empty || after == before || after.Id != afterId)
            {
                message = "Could not load the enchanted item.";
                return false;
            }

            int initialGold = inventory.Gold;
            try
            {
                int remaining = essenceCost;
                foreach (var stack in stacks)
                {
                    if (remaining == 0) break;
                    int spent = Math.Min(remaining, stack.Before);
                    remaining -= spent;
                    int rest = stack.Before - spent;
                    stack.Slot.Quantity = rest == 0 ? 1 : rest;
                    if (rest == 0) stack.Slot.MyItem = inventory.Empty;
                }
                foreach (var gem in gemStacks)
                {
                    if (gem.Before == 1) gem.Slot.MyItem = inventory.Empty;
                    gem.Slot.Quantity = Math.Max(1, gem.Before - 1);
                }
                inventory.Gold -= goldCost;
                slot.MyItem = after;
                Invalidate();
                inventory.UpdatePlayerInventory();
                message = tier == 0 ? "Enchantment removed." : rerollSpell ? DescribeTertiary(spellId, tier, hands: Hands(after))
                    : rolledPrimary != Primary.None ? DescribePrimary(primary, tier, hands: Hands(after)) : Description(kind, tier, hands: Hands(after)) + " applied.";
                return true;
            }
            catch (Exception exception)
            {
                slot.MyItem = before;
                inventory.Gold = initialGold;
                foreach (var stack in stacks)
                {
                    stack.Slot.MyItem = stack.Item;
                    stack.Slot.Quantity = stack.Before;
                }
                foreach (var gem in gemStacks)
                {
                    gem.Slot.MyItem = gem.Item;
                    gem.Slot.Quantity = gem.Before;
                }
                Invalidate();
                try { inventory.UpdatePlayerInventory(); }
                catch (Exception refreshError) { Debug.LogError("[AscendantRealms] Restored enchant inventory could not redraw. " + refreshError); }
                Debug.LogError("[AscendantRealms] Enchanting was rolled back. " + exception);
                message = "The enchantment could not be applied.";
                return false;
            }
        }

        internal static void Invalidate() => equippedFrame = -1;

        // Use raw affix totals when the corresponding Atlas and gear stats share a curve.
        internal static float RawBonus(Stats stats, Kind kind) => RefreshBonuses(stats) ? Totals[(int)kind] : 0f;
        internal static float Bonus(Stats stats, Kind kind) => StackedBonus(kind, RawBonus(stats, kind));

        private static float StackedBonus(Kind kind, float total)
        {
            switch (kind)
            {
                case Kind.Fleet:
                case Kind.Hamstring:
                case Kind.Steadfast:
                case Kind.Farcast: return AtlasPassives.Taper(total, 5f, 10f);
                case Kind.Siphoning: return AtlasPassives.Taper(total, 3f, 3f);
                case Kind.Piercing:
                case Kind.Elusive:
                case Kind.Unravelling: return AtlasPassives.Taper(total, 10f, 15f);
                case Kind.Thorned:
                case Kind.Fateful:
                case Kind.Merciful:
                case Kind.Enduring:
                case Kind.Defiant:
                case Kind.Prismatic:
                case Kind.Focused:
                case Kind.Primal: return total;
                case Kind.Restoring:
                case Kind.Assault: return AtlasPassives.Taper(total, 7f, 7f);
                case Kind.Vicious:
                case Kind.SpellFerocity:
                case Kind.Haste:
                case Kind.Holy:
                case Kind.Quickstrike:
                case Kind.Precise:
                case Kind.Striking:
                case Kind.Vitality:
                case Kind.Reservoir: return total;
                default: return AtlasPassives.Taper(total, 18f, 40f);
            }
        }

        private static bool RefreshBonuses(Stats stats)
        {
            if (!FusionTestSession.IsActive(stats)) return false;
            var inventory = GameData.PlayerInv;
            if (inventory == null) return false;
            if (Time.frameCount != equippedFrame || inventory != equippedInventory)
            {
                equippedInventory = inventory;
                equippedFrame = Time.frameCount;
                Array.Clear(Totals, 0, Totals.Length);
                SpellPower.Clear();
                foreach (var slot in inventory.EquipmentSlots)
                    if (slot != null && slot.MyItem != null && ReadAffixes(slot.MyItem.Id, out _, out var active, out int tier, out _, out string spellId))
                    {
                        int rank = Math.Max(0, EquipmentFusion.RankOf(slot.Quantity)), hands = Hands(slot.MyItem);
                        Totals[(int)active] += RankedPercent(active, tier, rank, hands);
                        if (spellId != null)
                        {
                            SpellPower.TryGetValue(spellId, out int total);
                            SpellPower[spellId] = total + Mathf.RoundToInt(TertiaryAmount(tier) * hands * EquipmentFusion.Power(rank));
                        }
                    }
                DungeonLoot.AddAffixEnchantTotals(Totals);
            }
            return true;
        }

        internal static void Dispose()
        {
            foreach (var item in Variants.Values) if (item != null) UnityEngine.Object.Destroy(item);
            Variants.Clear();
            if (essence != null) UnityEngine.Object.Destroy(essence);
            essence = null;
            DisposeGems();
            tertiaryClass = null;
            tertiaryPool = Array.Empty<Spell>();
            if (essenceIcon != null)
            {
                UnityEngine.Object.Destroy(essenceIcon.texture);
                UnityEngine.Object.Destroy(essenceIcon);
                essenceIcon = null;
            }
            equippedInventory = null;
            Invalidate();
        }
    }
}
