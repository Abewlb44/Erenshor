#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Affixes = AscendantRealms.EquipmentEnchantments;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifyBracketedTooltipsAndScrollRate(Stats player)
        {
            var window = GameData.ItemInfoWindow;
            var comparison = (CompareEquipment)AccessTools.Field(typeof(ItemInfoWindow), "Compare1Script").GetValue(window);
            var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            var eligible = GameData.ItemDB.ItemDB.Where(item => item != null && Affixes.Eligible(item)).ToArray();
            var armour = eligible.First(item => item.Agi > 0 && Affixes.Options(item).Contains(Affixes.Kind.Plated));
            var necklace = eligible.First(item => item.Res > 0 && Affixes.Options(item).Contains(Affixes.Kind.Resonant));
            var cap = eligible.First(item => item.ItemName == "Shivering Leather Skullcap");
            Item Enchant(Item basis, Affixes.Kind kind, Affixes.Primary primary) =>
                GameData.ItemDB.GetItemByID(Affixes.AffixId(basis.Id, kind, 4, primary, null));
            var position = new Vector2(Screen.width * .4f, Screen.height * .6f);
            string Render(TMP_Text label, bool checkFit = true)
            {
                label.ForceMeshUpdate(true, true);
                if (checkFit && label.isTextOverflowing) throw new InvalidOperationException(
                    $"Clipped {label.name} stat text {label.text} at font {label.fontSize}, bounds {label.rectTransform.rect}, margins {label.margin}");
                return label.GetParsedText();
            }
            void ShowItem(Item item, int quality)
            {
                close.Invoke(window, null);
                window.DisplayItem(item, position, quality, player.MyInv);
                Canvas.ForceUpdateCanvases();
            }
            var agility = (TMP_Text)ItemStatLabels["Agi"].GetValue(window);
            var comparedAgi = (TMP_Text)CompareStatLabels["Agi"].GetValue(comparison);
            foreach (int quality in new[] { 1, EquipmentFusion.StandardQuality(10), EquipmentFusion.AscendedQuality })
            {
                var enchanted = Enchant(armour, Affixes.Kind.Plated, Affixes.Primary.Agility);
                int baseAgi = armour.CalcStat(armour.Agi, quality);
                int bonusAgi = enchanted.CalcStat(enchanted.Agi, quality) - baseAgi;
                string agilityText = $"{baseAgi} (+{bonusAgi})";
                ShowItem(enchanted, quality);
                comparison.gameObject.SetActive(true);
                comparison.DisplayItem(enchanted, quality, armour, quality);
                var armorLabel = (TMP_Text)ItemStatLabels["AC"].GetValue(window);
                int baseArmor = armour.CalcAC(armour.AC, quality);
                string armorText = $"{baseArmor} (+{enchanted.CalcAC(enchanted.AC, quality) - baseArmor})";
                string hoverText = Render(agility), comparisonText = Render(comparedAgi), actualArmor = Render(armorLabel);
                RequirePaladinTest(hoverText == agilityText && comparisonText == agilityText && actualArmor == armorText,
                    $"Quality {quality}: hover Agility [{hoverText}], compare Agility [{comparisonText}], Armor [{actualArmor}] · expected [{agilityText}] and [{armorText}]");

                ShowItem(armour, quality);
                comparison.gameObject.SetActive(true);
                comparison.DisplayItem(armour, quality, enchanted, quality);
                RequirePaladinTest(Render(agility, false) == baseAgi.ToString() && Render(comparedAgi, false) == baseAgi.ToString(),
                    "Unenchanted versions return to the plain stat values");
            }
            ShowItem(Enchant(cap, Affixes.Kind.Spellward, Affixes.Primary.Agility), 1);
            string capText = $"{cap.Agi} (+10)";
            RequirePaladinTest(Render(agility) == capText
                && Render((TMP_Text)ItemStatLabels["MR"].GetValue(window)).Contains("(+4%)"),
                $"Shivering Leather Skullcap shows Agility {capText} and brackets the Magic Resistance enchantment");
            ShowItem(Enchant(necklace, Affixes.Kind.Resonant, Affixes.Primary.None), 1);
            RequirePaladinTest(Render((TMP_Text)ItemStatLabels["Res"].GetValue(window)) == $"{necklace.Res} (+4)",
                "Resonance shows its native value and enchantment separately");
            close.Invoke(window, null);

            var target = new GameObject("Universal scroll cutoff fixture");
            target.SetActive(false);
            var loot = target.AddComponent<LootTable>();
            loot.ActualDrops = new List<Item>();
            loot.ActualDropsQual = new List<int>();
            foreach (int tier in new[] { 0, 10 })
            {
                int scale = tier == 10 ? 2 : 1;
                RequirePaladinTest(!TryDropUniversalSpellScroll(loot, null, 10, 10, tier, .029f * scale)
                    && TryDropUniversalSpellScroll(loot, null, 10, 10, tier, .027f * scale)
                    && loot.ActualDrops.Single().TeachSpell.RequiredLevel <= 10,
                    $"Universal spell scrolls use the lower {2.8 * scale:0.0}% cutoff on Tier {tier} and still respect mob level");
                loot.ActualDrops.Clear();
                loot.ActualDropsQual.Clear();
                RequirePaladinTest(StatScrollDrops(tier, .0223f * scale) && !StatScrollDrops(tier, .0225f * scale)
                    && RollSpellExperienceScroll(tier, .00009f * scale) == 5,
                    $"Permanent-stat and 10,000 spell-XP scroll checks passed on Tier {tier}");
            }
            UnityEngine.Object.Destroy(target);
        }
    }
}
#endif
