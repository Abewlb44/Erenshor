using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // While a combo is under way, the hotbar slots that can continue it glow: brightly when they are ready, faintly while they recharge.
    internal static class ComboHighlights
    {
        internal static IEnumerable<(Hotkeys Slot, ClassCombos.Kind Kind)> Lit()
        {
            var folk = ClassCombos.Mine;
            if (folk == ClassCombos.Folk.None) yield break;
            var next = ClassCombos.Next(folk);
            if (next.Count == 0 || GameData.HKMngr?.AllHotkeys == null) yield break;
            foreach (var slot in GameData.HKMngr.AllHotkeys)
                if (slot && slot.gameObject.activeInHierarchy && FusionGameplay.ComboKind(slot, folk) is ClassCombos.Kind kind && next.Contains(kind)) yield return (slot, kind);
        }

        internal static void Draw()
        {
            if (Event.current.type != EventType.Repaint || GameData.Zoning || GameData.InCharSelect || GameData.PlayerStats == null) return;
            float beat = .5f + .5f * Mathf.Sin(Time.unscaledTime * 7f);
            foreach (var (slot, kind) in Lit())
            {
                if (!(slot.transform is RectTransform place)) continue;
                var area = ExtraHotbars.ScreenRect(place);
                bool ready = slot.Cooldown <= 0f;
                var tint = AscendantRealmsPlugin.ComboTint(kind);
                // Sized by the slot, so that it stands out from the gold frames on every screen.
                float unit = Mathf.Max(2f, area.width / 22f);
                if (!ready) { Frame(area, tint, .4f, unit * .6f); continue; }
                Frame(Grown(area, unit * (1.5f + beat)), tint, .3f + .2f * beat, unit * (1.5f + beat));
                GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(tint.r, tint.g, tint.b, .1f + .16f * beat), 0f, 4f);
                Frame(area, tint, 1f, unit);
                Frame(Grown(area, unit * .4f), Color.white, .45f + .5f * beat, unit * .4f);
            }
        }

        private static Rect Grown(Rect area, float by) => new Rect(area.x - by, area.y - by, area.width + 2f * by, area.height + 2f * by);
        private static void Frame(Rect area, Color tint, float alpha, float wide) =>
            GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(tint.r, tint.g, tint.b, alpha), wide, 4f);
    }

    internal sealed partial class FusionGameplay
    {
        internal static ClassCombos.Kind? ComboKind(Hotkeys slot, ClassCombos.Folk folk)
        {
            if (slot.AssignedSkill) return ComboKind(slot.AssignedSkill, folk);
            var spell = slot.AssignedSpell;
            if (!spell || spell.WornEffect) return null;
            if (DecodeReaver(spell.Id, out var reaver)) return ComboKind(ReaverMasteryKey(reaver), folk);
            if (DecodePaladin(spell.Id, PaladinSpellPrefix, out var paladin)) return ComboKind(PaladinKey(paladin), folk);
            if (Decode(spell.Id, KeystonePrefix, out int branch, out int node)) return ComboKind(AbilityKey(branch, node), folk);
            return ComboKind(spell, folk);
        }

        internal static List<Spell> ComboSpellsForTest(ClassCombos.Folk folk) => folk == ClassCombos.Folk.Paladin ? PaladinAvailableArts.Select(art => active.PaladinSpell(art)).ToList()
            : folk == ClassCombos.Folk.Reaver ? Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().Select(art => active.ReaverSpell(art)).ToList()
            : Enumerable.Range(0, EndStars.GetLength(0)).SelectMany(branch => new[] { active.KeystoneSpell(branch, 18), active.KeystoneSpell(branch, 19) }).ToList();
    }
}
