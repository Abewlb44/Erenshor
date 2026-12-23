using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionPanel
    {
        private const float WorkbenchX = 404;
        private const float WorkbenchWidth = 555;

        private void DrawEnchanting()
        {
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;

            int essence = EquipmentEnchantments.CountEssence(inventory);
            DrawEnchantResource(new Rect(404, 148, 134, 27), "Essence", essence);
            DrawEnchantResource(new Rect(544, 148, 134, 27), "Runed gems",
                EquipmentEnchantments.CountMaterial(inventory, EquipmentEnchantments.RunedGemId));
            DrawEnchantResource(new Rect(684, 148, 134, 27), "Prismatic gems",
                EquipmentEnchantments.CountMaterial(inventory, EquipmentEnchantments.PrismaticGemId));
            DrawEnchantResource(new Rect(824, 148, 135, 27), "Gold", inventory.Gold);
            var gear = EquipmentEnchantments.Gear(inventory).ToArray();
            if (!gear.Contains(enchantTarget))
            {
                enchantTarget = null;
                chosenEnchant = null;
            }
            DrawEnchantGear(inventory, gear);
            if (enchantTarget == null)
            {
                EnchantCard(new Rect(WorkbenchX, 185, WorkbenchWidth, 86), "Selected equipment");
                GUI.Label(new Rect(417, 225, 516, 29), "Choose a piece of equipment to inspect its affixes.");
                return;
            }

            var item = enchantTarget.MyItem;
            bool equipped = inventory.EquipmentSlots.Contains(enchantTarget);
            bool locked = equipped && GameData.InCombat;
            bool enchanted = EquipmentEnchantments.ReadAffixes(item.Id, out _, out var current, out int tier,
                out var primary, out string spellId);

            var header = new Rect(WorkbenchX, 185, WorkbenchWidth, 58);
            EnchantSurface(header);
            DrawIcon(item.ItemIcon, new Rect(417, 195, 38, 38));
            int rank = EquipmentFusion.RankOf(enchantTarget.Quantity);
            string name = item.ItemName + (rank > 0 ? $" {EquipmentFusion.RankLabel(enchantTarget.Quantity)}" : "");
            GUI.Label(new Rect(467, 191, 473, 24), new GUIContent(name, name), theme.RowName);
            string location = (equipped ? "Equipped" : "Backpack") + (EquipmentEnchantments.Hands(item) == 2 ? " · Two-handed: enchantments count double" : "");
            GUI.Label(new Rect(467, 216, 473, 17), location + (locked ? " · Leave combat to enchant equipped gear" : ""), theme.Column);

            var currentCard = new Rect(WorkbenchX, 251, WorkbenchWidth, 122);
            EnchantCard(currentCard, "Current affixes");
            DrawAffixRow(284, "Primary", enchanted ? EquipmentEnchantments.DescribeItemPrimary(item, enchantTarget.Quantity, primary, tier)
                : "Random core stat on first enchant");
            DrawAffixRow(312, "Secondary", enchanted ? EquipmentEnchantments.DescribeItemSecondary(item, enchantTarget.Quantity, current, tier)
                : "Choose an effect below");
            DrawAffixRow(340, "Tertiary", enchanted ? EquipmentEnchantments.DescribeTertiary(spellId, tier, includeSlot: false, rank: Math.Max(0, EquipmentFusion.RankOf(enchantTarget.Quantity)), hands: EquipmentEnchantments.Hands(item))
                : "Equal chance for each eligible class or Atlas spell");
            if (enchanted && EnchantButton(new Rect(733, 254, 211, 24), "Remove · " + EnchantCost(0),
                !locked && CanSpend(inventory, essence, 0), theme.Tab))
            {
                if (EquipmentEnchantments.Change(inventory, enchantTarget, current, 0, out status))
                {
                    chosenEnchant = null;
                    return;
                }
            }

            DrawSecondaryEnchant(inventory, essence, item, enchanted, current, tier, locked);
            if (enchanted) DrawAffixRerolls(inventory, essence, item, current, tier, primary, spellId, locked);
        }

        private void DrawEnchantGear(Inventory inventory, ItemIcon[] gear)
        {
            EnchantCard(new Rect(22, 185, 370, 439), "Equipment");
            if (gear.Length == 0)
                GUI.Label(new Rect(34, 225, 340, 26), "No equipment can be enchanted.");
            scroll = GUI.BeginScrollView(new Rect(33, 225, 348, 386), scroll,
                new Rect(0, 0, 329, Math.Max(385, gear.Length * RowHeight)));
            for (int i = 0; i < gear.Length; i++)
            {
                var slot = gear[i];
                var item = slot.MyItem;
                int rank = EquipmentFusion.RankOf(slot.Quantity);
                float y = i * RowHeight;
                PaintRow(y, i, 325);
                DrawIcon(item.ItemIcon, new Rect(4, y + 3, 29, 29));
                string worn = inventory.EquipmentSlots.Contains(slot) ? " · Equipped" : "";
                string name = item.ItemName + (rank > 0 ? $" {EquipmentFusion.RankLabel(slot.Quantity)}" : "") + worn;
                if (GUI.Button(new Rect(41, y + 3, 280, 29), new GUIContent(name, name),
                    slot == enchantTarget ? theme.SelectedGearRow : theme.GearRow))
                {
                    if (enchantTarget != slot) { chosenEnchant = null; status = null; }
                    enchantTarget = slot;
                }
            }
            GUI.EndScrollView();
        }

        private void DrawSecondaryEnchant(Inventory inventory, int essence, Item item, bool enchanted,
            EquipmentEnchantments.Kind current, int tier, bool locked)
        {
            EnchantCard(new Rect(WorkbenchX, 381, WorkbenchWidth, 145), "Secondary enchantment");
            var options = EquipmentEnchantments.Options(item).ToArray();
            var choice = chosenEnchant ?? current;
            if (!enchanted && !chosenEnchant.HasValue || !options.Contains(choice)) choice = options[0];
            // One row of categories, and up to two rows with the effects of the open one.
            var categories = options.Select(EquipmentEnchantments.CategoryOf).Distinct().OrderBy(category => category).ToArray();
            int open = Array.IndexOf(categories, EquipmentEnchantments.CategoryOf(choice));
            int turned = theme.Tabs(new Rect(417, 412, 529, 21), open, categories.Select(EquipmentEnchantments.CategoryName).ToArray(), gap: 4);
            var effects = options.Where(kind => EquipmentEnchantments.CategoryOf(kind) == categories[turned]).ToArray();
            if (turned != open) choice = effects[0];
            const int columns = 6;
            for (int start = 0; start < effects.Length; start += columns)
            {
                int count = Math.Min(columns, effects.Length - start), chosen = Array.IndexOf(effects, choice) - start;
                int clicked = theme.Tabs(new Rect(417, 436 + start / columns * 22, 533f * count / columns - 4f, 20), chosen,
                    effects.Skip(start).Take(count).Select(EquipmentEnchantments.Name).ToArray(), gap: 4);
                if (clicked != chosen && clicked >= 0 && clicked < count) choice = effects[start + clicked];
            }
            chosenEnchant = choice;

            bool replace = enchanted && choice != current;
            int targetTier = !enchanted ? 1 : replace ? tier : tier + 1;
            if (targetTier > EquipmentEnchantments.MaxTier)
            {
                GUI.Label(new Rect(417, 480, 523, 38), "Maximum tier reached. Choose another effect to replace it.", theme.EnchantDetail);
                return;
            }
            string gem = enchanted && !replace ? EquipmentEnchantments.UpgradeGem(targetTier) : null;
            string[] gems = replace ? EquipmentEnchantments.ReplaceGems(tier) : Array.Empty<string>();
            bool affordable = (replace ? essence >= EquipmentEnchantments.ReplaceEssence(tier) && inventory.Gold >= EquipmentEnchantments.ReplaceGold(tier)
                    && EquipmentEnchantments.OwnsGems(inventory, gems) : CanSpend(inventory, essence, targetTier))
                && (gem == null || EquipmentEnchantments.CountMaterial(inventory, gem) > 0);
            string preview = EquipmentEnchantments.Description(choice, targetTier, hands: EquipmentEnchantments.Hands(item));
            if (gem != null) preview += $"\n{EquipmentEnchantments.GemName(gem)} · {EquipmentEnchantments.CountMaterial(inventory, gem)}/1";
            if (gems.Length > 0)
            {
                string[] missing = gems.Where(one => EquipmentEnchantments.CountMaterial(inventory, one) == 0).Select(EquipmentEnchantments.GemName).ToArray();
                preview += missing.Length == 0 ? $"\nAlso uses this tier's {(gems.Length == 1 ? "upgrade gem" : gems.Length + " upgrade gems")}"
                    : $"\nMissing: {string.Join(", ", missing.Take(2))}{(missing.Length > 2 ? $" and {missing.Length - 2} more" : "")}";
            }
            GUI.Label(new Rect(417, 479, 302, 38), preview, theme.EnchantDetail);
            string action = !enchanted ? "Apply" : replace ? "Replace" : "Upgrade";
            if (EnchantButton(new Rect(727, 482, 219, 28), replace ? $"Replace · {EquipmentEnchantments.ReplaceEssence(tier)} essence + {EquipmentEnchantments.ReplaceGold(tier):N0}g" : $"{action} · {EnchantCost(targetTier)}",
                !locked && affordable, theme.Action) &&
                EquipmentEnchantments.Change(inventory, enchantTarget, choice, targetTier, out status))
                chosenEnchant = choice;
        }

        private void DrawAffixRerolls(Inventory inventory, int essence, Item item, EquipmentEnchantments.Kind current,
            int tier, EquipmentEnchantments.Primary primary, string spellId, bool locked)
        {
            EnchantCard(new Rect(WorkbenchX, 533, WorkbenchWidth, 91), "Reroll affixes");
            GUI.Label(new Rect(735, 536, 210, 26), EnchantCost(tier) + " each", theme.Column);
            bool affordable = CanSpend(inventory, essence, tier);
            bool canAct = !locked && affordable;
            bool canRollSpell = EquipmentEnchantments.TertiaryOptions(spellId).Length > 0;
            var alternatives = EquipmentEnchantments.Options(item).Where(kind => kind != current).ToArray();
            string primaryLabel = primary == EquipmentEnchantments.Primary.None ? "Roll primary" : "Reroll primary";
            string tertiaryLabel = spellId == null ? "Roll tertiary" : "Reroll tertiary";
            if (EnchantButton(new Rect(417, 568, 170, 25), primaryLabel, canAct, theme.Tab))
                EquipmentEnchantments.Reroll(inventory, enchantTarget, tertiary: false, out status);
            if (EnchantButton(new Rect(596, 568, 170, 25), "Reroll secondary", canAct && alternatives.Length > 0, theme.Tab))
            {
                var rolled = alternatives[UnityEngine.Random.Range(0, alternatives.Length)];
                if (EquipmentEnchantments.Change(inventory, enchantTarget, rolled, tier, out status, random: true)) chosenEnchant = rolled;
            }
            if (EnchantButton(new Rect(775, 568, 170, 25), tertiaryLabel, canAct && canRollSpell, theme.Tab))
                EquipmentEnchantments.Reroll(inventory, enchantTarget, tertiary: true, out status);

            if (!canRollSpell)
                GUI.Label(new Rect(417, 595, 527, 23), "No other eligible class or Atlas spell is available.", theme.EnchantDetail);
            else if (!affordable)
                GUI.Label(new Rect(417, 595, 527, 23), "You need more essence or gold to reroll.", theme.EnchantDetail);
        }

        private void DrawAffixRow(float y, string name, string effect)
        {
            AtlasBoardSkin.Rule(417, y, 528);
            GUI.Label(new Rect(419, y + 1, 97, 27), name, theme.Column);
            GUI.Label(new Rect(517, y + 1, 426, 27), effect, theme.EnchantDetail);
        }

        private void EnchantCard(Rect area, string title)
        {
            EnchantSurface(area);
            AtlasBoardSkin.Header(new Rect(area.x + 2, area.y + 2, area.width - 4, 29));
            GUI.Label(new Rect(area.x + 12, area.y + 2, area.width - 24, 28), title, theme.RowName);
        }

        private void DrawEnchantResource(Rect area, string label, int amount)
        {
            EnchantSurface(area);
            var caption = new Rect(area.x + 8, area.y, area.width - 43, area.height);
            GUI.Label(caption, label, theme.Column);
            GUI.Label(new Rect(area.xMax - 58, area.y, 50, area.height), amount.ToString("N0"), theme.ResourceAmount);
        }

        private static bool CanSpend(Inventory inventory, int essence, int tier) =>
            essence >= EquipmentEnchantments.EssenceCost(tier) && inventory.Gold >= EquipmentEnchantments.GoldCost(tier);

        private static void EnchantSurface(Rect area)
        {
            if (Event.current.type != EventType.Repaint) return;
            AtlasBoardSkin.Fill(area, new Color(.40f, .32f, .23f));
            AtlasBoardSkin.Fill(new Rect(area.x + 1, area.y + 1, area.width - 2, area.height - 2),
                new Color(.096f, .111f, .165f));
        }

        private static string EnchantCost(int tier) =>
            $"{EquipmentEnchantments.EssenceCost(tier)} essence + {EquipmentEnchantments.GoldCost(tier)}g";

        private static bool EnchantButton(Rect bounds, string label, bool available, GUIStyle style)
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && available;
            bool clicked = GUI.Button(bounds, label, style);
            GUI.enabled = enabled;
            return clicked;
        }
    }
}
