using System;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly AccessTools.FieldRef<CastBar, GameObject> NativeCastRoot = AccessTools.FieldRefAccess<CastBar, GameObject>("castBar");
        private static readonly AccessTools.FieldRef<CastBar, GameObject> NativeOverchantBar = AccessTools.FieldRefAccess<CastBar, GameObject>("OverchantBar");
        private static readonly AccessTools.FieldRef<CastBar, TMP_Text> NativeOverchantText = AccessTools.FieldRefAccess<CastBar, TMP_Text>("OCTxt");
        private Graphic[] hiddenCastGraphics = Array.Empty<Graphic>();
        private CastBar styledCastBar;
        private GUIStyle castLabel;

        private static GameObject ActiveNativeCastRoot()
        {
            var bar = GameData.CB;
            var player = GameData.PlayerStats;
            if (bar == null || !FusionTestSession.IsActive(player) || player.Myself.MySpells?.GetCurrentCast() == null) return null;
            var root = NativeCastRoot(bar);
            return root != null && root.activeInHierarchy ? root : null;
        }

        private void UpdateNativeCastBar()
        {
            var root = ActiveNativeCastRoot();
            var bar = root != null ? GameData.CB : null;
            if (styledCastBar == bar) return;
            RestoreNativeCastBar();
            if (root == null) return;
            var overchant = NativeOverchantBar(bar)?.transform;
            var overchantText = NativeOverchantText(bar)?.transform;
            hiddenCastGraphics = root.GetComponentsInChildren<Graphic>(true).Where(graphic => graphic.enabled
                && (overchant == null || !graphic.transform.IsChildOf(overchant))
                && (overchantText == null || !graphic.transform.IsChildOf(overchantText))).ToArray();
            foreach (var graphic in hiddenCastGraphics) graphic.enabled = false;
            styledCastBar = bar;
        }

        private void RestoreNativeCastBar()
        {
            foreach (var graphic in hiddenCastGraphics)
                if (graphic != null) graphic.enabled = true;
            hiddenCastGraphics = Array.Empty<Graphic>();
            styledCastBar = null;
        }

        internal void DrawSpellCast()
        {
            if (paladinCast.HasValue)
            {
                var paladin = paladinCast.Value;
                DrawSpellCastBar(PaladinArtName(paladin.Art), 19, (Time.time - paladin.Start) / (paladin.End - paladin.Start));
                return;
            }
            if (pendingKeystoneCast is KeystoneCast cast)
            {
                DrawSpellCastBar(GrandAtlas.Name(cast.Branch, cast.Node), cast.Branch, (Time.time - cast.Start) / (cast.End - cast.Start));
                return;
            }
            if (ActiveNativeCastRoot() == null) return;
            var casting = GameData.PlayerStats.Myself.MySpells;
            float progress = casting.GetCastProgress();
            if (float.IsNaN(progress) || float.IsInfinity(progress)) return;
            var spell = casting.GetCurrentCast();
            DrawSpellCastBar(spell.SpellName, SpellConstellations.For(spell).Branch, progress);
        }

        private void DrawSpellCastBar(string name, int branch, float progress)
        {
            float width = Math.Min(280f, Screen.width - 24);
            var frame = new Rect((Screen.width - width) / 2, Screen.height * .73f, width, 27);
            GUI.Box(frame, "");
            if (Event.current.type == EventType.Repaint)
                AtlasBoardSkin.Fill(new Rect(frame.x + 3, frame.y + 3, (frame.width - 6) * Mathf.Clamp01(progress), frame.height - 6),
                    Color.Lerp(AtlasNodeArt.Tint(branch), Color.black, .35f));
            if (castLabel == null) castLabel = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(frame, name, castLabel);
        }
    }
}
