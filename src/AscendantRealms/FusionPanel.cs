using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Sprites;

namespace AscendantRealms
{
    internal sealed partial class FusionPanel
    {
        private const int RowHeight = 38;
        private readonly FusionGameplay fusion;
        private readonly string[] tabs = { "Spell scrolls", "Keystones", "Equipment", "Enchanting", "Break down" };
        private AtlasUiTheme theme;
        private int tab;
        private Vector2 scroll, reviewScroll;
        private EquipmentFusion review;
        private ItemIcon enchantTarget;
        private EquipmentEnchantments.Kind? chosenEnchant;
        private string status;

        internal FusionPanel(FusionGameplay fusion) { this.fusion = fusion; }

        internal void SelectTab(int next)
        {
            if (next == tab) return;
            tab = next;
            scroll = Vector2.zero;
            review = null;
            shardSlot = null;
            breaking = null;
            status = null;
        }

        internal void ShowAltarForTest(ItemIcon slot, EquipmentEnchantments.Kind kind)
        {
            SelectTab(3);
            enchantTarget = slot;
            chosenEnchant = kind;
        }

        internal void Draw(AtlasUiTheme ui)
        {
            theme = ui;
            if (!FusionTestSession.IsActive(GameData.PlayerStats))
            {
                GUI.Label(new Rect(25, 115, 940, 28), "Load a character to merge spells or equipment.");
                return;
            }
            int next = theme.Tabs(new Rect(22, 111, 640, 29), tab, tabs, gap: 5);
            SelectTab(next);
            if (tab == 0) DrawSpells();
            else if (tab == 1) DrawKeystones();
            else if (tab == 2) DrawEquipment();
            else if (tab == 3) DrawEnchanting();
            else DrawBreakDown();
            AtlasBoardSkin.Rule(22, 632, 945);
            GUI.Label(new Rect(25, 638, 945, 27), status ?? fusion?.Status ?? "", theme.Status);
        }

        private void DrawSpells()
        {
            if (fusion == null || !fusion.Available)
            {
                GUI.Label(new Rect(25, 148, 935, 24), "Spell fusion unavailable. Check lunaris.log.");
                return;
            }
            bool test = FusionTestSession.IsIsolatedProfile;
            GUI.Label(new Rect(25, 145, 540, 24), "Merge matching scrolls. One is kept for each unknown spell.");
            if (fusion.CanClaimMinorRegeneration(GameData.PlayerStats)
                && GUI.Button(new Rect(555, 146, 230, 25), "Claim Minor Regeneration scroll", theme.Action))
                status = fusion.ClaimMinorRegeneration(GameData.PlayerStats) ? "Minor Regeneration scroll added to your Spells bag." : "Could not add the scroll.";
            var options = fusion.ScrollOptions();
            var readySpells = options.Where(option => CanMergeScrolls(option.Spell, option.Spendable)).Select(option => option.Spell).ToArray();
            bool panelEnabled = GUI.enabled;
            GUI.enabled = panelEnabled && readySpells.Length > 0;
            if (GUI.Button(new Rect(798, 146, 132, 25), "Merge All", theme.Action))
            {
                int merged = 0;
                string problem = null;
                foreach (var spell in readySpells)
                {
                    if (fusion.UpgradeSpell(spell, all: true)) merged++;
                    else if (fusion.Status != null) problem = fusion.Status;
                }
                status = merged > 0 ? $"Upgraded {merged} {(merged == 1 ? "spell" : "spells")}. {problem}".TrimEnd()
                    : problem ?? "No spell scrolls could be merged.";
                GUI.enabled = panelEnabled;
                return;
            }
            GUI.enabled = panelEnabled;
            Columns(("Spell", 65), ("Rank bonus", 265), ("Mana", 374), ("Scrolls needed", 431));
            if (options.Length == 0) GUI.Label(new Rect(25, 212, 930, 24), "No learned spells or spell scrolls.");
            scroll = BeginList(options.Length);
            for (int i = 0; i < options.Length; i++)
            {
                var option = options[i];
                var spell = option.Spell;
                int rank = fusion.SpellRank(spell);
                int copies = fusion.SpellCopies(spell);
                int cost = FusionLedger.SpellCopyCost(rank);
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                DrawIcon(option.Icon ?? spell.SpellIcon, new Rect(8, y + 3, 29, 29));
                GUI.Label(new Rect(45, y + 3, 216, 28), $"{spell.SpellName}  {AtlasRankPreview.RankLabels[rank]}", theme.RowName);
                if (rank > 0)
                {
                    if (FusionGameplay.IsNativeSummon(spell))
                        GUI.Label(new Rect(263, y + 3, 156, 28), $"+{FusionLedger.NativeSummonGrowth(rank, FusionGameplay.HasSpellTierNode(spell)).Health}% pet HP");
                    else if (FusionGameplay.IsHealingSpell(spell))
                        GUI.Label(new Rect(263, y + 3, 156, 28), $"+{SpellLineProgression.HealingPercent(spell, rank)}% healing");
                    else if (FusionGameplay.IsDamageSpell(spell) && !FusionGameplay.DealsNoDamage(spell))
                        GUI.Label(new Rect(263, y + 3, 105, 28), $"+{SpellLineProgression.DamagePercent(spell, rank):0.#}% dmg");
                    else
                        GUI.Label(new Rect(263, y + 3, 105, 28), $"−{rank}% timing");
                }
                GUI.Label(new Rect(370, y + 3, 40, 28), WorldrootGameplay.EffectiveCastingMana(spell, GameData.PlayerStats).ToString());
                string credits = copies > 0 ? $" + {copies} credits" : "";
                string materials = rank == FusionLedger.MaxRank ? "Max rank" : $"Scrolls {option.Spendable}{credits} / {cost}";
                if (!option.Learned && option.Scrolls > 0) materials += " · 1 kept";
                GUI.Label(new Rect(411, y + 3, 225, 28), materials);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && rank < FusionLedger.MaxRank && option.Spendable + copies >= cost;
                if (GUI.Button(new Rect(638, y + 5, 90, 25), rank < FusionLedger.MaxRank ? "Merge to +" + (rank + 1) : "Merge"))
                    MergeSpell(spell, false);
                if (GUI.Button(new Rect(734, y + 5, 85, 25), "Merge max"))
                    MergeSpell(spell, true);
                GUI.enabled = enabled && option.Learned && rank < FusionLedger.MaxRank && copies < FusionLedger.MaxCopies;
                if (test && GUI.Button(new Rect(824, y + 5, 108, 25), "Add test credits"))
                    status = fusion.SupplyTestSpellCopies(spell) ? "Test copies supplied for " + spell.SpellName + "." : fusion.Status;
                GUI.enabled = enabled;
            }
            GUI.EndScrollView();
        }

        private bool CanMergeScrolls(Spell spell, int scrolls)
        {
            int cost = FusionLedger.SpellCopyCost(fusion.SpellRank(spell));
            return cost > 0 && scrolls + fusion.SpellCopies(spell) >= cost;
        }

        private void MergeSpell(Spell spell, bool all) =>
            status = fusion.UpgradeSpell(spell, all) ? $"{spell.SpellName} reached +{fusion.SpellRank(spell)}."
                : fusion.Status ?? "Fusion unavailable.";

        private void DrawKeystones()
        {
            if (fusion == null || !fusion.Available)
            {
                GUI.Label(new Rect(25, 148, 935, 24), "Keystone fusion is unavailable.");
                return;
            }
            GUI.Label(new Rect(25, 145, 930, 24), "Keystone mana compounds each fusion rank. Major attacks and summons have the highest costs.");
            var options = KeystoneOptions();
            Columns(("Keystone", 65), ("Constellation", 318), ("Scrolls needed", 549));
            scroll = BeginList(options.Length);
            for (int i = 0; i < options.Length; i++)
            {
                var item = options[i];
                int cost = FusionLedger.CopyCost(item.Rank);
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                DrawIcon(item.Icon, new Rect(8, y + 3, 29, 29));
                GUI.Label(new Rect(45, y + 3, 263, 28), $"{item.Name}  {AtlasRankPreview.RankLabels[item.Rank]}", theme.RowName);
                GUI.Label(new Rect(298, y + 3, 196, 28), item.Unlocked
                    ? item.Constellation : $"{item.Constellation} · Locked");
                string state = item.Rank == FusionLedger.MaxRank ? "Max rank" : $"{item.Copies} / {cost}";
                DrawIcon(item.ScrollIcon, new Rect(501, y + 7, 21, 21), frame: false);
                GUI.Label(new Rect(529, y + 3, 95, 28), state);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && item.Rank < FusionLedger.MaxRank && item.Copies >= cost;
                if (GUI.Button(new Rect(638, y + 5, 104, 25), "Merge"))
                    MergeKeystone(item, false);
                if (GUI.Button(new Rect(752, y + 5, 110, 25), "Merge max"))
                    MergeKeystone(item, true);
                GUI.enabled = enabled;
            }
            GUI.EndScrollView();
        }

        internal readonly struct KeystoneOption
        {
            internal readonly int Branch, Node, Rank, Copies;
            internal readonly FusionGameplay.PaladinArt? Art;
            internal readonly string Name, Constellation;
            internal readonly bool Unlocked;
            internal readonly Sprite Icon, ScrollIcon;

            internal KeystoneOption(int branch, int node, FusionGameplay.PaladinArt? art, string name, string constellation,
                int rank, int copies, bool unlocked, Sprite icon, Sprite scrollIcon)
            {
                (Branch, Node, Art, Name, Constellation, Rank, Copies, Unlocked, Icon, ScrollIcon) =
                    (branch, node, art, name, constellation, rank, copies, unlocked, icon, scrollIcon);
            }
        }

        internal KeystoneOption[] KeystoneOptions()
        {
            var options = FusionGameplay.IsPaladin(GameData.PlayerStats)
                ? FusionGameplay.PaladinAvailableArts.Select(art => new KeystoneOption(
                    PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art), art,
                    FusionGameplay.PaladinArtName(art), FusionGameplay.PaladinBranchName(art),
                    fusion.PaladinRank(art), fusion.PaladinScrollCount(art), fusion.OwnPaladinArt(art),
                    fusion.PaladinSpell(art).SpellIcon, fusion.PaladinScrollIcon(art)))
                : FusionGameplay.AllKeystones().Select(item => new KeystoneOption(
                    item.Branch, item.Node, null, GrandAtlas.Name(item.Branch, item.Node), GrandAtlas.Specs[item.Branch],
                    fusion.AbilityRank(item.Branch, item.Node), fusion.AbilityCopies(item.Branch, item.Node),
                    fusion.OwnAbility(item.Branch, item.Node), fusion.KeystoneIcon(item.Branch, item.Node),
                    fusion.KeystoneIcon(item.Branch, item.Node, scroll: true)));
            return options.OrderByDescending(item => item.Copies > 0).ThenByDescending(item => item.Unlocked).ThenBy(item => item.Name).ToArray();
        }

        internal bool MergeKeystone(KeystoneOption item, bool all)
        {
            bool merged = item.Art.HasValue ? fusion.FusePaladinArt(item.Art.Value, all) : fusion.UpgradeAbility(item.Branch, item.Node, all);
            if (merged)
            {
                int rank = item.Art.HasValue ? fusion.PaladinRank(item.Art.Value) : fusion.AbilityRank(item.Branch, item.Node);
                status = $"{item.Name} reached +{rank}.";
            }
            else status = fusion.Status ?? "Keystone fusion unavailable.";
            return merged;
        }

        private void DrawEquipment()
        {
            GUI.Label(new Rect(25, 145, 755, 24), $"Merge matching items at the same Fusion Rank, or use fusion shards instead. You have {Salvage.Shards(GameData.PlayerInv):N0} shards.");
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;
            if (review != null)
            {
                DrawEquipmentReview(inventory);
                return;
            }
            if (GUI.Button(new Rect(798, 146, 132, 25), "Merge All", theme.Action))
            {
                review = EquipmentFusion.ReviewAll(inventory);
                reviewScroll = Vector2.zero;
                status = review == null ? "No upgrades available with the unenchanted copies you have." : null;
            }
            var options = EquipmentFusion.Options(inventory);
            Columns(("Item / Fusion Rank", 65), ("Unenchanted copies", 552));
            if (options.Length == 0) GUI.Label(new Rect(25, 212, 930, 24), "No eligible equipment in your backpack or equipped slots.");
            scroll = BeginList(options.Length);
            for (int i = 0; i < options.Length; i++)
            {
                var option = options[i];
                var slot = option.Slot;
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                DrawIcon(slot.MyItem.ItemIcon, new Rect(8, y + 3, 29, 29));
                string itemName = $"{slot.MyItem.ItemName}   {EquipmentFusion.RankLabel(slot.Quantity)}{(option.Worn ? " · Equipped" : "")}";
                bool hasAffixes = EquipmentEnchantments.ReadAffixes(slot.MyItem.Id, out _, out _, out int tier, out var primary, out string spellId);
                GUI.Label(new Rect(45, y + (hasAffixes ? 0 : 3), 484, hasAffixes ? 20 : 28), itemName, theme.RowName);
                if (hasAffixes)
                    GUI.Label(new Rect(45, y + 18, 484, 19), $"{EquipmentEnchantments.DescribePrimary(primary, tier, false, EquipmentEnchantments.Hands(slot.MyItem))} · {EquipmentEnchantments.DescribeTertiary(spellId, tier, false, hands: EquipmentEnchantments.Hands(slot.MyItem))}");
                string equipped = option.EquippedCopies > 0 ? $" · {option.EquippedCopies} equipped" : "";
                GUI.Label(new Rect(532, y + 3, 158, 28), $"{option.Count} / {option.Required}{equipped}");
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && option.Count >= option.Required;
                if (GUI.Button(new Rect(694, y + 5, 106, 25), "Review merge"))
                {
                    review = EquipmentFusion.Review(inventory, slot);
                    status = review == null ? "There aren’t enough copies at the same rank." : null;
                }
                GUI.enabled = enabled;
                DrawShardButton(slot, y, inventory);
            }
            GUI.EndScrollView();
        }

        private void DrawEquipmentReview(Inventory inventory)
        {
            if (review.IsBulk)
            {
                string equipped = review.EquippedConsumed > 0 ? $" · {review.EquippedConsumed} equipped copies will be consumed" : "";
                string kept = review.EnchantedUpgrades > 0 ? $" · {review.EnchantedUpgrades} upgrades keep their enchantments" : "";
                GUI.Label(new Rect(25, 181, 900, 28), $"Merge {review.CopyCount} unenchanted copies{equipped}{kept}.");
                var results = review.Results;
                reviewScroll = GUI.BeginScrollView(new Rect(25, 214, 910, 340), reviewScroll,
                    new Rect(0, 0, 880, Math.Max(338, results.Length * RowHeight)));
                for (int i = 0; i < results.Length; i++)
                {
                    var result = results[i];
                    float y = i * RowHeight;
                    DrawIcon(result.Item.ItemIcon, new Rect(3, y + 3, 29, 29));
                    GUI.Label(new Rect(41, y + 3, 825, 29), $"{result.Item.ItemName} · consumes {result.Consumed} · produces {result.Results}");
                }
                GUI.EndScrollView();
            }
            else
            {
                DrawIcon(review.Icon, new Rect(25, 185, 48, 48));
                GUI.Label(new Rect(84, 184, 885, 26), $"{review.ItemName} +{review.Rank} → +{review.Rank + 1}");
                string equipped = review.EquippedConsumed > 0 ? $" ({review.EquippedConsumed} equipped)" : "";
                GUI.Label(new Rect(84, 210, 885, 26), $"Consumes {review.CopyCount} unenchanted +{review.Rank} copies{equipped}.");
                GUI.Label(new Rect(84, 235, 885, 24), $"Stats, affixes and effects +{EquipmentFusion.Growth(review.Rank) * 100f:0}% → +{EquipmentFusion.Growth(review.Rank + 1) * 100f:0}%."
                    + (review.EnchantedUpgrades > 0 ? " This upgrade keeps all enchantments and strengthens them too." : ""));
            }
            float yButton = review.IsBulk ? 570 : 266;
            bool blocked = review.IncludesEquipped && GameData.InCombat;
            if (blocked) GUI.Label(new Rect(330, yButton, 500, 29), "Leave combat to merge equipped gear.");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !blocked;
            if (GUI.Button(new Rect(25, yButton, 185, 29), "Confirm merge", theme.Action))
            {
                status = review.Commit(inventory) ? "Equipment upgraded." : "Your items changed. Review the merge again.";
                review = null;
            }
            GUI.enabled = enabled;
            if (GUI.Button(new Rect(222, yButton, 94, 29), "Cancel")) review = null;
        }

        private Vector2 BeginList(int count) =>
            GUI.BeginScrollView(new Rect(20, 206, 960, 414), scroll,
                new Rect(0, 0, 934, Mathf.Max(413, count * RowHeight)));

        private void Columns(params (string Name, float X)[] columns)
        {
            AtlasBoardSkin.Header(new Rect(21, 174, 943, 30));
            foreach (var column in columns)
                GUI.Label(new Rect(column.X, 174, 190, 30), column.Name, theme.Column);
        }

        private static void PaintRow(float y, int index, float width)
        {
            if (Event.current.type != EventType.Repaint) return;
            AtlasBoardSkin.Fill(new Rect(0, y, width, RowHeight - 1), index % 2 == 0
                ? new Color(.169f, .189f, .267f) : new Color(.138f, .157f, .226f));
        }

        internal static void DrawIcon(Sprite sprite, Rect rect, bool frame = true)
        {
            if (Event.current.type != EventType.Repaint || sprite == null || sprite.texture == null) return;
            if (frame)
            {
                AtlasBoardSkin.Fill(new Rect(rect.x - 1, rect.y - 1, rect.width + 2, rect.height + 2), AtlasBoardSkin.Bronze);
                AtlasBoardSkin.Fill(rect, AtlasBoardSkin.Ink);
            }
            Vector4 uv = DataUtility.GetOuterUV(sprite);
            Rect image = sprite.rect;
            float scale = Mathf.Min(rect.width / image.width, rect.height / image.height);
            float width = image.width * scale, height = image.height * scale;
            var destination = new Rect(rect.center.x - width / 2f, rect.center.y - height / 2f, width, height);
            GUI.DrawTextureWithTexCoords(destination, sprite.texture, new Rect(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y), true);
        }
    }
}
