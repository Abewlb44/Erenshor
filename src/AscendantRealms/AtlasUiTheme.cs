using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AscendantRealms
{
    internal sealed class AtlasUiTheme
    {
        private readonly List<Texture2D> textures = new List<Texture2D>();
        private readonly Font font;
        private readonly Font boldFont, displayFont;
        private readonly Font fallbackFont;
        private readonly string fontFile;
        private readonly bool registeredFont;
        internal readonly GUISkin Skin;
        internal readonly GUIStyle Action, ActiveTab, Tab, Status, ResourceAmount, RowName, Column;
        internal readonly GUIStyle GearRow, SelectedGearRow, EnchantDetail;
        internal readonly GUIStyle DescriptionBody, DescriptionHeading;
        private readonly GUIStyle compactTab, compactActiveTab;

        internal AtlasUiTheme(GUISkin original)
        {
            var native = Resources.FindObjectsOfTypeAll<Font>();
            var medium = FindNativeFont(native, "LTRenovate-Medium") ?? FindNativeFont(native, "LTRenovate-Regular");
            boldFont = FindNativeFont(native, "LTRenovate-Bold");
            displayFont = FindNativeFont(native, "LTRenovate-ExtraBold") ?? boldFont;
            if (medium == null && boldFont == null && displayFont == null)
                fallbackFont = LoadFont(out fontFile, out registeredFont);
            font = medium ?? boldFont ?? displayFont ?? fallbackFont;
            boldFont = boldFont ?? displayFont ?? font;
            displayFont = displayFont ?? boldFont;
            Skin = Object.Instantiate(original);
            Skin.hideFlags = HideFlags.HideAndDontSave;
            Skin.font = font;
            Skin.box.font = font;
            Skin.textArea.font = font;

            var gold = AtlasBoardSkin.Gold;
            var darkBorder = new Color(.37f, .29f, .20f);
            var brass = new Color(.75f, .54f, .27f);
            var high = new Color(.27f, .30f, .40f);
            var low = new Color(.134f, .151f, .22f);
            var button = Tile(high, low, darkBorder, false);
            var hover = Tile(new Color(.37f, .36f, .47f), high, brass, false);
            var pressed = Tile(new Color(.34f, .27f, .16f), new Color(.19f, .18f, .21f), gold, false);
            var selected = Tile(new Color(.96f, .71f, .31f), new Color(.69f, .43f, .19f), gold, false);
            var selectedHover = Tile(new Color(1f, .80f, .42f), new Color(.76f, .50f, .22f), gold, false);
            var field = Tile(new Color(.084f, .095f, .147f), new Color(.14f, .15f, .22f), darkBorder, false);
            var tab = Tile(new Color(.18f, .20f, .28f), new Color(.115f, .126f, .19f), darkBorder, false);

            Setup(Skin.button, AtlasBoardSkin.Light, button, hover, pressed, selected);
            Skin.button.alignment = TextAnchor.MiddleCenter;
            Skin.button.font = boldFont;
            Skin.button.fontStyle = WeightStyle(FontStyle.Bold, boldFont);
            Skin.button.padding = new RectOffset(7, 7, 3, 3);
            var ink = new Color(.14f, .10f, .055f);
            var alt = new Color(.235f, .161f, .083f);
            Action = new GUIStyle(Skin.button);
            Setup(Action, ink, selected, selectedHover, pressed, selected);
            Action.active.textColor = gold;
            Tab = new GUIStyle(Skin.button);
            Setup(Tab, AtlasBoardSkin.Muted, tab, hover, pressed, selected);
            ActiveTab = new GUIStyle(Action);
            ActiveTab.normal.textColor = alt;
            compactTab = new GUIStyle(Tab) { fontSize = 11, padding = new RectOffset(1, 1, 2, 2) };
            compactActiveTab = new GUIStyle(ActiveTab) { fontSize = 11, padding = new RectOffset(1, 1, 2, 2) };
            Skin.label = Label(14, AtlasBoardSkin.Light, TextAnchor.MiddleLeft);
            Status = Label(14, gold, TextAnchor.MiddleLeft);
            ResourceAmount = Label(14, gold, TextAnchor.MiddleRight);
            RowName = Label(15, AtlasBoardSkin.Light, TextAnchor.MiddleLeft, FontStyle.Bold);
            Column = Label(12, AtlasBoardSkin.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);
            GearRow = new GUIStyle(Tab) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            SelectedGearRow = new GUIStyle(ActiveTab) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            EnchantDetail = Label(14, AtlasBoardSkin.Light, TextAnchor.MiddleLeft, wrap: true);
            DescriptionBody = Label(14, AtlasBoardSkin.Light, TextAnchor.UpperLeft, wrap: true);
            DescriptionHeading = Label(13, AtlasBoardSkin.Gold, TextAnchor.MiddleLeft, FontStyle.Bold);
            Setup(Skin.textField, AtlasBoardSkin.Light, field, field, field, field);
            Skin.textField.font = font;
            Skin.textField.alignment = TextAnchor.MiddleLeft;
            Skin.textField.padding = new RectOffset(8, 8, 3, 3);
            Setup(Skin.toggle, AtlasBoardSkin.Light, null, null, null, null, replaceBackground: false);
            Skin.toggle.font = boldFont;
            Skin.toggle.fontStyle = WeightStyle(FontStyle.Bold, boldFont);
            var scrollTrack = Tile(new Color(.092f, .111f, .164f), low, darkBorder, true);
            var scrollThumb = Tile(new Color(.63f, .51f, .36f), brass * .65f, darkBorder, true);
            Scrollbar(Skin.verticalScrollbar, scrollTrack, 11);
            Scrollbar(Skin.verticalScrollbarThumb, scrollThumb, 11);
            Skin.verticalScrollbarUpButton.fixedHeight = 0;
            Skin.verticalScrollbarDownButton.fixedHeight = 0;
            Clear(Skin.verticalScrollbarUpButton);
            Clear(Skin.verticalScrollbarDownButton);
        }

        private const uint PrivateFont = 0x10;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "AddFontResourceExW")]
        private static extern int AddPrivateFont(string path, uint flags, IntPtr reserved);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RemoveFontResourceExW")]
        private static extern bool RemovePrivateFont(string path, uint flags, IntPtr reserved);

        private static Font LoadFont(out string fontFile, out bool registered)
        {
            fontFile = null;
            registered = false;
            string path = Path.Combine(Path.GetTempPath(), "AscendantRealms-Nunito-" + Guid.NewGuid().ToString("N") + ".ttf");
            try
            {
                using (var stream = typeof(AtlasUiTheme).Assembly.GetManifestResourceStream("AscendantRealms.Nunito-UI.ttf"))
                {
                    if (stream == null) throw new IOException("The bundled Nunito font was not found.");
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                        stream.CopyTo(file);
                }
                bool windows = Application.platform == RuntimePlatform.WindowsPlayer
                    || Application.platform == RuntimePlatform.WindowsEditor;
                registered = windows && AddPrivateFont(path, PrivateFont, IntPtr.Zero) > 0;
                var loaded = registered
                    ? Font.CreateDynamicFontFromOSFont(new[] { "Nunito", "Nunito SemiBold", "Nunito ExtraLight" }, 16)
                    : new Font(path);
                loaded.RequestCharactersInTexture("Grand Atlas 0123456789", 16, FontStyle.Normal);
                if (loaded.GetCharacterInfo('A', out var character, 16, FontStyle.Normal) && character.advance > 0)
                {
                    loaded.hideFlags = HideFlags.HideAndDontSave;
                    fontFile = path;
                    return loaded;
                }
                Object.Destroy(loaded);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is UnityException)
            {
                Debug.LogWarning("[AscendantRealms] Could not load the bundled UI font: " + exception.Message);
            }
            if (registered) RemovePrivateFont(path, PrivateFont, IntPtr.Zero);
            registered = false;
            RemoveFontFile(path);
            return Font.CreateDynamicFontFromOSFont(new[] { "Arial Rounded MT Bold", "Segoe UI", "Arial" }, 16);
        }

        private static void RemoveFontFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private FontStyle WeightStyle(FontStyle weight, Font face) =>
            fallbackFont != null && face == fallbackFont ? weight : FontStyle.Normal;

        internal GUIStyle Label(int size, Color text, TextAnchor align, FontStyle weight = FontStyle.Normal, bool wrap = false)
        {
            Font face = weight == FontStyle.Bold ? (size >= 19 ? displayFont : boldFont) : font;
            return new GUIStyle
            {
                font = face, fontSize = size, alignment = align, fontStyle = WeightStyle(weight, face), wordWrap = wrap,
                clipping = TextClipping.Clip, normal = { textColor = text }
            };
        }

        private static Font FindNativeFont(Font[] available, string name)
        {
            foreach (var native in available)
            {
                if (native.name != name || !native.dynamic) continue;
                native.RequestCharactersInTexture("Atlas +10% −", 14);
                if (native.GetCharacterInfo('A', out var glyph, 14) && glyph.advance > 0) return native;
            }
            return null;
        }

        internal int Tabs(Rect bounds, int value, string[] names, int gap = 3)
        {
            float width = (bounds.width - (names.Length - 1) * gap) / names.Length;
            var inactive = width < 40f ? compactTab : Tab;
            var active = width < 40f ? compactActiveTab : ActiveTab;
            for (int i = 0; i < names.Length; i++)
                if (GUI.Button(new Rect(bounds.x + (width + gap) * i, bounds.y, width, bounds.height),
                    names[i], value == i ? active : inactive)) value = i;
            return value;
        }

        private static void Setup(GUIStyle style, Color text, Texture2D normal, Texture2D hover, Texture2D active,
            Texture2D selected, bool replaceBackground = true)
        {
            style.fontSize = 13;
            style.border = new RectOffset(7, 7, 7, 7);
            style.margin = new RectOffset();
            if (replaceBackground)
            {
                style.normal.background = normal;
                style.hover.background = hover;
                style.active.background = active;
                style.focused.background = hover;
                style.onNormal.background = selected;
                style.onHover.background = selected;
                style.onActive.background = active;
                style.onFocused.background = selected;
            }
            style.normal.textColor = text;
            style.hover.textColor = text;
            style.active.textColor = text;
            style.focused.textColor = text;
            style.onNormal.textColor = text;
            style.onHover.textColor = text;
            style.onActive.textColor = text;
            style.onFocused.textColor = text;
        }

        private static void Clear(GUIStyle style) => Setup(style, Color.clear, null, null, null, null);

        private static void Scrollbar(GUIStyle style, Texture2D texture, int width)
        {
            Setup(style, Color.clear, texture, texture, texture, texture);
            style.fixedWidth = width;
            style.fixedHeight = 0;
            style.border = new RectOffset(4, 4, 5, 5);
        }

        private Texture2D Tile(Color top, Color bottom, Color edge, bool narrow)
        {
            const int size = 28;
            int cut = narrow ? 2 : 5;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int dx = Mathf.Min(x, size - x - 1), dy = Mathf.Min(y, size - y - 1);
                int bevel = Mathf.Min(dx, Mathf.Min(dy, dx + dy - cut));
                if (bevel < 0) continue;
                Color fill = Color.Lerp(bottom, top, y / (size - 1f));
                pixels[y * size + x] = bevel == 0 ? new Color(.052f, .063f, .098f)
                    : bevel == 1 ? edge : y == size - 3 ? Color.Lerp(fill, edge, .65f) : fill;
            }
            var result = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            result.SetPixels32(pixels);
            result.Apply(false, true);
            textures.Add(result);
            return result;
        }

        internal void Dispose()
        {
            foreach (var texture in textures) Object.Destroy(texture);
            Object.Destroy(Skin);
            if (fallbackFont != null) Object.Destroy(fallbackFont);
            if (registeredFont) RemovePrivateFont(fontFile, PrivateFont, IntPtr.Zero);
            RemoveFontFile(fontFile);
        }
    }
}
