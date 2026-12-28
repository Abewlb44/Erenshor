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
                float strength = ready ? .7f + .3f * beat : .28f;
                if (ready)
                {
                    float wide = 3f + 3f * beat;
                    Frame(new Rect(area.x - wide, area.y - wide, area.width + 2f * wide, area.height + 2f * wide), tint, .4f * strength, wide);
                }
                Frame(area, tint, strength, 3f);
            }
        }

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
