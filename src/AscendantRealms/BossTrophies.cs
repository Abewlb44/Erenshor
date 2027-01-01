using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // One trophy for every dungeon boss: a very rare piece of jewelry or armor that is no stronger than the boss's other gear, but
    // changes how the class combos work. Only one can be worn. The boss journal shows which are still missing.
    internal static class BossTrophies
    {
        // Append only: which one a boss carries follows from its position here, so a longer list needs a fixed length below.
        internal enum Power { LongMemory, QuickReturn, BreakingWave, SinglePoint, UnbrokenVow, SecondEcho, SuddenSilence, LingeringGift, RollingThunder, LastBreath, HarvestMoon, RedFeast }
        private const int Powers = 12;

        internal const float MemoryBetween = 16f, ReturnRest = .7f, WaveReach = 10f, WaveShare = .15f, PointShare = .32f, VowWard = 2f, EchoShare = .5f, EchoAfter = 1.5f, EchoRest = 6f,
            GiftFor = 45f, BreathBelow = .3f, BreathEvery = 60f, MoonSooner = 3f, FeastHeal = .06f, FeastShare = .15f;
        internal const float Chance = .01f, ChancePerTier = .001f, ChancePerMiss = .0025f, MostChance = .15f, AgainShare = .3f;

        internal static Power PowerOf(string scene, string boss) => (Power)(Math.Abs((long)DungeonContracts.StableHash("trophy " + scene + "|" + boss)) % Powers);

        internal static string NameOf(Power power) => power switch
        {
            Power.LongMemory => "Long Memory", Power.QuickReturn => "Quick Return", Power.BreakingWave => "Breaking Wave", Power.SinglePoint => "Single Point",
            Power.UnbrokenVow => "Unbroken Vow", Power.SecondEcho => "Second Echo", Power.SuddenSilence => "Sudden Silence", Power.LingeringGift => "Lingering Gift",
            Power.RollingThunder => "Rolling Thunder", Power.LastBreath => "Last Breath", Power.HarvestMoon => "Harvest Moon", _ => "Red Feast"
        };

        private static string P(float share) => $"{share * 100f:0}%";
        internal static string Text(Power power) => power switch
        {
            Power.LongMemory => $"You have {MemoryBetween:0} seconds between the steps of a combo instead of {ClassCombos.Between:0}.",
            Power.QuickReturn => $"Your combos are ready again {P(1f - ReturnRest)} sooner.",
            Power.BreakingWave => $"Your attack combo reaches {WaveReach:0} yards instead of {ClassCombos.Reach:0}, but repeats {P(WaveShare)} of your damage instead of {P(ClassCombos.Share)}.",
            Power.SinglePoint => $"Your attack combo strikes one enemy only, for {P(PointShare)} of your damage instead of {P(ClassCombos.Share)}.",
            Power.UnbrokenVow => "Your mending combo no longer heals you. Its shield is twice as strong.",
            Power.SecondEcho => $"Your attack combo strikes again {EchoAfter:0.#} seconds later for half as much, but needs {EchoRest:0} seconds longer to be ready.",
            Power.SuddenSilence => "Your attack combo interrupts dangerous spells and heavy attacks of every ordinary enemy it hits.",
            Power.LingeringGift => $"The free attack of your third combo waits {GiftFor:0} seconds instead of {ClassCombos.FreeFor:0}.",
            Power.RollingThunder => "The last ability of a combo is also the first step of the next one, if a combo begins with it.",
            Power.LastBreath => $"When your health falls below {P(BreathBelow)}, all your combos are ready at once. Works every {BreathEvery:0} seconds.",
            Power.HarvestMoon => $"Every enemy you defeat makes your combos ready {MoonSooner:0} seconds sooner.",
            _ => $"Your attack combo restores {P(FeastHeal)} of your health, or mana for a Druid, instead of {P(ClassCombos.Rider)}, but repeats {P(FeastShare)} of your damage instead of {P(ClassCombos.Share)}."
        };

        internal static Power? WornForTest;
        internal static bool Has(Power power) => ClassCombos.Mine != ClassCombos.Folk.None && (WornForTest ?? RaidSets.Trophy) == power;

        // --- What was found, for each character -------------------------------------------------------------------------------------

        private static readonly Dictionary<(string Scene, string Boss), int> found = new Dictionary<(string, string), int>();
        private static readonly Dictionary<(string Scene, string Boss), int> missed = new Dictionary<(string, string), int>();
        private static string path;
        private static bool unread;

        // The highest tier a boss's trophy was found at, or -1.
        internal static int Found(string scene, string boss) => found.TryGetValue((scene, boss), out int tier) ? tier : -1;

        internal static float ChanceOf(string scene, string boss, int tier)
        {
            missed.TryGetValue((scene, boss), out int misses);
            float chance = Mathf.Min(MostChance, Chance + ChancePerTier * Mathf.Clamp(tier, 0, 10) + ChancePerMiss * misses);
            return Found(scene, boss) >= tier ? (Chance + ChancePerTier * Mathf.Clamp(tier, 0, 10)) * AgainShare : chance;
        }

        // Raid bosses have relics and sets of their own.
        internal static bool Carries(string scene, string boss) => DungeonClear.IsDungeon(scene) && !string.IsNullOrEmpty(boss) && boss.IndexOf('|') < 0;

        internal static void AddReward(LootTable loot, Character defeated)
        {
            var npc = defeated != null ? defeated.MyNPC : null;
            if (npc == null || ClassCombos.Mine == ClassCombos.Folk.None || loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            string scene = defeated.gameObject.scene.name;
            if (!DungeonClear.IsDungeon(scene) || !DungeonClear.Boss(npc, scene)) return;
            string boss = DungeonClear.BossName(npc);
            if (!Carries(scene, boss)) return;
            int tier = Math.Min(10, HeroicRewards.ActiveTier);
            if (Roll(scene, boss, tier, UnityEngine.Random.value) is not Item trophy) return;
            loot.ActualDrops.Insert(0, trophy);
            loot.ActualDropsQual.Insert(0, 1);
        }

        internal static Item Roll(string scene, string boss, int tier, float roll)
        {
            bool again = Found(scene, boss) >= tier;
            var trophy = roll < ChanceOf(scene, boss, tier) ? DungeonLoot.Trophy(scene, boss, tier) : null;
            if (trophy != null) { if (!again) found[(scene, boss)] = tier; missed.Remove((scene, boss)); }
            else if (!again) { missed.TryGetValue((scene, boss), out int misses); missed[(scene, boss)] = misses + 1; }
            else return null;
            Save();
            return trophy;
        }

        internal static string Journal(string scene, string boss, int tier)
        {
            if (!Carries(scene, boss)) return "";
            var power = PowerOf(scene, boss);
            int have = Found(scene, boss);
            string state = ClassCombos.Mine == ClassCombos.Folk.None ? "Trophies change class combos, so only Paladins, Druids and Reavers find them."
                : (have < 0 ? "Not found yet." : have == 0 ? "Found in Normal." : $"Found at Tier {have}.") + $" Chance here now: {ChanceOf(scene, boss, tier) * 100f:0.#}%."
                    + (have < tier ? " It grows with every defeat without it." : "");
            return $"\nTrophy, {NameOf(power)}: {Text(power)} {state}";
        }

        internal static string Count(string scene, IEnumerable<string> bosses)
        {
            var all = bosses.Where(boss => Carries(scene, boss)).ToArray();
            return all.Length == 0 || ClassCombos.Mine == ClassCombos.Folk.None ? "" : $" · trophies {all.Count(boss => Found(scene, boss) >= 0)} of {all.Length}";
        }

        internal static void Tick()
        {
            string profile = GameData.InCharSelect ? null : FusionTestSession.StoragePath(GameData.PlayerStats);
            string file = profile == null ? null : profile + ".trophies-v1";
            if (path == file && !unread) return;
            if (path == file && Time.frameCount % 120 != 0) return;
            path = file;
            Load();
        }

        private static void Load()
        {
            found.Clear(); missed.Clear();
            unread = false;
            try
            {
                if (path == null || !File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    if (fields.Length != 4 || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int number)) continue;
                    if (fields[0] == "found") found[(fields[1], fields[2])] = number;
                    else if (fields[0] == "missed") missed[(fields[1], fields[2])] = number;
                }
            }
            // Never write over a file that could not be read: it is tried again.
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { unread = true; Debug.LogWarning("[AscendantRealms] Trophies. " + ex); }
        }

        private static void Save()
        {
            if (path == null || unread) return;
            var text = new StringBuilder();
            foreach (var pair in found) text.Append(FormattableString.Invariant($"found|{pair.Key.Scene}|{pair.Key.Boss}|{pair.Value}\n"));
            foreach (var pair in missed) text.Append(FormattableString.Invariant($"missed|{pair.Key.Scene}|{pair.Key.Boss}|{pair.Value}\n"));
            try { SaveFile.Write(path, text.ToString()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Trophies. " + ex); }
        }

        // For the live test.
        internal static void Reload() { path = null; Tick(); }
        internal static void ForgetForTest() { found.Clear(); missed.Clear(); Save(); }
    }

    internal static partial class DungeonLoot
    {
        private const string TrophyPrefix = "ar_trophy_";
        // A share of what a secret boss's relic has: about as much as a boss's ordinary piece.
        private const float TrophyBudget = .85f;
        internal static bool IsTrophyId(string id) => id != null && id.StartsWith(TrophyPrefix, StringComparison.Ordinal);

        private static bool DecodeTrophy(string id, out string scene, out string boss, out int tier, out string templateId)
        {
            scene = boss = templateId = null; tier = -1;
            if (!IsTrophyId(id)) return false;
            var parts = id.Substring(TrophyPrefix.Length).Split('_');
            if (parts.Length != 4 || !DungeonClear.IsDungeon(parts[0]) || !Read(parts[1], 0, TierNames.Length, out tier)) return false;
            try { templateId = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])); boss = Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])); }
            catch (FormatException) { return false; }
            scene = parts[0];
            return true;
        }

        internal static bool IsTrophy(Item item, out string scene, out string boss, out int tier)
        {
            scene = boss = null; tier = 0;
            return item?.Id != null && DecodeTrophy(EquipmentEnchantments.OriginalId(item), out scene, out boss, out tier, out _);
        }
        private static int TrophyTier(Item item) => IsTrophy(item, out _, out _, out int tier) ? tier : -1;
        private static int TrophyHash(string scene, string boss) => (int)(Math.Abs((long)DungeonContracts.StableHash("trophy kind " + scene + "|" + boss)) % 100000);

        internal static Item Trophy(string scene, string boss, int tier)
        {
            if (!BossTrophies.Carries(scene, boss) || !LoadTemplates(GameData.ItemDB)) return null;
            var kind = TemplateFor(SecretKinds[TrophyHash(scene, boss) % SecretKinds.Length]);
            var template = tier > 0 ? kind : NormalTemplate(kind, scene);
            if (template == null) return null;
            string Pack(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            return ResolveTrophy(GameData.ItemDB, FormattableString.Invariant($"{TrophyPrefix}{scene}_{Mathf.Clamp(tier, 0, TierNames.Length)}_{Pack(template.Id)}_{Pack(boss)}"));
        }

        private static Item ResolveTrophy(ItemDatabase database, string id)
        {
            if (!DecodeTrophy(id, out string scene, out string boss, out int tier, out string templateId) || !LoadTemplates(database)) return null;
            if (Resolved.TryGetValue(id, out var existing) && existing != null) return existing;
            var template = database.ItemDB.FirstOrDefault(entry => entry != null && entry.Id == templateId);
            if (!Gear(template)) return null;
            int hash = TrophyHash(scene, boss), gear = SecretKinds[hash % SecretKinds.Length];
            var power = BossTrophies.PowerOf(scene, boss);
            // "Khorso, Soluna's Advisor" is Khorso. Names never contain numbers.
            string owner = new string(boss.Split(',')[0].Where(letter => !char.IsDigit(letter)).ToArray()).Trim();
            var item = UnityEngine.Object.Instantiate(template);
            item.Id = id;
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = $"{BossTrophies.NameOf(power)} of {owner}";
            Color main = Color.HSVToRGB(hash % 97 / 97f, .8f, 1f), second = new Color(1f, .84f, .38f);
            var charmPool = Charms();
            var charm = charmPool.Length == 0 ? null : charmPool[(hash * 7 + 3) % charmPool.Length];
            var model = HeldModel(template, hash % 50, 3);
            item.EquipmentToActivate = model.EquipmentToActivate;
            item.ItemIcon = KrakengardArt.Fused($"{id}_icon", model.ItemIcon, charm, main, second, hash % 2 == 0,
                new KrakengardRelicProfile(0, Math.Max(1, tier), 0, gear, true), Math.Max(1, tier)) ?? template.ItemIcon;
            item.Lore = $"{TravelZones.Find(scene)?.Name ?? scene} · {(tier > 0 ? $"Dungeon Tier {tier} · " : "")}Boss trophy\nCarried only by {boss}";
            float zoneScale = Array.Find(Tables, table => table.Scene == scene)?.BudgetScale ?? .45f + .046f * LevelOf(scene);
            DressRelic(item, template, gear, tier, zoneScale, TrophyBudget);
            if (tier > 0)
            {
                // A little of every attribute, but together no more than on a boss's own piece of the kind: a trophy is worn for its power.
                int Sum(Item one) => one.Str + one.End + one.Dex + one.Agi + one.Int + one.Wis + one.Cha;
                float share = Mathf.Min(TrophyAttributes, (Sum(template) + 3) * Budget(tier, true) * zoneScale * 1.1f / Mathf.Max(1, Sum(item)));
                int Less(int value) => Mathf.RoundToInt(value * share);
                (item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha) = (Less(item.Str), Less(item.End), Less(item.Dex), Less(item.Agi), Less(item.Int), Less(item.Wis), Less(item.Cha));
            }
            ApplyAffixes(item);
            return Resolved[id] = item;
        }

        // Three affixes, the same for a boss at every tier.
        private static (Affix Affix, float Amount)[] TrophyAffixes(string id)
        {
            if (!DecodeTrophy(id, out string scene, out string boss, out int tier, out _)) return Array.Empty<(Affix, float)>();
            var random = new System.Random(TrophyHash(scene, boss));
            return AffixPool.Where(affix => affix.Hook != AffixHook.Pet && !(affix.Hook == AffixHook.Enchant && affix.Enchant == EquipmentEnchantments.Kind.Vampiric))
                .OrderBy(_ => random.Next()).Take(3).Select(affix => (affix, AffixAmount(affix, tier, true))).ToArray();
        }

        internal static string DescribeTrophy(Item item)
        {
            if (!IsTrophy(item, out string scene, out string boss, out _)) return "";
            var power = BossTrophies.PowerOf(scene, boss);
            string who = ClassCombos.Mine == ClassCombos.Folk.None ? " It works with the combos of Paladins, Druids and Reavers." : "";
            return $"\n<b>{TooltipColors.Tag(BossTrophies.NameOf(power), "FFD660")}</b>\n{BossTrophies.Text(power)}\n{TooltipColors.Tag("Only one trophy can be worn." + who, TooltipColors.Muted)}";
        }

        // --- How special a find is, apart from how strong its tier makes it -----------------------------------------------------------

        // 0 for ordinary pieces, whatever their tier.
        internal static int Prize(Item item)
        {
            if (item?.Id == null) return 0;
            string id = EquipmentEnchantments.OriginalId(item);
            if (IsTrophyId(id)) return 11;
            if (IsRaidRelicId(id) || IsSecretId(id)) return 9;
            if (DecodeLevel(id, out _, out int piece, out _)) return piece >= LevelSignatures ? 7 : 3;
            if (!Decode(id, out _, out _, out _, out int entry, out _)) return 0;
            if (IsSignature(entry) || BossMark(item) >= 0) return 7;
            return SetPiece(item, out _, out _) || IsAttuned(entry) || IsPetGear(entry) ? 5 : 0;
        }

        // What a piece is worth when it is broken down, before its tier.
        internal static int Scrap(Item item)
        {
            int prize = Prize(item);
            if (prize > 0) return prize >= 9 ? 6 : prize >= 7 ? 4 : prize >= 5 ? 3 : 2;
            return item?.Id != null && Decode(EquipmentEnchantments.OriginalId(item), out var table, out int family, out _, out _, out _) && table.Families[family].Boss ? 2 : 1;
        }

        internal static bool UsableBy(Item item, Class who) => item != null && (item.Classes == null || item.Classes.Count == 0 || who == null || item.Classes.Contains(who));
    }
}
