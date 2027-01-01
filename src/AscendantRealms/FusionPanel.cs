using System;
using System.Collections.Generic;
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
        private (ItemIcon Slot, Item Item, int Quality) mergeInto;
        private readonly HashSet<(ItemIcon Slot, Item Item, int Quality)> mergeCopies = new HashSet<(ItemIcon, Item, int)>();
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
            mergeInto = default;
            ticks.Clear();
            shardChoice = default;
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
            DrawShards(GameData.PlayerInv, 755, "Merge copies of an item at any level, or use shards of its own rarity.");
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;
            if (review != null)
            {
                DrawEquipmentReview(inventory);
                return;
            }
            if (mergeInto.Slot != null)
            {
                DrawMerge(inventory);
                return;
            }
            if (GUI.Button(new Rect(798, 146, 132, 25), "Merge All", theme.Action))
            {
                review = EquipmentFusion.ReviewAll(inventory);
                reviewScroll = Vector2.zero;
                status = review == null ? "No spare copies to merge." : null;
            }
            var options = EquipmentFusion.Options(inventory);
            Columns(("Item / Fusion Rank", 65), ("Next level and copies", 552), ("Shards instead", 826));
            if (options.Length == 0) GUI.Label(new Rect(25, 212, 930, 24), "No eligible equipment in your backpack or equipped slots.");
            scroll = BeginList(options.Length);
            for (int i = 0; i < options.Length; i++)
            {
                var option = options[i];
                var slot = option.Slot;
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                DrawIcon(slot.MyItem.ItemIcon, new Rect(8, y + 3, 29, 29));
                string itemName = $"{slot.MyItem.ItemName}   {FusionProgress.Label(slot.Quantity)}{(option.Worn ? " · Equipped" : "")}";
                bool hasAffixes = EquipmentEnchantments.ReadAffixes(slot.MyItem.Id, out _, out _, out int tier, out var primary, out string spellId);
                GUI.Label(new Rect(45, y + (hasAffixes ? 0 : 3), 484, hasAffixes ? 20 : 28), itemName, theme.RowName);
                if (hasAffixes)
                    GUI.Label(new Rect(45, y + 18, 484, 19), $"{EquipmentEnchantments.DescribePrimary(primary, tier, false, EquipmentEnchantments.Hands(slot.MyItem))} · {EquipmentEnchantments.DescribeTertiary(spellId, tier, false, hands: EquipmentEnchantments.Hands(slot.MyItem))}");
                Bar(new Rect(532, y + 27, 140, 5), FusionProgress.Share(slot.Quantity));
                string equipped = option.EquippedCopies > 0 ? $" · {option.EquippedCopies} worn" : "";
                GUI.Label(new Rect(532, y, 158, 26), $"{(option.Count == 0 ? "No copies" : option.Count == 1 ? "1 copy" : option.Count + " copies")}{equipped}");
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && option.Count > 0;
                if (GUI.Button(new Rect(694, y + 5, 106, 25), "Choose copies")) OpenMerge(inventory, slot);
                GUI.enabled = enabled;
                DrawShardButton(slot, y, inventory);
            }
            GUI.EndScrollView();
        }

        internal void OpenMerge(Inventory inventory, ItemIcon slot)
        {
            mergeInto = Tick(slot);
            mergeCopies.Clear();
            mergeCopies.UnionWith(EquipmentFusion.Suggested(inventory, slot).Select(Tick));
            reviewScroll = Vector2.zero;
            status = null;
        }

        private static void Bar(Rect rect, float share, float more = 0f)
        {
            if (Event.current.type != EventType.Repaint) return;
            AtlasBoardSkin.Fill(rect, AtlasBoardSkin.Ink);
            if (more > 0f) AtlasBoardSkin.Fill(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(share + more), rect.height), new Color(.45f, .75f, .45f));
            AtlasBoardSkin.Fill(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(share), rect.height), new Color(1f, .78f, .3f));
        }

        // One item, every copy that can go into it, and what comes out.
        private void DrawMerge(Inventory inventory)
        {
            var target = mergeInto.Slot;
            if (Tick(target) != mergeInto) { mergeInto = default; status = "Your items changed. Choose again."; return; }
            var copies = EquipmentFusion.Copies(inventory, target);
            mergeCopies.IntersectWith(copies.Select(Tick));
            var plan = EquipmentFusion.Review(inventory, target, copies.Where(slot => mergeCopies.Contains(Tick(slot))));
            int rank = EquipmentFusion.RankOf(target.Quantity), reached = plan?.Reached ?? target.Quantity, needed = FusionProgress.Needed(target.Quantity);
            int added = copies.Where(slot => mergeCopies.Contains(Tick(slot))).Sum(slot => FusionProgress.Worth(slot.Quantity));
            DrawIcon(target.MyItem.ItemIcon, new Rect(25, 185, 48, 48));
            GUI.Label(new Rect(84, 180, 600, 26), $"{target.MyItem.ItemName}  {FusionProgress.Label(target.Quantity)}" + (plan == null ? "" : $"  →  {FusionProgress.Label(reached)}"), theme.RowName);
            GUI.Label(new Rect(84, 204, 600, 24), $"Next level: {FusionProgress.Of(target.Quantity) + added} of {needed} copies. Stats, affixes and effects +{EquipmentFusion.Growth(rank) * 100f:0}%"
                + (EquipmentFusion.RankOf(reached) > rank ? $" → +{EquipmentFusion.Growth(EquipmentFusion.RankOf(reached)) * 100f:0}%." : "."));
            Bar(new Rect(84, 230, 590, 7), FusionProgress.Share(target.Quantity), added / (float)needed);
            bool wornCopy = plan != null && plan.EquippedConsumed > 0, blocked = plan != null && plan.IncludesEquipped && GameData.InCombat, enabled = GUI.enabled;
            GUI.enabled = enabled && plan != null && !blocked;
            if (GUI.Button(new Rect(745, 181, 185, 27), $"Merge ({mergeCopies.Count})", theme.Action))
            {
                status = plan.Commit(inventory) ? $"{target.MyItem.ItemName} is now {FusionProgress.Label(target.Quantity)}." : "Your items changed. Choose again.";
                GUI.enabled = enabled;
                mergeInto = default;
                return;
            }
            GUI.enabled = enabled;
            if (GUI.Button(new Rect(745, 212, 88, 25), copies.Length > 0 && mergeCopies.Count == copies.Length ? "Tick none" : "Tick all", theme.Tab))
            {
                if (mergeCopies.Count == copies.Length) mergeCopies.Clear(); else mergeCopies.UnionWith(copies.Select(Tick));
            }
            if (GUI.Button(new Rect(842, 212, 88, 25), "Back", theme.Tab)) { mergeInto = default; return; }
            GUI.Label(new Rect(25, 243, 905, 24), blocked ? "Leave combat to merge equipped gear." : wornCopy ? "A piece you are wearing is ticked and will be used up."
                : FusionProgress.Of(reached) > 0 && EquipmentFusion.RankOf(reached) > rank ? "What goes past a level counts towards the next one." : "Each level is worth twice the one before: a +1 counts as 2 copies, a +4 as 16. Enchanted copies are never used.");
            reviewScroll = GUI.BeginScrollView(new Rect(20, 272, 960, 348), reviewScroll, new Rect(0, 0, 934, Mathf.Max(347, copies.Length * RowHeight)));
            var worn = new HashSet<ItemIcon>(inventory.EquipmentSlots);
            for (int i = 0; i < copies.Length; i++)
            {
                var slot = copies[i];
                float y = i * RowHeight;
                PaintRow(y, i, 934);
                bool ticked = mergeCopies.Contains(Tick(slot));
                if (LootBreakdown.TickBox(new Rect(8, y + 8, 20, 20), ticked, theme)) { if (ticked) mergeCopies.Remove(Tick(slot)); else mergeCopies.Add(Tick(slot)); }
                DrawIcon(slot.MyItem.ItemIcon, new Rect(38, y + 3, 29, 29));
                GUI.Label(new Rect(75, y + 3, 484, 28), $"{slot.MyItem.ItemName}  {FusionProgress.Label(slot.Quantity)}{(worn.Contains(slot) || slot == inventory.CharmSlot ? " · Equipped" : "")}", theme.RowName);
                int worth = FusionProgress.Worth(slot.Quantity);
                GUI.Label(new Rect(600, y + 3, 320, 28), $"Counts as {worth} {(worth == 1 ? "copy" : "copies")} · {FusionProgress.Percent(worth / (float)needed)} of a level");
            }
            GUI.EndScrollView();
        }

        private void DrawEquipmentReview(Inventory inventory)
        {
            string kept = review.EnchantedUpgrades > 0 ? $" {review.EnchantedUpgrades} of the items {(review.EnchantedUpgrades == 1 ? "keeps its" : "keep their")} enchantments." : "";
            GUI.Label(new Rect(25, 181, 900, 28), $"Merge {review.CopyCount} spare {(review.CopyCount == 1 ? "copy" : "copies")} from your bags. Nothing you wear is used up.{kept}");
            var results = review.Results;
            reviewScroll = GUI.BeginScrollView(new Rect(25, 214, 910, 340), reviewScroll,
                new Rect(0, 0, 880, Math.Max(338, results.Length * RowHeight)));
            for (int i = 0; i < results.Length; i++)
            {
                var result = results[i];
                float y = i * RowHeight;
                DrawIcon(result.Item.ItemIcon, new Rect(3, y + 3, 29, 29));
                GUI.Label(new Rect(41, y + 3, 825, 29), $"{result.Item.ItemName}  {result.Results} · uses {result.Consumed} {(result.Consumed == 1 ? "copy" : "copies")}");
            }
            GUI.EndScrollView();
            float yButton = 570;
            bool blocked = review.IncludesEquipped && GameData.InCombat;
            if (blocked) GUI.Label(new Rect(330, yButton, 500, 29), "Leave combat to merge equipped gear.");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !blocked;
            if (GUI.Button(new Rect(25, yButton, 185, 29), "Confirm merge", theme.Action))
            {
                status = review.Commit(inventory) ? "Equipment upgraded." : "Your items changed. Choose Merge All again.";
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
