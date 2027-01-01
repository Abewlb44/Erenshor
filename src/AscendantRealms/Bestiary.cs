using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // What fighting an enemy teaches about it: first what its kind stops, then what it casts, then what it carries. It is only
    // knowledge and makes no one stronger. Every character on this computer shares it, as they do the boss journal.
    internal static class Bestiary
    {
        internal enum Part { Resists, Attacks, Drops }
        internal static int Needed(Part part, bool boss) => part == Part.Resists ? boss ? 1 : 3 : part == Part.Attacks ? boss ? 2 : 8 : boss ? 3 : 15;

        internal sealed class Beast
        {
            internal string Scene, Name;
            internal bool Boss;
            internal int Kills, Level, Tier;
            // The game gives some kinds resistances of their own, and lets every other enemy roll for its own.
            internal bool Fixed;
            // Magic, elemental, poison, void, before anyone weakened them: the last few that were defeated.
            internal readonly List<int[]> Seen = new List<int[]>();
            internal int[] Stops => Enumerable.Range(0, 4).Select(school => Seen.Count == 0 ? 0 : Seen.Select(one => one[school]).OrderBy(one => one).ElementAt(Seen.Count / 2)).ToArray();
            internal bool Weak => Fixed && Seen.Count > 0 && Stops.Max() > Stops.Min();
            internal string[] Attacks = new string[0], Heals = new string[0], Drops = new string[0];
            internal bool Knows(Part part) => Kills >= Needed(part, Boss);
            internal bool Casts => Attacks.Length + Heals.Length > 0;
        }

        private const int Remembered = 5;
        internal static readonly string[] Schools = { "Magic", "Elemental", "Poison", "Void" };
        private static readonly Dictionary<(string, string), Beast> known = new Dictionary<(string, string), Beast>();
        // What an enemy resisted when the fight began.
        private static readonly Dictionary<Character, int[]> fresh = new Dictionary<Character, int[]>();
        private static string path;
        private static float scanAt, saveAt;
        private static int scene;
        private static bool changed;

        internal static IEnumerable<Beast> In(string zone) { Load(); return known.Values.Where(beast => beast.Scene == zone).OrderByDescending(beast => beast.Boss).ThenBy(beast => beast.Name, StringComparer.OrdinalIgnoreCase); }
        internal static string[] Zones() { Load(); return known.Values.Select(beast => beast.Scene).Distinct().OrderBy(ZoneName, StringComparer.OrdinalIgnoreCase).ToArray(); }
        internal static string ZoneName(string zone) => TravelZones.Find(zone)?.Name ?? zone;
        internal static Beast Find(string zone, string name) { Load(); return known.TryGetValue((zone, name), out var beast) ? beast : null; }

        private static int[] Resists(Stats stats) => new[] { stats.GetCurrentMR(), stats.GetCurrentER(), stats.GetCurrentPR(), stats.GetCurrentVR() };

        internal static void Tick()
        {
            if (Time.unscaledTime < scanAt) return;
            scanAt = Time.unscaledTime + .5f;
            int here = SceneManager.GetActiveScene().handle;
            if (here != scene || changed && Time.unscaledTime >= saveAt) { scene = here; fresh.Clear(); if (changed) Save(); }
            var me = GameData.PlayerStats?.Myself;
            if (me == null || GameData.Zoning || GameData.InCharSelect || NPCTable.LiveNPCs == null) return;
            foreach (var npc in NPCTable.LiveNPCs)
            {
                if (npc == null || npc.SimPlayer || npc.CurrentAggroTarget == null || !DungeonClear.Combatant(npc)) continue;
                var one = npc.GetComponent<Character>();
                if (one.MyStats != null && !fresh.ContainsKey(one)) fresh[one] = Resists(one.MyStats);
            }
        }

        internal static void ObserveKill(Character defeated, LootTable loot)
        {
            var me = GameData.PlayerStats?.Myself;
            var npc = defeated?.MyNPC;
            if (me == null || npc == null || defeated.MyStats == null || !DungeonClear.Combatant(npc)) return;
            if (!FusionGameplay.Friendly(defeated.LastHitBy, me) && npc.AggroTable?.Any(slot => slot != null && slot.Hate > 0 && FusionGameplay.Friendly(slot.Player, me)) != true) return;
            Load();
            if (path == null) return;
            string zone = defeated.gameObject.scene.name, name = Plain(DungeonClear.BossName(npc));
            if (name.Length == 0) return;
            if (!known.TryGetValue((zone, name), out var beast)) known[(zone, name)] = beast = new Beast { Scene = zone, Name = name };
            var before = Enum.GetValues(typeof(Part)).Cast<Part>().Where(beast.Knows).ToArray();
            beast.Boss |= DungeonClear.Boss(npc, zone);
            beast.Kills++;
            // An elite is not what its kind is like.
            bool special = Champions.IsChampion(defeated);
            // On another tier it is another enemy to your spells.
            if (beast.Tier != HeroicRewards.ActiveTier) { beast.Seen.Clear(); beast.Level = 0; }
            if (!special || beast.Level == 0) { beast.Level = defeated.MyStats.Level; beast.Tier = HeroicRewards.ActiveTier; }
            if (!special || beast.Seen.Count == 0)
            {
                beast.Fixed = npc.HandSetResistances;
                // A Heroic Tier raises them, which only shows once the enemy's stats are worked out again in the fight; your own
                // spells lower them. The higher is what it really has.
                var last = Resists(defeated.MyStats);
                beast.Seen.Add(fresh.TryGetValue(defeated, out var seen) ? last.Select((value, i) => Math.Max(value, seen[i])).ToArray() : last);
                if (beast.Seen.Count > Remembered) beast.Seen.RemoveAt(0);
            }
            fresh.Remove(defeated);
            beast.Attacks = Names(npc.MyAttackSpells); beast.Heals = Names(npc.MyHealSpells);
            if (loot != null) beast.Drops = Carried(loot);
            var learned = Enum.GetValues(typeof(Part)).Cast<Part>().Where(part => beast.Knows(part) && !before.Contains(part)).ToArray();
            if (learned.Length > 0)
                UpdateSocialLog.LogAdd($"Bestiary: you learned {string.Join(" and ", learned.Select(part => part == Part.Resists ? "what it resists" : part == Part.Attacks ? "how to fight it" : "what it drops"))} ({name}).", "lightblue");
            if (!changed) { changed = true; saveAt = Time.unscaledTime + 10f; }
        }

        private static string Plain(string text) => (text ?? "").Replace('|', ' ').Replace(';', ' ').Replace('\n', ' ').Trim();
        private static string[] Names(IEnumerable<Spell> spells) => spells == null ? new string[0] : spells.Where(spell => spell != null && !string.IsNullOrEmpty(spell.SpellName)).Select(spell => Plain(spell.SpellName)).Distinct().Take(6).ToArray();

        // The rarest first, each with a word for how rare it is.
        private static string[] Carried(LootTable loot)
        {
            var found = new List<string>();
            var seen = new HashSet<string>();
            foreach (var (pool, word) in new[] { (loot.UltraRareDrop, "Ultra rare"), (loot.LegendaryDrop, "Legendary"), (loot.RareDrop, "Rare"), (loot.GuaranteeOneDrop, "Always one of"), (loot.UncommonDrop, "Uncommon"), (loot.CommonDrop, "Common") })
                if (pool != null) foreach (var item in pool) if (item != null && !string.IsNullOrEmpty(item.ItemName) && seen.Add(item.ItemName)) found.Add(word + ": " + Plain(item.ItemName));
            return found.Take(14).ToArray();
        }

        // --- What the page says ---------------------------------------------------------------------------------------------------

        internal static int Weakest(Beast beast) => Array.IndexOf(beast.Stops, beast.Stops.Min());
        internal static string Stopped(int resist) => resist <= 0 ? "stops nothing" : $"stops about {Math.Min(100, resist)}%";

        internal static string[] Fight(Beast beast)
        {
            var lines = new List<string>();
            if (beast.Boss) lines.AddRange(TierBossMechanics.JournalFor(beast.Name, HeroicRewards.ActiveTier));
            if (beast.Heals.Length > 0) lines.Add($"Heals with {string.Join(", ", beast.Heals)}. Kill it early, or stun it.");
            if (beast.Attacks.Length > 0) lines.Add($"Casts {string.Join(", ", beast.Attacks)}.");
            if (!beast.Boss && beast.Casts && DungeonClear.IsDungeon(beast.Scene) && !DungeonClear.IsRaid(beast.Scene))
                lines.Add($"Interrupt Doom Bolt, Great Mending and War Chant: it may begin any of them in a long fight. Stun it, use Kick or Shield Bash, or deal {DangerSpells.BreakShare * 100:0}% of its health while it casts.");
            if (!beast.Casts && !beast.Boss) lines.Add("Fights up close and casts nothing. Only an elite of its kind has a blow worth interrupting.");
            return lines.ToArray();
        }

        // A plan for the whole area, from what is known so far.
        internal static string Plan(string zone)
        {
            var all = In(zone).ToArray();
            var read = all.Where(beast => beast.Knows(Part.Resists)).ToArray();
            if (read.Length == 0) return "Fight here a little more and a plan will take shape.";
            // Where every enemy rolls its own, or all are equal, none of them is the better choice.
            var weak = read.Where(beast => beast.Weak).GroupBy(Weakest).OrderByDescending(group => group.Count()).FirstOrDefault();
            string text = weak == null ? "No kind you know here has a weakness to one school, so bring what you hit hardest with." : $"{Schools[weak.Key]} damage works best against {string.Join(", ", weak.Take(3).Select(beast => beast.Name))}{(weak.Count() > 3 ? $" and {weak.Count() - 3} more" : "")}.";
            var casters = all.Where(beast => beast.Casts && beast.Knows(Part.Attacks)).Select(beast => beast.Name).ToArray();
            var proof = read.Where(beast => beast.Stops.Min() >= 100).Select(beast => beast.Name).ToArray();
            if (proof.Length > 0) text += $" {string.Join(", ", proof.Take(3))}{(proof.Length > 3 ? $" and {proof.Length - 3} more" : "")} {(proof.Length == 1 ? "stops" : "stop")} almost every spell.";
            return casters.Length == 0 ? text : text + $" Keep a stun for {string.Join(", ", casters.Take(3))}{(casters.Length > 3 ? $" and {casters.Length - 3} more" : "")}.";
        }

        // --- Kept -----------------------------------------------------------------------------------------------------------------

        private const string FileName = "bestiary-v1.txt";
        private static void Load()
        {
            string profile = GameData.PlayerStats == null ? null : FusionTestSession.StoragePath(GameData.PlayerStats);
            string file = profile == null ? null : Path.Combine(Path.GetDirectoryName(profile) ?? "", FileName);
            if (file == null || file == path) return;
            if (changed) Save();
            known.Clear(); path = null;
            try
            {
                if (File.Exists(file)) foreach (string line in File.ReadAllLines(file)) if (Read(line) is Beast beast) known[(beast.Scene, beast.Name)] = beast;
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Bestiary. " + exception.Message); }
        }

        internal static string Write(Beast beast) => string.Join("|", new[] { beast.Scene, beast.Name, beast.Boss ? "1" : "0" }
            .Concat(new[] { beast.Kills, beast.Level, beast.Tier }.Select(number => number.ToString(CultureInfo.InvariantCulture)))
            .Concat(new[] { beast.Fixed ? "1" : "0", string.Join(";", beast.Seen.Select(one => string.Join(",", one.Select(number => number.ToString(CultureInfo.InvariantCulture))))), string.Join(";", beast.Attacks), string.Join(";", beast.Heals), string.Join(";", beast.Drops) }));

        internal static Beast Read(string line)
        {
            var parts = line.Split('|');
            if (parts.Length != 11 || parts[0].Length == 0 || parts[1].Length == 0) return null;
            bool Number(string text, out int value) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
            if (!Number(parts[3], out int kills) || !Number(parts[4], out int level) || !Number(parts[5], out int tier)) return null;
            string[] List(string text) => text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var beast = new Beast { Scene = parts[0], Name = parts[1], Boss = parts[2] == "1", Kills = kills, Level = level, Tier = tier, Fixed = parts[6] == "1", Attacks = List(parts[8]), Heals = List(parts[9]), Drops = List(parts[10]) };
            foreach (string one in List(parts[7]))
            {
                var four = one.Split(',').Select(text => Number(text, out int value) ? value : -1).ToArray();
                if (four.Length == 4) beast.Seen.Add(four);
            }
            return beast;
        }

        private static void Save()
        {
            if (path == null) return;
            try { SaveFile.Write(path, string.Concat(known.Values.Select(beast => Write(beast) + "\n"))); changed = false; }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { saveAt = Time.unscaledTime + 30f; Debug.LogWarning("[AscendantRealms] Bestiary. " + exception.Message); }
        }

        internal static void ReloadForTest() { Save(); path = null; known.Clear(); Load(); }
    }
}
