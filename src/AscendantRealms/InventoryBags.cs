using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed class InventoryBags
    {
        private enum Bag { Backpack, Spells, Essences, Resources, Tools }

        private static readonly string[] Names = { "Backpack", "Spells", "Essences", "Resources", "Tools" };
        private static readonly Regex EssenceName = new Regex(@"\bessences?\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly System.Reflection.FieldInfo ItemSparkler = AccessTools.Field(typeof(ItemIcon), "MySparkler");

        private static InventoryBags active;
        private readonly Inventory inventory;
        private readonly List<ItemIcon>[] slots = new List<ItemIcon>[Names.Length];
        private readonly List<GameObject>[] cells = new List<GameObject>[Names.Length];
        private readonly List<ItemIcon>[] pickupSlots = new List<ItemIcon>[Names.Length];
        private readonly Dictionary<ItemIcon, Bag> bagBySlot = new Dictionary<ItemIcon, Bag>();
        private readonly Image[] tabs = new Image[Names.Length];
        private readonly int[] firstRows = new int[Names.Length];
        private readonly List<GameObject> visible = new List<GameObject>();
        private RectTransform window;
        private Rect gridBounds;
        private Canvas canvas;
        private RectTransform[] templates;
        private Vector3[] displayPositions;
        private GameObject tabBar, staging, workspaceTabs;
        private Scrollbar scrollbar;
        private int columns, visibleRows, originalSlotCount;
        private Bag selectedBag;

        private InventoryBags(Inventory inventory)
        {
            this.inventory = inventory;
            slots[0] = inventory.StoredSlots.ToList();
            pickupSlots[0] = slots[0];
        }

        internal static void Install()
        {
            var harmony = new Harmony("com.abewlb44.ascendantrealms.inventory-bags");
            try
            {
                var hooks = typeof(InventoryBags);
                harmony.Patch(AccessTools.DeclaredMethod(typeof(CharSelectManager), "LoadEquipment"),
                    prefix: new HarmonyMethod(hooks, nameof(PrepareBags)), postfix: new HarmonyMethod(hooks, nameof(ShowLoadedBackpack)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Inventory), nameof(Inventory.UpdatePlayerInventory), Type.EmptyTypes),
                    prefix: new HarmonyMethod(hooks, nameof(RepairOwnedEquipmentQuality)));
                foreach (var method in AccessTools.GetDeclaredMethods(typeof(Inventory)).Where(m => m.Name == "AddItemToInv"))
                    harmony.Patch(method, transpiler: new HarmonyMethod(hooks, nameof(RoutePickups)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), "DoInitialChecks", Type.EmptyTypes),
                    prefix: new HarmonyMethod(hooks, nameof(CheckDrop)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), nameof(ItemIcon.UpdateSlotImage)),
                    postfix: new HarmonyMethod(hooks, nameof(ClearEmptySparkler)));
                foreach (string method in new[] { "Controls", "ModernControls" })
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(CameraController), method),
                        transpiler: new HarmonyMethod(hooks, nameof(RouteCameraWheel)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData"),
                    transpiler: new HarmonyMethod(hooks, nameof(TrimSavedBags)));
            }
            catch (Exception exception)
            {
                harmony.UnpatchSelf();
                Debug.LogError("[AscendantRealms] Inventory bags could not be installed. " + exception);
            }
        }

        private static void RepairOwnedEquipmentQuality(Inventory __instance)
        {
            if (__instance != GameData.PlayerInv) return;
            foreach (var slot in __instance.StoredSlots.Concat(__instance.EquipmentSlots))
            {
                if (slot != null && !slot.TrashSlot && slot.MyItem != __instance.Empty)
                    slot.Quantity = EquipmentFusion.RepairInvalidLootQuality(slot.MyItem, slot.Quantity);
            }
        }

        private static void ClearEmptySparkler(ItemIcon __instance)
        {
            if (__instance.MyItem != null && __instance.MyItem != GameData.PlayerInv?.Empty) return;
            if (ItemSparkler?.GetValue(__instance) is Component sparkler && sparkler != null && sparkler.gameObject.activeSelf)
                sparkler.gameObject.SetActive(false);
        }

        private static void PrepareBags()
        {
            var inventory = GameData.PlayerInv;
            if (inventory == null) return;
            int savedSlots = GameData.CurrentCharacterSlot?.CharacterInv?.Count ?? 0;
            if (active?.inventory == inventory)
            {
                active.EnsureSavedSlots(savedSlots);
                return;
            }

            var bags = new InventoryBags(inventory);
            try
            {
                bags.Create();
                bags.EnsureSavedSlots(savedSlots);
                active = bags;
            }
            catch (Exception exception)
            {
                bags.Discard();
                Debug.LogError("[AscendantRealms] Could not create inventory bags. " + exception);
            }
        }

        private void Create()
        {
            window = (RectTransform)inventory.InvWindow.transform;
            canvas = window.GetComponentInParent<Canvas>(true)?.rootCanvas;
            Canvas.ForceUpdateCanvases();
            var originals = slots[0].Where(slot => slot != null && !slot.TrashSlot).ToArray();
            var frames = originals.ToDictionary(slot => slot, slot => (RectTransform)slot.transform.parent);
            if (frames.Values.Distinct().Count() != originals.Length ||
                frames.Values.Any(frame => frame.GetComponentsInChildren<ItemIcon>(true).Length != 1))
                throw new InvalidOperationException("The backpack slot hierarchy has changed.");

            var bounds = frames.Values.ToDictionary(frame => frame, FrameBounds);
            templates = frames.Values.OrderByDescending(frame => Mathf.Round(bounds[frame].center.y * 10f))
                .ThenBy(frame => bounds[frame].center.x).ToArray();
            var first = bounds[templates[0]];
            columns = templates.Count(frame => Mathf.Abs(bounds[frame].center.y - first.center.y) < first.height * .25f);
            if (columns == 0 || originals.Length % columns != 0)
                throw new InvalidOperationException("The backpack grid has irregular rows.");
            visibleRows = originals.Length / columns;
            displayPositions = templates.Select(frame => window.InverseTransformPoint(frame.position)).ToArray();
            gridBounds = Rect.MinMaxRect(bounds.Values.Min(rect => rect.xMin), bounds.Values.Min(rect => rect.yMin),
                bounds.Values.Max(rect => rect.xMax), bounds.Values.Max(rect => rect.yMax));

            cells[0] = templates.Select(frame => frame.gameObject).ToList();
            visible.AddRange(cells[0]);
            staging = new GameObject("Inventory Bag Templates", typeof(RectTransform));
            staging.SetActive(false);
            staging.transform.SetParent(window, false);

            // Preserve the saved slot order used by earlier versions and by native hotkeys.
            for (int bag = 1; bag < Names.Length; bag++)
            {
                slots[bag] = new List<ItemIcon>();
                var clones = originals.ToDictionary(slot => frames[slot], slot => AddSlot((Bag)bag, frames[slot]));
                cells[bag] = templates.Select(frame => clones[frame]).ToList();
            }
            originalSlotCount = inventory.StoredSlots.Count;
            CreateTabs(first.width, first.height);
            workspaceTabs = InventoryWorkspaceTabs.Create(window);
            CreateScrollbar();
            UpdatePickupSlots();
            Show(Bag.Backpack);
        }

        private Rect FrameBounds(RectTransform frame)
        {
            var corners = new Vector3[4];
            frame.GetWorldCorners(corners);
            var low = window.InverseTransformPoint(corners[0]);
            var high = window.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(low.x, low.y, high.x, high.y);
        }

        private GameObject AddSlot(Bag bag, RectTransform template)
        {
            var frame = UnityEngine.Object.Instantiate(template.gameObject, staging.transform, false);
            frame.SetActive(false);
            frame.transform.SetParent(template.parent, false);
            var slot = frame.GetComponentInChildren<ItemIcon>(true);
            // Start creates a sparkler for this slot. A cloned template may already contain the original slot's effect.
            var source = template.GetComponentInChildren<ItemIcon>(true);
            if (ItemSparkler?.GetValue(source) is Component sparkler && sparkler != null && sparkler.transform.parent == template)
            {
                var copied = frame.transform.GetChild(sparkler.transform.GetSiblingIndex()).gameObject;
                copied.SetActive(false);
                UnityEngine.Object.Destroy(copied);
                ItemSparkler.SetValue(slot, null);
            }
            slot.MyItem = inventory.Empty;
            slot.Quantity = 1;
            slot.assignedHotkey = null;
            if (slot.QuantityBox != null)
                slot.QuantityTxt = slot.QuantityBox.GetComponentInChildren<TextMeshProUGUI>(true);
            slot.ForceInitInv();
            slot.ALLSLOTSINDEX = inventory.ALLSLOTS.Count;
            inventory.ALLSLOTS.Add(slot);
            inventory.StoredSlots.Add(slot);
            slots[(int)bag].Add(slot);
            bagBySlot.Add(slot, bag);
            return frame;
        }

        private void EnsureSavedSlots(int count)
        {
            if (count <= inventory.StoredSlots.Count) return;
            int needed = count - inventory.StoredSlots.Count;
            int slotsPerRow = Names.Length * columns;
            AddRows((needed - 1) / slotsPerRow + 1);
        }

        private void AddRows(int count)
        {
            // Append a row for each bag in a fixed order so trimmed native saves can reconstruct every index.
            for (int row = 0; row < count; row++)
                for (int bag = 0; bag < Names.Length; bag++)
                    for (int column = 0; column < columns; column++)
                        cells[bag].Add(AddSlot((Bag)bag, templates[column]));
            UpdatePickupSlots();
            UpdateScrollbar();
        }

        private void UpdatePickupSlots()
        {
            for (int bag = 1; bag < Names.Length; bag++)
                pickupSlots[bag] = slots[bag].Concat(slots[0]).ToList();
        }

        private void CreateTabs(float slotWidth, float slotHeight)
        {
            var gold = inventory.GoldTXT;
            float left = gridBounds.xMin + 1.65f * slotWidth;
            float width = (gridBounds.xMax - left) / (Names.Length + 1);
            float height = Mathf.Min(slotHeight * .38f, 26f);
            float y = gridBounds.yMax + height * .8f;

            tabBar = new GameObject("Inventory Bags", typeof(RectTransform));
            var bar = (RectTransform)tabBar.transform;
            bar.SetParent(window, false);
            bar.anchorMin = bar.anchorMax = window.pivot;
            bar.anchoredPosition = new Vector2(left, y);
            bar.sizeDelta = Vector2.zero;
            for (int i = 0; i < Names.Length; i++)
            {
                var bag = (Bag)i;
                var tab = CreateBagButton(bar, gold.font, Names[i], i, width, height, () => Show(bag));
                tabs[i] = tab.GetComponent<Image>();
            }
            var sort = CreateBagButton(bar, gold.font, "Sort All", Names.Length, width, height, SortAll);
            sort.GetComponent<Image>().color = new Color(.36f, .27f, .14f);
        }

        private static Button CreateBagButton(RectTransform parent, TMP_FontAsset font, string label,
            int index, float width, float height, UnityEngine.Events.UnityAction action)
        {
            var obj = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(width * (index + .5f), 0);
            rect.sizeDelta = new Vector2(width - 3f, height);
            var button = obj.GetComponent<Button>();
            button.targetGraphic = obj.GetComponent<Image>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(action);

            var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI))
                .GetComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(rect, false);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
            text.font = font;
            text.fontStyle = FontStyles.Bold;
            text.enableAutoSizing = true;
            text.fontSizeMin = height * .44f;
            text.fontSizeMax = height * .66f;
            text.enableWordWrapping = false;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.text = label;
            return button;
        }

        private void CreateScrollbar()
        {
            var track = new GameObject("Inventory Scroll", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            var rect = (RectTransform)track.transform;
            rect.SetParent(window, false);
            rect.anchorMin = rect.anchorMax = window.pivot;
            rect.anchoredPosition = new Vector2(gridBounds.xMax + 6f, gridBounds.center.y);
            rect.sizeDelta = new Vector2(8f, gridBounds.height);
            track.GetComponent<Image>().color = new Color(.09f, .12f, .18f);
            var area = new GameObject("Track", typeof(RectTransform)).GetComponent<RectTransform>();
            area.SetParent(rect, false);
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = Vector2.one;
            area.offsetMax = -Vector2.one;

            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            handle.rectTransform.SetParent(area, false);
            handle.rectTransform.offsetMin = handle.rectTransform.offsetMax = Vector2.zero;
            handle.color = new Color(.63f, .50f, .33f);
            scrollbar = track.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handle.rectTransform;
            scrollbar.targetGraphic = handle;
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
            scrollbar.onValueChanged.AddListener(value => SetRow(Mathf.RoundToInt((1f - value) * LastRow)));
        }

        private int LastRow => Mathf.Max(0, cells[(int)selectedBag].Count / columns - visibleRows);

        private void Show(Bag bag)
        {
            selectedBag = bag;
            for (int i = 0; i < Names.Length; i++)
                if (tabs[i] != null)
                    tabs[i].color = i == (int)bag ? new Color(.30f, .24f, .15f) : new Color(.16f, .20f, .27f);
            SetRow(firstRows[(int)bag]);
        }

        private void SetRow(int row)
        {
            int bag = (int)selectedBag;
            firstRows[bag] = Mathf.Clamp(row, 0, LastRow);
            var next = cells[bag].Skip(firstRows[bag] * columns).Take(displayPositions.Length).ToArray();
            if (GameData.MouseSlot?.dragging == true) GameData.MouseSlot.ClearSwapWith();
            foreach (var frame in visible)
                if (frame != null && !next.Contains(frame)) frame.SetActive(false);
            visible.Clear();
            for (int i = 0; i < next.Length; i++)
            {
                var frame = next[i];
                if (frame == null) continue;
                frame.transform.position = window.TransformPoint(displayPositions[i]);
                frame.SetActive(true);
                visible.Add(frame);
            }
            UpdateScrollbar();
        }

        private void UpdateScrollbar()
        {
            if (scrollbar == null) return;
            int totalRows = LastRow + visibleRows;
            scrollbar.size = Mathf.Clamp(visibleRows / (float)totalRows, .08f, 1f);
            scrollbar.SetValueWithoutNotify(LastRow == 0 ? 1f : 1f - firstRows[(int)selectedBag] / (float)LastRow);
        }

        private bool GridUnderPointer()
        {
            if (window == null || !window.gameObject.activeInHierarchy || canvas == null) return false;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(window, Input.mousePosition, camera, out var point)
                && gridBounds.Contains(point);
        }

        internal static void UpdateScroll(bool atlasOverPointer)
        {
            var bags = active;
            if (atlasOverPointer || bags == null || !bags.GridUnderPointer()) return;
            float direction = Input.mouseScrollDelta.y;
            if (direction == 0f) return;
            bags.ScrollRows(direction < 0f ? 1 : -1);
        }

        private void ScrollRows(int delta)
        {
            int row = firstRows[(int)selectedBag] + delta;
            if (row > LastRow && GameData.MouseSlot?.dragging == true
                && (selectedBag == Bag.Backpack || Category(GameData.MouseSlot.MyItem) == selectedBag))
                AddRows(1);
            if (Mathf.Clamp(row, 0, LastRow) != firstRows[(int)selectedBag]) SetRow(row);
        }

        private static IEnumerable<CodeInstruction> RouteCameraWheel(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var getAxis = AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetAxis), new[] { typeof(string) });
            var routed = AccessTools.DeclaredMethod(typeof(InventoryBags), nameof(CameraWheel));
            for (int i = 1; i < code.Count; i++)
                if (code[i].Calls(getAxis) && (code[i - 1].operand as string) == "Mouse ScrollWheel") code[i].operand = routed;
            return code;
        }

        private static float CameraWheel(string axis) => active?.GridUnderPointer() == true ? 0f : Input.GetAxis(axis);

        private Bag Category(Item item) => Category(item, inventory.Empty);

        internal static bool KeptOnCharacterReset(Item item, Item empty) => Category(item, empty) != Bag.Backpack;

        private static Bag Category(Item item, Item empty)
        {
            if (item == null || item == empty) return Bag.Backpack;
            if (FusionGameplay.IsKeystoneScroll(item) || FusionGameplay.IsNativeSpellScroll(item) || item.Id == FusionGameplay.RebirthScrollId
                || FusionGameplay.TryStatScroll(item.Id, out _) || FusionGameplay.TrySpellExperienceScroll(item.Id, out _)
                || DungeonMaps.IsMap(item))
                return Bag.Spells;
            string name = item.ItemName ?? "";
            if (EquipmentEnchantments.IsMaterial(item.Id))
                return Bag.Essences;
            if (item.Mining > 0 || name.IndexOf("Fishing Pole", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Fishing Rod", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Pickaxe", StringComparison.OrdinalIgnoreCase) >= 0)
                return Bag.Tools;
            if (item.RequiredSlot != 0) return Bag.Backpack;
            return EssenceName.IsMatch(name) ? Bag.Essences : Bag.Resources;
        }

        private static void ShowLoadedBackpack()
        {
            if (active != null && active.inventory == GameData.PlayerInv)
            {
                Array.Clear(active.firstRows, 0, active.firstRows.Length);
                active.Show(Bag.Backpack);
            }
        }

        // A vendor and the auction remember the slot that was clicked, not the item in it. After sorting, that slot holds something else.
        private static void LetGo()
        {
            if (GameData.SlotActiveForVendor != null && !GameData.SlotActiveForVendor.VendorSlot)
            {
                GameData.DeactivateSlotForVendor();
                GameData.SlotActiveForVendor = null;
            }
            if (GameData.SlotToBeListed == null) return;
            GameData.SlotToBeListed = null;
            if (GameData.AHUI != null) GameData.AHUI.CloseListItem();
        }

        private void SortAll()
        {
            if (GameData.MouseSlot?.dragging == true || GameData.ItemOnCursor != null)
            {
                Report("Put down the item on your cursor before sorting.");
                return;
            }
            LetGo();

            // Native item hotkeys point to slots, so their contents stay in place.
            var boundSlots = BoundSlots();
            bool CanMove(ItemIcon slot) => slot != null && !slot.TrashSlot
                && slot.assignedHotkey == null && !boundSlots.Contains(slot);
            var movable = slots.Select(group => group.Where(CanMove).ToArray()).ToArray();
            var items = movable.SelectMany(group => group)
                .Where(slot => slot.MyItem != null && slot.MyItem != inventory.Empty)
                .Select(slot => (Item: slot.MyItem, slot.Quantity, Bag: Category(slot.MyItem)))
                .ToArray();
            var organized = Names.Select((_, i) => SortEntries(items.Where(entry => (int)entry.Bag == i)
                .Select(entry => (entry.Item, entry.Quantity))).ToArray()).ToArray();

            int shortage = organized.Select((group, i) => group.Length - movable[i].Length).Max();
            if (shortage > 0)
            {
                AddRows((shortage - 1) / columns + 1);
                movable = slots.Select(group => group.Where(CanMove).ToArray()).ToArray();
            }
            var plan = new List<(ItemIcon Slot, Item Item, int Quantity)>();
            for (int i = 0; i < Names.Length; i++) AddSortPlan(plan, movable[i], organized[i]);

            foreach (var (slot, item, quantity) in plan)
            {
                slot.MyItem = item;
                slot.Quantity = quantity;
            }
            foreach (var (slot, _, _) in plan) slot.UpdateSlotImage();
            Report("Backpack and bags sorted.");
        }

        internal static HashSet<ItemIcon> BoundSlots()
        {
            var slots = new HashSet<ItemIcon>();
            var hotkeys = GameData.GM?.HKManager?.AllHotkeys;
            if (hotkeys != null)
                foreach (var hotkey in hotkeys)
                    if (hotkey != null && hotkey.AssignedItem != null) slots.Add(hotkey.AssignedItem);
            return slots;
        }

        private static IEnumerable<(Item Item, int Quantity)> SortEntries(IEnumerable<(Item Item, int Quantity)> entries) =>
            entries.GroupBy(entry => entry.Item.Id, StringComparer.Ordinal).SelectMany(group =>
            {
                var (item, _) = group.First();
                FusionGameplay.EnableTeachingScrollStack(item);
                return item.Stackable && FusionGameplay.IsNativeSpellScroll(item)
                    ? new[] { (item, group.Sum(entry => Math.Max(1, entry.Quantity))) } : group.AsEnumerable();
            }).OrderBy(entry => entry.Item.ItemName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Item.Id, StringComparer.Ordinal)
                .ThenByDescending(entry => entry.Item.Stackable ? entry.Quantity : EquipmentFusion.RankOf(entry.Quantity)).ThenByDescending(entry => entry.Quantity);

        private void AddSortPlan(List<(ItemIcon Slot, Item Item, int Quantity)> plan, ItemIcon[] targets,
            (Item Item, int Quantity)[] items)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                var (item, quantity) = i < items.Length ? items[i] : (inventory.Empty, 1);
                var slot = targets[i];
                if (slot.MyItem != item || slot.Quantity != quantity) plan.Add((slot, item, quantity));
            }
        }

        private static void Report(string message) =>
            UpdateSocialLog.LogAdd(new ChatLogLine(message, ChatLogLine.LogType.SystemMessages, "yellow"));

        private static List<ItemIcon> GetPickupSlots(Inventory inventory, Item item)
        {
            FusionGameplay.EnableTeachingScrollStack(item);
            if (active == null || active.inventory != inventory) return inventory.StoredSlots;
            int bag = (int)active.Category(item);
            var preferred = active.slots[bag];
            if (item != null && !preferred.Any(slot => !slot.TrashSlot
                && (slot.MyItem == inventory.Empty || item.Stackable && slot.MyItem == item)))
                active.AddRows(1);
            return active.pickupSlots[bag];
        }

        private static IEnumerable<CodeInstruction> RoutePickups(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var field = AccessTools.Field(typeof(Inventory), nameof(Inventory.StoredSlots));
            var selectSlots = AccessTools.DeclaredMethod(typeof(InventoryBags), nameof(GetPickupSlots));
            var availableSlots = generator.DeclareLocal(typeof(List<ItemIcon>));
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Call, selectSlots);
            yield return new CodeInstruction(OpCodes.Stloc, availableSlots);
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsField(field))
                {
                    yield return new CodeInstruction(OpCodes.Pop).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Ldloc, availableSlots);
                }
                else yield return instruction;
            }
        }

        private static bool CheckDrop(ItemIcon __instance, ItemIcon ___SwapWith, ref bool __result)
        {
            if (active == null || ___SwapWith == null || !active.bagBySlot.TryGetValue(___SwapWith, out Bag bag) || bag == Bag.Backpack)
                return true;
            var item = __instance.MyItem;
            if (item == null || item == active.inventory.Empty || active.Category(item) == bag) return true;
            UpdateSocialLog.LogAdd(new ChatLogLine($"This bag holds {Names[(int)bag].ToLowerInvariant()}.",
                ChatLogLine.LogType.SystemMessages, "red"));
            __result = false;
            return false;
        }

        private static IEnumerable<CodeInstruction> TrimSavedBags(IEnumerable<CodeInstruction> instructions)
        {
            var field = AccessTools.Field(typeof(Inventory), nameof(Inventory.StoredSlots));
            var trim = AccessTools.DeclaredMethod(typeof(InventoryBags), nameof(OccupiedSaveSlots));
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsField(field))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = trim;
                }
                yield return instruction;
            }
        }

        private static List<ItemIcon> OccupiedSaveSlots(Inventory inventory)
        {
            var all = inventory.StoredSlots;
            if (active == null || active.inventory != inventory) return all;
            int length = all.Count;
            int backpackSize = active.originalSlotCount - active.displayPositions.Length * (Names.Length - 1);
            var boundSlots = BoundSlots();
            while (length > backpackSize && !boundSlots.Contains(all[length - 1])
                && (all[length - 1].MyItem == null || all[length - 1].MyItem == inventory.Empty))
                length--;
            return length == all.Count ? all : all.GetRange(0, length);
        }

        private void Discard()
        {
            foreach (var slot in bagBySlot.Keys)
            {
                inventory.StoredSlots.Remove(slot);
                inventory.ALLSLOTS.Remove(slot);
            }
            foreach (var slot in bagBySlot.Keys)
                if (slot != null) UnityEngine.Object.Destroy(slot.transform.parent.gameObject);
            if (staging != null) UnityEngine.Object.Destroy(staging);
            if (scrollbar != null) UnityEngine.Object.Destroy(scrollbar.gameObject);
            if (tabBar != null) UnityEngine.Object.Destroy(tabBar);
            if (workspaceTabs != null) UnityEngine.Object.Destroy(workspaceTabs);
        }

        internal static void RemoveTabs()
        {
            if (active == null) return;
            if (active.inventory != null)
            {
                active.firstRows[0] = 0;
                active.Show(Bag.Backpack);
            }
            if (active.tabBar != null) UnityEngine.Object.Destroy(active.tabBar);
            if (active.workspaceTabs != null) UnityEngine.Object.Destroy(active.workspaceTabs);
            if (active.scrollbar != null) UnityEngine.Object.Destroy(active.scrollbar.gameObject);
            if (active.staging != null) UnityEngine.Object.Destroy(active.staging);
            active = null;
        }
    }
}
