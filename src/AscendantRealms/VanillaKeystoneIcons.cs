using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Paladin keystones borrow the game's own spell and skill art, like the Paladin melee and aura keystones do.
    // (Druid keystones keep their own illustrations, restyled as square framed icons in KeystoneIcons.png.)
    // Each keystone first tries the vanilla spell or skill it is themed on; when another keystone already uses that icon,
    // it takes an unused icon from another class's vanilla spells of the same kind (attack, heal, buff, summon) and element,
    // so it does not look identical to a spell already in your spellbook, then any unused spell of that kind, and at last its own illustration. Nothing takes the icon of one of the class's own spells or skills. Assignments are made for a whole class at once, so they are stable between sessions.
    internal sealed partial class FusionGameplay
    {
        private enum IconKind { Attack, Heal, Buff, Summon }

        private readonly struct IconRequest
        {
            internal readonly IconKind Kind;
            internal readonly GameData.DamageType Element;
            internal readonly string Preferred;
            internal IconRequest(IconKind kind, GameData.DamageType element, string preferred)
            { Kind = kind; Element = element; Preferred = preferred; }
        }

        private Sprite[] vanillaPaladinIcons;

        // How far one spell's icon is from fitting another: another kind counts more than another element.
        internal static int UnlikeFor(Spell spell, Spell other) => (KindOf(spell) == KindOf(other) ? 0 : 2) + (spell.MyDamageType == other.MyDamageType ? 0 : 1);

        private static IconKind KindOf(Spell spell) =>
            spell.PetToSummon != null ? IconKind.Summon
            : spell.Type == Spell.SpellType.Heal ? IconKind.Heal
            : spell.Type == Spell.SpellType.Damage ? IconKind.Attack
            : IconKind.Buff;

        private static Sprite[] AssignVanillaIcons(IList<IconRequest> requests, Class owner, IDictionary<int, Sprite> reserved)
        {
            var spells = GameData.SpellDatabase?.SpellDatabase?.Where(spell => spell && spell.SpellIcon != null && !spell.WornEffect)
                .GroupBy(spell => spell.SpellIcon).Select(group => group.OrderBy(spell => spell.SpellName, StringComparer.Ordinal).First())
                .OrderBy(spell => spell.SpellName, StringComparer.Ordinal).ToArray();
            if (spells == null || spells.Length == 0) return null;
            var skills = GameData.SkillDatabase?.SkillDatabase?.Where(skill => skill && skill.SkillIcon != null).ToArray() ?? Array.Empty<Skill>();
            // Other classes' art first, so a keystone does not look identical to a spell already in your own spellbook.
            var otherSpells = owner == null ? spells : spells.Where(spell => spell.UsedBy?.Contains(owner) != true).ToArray();
            // What the class's own spells and skills look like is taken from the start.
            var used = AbilityIcons.Native(owner).Select(one => one.Icon).ToList();
            bool Fresh(Sprite icon) => icon != null && !used.Any(other => AbilityIcons.Same(other, icon));
            var result = new Sprite[requests.Count];
            foreach (var entry in reserved) if (Fresh(entry.Value)) { result[entry.Key] = entry.Value; used.Add(entry.Value); }

            Sprite Take(IEnumerable<Sprite> candidates)
            {
                var icon = candidates.FirstOrDefault(Fresh);
                if (icon != null) used.Add(icon);
                return icon;
            }

            for (int i = 0; i < requests.Count; i++)
            {
                if (result[i] != null) continue;
                var request = requests[i];
                Sprite preferred = request.Preferred == null ? null
                    : spells.FirstOrDefault(spell => spell.SpellName == request.Preferred)?.SpellIcon
                      ?? skills.FirstOrDefault(skill => skill.SkillName == request.Preferred)?.SkillIcon;
                result[i] = Take(new[] { preferred })
                    ?? Take(otherSpells.Where(spell => KindOf(spell) == request.Kind && spell.MyDamageType == request.Element).Select(spell => spell.SpellIcon))
                    ?? Take(otherSpells.Where(spell => KindOf(spell) == request.Kind).Select(spell => spell.SpellIcon))
                    ?? Take(spells.Where(spell => KindOf(spell) == request.Kind && spell.MyDamageType == request.Element).Select(spell => spell.SpellIcon))
                    ?? Take(spells.Where(spell => KindOf(spell) == request.Kind).Select(spell => spell.SpellIcon));
            }
            return result;
        }

        private Sprite VanillaPaladinIcon(PaladinArt art)
        {
            if (vanillaPaladinIcons == null)
            {
                var requests = new List<IconRequest>();
                var reserved = new Dictionary<int, Sprite>();
                for (int i = 0; i < PaladinArts.Length; i++)
                {
                    var current = (PaladinArt)i;
                    var info = PaladinArts[i];
                    bool heal = info.Icon != null && info.Icon.IndexOf("Heal", StringComparison.OrdinalIgnoreCase) >= 0;
                    var kind = IsPaladinAttack(current) ? IconKind.Attack : heal ? IconKind.Heal : IconKind.Buff;
                    requests.Add(new IconRequest(kind, PaladinElement(current), info.Icon));
                    if (IsBladeArt(current) && BladeArtIcon(current) is Sprite chosen && chosen != null) reserved[i] = chosen;
                }
                vanillaPaladinIcons = AssignVanillaIcons(requests, GameData.ClassDB?.Paladin, reserved);
                if (vanillaPaladinIcons == null) return null;
            }
            return vanillaPaladinIcons[(int)art];
        }

    }
}
