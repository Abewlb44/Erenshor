#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using Affixes = AscendantRealms.EquipmentEnchantments;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyCritMultiplierSheet(Stats player)
        {
            var inventory = GameData.PlayerInv;
            var gear = inventory.EquipmentSlots.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var headSlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Head);
            var weaponSlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Primary);
            var items = GameData.ItemDB.ItemDB.Where(item => item != null && Affixes.Eligible(item)).ToArray();
            var helmet = items.First(item => item.RequiredSlot == Item.SlotType.Head && Affixes.Options(item).Contains(Affixes.Kind.SpellFerocity));
            var weapon = items.First(item => item.ThisWeaponType == Item.WeaponType.OneHandMelee && Affixes.Options(item).Contains(Affixes.Kind.Vicious));
            var oldInvulnerable = player.Myself.Invulnerable;
            try
            {
                player.Myself.Invulnerable = true;
                foreach (var slot in inventory.EquipmentSlots.Where(slot => Affixes.IsEnchanted(slot.MyItem))) slot.MyItem = inventory.Empty;
                (headSlot.MyItem, headSlot.Quantity) = (helmet, 1);
                (weaponSlot.MyItem, weaponSlot.Quantity) = (weapon, 1);
                inventory.UpdatePlayerInventory();
                float spell = RebirthBonuses.CriticalMultiplier(1.2f, player);
                float dot = RebirthBonuses.CriticalMultiplier(1.5f, player);
                float melee = RebirthBonuses.MeleeCriticalMultiplier(player);
                RequirePaladinTest(Affixes.Percent(Affixes.Kind.SpellFerocity, 1) == 1
                    && Affixes.Percent(Affixes.Kind.SpellFerocity, 10) == 8,
                    "Spell Ferocity is available on head gear and scales from 1% at Tier I to 8% at Tier X");
                headSlot.MyItem = GameData.ItemDB.GetItemByID(Affixes.VariantId(helmet.Id, Affixes.Kind.SpellFerocity, 10));
                inventory.UpdatePlayerInventory();
                RequirePaladinTest(Math.Abs(RebirthBonuses.CriticalMultiplier(1.2f, player) / spell - 1.08f) < .001f
                    && Math.Abs(RebirthBonuses.CriticalMultiplier(1.5f, player) / dot - 1.08f) < .001f
                    && Math.Abs(RebirthBonuses.MeleeCriticalMultiplier(player) - melee) < .001f
                    && RebirthBonuses.CriticalMultiplier(1f, player) == 1f,
                    "Equipping Spell Ferocity boosts direct and periodic spell crit damage by 8%, with melee and non-crits unaffected");
                weaponSlot.MyItem = GameData.ItemDB.GetItemByID(Affixes.VariantId(weapon.Id, Affixes.Kind.Vicious, 10));
                inventory.UpdatePlayerInventory();
                RequirePaladinTest(Math.Abs(RebirthBonuses.CriticalMultiplier(1.2f, player) / spell - 1.16f) < .001f
                    && Math.Abs(RebirthBonuses.MeleeCriticalMultiplier(player) / melee - 1.08f) < .001f,
                    "Vicious still boosts melee and stacks with Spell Ferocity for spell crits");

                inventory.ForceOpenInv();
                GameData.PlayerStatDisp.UpdateDisplayStats();
                yield return new WaitForSecondsRealtime(.5f);
                var rows = inventory.InvWindow.GetComponentsInChildren<TMP_Text>().Where(row =>
                    row.name == "Atlas Spell Crit" || row.name == "Atlas Melee Crit").ToArray();
                foreach (var row in rows) row.ForceMeshUpdate();
                RequirePaladinTest(rows.Length == 2 && rows.All(row => !row.isTextTruncated && row.rectTransform.rect.width > 0),
                    "Both critical multipliers render separately on the Equipment sheet. " + string.Join(" | ", rows.Select(row => row.text)));
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(PaladinFixtureOutput + ".crit-multipliers.png");
                yield return new WaitForSecondsRealtime(.75f);
            }
            finally
            {
                player.Myself.Invulnerable = oldInvulnerable;
                foreach (var (slot, item, count) in gear) (slot.MyItem, slot.Quantity) = (item, count);
                inventory.UpdatePlayerInventory();
            }
        }
    }
}
#endif
