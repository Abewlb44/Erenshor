using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class HeroicSlots
    {
        private readonly struct SlotView
        {
            internal readonly Item Source, View;
            internal readonly float Percent;
            internal SlotView(Item source, Item view, float percent) { Source = source; View = view; Percent = percent; }
        }

        private static readonly Dictionary<ItemIcon, SlotView> Views = new Dictionary<ItemIcon, SlotView>();
        private static readonly Dictionary<ItemIcon, (Item.SlotType Type, bool Secondary)> SlotKeys =
            new Dictionary<ItemIcon, (Item.SlotType, bool)>();
        private static readonly AccessTools.FieldRef<ItemIcon, Item.SlotType> SlotType =
            AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
        private static Inventory inventory;
        private static Stats updatedPlayer;
        private static FieldInfo characterName, slotTier, slotLevel, slotXp, slotXpNeeded;
        private static MethodInfo getProgress, percent, promote, applyCrystal, quantity, crystalXp;
        private static string[] shards, crystals;
        private static (Item.SlotType Type, bool Secondary, string Label, int X, int Y)[] layout;
        internal static bool Available => percent != null;
        internal static (Item.SlotType Type, bool Secondary, string Label, int X, int Y)[] Layout => layout;
        internal static string[] Crystals => crystals;
        internal static int MaxTier => shards?.Length ?? 0;
        internal const int LevelsPerTier = 5;

        internal static void Connect(Type provider, Harmony harmony)
        {
            var engine = provider?.Assembly;
            var slots = engine?.GetType("ErenshorHeroicdifficulty.Slot.ArmorSlotLeveling");
            if (slots == null) return;
            getProgress = AccessTools.DeclaredMethod(provider, "TryGetArmorSlotProgress");
            characterName = AccessTools.DeclaredField(provider, "CurrentCharacterName");
            var progressType = getProgress?.ReturnType;
            if (progressType == null || characterName == null) return;
            slotTier = AccessTools.DeclaredField(progressType, "HeroicTier");
            slotLevel = AccessTools.DeclaredField(progressType, "Level");
            slotXp = AccessTools.DeclaredField(progressType, "CurrentXP");
            slotXpNeeded = AccessTools.DeclaredField(progressType, "XPToNextLevel");
            promote = AccessTools.DeclaredMethod(slots, "PromoteArmorSlot");
            applyCrystal = AccessTools.DeclaredMethod(slots, "ApplyCrystalToSlot");
            quantity = AccessTools.DeclaredMethod(provider, "GetOwnedCurrencyQuantity");
            crystalXp = AccessTools.DeclaredMethod(slots, "GetCrystalXpValue", new[] { typeof(string) });
            shards = (string[])AccessTools.DeclaredField(slots, "ShardIdByQualityIndex")?.GetValue(null);
            crystals = (string[])AccessTools.DeclaredField(provider, "UpgradeCrystalIdByQualityIndex")?.GetValue(null);
            layout = ((Item.SlotType, bool, string, int, int)[])AccessTools.DeclaredField(provider, "EnhanceSlotLayout")?.GetValue(null);
            if (layout == null || shards == null || crystals == null || promote == null || applyCrystal == null || quantity == null
                || crystalXp == null || slotTier == null || slotLevel == null || slotXp == null || slotXpNeeded == null) return;

            var reads = new HarmonyMethod(typeof(HeroicSlots), nameof(PreviewEquippedReads));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Inventory), "UpdateInvStats"), transpiler: reads);
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(PlayerCombat)))
                if (method.Name is "DoBowAttack" or "DoWandAttack" or "HandleDamageResult")
                    harmony.Patch(method, transpiler: reads);
            percent = AccessTools.DeclaredMethod(slots, "GetEquipBonusPercent");
        }

        private static IEnumerable<CodeInstruction> PreviewEquippedReads(IEnumerable<CodeInstruction> instructions)
        {
            var item = AccessTools.DeclaredField(typeof(ItemIcon), nameof(ItemIcon.MyItem));
            var view = AccessTools.DeclaredMethod(typeof(HeroicSlots), nameof(EffectiveItem));
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsField(item))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = view;
                }
                yield return instruction;
            }
        }

        internal static (int Tier, int Level, float XP, float Needed, float Percent) Progress(Item.SlotType type, bool secondary)
        {
            if (!Ready) return default;
            var progress = getProgress.Invoke(null, new object[] { type, secondary });
            return progress == null ? default : ((int)slotTier.GetValue(progress), (int)slotLevel.GetValue(progress),
                (float)slotXp.GetValue(progress), (float)slotXpNeeded.GetValue(progress),
                (float)percent.Invoke(null, new[] { progress }));
        }

        private static bool Ready => Available && FusionTestSession.IsActive(GameData.PlayerStats)
            && string.Equals((string)characterName.GetValue(null), GameData.PlayerStats.MyName, StringComparison.OrdinalIgnoreCase);

        internal static void Tick()
        {
            if (GameData.InCharSelect || GameData.PlayerStats == null)
            {
                if (updatedPlayer != null) ClearViews();
                updatedPlayer = null;
                return;
            }
            if (GameData.Zoning || updatedPlayer == GameData.PlayerStats || GameData.PlayerInv == null || !Ready) return;
            updatedPlayer = GameData.PlayerStats;
            GameData.PlayerInv.UpdatePlayerInventory();
        }

        internal static string Shard(int currentTier) => currentTier >= 0 && currentTier < MaxTier ? shards[currentTier] : null;
        internal static int Quantity(string id) => Ready && !string.IsNullOrEmpty(id) ? (int)quantity.Invoke(null, new object[] { id }) : 0;
        internal static float CrystalXP(string id) => Ready && id != null ? (float)crystalXp.Invoke(null, new object[] { id }) : 0f;
        internal static string CurrencyName(string id, string kind)
        {
            var item = GameData.ItemDB?.GetItemByID(id);
            if (item != null && item != GameData.PlayerInv?.Empty && item.Id == id && !string.IsNullOrWhiteSpace(item.ItemName))
                return item.ItemName;
            string quality = id.Substring(id.LastIndexOf('-') + 1);
            return quality.Length == 0 ? kind : $"{char.ToUpperInvariant(quality[0])}{quality.Substring(1)} {kind}";
        }

        internal static bool Spend((Item.SlotType Type, bool Secondary) slot, string crystal = null)
        {
            if (!Ready || GameData.InCombat || GameData.Zoning || !GameData.PlayerStats.Myself.Alive) return false;
            bool applied = crystal == null
                ? (bool)promote.Invoke(null, new object[] { slot.Type, slot.Secondary })
                : (bool)applyCrystal.Invoke(null, new object[] { slot.Type, slot.Secondary, crystal });
            if (applied) GameData.PlayerInv?.UpdatePlayerInventory();
            return applied;
        }

        private static void SyncSlots()
        {
            if (inventory == GameData.PlayerInv && SlotKeys.Count == (inventory?.EquipmentSlots?.Count ?? 0)) return;
            ClearViews();
            inventory = GameData.PlayerInv;
            if (inventory?.EquipmentSlots == null) return;
            var seen = new HashSet<Item.SlotType>();
            foreach (var icon in inventory.EquipmentSlots)
            {
                if (icon == null) continue;
                var type = SlotType(icon);
                SlotKeys[icon] = (type, !seen.Add(type));
            }
        }

        internal static ItemIcon ItemIn((Item.SlotType Type, bool Secondary) slot)
        {
            SyncSlots();
            return SlotKeys.FirstOrDefault(pair => pair.Value == slot).Key;
        }

        internal static void ClearViews()
        {
            foreach (var item in Views.Values)
                if (item.View != null) UnityEngine.Object.Destroy(item.View);
            Views.Clear();
            SlotKeys.Clear();
            inventory = null;
        }

        internal static void Disconnect()
        {
            ClearViews();
            updatedPlayer = null;
            percent = null;
        }

        internal static Item EffectiveItem(ItemIcon slot)
        {
            var item = slot?.MyItem;
            if (item == null || item == GameData.PlayerInv?.Empty || !Ready) return item;
            SyncSlots();
            if (!SlotKeys.TryGetValue(slot, out var key)) return item;
            float bonus = Progress(key.Type, key.Secondary).Percent;
            if (Views.TryGetValue(slot, out var previous))
            {
                if (previous.Source == item && previous.Percent == bonus && previous.View != null) return previous.View;
                Views.Remove(slot);
                if (previous.View != null) UnityEngine.Object.Destroy(previous.View);
            }
            if (bonus <= 0f) return item;

            string originalId = EquipmentEnchantments.OriginalId(item);
            var basis = originalId == item.Id ? item : GameData.ItemDB?.GetItemByID(originalId);
            if (basis == null) return item;
            var view = UnityEngine.Object.Instantiate(item);
            view.hideFlags = HideFlags.HideAndDontSave;
            int Increase(int value) => Mathf.RoundToInt(value * bonus / 100f);
            view.Str += Increase(basis.Str);
            view.End += Increase(basis.End);
            view.Dex += Increase(basis.Dex);
            view.Agi += Increase(basis.Agi);
            view.Int += Increase(basis.Int);
            view.Wis += Increase(basis.Wis);
            view.Cha += Increase(basis.Cha);
            view.Res += Increase(basis.Res);
            view.HP += Increase(basis.HP);
            view.Mana += Increase(basis.Mana);
            view.AC += Increase(basis.AC);
            view.MR += Increase(basis.MR);
            view.PR += Increase(basis.PR);
            view.ER += Increase(basis.ER);
            view.VR += Increase(basis.VR);
            if (key.Type is Item.SlotType.Primary or Item.SlotType.Secondary)
                view.WeaponDmg += Increase(basis.WeaponDmg);
            Views[slot] = new SlotView(item, view, bonus);
            return view;
        }
    }
}
