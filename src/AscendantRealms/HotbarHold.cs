using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AscendantRealms
{
    // The window with a hotbar slot's damage and mana opens only while the left button is held on that slot, so it stays out of
    // the way in a fight. A quick click still uses the slot; letting go after reading does not.
    internal sealed partial class FusionGameplay
    {
        internal const float HoldToRead = .25f;
        private Hotkeys restingHotkey, readHotkey;
        private float pressedAt = -1f;
        private int readFrame = -10;
        private bool openingHotkey;
        // The tests open the window without a mouse.
        internal static bool ReadAtOnceForTest;

        private void InstallHotbarHold()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), nameof(Hotkeys.OnPointerEnter)),
                prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(WaitForHold)) { priority = Priority.First });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), nameof(Hotkeys.OnPointerClick)),
                prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(ReadingIsNoClick)) { priority = Priority.First });
        }

        private static bool WaitForHold(Hotkeys __instance, PointerEventData __0)
        {
            if (active == null || active.openingHotkey || ReadAtOnceForTest || __0 == null || !FusionTestSession.IsActive(GameData.PlayerStats)) return true;
            active.restingHotkey = __instance;
            active.pressedAt = -1f;
            return false;
        }

        private static bool ReadingIsNoClick(Hotkeys __instance, PointerEventData __0) => active == null || __0 == null
            || __0.button != PointerEventData.InputButton.Left || active.readHotkey != __instance || Time.frameCount - active.readFrame > 2;

        private void UpdateHotbarHold()
        {
            if (!holdForTest) HoldHotbar(Input.GetMouseButtonDown(0), Input.GetMouseButton(0), restingHotkey != null && MouseOn(restingHotkey));
        }

        private void HoldHotbar(bool pressed, bool held, bool over)
        {
            if ((object)restingHotkey == null) return;
            bool reading = readHotkey == restingHotkey && (object)readHotkey != null && Time.frameCount - readFrame <= 1;
            if (!over)
            {
                if (reading) CloseSpellHover();
                restingHotkey = null;
                pressedAt = -1f;
                return;
            }
            if (pressed) pressedAt = Time.unscaledTime;
            if (!held)
            {
                if (reading) CloseSpellHover();
                pressedAt = -1f;
                return;
            }
            if (reading) { readFrame = Time.frameCount; return; }
            // Something picked up from a slot is being carried, not read about.
            if (pressedAt < 0f || Time.unscaledTime - pressedAt < HoldToRead || GameData.ItemOnCursor != null) return;
            pressedAt = -1f;
            readHotkey = restingHotkey;
            readFrame = Time.frameCount;
            openingHotkey = true;
            try { restingHotkey.OnPointerEnter(new PointerEventData(EventSystem.current)); }
            finally { openingHotkey = false; }
        }

        // A slot goes through hovering, a quick click, a hold, letting go and leaving.
        internal static System.Collections.Generic.IEnumerable<object> CheckHotbarHold(System.Action<bool, string> check, string picture)
        {
            var game = active;
            var slot = UnityEngine.Object.FindObjectsOfType<Hotkeys>()[0];
            var was = (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot));
            var spell = GameData.SpellDatabase.GetSpellByID("67599726");
            HotbarSpell(slot) = spell; HotbarSkill(slot) = null; HotbarType(slot) = Hotkeys.HKType.Spell; HotbarName(slot) = spell.SpellName;
            var mouse = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            var window = GameData.Misc.SpellTT.transform;
            slot.OnPointerExit(mouse);
            game.CloseHoverForTest();
            var away = window.position;
            holdForTest = true;
            slot.OnPointerEnter(mouse);
            game.HoldHotbar(false, false, true);
            yield return null;
            check(window.position == away && !HoverTrackedForTest, "hovering over a hotbar slot shows nothing");
            game.HoldHotbar(true, true, true);
            yield return null;
            game.HoldHotbar(false, false, true);
            check(window.position == away && ReadingIsNoClick(slot, mouse), "a quick click shows nothing and uses the slot");
            game.HoldHotbar(true, true, true);
            float until = Time.unscaledTime + HoldToRead + .1f;
            while (Time.unscaledTime < until) { yield return null; game.HoldHotbar(false, true, true); }
            check(window.position != away && GameData.Misc.SpellDesc.text.Contains("Damage"), "holding the left button shows the details");
            for (int i = 0; i < 20; i++) { yield return null; game.HoldHotbar(false, true, true); }
            check(window.position != away, "they stay while it is held");
            if (picture != null) { ScreenCapture.CaptureScreenshot(picture); yield return null; game.HoldHotbar(false, true, true); yield return null; }
            game.HoldHotbar(false, true, true);
            bool before = ReadingIsNoClick(slot, mouse);
            game.HoldHotbar(false, false, true);
            check(!before && !ReadingIsNoClick(slot, mouse), "letting go does not use the slot");
            check(window.position.x < -500f || !GameData.Misc.SpellTT.activeInHierarchy || !HoverTrackedForTest, "letting go closes the details");
            yield return null; yield return null; yield return null; yield return null;
            check(ReadingIsNoClick(slot, mouse), "the next click uses the slot again");
            game.HoldHotbar(false, false, false);
            check((object)game.restingHotkey == null, "leaving the slot ends it");
            holdForTest = false;
            slot.OnPointerExit(mouse);
            (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot)) = was;
        }
        private static bool holdForTest;
        private void CloseHoverForTest() => CloseSpellHover();
    }
}
