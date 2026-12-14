using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string MinorRegenerationSpellId = "ar_minor_regeneration";
        private const string MinorRegenerationScrollId = "ar_minor_regeneration_scroll";
        private Spell minorRegeneration;
        private Item minorRegenerationScroll;

        private static int NativeRankHealingPerTick(Spell spell, int rank) =>
            spell?.Id == MinorRegenerationSpellId ? rank : 0;

        internal static Spell RestoredMinorRegeneration()
        {
            var game = active;
            if (game == null) return null;
            if (game.minorRegeneration != null) return game.minorRegeneration;
            var worn = GameData.SpellDatabase?.GetSpellByID("11784192");
            var druid = GameData.ClassDB?.Druid;
            if (worn == null || druid == null) return null;

            var spell = Object.Instantiate(worn);
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = MinorRegenerationSpellId;
            spell.WornEffect = false;
            if (spell.StatusEffectToApply == worn) spell.StatusEffectToApply = spell;
            spell.RequiredLevel = 2;
            spell.UsedBy = new List<Class> { druid };
            spell.ManaCost = 12;
            spell.SpellChargeTime = 90;
            spell.Cooldown = 12;
            spell.SpellRange = 20;
            spell.SpellDesc = "Restore health over two ticks to yourself or a friendly target, including your summon.";
            return game.minorRegeneration = spell;
        }

        private Item MinorRegenerationScroll()
        {
            if (minorRegenerationScroll != null) return minorRegenerationScroll;
            var spell = RestoredMinorRegeneration();
            if (spell == null) return null;
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.Id = MinorRegenerationScrollId;
            item.name = item.ItemName = "Spell Scroll: Minor Regeneration";
            item.ItemIcon = NativeScrollIcon();
            item.Classes = new List<Class> { GameData.ClassDB.Druid };
            item.RequiredSlot = Item.SlotType.General;
            item.TeachSpell = spell;
            item.Stackable = true;
            return minorRegenerationScroll = item;
        }

        internal bool CanClaimMinorRegeneration(Stats player)
        {
            var spell = RestoredMinorRegeneration();
            return WorldrootGameplay.IsDruid(player) && spell != null && GameData.PlayerInv != null
                && !LearnedSpells().Any(entry => entry.Id == MinorRegenerationSpellId)
                && !GameData.PlayerInv.HasItem(MinorRegenerationScroll(), false);
        }

        internal bool ClaimMinorRegeneration(Stats player) => CanClaimMinorRegeneration(player)
            && GameData.PlayerInv.AddItemToInv(MinorRegenerationScroll(), 1);
    }
}
