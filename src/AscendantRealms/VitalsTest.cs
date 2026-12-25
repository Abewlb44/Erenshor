using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // vitals=1 in the live test: this mod's health, mana, armor and resistance bonuses when attributes are over their ceiling,
    // and what they are worth against the former order of the two mods.
    internal static class VitalsTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var bags = player.MyInv;
            var kept = bags.EquipmentSlots.Where(slot => slot != null).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            var worn = bags.EquipmentSlots.Where(slot => slot != null && !slot.CosmeticOnly).ToArray();
            var foe = Resources.FindObjectsOfTypeAll<NPC>().Where(one => one.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene() && one.GetComponent<Stats>() != null)
                .Select(one => one.GetComponent<Stats>()).OrderByDescending(one => one.Level).ThenByDescending(one => one.AttackAbility).First();
            void Again() { EquipmentEnchantments.Invalidate(); bags.UpdatePlayerInventory(); player.CalcStats(); player.CalcStats(); }
            float[] Read(bool old)
            {
                WorldrootGameplay.OldOrderForTest(old);
                Again();
                var dice = UnityEngine.Random.state;
                UnityEngine.Random.InitState(7);
                double through = 0; for (int i = 0; i < 3000; i++) through += player.MitigatePhysical(100000, foe.AttackAbility, foe);
                UnityEngine.Random.state = dice;
                float progress = RebirthBonuses.Progress(player);
                float resisted = new[] { player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR() }.Average(total => DefensePressure.EffectiveResistPercent(total, foe.Level, tier, progress));
                float physical = (float)(through / 3000 / 100000), magic = 1f - resisted / 100f;
                return new[] { player.CurrentMaxHP, player.GetCurrentMaxMana(), player.GetCurrentAC(), new[] { player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR() }.Sum() / 4f,
                    player.CurrentMaxHP / Mathf.Max(.01f, physical), player.CurrentMaxHP / Mathf.Max(.01f, magic) };
            }
            var names = new[] { "health", "mana", "armor", "resistance", "physical damage survived", "magic damage survived" };
            void Compare(string what)
            {
                var was = Read(true); var now = Read(false);
                log($"  {what}: " + string.Join(", ", names.Select((name, i) => $"{name} {was[i]:N0} to {now[i]:N0} ({now[i] / Math.Max(1f, was[i]) - 1f:+0.#%;-0.#%;0%})"))
                    + $"; attributes {player.GetCurrentStr()}/{player.GetCurrentEnd()}/{player.GetCurrentDex()}/{player.GetCurrentAgi()}/{player.GetCurrentInt()}/{player.GetCurrentWis()}/{player.GetCurrentCha()}");
                Check(names.Select((_, i) => now[i] >= was[i] * .999f).All(fine => fine), $"{what}: nothing gets weaker");
            }
            log($"  against {foe.MyName}, level {foe.Level}, on Heroic Tier {tier}");
            Compare("as saved");
            void Dress(int enchanted)
            {
                int turn = 0;
                var liked = new[] { EquipmentEnchantments.Kind.Fortified, EquipmentEnchantments.Kind.Mindful, EquipmentEnchantments.Kind.Prismatic, EquipmentEnchantments.Kind.Spellward, EquipmentEnchantments.Kind.Voidward };
                foreach (var slot in worn)
                {
                    var piece = DungeonLoot.ContractPiece(scene, slot.ThisSlotType, Math.Max(1, tier), player.CharacterClass, 5, DungeonLoot.PieceKind.Boss);
                    if (piece == null) continue;
                    if (turn < enchanted && EquipmentEnchantments.Eligible(piece))
                    {
                        var fits = liked.Where(EquipmentEnchantments.Options(piece).Contains).ToArray();
                        if (fits.Length > 0) piece = GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(piece.Id, fits[turn++ % fits.Length], Math.Max(1, tier), EquipmentEnchantments.Primary.Endurance, "")) ?? piece;
                    }
                    slot.MyItem = piece; slot.Quantity = 1;
                }
            }
            Dress(0);
            Compare($"full Tier {tier} boss gear");
            yield return null;
            Dress(3);
            Compare($"the same with 3 defensive enchantments");
            yield return null;
            Dress(99);
            Compare($"the same with defensive enchantments on everything");
            log("  they are " + string.Join(", ", worn.Where(slot => slot.MyItem != null && slot.MyItem.ItemName.Contains("[")).Select(slot => slot.MyItem.ItemName.Substring(slot.MyItem.ItemName.IndexOf('[')))));

            // Full health and mana stay full, and wounds stay wounds.
            Again();
            player.CurrentHP = player.CurrentMaxHP; player.CurrentMana = player.GetCurrentMaxMana();
            player.CalcStats(); player.CalcStats();
            Check(player.CurrentHP == player.CurrentMaxHP && player.CurrentMana == player.GetCurrentMaxMana(), $"full health and mana stay full ({player.CurrentHP}/{player.CurrentMaxHP}, {player.CurrentMana}/{player.GetCurrentMaxMana()})");
            player.CurrentHP = player.CurrentMaxHP / 2; player.CurrentMana = player.GetCurrentMaxMana() / 2;
            int health = player.CurrentHP, mana = player.CurrentMana;
            player.CalcStats();
            Check(player.CurrentHP == health && player.CurrentMana == mana, "half health and mana stay half");
            // Every bonus counts once, over the ceiling as well as under it.
            var ring = worn.First(slot => slot.ThisSlotType == Item.SlotType.Ring);
            var bare = DungeonLoot.ContractPiece(scene, Item.SlotType.Ring, Math.Max(1, tier), player.CharacterClass, 5, DungeonLoot.PieceKind.Boss);
            ring.MyItem = bare; Again();
            int magic0 = player.GetCurrentMR(), void0 = player.GetCurrentVR();
            ring.MyItem = GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(bare.Id, EquipmentEnchantments.Kind.Prismatic, 4, EquipmentEnchantments.Primary.Endurance, "")); Again();
            Check(player.GetCurrentMR() - magic0 == 4 && player.GetCurrentVR() - void0 == 4, $"a ring of +4 resistances gives +{player.GetCurrentMR() - magic0} and +{player.GetCurrentVR() - void0}");
            foreach (var one in kept) { one.slot.MyItem = one.MyItem; one.slot.Quantity = one.Quantity; }
            Again();
            player.CurrentHP = player.CurrentMaxHP; player.CurrentMana = player.GetCurrentMaxMana();
            // Taking gear off lowers them again.
            int most = player.CurrentMaxHP;
            foreach (var one in kept) one.slot.MyItem = bags.Empty; Again();
            yield return new WaitForSeconds(3f);
            Check(player.CurrentHP <= player.CurrentMaxHP && player.CurrentMana <= player.GetCurrentMaxMana(), $"without gear, health is within {player.CurrentMaxHP} of {most}");
            foreach (var one in kept) { one.slot.MyItem = one.MyItem; one.slot.Quantity = one.Quantity; }
            Again();
        }
    }
}
