using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Keystones borrow the game's own spell and skill art, like the Paladin melee and aura keystones do.
    // Each keystone first tries the vanilla spell or skill it is themed on; when another keystone already uses that icon,
    // it takes an unused icon from another class's vanilla spells of the same kind (attack, heal, buff, summon) and element,
    // so it does not look identical to a spell already in your spellbook, then any unused spell of that kind. Assignments are made for a whole class at once, so they are stable between sessions.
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

        private Sprite[] vanillaPaladinIcons, vanillaDruidIcons;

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
            var used = new HashSet<Sprite>(reserved.Values.Where(icon => icon != null));
            var result = new Sprite[requests.Count];
            foreach (var entry in reserved) result[entry.Key] = entry.Value;

            Sprite Take(IEnumerable<Sprite> candidates)
            {
                var icon = candidates.FirstOrDefault(candidate => candidate != null && !used.Contains(candidate));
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
                    ?? Take(spells.Where(spell => KindOf(spell) == request.Kind).Select(spell => spell.SpellIcon))
                    ?? preferred;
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

        private Sprite VanillaDruidIcon(int branch, int node)
        {
            if (vanillaDruidIcons == null)
            {
                int branches = EndStars.GetLength(0);
                var requests = new List<IconRequest>();
                for (int b = 0; b < branches; b++)
                    for (int n = 18; n <= 19; n++)
                    {
                        var role = EndStars[b, n - 18];
                        var kind = role == Ability.Summon ? IconKind.Summon
                            : KeystoneUsesHealingExperience(b, n) ? IconKind.Heal
                            : OffensiveTier(KeystoneTierStyle(b, n)) ? IconKind.Attack
                            : IconKind.Buff;
                        requests.Add(new IconRequest(kind, KeystoneElement(b, n), null));
                    }
                vanillaDruidIcons = AssignVanillaIcons(requests, GameData.ClassDB?.Druid, new Dictionary<int, Sprite>());
                if (vanillaDruidIcons == null) return null;
            }
            int index = branch * 2 + node - 18;
            return index >= 0 && index < vanillaDruidIcons.Length ? vanillaDruidIcons[index] : null;
        }
    }
}
