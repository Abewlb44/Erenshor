using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    // Extra hotbars built from clones of the vanilla hotbar slots, so they look and behave the same:
    // click to use, drag spells/skills/items onto them, right-click to assign, vanilla cooldowns.
    // They have no keyboard keys. Each bar can be moved, turned vertical/horizontal and removed.
    // Saved per character next to the Atlas files; the vanilla save is untouched.
    internal static class ExtraHotbars
    {
        private const int SlotsPerBar = 10;
        private const int MaxBars = 6;
        private const float HandleSize = 18f;

        private sealed class Bar
        {
            internal RectTransform Root;
            internal readonly List<Hotkeys> Slots = new List<Hotkeys>();
            internal bool Vertical;
            internal float RemoveArmedUntil;
        }

        private static readonly List<Bar> bars = new List<Bar>();
        private static readonly FieldInfo savedStr = AccessTools.Field(typeof(Hotkeys), "savedStr");
        private static readonly FieldInfo hotkeyText = AccessTools.Field(typeof(Hotkeys), "MyHKText");
        private static string loadedPath, lastSaved;
        private static float nextSave;
        private static Bar dragging;
        private static Vector2 dragLast;
        private static GUIStyle handleStyle;

        private static HotkeyManager Manager => GameData.HKMngr;

        private static Hotkeys Template
        {
            get
            {
                var list = Manager?.FirstHotkeys;
                return list != null && list.Count > 1 && list[0] && list[1] ? list[0] : null;
            }
        }

        private static Canvas RootCanvas => Template?.GetComponentInParent<Canvas>()?.rootCanvas;

        internal static void Tick()
        {
            try
            {
                var player = GameData.PlayerStats;
                string path = player == null || GameData.InCharSelect || Template == null || GameData.PlayerInv?.ALLSLOTS == null
                    ? null : FusionTestSession.StoragePath(player);
                if (path == null)
                {
                    if (loadedPath != null && GameData.InCharSelect) Unload();
                    return;
                }
                path += ".hotbars";
                if (path != loadedPath || bars.Any(bar => !bar.Root))
                {
                    Unload();
                    loadedPath = path;
                    Load(path);
                }
                var all = Manager.AllHotkeys;
                foreach (var bar in bars)
                foreach (var slot in bar.Slots)
                {
                    if (!slot) continue;
                    // Extra bars are click and drag only: never bound to a key, gamepad trigger or the alt page.
                    slot.ActivateKey = KeyCode.None;
                    slot.ActivateKey2 = KeyCode.None;
                    slot.AxisCheck = "";
                    slot.AltHotbar = false;
                    if (savedStr?.GetValue(slot) as string != "") savedStr?.SetValue(slot, "");
                    if (hotkeyText?.GetValue(slot) is Text label && label && label.text != "") label.text = "";
                    if (slot.HKKey && slot.HKKey.text != "") slot.HKKey.text = "";
                    if (!all.Contains(slot)) { slot.ind = all.Count; all.Add(slot); }
                }
                if (Time.unscaledTime >= nextSave)
                {
                    nextSave = Time.unscaledTime + 3f;
                    Save();
                }
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Extra hotbars: " + exception.Message); }
        }

        private static void Unload()
        {
            var all = Manager?.AllHotkeys;
            foreach (var bar in bars)
            {
                foreach (var slot in bar.Slots) all?.Remove(slot);
                if (bar.Root) UnityEngine.Object.Destroy(bar.Root.gameObject);
            }
            bars.Clear();
            Reindex();
            loadedPath = null;
            lastSaved = null;
            dragging = null;
        }

        private static void Reindex()
        {
            var all = Manager?.AllHotkeys;
            if (all == null) return;
            for (int i = 0; i < all.Count; i++) if (all[i]) all[i].ind = i;
        }

        private static Bar AddBar(Vector2? position, bool vertical)
        {
            var template = Template;
            var canvas = RootCanvas;
            if (template == null || canvas == null || bars.Count >= MaxBars) return null;
            var templateRect = (RectTransform)template.transform;
            var parent = templateRect.parent;
            var root = new GameObject("Ascendant Extra Hotbar " + (bars.Count + 1), typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(canvas.transform, false);
            float ratio = parent ? parent.lossyScale.x / canvas.transform.lossyScale.x : 1f;
            root.localScale = Vector3.one * ratio;
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = new Vector2(0f, 1f);
            var bar = new Bar { Root = root, Vertical = vertical };
            try
            {
                for (int i = 0; i < SlotsPerBar; i++)
                {
                    var copy = UnityEngine.Object.Instantiate(template.gameObject, root, false);
                    copy.name = "Extra Hotkey " + (i + 1);
                    var slot = copy.GetComponent<Hotkeys>();
                    // Never bound to a key, even for the frame before Tick runs (the copy inherits the template's key).
                    slot.ActivateKey = KeyCode.None;
                    slot.ActivateKey2 = KeyCode.None;
                    slot.AxisCheck = "";
                    slot.AltHotbar = false;
                    // Vanilla finds its label in Start, a frame after creation; ClearMe needs it now.
                    hotkeyText?.SetValue(slot, copy.GetComponentInChildren<Text>(true));
                    // Drop whatever the template slot held before clearing, so ClearMe touches nothing of the original.
                    slot.AssignedSpell = null;
                    slot.AssignedSkill = null;
                    slot.AssignedItem = null;
                    slot.FunctionKey = -1;
                    slot.Cooldown = 0f;
                    slot.ClearMe();
                    if (slot.ActiveStanceIndicator) slot.ActiveStanceIndicator.SetActive(false);
                    bar.Slots.Add(slot);
                }
            }
            catch
            {
                UnityEngine.Object.Destroy(root.gameObject);
                throw;
            }
            foreach (var slot in bar.Slots)
            {
                slot.ind = Manager.AllHotkeys.Count;
                Manager.AllHotkeys.Add(slot);
            }
            bars.Add(bar);
            Layout(bar);
            root.anchoredPosition = position ?? DefaultPosition(bars.Count - 1);
            return bar;
        }

        private static float Step()
        {
            var list = Manager.FirstHotkeys;
            float step = Vector2.Distance(list[0].transform.localPosition, list[1].transform.localPosition);
            var size = ((RectTransform)list[0].transform).rect.size;
            return step > 1f ? step : Mathf.Max(size.x, size.y) + 4f;
        }

        private static void Layout(Bar bar)
        {
            var size = ((RectTransform)Template.transform).rect.size;
            float step = Step();
            bar.Root.sizeDelta = bar.Vertical
                ? new Vector2(size.x, step * (SlotsPerBar - 1) + size.y)
                : new Vector2(step * (SlotsPerBar - 1) + size.x, size.y);
            for (int i = 0; i < bar.Slots.Count; i++)
            {
                var rect = (RectTransform)bar.Slots[i].transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition = bar.Vertical
                    ? new Vector2(size.x / 2f, -(i * step + size.y / 2f))
                    : new Vector2(i * step + size.x / 2f, -size.y / 2f);
            }
        }

        // New bars stack above the vanilla hotbar.
        private static Vector2 DefaultPosition(int index)
        {
            var canvas = RootCanvas;
            var template = (RectTransform)Template.transform;
            var corners = new Vector3[4];
            template.GetWorldCorners(corners);
            Vector2 topLeft = canvas.transform.InverseTransformPoint(corners[1]);
            var canvasRect = ((RectTransform)canvas.transform).rect;
            Vector2 bottomLeft = canvas.transform.InverseTransformPoint(corners[0]);
            float height = Mathf.Abs(topLeft.y - bottomLeft.y);
            return new Vector2(topLeft.x - canvasRect.xMin, topLeft.y - canvasRect.yMin + (index + 1) * (height + 10f));
        }

        // --- Handles (IMGUI) --------------------------------------------------------------------------------------------

        internal static Rect ScreenRect(RectTransform rect)
        {
            var canvas = RootCanvas;
            var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            return Rect.MinMaxRect(min.x, Screen.height - max.y, max.x, Screen.height - min.y);
        }

        // Keeps a bar and its buttons inside the screen: a bar flipped or dragged against an edge is nudged back in.
        private static void KeepOnScreen(Bar bar)
        {
            if (!bar.Root || !bar.Root.gameObject.activeInHierarchy) return;
            var area = ScreenRect(bar.Root);
            float band = HandleSize + 2f, length = 3f * (HandleSize + 1f);
            var all = bar.Vertical
                ? Rect.MinMaxRect(area.xMin, area.yMin - band, Mathf.Max(area.xMax, area.xMin + length), area.yMax)
                : Rect.MinMaxRect(area.xMin - band, area.yMin, area.xMax, Mathf.Max(area.yMax, area.yMin + length));
            float dx = all.xMin < 0f ? -all.xMin : all.xMax > Screen.width ? Mathf.Max(-all.xMin, Screen.width - all.xMax) : 0f;
            float dy = all.yMin < 0f ? -all.yMin : all.yMax > Screen.height ? Mathf.Max(-all.yMin, Screen.height - all.yMax) : 0f;
            if (Mathf.Abs(dx) < .5f && Mathf.Abs(dy) < .5f) return;
            var canvas = RootCanvas;
            float factor = canvas ? Mathf.Max(.01f, canvas.scaleFactor) : 1f;
            bar.Root.anchoredPosition += new Vector2(dx, -dy) / factor;
        }

        private static IEnumerable<(Bar Bar, Rect Grip, Rect Turn, Rect Remove)> Handles()
        {
            foreach (var bar in bars)
            {
                if (!bar.Root || !bar.Root.gameObject.activeInHierarchy) continue;
                var area = ScreenRect(bar.Root);
                float x = bar.Vertical ? area.x : area.x - HandleSize - 2f;
                float y = bar.Vertical ? area.y - (HandleSize + 2f) * 3f : area.y;
                Rect Cell(int i) => bar.Vertical ? new Rect(x + i * (HandleSize + 1f), area.y - HandleSize - 2f, HandleSize, HandleSize)
                    : new Rect(x, y + i * (HandleSize + 1f), HandleSize, HandleSize);
                yield return (bar, Cell(0), Cell(1), Cell(2));
            }
        }

        private static Rect AddButton()
        {
            var list = Manager?.FirstHotkeys;
            if (list == null || list.Count == 0) return Rect.zero;
            var last = list.LastOrDefault(slot => slot && slot.gameObject.activeInHierarchy);
            if (last == null) return Rect.zero;
            var area = ScreenRect((RectTransform)last.transform);
            return new Rect(area.xMax + 4f, area.y, HandleSize, HandleSize);
        }

        internal static bool Covers(Vector2 position)
        {
            if (loadedPath == null) return false;
            var mouse = new Vector2(position.x, Screen.height - position.y);
            if (dragging != null) return true;
            if (bars.Count < MaxBars && AddButton().Contains(mouse)) return true;
            return Handles().Any(handle => handle.Grip.Contains(mouse) || handle.Turn.Contains(mouse) || handle.Remove.Contains(mouse));
        }

        internal static void Draw()
        {
            if (loadedPath == null || Template == null || !Template.gameObject.activeInHierarchy) return;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            try
            {
                handleStyle ??= new GUIStyle(GUI.skin.button) { padding = new RectOffset(0, 0, 0, 0), fontSize = 11, alignment = TextAnchor.MiddleCenter };
                var current = Event.current;
                if (bars.Count < MaxBars)
                {
                    var add = AddButton();
                    if (add.width > 0f && !HoverText.Over(add) && GUI.Button(add, new GUIContent("+", "Add a hotbar"), handleStyle))
                    {
                        try { AddBar(null, false); Save(); }
                        catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not add a hotbar: " + exception); }
                    }
                }
                if (current.type == EventType.Repaint) foreach (var bar in bars) KeepOnScreen(bar);
                foreach (var (bar, grip, turn, remove) in Handles().ToArray())
                {
                    if (dragging == null && (HoverText.Over(grip) || HoverText.Over(turn) || HoverText.Over(remove))) continue;
                    GUI.Box(grip, new GUIContent("≡", "Drag to move this hotbar"), handleStyle);
                    if (current.type == EventType.MouseDown && current.button == 0 && grip.Contains(current.mousePosition))
                    {
                        dragging = bar;
                        dragLast = current.mousePosition;
                        current.Use();
                    }
                    if (GUI.Button(turn, new GUIContent(bar.Vertical ? "↔" : "↕", "Turn horizontal / vertical"), handleStyle))
                    {
                        bar.Vertical = !bar.Vertical;
                        Layout(bar);
                        Save();
                    }
                    bool armed = bar.RemoveArmedUntil > Time.unscaledTime;
                    if (GUI.Button(remove, new GUIContent(armed ? "?" : "×", armed ? "Click again to remove this hotbar" : "Remove this hotbar"), handleStyle))
                    {
                        if (armed) { RemoveBar(bar); break; }
                        bar.RemoveArmedUntil = Time.unscaledTime + 2.5f;
                    }
                }
                if (dragging != null)
                {
                    if (current.type == EventType.MouseDrag || current.type == EventType.MouseDown)
                    {
                        var canvas = RootCanvas;
                        float factor = canvas ? Mathf.Max(.01f, canvas.scaleFactor) : 1f;
                        var delta = current.mousePosition - dragLast;
                        dragLast = current.mousePosition;
                        if (dragging.Root) dragging.Root.anchoredPosition += new Vector2(delta.x, -delta.y) / factor;
                        current.Use();
                    }
                    else if (current.rawType == EventType.MouseUp || !Input.GetMouseButton(0))
                    {
                        dragging = null;
                        Save();
                    }
                }
                if (!string.IsNullOrEmpty(GUI.tooltip))
                {
                    var content = new GUIContent(GUI.tooltip);
                    var size = GUI.skin.box.CalcSize(content);
                    GUI.Box(new Rect(current.mousePosition.x + 14f, current.mousePosition.y + 10f, size.x + 8f, size.y), content);
                }
            }
            finally { GUI.matrix = previous; }
        }

        private static void RemoveBar(Bar bar)
        {
            var all = Manager?.AllHotkeys;
            foreach (var slot in bar.Slots) all?.Remove(slot);
            if (bar.Root) UnityEngine.Object.Destroy(bar.Root.gameObject);
            bars.Remove(bar);
            if (dragging == bar) dragging = null;
            Reindex();
            Save();
        }

        // --- Save file: "bar|x|y|vertical" followed by ten "slot|kind|value" lines --------------------------------------

        private static string Serialize()
        {
            var text = new StringBuilder();
            foreach (var bar in bars)
            {
                if (!bar.Root) continue;
                var at = bar.Root.anchoredPosition;
                text.Append("bar|").Append(at.x.ToString("0.#", CultureInfo.InvariantCulture)).Append('|')
                    .Append(at.y.ToString("0.#", CultureInfo.InvariantCulture)).Append('|').Append(bar.Vertical ? 1 : 0).Append('\n');
                foreach (var slot in bar.Slots)
                {
                    text.Append("slot|").Append(EntryOf(slot)).Append('\n');
                }
            }
            return text.ToString();
        }

        // What a hotbar slot holds, as it is written down.
        internal static string EntryOf(Hotkeys slot)
        {
            if (!slot) return "-";
            if (slot.FunctionKey >= 0) return "F|" + slot.FunctionKey.ToString(CultureInfo.InvariantCulture);
            if (slot.AssignedSpell) return "S|" + slot.AssignedSpell.Id;
            if (slot.AssignedSkill) return "K|" + slot.AssignedSkill.Id;
            var slots = GameData.PlayerInv?.ALLSLOTS;
            return slot.AssignedItem && slots != null && slots.IndexOf(slot.AssignedItem) is int index && index >= 0 ? "I|" + index.ToString(CultureInfo.InvariantCulture) : "-";
        }

        // The game's own hotbars, without the extra ones.
        internal static IEnumerable<Hotkeys> OwnSlots => (Manager?.AllHotkeys ?? new List<Hotkeys>()).Where(slot => slot && !bars.Any(bar => bar.Slots.Contains(slot)));
        internal static string Current => Serialize();

        // For saved builds: what the hotbars held. Recharging abilities go on recharging.
        internal static void Restore(List<string> own, string extra)
        {
            var waiting = new Dictionary<string, float>();
            foreach (var slot in Manager.AllHotkeys)
                if (slot && slot.Cooldown > 0f && EntryOf(slot) is string held && held != "-") waiting[held] = Math.Max(slot.Cooldown, waiting.TryGetValue(held, out float known) ? known : 0f);
            var places = OwnSlots.ToArray();
            for (int i = 0; i < Math.Min(places.Length, own.Count); i++)
            {
                if (EntryOf(places[i]) == own[i]) continue;
                Clear(places[i]);
                Fill(places[i], own[i].Split('|'), 0);
            }
            if (loadedPath != null && extra != Serialize())
            {
                string path = loadedPath;
                foreach (var bar in bars) foreach (var slot in bar.Slots) if (slot) Clear(slot);
                Unload();
                loadedPath = path;
                Read(extra.Split('\n'));
                lastSaved = null;
                Save();
            }
            foreach (var slot in Manager.AllHotkeys)
                if (slot && waiting.TryGetValue(EntryOf(slot), out float left)) slot.Cooldown = Math.Max(slot.Cooldown, left);
        }

        private static void Clear(Hotkeys slot)
        {
            if (slot.AssignedItem && slot.AssignedItem.assignedHotkey == slot) slot.AssignedItem.assignedHotkey = null;
            slot.ClearMe();
        }

        private static void Save()
        {
            if (loadedPath == null) return;
            string text = Serialize();
            if (text == lastSaved) return;
            try
            {
                if (text.Length == 0) { if (File.Exists(loadedPath)) File.Delete(loadedPath); }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(loadedPath));
                    File.WriteAllText(loadedPath + ".tmp", text);
                    if (File.Exists(loadedPath)) File.Delete(loadedPath);
                    File.Move(loadedPath + ".tmp", loadedPath);
                }
                lastSaved = text;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Could not save extra hotbars: " + exception.Message);
            }
        }

        private static void Load(string path)
        {
            if (!File.Exists(path)) { lastSaved = ""; return; }
            Read(File.ReadAllLines(path));
            lastSaved = Serialize();
        }

        private static void Read(string[] lines)
        {
            Bar bar = null;
            int slotIndex = 0;
            foreach (string line in lines)
            {
                var parts = line.Split('|');
                if (parts[0] == "bar" && parts.Length >= 4
                    && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                {
                    bar = AddBar(new Vector2(x, y), parts[3] == "1");
                    slotIndex = 0;
                    continue;
                }
                if (parts[0] != "slot" || bar == null || slotIndex >= bar.Slots.Count) continue;
                var slot = bar.Slots[slotIndex++];
                Fill(slot, parts, 1);
            }
        }

        // parts[at] is the kind of the entry, and what it names follows.
        private static void Fill(Hotkeys slot, string[] parts, int at)
        {
            if (parts.Length < at + 2) return;
            string named = parts[at + 1];
                try
                {
                    switch (parts[at])
                    {
                        case "S":
                            var spell = FusionGameplay.SavedHotbarSpell(named);
                            if (spell) slot.AssignSpellFromBook(spell);
                            break;
                        case "K":
                            var skill = GameData.SkillDatabase?.GetSkillByID(named);
                            if (skill) slot.AssignSkillFromBook(skill);
                            break;
                        case "I":
                            var slots = GameData.PlayerInv?.ALLSLOTS;
                            if (int.TryParse(named, NumberStyles.None, CultureInfo.InvariantCulture, out int item)
                                && slots != null && item >= 0 && item < slots.Count && slots[item]) slot.AssignItemFrominv(slots[item]);
                            break;
                        case "F":
                            if (int.TryParse(named, NumberStyles.None, CultureInfo.InvariantCulture, out int task)) slot.SetHotkeyToTask(task);
                            break;
                    }
                }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Extra hotbar slot: " + exception.Message); }
        }
    }
}
