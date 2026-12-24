#if KRAKENGARD_FIXTURE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class HeroicSlots
    {
        internal static IEnumerable<object> VerifySlots(Stats player, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }
            var engine = HeroicProgression.Connect(out string status);
            Check(engine != null && engine.EnsureProfile(player) && Available, "Loaded the native Heroic slot provider.");
            DungeonLoot.VerifyPowerCurve(log);
            var inventory = player.MyInv;
            var plated = EquipmentEnchantments.Kind.Plated;
            var armor = GameData.ItemDB.ItemDB.First(item => item && item.RequiredSlot == Item.SlotType.Chest
                && item.End >= 2 && item.AC > 0 && item.Classes.Contains(player.CharacterClass)
                && EquipmentEnchantments.Eligible(item) && EquipmentEnchantments.Options(item).Contains(plated));
            var enchanted = GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(armor.Id, plated, 5,
                EquipmentEnchantments.Primary.Endurance, ""));
            Check(enchanted != null && enchanted.End > armor.End && enchanted.AC > armor.AC,
                $"{armor.ItemName} has independent Endurance and armor enchants.");
            var provider = engine.Provider;
            var slots = (IDictionary)AccessTools.DeclaredField(provider, "ArmorSlotProgression").GetValue(null);
            var unlocked = AccessTools.DeclaredField(provider, "CachedMaxUnlockedTier");
            object originalUnlock = unlocked.GetValue(null);
            var chestKey = (Item.SlotType.Chest, false);
            var primaryKey = (Item.SlotType.Primary, false);
            var ringKey = (Item.SlotType.Ring, false);
            var secondRingKey = (Item.SlotType.Ring, true);
            var keys = new[] { chestKey, primaryKey, ringKey, secondRingKey };
            var previousProgress = keys.ToDictionary(key => key, key => slots.Contains(key) ? slots[key] : null);
            var equipment = keys.Select(ItemIn).Select(slot => (Slot: slot, Item: slot.MyItem, Quality: slot.Quantity)).ToArray();
            var grant = AccessTools.DeclaredMethod(provider.Assembly.GetType("ErenshorHeroicdifficulty.Config.HeroicCurrencyRoller"),
                "GrantCurrencyToPlayer");
            var makeProgress = AccessTools.DeclaredMethod(provider, "GetOrCreateArmorSlotProgress");
            string shard = Shard(0);
            string crystal = crystals.First(id => id.Contains("legendary"));
            int previousShards = Quantity(shard), previousCrystals = Quantity(crystal);
            try
            {
                foreach (var key in keys) slots.Remove(key);
                unlocked.SetValue(null, Math.Max(1, engine.UnlockedTier));
                var chestSlot = ItemIn(chestKey);
                chestSlot.MyItem = armor;
                chestSlot.Quantity = 1;
                inventory.UpdatePlayerInventory();
                int baseEndurance = player.GetCurrentEnd(), baseArmor = player.GetCurrentAC();

                chestSlot.MyItem = enchanted;
                inventory.UpdatePlayerInventory();
                int enchantedEnd = player.GetCurrentEnd(), enchantedArmor = player.GetCurrentAC();
                Check(enchantedEnd > baseEndurance && enchantedArmor > baseArmor, "The original enchantments change the live character sheet.");

                Check(crystals.All(id => CurrencyName(id, "Crystal of Empowerment").Contains("Crystal of Empowerment"))
                    && CurrencyName(shard, "Shard of Awakening").Contains("Shard of Awakening"),
                    "The panel resolves readable currency names for crystals and shards regardless of quantity.");
                AscendantRealmsPlugin.ShowSlotAttunementFixture(true);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "slot-attunement.png"));
                yield return new WaitForEndOfFrame();
                AscendantRealmsPlugin.ShowSlotAttunementFixture(false);

                grant.Invoke(null, new object[] { shard, 1 });
                grant.Invoke(null, new object[] { crystal, 1 });
                Check(Quantity(shard) == previousShards + 1 && Quantity(crystal) == previousCrystals + 1,
                    "Native Heroic currency reached the real inventory and the Atlas currency counts.");
                Check(Spend(chestKey) && Progress(chestKey.Item1, false).Tier == 1 && Quantity(shard) == previousShards,
                    $"A native promotion consumed one shard and opened chest Attunement I at level {Progress(chestKey.Item1, false).Level}.");
                Check(Spend(chestKey, crystal) && Quantity(crystal) == previousCrystals,
                    "A native slot upgrade consumed one Crystal of Empowerment.");
                var progress = Progress(chestKey.Item1, false);
                Check(progress.Level > 0 && progress.Percent > 0f, $"The chest slot advanced to Tier {progress.Tier}, Level {progress.Level}.");
                int combinedEnd = player.GetCurrentEnd(), combinedArmor = player.GetCurrentAC();
                var enchantedView = EffectiveItem(chestSlot);
                int endBonus = Mathf.RoundToInt(armor.End * progress.Percent / 100f);
                int armorBonus = Mathf.RoundToInt(armor.AC * progress.Percent / 100f);
                Check(enchantedView.End == enchanted.End + endBonus && enchantedView.AC == enchanted.AC + armorBonus
                    && enchanted.End < enchantedView.End && enchanted.AC < enchantedView.AC,
                    $"The slot adds {endBonus} Endurance and {armorBonus} AC from the unenchanted item values.");
                chestSlot.MyItem = armor;
                inventory.UpdatePlayerInventory();
                Check(combinedEnd > enchantedEnd && combinedArmor > enchantedArmor
                    && combinedEnd - player.GetCurrentEnd() == enchantedEnd - baseEndurance
                    && combinedArmor - player.GetCurrentAC() == enchantedArmor - baseArmor,
                    "Equipping and removing the enchant adds the same Endurance and AC with or without slot levels.");
                chestSlot.MyItem = enchanted;
                chestSlot.Quantity = EquipmentFusion.StandardQuality(5);
                inventory.UpdatePlayerInventory();
                var fused = EffectiveItem(chestSlot);
                Check(fused.End == enchanted.End + endBonus && fused.AC == enchanted.AC + armorBonus,
                    "At fusion +5 the slot still adds only its share of the unenchanted item values.");
                chestSlot.MyItem = inventory.Empty;
                inventory.UpdatePlayerInventory();
                Check(EffectiveItem(chestSlot) == inventory.Empty && Progress(chestKey.Item1, false).Level == progress.Level,
                    "An empty slot grants no gear stats and retains its earned levels.");

                var weaponSlot = ItemIn(primaryKey);
                var weapon = GameData.ItemDB.ItemDB.First(item => item && item.WeaponDmg >= 10 && !item.IsWand && !item.Shield
                    && item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                    && item.Classes.Contains(player.CharacterClass));
                weaponSlot.MyItem = weapon;
                weaponSlot.Quantity = 1;
                inventory.UpdatePlayerInventory();
                int nativeDamage = inventory.MHDmg;
                SetLevels(primaryKey);
                inventory.UpdatePlayerInventory();
                Check(inventory.MHDmg > nativeDamage && weapon.WeaponDmg < EffectiveItem(weaponSlot).WeaponDmg,
                    "Primary slot leveling increased equipped weapon damage without rewriting the weapon.");

                var ring = GameData.ItemDB.ItemDB.First(item => item && item.RequiredSlot == Item.SlotType.Ring
                    && item.Dex > 0 && item.Classes.Contains(player.CharacterClass));
                var ringA = ItemIn(ringKey);
                var ringB = ItemIn(secondRingKey);
                ringA.MyItem = ringB.MyItem = ring;
                SetLevels(secondRingKey);
                inventory.UpdatePlayerInventory();
                Check(EffectiveItem(ringA) == ring && EffectiveItem(ringB).Dex > ring.Dex, "Two identical rings use independent slot bonuses.");
                ringA.MyItem = inventory.Empty;
                inventory.UpdatePlayerInventory();
                Check(EffectiveItem(ringB).Dex > ring.Dex, "Removing the first ring does not move the second ring’s slot progress.");

                var save = AccessTools.DeclaredMethod(provider, "SaveCharacterProfile", new[] { typeof(string) });
                var load = AccessTools.DeclaredMethod(provider, "LoadCharacterProfile", new[] { typeof(string) });
                save.Invoke(null, new object[] { player.MyName });
                slots.Remove(chestKey);
                load.Invoke(null, new object[] { player.MyName });
                Check(Progress(chestKey.Item1, false) == progress, "The native Heroic save reloaded the earned tier, level, XP and bonus.");

                void SetLevels((Item.SlotType, bool) key)
                {
                    var entry = makeProgress.Invoke(null, new object[] { key.Item1, key.Item2 });
                    slotTier.SetValue(entry, 1);
                    slotLevel.SetValue(entry, 2);
                }
                yield return null;
            }
            finally
            {
                AscendantRealmsPlugin.ShowSlotAttunementFixture(false);
                foreach (var entry in equipment)
                {
                    entry.Slot.MyItem = entry.Item;
                    entry.Slot.Quantity = entry.Quality;
                }
                var liveSlots = (IDictionary)AccessTools.DeclaredField(provider, "ArmorSlotProgression").GetValue(null);
                foreach (var entry in previousProgress)
                    if (entry.Value == null) liveSlots.Remove(entry.Key);
                    else liveSlots[entry.Key] = entry.Value;
                var consume = AccessTools.DeclaredMethod(provider, "ConsumeHeroicInventoryItem");
                foreach (var currency in new[] { (Id: shard, Count: previousShards), (Id: crystal, Count: previousCrystals) })
                {
                    int extra = Quantity(currency.Id) - currency.Count;
                    if (extra > 0) consume.Invoke(null, new object[] { currency.Id, extra, true });
                    if (extra < 0) grant.Invoke(null, new object[] { currency.Id, -extra });
                }
                unlocked.SetValue(null, originalUnlock);
                AccessTools.DeclaredMethod(provider, "MarkProfileDirty").Invoke(null, null);
                ClearViews();
                inventory.UpdatePlayerInventory();
            }
        }
    }

    internal static partial class DungeonLoot
    {
        internal static void VerifyPowerCurve(Action<string> log)
        {
            for (int tier = 0; tier <= 10; tier++)
            {
                if (!Mathf.Approximately(Budget(tier, false), 1f + 4f * tier)
                    || tier > 0 && !Mathf.Approximately(Budget(tier, true), (1f + 4f * tier) * 1.15f))
                    throw new InvalidOperationException($"Tier {tier} has the wrong equipment budget.");
            }
            log("PASS Heroic equipment gear budgets match the 5× to 41× linear curve at every tier.");
            var nativeWeapon = GameData.ItemDB.ItemDB.First(item => Gear(item) && item.WeaponDmg >= 10);
            foreach (var table in Tables)
            {
                int trash = Array.FindIndex(table.Families, family => !family.Boss);
                var upgraded = Drop(table, trash, 1, 0, true, nativeWeapon);
                if (upgraded.WeaponDmg != 5 * nativeWeapon.WeaponDmg || upgraded.ItemValue != nativeWeapon.ItemValue
                    || ItemTier(upgraded) != 1 || GameData.ItemDB.GetItemByID(upgraded.Id) != upgraded)
                    throw new InvalidOperationException($"{table.Name} carried-forward loot uses the wrong Tier 1 value.");
                log($"PASS {table.Name} promoted Normal weapon {nativeWeapon.WeaponDmg} → {upgraded.WeaponDmg} damage, with unchanged item value.");
                int scout = Array.FindIndex(table.Families, family => family.Name is "Molorai Veteran"
                    or "A Restless Spirit" or "A Skeleton Soldier");
                var template = GameData.ItemDB.ItemDB.First(item => item && item.ItemName == Bases[0].Template);
                for (int tier = 1; tier <= 10; tier++)
                {
                    string id = $"{table.Prefix}{scout}_{tier}_0_0";
                    var generated = GameData.ItemDB.GetItemByID(id);
                    int expected = decimal.ToInt32(Math.Round(template.WeaponDmg * (5m + .4m * (tier - 1))
                        * (decimal)table.BudgetScale, MidpointRounding.ToEven));
                    if (generated == null || generated.WeaponDmg != expected || ItemTier(generated) != tier)
                        throw new InvalidOperationException($"{table.Name} Tier {tier} weapon damage was {generated?.WeaponDmg}, expected {expected}.");
                }
                log($"PASS {table.Name} generated weapon damage follows the selected budget from Tier 1 through Tier 10.");
            }
        }
    }
}

public partial class AscendantRealmsPlugin
{
    internal static void ShowSlotAttunementFixture(bool visible)
    {
        activeAtlas.open = activeAtlas.showHeroic = visible;
        if (visible) activeAtlas.heroicSection = 3;
    }
}
#endif
