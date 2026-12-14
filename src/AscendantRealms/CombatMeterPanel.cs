using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class AscendantRealmsPlugin
{
    private bool combatMeterOpen;
    private CombatMeterWindow combatMeterWindow;

    private void UpdateCombatMeterWindow()
    {
        bool visible = combatMeterOpen && fusion != null && FusionTestSession.IsActive(GameData.PlayerStats);
        if (combatMeterWindow != null && combatMeterWindow.gameObject.activeSelf != visible)
            combatMeterWindow.gameObject.SetActive(visible);
        if (!visible) return;
        if (combatMeterWindow == null)
        {
            var canvas = GameData.PlayerInv?.InvWindow?.GetComponentInParent<Canvas>(true)?.rootCanvas;
            if (canvas == null) return;
            var regular = theme?.Skin.font ?? Resources.FindObjectsOfTypeAll<Font>()
                .FirstOrDefault(font => font.name.StartsWith("LTRenovate", StringComparison.OrdinalIgnoreCase));
            if (regular == null) regular = Resources.GetBuiltinResource<Font>("Arial.ttf");
            combatMeterWindow = CombatMeterWindow.Create(canvas, fusion.Meter, regular, theme?.RowName.font ?? regular,
                skin.PanelTexture, theme?.Tab.normal.background, theme?.ActiveTab.normal.background, () => combatMeterOpen = false);
        }
        combatMeterWindow.Refresh();
    }

#if PALADIN_FIXTURE
    internal static void ShowCombatMeterFixture(bool healing)
    {
        if (activeAtlas == null) return;
        activeAtlas.combatMeterOpen = true;
        activeAtlas.UpdateCombatMeterWindow();
        activeAtlas.combatMeterWindow?.SelectTab(healing);
    }

    internal static CombatMeterWindow CombatMeterFixtureWindow => activeAtlas?.combatMeterWindow;
#endif
}

namespace AscendantRealms
{
    internal sealed class CombatMeterWindow : MonoBehaviour, IPointerDownHandler
    {
        private const float RowHeight = 31f;
        private static readonly Vector2 MinSize = new Vector2(380f, 223f);
        private static readonly Color RowInk = new Color(.13f, .16f, .22f);
        private static readonly Color HitSurface = new Color(0f, 0f, 0f, .005f);
        private readonly List<Row> rows = new List<Row>();
        private RectTransform panel, parent, content, grip;
        private Text lockLabel, totals, rateHeader, empty, opacityLabel;
        private Image damageTab, healingTab;
        private RawImage background;
        private Sprite darkButton, goldButton;
        private RectTransform opacityThumb;
        private ScrollRect scroll;
        private CombatMeter meter;
        private Font regularFont, boldFont;
        private CombatMeter.Entry[] displayedRows;
        private bool healing, locked;
        private string displayedTotal;
        private float nextRowRateUpdate;

        private sealed class Row
        {
            internal RectTransform Rect;
            internal Image Background, Bar, Icon;
            internal Text Name, Amount, Rate, Share;
        }

        internal static CombatMeterWindow Create(Canvas canvas, CombatMeter meter, Font regular, Font bold,
            Texture2D texture, Texture2D darkSkin, Texture2D goldSkin, Action close)
        {
            var parent = (RectTransform)canvas.transform;
            var panel = Part(parent, "Combat Meter", 0, 0, 440, 324);
            panel.SetAsFirstSibling();
            var window = panel.gameObject.AddComponent<CombatMeterWindow>();
            window.darkButton = SlicedButton(darkSkin);
            window.goldButton = SlicedButton(goldSkin);
            window.Build(panel, parent, meter, regular, bold, texture, close);
            return window;
        }

        private void Build(RectTransform bounds, RectTransform canvas, CombatMeter model, Font regular, Font bold, Texture2D texture, Action close)
        {
            panel = bounds;
            parent = canvas;
            meter = model;
            regularFont = regular;
            boldFont = bold;
            panel.anchoredPosition = new Vector2(Mathf.Max(0, parent.rect.width - panel.sizeDelta.x - 26f), -parent.rect.height * .45f);

            var frame = panel.gameObject.AddComponent<Image>();
            frame.color = HitSurface;
            // This blank raycast surface captures the exposed areas without taking input from the native windows above it.
            background = Stretch(panel, "Panel", 2f, 2f, 2f, 2f).gameObject.AddComponent<RawImage>();
            background.texture = texture;
            background.raycastTarget = false;
            Rule(panel, "Top border", 0, 0, 2);
            Rule(panel, "Bottom border", 0, 0, 2, bottom: true);
            Fill(Stretch(panel, "Left border", 0, 2, 0, 2, 0), AtlasBoardSkin.Bronze);
            Fill(Stretch(panel, "Right border", -2, 2, 0, 2, 1), AtlasBoardSkin.Bronze);
            foreach (bool top in new[] { true, false })
            foreach (int side in new[] { 0, 1 })
            {
                var corner = Part(panel, "Gold corner", side == 0 ? 2 : -7, top ? 2 : -7, 5, 5, side, top);
                Fill(corner, AtlasBoardSkin.Bronze);
                Fill(Part(corner, "Inlay", 1, 1, 3, 3), AtlasBoardSkin.Gold);
            }

            var title = Stretch(panel, "Title", 13, 3, 178, 0, topHeight: 31);
            Fill(title, HitSurface, raycast: true);
            DragHandle(title, resize: false);
            Label(Stretch(title, "Text", 0, 0, 0, 0), "Combat Meter", 19, AtlasBoardSkin.Light, strong: true);
            lockLabel = Button(Part(panel, "Lock", -173, 7, 67, 23, 1), "Lock", () =>
            {
                locked = !locked;
                lockLabel.text = locked ? "Unlock" : "Lock";
                grip.gameObject.SetActive(!locked);
            });
            Button(Part(panel, "Clear", -100, 7, 59, 23, 1), "Clear", () =>
            {
                meter.Clear(Time.timeAsDouble);
                scroll.verticalNormalizedPosition = 1f;
            });
            Button(Part(panel, "Close", -35, 7, 24, 23, 1), "×", close);
            var leftTab = Stretch(panel, "Damage tab", 12, 39, 3, 0, topHeight: 26);
            leftTab.anchorMax = new Vector2(.5f, 1);
            var rightTab = Stretch(panel, "Healing tab", 3, 39, 12, 0, topHeight: 26);
            rightTab.anchorMin = new Vector2(.5f, 1);
            Button(leftTab, "Damage", () => SelectTab(false));
            Button(rightTab, "Healing", () => SelectTab(true));
            damageTab = leftTab.GetComponent<Image>();
            healingTab = rightTab.GetComponent<Image>();
            totals = Label(Stretch(panel, "Totals", 14, 70, 14, 0, topHeight: 27), "", 14, AtlasBoardSkin.Gold, strong: true);
            Rule(panel, "List divider", 12, 102, 1);
            var columnHeaders = Stretch(panel, "Columns", 12, 106, 24, 0, topHeight: 17);
            Label(Part(columnHeaders, "Total column", -180, 0, 66, 17, 1), "Total", 11, AtlasBoardSkin.Muted, TextAnchor.MiddleRight);
            rateHeader = Label(Part(columnHeaders, "Rate column", -108, 0, 54, 17, 1), "DPS", 11, AtlasBoardSkin.Muted, TextAnchor.MiddleRight);
            Label(Part(columnHeaders, "Share column", -48, 0, 42, 17, 1), "Share", 11, AtlasBoardSkin.Muted, TextAnchor.MiddleRight);

            var viewport = Stretch(panel, "Scroll viewport", 12, 124, 24, 62);
            Fill(viewport, HitSurface, raycast: true);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = RowHeight;
            content = Stretch(viewport, "Rows", 0, 0, 0, 0, topHeight: 1);
            content.pivot = new Vector2(0, 1);
            scroll.content = content;
            empty = Label(Stretch(viewport, "Empty state", 2, 6, 2, 0, topHeight: 27), "", 14, AtlasBoardSkin.Muted);
            var scrollbarRect = Stretch(panel, "Combat scrollbar", -20, 124, 0, 62, 1);
            scrollbarRect.offsetMax = new Vector2(-11f, -124f);
            Fill(scrollbarRect, AtlasBoardSkin.Ink, raycast: true);
            var scrollbar = scrollbarRect.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = Stretch(scrollbarRect, "Thumb", 1, 0, 1, 0);
            scrollbar.targetGraphic = Fill(scrollbar.handleRect, AtlasBoardSkin.Bronze, raycast: true);
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            Rule(panel, "Settings divider", 12, 56, 1, bottom: true);
            var autoReset = Part(panel, "Reset between fights", 34, -53, 185, 22, top: false);
            Fill(autoReset, HitSurface, raycast: true);
            var box = Part(autoReset, "Checkbox", 0, 4, 14, 14);
            var checkBackground = Fill(box, RowInk, raycast: true);
            var check = Fill(Part(box, "Checked", 3, 3, 8, 8), AtlasBoardSkin.Gold);
            var toggle = autoReset.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = checkBackground;
            toggle.graphic = check;
            toggle.isOn = meter.ResetBetweenFights;
            toggle.onValueChanged.AddListener(value => meter.ResetBetweenFights = value);
            Label(Stretch(autoReset, "Label", 20, 0, 0, 0), "Reset between fights", 12, AtlasBoardSkin.Muted);
            Label(Part(panel, "Opacity label", 34, -29, 122, 22, top: false), "Background opacity", 12, AtlasBoardSkin.Muted);
            opacityLabel = Label(Part(panel, "Opacity value", 251, -29, 50, 22, top: false), "", 12, AtlasBoardSkin.Muted);
            var slider = Part(panel, "Background opacity", 158, -27, 86, 20, top: false);
            var track = Part(slider, "Track", 0, 7, 86, 6);
            Fill(track, AtlasBoardSkin.Bronze);
            Fill(Stretch(track, "Inset", 1, 1, 1, 1), AtlasBoardSkin.Ink);
            var handleArea = Part(slider, "Slider bounds", 5, 4, 76, 12);
            var handle = opacityThumb = Stretch(handleArea, "Handle", 0, 0, 0, 0);
            handle.pivot = new Vector2(.5f, .5f);
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.up;
            handle.sizeDelta = new Vector2(10f, 0f);
            handle.anchoredPosition = Vector2.zero;
            var handleImage = Fill(handle, AtlasBoardSkin.Gold, raycast: true);
            Fill(slider, HitSurface, raycast: true);
            var opacity = slider.gameObject.AddComponent<Slider>();
            opacity.handleRect = handle;
            opacity.targetGraphic = handleImage;
            opacity.minValue = .25f;
            opacity.maxValue = 1f;
            opacity.value = 1f;
            opacity.onValueChanged.AddListener(SetOpacity);
            SetOpacity(1f);
            grip = Part(panel, "Resize", 5, -29, 24, 24, top: false);
            Fill(grip, HitSurface, raycast: true);
            DragHandle(grip, resize: true);
            for (int step = 0; step < 3; step++)
                Fill(Part(grip, "Grip", 6, 8 + 4 * step, 4 + 4 * step, 2), AtlasBoardSkin.Gold);
            SelectTab(false);
            KeepOnScreen();
        }

        internal void SelectTab(bool showHealing)
        {
            healing = showHealing;
            rateHeader.text = healing ? "HPS" : "DPS";
            StyleTab(damageTab, !healing);
            StyleTab(healingTab, healing);
            scroll.verticalNormalizedPosition = 1f;
            displayedRows = null;
        }

        private void SetOpacity(float opacity)
        {
            background.color = new Color(1f, 1f, 1f, opacity);
            opacityLabel.text = $"{opacity:P0}";
            displayedRows = null;
        }

        internal void Refresh()
        {
            if (panel.GetSiblingIndex() != 0) panel.SetAsFirstSibling();
            KeepOnScreen();
            long total = healing ? meter.Healing : meter.Damage;
            double seconds = meter.Seconds;
            string label = healing ? "Healing" : "Damage";
            string rateLabel = healing ? "HPS" : "DPS";
            string text = $"{label} {total:N0}   ·   {rateLabel} {(seconds > 0 ? total / seconds : 0d):N0}   ·   {seconds:0}s tracked";
            if (displayedTotal != text) totals.text = displayedTotal = text;
            var entries = meter.Rows(healing);
            bool rowsChanged = entries != displayedRows;
            if (!rowsChanged && (entries.Length == 0 || Time.unscaledTime < nextRowRateUpdate)) return;
            nextRowRateUpdate = Time.unscaledTime + .1f;
            if (rowsChanged)
            {
                displayedRows = entries;
                empty.gameObject.SetActive(entries.Length == 0);
                empty.text = $"No {label.ToLowerInvariant()} recorded.";
                content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(1f, entries.Length * RowHeight));
            }
            for (int i = 0; i < entries.Length; i++)
            {
                if (i == rows.Count) rows.Add(CreateRow(i));
                var row = rows[i];
                var entry = entries[i];
                row.Rate.text = $"{(seconds > 0d ? entry.Total / seconds : 0d):N0}";
                if (rowsChanged)
                {
                    row.Rect.gameObject.SetActive(true);
                    float fraction = (float)((double)entry.Total / entries[0].Total);
                    row.Bar.rectTransform.anchorMax = new Vector2(fraction, 1f);
                    row.Background.color = Alpha(RowInk);
                    row.Bar.color = Alpha(BarColor(entry.Element, healing, i));
                    row.Icon.sprite = entry.Icon;
                    row.Icon.enabled = entry.Icon != null;
                    row.Name.text = entry.Name;
                    row.Amount.text = $"{entry.Total:N0}";
                    row.Share.text = $"{100d * entry.Total / total:0}%";
                }
            }
            for (int i = entries.Length; i < rows.Count; i++) rows[i].Rect.gameObject.SetActive(false);
        }

        private Row CreateRow(int index)
        {
            var rect = Stretch(content, "Combat entry", 0, index * RowHeight, 0, 0, topHeight: RowHeight);
            var barArea = Stretch(rect, "Damage bar area", 32, 4, 4, 4);
            var icon = Fill(Part(rect, "Spell icon", 3, 3, 25, 25), Color.white);
            icon.preserveAspect = true;
            return new Row
            {
                Rect = rect,
                Background = Fill(rect, RowInk),
                Bar = Fill(Stretch(barArea, "Amount bar", 0, 0, 0, 0), Color.white),
                Icon = icon,
                Name = Label(Stretch(rect, "Spell name", 37, 2, 185, 2), "", 14, AtlasBoardSkin.Light, strong: true),
                Amount = Label(Part(rect, "Amount", -180, 2, 66, RowHeight - 4, 1), "", 13, AtlasBoardSkin.Light, TextAnchor.MiddleRight),
                Rate = Label(Part(rect, "Rate", -108, 2, 54, RowHeight - 4, 1), "", 13, AtlasBoardSkin.Gold, TextAnchor.MiddleRight),
                Share = Label(Part(rect, "Share", -48, 2, 42, RowHeight - 4, 1), "", 13, AtlasBoardSkin.Light, TextAnchor.MiddleRight)
            };
        }

        private void KeepOnScreen()
        {
            var space = parent.rect.size;
            if (space.x <= 0f || space.y <= 0f) return;
            panel.sizeDelta = Vector2.Min(space, Vector2.Max(MinSize, panel.sizeDelta));
            var available = Vector2.Max(Vector2.zero, space - panel.sizeDelta);
            var point = panel.anchoredPosition;
            panel.anchoredPosition = new Vector2(Mathf.Clamp(point.x, 0, available.x), Mathf.Clamp(point.y, -available.y, 0));
        }

        private void Move(Vector2 delta, bool resize)
        {
            if (locked) return;
            if (resize)
            {
                var previous = panel.sizeDelta;
                var available = new Vector2(panel.anchoredPosition.x + previous.x, parent.rect.height + panel.anchoredPosition.y);
                panel.sizeDelta = Vector2.Min(available, Vector2.Max(MinSize, previous - delta));
                panel.anchoredPosition += Vector2.right * (previous.x - panel.sizeDelta.x);
            }
            else panel.anchoredPosition += delta;
            KeepOnScreen();
        }

        public void OnPointerDown(PointerEventData pointer) { }

        private void OnDestroy()
        {
            if (darkButton != null) Destroy(darkButton);
            if (goldButton != null) Destroy(goldButton);
        }

        private static Sprite SlicedButton(Texture2D texture) => texture == null ? null
            : Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f,
                0, SpriteMeshType.FullRect, new Vector4(7f, 7f, 7f, 7f));

        private void StyleTab(Image tab, bool selected)
        {
            var sprite = selected ? goldButton : darkButton;
            tab.sprite = sprite;
            tab.color = sprite != null ? Color.white : selected ? new Color(.65f, .44f, .19f) : RowInk;
            tab.GetComponentInChildren<Text>().color = selected && sprite != null ? new Color(.14f, .10f, .055f) : AtlasBoardSkin.Light;
        }

#if PALADIN_FIXTURE
        internal bool VerifyControls(out string details)
        {
            var before = panel.sizeDelta;
            Move(new Vector2(-30, -20), resize: true);
            bool grew = panel.sizeDelta.x > before.x && panel.sizeDelta.y > before.y;
            var resized = panel.sizeDelta;
            var position = panel.anchoredPosition;
            lockLabel.transform.parent.GetComponent<Button>().onClick.Invoke();
            Move(new Vector2(-20, -20), resize: true);
            Move(new Vector2(-20, -20), resize: false);
            bool holds = panel.sizeDelta == resized && panel.anchoredPosition == position && !grip.gameObject.activeSelf;
            lockLabel.transform.parent.GetComponent<Button>().onClick.Invoke();
            GetComponentInChildren<Slider>().value = .55f;
            bool opacity = Mathf.Approximately(background.color.a, .55f) && opacityLabel.text.Contains("55");
            Canvas.ForceUpdateCanvases();
            opacity &= Mathf.Approximately(opacityThumb.rect.height, 12f);
            details = $"canvas {parent.rect.size}, resize {before} → {resized}, locked {holds}, opacity {opacityLabel.text}";
            return grew && holds && grip.gameObject.activeSelf && opacity;
        }

        internal bool VerifyRateColumns()
        {
            double now = Time.timeAsDouble;
            meter.Clear(now);
            meter.Advance(now, true);
            meter.Record("fixture_damage", "Damage sample", null, GameData.DamageType.Physical, 1200, false);
            meter.Record("fixture_heal", "Healing sample", null, GameData.DamageType.Physical, 500, true);
            meter.Advance(now + 20d, true);
            SelectTab(false);
            Refresh();
            bool damage = rateHeader.text == "DPS" && rows[0].Amount.text == $"{1200:N0}"
                && rows[0].Rate.text == "60" && rows[0].Share.text == "100%";
            SelectTab(true);
            Refresh();
            bool healing = rateHeader.text == "HPS" && rows[0].Amount.text == "500"
                && rows[0].Rate.text == "25" && rows[0].Share.text == "100%";
            var toggle = GetComponentInChildren<Toggle>();
            bool initiallyOff = !toggle.isOn && !meter.ResetBetweenFights;
            toggle.isOn = true;
            bool enabled = meter.ResetBetweenFights;
            toggle.isOn = false;
            meter.Clear(now + 20d);
            return damage && healing && initiallyOff && enabled && !meter.ResetBetweenFights;
        }

        internal bool VerifyInventoryOverlap(GameObject window, out string details)
        {
            var inventory = (RectTransform)window.transform;
            var point = inventory.TransformPoint(inventory.rect.center);
            Vector3 local = parent.InverseTransformPoint(point);
            panel.anchoredPosition = new Vector2(local.x - parent.rect.xMin - panel.rect.width / 2f,
                local.y - parent.rect.yMax + panel.rect.height / 2f);
            KeepOnScreen();
            Canvas.ForceUpdateCanvases();
            var rootCanvas = parent.GetComponent<Canvas>();
            var camera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
            var pointer = new PointerEventData(EventSystem.current);
            var results = new List<RaycastResult>();
            var diagnostics = new List<string>();
            int panelDepth = panel.GetComponent<Image>().depth;
            bool overlaps = false;
            for (int x = -2; x <= 2; x++)
            for (int y = -2; y <= 2; y++)
            {
                var probe = inventory.rect.center + new Vector2(x * 35, y * 35);
                pointer.position = RectTransformUtility.WorldToScreenPoint(camera, inventory.TransformPoint(probe));
                if (!RectTransformUtility.RectangleContainsScreenPoint(panel, pointer.position, camera)) continue;
                overlaps = true;
                EventSystem.current.RaycastAll(pointer, results);
                int inventoryHit = results.FindIndex(result => result.gameObject.transform.IsChildOf(inventory));
                int meterHit = results.FindIndex(result => result.gameObject.transform.IsChildOf(panel));
                if (inventoryHit >= 0 && meterHit > inventoryHit)
                {
                    details = $"{results[inventoryHit].gameObject.name} above {results[meterHit].gameObject.name}";
                    return true;
                }
                diagnostics.Add($"{pointer.position}: {string.Join(", ", results.Select(hit => hit.gameObject.name).Take(4))}");
            }
            var inventoryLayer = inventory.transform;
            while (inventoryLayer.parent != null && inventoryLayer.parent != parent) inventoryLayer = inventoryLayer.parent;
            if (panelDepth < 0 && overlaps && inventoryLayer.parent == parent && inventoryLayer.GetSiblingIndex() > panel.GetSiblingIndex())
            {
                details = $"overlapping rectangles, meter sibling {panel.GetSiblingIndex()}, inventory sibling {inventoryLayer.GetSiblingIndex()}";
                return true;
            }
            details = $"inventory active {window.activeInHierarchy}, frame depth {panelDepth}, probes {string.Join(" | ", diagnostics.Take(5))}";
            return false;
        }
#endif

        private void DragHandle(RectTransform rect, bool resize)
        {
            var handle = rect.gameObject.AddComponent<CombatMeterDragHandle>();
            handle.Drag = pointer =>
            {
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer.position, pointer.pressEventCamera, out var current)
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer.position - pointer.delta, pointer.pressEventCamera, out var previous))
                    Move(current - previous, resize);
            };
        }

        private Text Button(RectTransform rect, string title, Action action)
        {
            var surface = Fill(rect, darkButton == null ? RowInk : Color.white, raycast: true);
            surface.sprite = darkButton;
            surface.type = Image.Type.Sliced;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.AddListener(() => action());
            return Label(Stretch(rect, "Label", 0, 0, 0, 0), title, 13, AtlasBoardSkin.Light, TextAnchor.MiddleCenter, strong: true);
        }

        private Text Label(RectTransform rect, string value, int size, Color tint, TextAnchor anchor = TextAnchor.MiddleLeft, bool strong = false)
        {
            var label = rect.gameObject.AddComponent<Text>();
            label.raycastTarget = false;
            label.font = strong ? boldFont : regularFont;
            label.fontSize = size;
            label.color = tint;
            label.alignment = anchor;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.text = value;
            return label;
        }

        private Color Alpha(Color color)
        {
            color.a = background.color.a;
            return color;
        }

        private static Image Fill(RectTransform rect, Color tint, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = tint;
            image.raycastTarget = raycast;
            return image;
        }

        private static void Rule(RectTransform parent, string name, float inset, float y, float height, bool bottom = false)
        {
            var rect = Stretch(parent, name, inset, y, inset, 0, topHeight: height);
            if (bottom)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.right;
                rect.offsetMin = new Vector2(inset, y);
                rect.offsetMax = new Vector2(-inset, y + height);
            }
            Fill(rect, AtlasBoardSkin.Bronze);
        }

        private static RectTransform Part(RectTransform parent, string name, float x, float y, float width, float height,
            float horizontalAnchor = 0, bool top = true)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(horizontalAnchor, top ? 1f : 0f);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            // Footer coordinates are negative so positive anchored Y rises from the bottom.
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static RectTransform Stretch(RectTransform parent, string name, float left, float top, float right, float bottom,
            float? edge = null, float? topHeight = null)
        {
            var rect = Part(parent, name, 0, 0, 0, 0);
            rect.anchorMin = new Vector2(edge ?? 0f, topHeight.HasValue ? 1f : 0f);
            rect.anchorMax = new Vector2(edge ?? 1f, 1f);
            rect.offsetMin = new Vector2(left, topHeight.HasValue ? -top - topHeight.Value : bottom);
            rect.offsetMax = new Vector2(edge.HasValue ? left + 2f : -right, -top);
            return rect;
        }

        private static Color BarColor(GameData.DamageType element, bool heal, int row)
        {
            if (heal) return row % 2 == 0 ? new Color(.14f, .40f, .31f) : new Color(.16f, .35f, .37f);
            switch (element)
            {
                case GameData.DamageType.Physical: return new Color(.48f, .29f, .14f);
                case GameData.DamageType.Poison: return new Color(.23f, .36f, .18f);
                case GameData.DamageType.Void: return new Color(.34f, .24f, .49f);
                case GameData.DamageType.Elemental: return new Color(.21f, .33f, .49f);
                default: return new Color(.28f, .36f, .44f);
            }
        }
    }

    internal sealed class CombatMeterDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IPointerDownHandler
    {
        internal Action<PointerEventData> Drag;
        public void OnPointerDown(PointerEventData pointer) { }
        public void OnBeginDrag(PointerEventData pointer) { }
        public void OnDrag(PointerEventData pointer)
        {
            if (pointer.button == PointerEventData.InputButton.Left) Drag?.Invoke(pointer);
        }
    }
}
