using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Signature pieces: each tiered dungeon's bosses can drop, at every Heroic Tier, one piece made for each class. Each
    // is of three kinds: a weapon (or shield or off-hand), a piece of armor and a piece of jewelry, so any tier can dress a
    // class. Each carries a build effect that strengthens one part of that class's kit (a Paladin branch, a Reaver role, a Druid
    // keystone kind, a spell school, damage over time, Windblade skills...) plus two stats that class leans on. Each class
    // has eight effects; which one a dungeon's piece carries changes from tier to tier and from dungeon to dungeon, so
    // different dungeons push different builds.
    internal static partial class DungeonLoot
    {
        // Saved in item IDs: at first a tier had one kind per class (300 to 306); the other two kinds follow the pet pieces.
        internal const int SignatureEntry = 300, SignatureMoreEntry = 350, SignatureKinds = 3;
        internal const float SignatureDropChance = .2f, OwnClassSignatureShare = .7f;

        // Append only: a signature's class is saved as its position here.
        internal static readonly string[] SignatureClasses = { "Arcanist", "Bard", "Druid", "Paladin", "Reaver", "Stormcaller", "Windblade" };

        internal enum SigFilter
        {
            School, Periodic, Direct, Physical,
            PaladinArts, PaladinJudgment, PaladinSun, PaladinMoon, PaladinShield,
            ReaverArts, ReaverBuilder, ReaverDetonator, ReaverReaper, ReaverWarden,
            KeystoneAny, KeystoneStrike, KeystoneField, KeystoneCompanion, KeystoneSiphon,
            SkillAll, SkillWeapon, SkillFixed
        }

        internal sealed class Signature
        {
            internal readonly string Title, Covers;
            internal readonly SigFilter Filter;
            internal readonly AtlasStat School;
            internal readonly float Weight;
            internal Signature(string title, SigFilter filter, string covers, AtlasStat school = default, float weight = 1f)
            {
                Title = title; Filter = filter; Covers = covers; School = school; Weight = weight;
            }
        }

        private static Signature S(string title, AtlasStat school, string covers) => new Signature(title, SigFilter.School, covers, school);
        private static Signature F(string title, SigFilter filter, string covers, float weight = 1f) => new Signature(title, filter, covers, default, weight);

        internal static readonly Signature[][] SignatureCatalog =
        {
            new[] // Arcanist
            {
                S("Pyromancer's", AtlasStat.FireDamage, "fire spells"), S("Rimecaller's", AtlasStat.FrostDamage, "frost spells"),
                S("Runebinder's", AtlasStat.ArcaneDamage, "arcane spells"), S("Spellwright's", AtlasStat.MagicDamage, "magic spells"),
                S("Voidtouched", AtlasStat.VoidDamage, "void spells"), F("Smoldering", SigFilter.Periodic, "damage-over-time ticks"),
                F("Battlemage's", SigFilter.Direct, "direct damage spells", .6f), F("Starcaller's", SigFilter.KeystoneStrike, "Strike keystones")
            },
            new[] // Bard
            {
                S("Dirgesinger's", AtlasStat.MagicDamage, "magic spells and songs"), S("Hymnal", AtlasStat.ArcaneDamage, "arcane spells and songs"),
                F("Lingering Verse", SigFilter.Periodic, "damage-over-time ticks"), F("Crescendo", SigFilter.Direct, "direct damage spells", .6f),
                S("Mournful", AtlasStat.VoidDamage, "void spells and songs"), F("Chorus", SigFilter.KeystoneField, "Field keystones"),
                F("Troubadour's", SigFilter.KeystoneCompanion, "Companion keystones"), S("Siren's", AtlasStat.WaterDamage, "water spells and songs")
            },
            new[] // Druid
            {
                F("Thornstrike", SigFilter.KeystoneStrike, "Strike keystones"), F("Wildfield", SigFilter.KeystoneField, "Field keystones"),
                F("Packleader's", SigFilter.KeystoneCompanion, "Companion keystones"), F("Rootdrinker's", SigFilter.KeystoneSiphon, "Siphon keystones"),
                S("Rotweaver's", AtlasStat.PoisonDamage, "poison and rot spells"), S("Stormgrove", AtlasStat.LightningDamage, "lightning and storm spells"),
                S("Moonwell", AtlasStat.MagicDamage, "magic and moon spells"), F("Everbloom", SigFilter.Periodic, "damage-over-time ticks")
            },
            new[] // Paladin
            {
                F("Reckoner's", SigFilter.PaladinJudgment, "Judgment arts"), F("Sunforged", SigFilter.PaladinSun, "sun and dawn arts"),
                F("Moonwarden's", SigFilter.PaladinMoon, "moon and eclipse arts"), F("Bulwark", SigFilter.PaladinShield, "shield arts"),
                F("Crusader's", SigFilter.Physical, "physical arts and spells"), S("Hallowed", AtlasStat.MagicDamage, "holy arts and spells"),
                F("Consecrator's", SigFilter.Periodic, "consecrations and other damage over time"), F("Templar's", SigFilter.PaladinArts, "every Paladin art", .6f)
            },
            new[] // Reaver
            {
                F("Soulsower's", SigFilter.ReaverBuilder, "Builder arts"), F("Detonator's", SigFilter.ReaverDetonator, "Detonator arts"),
                F("Reaper's", SigFilter.ReaverReaper, "Reaper arts"), F("Dreadwarden's", SigFilter.ReaverWarden, "Warden arts"),
                S("Voidmaw", AtlasStat.VoidDamage, "void arts and spells"), S("Bloodbound", AtlasStat.BloodDamage, "blood arts and spells"),
                F("Witherer's", SigFilter.Periodic, "Corruption, afflictions and other damage over time"), F("Harrower's", SigFilter.ReaverArts, "every Reaver art", .6f)
            },
            new[] // Stormcaller
            {
                S("Thunderhead", AtlasStat.LightningDamage, "lightning spells"), S("Tidecaller's", AtlasStat.WaterDamage, "water spells"),
                S("Hailstorm", AtlasStat.FrostDamage, "frost spells"), S("Wildfire", AtlasStat.FireDamage, "fire spells"),
                F("Squall", SigFilter.Periodic, "damage-over-time ticks"), F("Tempest", SigFilter.KeystoneField, "Field keystones"),
                F("Stormbolt", SigFilter.KeystoneStrike, "Strike keystones"), F("Skyfury", SigFilter.Direct, "direct damage spells", .6f)
            },
            new[] // Windblade
            {
                F("Bladedancer's", SigFilter.SkillAll, "every combat skill", .6f), F("Assassin's", SigFilter.SkillWeapon, "weapon-share skills such as Backstab"),
                F("Brawler's", SigFilter.SkillFixed, "fixed-power skills such as Kick and Execute"), F("Duelist's", SigFilter.Physical, "physical spells and arts"),
                S("Venomblade", AtlasStat.PoisonDamage, "poison spells"), S("Hemorrhage", AtlasStat.BloodDamage, "blood spells and bleeds"),
                F("Lacerating", SigFilter.Periodic, "damage-over-time ticks"), F("Windcutter's", SigFilter.KeystoneStrike, "Strike keystones")
            }
        };

        // The two stats each class's signature pieces also carry.
        private static readonly AtlasStat[][] SignatureStats =
        {
            new[] { AtlasStat.CastSpeed, AtlasStat.ManaEfficiency },        // Arcanist
            new[] { AtlasStat.BuffPotency, AtlasStat.AuraPotency },         // Bard
            new[] { AtlasStat.CompanionDamage, AtlasStat.ManaRegeneration }, // Druid
            new[] { AtlasStat.MeleeDamage, AtlasStat.Guard },               // Paladin
            new[] { AtlasStat.VoidDamage, AtlasStat.Regeneration },         // Reaver
            new[] { AtlasStat.LightningDamage, AtlasStat.CastSpeed },       // Stormcaller
            new[] { AtlasStat.MeleeDamage, AtlasStat.Recovery }             // Windblade
        };

        // Gear kinds each class's signature weapon can be.
        private static readonly int[][] SignatureWeapons =
        {
            new[] { 1, 5, 4 }, new[] { 4, 1, 5 }, new[] { 5, 4, 1 }, new[] { TwoHandedBase, 0, ShieldBase, 3 },
            new[] { TwoHandedBase, 0, 3, DaggerBase }, new[] { 1, 2, 5 }, new[] { DaggerBase, 0, 3, 2 }
        };

        internal static bool IsSignature(int entry) => entry >= SignatureEntry && entry < SignatureEntry + SignatureClasses.Length
            || entry >= SignatureMoreEntry && entry < SignatureMoreEntry + (SignatureKinds - 1) * SignatureClasses.Length;
        internal static int SignatureClass(int entry) => entry >= SignatureMoreEntry ? (entry - SignatureMoreEntry) % SignatureClasses.Length : entry - SignatureEntry;
        // 0 is the kind the tier always had.
        private static int SignatureTurn(int entry) => entry >= SignatureMoreEntry ? 1 + (entry - SignatureMoreEntry) / SignatureClasses.Length : 0;
        private static int SignatureEntryOf(int classIndex, int turn) => turn == 0 ? SignatureEntry + classIndex
            : SignatureMoreEntry + (turn - 1) * SignatureClasses.Length + classIndex;
        private static IEnumerable<int> SignatureEntries(int classIndex) => Enumerable.Range(0, SignatureKinds).Select(turn => SignatureEntryOf(classIndex, turn));
        private static IEnumerable<int> AllSignatureEntries => Enumerable.Range(0, SignatureClasses.Length).SelectMany(SignatureEntries);

        // Which of its class's eight effects a dungeon's piece carries at a tier: another for each of the three kinds.
        private static Signature SignatureOf(DungeonTable table, int tier, int classIndex, int turn = 0)
        {
            var catalog = SignatureCatalog[classIndex];
            int index = (Array.IndexOf(Tables, table) * 3 + tier * 5 + classIndex + turn * 3) % catalog.Length;
            return catalog[index];
        }

        internal static int SignaturePercent(Signature signature, int tier) => Mathf.RoundToInt((5 + 2 * tier) * signature.Weight);
        private static int SignatureStatAmount(int tier) => AttunedPrimary(tier);

        // Every boss of a dungeon can drop its signature pieces. Their IDs all use one boss family, so a piece is the same item
        // whichever boss dropped it.
        private static int SignatureFamily(DungeonTable table)
        {
            for (int family = table.Families.Length - 1; family >= 0; family--)
                if (table.Families[family].Boss) return family;
            return table.Families.Length - 1;
        }

        // The first of a tier's three is a weapon on tiers 1, 4, 7 and 10, and armor and jewelry between.
        private static int SignatureGear(DungeonTable table, int tier, int entry)
        {
            int classIndex = SignatureClass(entry), seed = Array.IndexOf(Tables, table) + classIndex;
            switch ((tier - 1 + SignatureTurn(entry)) % 3)
            {
                case 0:
                    var weapons = SignatureWeapons[classIndex];
                    return weapons[((tier - 1) / 3 + seed) % weapons.Length];
                case 1: return ArmorBases[(tier + seed) % ArmorBases.Length];
                default: return JewelryBases[(tier + seed) % JewelryBases.Length];
            }
        }

        private static void ApplySignature(Item item, DungeonTable table, int tier, int visualTier, int entry, int gear, Item template)
        {
            int classIndex = SignatureClass(entry);
            var signature = SignatureOf(table, tier, classIndex, SignatureTurn(entry));
            string className = SignatureClasses[classIndex];
            item.RareItem = true;
            if (templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone))
                item.Classes = everyone.Classes.Where(kind => kind != null && kind.DisplayName == className).ToList();
            var stats = SignatureStats[classIndex];
            item.Lore = item.Lore.Replace($"\nBoss drop · {table.Families[SignatureFamily(table)].Name}", $"\nBoss drop · any boss of {table.Name}");
            item.Lore += $"\n{className} signature · +{SignaturePercent(signature, tier)}% damage with {signature.Covers}"
                + $" · +{SignatureStatAmount(tier)}% {StatName(stats[0])} · +{SignatureStatAmount(tier)}% {StatName(stats[1])}";
        }

        // The signature piece this boss kill drops, if any: usually for the player's own class.
        private static Item RollSignature(DungeonTable table, int tier, Stats player)
        {
            if (UnityEngine.Random.value >= DungeonTwists.SignatureChance(SignatureDropChance)) return null;
            int own = Array.IndexOf(SignatureClasses, player?.CharacterClass?.DisplayName);
            int classIndex = own >= 0 && UnityEngine.Random.value < OwnClassSignatureShare ? own
                : UnityEngine.Random.Range(0, SignatureClasses.Length);
            return Drop(table, SignatureFamily(table), tier, SignatureEntryOf(classIndex, UnityEngine.Random.Range(0, SignatureKinds)));
        }

        // For the live test: how often a boss drops one, and that the three kinds come equally often.
        internal static bool SignatureRollsForTest(int tier, Stats player, int kills, out string text)
        {
            int own = 0;
            var turns = new int[SignatureKinds];
            for (int i = 0; i < kills; i++)
            {
                if (!(RollSignature(Tables[i % Tables.Length], tier, player) is Item item) || !Decode(item.Id, out _, out _, out _, out int entry, out _)) continue;
                turns[SignatureTurn(entry)]++;
                if (SignatureClasses[SignatureClass(entry)] == player.CharacterClass.DisplayName) own++;
            }
            int all = turns.Sum();
            float chance = DungeonTwists.SignatureChance(SignatureDropChance);
            text = $"{kills} boss kills gave {all} signatures ({(float)all / kills:P1}, wanted {chance:P0}), kinds {string.Join("/", turns)}, {(float)own / Math.Max(1, all):P0} for the own class";
            return Mathf.Abs((float)all / kills - chance) < .03f && turns.All(count => count > all * .27f && count < all * .4f) && own > all * .68f;
        }

        internal static Item SignaturePiece(string scene, int tier, int classIndex, int turn = 0)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            return table == null || tier < 1 || tier > table.Tiers.Length ? null : Drop(table, SignatureFamily(table), tier, SignatureEntryOf(classIndex, turn));
        }

        // Equipped signature effects, refreshed with the affixes.
        private static readonly List<(Signature Effect, float Percent)> activeSignatures = new List<(Signature, float)>();
        private static readonly float[] SignatureAtlasTotals = new float[AtlasPassives.Count];

        private static void RefreshSignatures()
        {
            activeSignatures.Clear();
            Array.Clear(SignatureAtlasTotals, 0, SignatureAtlasTotals.Length);
            var slots = GameData.PlayerStats?.MyInv?.EquipmentSlots;
            if (slots == null) return;
            foreach (var slot in slots)
            {
                var item = slot?.MyItem;
                if (item?.Id == null) continue;
                float power = SlotPower(slot);
                if (LevelSignature(item, out int levelClass, out var early))
                {
                    activeSignatures.Add((early, SignaturePercent(early, 0) * power));
                    foreach (var stat in SignatureStats[levelClass]) SignatureAtlasTotals[(int)stat] += SignatureStatAmount(0) * power;
                    continue;
                }
                if (!Decode(EquipmentEnchantments.OriginalId(item), out var table, out _, out int tier, out int entry, out _)) continue;
                if (IsPetGear(entry)) AddPetPiece(tier, entry, power);
                if (!IsSignature(entry)) continue;
                int classIndex = SignatureClass(entry);
                var signature = SignatureOf(table, tier, classIndex, SignatureTurn(entry));
                activeSignatures.Add((signature, SignaturePercent(signature, tier) * power));
                foreach (var stat in SignatureStats[classIndex]) SignatureAtlasTotals[(int)stat] += SignatureStatAmount(tier) * power;
            }
        }

        private static float SignatureAtlasBonus(AtlasStat stat) => SignatureAtlasTotals[(int)stat];

        internal static IEnumerable<(string Name, float Percent)> ActiveSignatureLines(Stats player)
        {
            if (!FusionTestSession.IsActive(player)) return Array.Empty<(string, float)>();
            RefreshAffixes();
            return activeSignatures.GroupBy(one => one.Effect.Covers).Select(group => ("Signature: " + group.Key, group.Sum(one => one.Percent))).ToArray();
        }

        // Extra damage percent from equipped signatures for a spell or art.
        internal static int SignatureSpellBonus(Stats caster, string spellId, bool periodic, AtlasStat? school, GameData.DamageType type)
        {
            if (spellId == null || !FusionTestSession.IsActive(caster)) return 0;
            RefreshAffixes();
            // Every elemental spell, whatever its school.
            float total = type == GameData.DamageType.Elemental ? EquipmentEnchantments.Bonus(caster, EquipmentEnchantments.Kind.Primal) : 0f;
            foreach (var (effect, percent) in activeSignatures)
                if (FusionGameplay.SignatureMatches(effect.Filter, effect.School, spellId, periodic, school, type)) total += percent;
            return Mathf.RoundToInt(total);
        }

        // Extra damage percent from equipped signatures for a combat skill's hit.
        internal static int SignatureSkillBonus(Stats user, Skill skill)
        {
            if (skill == null || !FusionTestSession.IsActive(user)) return 0;
            RefreshAffixes();
            float total = 0;
            foreach (var (effect, percent) in activeSignatures)
                if (effect.Filter == SigFilter.SkillAll
                    || effect.Filter == SigFilter.SkillWeapon && (skill.PercentDmg != 0f || skill.ScaleOffWeapon)
                    || effect.Filter == SigFilter.SkillFixed && skill.PercentDmg == 0f && !skill.ScaleOffWeapon)
                    total += percent;
            return Mathf.RoundToInt(total);
        }
    }

    internal sealed partial class FusionGameplay
    {
        private static readonly string[] SunBranches = { "Sun Herald", "Sunforged", "Dawnkeeper", "Solunarian Covenant", "Chalice Keeper" };
        private static readonly string[] MoonBranches = { "Twin Lights", "Eclipse Watch", "Moon Sentinel", "Astral Litany" };
        private static readonly string[] ShieldBranches = { "Bastion of Soluna", "Shieldbearer", "Vanguard", "Wardkeeper", "Templar" };

        internal static bool SignatureMatches(DungeonLoot.SigFilter filter, AtlasStat wanted, string spellId, bool periodic, AtlasStat? school,
            GameData.DamageType type)
        {
            bool paladin = DecodePaladin(spellId, PaladinSpellPrefix, out var art);
            bool reaver = DecodeReaver(spellId, out var reaverArt);
            bool keystone = Decode(spellId, KeystonePrefix, out int branch, out int node) && node >= 18 && node - 18 < EndStars.GetLength(1);
            Ability ability = keystone ? EndStars[branch, node - 18] : default;
            switch (filter)
            {
                case DungeonLoot.SigFilter.School: return school == wanted;
                case DungeonLoot.SigFilter.Periodic: return periodic;
                case DungeonLoot.SigFilter.Direct: return !periodic;
                case DungeonLoot.SigFilter.Physical: return type == GameData.DamageType.Physical;
                case DungeonLoot.SigFilter.PaladinArts: return paladin;
                case DungeonLoot.SigFilter.PaladinJudgment: return paladin && PaladinArts[(int)art].Name.StartsWith("Judgment", StringComparison.Ordinal);
                case DungeonLoot.SigFilter.PaladinSun: return paladin && Array.IndexOf(SunBranches, PaladinArts[(int)art].Branch) >= 0;
                case DungeonLoot.SigFilter.PaladinMoon: return paladin && Array.IndexOf(MoonBranches, PaladinArts[(int)art].Branch) >= 0;
                case DungeonLoot.SigFilter.PaladinShield: return paladin && Array.IndexOf(ShieldBranches, PaladinArts[(int)art].Branch) >= 0;
                case DungeonLoot.SigFilter.ReaverArts: return reaver;
                case DungeonLoot.SigFilter.ReaverBuilder: return reaver && ReaverRoleOf(reaverArt) == ReaverRole.Builder;
                case DungeonLoot.SigFilter.ReaverDetonator: return reaver && ReaverRoleOf(reaverArt) == ReaverRole.Detonator;
                case DungeonLoot.SigFilter.ReaverReaper: return reaver && ReaverRoleOf(reaverArt) == ReaverRole.Reaper;
                case DungeonLoot.SigFilter.ReaverWarden: return reaver && ReaverRoleOf(reaverArt) == ReaverRole.Warden;
                case DungeonLoot.SigFilter.KeystoneAny: return keystone;
                case DungeonLoot.SigFilter.KeystoneStrike: return keystone && ability == Ability.Strike;
                case DungeonLoot.SigFilter.KeystoneField: return keystone && ability == Ability.Field;
                case DungeonLoot.SigFilter.KeystoneCompanion: return keystone && ability is Ability.Companion or Ability.Summon;
                case DungeonLoot.SigFilter.KeystoneSiphon: return keystone && ability == Ability.Siphon;
                default: return false;
            }
        }
    }
}
