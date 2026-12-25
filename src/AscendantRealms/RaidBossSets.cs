using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Boss marks: a piece of raid armor can also carry the mark of the boss that left it. It is the same piece with "_b" and the
    // boss's number after its saved ID.
    internal static partial class DungeonLoot
    {
        internal const float BossMarkChance = .4f;

        private static bool SplitMark(string id, out string plain, out int mark)
        {
            plain = id; mark = -1;
            int at = id == null ? -1 : id.LastIndexOf("_b", StringComparison.Ordinal);
            if (at < 0 || !Read(id.Substring(at + 2), 0, RaidSets.Bosses.Length - 1, out int found)) return false;
            string start = id.Substring(0, at), scene = RaidSets.Bosses[found].Scene;
            if (!Array.Exists(Tables, table => table.Raid && table.Scene == scene && start.StartsWith(table.Prefix, StringComparison.Ordinal))) return false;
            plain = start; mark = found;
            return true;
        }

        internal static int BossMark(Item item) => item?.Id != null && SplitMark(EquipmentEnchantments.OriginalId(item), out _, out int mark) ? mark : -1;

        private static Item ResolveMarked(ItemDatabase database, string id, string plain, int mark)
        {
            if (!LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var piece = database.GetItemByID(plain);
            if (piece == null || !SetPiece(piece, out _, out _)) return null;
            var item = UnityEngine.Object.Instantiate(piece);
            item.Id = id;
            var look = RaidSets.BossLooks[mark];
            Decode(plain, out var table, out int family, out _, out _, out _);
            // The boss takes the place of the piece's own title: "Frost's Four Winds Armguards".
            item.name = item.ItemName = $"{look.Owner} {piece.ItemName.Replace($" {table.Families[family].Title} ", " ")}";
            item.ItemIcon = KrakengardArt.Marked(id + "_icon", piece.ItemIcon, look.Dark, look.Light) ?? piece.ItemIcon;
            item.ItemPrimaryColor = look.Dark;
            item.ItemSecondaryColor = look.Light;
            item.ItemMetalPrimary = Color.Lerp(piece.ItemMetalPrimary, look.Dark, .75f);
            item.ItemMetalSecondary = look.Light;
            item.ItemMetalDark = Color.Lerp(look.Dark, Color.black, .6f);
            item.ItemLeatherPrimary = Color.Lerp(look.Dark, Color.black, .35f);
            item.ItemLeatherSecondary = Color.Lerp(look.Dark, look.Light, .35f);
            // Worn in the cut of its wearer's class, like the piece itself.
            if (Themed.TryGetValue(plain, out var theme)) Themed[id] = theme;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.Lore = piece.Lore + $"\nMarked by {RaidSets.Bosses[mark].Boss}";
            return Resolved[id] = item;
        }

        internal static bool WornAlikeForTest(Item one, Item other) => new[] { Garb.Plate, Garb.Leather, Garb.Robe }.All(garb =>
        {
            var (a, b) = (CopyFor(one, garb), CopyFor(other, garb));
            return InTheme(other, out _) && a.EquipmentToActivate == b.EquipmentToActivate && a.ShoulderTrimL == b.ShoulderTrimL && b.ItemPrimaryColor == other.ItemPrimaryColor;
        });

        internal static Item Marked(Item piece, int mark) => mark < 0 || mark >= RaidSets.Bosses.Length || !SetPiece(piece, out var set, out _) || set.Scene != RaidSets.Bosses[mark].Scene || BossMark(piece) >= 0
            ? piece : GameData.ItemDB.GetItemByID(FormattableString.Invariant($"{EquipmentEnchantments.OriginalId(piece)}_b{mark}")) ?? piece;

        // What a raid boss leaves, sometimes with its mark.
        internal static void MarkDrops(LootTable loot)
        {
            var npc = loot != null ? loot.GetComponent<NPC>() : null;
            int mark = npc == null || loot.ActualDrops == null ? -1 : RaidSets.MarkOf(npc.gameObject.scene.name, DungeonClear.BossName(npc));
            if (mark < 0) return;
            for (int i = 0; i < loot.ActualDrops.Count; i++)
                if (SetPiece(loot.ActualDrops[i], out _, out _) && UnityEngine.Random.value < BossMarkChance) loot.ActualDrops[i] = Marked(loot.ActualDrops[i], mark);
        }
    }

    // Boss sets, of two and three pieces, and what five raid pieces of one tier add.
    internal static partial class RaidSets
    {
        internal enum Mark { Mother, Bark, Luck, Rush, Rot, Crescent, Counsel, Nadir, Zenith, Faith, Grace, Fourfold, Echo, Frost, Inferno, Flame, Ice, Plan, Song }

        internal sealed class BossSet
        {
            internal Mark Mark;
            internal string Scene, Boss, Name, Two;
            internal Action<Action<AtlasStat, float>, Action<EquipmentEnchantments.Kind, float>, float> Give;
            internal Func<float, string> Three;
        }

        internal const float MotherHeal = .2f, MotherEvery = 30f, BarkWard = .08f, BarkShare = .6f, RushMore = .15f, RotShare = .35f, CrescentShare = .6f, CrescentEvery = 8f,
            CounselMore = .08f, CounselMana = .15f, CounselEvery = 45f, HalfMore = .1f, TwinMore = .04f, FaithLess = .35f, FaithEvery = 8f, GraceShare = .6f, FourfoldStep = .03f,
            EchoChance = .2f, EchoShare = .4f, FrostShare = .55f, FrostSlow = 1.5f, InfernoShare = .9f, InfernoEvery = 12f, FlameShare = .06f, IceWard = .08f, IceEvery = 12f, PlanMore = .2f, PlanEvery = 15f, SongMore = .1f;
        internal const int BarkNeeded = 8, LuckNeeded = 7, RushNeeded = 25, GraceNeeded = 4, FrostNeeded = 10, PlanHits = 5;

        private static BossSet Boss(Mark mark, string scene, string boss, string name, string two, Action<Action<AtlasStat, float>, Action<EquipmentEnchantments.Kind, float>, float> give, Func<float, string> three) =>
            new BossSet { Mark = mark, Scene = scene, Boss = boss, Name = name, Two = two, Give = give, Three = three };

        // Saved on items by their number here: add at the end only.
        internal static readonly BossSet[] Bosses =
        {
            Boss(Mark.Mother, "PlaneOfFernalla", "Fernalla, Goddess of Nature", "Mother's Embrace", "+{0}% healing, +{1}% health", (atlas, enchant, power) => { atlas(AtlasStat.Healing, 6f * power); atlas(AtlasStat.Health, 4f * power); },
                power => $"Below half health, you heal {P(MotherHeal * power)} over 5 seconds. Once every {N(MotherEvery)} seconds."),
            Boss(Mark.Bark, "PlaneOfFernalla", "Arbor", "Living Bark", "+{0}% armor", (atlas, enchant, power) => atlas(AtlasStat.Armor, 8f * power),
                power => $"Hits you take grow bark. The {BarkNeeded}th bursts: a ward of {P(BarkWard * power)} of your health, and splinters for {P(BarkShare * power)} of your usual hit on every enemy near you."),
            Boss(Mark.Luck, "PlaneOfFernalla", "Jinx", "Jinx's Luck", "+{0}% critical chance", (atlas, enchant, power) => { enchant(EquipmentEnchantments.Kind.Precise, 3f * power); enchant(EquipmentEnchantments.Kind.SpellPrecision, 3f * power); },
                power => $"Every {LuckNeeded}th hit plays a trick: it strikes again for {P(power)}, heals you {P(.04f * power)}, or makes your keystones ready {N(4f * power)} seconds sooner."),
            Boss(Mark.Rush, "PlaneOfFernalla", "Sprinkles", "Sprinkles' Rush", "+{0}% pet damage, +{1}% cast speed", (atlas, enchant, power) => { atlas(AtlasStat.CompanionDamage, 6f * power); atlas(AtlasStat.CastSpeed, 3f * power); },
                power => $"Defeating an enemy, or every {RushNeeded}th hit, starts a rush: you and your companions deal {P(RushMore * power)} more for 6 seconds."),
            Boss(Mark.Rot, "PlaneOfFernalla", "Xjeris", "Spreading Blight", "+{0}% damage over time", (atlas, enchant, power) => atlas(AtlasStat.PeriodicDamage, 6f * power),
                power => $"Your damage over time also harms one other enemy near, for {P(RotShare * power)}. With no other, the same one for {P(RotShare * .4f * power)}."),
            Boss(Mark.Crescent, "PlaneOfSoluna", "Soluna", "Falling Crescent", "+{0}% spell damage", (atlas, enchant, power) => atlas(AtlasStat.SpellDamage, 5f * power),
                power => $"Every {N(CrescentEvery)} seconds, a hit of yours calls down a crescent: {P(CrescentShare * power)} of that hit on every enemy near it."),
            Boss(Mark.Counsel, "PlaneOfSoluna", "Khorso, Soluna's Advisor", "Wise Counsel", "+{0}% mana cost reduction", (atlas, enchant, power) => atlas(AtlasStat.ManaEfficiency, 5f * power),
                power => $"Above 70% mana you deal {P(CounselMore * power)} more. Below 20%, you regain {P(CounselMana * power)}, once every {N(CounselEvery)} seconds."),
            Boss(Mark.Nadir, "PlaneOfSoluna", "Nadir", "Nadir", "+{0}% melee and spell damage", (atlas, enchant, power) => { atlas(AtlasStat.MeleeDamage, 3f * power); atlas(AtlasStat.SpellDamage, 3f * power); },
                power => $"You deal {P(HalfMore * power)} more to enemies below half health. Two pieces of Zenith as well: {P(TwinMore)} more to all."),
            Boss(Mark.Zenith, "PlaneOfSoluna", "Zenith", "Zenith", "+{0}% melee and spell damage", (atlas, enchant, power) => { atlas(AtlasStat.MeleeDamage, 3f * power); atlas(AtlasStat.SpellDamage, 3f * power); },
                power => $"You deal {P(HalfMore * power)} more to enemies above half health. Two pieces of Nadir as well: {P(TwinMore)} more to all."),
            Boss(Mark.Faith, "PlaneOfSoluna", "Animation of Faith", "Unshaken Faith", "+{0}% damage reduction", (atlas, enchant, power) => atlas(AtlasStat.Guard, 3f * power),
                power => $"A blow of more than 15% of your health does {P(FaithLess * power)} less. Once every {N(FaithEvery)} seconds."),
            Boss(Mark.Grace, "PlaneOfSoluna", "Animation of Grace", "Radiant Grace", "+{0}% healing", (atlas, enchant, power) => atlas(AtlasStat.Healing, 7f * power),
                power => $"Every {GraceNeeded}th time you are healed, light strikes the enemies near you for {P(GraceShare * power)} of your usual hit."),
            Boss(Mark.Fourfold, "PlaneOfBrax", "Brax, God of Elements", "Fourfold Might", "+{0}% melee and spell damage", (atlas, enchant, power) => { atlas(AtlasStat.MeleeDamage, 3f * power); atlas(AtlasStat.SpellDamage, 3f * power); },
                power => $"Each hit of another kind than the last, such as weapon, magic or poison, makes you deal {P(FourfoldStep * power)} more, up to four times, for 6 seconds."),
            Boss(Mark.Echo, "PlaneOfBrax", "Elementalist Mizuki", "Mizuki's Echo", "+{0}% spell critical chance", (atlas, enchant, power) => enchant(EquipmentEnchantments.Kind.SpellPrecision, 5f * power),
                power => $"Your spell hits have a {P(EchoChance)} chance to strike again for {P(EchoShare * power)}."),
            Boss(Mark.Frost, "PlaneOfBrax", "Frost", "Heart of Frost", "+{0}% armor, +{1}% frost damage", (atlas, enchant, power) => { atlas(AtlasStat.Armor, 4f * power); atlas(AtlasStat.FrostDamage, 8f * power); },
                power => $"Your hits chill. The {FrostNeeded}th on an enemy shatters the ice: {P(FrostShare * power)} of the hit on every enemy near it, which is slowed by {P(FrostSlow - 1f)} for 3 seconds."),
            Boss(Mark.Inferno, "PlaneOfBrax", "Inferno", "Heart of Inferno", "+{0}% melee damage, +{1}% fire damage", (atlas, enchant, power) => { atlas(AtlasStat.MeleeDamage, 3f * power); atlas(AtlasStat.FireDamage, 8f * power); },
                power => $"Enemies you defeat explode for {P(InfernoShare * power)} of your usual hit. Every {N(InfernoEvery)} seconds, a hit of yours erupts for half of that."),
            Boss(Mark.Flame, "PlaneOfBrax", "Warder of Flame", "Warder's Flame", "+{0}% melee damage", (atlas, enchant, power) => atlas(AtlasStat.MeleeDamage, 5f * power),
                power => $"Being hit wreathes you in flame for 4 seconds, burning the enemies near you for {P(FlameShare * power)} of your usual hit every second."),
            Boss(Mark.Ice, "PlaneOfBrax", "Warder of Ice", "Warder's Ice", "+{0}% armor, +{1}% damage reduction", (atlas, enchant, power) => { atlas(AtlasStat.Armor, 4f * power); atlas(AtlasStat.Guard, 2f * power); },
                power => $"Being hit freezes over: a ward of {P(IceWard * power)} of your health, once every {N(IceEvery)} seconds."),
            Boss(Mark.Plan, "PlaneOfVitheo", "Vitheo the Tactician", "Battle Plan", "+{0}% critical chance", (atlas, enchant, power) => { enchant(EquipmentEnchantments.Kind.Precise, 3f * power); enchant(EquipmentEnchantments.Kind.SpellPrecision, 3f * power); },
                power => $"Every {N(PlanEvery)} seconds, your hit exposes its target: your next {PlanHits} hits on it deal {P(PlanMore * power)} more."),
            Boss(Mark.Song, "PlaneOfVitheo", "The Skald", "The Skald's Song", "+{0}% mana regeneration, +{1}% buff duration", (atlas, enchant, power) => { atlas(AtlasStat.ManaRegeneration, 5f * power); atlas(AtlasStat.BuffDuration, 8f * power); },
                power => $"Three different spells or keystones in a row become a song: you, your companions and your group deal {P(SongMore * power)} more for 10 seconds.")
        };

        // What each boss's pieces are called and coloured, in the order of the list above.
        private static (string Owner, Color Dark, Color Light) Look(string owner, int dark, int light) => (owner, Shade(dark), Shade(light));
        internal static readonly (string Owner, Color Dark, Color Light)[] BossLooks =
        {
            Look("Fernalla's", 0xD0708F, 0xFFF0D8), Look("Arbor's", 0x74481F, 0xD9B26A), Look("Jinx's", 0x7A35B8, 0xB8FF6A), Look("Sprinkles'", 0xFF5FA8, 0x9FF4FF), Look("Xjeris'", 0x2E3A10, 0xC8F000),
            Look("Soluna's", 0xEFE4CC, 0xFFB93A), Look("Khorso's", 0x147078, 0x9CF5E6), Look("Nadir's", 0x26164A, 0xA070FF), Look("Zenith's", 0xD99A18, 0xFFF8D0), Look("Faith's", 0xA82848, 0xFFDCE6), Look("Grace's", 0x4FB07A, 0xEEFFF2),
            Look("Brax's", 0x5A30B8, 0xFFB03A), Look("Mizuki's", 0x1C50D0, 0x90E0FF), Look("Frost's", 0x78BCE8, 0xF6FDFF), Look("Inferno's", 0x2A1410, 0xFF6A10), Look("Flame Warder's", 0xE08A00, 0xFFF2A0), Look("Ice Warder's", 0x4C6472, 0xC0FFFF),
            Look("Vitheo's", 0x24388C, 0xFFD45A), Look("The Skald's", 0x1A7050, 0xFFE4A0)
        };

        internal static int MarkOf(string scene, string boss) => Array.FindIndex(Bosses, one => one.Scene == scene && one.Boss == boss);

        internal static string TwoText(BossSet set, float power)
        {
            var amounts = new List<float>();
            set.Give((_, amount) => amounts.Add(amount), (_, amount) => amounts.Add(amount), power);
            return string.Format(CultureInfo.InvariantCulture, set.Two, amounts.Select(amount => (object)N(amount)).ToArray());
        }

        // --- Worn ----------------------------------------------------------------------------------------------------------------

        private static readonly int[][] marked = Enumerable.Range(0, Bosses.Length).Select(_ => new int[0]).ToArray();
        private static bool anyMark;
        // The highest tier of which five pieces of a raid are worn.
        private static readonly int[] whole = new int[4];
        internal static (Mark Mark, int Count, int Tier)[] MarksForTest;
        internal static int WholeTier(Set set) { Refresh(); return whole[(int)set]; }
        internal static int MarkCount(Mark mark) { Refresh(); return marked[(int)mark].Length; }
        internal static int MarkTier(Mark mark, int need) { Refresh(); var worn = marked[(int)mark]; return worn.Length < need ? 0 : worn[need - 1]; }
        private static float Boss(Mark mark) => anyMark ? Strength(MarkTier(mark, 3)) : 0f;
        private static bool Has(Mark mark) => Boss(mark) > 0f;

        private static void ReadMarks()
        {
            for (int i = 0; i < marked.Length; i++)
            {
                int mark = i;
                marked[i] = MarksForTest != null ? MarksForTest.Where(one => (int)one.Mark == mark).SelectMany(one => Enumerable.Repeat(one.Tier, one.Count)).ToArray()
                    : wornItems.Where(item => item != null && DungeonLoot.BossMark(item) == mark).Select(DungeonLoot.ItemTier).OrderByDescending(tier => tier).ToArray();
            }
            anyMark = marked.Any(worn => worn.Length > 1);
            for (int i = 0; i < whole.Length; i++) whole[i] = tiers[i].GroupBy(tier => tier).Where(group => group.Count() >= 5).Select(group => group.Key).DefaultIfEmpty(0).Max();
        }

        private static void AddMarkTotals(float[] atlas, float[] enchant)
        {
            foreach (var set in Bosses)
            {
                float power = Strength(MarkTier(set.Mark, 2));
                if (power > 0f) set.Give((stat, amount) => atlas[(int)stat] += amount, (kind, amount) => enchant[(int)kind] += amount, power);
            }
        }

        private static IEnumerable<string> DescribeMark(Item item, int tier)
        {
            int mark = DungeonLoot.BossMark(item);
            if (mark < 0) yield break;
            var set = Bosses[mark];
            yield return Tag($"{set.Name} · {MarkCount(set.Mark)} of 3 worn", Of(set.Scene));
            foreach (int need in new[] { 2, 3 })
            {
                int at = MarkTier(set.Mark, need);
                float power = Strength(at > 0 ? at : tier);
                yield return TooltipColors.Tag($"{need} marked: {(need == 2 ? TwoText(set, power) : set.Three(power))}", at > 0 ? TooltipColors.Plain : "7C8092");
            }
        }

        // --- State -----------------------------------------------------------------------------------------------------------------

        private static int bark, luck, rush, grace, kinds, exposed;
        private static float motherAt, barkAt, rushUntil, crescentAt, counselAt, faithAt, kindUntil, echoAt, infernoAt, flameUntil, flameAt, iceAt, planAt, planUntil, songUntil, graceAt, rotAt;
        private static GameData.DamageType lastKind;
        private static Character planned;
        private static readonly List<string> verses = new List<string>();
        private static readonly Dictionary<Character, int> chill = new Dictionary<Character, int>();
        private static readonly Dictionary<Character, float> frozen = new Dictionary<Character, float>();
        // What a tier's version gives for a while.
        private static float surgeUntil, surge, shieldUntil, shield, riderAt;
        internal static int Riders;
        internal static float SongForTest => Mathf.Max(0f, songUntil - Time.time);

        private static void ClearMarks(bool ready)
        {
            bark = luck = rush = grace = kinds = exposed = 0;
            rushUntil = kindUntil = flameUntil = planUntil = songUntil = surgeUntil = shieldUntil = riderAt = barkAt = rotAt = graceAt = echoAt = flameAt = 0f;
            planned = null;
            verses.Clear(); chill.Clear(); frozen.Clear();
            // Long recharges last from one area to the next.
            if (ready) motherAt = crescentAt = counselAt = faithAt = infernoAt = iceAt = planAt = 0f;
        }

        // How much more a hit of the player, a companion or a group member deals.
        private static float MarkFactor(Character target, Character attacker, bool mine)
        {
            float more = 0f;
            if (Time.time < surgeUntil) more += surge;
            if (!anyMark) return more;
            if (Time.time < rushUntil) more += RushMore * Boss(Mark.Rush);
            if (Time.time < songUntil) more += SongMore * Boss(Mark.Song);
            if (!mine) return more;
            var stats = target.MyStats;
            bool low = stats != null && stats.CurrentHP * 2L < stats.CurrentMaxHP;
            more += HalfMore * Boss(low ? Mark.Nadir : Mark.Zenith);
            if (MarkTier(Mark.Nadir, 2) > 0 && MarkTier(Mark.Zenith, 2) > 0) more += TwinMore;
            var me = GameData.PlayerStats;
            if (Has(Mark.Counsel) && me.CurrentMana > me.GetCurrentMaxMana() * .7f) more += CounselMore * Boss(Mark.Counsel);
            if (Time.time < kindUntil) more += FourfoldStep * kinds * Boss(Mark.Fourfold);
            if (exposed > 0 && target == planned && Time.time < planUntil) more += PlanMore * Boss(Mark.Plan);
            return more;
        }

        private static bool Singing(Character attacker) => anyMark && Time.time < songUntil && attacker != null && GameData.GroupMembers != null
            && GameData.GroupMembers.Any(member => member?.MyAvatar != null && (member.MyAvatar.gameObject == attacker.gameObject || attacker.Master != null && attacker.Master.gameObject == member.MyAvatar.gameObject));

        // How much of a blow on the player is left.
        private static float Softened(int damage)
        {
            float left = Time.time < shieldUntil ? 1f - shield : 1f;
            if (Has(Mark.Faith) && Time.time >= faithAt && damage > GameData.PlayerStats.CurrentMaxHP * .15f)
            {
                faithAt = Time.time + FaithEvery;
                left *= 1f - FaithLess * Boss(Mark.Faith);
                KeystoneVisuals.Ring(Chest(Me), 1.3f, Of(Set.Moon).Light);
            }
            return left;
        }

        private static void Burst(Vector3 at, float reach, int damage, GameData.DamageType type, string name, Character except = null)
        {
            foreach (var one in Around(at, reach, except)) Strike(one, damage, type, name);
        }

        private static void MarkHit(Character me, Character target, GameData.DamageType type, int lost, bool mine, bool periodic)
        {
            if (!anyMark) return;
            var at = target.transform.position;
            bool fell = target.MyStats.CurrentHP <= 0;
            if (Has(Mark.Rush) && Time.time >= rushUntil && (++rush >= RushNeeded || fell))
            { rush = 0; rushUntil = Time.time + 6f; TierBossMechanics.Announce("Sugar rush", new Color(1f, .6f, .85f)); }
            if (periodic && Has(Mark.Rot) && Time.time >= rotAt)
            {
                rotAt = Time.time + .1f;
                var other = Around(at, 8f, target).FirstOrDefault();
                int damage = Part(lost, RotShare * (other == null ? .4f : 1f) * Boss(Mark.Rot));
                After(.05f, () => Strike(other ?? target, damage, GameData.DamageType.Poison, "Spreading Blight"));
            }
            // An enemy defeated by a burn explodes too.
            if (fell && Has(Mark.Inferno) && usual > 0f)
            {
                int blast = Part(usual, InfernoShare * Boss(Mark.Inferno));
                After(.1f, () => { KeystoneVisuals.GroundPulse(at, new Color(1f, .42f, .12f), 4f, KeystoneParticles.Motion.Embers); Burst(at, 6f, blast, GameData.DamageType.Elemental, "Heart of Inferno"); });
            }
            if (!mine || periodic || lost < strong * .1f) return;
            if (Has(Mark.Luck) && ++luck >= LuckNeeded)
            {
                luck = 0;
                float power = Boss(Mark.Luck);
                int trick = TrickForTest ?? UnityEngine.Random.Range(0, 3);
                After(.12f, () =>
                {
                    if (trick == 0) Strike(target, Part(lost, power), type, "Jinx's Luck");
                    else if (trick == 1) Heal(.04f * power);
                    else FusionGameplay.BoonShiftAll(-4f * power);
                    KeystoneVisuals.Ring(Chest(me), 1f, new Color(.95f, .55f, 1f));
                });
            }
            if (Has(Mark.Crescent) && Time.time >= crescentAt)
            {
                crescentAt = Time.time + CrescentEvery;
                int damage = Part(lost, CrescentShare * Boss(Mark.Crescent));
                KeystoneVisuals.FallingStar(at, Of(Set.Moon).Light, .35f);
                After(.35f, () => Burst(at, 5f, damage, GameData.DamageType.Magic, "Falling Crescent"));
            }
            if (Has(Mark.Fourfold))
            {
                if (Time.time >= kindUntil) kinds = 0;
                if (type != lastKind) { kinds = Math.Min(4, kinds + 1); kindUntil = Time.time + 6f; }
                lastKind = type;
            }
            if (Has(Mark.Echo) && type != GameData.DamageType.Physical && Time.time >= echoAt && UnityEngine.Random.value < (EchoAlwaysForTest ? 1f : EchoChance))
            {
                echoAt = Time.time + .5f;
                int damage = Part(lost, EchoShare * Boss(Mark.Echo));
                After(.25f, () => { if (target != null) KeystoneVisuals.Ring(Chest(target), 1.1f, Of(Set.Winds).Light); Strike(target, damage, type, "Mizuki's Echo"); });
            }
            if (Has(Mark.Frost))
            {
                chill.TryGetValue(target, out int cold);
                if (++cold >= FrostNeeded)
                {
                    cold = 0;
                    int damage = Part(lost, FrostShare * Boss(Mark.Frost));
                    foreach (var one in Around(at, 5f)) frozen[one] = Time.time + 3f;
                    KeystoneVisuals.GroundPulse(at, new Color(.55f, .85f, 1f), 3.5f, KeystoneParticles.Motion.Ice);
                    After(.1f, () => Burst(at, 5f, damage, GameData.DamageType.Elemental, "Heart of Frost"));
                }
                chill[target] = cold;
            }
            if (Has(Mark.Inferno) && !fell && Time.time >= infernoAt)
            {
                infernoAt = Time.time + InfernoEvery;
                int damage = Part(usual, InfernoShare * .5f * Boss(Mark.Inferno));
                After(.1f, () => { KeystoneVisuals.GroundPulse(at, new Color(1f, .42f, .12f), 3f, KeystoneParticles.Motion.Embers); Burst(at, 6f, damage, GameData.DamageType.Elemental, "Eruption"); });
            }
            if (Has(Mark.Plan))
            {
                if (exposed > 0 && target == planned && Time.time < planUntil) exposed--;
                else if (Time.time >= planAt)
                { planAt = Time.time + PlanEvery; planUntil = Time.time + 10f; planned = target; exposed = PlanHits; KeystoneVisuals.Ring(Chest(target), 1.6f, Of(Set.Legion).Light); }
            }
        }
        internal static int? TrickForTest;
        internal static bool EchoAlwaysForTest;

        private static void MarkHurt(Character me, int lost)
        {
            if (!anyMark || lost <= 0 || me.MyStats.CurrentHP <= 0) return;
            var stats = me.MyStats;
            if (Has(Mark.Mother) && Time.time >= motherAt && stats.CurrentHP * 2L < stats.CurrentMaxHP)
            {
                motherAt = Time.time + MotherEvery;
                float share = MotherHeal * Boss(Mark.Mother) / 5f;
                for (int i = 0; i < 5; i++) After(.3f + i, () => Heal(share));
                KeystoneVisuals.GroundPulse(me.transform.position, Of(Set.Forest).Dark, 2.5f, KeystoneParticles.Motion.Leaves);
                TierBossMechanics.Announce("Mother's Embrace", Of(Set.Forest).Light);
            }
            if (Has(Mark.Bark) && Time.time >= barkAt)
            {
                barkAt = Time.time + .25f;
                if (++bark >= BarkNeeded)
                {
                    bark = 0;
                    float power = Boss(Mark.Bark);
                    After(0f, () =>
                    {
                        FusionGameplay.BoonWard(Mathf.RoundToInt(stats.CurrentMaxHP * BarkWard * power), Mathf.RoundToInt(stats.CurrentMaxHP * CycleWardMost), "Living Bark");
                        KeystoneVisuals.GroundPulse(me.transform.position, Of(Set.Forest).Dark, 4f, KeystoneParticles.Motion.Leaves);
                        if (usual > 0f) Burst(me.transform.position, 6f, Part(usual, BarkShare * power), GameData.DamageType.Physical, "Living Bark");
                    });
                }
            }
            if (Has(Mark.Flame)) { if (Time.time >= flameUntil) flameAt = Time.time + .5f; flameUntil = Time.time + 4f; }
            if (Has(Mark.Ice) && Time.time >= iceAt)
            {
                iceAt = Time.time + IceEvery;
                int ward = Mathf.RoundToInt(stats.CurrentMaxHP * IceWard * Boss(Mark.Ice)), most = Mathf.RoundToInt(stats.CurrentMaxHP * CycleWardMost);
                After(0f, () => { FusionGameplay.BoonWard(ward, most, "Warder's Ice"); KeystoneVisuals.GroundPulse(me.transform.position, new Color(.55f, .85f, 1f), 2f, KeystoneParticles.Motion.Ice); });
            }
        }

        internal static void Healed(Stats stats, int amount)
        {
            if (stats != GameData.PlayerStats || amount < stats.CurrentMaxHP / 200 || scene == 0 || !GameData.InCombat || !Has(Mark.Grace) || Time.time < graceAt || usual <= 0f) return;
            graceAt = Time.time + .5f;
            if (++grace < GraceNeeded) return;
            grace = 0;
            int damage = Part(usual, GraceShare * Boss(Mark.Grace));
            After(.05f, () => { KeystoneVisuals.Wave(Me.transform.position + Vector3.up * .5f, 6f, Of(Set.Moon).Light, .2f, .5f); Burst(Me.transform.position, 7f, damage, GameData.DamageType.Magic, "Radiant Grace"); });
        }

        // The Skald: what was used, one after the other.
        internal static void Verse(string name)
        {
            if (scene == 0 || string.IsNullOrEmpty(name) || !Watching || !Has(Mark.Song)) return;
            if (verses.Contains(name)) verses.Clear();
            verses.Add(name);
            if (verses.Count < 3) return;
            verses.Clear();
            songUntil = Time.time + 10f;
            TierBossMechanics.Announce("The Skald's Song", Of(Set.Legion).Light);
            KeystoneVisuals.Wave(Me.transform.position + Vector3.up * .5f, 5f, Of(Set.Legion).Light, .2f, .7f);
        }

        internal static void InstallMarks()
        {
            var harmony = new Harmony("com.abewlb44.ascendantrealms.raid-boss-sets");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(RaidSets), nameof(SpellDone)));
        }
        private static void SpellDone(Spell ___spell, CastSpell ___SpellSource)
        {
            if (___spell != null && ___SpellSource != null && Me != null && ___SpellSource.gameObject == Me.gameObject) Verse(___spell.SpellName);
        }

        private static void TickMarks(Character me)
        {
            if (!anyMark) return;
            if (Time.time < flameUntil && Time.time >= flameAt && Has(Mark.Flame) && usual > 0f)
            {
                flameAt = Time.time + 1f;
                KeystoneVisuals.GroundPulse(me.transform.position, new Color(1f, .42f, .12f), 3.5f, KeystoneParticles.Motion.Embers);
                Burst(me.transform.position, 5f, Part(usual, FlameShare * Boss(Mark.Flame)), GameData.DamageType.Elemental, "Warder's Flame");
            }
            var stats = me.MyStats;
            if (Has(Mark.Counsel) && Time.time >= counselAt && me.Alive && stats.CurrentMana < stats.GetCurrentMaxMana() * .2f)
            {
                counselAt = Time.time + CounselEvery;
                stats.CurrentMana = Math.Min(stats.GetCurrentMaxMana(), stats.CurrentMana + Mathf.RoundToInt(stats.GetCurrentMaxMana() * CounselMana * Boss(Mark.Counsel)));
                TierBossMechanics.Announce("Wise Counsel", Of(Set.Moon).Light);
            }
        }

        private static void ForgetFoes()
        {
            foreach (var gone in chill.Keys.Where(foe => foe == null || !foe.Alive).ToArray()) chill.Remove(gone);
            foreach (var gone in frozen.Where(pair => pair.Key == null || pair.Value < Time.time).Select(pair => pair.Key).ToArray()) frozen.Remove(gone);
        }

        private static IEnumerable<string> MarkStatus()
        {
            if (Time.time < surgeUntil) yield return $"+{N(surge * 100f)}% damage";
            if (Time.time < shieldUntil) yield return $"-{N(shield * 100f)}% damage taken";
            if (!anyMark) yield break;
            if (Has(Mark.Bark)) yield return $"Bark {bark}/{BarkNeeded}";
            if (Time.time < rushUntil && Has(Mark.Rush)) yield return "Rush";
            if (Has(Mark.Frost) && GameData.PlayerControl?.CurrentTarget is Character target && target != null && chill.TryGetValue(target, out int cold)) yield return $"Chill {cold}/{FrostNeeded}";
            if (Has(Mark.Fourfold) && Time.time < kindUntil) yield return $"Might {kinds}/4";
            if (Has(Mark.Song)) yield return Time.time < songUntil ? "Song" : $"Verse {verses.Count}/3";
        }

        // --- The versions of each tier --------------------------------------------------------------------------------------------------

        // What happens besides, when a set's moment comes: a bloom, a full moon, the fourth wind, a new soldier.
        internal enum Rider { Heal, Ward, Mana, Slow, Burn, Strike, Again, Surge, Shield, Recharge, Start, Pets, Wider, More }

        private static readonly (Rider Kind, float Amount)[][] Versions =
        {
            new[] { (Rider.Heal, .02f), (Rider.Slow, 3f), (Rider.Ward, .03f), (Rider.Pets, .06f), (Rider.Start, 1f), (Rider.Burn, .4f), (Rider.Mana, .04f), (Rider.Wider, 1.5f), (Rider.Again, .5f), (Rider.Surge, .12f) },
            new[] { (Rider.Mana, .05f), (Rider.Strike, .5f), (Rider.Recharge, 2f), (Rider.Heal, .05f), (Rider.Shield, .08f), (Rider.Start, 1f), (Rider.Surge, .1f), (Rider.Ward, .08f), (Rider.Slow, 5f), (Rider.Strike, 1f) },
            new[] { (Rider.Burn, .4f), (Rider.Slow, 3f), (Rider.Strike, .4f), (Rider.Burn, .7f), (Rider.Heal, .04f), (Rider.Strike, .6f), (Rider.Start, 1f), (Rider.Recharge, 3f), (Rider.Shield, .1f), (Rider.Surge, .14f) },
            new[] { (Rider.Start, 2f), (Rider.Ward, .06f), (Rider.Strike, .8f), (Rider.Shield, .08f), (Rider.Surge, .1f), (Rider.Heal, .1f), (Rider.Shield, .14f), (Rider.Recharge, 5f), (Rider.Strike, 1.1f), (Rider.More, 1f) }
        };
        private const float RiderEvery = 4f;

        internal static (Rider Kind, float Amount) Version(Set set, int tier) => Versions[(int)set][Mathf.Clamp(tier, 1, 10) - 1];
        internal static string VersionName(Set set, int tier) => DungeonLoot.RaidTierName(Of(set).Scene, tier);
        private static string Moment(Set set) => set switch { Set.Forest => "A bloom", Set.Moon => "A full moon", Set.Winds => "The fourth wind", _ => "A new soldier" };

        internal static string VersionText(Set set, int tier)
        {
            var (kind, amount) = Version(set, tier);
            string moment = Moment(set), of = set == Set.Forest ? "of its damage" : "of your usual hit";
            return kind switch
            {
                Rider.Heal => $"{moment} also heals you {P(amount)}.",
                Rider.Ward => $"{moment} also wards you for {P(amount)} of your health.",
                Rider.Mana => $"{moment} also restores {P(amount)} of your mana.",
                Rider.Slow => $"{moment} also slows the enemies near by {P(CycleSlow - 1f)} for {N(amount)} seconds.",
                Rider.Burn => $"{moment} also burns the enemies near for {P(amount)} {of} over 3 seconds.",
                Rider.Strike => $"{moment} also strikes the enemies near for {P(amount)} of your usual hit.",
                Rider.Again => $"{moment} blooms once more a second later, for {P(amount)}.",
                Rider.Surge => $"{moment} also makes you and your companions deal {P(amount)} more for 6 seconds.",
                Rider.Shield => $"{moment} also makes you take {P(amount)} less damage for 8 seconds.",
                Rider.Recharge => $"{moment} also makes your keystones ready {N(amount)} seconds sooner.",
                Rider.Pets => $"{moment} also heals your companions {P(amount)} and speeds them up.",
                Rider.Wider => $"Blooms reach half as far again.",
                Rider.More => "One more soldier can fight beside you.",
                _ => set switch { Set.Forest => "A bloom leaves a seed on its target.", Set.Moon => "The moon starts one turn further.", Set.Winds => "The cycle starts at its second wind.", _ => $"A new soldier leaves you {N(amount)} Valor." }
            };
        }

        private static bool Riding(Set set, Rider kind, out float amount)
        {
            amount = 0f;
            int tier = WholeTier(set);
            if (tier == 0) return false;
            var version = Version(set, tier);
            amount = version.Amount;
            return version.Kind == kind;
        }
        private static int StartOf(Set set) => Riding(set, Rider.Start, out float amount) ? (int)amount : 0;

        // "damage" is what the moment itself dealt to each, or would have.
        private static void Ride(Set set, Vector3 at, float reach, int damage, Action again = null)
        {
            int tier = WholeTier(set);
            if (tier == 0) return;
            var (kind, amount) = Version(set, tier);
            if (kind == Rider.Start || kind == Rider.Wider || kind == Rider.More || Time.time < riderAt) return;
            riderAt = Time.time + RiderEvery;
            Riders++;
            var stats = GameData.PlayerStats;
            string name = VersionName(set, tier);
            switch (kind)
            {
                case Rider.Heal: Heal(amount); break;
                case Rider.Ward: FusionGameplay.BoonWard(Mathf.RoundToInt(stats.CurrentMaxHP * amount), Mathf.RoundToInt(stats.CurrentMaxHP * CycleWardMost), name); break;
                case Rider.Mana: stats.CurrentMana = Math.Min(stats.GetCurrentMaxMana(), stats.CurrentMana + Mathf.RoundToInt(stats.GetCurrentMaxMana() * amount)); break;
                case Rider.Slow: foreach (var one in Around(at, reach)) slowed[one] = Time.time + amount; break;
                case Rider.Burn:
                    var burning = Around(at, reach);
                    for (int i = 1; i <= 3; i++) After(i, () => { foreach (var one in burning) Strike(one, Part(damage, amount / 3f), GameData.DamageType.Elemental, name); });
                    break;
                case Rider.Strike:
                    if (usual <= 0f) break;
                    KeystoneVisuals.FallingStar(at, Of(set).Light, .3f);
                    After(.3f, () => Burst(at, reach, Part(usual, amount), GameData.DamageType.Magic, name));
                    break;
                case Rider.Again: if (again != null) After(1f, again); break;
                case Rider.Surge: surge = amount; surgeUntil = Time.time + 6f; break;
                case Rider.Shield: shield = amount; shieldUntil = Time.time + 8f; break;
                case Rider.Recharge: FusionGameplay.BoonShiftAll(-amount); break;
                case Rider.Pets: FusionGameplay.BoonRallyPets(amount, 5f); break;
            }
        }
    }
}
