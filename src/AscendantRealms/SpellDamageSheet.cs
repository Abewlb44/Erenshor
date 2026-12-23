using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The Stats tab's lines for single spells: everything that raises one spell's damage, multiplied together the way a cast does it.
    internal sealed partial class FusionGameplay
    {
        internal readonly struct SpellRaise
        {
            internal readonly string Id, Name, Detail;
            internal readonly float Percent;
            internal SpellRaise(string id, string name, float percent, string detail) { Id = id; Name = name; Percent = percent; Detail = detail; }
        }

        // Souls, Reaper's Ascension and Blood Pact strengthen every Reaver art alike.
        internal float ReaverDamagePercent => 100f * (HeldSoulBonus * reaverSouls
            + (ascensionUntil > Time.time ? T(ReaverArt.ReapersAscension, 8) ? .40f : .30f : 0f)
            + (bloodPactUntil > Time.time ? T(ReaverArt.BloodPact, 4) ? .25f : .20f : 0f));

        // Spells with a bonus of their own: from an enchantment, a class signature, the Atlas or a fusion rank.
        internal IEnumerable<SpellRaise> SpellRaises(Stats player)
        {
            var found = new List<SpellRaise>();
            if (!FusionTestSession.IsActive(player)) return found;
            var pool = EquipmentEnchantments.TertiaryOptions(null);
            foreach (string id in pool.Concat(EquipmentEnchantments.EnchantedSpells(player)).Distinct().ToArray())
            {
                var spell = SavedHotbarSpell(id);
                // Gear can also carry a bonus for another class's spell, which this character has no use for.
                if (spell != null && (Array.IndexOf(pool, id) >= 0 || Learned(player, spell)) && Raise(player, spell) is SpellRaise raise) found.Add(raise);
            }
            return found.OrderByDescending(one => one.Percent).ThenBy(one => one.Name, StringComparer.Ordinal);
        }

        private bool Learned(Stats player, Spell spell)
        {
            if (DecodeReaver(spell.Id, out var reaver)) return OwnReaverArt(reaver);
            if (DecodePaladin(spell.Id, PaladinSpellPrefix, out var paladin)) return OwnPaladinArt(paladin);
            if (Decode(spell.Id, KeystonePrefix, out int branch, out int node)) return worldroot.CurrentAtlas.Owned[branch, node];
            return player.Myself.MySpells?.KnownSpells?.Any(known => known != null && known.Id == spell.Id) == true;
        }

        private SpellRaise? Raise(Stats player, Spell spell)
        {
            bool reaver = DecodeReaver(spell.Id, out var reaverArt), paladin = DecodePaladin(spell.Id, PaladinSpellPrefix, out var paladinArt);
            bool keystone = Decode(spell.Id, KeystonePrefix, out int branch, out int node);
            bool native = !reaver && !paladin && !keystone;
            int rank = reaver ? ReaverRank(reaverArt) : paladin ? PaladinRank(paladinArt) : keystone ? AbilityRank(branch, node) : SpellRank(spell);
            float ranked = keystone ? DamagePercent(rank) : rank > 0 ? SpellLineProgression.DamagePercent(native ? spell : null, rank) : 0f;
            var effect = native ? AttachedEffect(spell) : null;
            bool lasting = native && effect != null && (effect.TargetDamage > 0 || effect.BleedDamagePercent > 0);
            bool direct = !native || spell.TargetDamage > 0 || !lasting;
            bool ticks = !direct || paladin && PaladinTicks(paladinArt);
            float own = 0f, signature = 0f, talent = keystone ? 0f : worldroot.CurrentAtlas?.WorldrootSpellModifier(spell.Id, manaCost: false) ?? 0f;

            float Total(bool periodic, List<string> parts)
            {
                var attached = periodic ? effect : null;
                var type = attached?.MyDamageType ?? (reaver ? ReaverArts[(int)reaverArt].School : keystone ? KeystoneElement(branch, node) : spell.MyDamageType);
                bool bleeding = attached != null && attached.TargetDamage <= 0 && attached.BleedDamagePercent > 0;
                var school = keystone ? AtlasSpellSchools.Keystone(branch, node, type)
                    : AtlasSpellSchools.Native(spell, reaver ? spell.MyDamageType : type, attached, bleeding);
                // Reaver ticks keep the direct hit's spell damage.
                bool power = periodic && !reaver;
                float general = WorldrootGameplay.StackedSpellDamage(player, spell.Id, power, school);
                own = general - WorldrootGameplay.StackedSpellDamage(player, "-", power, school);
                float quickened = power ? 0f : RankCountercastBonus(player);
                float gear = DungeonLoot.SignatureSpellBonus(player, spell.Id, periodic, school, reaver ? spell.MyDamageType : type);
                signature = gear - ((reaver ? spell.MyDamageType : type) == GameData.DamageType.Elemental
                    ? EquipmentEnchantments.Bonus(player, EquipmentEnchantments.Kind.Primal) : 0f);
                float physical = type == GameData.DamageType.Physical ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
                float role = reaver ? 100f * (ReaverMultiplier(reaverArt, null) - 1f) : 0f;
                float all = RebirthBonuses.DamagePercent(player);
                // Keystones multiply the counter bonus on its own; every other spell adds it to its spell damage.
                float total = (keystone ? (1f + general / 100f) * (1f + quickened / 100f) : 1f + (general + quickened) / 100f)
                    * (1f + (gear + talent) / 100f) * (1f + ranked / 100f) * (1f + physical / 100f) * (1f + role / 100f) * (1f + all / 100f);
                if (parts != null)
                {
                    void Part(string name, float percent) { if (Mathf.Abs(percent) >= .05f) parts.Add($"{name} {percent:0.#}%"); }
                    Part("enchantments for this spell", own);
                    Part("spell damage and school", general - own + quickened);
                    Part("signature and elemental gear", gear);
                    Part("Atlas", talent);
                    Part($"fusion rank +{rank}", ranked);
                    Part("physical damage", physical);
                    Part("Reaver bonuses (Souls, weapon style, Blood Pact, Ascension, combo)", role);
                    Part("all damage", all);
                }
                return 100f * (total - 1f);
            }

            var made = new List<string>();
            float percent = Total(ticks, made);
            bool learned = Learned(player, spell);
            if (own < .05f && !(learned && (signature >= .5f || talent > 0f || rank > 0))) return null;
            string detail = $"the bonuses multiply each other: {string.Join(", ", made)}.";
            if (direct && (lasting || reaver))
            {
                float over = Total(true, null);
                if (Mathf.Abs(over - percent) >= .05f) detail += $" Its damage over time: +{over:0.#}%.";
            }
            if (!learned) detail += " You have not learned this spell yet.";
            return new SpellRaise(spell.Id, SpellNameFromId(spell.Id), percent, detail);
        }

        // What a cast itself works out for the same spell, from an amount large enough to hide rounding.
        internal float SpellPayloadForTest(Stats player, string id)
        {
            var spell = SavedHotbarSpell(id);
            const int amount = 1000000;
            if (DecodeReaver(id, out var art)) return ReaverDamage(player, art, amount) * ReaverMultiplier(art, null);
            if (DecodePaladin(id, PaladinSpellPrefix, out var paladin)) return PaladinRoleDamage(player, paladin, PaladinRank(paladin), 1000f);
            if (Decode(id, KeystonePrefix, out int branch, out int node))
                return ScaleKeystonePayload(amount, 0f, branch, node, AbilityRank(branch, node), player, false);
            var effect = AttachedEffect(spell);
            bool ticks = spell.TargetDamage <= 0 && effect != null && (effect.TargetDamage > 0 || effect.BleedDamagePercent > 0);
            return ScaleNativeSpellDamage(amount, 0f, SpellRank(spell), player, spell, ticks, ticks ? effect.MyDamageType : (GameData.DamageType?)null,
                ticks ? effect : null, ticks && effect.TargetDamage <= 0);
        }
    }
}
