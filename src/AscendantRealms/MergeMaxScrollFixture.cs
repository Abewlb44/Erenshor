#if PALADIN_FIXTURE
using System;
using System.IO;
using System.Linq;
using HarmonyLib;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifyMergeMaxScrolls(Stats player)
        {
            const int branch = 3, node = 18;
            RequirePaladinTest(FusionTestSession.IsTestInstall && GrandAtlas.Name(branch, node) == "Endless Blight",
                "The isolated test Druid has the correct Endless Blight entry");
            var weakScroll = NativeSpellScrolls().First(item => item.TeachSpell.SpellName == "Weak Poison");
            var weakPoison = weakScroll.TeachSpell;
            var blightScroll = KeystoneScroll(branch, node);
            var inventory = GameData.PlayerInv;
            var slots = inventory.StoredSlots.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var known = player.Myself.MySpells.KnownSpells;
            bool addedWeakPoison = !LearnedSpells().Any(spell => SpellKey(spell) == SpellKey(weakPoison));
            var originalLedger = GetLedger(player);
            string scratch = PaladinFixtureOutput + ".merge-max-" + Guid.NewGuid().ToString("N");
            int WeakScrolls() => ScrollStacks(inventory).Where(slot => SpellKey(slot.MyItem.TeachSpell) == SpellKey(weakPoison)).Sum(ScrollQuantity);
            int BlightScrolls() => KeystoneStacks(inventory, branch, node).Sum(ScrollQuantity);

            try
            {
                ledger = new FusionLedger(scratch);
                if (addedWeakPoison) known.Add(weakPoison);
                foreach (var slot in ScrollStacks(inventory).Where(slot => SpellKey(slot.MyItem.TeachSpell) == SpellKey(weakPoison))
                    .Concat(KeystoneStacks(inventory, branch, node)).ToArray())
                {
                    slot.MyItem = inventory.Empty;
                    slot.Quantity = 1;
                    slot.UpdateSlotImage();
                }
                RequirePaladinTest(SpellRank(weakPoison) == 0 && AbilityRank(branch, node) == 0
                    && SpellCopies(weakPoison) == 0 && AbilityCopies(branch, node) == 0,
                    "Both spells start at Base with zero banked credits");
                RequirePaladinTest(inventory.AddItemToInv(weakScroll, 127) && inventory.AddItemToInv(blightScroll, 65)
                    && WeakScrolls() == 127 && BlightScrolls() == 65,
                    "The backpack contains 127 physical Weak Poison scrolls and 65 physical Endless Blight scrolls");

                var panel = new FusionPanel(this);
                AccessTools.DeclaredMethod(typeof(FusionPanel), "MergeSpell").Invoke(panel, new object[] { weakPoison, true });
                RequirePaladinTest(SpellRank(weakPoison) == 10 && WeakScrolls() == 7 && BlightScrolls() == 65,
                    "Weak Poison Merge Max reached +10, spent exactly 120 scrolls, and left 7");
                AccessTools.DeclaredMethod(typeof(FusionPanel), "MergeKeystone").Invoke(panel, new object[] { branch, node, "Endless Blight", true });
                RequirePaladinTest(AbilityRank(branch, node) == 10 && BlightScrolls() == 5 && WeakScrolls() == 7,
                    "Endless Blight Merge Max reached +10, spent exactly 60 scrolls, and left 5");
                var persisted = new FusionLedger(scratch);
                RequirePaladinTest(persisted.Rank(SpellKey(weakPoison)) == 10 && persisted.Rank(AbilityKey(branch, node)) == 10,
                    "Both +10 ranks survived reopening the isolated fusion ledger");
            }
            finally
            {
                ledger = originalLedger;
                if (addedWeakPoison) known.Remove(weakPoison);
                foreach (var (slot, item, amount) in slots)
                {
                    slot.MyItem = item;
                    slot.Quantity = amount;
                    slot.UpdateSlotImage();
                }
                RefreshKeystoneBook();
                foreach (string suffix in new[] { "", ".lock", ".pending" }) File.Delete(scratch + suffix);
            }
        }
    }
}
#endif
