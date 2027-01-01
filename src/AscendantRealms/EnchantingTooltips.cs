using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly ConditionalWeakTable<ItemInfoWindow, TooltipDescription> itemDescriptions =
            new ConditionalWeakTable<ItemInfoWindow, TooltipDescription>();
        private sealed class DisplayedQuality { internal int Value; }
        private static readonly ConditionalWeakTable<ItemInfoWindow, DisplayedQuality> tooltipEquipmentQuality =
            new ConditionalWeakTable<ItemInfoWindow, DisplayedQuality>();
        private static readonly ConditionalWeakTable<CompareEquipment, TooltipDescription> comparisonDescriptions =
            new ConditionalWeakTable<CompareEquipment, TooltipDescription>();
        private static readonly ConditionalWeakTable<TMP_Text, TitleLayout> tooltipTitles =
            new ConditionalWeakTable<TMP_Text, TitleLayout>();
        private static readonly string[] PrimaryStatLabels = { null, "Str", "End", "Dex", "Agi", "Int", "Wis", "Cha" };
        private static readonly Dictionary<string, FieldInfo> ItemStatLabels = FindStatLabels(typeof(ItemInfoWindow));
        private static readonly Dictionary<string, FieldInfo> CompareStatLabels = FindStatLabels(typeof(CompareEquipment));
        private static readonly ConditionalWeakTable<TMP_Text, StatMargins> bracketedMargins =
            new ConditionalWeakTable<TMP_Text, StatMargins>();

        private sealed class StatMargins
        {
            internal readonly Vector4 Value;
            internal StatMargins(TMP_Text label) => Value = label.margin;
        }

        private static Dictionary<string, FieldInfo> FindStatLabels(Type panel) => PrimaryStatLabels.Skip(1)
            .Concat(new[] { "AC", "Res", "HP", "Mana", "DMGNum", "MR", "ER", "PR", "VR" })
            .ToDictionary(name => name, name => AccessTools.Field(panel, name), StringComparer.Ordinal);

        private void InstallEnchantingTooltipHooks()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "DisplayItem"),
                prefix: PatchMethod(nameof(PrepareItemDescription)), postfix: PatchMethod(nameof(ShowItemAffixes)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CompareEquipment), "DisplayItem"),
                prefix: PatchMethod(nameof(PrepareComparison)), postfix: PatchMethod(nameof(ShowComparisonAffixes)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CompareItems"),
                postfix: PatchMethod(nameof(ArrangeComparisonPanels)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "LoadSpellDetails", new[] { typeof(Spell), typeof(bool) }),
                prefix: PatchMethod(nameof(NoteDetailedAura)), postfix: PatchMethod(nameof(ShowItemProcDetails)),
                transpiler: PatchMethod(nameof(PatchAuraDetailStats)));
        }

        private static void PrepareItemDescription(ItemInfoWindow __instance, GameObject ___ParentWindow, out bool __state)
        {
            __state = ___ParentWindow != null && !___ParentWindow.activeSelf;
            if (__state && itemDescriptions.TryGetValue(__instance, out var previous)) previous.Restore();
            if (__state) RestoreBracketedMargins(__instance, ItemStatLabels);
        }

        private static void ShowItemAffixes(ItemInfoWindow __instance, Item __0, int __2, bool __state,
            GameObject ___ParentWindow, TMP_Text ___ItemName, TMP_Text ___Lore, Color ___ActiveStat, RectTransform ___RootCanvasRect)
        {
            if (!__state || ___ParentWindow == null || !___ParentWindow.activeSelf || ___ItemName == null || ___Lore == null) return;
            tooltipEquipmentQuality.GetValue(__instance, _ => new DisplayedQuality()).Value = __2;
            ShowNativeEquipmentRank(__0, __2, ___ItemName);
            if (!EquipmentEnchantments.ReadAffixes(__0?.Id, out _, out var kind, out int tier, out var primary, out string spellId))
            {
                FitTitle(___ItemName, true);
                ___ItemName.ForceMeshUpdate();
                bool fullTitleNeeded = ___ItemName.isTextTruncated;
                bool dungeonGear = DungeonLoot.IsDungeonGear(__0);
                bool equippedEffects = HasEquipmentEffects(__0) || FusionProgress.TooltipLine(__0).Length > 0;
                if ((dungeonGear || equippedEffects || fullTitleNeeded) && ___ParentWindow.transform is RectTransform detailWindow)
                {
                    var details = itemDescriptions.GetValue(__instance,
                        _ => new TooltipDescription(detailWindow, ___Lore, ___ItemName, ___Lore));
                    string lore = dungeonGear || equippedEffects ? WithFusionProgress(__0, DungeonTooltipLore(__0, __2)) : ___Lore.text;
                    if (dungeonGear || equippedEffects) lore = TooltipColors.Paint(lore);
                    if (fullTitleNeeded) lore = ___ItemName.text + (string.IsNullOrEmpty(lore) ? "" : "\n\n" + lore);
                    details.Show(__instance, ___RootCanvasRect, RarityHeading(__0, __2, dungeonGear ? "Dungeon gear" : equippedEffects ? "Equipment effects" : "Item details"), lore);
                }
                TintTitle(__0, __2, ___ItemName);
                return;
            }
            var window = ___ParentWindow.transform as RectTransform;
            if (window == null) return;
            ShowBracketedItemStats(__instance, ItemStatLabels, __0, __2, kind, tier, primary);

            var description = itemDescriptions.GetValue(__instance, _ => new TooltipDescription(window, ___Lore, ___ItemName, ___Lore));
            string itemTitle = ___ItemName.text.Replace(EquipmentEnchantments.EnchantedNameSuffix(kind, tier), "");
            ___ItemName.text = itemTitle;
            FitTitle(___ItemName, true);
            ___ItemName.ForceMeshUpdate();
            bool clippedTitle = ___ItemName.isTextTruncated;

            string nativeLore = WithFusionProgress(__0, DungeonTooltipLore(__0, __2, ___Lore.text.Replace(EquipmentEnchantments.AffixLore(kind, tier, primary, spellId, EquipmentEnchantments.Hands(__0)), "").Trim()));
            int rank = EquipmentFusion.RankOf(__2);
            string rankLabel = clippedTitle && rank > 0 ? $"  Item +{rank}" : "";
            string affixes = AffixStatLines(__0, __2, kind, tier, primary, spellId, ___ActiveStat);
            if (clippedTitle) affixes += "\n\n" + itemTitle;
            description.Show(__instance, ___RootCanvasRect, $"Enchantments  Tier {EquipmentEnchantments.Roman(tier)}{rankLabel}",
                affixes + (nativeLore.Length == 0 ? "" : "\n\n" + TooltipColors.Paint(nativeLore)));
            TintTitle(__0, __2, ___ItemName);
        }

        private static string WithFusionProgress(Item item, string lore) => FusionProgress.TooltipLine(item) is string line && line.Length > 0 ? (line + "\n" + lore).Trim() : lore;

        // Gear with a rarity shows its name, and the name of its rarity, in the same colour as its loot glow.
        private static string RarityHeading(Item item, int quality, string heading)
        {
            int rarity = LootBeamRarity(item, quality);
            return rarity == 0 ? heading : TooltipColors.Tag(RareLootBeam.NameFor(rarity), RareLootBeam.HexFor(rarity)) + "  " + heading;
        }

        private static void TintTitle(Item item, int quality, TMP_Text title)
        {
            int rarity = LootBeamRarity(item, quality);
            if (rarity > 0 && title.text.IndexOf("<color", StringComparison.Ordinal) < 0) title.text = TooltipColors.Tag(title.text, RareLootBeam.HexFor(rarity));
        }

        private static bool HasEquipmentEffects(Item item) => item != null
            && (item.WornEffect != null || item.ItemEffectOnClick != null || item.Aura != null || ItemProcSpells(item).Any());

        private static string DungeonTooltipLore(Item item, int quality, string lore = null)
        {
            if (item == null) return lore ?? "";
            lore = lore ?? item.Lore ?? "";
            var player = GameData.PlayerStats;
            int rank = Math.Max(0, EquipmentFusion.RankOf(quality));
            lore = DungeonLoot.RankedLore(lore, rank);
            lore = DungeonGearBonuses.DescribeForGear(lore, item, rank, player);
            DungeonWornEffects.Register(item.WornEffect);
            if (DungeonWornEffects.MasteryKey(item.WornEffect) != null)
            {
                string text = DungeonWornEffects.Effective(item.WornEffect, rank, player).SpellDesc;
                string heading = $"Worn · {item.WornEffect.SpellName}";
                string baseText = $"{heading}\n{item.WornEffect.SpellDesc}";
                if (lore.Contains(baseText)) lore = lore.Replace(baseText, "").TrimEnd();
                lore += $"\n{heading}\n{text} · {EquipmentMasteryProgress(item.WornEffect, player)}";
            }
            if (AuraMasteryLine(item, player) is string auraLine) lore += "\n" + auraLine;
            if (item.ItemEffectOnClick is Spell use && use != null)
            {
                string values = EquipmentUseValues(use, player, rank);
                if (DungeonItemSpells.TryGet(use, out _) && !string.IsNullOrEmpty(use.SpellDesc))
                    lore = lore.Replace("\n" + use.SpellDesc, "");
                if (!lore.Contains("Use while equipped · " + use.SpellName)) lore += $"\nOn use · {use.SpellName}";
                lore += $"\n{values} · {EquipmentMasteryProgress(use, player)}";
            }
            foreach (var proc in ItemProcSpells(item).Distinct())
            {
                float chance = proc == item.WandEffect ? item.WandProcChance : proc == item.BowEffect
                    ? item.BowProcChance : item.WeaponProcChance;
                string header = FormattableString.Invariant($"On hit · {proc.SpellName} · {chance:0.#}%");
                lore = lore.Replace("\n" + header, "");
                float total = proc == item.WandEffect || proc == item.BowEffect
                    ? ProcChanceDisplay.Ranged(chance, player) : ProcChanceDisplay.MeleeWeapon(chance, player);
                header = $"On hit · {proc.SpellName} · {ProcChanceDisplay.Format(chance, total)}";
                string values = string.Join(" · ", ItemProcValues(proc, player, rank));
                if (values.Length == 0) values = proc.SpellDesc ?? "";
                lore += $"\n{header}\n{values} · {EquipmentMasteryProgress(proc, player)}";
            }
            return (lore + RaidSets.Describe(item)).Trim();
        }

        private static string AffixStatLines(Item item, int quality, EquipmentEnchantments.Kind kind, int tier, EquipmentEnchantments.Primary primary,
            string spellId, Color valueColor)
        {
            string Row(string label, string value) => $"{TooltipColors.Tag(label, TooltipColors.Gold)}  <b>{TooltipColors.Affix(value)}</b>";
            string clarification = EquipmentEnchantments.ItemStatClarification(kind);
            return Row("Primary", EquipmentEnchantments.DescribeItemPrimary(item, quality, primary, tier)) + "\n"
                + Row("Secondary", EquipmentEnchantments.DescribeItemSecondary(item, quality, kind, tier)) + "\n"
                + Row("Tertiary", EquipmentEnchantments.DescribeTertiary(spellId, tier, includeSlot: false,
                    rank: Math.Max(0, EquipmentFusion.RankOf(quality)), hands: EquipmentEnchantments.Hands(item)))
                + (clarification.Length == 0 ? "" : "\n" + clarification);
        }

        // Where the next text in the same row starts, in the label's own space.
        private static float NextColumn(object panel, TMP_Text label)
        {
            var window = panel is CompareEquipment compare ? compare.transform
                : ((GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(panel)).transform;
            var rect = label.rectTransform.rect;
            float next = float.PositiveInfinity;
            foreach (var other in window.GetComponentsInChildren<TMP_Text>())
            {
                if (other == label || !other.isActiveAndEnabled || string.IsNullOrWhiteSpace(other.text)) continue;
                if (!(panel is CompareEquipment) && other.GetComponentInParent<CompareEquipment>() != null) continue;
                other.ForceMeshUpdate();
                var low = label.transform.InverseTransformPoint(other.transform.TransformPoint(other.textBounds.min));
                var high = label.transform.InverseTransformPoint(other.transform.TransformPoint(other.textBounds.max));
                if (low.y < rect.center.y && high.y > rect.center.y && low.x > rect.xMin + label.margin.x + 8f) next = Mathf.Min(next, low.x);
            }
            return next;
        }

        // How far the shown stats run into the text beside them; for the live test.
        internal static float StatOverlapForTest(ItemInfoWindow window)
        {
            float most = float.NegativeInfinity;
            foreach (string name in PrimaryStatLabels.Skip(1))
                if (ItemStatLabels[name]?.GetValue(window) is TMP_Text label && label.text.Contains("("))
                {
                    label.ForceMeshUpdate();
                    most = Mathf.Max(most, label.textBounds.max.x - NextColumn(window, label));
                }
            return most;
        }

        private static void ShowBracketedItemStats(object panel, Dictionary<string, FieldInfo> labels, Item item, int quality,
            EquipmentEnchantments.Kind kind, int tier, EquipmentEnchantments.Primary primary)
        {
            void Show(string field, int basis, int bonus, string unit = "")
            {
                if (field == null || bonus == 0 || !(labels[field]?.GetValue(panel) is TMP_Text label)) return;
                string value = EquipmentEnchantments.BracketedStat(basis, bonus, unit);
                var preferred = label.GetPreferredValues(value, 4096f, 4096f);
                var rect = label.rectTransform.rect;
                var margins = label.margin;
                if (rect.height - margins.y - margins.w < Mathf.Min(rect.height, preferred.y))
                {
                    bracketedMargins.GetValue(label, stat => new StatMargins(stat));
                    margins.y = margins.w = 0f;
                    label.margin = margins;
                }
                float width = Mathf.Min(rect.width - label.margin.x - label.margin.z, NextColumn(panel, label) - rect.xMin - label.margin.x - 5f);
                float height = rect.height - label.margin.y - label.margin.w;
                float scale = Mathf.Min(width > 0f ? width / preferred.x : 1f, height > 0f ? height / preferred.y : 1f);
                label.text = scale < 1.05f
                    ? $"<size={Mathf.Max(1, Mathf.FloorToInt(94f * scale))}%><nobr>{value}</nobr></size>" : $"<nobr>{value}</nobr>";
            }

            if (primary != EquipmentEnchantments.Primary.None)
            {
                var (basis, bonus) = EquipmentEnchantments.PrimaryItemValues(item, quality, primary, tier);
                Show(PrimaryStatLabels[(int)primary], basis, bonus);
            }
            var secondary = EquipmentEnchantments.SecondaryItemStat(item, quality, kind, tier);
            Show(secondary.Field, secondary.Base, secondary.Bonus, secondary.Unit);
        }

        private static void RestoreBracketedMargins(object panel, Dictionary<string, FieldInfo> labels)
        {
            foreach (var field in labels.Values)
                if (field?.GetValue(panel) is TMP_Text label && bracketedMargins.TryGetValue(label, out var original))
                {
                    label.margin = original.Value;
                    bracketedMargins.Remove(label);
                }
        }

        private static void PrepareComparison(CompareEquipment __instance)
        {
            if (comparisonDescriptions.TryGetValue(__instance, out var previous)) previous.Restore();
            RestoreBracketedMargins(__instance, CompareStatLabels);
        }

        private static void ShowComparisonAffixes(CompareEquipment __instance, Item __0, int __1,
            TMP_Text ___ItemName, TMP_Text ___DMGNum, Color ___ActiveCol)
        {
            bool enchanted = EquipmentEnchantments.ReadAffixes(__0?.Id, out _, out var kind, out int tier,
                out var primary, out string spellId);
            ShowNativeEquipmentRank(__0, __1, ___ItemName);
            FitTitle(___ItemName, true);
            if (!enchanted || !(__instance.transform is RectTransform window) || ___ItemName == null || ___DMGNum == null) return;
            ShowBracketedItemStats(__instance, CompareStatLabels, __0, __1, kind, tier, primary);
            var description = comparisonDescriptions.GetValue(__instance,
                _ => new TooltipDescription(window, ___DMGNum, ___ItemName, null));
            ___ItemName.text = ___ItemName.text.Replace(EquipmentEnchantments.EnchantedNameSuffix(kind, tier), "");
            ___ItemName.ForceMeshUpdate();
            int rank = EquipmentFusion.RankOf(__1);
            string rankLabel = ___ItemName.isTextTruncated && rank > 0 ? $"  Item +{rank}" : "";
            description.Show(null, null, $"Enchantments  Tier {EquipmentEnchantments.Roman(tier)}{rankLabel}",
                AffixStatLines(__0, __1, kind, tier, primary, spellId, ___ActiveCol));
        }

        private static void ShowNativeEquipmentRank(Item item, int quality, TMP_Text title)
        {
            if (title == null || item == null || item.Stackable
                || (quality != EquipmentFusion.BlessedQuality && quality != EquipmentFusion.AscendedQuality
                    && !EquipmentFusion.IsAdvancedAscended(quality))) return;
            if (item.RequiredSlot == 0 || (int)item.RequiredSlot == 16) return;
            title.text = $"{item.ItemName} {EquipmentFusion.RankLabel(quality)}";
        }

        private static void ArrangeComparisonPanels(CompareEquipment ___Compare1Script, CompareEquipment ___Compare2Script,
            RectTransform ___RootCanvasRect)
        {
            if (___RootCanvasRect == null || ___Compare1Script == null || !___Compare1Script.gameObject.activeSelf) return;
            var first = (RectTransform)___Compare1Script.transform;
            RectTransform second = ___Compare2Script != null && ___Compare2Script.gameObject.activeSelf
                ? (RectTransform)___Compare2Script.transform : null;
            if (!comparisonDescriptions.TryGetValue(___Compare1Script, out _)
                && (second == null || !comparisonDescriptions.TryGetValue(___Compare2Script, out _))) return;
            var canvas = ___RootCanvasRect;
            Vector3 Corner(RectTransform panel, bool top) => canvas.InverseTransformPoint(panel.TransformPoint(
                new Vector3(0f, top ? panel.rect.yMax : panel.rect.yMin)));
            float space = 8f;
            Vector3 step = canvas.TransformVector(Vector3.up);
            if (second != null)
            {
                float clearance = Corner(first, false).y - Corner(second, true).y;
                if (clearance < space) second.position -= step * (space - clearance);
            }
            float bottom = Corner(second ?? first, false).y;
            float top = Corner(first, true).y;
            if (top - bottom > canvas.rect.height - 2f * space) return;
            float offset = Mathf.Clamp(0f, canvas.rect.yMin + space - bottom, canvas.rect.yMax - space - top);
            first.position += step * offset;
            if (second != null) second.position += step * offset;
        }

        private static void FitTitle(TMP_Text title, bool fitted)
        {
            if (title == null) return;
            if (!fitted)
            {
                if (tooltipTitles.TryGetValue(title, out var previous)) previous.Restore(title);
                return;
            }
            var original = tooltipTitles.GetValue(title, text => new TitleLayout(text));
            title.enableAutoSizing = true;
            title.fontSizeMax = original.Size;
            title.fontSizeMin = Mathf.Min(original.Size, Mathf.Max(14f, original.Size * .62f));
            title.enableWordWrapping = false;
            title.overflowMode = TextOverflowModes.Ellipsis;
        }

        private sealed class TitleLayout
        {
            internal readonly float Size;
            private readonly float minimum, maximum;
            private readonly bool auto, wrap;
            private readonly TextOverflowModes overflow;

            internal TitleLayout(TMP_Text title)
            {
                Size = title.fontSize;
                minimum = title.fontSizeMin;
                maximum = title.fontSizeMax;
                auto = title.enableAutoSizing;
                wrap = title.enableWordWrapping;
                overflow = title.overflowMode;
            }

            internal void Restore(TMP_Text title)
            {
                title.enableAutoSizing = auto;
                title.fontSize = Size;
                title.fontSizeMin = minimum;
                title.fontSizeMax = maximum;
                title.enableWordWrapping = wrap;
                title.overflowMode = overflow;
            }
        }

        private sealed class TooltipDescription
        {
            private const float Padding = 12f;
            private readonly RectTransform window;
            private readonly TMP_Text lore, title, sourceStyle, sectionTitle;
            private readonly Image section;
            private readonly ScrollRect scroll;
            private readonly TextMeshProUGUI body;
            private readonly List<(RectTransform Child, Vector2 Min, Vector2 Max)> offsets =
                new List<(RectTransform, Vector2, Vector2)>();
            private Vector2 originalSize, originalPosition;
            private bool showing, loreWasEnabled;

            internal TooltipDescription(RectTransform window, TMP_Text sourceStyle, TMP_Text title, TMP_Text lore)
            {
                this.window = window;
                this.lore = lore;
                this.title = title;
                this.sourceStyle = sourceStyle;
                // Item presentation follows the native panel's own graphics, font, and stat colors.
                var header = window.GetComponentsInChildren<Image>().Where(candidate => candidate.transform.parent == window
                    && candidate.sprite != null && candidate.rectTransform.rect.width >= window.rect.width * .9f
                    && candidate.rectTransform.rect.height >= 20f && candidate.rectTransform.rect.height <= 75f)
                    .OrderByDescending(candidate => candidate.sprite.name.IndexOf("Gradient_Vertical", StringComparison.Ordinal) >= 0)
                    .FirstOrDefault();
                var panelArt = window.GetComponent<Image>();
                section = new GameObject("Enchantment heading", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                section.transform.SetParent(window, false);
                section.raycastTarget = false;
                var artwork = header != null ? header : panelArt;
                if (artwork != null)
                {
                    section.sprite = artwork.sprite;
                    section.type = artwork.type;
                    section.color = artwork.color;
                    section.pixelsPerUnitMultiplier = artwork.pixelsPerUnitMultiplier;
                }
                var heading = NewNativeText("Enchantment title", section.rectTransform, sourceStyle);
                sectionTitle = heading;
                heading.fontStyle = FontStyles.Bold;
                heading.alignment = TextAlignmentOptions.MidlineLeft;
                heading.rectTransform.anchorMin = Vector2.zero;
                heading.rectTransform.anchorMax = Vector2.one;
                heading.rectTransform.offsetMin = new Vector2(Padding, 0f);
                heading.rectTransform.offsetMax = new Vector2(-Padding, 0f);
                scroll = new GameObject("Enchantments and item lore", typeof(RectTransform), typeof(Image),
                    typeof(RectMask2D), typeof(ScrollRect)).GetComponent<ScrollRect>();
                scroll.transform.SetParent(window, false);
                scroll.GetComponent<Image>().color = Color.clear;
                scroll.horizontal = false;
                scroll.movementType = ScrollRect.MovementType.Clamped;
                scroll.inertia = false;
                scroll.scrollSensitivity = 23f;
                var viewport = (RectTransform)scroll.transform;
                viewport.anchorMin = new Vector2(0f, 1f);
                viewport.anchorMax = Vector2.one;
                viewport.pivot = new Vector2(.5f, 1f);
                scroll.viewport = viewport;

                body = NewNativeText("Item description text", viewport, sourceStyle);
                body.alignment = TextAlignmentOptions.TopLeft;
                body.rectTransform.anchorMin = new Vector2(0f, 1f);
                body.rectTransform.anchorMax = Vector2.one;
                body.rectTransform.pivot = new Vector2(.5f, 1f);
                scroll.content = body.rectTransform;
                scroll.gameObject.SetActive(false);
                section.gameObject.SetActive(false);
            }

            private static TextMeshProUGUI NewNativeText(string name, RectTransform parent, TMP_Text source)
            {
                var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
                text.transform.SetParent(parent, false);
                text.font = source.font;
                text.fontSharedMaterial = source.fontSharedMaterial;
                text.fontSize = source.fontSize;
                text.color = Color.white;
                text.raycastTarget = false;
                return text;
            }

            private static void FitBelowTop(RectTransform rect, float inset, float height, float margin)
            {
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = Vector2.one;
                rect.pivot = new Vector2(.5f, 1f);
                rect.sizeDelta = new Vector2(-2f * margin, height);
                rect.anchoredPosition = new Vector2(0f, -inset);
            }

            internal void Show(ItemInfoWindow owner, RectTransform canvas, string heading, string text)
            {
                originalSize = window.sizeDelta;
                originalPosition = window.anchoredPosition;
                loreWasEnabled = lore != null && lore.enabled;
                showing = true;
                if (lore != null) lore.enabled = false;
                Canvas.ForceUpdateCanvases();

                float lowest = window.rect.yMax;
                foreach (var label in window.GetComponentsInChildren<TMP_Text>())
                {
                    if (label == lore || label == body || label == sectionTitle || !label.isActiveAndEnabled
                        || string.IsNullOrWhiteSpace(label.text) || owner != null && label.GetComponentInParent<CompareEquipment>() != null) continue;
                    label.ForceMeshUpdate();
                    var bounds = label.textBounds;
                    var point = window.InverseTransformPoint(label.transform.TransformPoint(bounds.min));
                    lowest = Mathf.Min(lowest, point.y);
                }
                float topInset = window.rect.yMax - lowest + Padding;
                float headerHeight = Mathf.Max(24f, sourceStyle.fontSize + 8f);
                float contentStart = topInset + headerHeight + 5f;
                float width = Mathf.Max(20f, window.rect.width - 4f * Padding);
                body.text = text;
                sectionTitle.text = heading;
                // Every line shows: the panel grows as far as the screen allows, then the text gets smaller. Two worn items to
                // compare with stand above each other, so each has half the screen.
                var screen = canvas != null ? canvas : window.GetComponentInParent<Canvas>()?.rootCanvas.transform as RectTransform;
                float tallest = screen == null ? 480f : owner != null ? screen.rect.height : screen.rect.height / 2f;
                float available = Mathf.Max(72f, tallest - contentStart - 4f * Padding);
                float contentHeight, size = sourceStyle.fontSize;
                do
                {
                    body.fontSize = size;
                    contentHeight = Mathf.Ceil(body.GetPreferredValues(text, width, float.PositiveInfinity).y) + Padding;
                    size -= .5f;
                }
                while (contentHeight > available && size >= sourceStyle.fontSize * .7f);
                float viewHeight = Mathf.Min(contentHeight, available);
                float fullHeight = Mathf.Max(window.rect.height, contentStart + viewHeight + Padding);
                float extra = fullHeight - window.rect.height;

                foreach (Transform child in window)
                {
                    if (!(child is RectTransform rect) || child == scroll.transform || child == section.transform) continue;
                    if (child.GetComponent<CompareEquipment>() != null) continue;
                    offsets.Add((rect, rect.offsetMin, rect.offsetMax));
                    var image = rect.GetComponent<Image>();
                    bool frame = image != null && image.sprite != null && rect.rect.width >= window.rect.width * .9f
                        && rect.rect.height >= window.rect.height * .65f;
                    float bottom = window.InverseTransformPoint(rect.TransformPoint(new Vector3(0f, rect.rect.yMin))).y;
                    float extension = frame ? Mathf.Max(0f, fullHeight - (window.rect.yMax - bottom)) : 0f;
                    rect.offsetMin += Vector2.up * ((1f - rect.anchorMin.y) * extra);
                    rect.offsetMax += Vector2.up * ((1f - rect.anchorMax.y) * extra);
                    if (extension > 0f) rect.offsetMin -= Vector2.up * extension;
                }
                window.sizeDelta += Vector2.up * extra;
                window.anchoredPosition -= Vector2.up * (extra * (1f - window.pivot.y));
                if (canvas != null)
                {
                    var clamp = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "ClampWindowInsideCanvas");
                    window.anchoredPosition = (Vector2)clamp.Invoke(owner, new object[] { window, canvas, window.anchoredPosition, Padding });
                }
                FitBelowTop(section.rectTransform, topInset, headerHeight, 4f);
                FitBelowTop((RectTransform)scroll.transform, contentStart, viewHeight, Padding);
                body.rectTransform.sizeDelta = new Vector2(-2f * Padding, contentHeight);
                body.rectTransform.anchoredPosition = Vector2.zero;
                scroll.gameObject.SetActive(true);
                section.gameObject.SetActive(true);
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = 1f;
            }

            internal void Restore()
            {
                if (!showing) return;
                showing = false;
                scroll.gameObject.SetActive(false);
                section.gameObject.SetActive(false);
                window.anchoredPosition = originalPosition;
                window.sizeDelta = originalSize;
                foreach (var (child, minimum, maximum) in offsets)
                {
                    if (child == null) continue;
                    child.offsetMin = minimum;
                    child.offsetMax = maximum;
                }
                offsets.Clear();
                if (lore != null) lore.enabled = loreWasEnabled;
                FitTitle(title, false);
            }
        }
    }
}
