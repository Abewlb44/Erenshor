using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // What a raid's armor is good at. A piece keeps the strength of its slot and tier, and spreads it by its raid and by who
    // made it, or by the boss whose mark it carries: other attributes, health, mana, armor, resistances, affixes and effects.
    internal static partial class DungeonLoot
    {
        private sealed class Focus
        {
            internal float[] Attributes;            // Strength, Endurance, Dexterity, Agility, Intelligence, Wisdom, Charisma
            internal float Health, Mana, Armor;     // more or less of each
            internal float[] Resists;               // Magic, Elemental, Poison, Void
            internal Affix[] Affixes = Array.Empty<Affix>();
        }

        private static readonly Affix BlockAffix = new Affix(AffixHook.Block);
        private static Affix Of(AtlasStat stat) => new Affix(AffixHook.Atlas, atlas: stat);
        private static Affix Of(EquipmentEnchantments.Kind kind) => new Affix(Array.Exists(AffixPool, one => one.Hook == AffixHook.Native && one.Enchant == kind) ? AffixHook.Native : AffixHook.Enchant, enchant: kind);
        private static Affix Of(PetStat stat) => new Affix(AffixHook.Pet, pet: stat);

        private static Focus Make(float[] attributes, float health, float mana, float armor, float[] resists, params Affix[] affixes) =>
            new Focus { Attributes = attributes, Health = health, Mana = mana, Armor = armor, Resists = resists, Affixes = affixes };

        // First, second and third attribute of a boss, and the resistance it knows best.
        private static Focus Boss(int first, int second, int third, float health, float mana, float armor, int resist, params Affix[] affixes)
        {
            var attributes = new float[7]; attributes[first] += .5f; attributes[second] += .3f; attributes[third] += .2f;
            var resists = new[] { .12f, .12f, .12f, .12f }; resists[resist] = .64f;
            return Make(attributes, health, mana, armor, resists, affixes);
        }
        private const int Str = 0, End = 1, Dex = 2, Agi = 3, Int = 4, Wis = 5, Cha = 6, MagicR = 0, ElementR = 1, PoisonR = 2, VoidR = 3;

        private static Focus[] raidFocus, bossFocus;
        // In the order of RaidSets.All: healing and companions, spells and mana, criticals and elements, melee and defence.
        private static Focus RaidFocusOf(RaidSets.Info set) => (raidFocus ??= new[]
        {
            Make(new[] { .05f, .22f, .03f, .05f, .10f, .40f, .15f }, .10f, .10f, -.05f, new[] { .15f, .13f, .60f, .12f },
                Of(AtlasStat.Healing), Of(EquipmentEnchantments.Kind.Rejuvenating), Of(AtlasStat.Regeneration), Of(AtlasStat.PeriodicDamage), Of(AtlasStat.PoisonDamage), Of(AtlasStat.CompanionDamage), Of(AtlasStat.CompanionGuard),
                Of(EquipmentEnchantments.Kind.Beastmaster), Of(EquipmentEnchantments.Kind.Vitality), Of(EquipmentEnchantments.Kind.Antivenom), Of(EquipmentEnchantments.Kind.Restoring), Of(PetStat.Health), Of(AtlasStat.WaterDamage)),
            Make(new[] { .00f, .07f, .03f, .08f, .50f, .22f, .10f }, -.08f, .30f, -.02f, new[] { .60f, .13f, .10f, .17f },
                Of(EquipmentEnchantments.Kind.Arcane), Of(AtlasStat.ManaRegeneration), Of(AtlasStat.ManaEfficiency), Of(AtlasStat.MagicDamage), Of(AtlasStat.ArcaneDamage), Of(AtlasStat.CastSpeed), Of(EquipmentEnchantments.Kind.SpellPrecision),
                Of(EquipmentEnchantments.Kind.SpellFerocity), Of(AtlasStat.BuffDuration), Of(AtlasStat.AuraPotency), Of(EquipmentEnchantments.Kind.Reservoir), Of(EquipmentEnchantments.Kind.Spellward), Of(EquipmentEnchantments.Kind.Siphoning)),
            Make(new[] { .14f, .06f, .42f, .26f, .12f, .00f, .00f }, -.04f, .00f, .00f, new[] { .12f, .64f, .12f, .12f },
                Of(EquipmentEnchantments.Kind.Precise), Of(EquipmentEnchantments.Kind.Vicious), Of(EquipmentEnchantments.Kind.Haste), Of(EquipmentEnchantments.Kind.Quickstrike), Of(AtlasStat.LightningDamage), Of(AtlasStat.FireDamage), Of(AtlasStat.FrostDamage),
                Of(AtlasStat.WaterDamage), Of(EquipmentEnchantments.Kind.Fleet), Of(AtlasStat.Recovery), Of(EquipmentEnchantments.Kind.Elementward), Of(EquipmentEnchantments.Kind.SpellPrecision), Of(EquipmentEnchantments.Kind.Hamstring)),
            Make(new[] { .42f, .40f, .08f, .04f, .00f, .00f, .06f }, .14f, -.35f, .03f, new[] { .14f, .14f, .12f, .60f },
                Of(AtlasStat.MeleeDamage), Of(EquipmentEnchantments.Kind.Assault), Of(AtlasStat.Guard), Of(EquipmentEnchantments.Kind.Guardian), BlockAffix, Of(EquipmentEnchantments.Kind.Plated), Of(EquipmentEnchantments.Kind.Steadfast),
                Of(EquipmentEnchantments.Kind.Vampiric), Of(EquipmentEnchantments.Kind.Holy), Of(AtlasStat.BloodDamage), Of(EquipmentEnchantments.Kind.Voidward), Of(EquipmentEnchantments.Kind.Vitality), Of(AtlasStat.BuffPotency))
        })[(int)set.Set];

        // In the order of RaidSets.Bosses.
        private static Focus BossFocusOf(int mark) => (bossFocus ??= new[]
        {
            Boss(Wis, End, Cha, .15f, .10f, -.05f, PoisonR, Of(AtlasStat.Healing), Of(AtlasStat.Regeneration), Of(EquipmentEnchantments.Kind.Rejuvenating), Of(EquipmentEnchantments.Kind.Vitality), Of(AtlasStat.BuffPotency), Of(AtlasStat.AuraPotency)),
            Boss(End, Str, Wis, .05f, -.20f, .06f, PoisonR, Of(EquipmentEnchantments.Kind.Plated), Of(AtlasStat.Guard), BlockAffix, Of(EquipmentEnchantments.Kind.Steadfast), Of(EquipmentEnchantments.Kind.Guardian), Of(AtlasStat.Regeneration)),
            Boss(Cha, Dex, Agi, -.05f, .15f, -.02f, MagicR, Of(EquipmentEnchantments.Kind.Precise), Of(EquipmentEnchantments.Kind.Vicious), Of(AtlasStat.Recovery), Of(EquipmentEnchantments.Kind.SpellFerocity), Of(EquipmentEnchantments.Kind.Fleet), Of(EquipmentEnchantments.Kind.Haste)),
            Boss(Agi, Cha, Wis, .05f, .05f, -.03f, ElementR, Of(AtlasStat.CompanionDamage), Of(PetStat.Haste), Of(PetStat.Critical), Of(EquipmentEnchantments.Kind.Beastmaster), Of(AtlasStat.CastSpeed), Of(PetStat.CriticalDamage)),
            Boss(Int, Wis, End, .00f, .15f, -.05f, PoisonR, Of(AtlasStat.PeriodicDamage), Of(AtlasStat.PoisonDamage), Of(EquipmentEnchantments.Kind.Withering), Of(AtlasStat.BloodDamage), Of(EquipmentEnchantments.Kind.Siphoning), Of(EquipmentEnchantments.Kind.Antivenom)),
            Boss(Int, Cha, Wis, -.08f, .25f, -.02f, MagicR, Of(EquipmentEnchantments.Kind.Arcane), Of(AtlasStat.MagicDamage), Of(AtlasStat.ArcaneDamage), Of(EquipmentEnchantments.Kind.SpellFerocity), Of(EquipmentEnchantments.Kind.Farcast), Of(AtlasStat.CastSpeed)),
            Boss(Wis, Int, End, -.02f, .40f, -.04f, VoidR, Of(AtlasStat.ManaRegeneration), Of(AtlasStat.ManaEfficiency), Of(EquipmentEnchantments.Kind.Reservoir), Of(EquipmentEnchantments.Kind.Spiritual), Of(EquipmentEnchantments.Kind.Siphoning), Of(AtlasStat.BuffDuration)),
            Boss(Int, Dex, Str, -.05f, .05f, .00f, VoidR, Of(AtlasStat.VoidDamage), Of(EquipmentEnchantments.Kind.Voidward), Of(EquipmentEnchantments.Kind.Vicious), Of(AtlasStat.BloodDamage), Of(EquipmentEnchantments.Kind.Withering), Of(EquipmentEnchantments.Kind.Hamstring)),
            Boss(Str, Int, Agi, -.05f, .05f, .00f, MagicR, Of(EquipmentEnchantments.Kind.Holy), Of(EquipmentEnchantments.Kind.Spellward), Of(AtlasStat.MagicDamage), Of(EquipmentEnchantments.Kind.Precise), Of(EquipmentEnchantments.Kind.SpellPrecision), Of(AtlasStat.Recovery)),
            Boss(End, Wis, Str, .10f, .00f, .02f, VoidR, Of(EquipmentEnchantments.Kind.Guardian), Of(AtlasStat.Guard), Of(EquipmentEnchantments.Kind.Steadfast), Of(EquipmentEnchantments.Kind.Voidward), Of(EquipmentEnchantments.Kind.Spellward), Of(EquipmentEnchantments.Kind.Holy)),
            Boss(Wis, Cha, Int, .05f, .20f, -.05f, MagicR, Of(AtlasStat.Healing), Of(EquipmentEnchantments.Kind.Rejuvenating), Of(AtlasStat.ManaRegeneration), Of(EquipmentEnchantments.Kind.Holy), Of(AtlasStat.BuffDuration), Of(EquipmentEnchantments.Kind.Restoring)),
            Boss(Int, Str, Cha, .00f, .08f, .00f, ElementR, Of(AtlasStat.FireDamage), Of(AtlasStat.FrostDamage), Of(AtlasStat.LightningDamage), Of(AtlasStat.WaterDamage), Of(EquipmentEnchantments.Kind.Arcane), Of(AtlasStat.MeleeDamage)),
            Boss(Int, Agi, Wis, -.06f, .22f, -.03f, ElementR, Of(EquipmentEnchantments.Kind.SpellPrecision), Of(AtlasStat.CastSpeed), Of(EquipmentEnchantments.Kind.Swiftcast), Of(AtlasStat.WaterDamage), Of(AtlasStat.LightningDamage), Of(EquipmentEnchantments.Kind.SpellFerocity)),
            Boss(Dex, End, Int, .00f, .05f, .02f, ElementR, Of(AtlasStat.FrostDamage), Of(EquipmentEnchantments.Kind.Hamstring), Of(EquipmentEnchantments.Kind.Elementward), Of(EquipmentEnchantments.Kind.Plated), Of(EquipmentEnchantments.Kind.Quickstrike), Of(EquipmentEnchantments.Kind.Precise)),
            Boss(Str, Dex, Int, .02f, -.05f, -.01f, ElementR, Of(AtlasStat.FireDamage), Of(EquipmentEnchantments.Kind.Vicious), Of(EquipmentEnchantments.Kind.Assault), Of(AtlasStat.PeriodicDamage), Of(EquipmentEnchantments.Kind.Haste), Of(AtlasStat.MeleeDamage)),
            Boss(Str, Agi, End, .06f, -.15f, .00f, ElementR, Of(AtlasStat.MeleeDamage), Of(AtlasStat.FireDamage), Of(EquipmentEnchantments.Kind.Quickstrike), Of(EquipmentEnchantments.Kind.Restoring), Of(EquipmentEnchantments.Kind.Assault), Of(EquipmentEnchantments.Kind.Vampiric)),
            Boss(End, Agi, Dex, .02f, -.10f, .05f, ElementR, Of(EquipmentEnchantments.Kind.Plated), Of(EquipmentEnchantments.Kind.Elementward), Of(AtlasStat.Guard), BlockAffix, Of(AtlasStat.FrostDamage), Of(EquipmentEnchantments.Kind.Vitality)),
            Boss(Dex, Str, Cha, .03f, -.10f, .00f, VoidR, Of(EquipmentEnchantments.Kind.Precise), Of(EquipmentEnchantments.Kind.Vicious), Of(EquipmentEnchantments.Kind.Assault), Of(EquipmentEnchantments.Kind.Quickstrike), Of(AtlasStat.Recovery), Of(EquipmentEnchantments.Kind.Haste)),
            Boss(Cha, Wis, Dex, .00f, .20f, -.03f, VoidR, Of(AtlasStat.BuffDuration), Of(AtlasStat.BuffPotency), Of(AtlasStat.AuraPotency), Of(AtlasStat.ManaRegeneration), Of(EquipmentEnchantments.Kind.Spiritual), Of(AtlasStat.CompanionDamage))
        })[mark];

        // Who made a piece says who wears it, so what it adds suits those classes. In the order of the loot groups.
        private static readonly float[][] MakerFocus = new[]
        {
            "S5D3A1E1", "S3E6C1", "W5C2E2A1", "I6A2C1W1", "D5A4C1", "E4W3C2S1", "C4I3W2A1",
            "I6A2C1W1", "D5A4C1", "S3E6C1", "I5W3E2", "W5C2E2A1", "S5D3A1E1", "A5D4S1", "C3I5W2"
        }.Select(code =>
        {
            var made = new float[7];
            for (int i = 0; i < code.Length; i += 2) made["SEDAIWC".IndexOf(code[i])] = (code[i + 1] - '0') / 10f;
            return made;
        }).ToArray();

        // Whole numbers that keep the sum: most of it by the weights, the rest as it was.
        private static int[] Spread(int[] own, float[] weights, float moved)
        {
            int total = own.Sum();
            if (total <= 0) return own;
            float all = weights.Sum();
            var exact = own.Select((value, i) => value * (1f - moved) + total * moved * weights[i] / all).ToArray();
            var made = exact.Select(value => Mathf.Max(0, Mathf.FloorToInt(value))).ToArray();
            foreach (int i in Enumerable.Range(0, own.Length).OrderByDescending(i => exact[i] - made[i]).Take(Math.Max(0, total - made.Sum()))) made[i]++;
            return made;
        }

        private static void Shape(Item item, int tier, float[] attributes, float health, float mana, float armor, float[] resists)
        {
            // At low tiers every point counts, and too little Strength or Dexterity costs a fighter most hits, so less of it
            // moves. Later most attributes come near the Heroic ceiling.
            var a = Spread(new[] { item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha }, attributes, Mathf.Min(.8f, .15f + .08f * tier));
            (item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha) = (a[0], a[1], a[2], a[3], a[4], a[5], a[6]);
            var r = Spread(new[] { item.MR, item.ER, item.PR, item.VR }, resists, .7f);
            (item.MR, item.ER, item.PR, item.VR) = (r[0], r[1], r[2], r[3]);
            // More of one is less of the others: a point of armor is worth ten of health, and one of mana a third.
            float Worth(float hp, float mp, float ac) => hp + mp * .3f + ac * 10f;
            float h = item.HP * (1f + health), m = item.Mana * (1f + mana), c = item.AC * (1f + armor), now = Worth(h, m, c);
            float even = now <= 0f ? 1f : Worth(item.HP, item.Mana, item.AC) / now;
            (item.HP, item.Mana, item.AC) = (Mathf.RoundToInt(h * even), Mathf.RoundToInt(m * even), Mathf.RoundToInt(c * even));
        }

        // Raid armor as it would be without a focus, for comparison.
        private static bool EvenForTest;
        internal static void SetEvenForTest(bool even)
        {
            EvenForTest = even;
            foreach (string id in Resolved.Keys.Where(id => Tables.Any(table => table.Raid && id.StartsWith(table.Prefix, StringComparison.Ordinal))).ToArray()) Resolved.Remove(id);
        }

        private static float[] Mix(float[] one, float[] other, float share) => one.Select((value, i) => value * (1f - share) + other[i] * share).ToArray();

        private static bool Focused(DungeonTable table, int family, Item item) => table.Raid && table.Families[family].Boss && Array.IndexOf(SetSlots, item.RequiredSlot) >= 0;

        private static void ApplyFocus(Item item, DungeonTable table, int family, int tier, int mark)
        {
            if (EvenForTest || !(RaidSets.Of(table.Scene) is RaidSets.Info set)) return;
            var raid = RaidFocusOf(set);
            if (mark < 0) { Shape(item, tier, Mix(raid.Attributes, MakerFocus[family], .5f), raid.Health, raid.Mana, raid.Armor, raid.Resists); return; }
            var boss = BossFocusOf(mark);
            var own = Mix(raid.Attributes, MakerFocus[family], .5f);
            Shape(item, tier, Mix(own, boss.Attributes, .65f), Mathf.Lerp(raid.Health, boss.Health, .65f), Mathf.Lerp(raid.Mana, boss.Mana, .65f), Mathf.Lerp(raid.Armor, boss.Armor, .65f), Mix(raid.Resists, boss.Resists, .65f));
        }

        // Two affixes from what the raid is known for, and the rest from everything else. With a boss's mark, two of the
        // boss's and the rest of the raid's. The same design never has the same mix with another boss's mark or without one.
        private static int[] FocusAffixes(DungeonTable table, int tier, int family, int entry, int mark)
        {
            var taken = new List<int[]>();
            for (int other = -1; ; other++)
            {
                if (other >= 0 && RaidSets.Bosses[other].Scene != table.Scene) continue;
                int[] made;
                int shift = 0;
                do made = FocusMix(table, tier, family, entry, other, shift++); while (taken.Any(one => one.Length == made.Length && !one.Except(made).Any()));
                if (other == mark) return made;
                taken.Add(made);
            }
        }

        private static int[] FocusMix(DungeonTable table, int tier, int family, int entry, int mark, int shift)
        {
            var raid = Array.ConvertAll(RaidFocusOf(RaidSets.Of(table.Scene)).Affixes, affix => Array.IndexOf(AffixPool, affix));
            var first = mark < 0 ? raid : Array.ConvertAll(BossFocusOf(mark).Affixes, affix => Array.IndexOf(AffixPool, affix));
            var second = (mark < 0 ? Enumerable.Range(0, AffixPool.Length) : raid).Except(first).ToArray();
            int more = AffixCount(tier, true) - 2;
            long pairs = Choose(first.Length, 2), rests = Choose(second.Length, more), all = pairs * rests;
            long step = new long[] { 7919, 7927, 7933, 7937, 104729 }.First(prime => Gcd(prime, all) == 1);
            long at = (PieceIndex(table, family, entry, "", all) * step + (Array.IndexOf(Tables, table) * 7919L + tier * 104729L + (mark + 1) * 31L) % all + shift) % all;
            return Unrank(at % pairs, first.Length, 2).Select(i => first[i]).Concat(Unrank(at / pairs, second.Length, more).Select(i => second[i])).ToArray();
        }

        // Which of the raid's own effects a piece with a worn effect or a use has.
        private static int RaidTurn(DungeonTable table, int mark) => !table.Raid ? 0 : RaidSets.Of(table.Scene) is RaidSets.Info set ? (int)set.Set + 1 + (mark < 0 ? 0 : (mark + 1) * 5) : 0;
    }
}
