using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // The items behind raid sets: which pieces belong to one, and each raid's relic.
    internal static partial class DungeonLoot
    {
        private const string RelicPrefix = "ar_rrelic_";
        internal const float RelicBudget = 1.1f;
        internal static bool IsRaidRelicId(string id) => id != null && id.StartsWith(RelicPrefix, StringComparison.Ordinal);

        // Armor for one of nine places. Weapons, shields, jewelry and belts stay free for other things.
        internal static readonly Item.SlotType[] SetSlots =
        {
            Item.SlotType.Head, Item.SlotType.Shoulder, Item.SlotType.Back, Item.SlotType.Chest, Item.SlotType.Arm, Item.SlotType.Bracer, Item.SlotType.Hand, Item.SlotType.Leg, Item.SlotType.Foot
        };

        internal static bool SetPiece(Item item, out RaidSets.Info set, out int tier)
        {
            set = null; tier = 0;
            if (item?.Id == null || Array.IndexOf(SetSlots, item.RequiredSlot) < 0) return false;
            if (!Decode(EquipmentEnchantments.OriginalId(item), out var table, out _, out tier, out _, out _) || !table.Raid) return false;
            return (set = RaidSets.Of(table.Scene)) != null;
        }

        private static bool DecodeRelic(string id, out RaidSets.Info set, out int tier)
        {
            set = null; tier = 0;
            if (!IsRaidRelicId(id)) return false;
            var parts = id.Substring(RelicPrefix.Length).Split('_');
            return parts.Length == 2 && Read(parts[1], 1, TierNames.Length, out tier) && (set = RaidSets.Of(parts[0])) != null;
        }
        internal static bool IsRaidRelic(Item item, out RaidSets.Info set, out int tier)
        {
            set = null; tier = 0;
            return item?.Id != null && DecodeRelic(EquipmentEnchantments.OriginalId(item), out set, out tier);
        }
        private static int RelicTier(Item item) => IsRaidRelic(item, out _, out int tier) ? tier : 0;

        internal static Item RaidRelic(string scene, int tier) => RaidSets.Of(scene) == null || tier < 1 ? null
            : ResolveRelic(GameData.ItemDB, FormattableString.Invariant($"{RelicPrefix}{scene}_{Math.Min(tier, TierNames.Length)}"));

        private static Item ResolveRelic(ItemDatabase database, string id)
        {
            if (!DecodeRelic(id, out var set, out int tier) || !LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var template = TemplateFor(set.RelicGear);
            if (template == null) return null;
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = set.Relic;
            var picture = database.ItemDB.FirstOrDefault(one => one != null && one.ItemName == set.RelicSource && one.ItemIcon != null)?.ItemIcon ?? template.ItemIcon;
            item.ItemIcon = KrakengardArt.Tinted(id + "_icon", picture, set.Dark, set.Light, .4f) ?? picture;
            item.Lore = $"{TravelZones.Find(set.Scene)?.Name ?? set.Scene} · Dungeon Tier {tier} · Raid relic\nCarried only by {RaidVows.LastBoss(set.Scene)}";
            item.Unique = item.Relic = item.NoTradeNoDestroy = item.PlayerCannotSell = false;
            item.SimPlayersCantGet = item.RareItem = true;
            if (templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone)) item.Classes = everyone.Classes.ToList();
            item.ItemEffectOnClick = item.WornEffect = item.Aura = null;
            item.ItemSkillUse = null;
            item.ItemLevel = 50 + tier;
            float budget = Budget(tier, true) * RelicBudget * RaidBudgetScale;
            int Scale(int value) => value <= 0 ? value : Math.Max(value + 1, Mathf.RoundToInt(value * budget));
            int Resist(int value) => ResistBudget(value + 1, tier, true, RaidBudgetScale);
            item.HP = Scale(template.HP + 14) + Mathf.RoundToInt(4 * Math.Max(0, tier - 2) * RaidBudgetScale);
            item.Mana = Scale(template.Mana + 12);
            item.AC = Scale(template.AC + 3);
            item.Str = Scale(template.Str + 2); item.End = Scale(template.End + 2); item.Dex = Scale(template.Dex + 2); item.Agi = Scale(template.Agi + 2);
            item.Int = Scale(template.Int + 2); item.Wis = Scale(template.Wis + 2); item.Cha = Scale(template.Cha + 2);
            item.Res = Scale(template.Res);
            item.MR = Resist(template.MR); item.ER = Resist(template.ER); item.PR = Resist(template.PR); item.VR = Resist(template.VR);
            item.ItemValue = Mathf.Max(1, Mathf.RoundToInt(Math.Max(250, template.ItemValue) * PriceBudget(tier, true) * RaidBudgetScale));
            var focus = RaidFocusOf(set);
            Shape(item, tier, focus.Attributes, focus.Health, focus.Mana, focus.Armor, focus.Resists);
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        // Five affixes, the same for a raid at every tier. Life steal and pets do not suit everyone.
        private static (Affix Affix, float Amount)[] RelicAffixes(string id)
        {
            if (!DecodeRelic(id, out var set, out int tier)) return Array.Empty<(Affix, float)>();
            var table = Array.Find(Tables, one => one.Scene == set.Scene);
            var random = new System.Random(DungeonContracts.StableHash("raid relic " + set.Scene));
            bool Suits(Affix affix) => affix.Hook != AffixHook.Pet && !(affix.Hook == AffixHook.Enchant && affix.Enchant == EquipmentEnchantments.Kind.Vampiric);
            // Three of what the raid is known for, and two others.
            var known = RaidFocusOf(set).Affixes.Where(Suits).OrderBy(_ => random.Next()).Take(3).ToArray();
            return known.Concat(AffixPool.Where(affix => Suits(affix) && Array.IndexOf(known, affix) < 0).OrderBy(_ => random.Next()).Take(2)).Select(affix => (affix, RaidStrength(table, AffixAmount(affix, tier, true)))).ToArray();
        }

        // --- One relic at a time ----------------------------------------------------------------------------------------------------

        private static void InstallRelics(Harmony harmony) => harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), "DoInitialChecks", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(DungeonLoot), nameof(OneRelic)));

        private static void OneRelic(ItemIcon __instance, ItemIcon ___SwapWith, ref bool __result)
        {
            if (!__result || ___SwapWith == null || GameData.PlayerInv == null) return;
            bool Worn(ItemIcon slot) => slot != null && slot.ThisSlotType != Item.SlotType.General && !slot.CosmeticOnly && GameData.PlayerInv.EquipmentSlots.Contains(slot);
            // Whichever of the two is put on by this move.
            var on = Worn(___SwapWith) && !Worn(__instance) ? __instance.MyItem : Worn(__instance) && !Worn(___SwapWith) ? ___SwapWith.MyItem : null;
            var place = Worn(___SwapWith) ? ___SwapWith : __instance;
            bool relic = IsRaidRelic(on, out _, out _), trophy = IsTrophy(on, out _, out _, out _);
            if (!relic && !trophy || GameData.PlayerInv.EquipmentSlots.All(slot => slot == null || slot == place || slot.CosmeticOnly
                || !(relic ? IsRaidRelic(slot.MyItem, out _, out _) : IsTrophy(slot.MyItem, out _, out _, out _)))) return;
            UpdateSocialLog.LogAdd($"Only one {(relic ? "raid relic" : "boss trophy")} can be worn. Take the other off first.", "yellow");
            __result = false;
        }
    }

    // What raids leave besides loot, for each character: marks to exchange, by raid and Heroic Tier, and how far each relic has
    // awakened by the vows kept against its owner.
    internal static class RaidVault
    {
        internal const int PiecePrice = 6, MarkPrice = 3, RelicPrice = 18;
        internal const float RelicChance = .25f;
        private static readonly int[] Needs = { 0, 2, 5, 9, 14 };
        private static readonly Dictionary<(string Scene, int Tier), int> marks = new Dictionary<(string, int), int>();
        private static readonly Dictionary<string, int> kept = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<string> unknown = new List<string>();
        private static string path;
        private static bool unread;

        internal static int Marks(string scene, int tier) => marks.TryGetValue((scene, tier), out int count) ? count : 0;
        internal static int Kept(string scene) => scene != null && kept.TryGetValue(scene, out int count) ? count : 0;
        internal static int Awakened(string scene) { int have = Kept(scene); return Needs.Count(need => have >= need); }
        // A relic wakes a step further every second tier, fully from Tier 8.
        internal static int StageCap(int tier) => Math.Min(RaidSets.Stages, 1 + tier / 2);
        internal static int TierFor(int stage) => Math.Max(1, (stage - 1) * 2);
        internal static int StageOf(string scene, int tier) => Math.Min(Awakened(scene), StageCap(tier));
        internal static int VowsLeft(string scene) { int stage = Awakened(scene); return stage >= RaidSets.Stages ? 0 : Needs[stage] - Kept(scene); }

        // About six marks for a whole raid, however many bosses it has. The last boss gives twice as many, and one for each vow.
        internal static int MarksFor(string scene, string boss, int vows)
        {
            int others = DungeonClear.RaidBossNames(scene).Count() - 1, each = Math.Max(1, Mathf.RoundToInt(6f / (others + 2)));
            return boss == RaidVows.LastBoss(scene) ? each * 2 + vows : each;
        }

        // Once for each boss in a visit, in every player's own game.
        internal static void BossFell(string scene, string boss, int tier)
        {
            if (RaidSets.Of(scene) == null || tier < 1 || !DungeonClear.RaidBossNames(scene).Contains(boss)) return;
            int count = MarksFor(scene, boss, RaidVows.Count(RaidVows.Sworn));
            tier = Math.Min(10, tier);
            marks[(scene, tier)] = Marks(scene, tier) + count;
            Save();
            UpdateSocialLog.LogAdd($"You receive {count} Tier {tier} raid mark{(count == 1 ? "" : "s")} of the {RaidSets.Of(scene).Name}. You have {Marks(scene, tier)}. Exchange them on a Contract Board.", "yellow");
        }

        internal static void VowsKept(string scene, int vows)
        {
            if (RaidSets.Of(scene) is not RaidSets.Info set || vows <= 0) return;
            int before = Awakened(scene);
            kept[scene] = Kept(scene) + vows;
            Save();
            if (Awakened(scene) > before) UpdateSocialLog.LogAdd($"{set.Relic} awakens further: {Awakened(scene)} of {RaidSets.Stages}.", "yellow");
        }

        // The last boss may carry its relic.
        internal static void AddReward(LootTable loot, Character defeated)
        {
            string scene = defeated != null ? defeated.gameObject.scene.name : null;
            int tier = HeroicRewards.ActiveTier;
            if (tier < 1 || RaidSets.Of(scene) == null || DungeonClear.BossName(defeated.MyNPC) != RaidVows.LastBoss(scene) || !RaidVows.Fights(defeated)
                || loot.ActualDrops == null || loot.ActualDropsQual == null || UnityEngine.Random.value >= RelicChance) return;
            var relic = DungeonLoot.RaidRelic(scene, tier);
            if (relic == null) return;
            loot.ActualDrops.Insert(0, relic);
            loot.ActualDropsQual.Insert(0, 1);
        }

        internal static Item Offer(string scene, Item.SlotType? slot, int tier, Stats player, int design, int mark = -1) => tier < 1 ? null
            : slot == null ? DungeonLoot.RaidRelic(scene, tier)
            : DungeonLoot.Marked(DungeonLoot.ContractPiece(scene, slot.Value, Math.Min(10, tier), player?.CharacterClass, design * 7 + (int)slot.Value, DungeonLoot.PieceKind.Boss), mark);

        internal static bool Buy(string scene, Item.SlotType? slot, int tier, int design, out string message, int mark = -1)
        {
            var item = Offer(scene, slot, tier, GameData.PlayerStats, design, mark);
            int price = slot == null ? RelicPrice : PiecePrice + (mark >= 0 ? MarkPrice : 0);
            if (item == null || GameData.PlayerInv == null) { message = "Nothing for that slot."; return false; }
            if (Marks(scene, tier) < price) { message = $"You need {price} Tier {tier} marks of the {RaidSets.Of(scene).Name}."; return false; }
            if (!DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (item, 1) }, out message)) return false;
            GameData.PlayerInv.UpdatePlayerInventory();
            marks[(scene, tier)] = Marks(scene, tier) - price;
            Save();
            message = $"Exchanged {price} marks for {item.ItemName}.";
            UpdateSocialLog.LogAdd("Raid marks. " + message, "yellow");
            return true;
        }

        internal static void Tick()
        {
            string profile = GameData.InCharSelect ? null : FusionTestSession.StoragePath(GameData.PlayerStats);
            string file = profile == null ? null : profile + ".raid-vault-v1";
            if (path == file && !unread) return;
            if (path == file && Time.frameCount % 120 != 0) return;
            path = file;
            Load();
        }

        private static void Load()
        {
            marks.Clear(); kept.Clear(); unknown.Clear();
            unread = false;
            try
            {
                if (path == null || !File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    if (fields[0] == "marks" && fields.Length >= 4 && Number(fields[2], out int tier) && Number(fields[3], out int count)) marks[(fields[1], tier)] = count;
                    else if (fields[0] == "vows" && fields.Length >= 3 && Number(fields[2], out count)) kept[fields[1]] = count;
                    else if (line.Length > 0) unknown.Add(line);
                }
            }
            // Never write over a file that could not be read: it is tried again.
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { unread = true; Debug.LogWarning("[AscendantRealms] Raid marks. " + ex); }
        }
        private static bool Number(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

        private static void Save()
        {
            if (path == null || unread) return;
            var text = new StringBuilder();
            foreach (var pair in marks.Where(pair => pair.Value > 0)) text.Append(FormattableString.Invariant($"marks|{pair.Key.Scene}|{pair.Key.Tier}|{pair.Value}\n"));
            foreach (var pair in kept) text.Append(FormattableString.Invariant($"vows|{pair.Key}|{pair.Value}\n"));
            foreach (string line in unknown) text.Append(line).Append('\n');
            try { SaveFile.Write(path, text.ToString()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Raid marks. " + ex); }
        }

        // For the live test.
        internal static void Reload() { path = null; Tick(); }
        internal static void SetForTest(string scene, int tier, int count, int vows) { marks[(scene, tier)] = count; kept[scene] = vows; Save(); }
    }
}
