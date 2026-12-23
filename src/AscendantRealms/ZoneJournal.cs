using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using AscendantRealms;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The zone journal: a short list of goals for every dungeon and outdoor zone, for each character. The goals are sized from
    // what lives in the zone the first time the character visits it. Finishing them all pays once: the zone's keepsake, which
    // nothing else gives, stat scrolls, enchanting materials, Contract Seals, gold and experience; and masters the zone. The zone's secret boss is listed too, but is a bonus and not needed for the reward.
    internal static class ZoneJournal
    {
        internal enum Goal { Enemies, Named, Champions, Clear, Events }

        internal sealed class Page
        {
            internal string Scene;
            // Kept: its keepsake was given, which journals claimed before there were any still can have.
            internal bool Visited, Cleared, Secret, Claimed, Kept;
            internal int Enemies, Champions, Events;
            // The lowest Heroic Tier its goals were worked on, which the reward is paid at; -1 before any progress.
            internal int Tier = -1;
            internal int NeedEnemies, NeedNamed, NeedChampions, NeedEvents;
            internal readonly SortedSet<string> Known = new SortedSet<string>(StringComparer.Ordinal), Named = new SortedSet<string>(StringComparer.Ordinal);

            internal IEnumerable<(Goal Goal, int Done, int Needed)> Goals
            {
                get
                {
                    if (!Visited) yield break;
                    yield return (Goal.Enemies, Math.Min(Enemies, NeedEnemies), NeedEnemies);
                    if (NeedNamed > 0) yield return (Goal.Named, Math.Min(Named.Count, NeedNamed), NeedNamed);
                    if (NeedChampions > 0) yield return (Goal.Champions, Math.Min(Champions, NeedChampions), NeedChampions);
                    yield return (Goal.Clear, Cleared ? 1 : 0, 1);
                    if (NeedEvents > 0) yield return (Goal.Events, Math.Min(Events, NeedEvents), NeedEvents);
                }
            }
            internal int Total => Goals.Count();
            internal int Done => Goals.Count(goal => goal.Done >= goal.Needed);
            internal bool Finished => Visited && Done == Total;
        }

        // A kill's marks, as sent to a co-op party with it.
        internal const int ChampionKill = 1, SecretKill = 2;
        private const int SecretSeals = 5;

        private static readonly Dictionary<string, Page> pages = new Dictionary<string, Page>(StringComparer.Ordinal);
        private static string path;
        private static int surveyed;
        private static float surveyAt, saveAt = -1f;
        private static bool hooked;

        internal static bool Listed(TravelZones.Area area) => area != null && area.MaxLevel >= 5 && (DungeonClear.IsDungeon(area.Scene) || DungeonClear.IsOutdoor(area.Scene));

        internal static TravelZones.Area[] Zones(string query)
        {
            string term = query?.Trim();
            return TravelZones.All.Where(area => Listed(area) && (string.IsNullOrEmpty(term) || area.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(area => area.MinLevel).ThenBy(area => area.MaxLevel).ThenBy(area => area.Name).ToArray();
        }

        internal static Page Of(string scene) => scene != null && pages.TryGetValue(scene, out var page) ? page : new Page { Scene = scene };
        internal static bool Found(string scene) => Of(scene).Secret;
        internal const float MasteryGold = .5f, MasteryExperience = .1f;
        internal static bool Mastered(string scene) => Of(scene).Claimed;
        internal static int FinishedZones => pages.Values.Count(page => page.Claimed);

        private static Page Open(string scene)
        {
            if (!pages.TryGetValue(scene, out var page)) pages[scene] = page = new Page { Scene = scene };
            return page;
        }

        internal static string Describe(Goal goal, int needed) => goal switch
        {
            Goal.Enemies => $"Defeat {needed} enemies",
            Goal.Named => needed == 1 ? "Defeat a boss or named enemy" : $"Defeat {needed} different bosses or named enemies",
            Goal.Champions => needed == 1 ? "Defeat a champion" : $"Defeat {needed} champions",
            Goal.Clear => "Complete a full clear",
            _ => needed == 1 ? "Win a zone event" : $"Win {needed} zone events"
        };

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect)
            {
                Flush();
                path = null;
                return;
            }
            if (!hooked)
            {
                hooked = true;
                ZoneEvents.Finished += (kind, outcome, paid) =>
                {
                    if (paid) Change(SceneManager.GetActiveScene().name, page => page.Events++);
                };
            }
            string file = profile + ".zone-journal-v1";
            if (path != file)
            {
                Flush();
                path = file;
                surveyed = 0;
                Load();
            }
            if (saveAt > 0f && Time.unscaledTime >= saveAt) Flush();
            if (GameData.Zoning) return;
            var active = SceneManager.GetActiveScene();
            if (!Listed(TravelZones.Find(active.name))) return;
            if (surveyed != active.handle)
            {
                if (surveyed != -active.handle) { surveyed = -active.handle; surveyAt = Time.unscaledTime + 5f; }
                else if (Time.unscaledTime >= surveyAt)
                {
                    if (Survey(active)) surveyed = active.handle;
                    else surveyAt = Time.unscaledTime + 5f;
                }
            }
            if (DungeonClear.CompletedHere(active.name) && !Of(active.name).Cleared) Change(active.name, page => page.Cleared = true);
        }

        // What lives here decides the goals, once.
        private static bool Survey(Scene active)
        {
            var page = Of(active.name);
            var (enemies, common, named) = DungeonClear.Survey(active);
            if (enemies == 0) return false;
            page = Open(active.name);
            page.Known.UnionWith(named);
            if (!page.Visited)
            {
                page.Visited = true;
                page.NeedEnemies = Mathf.Clamp(enemies, 1, 50);
                page.NeedNamed = Math.Min(5, named.Count);
                page.NeedChampions = common >= 12 ? 3 : common >= 6 ? 1 : 0;
                page.NeedEvents = DungeonClear.IsOutdoor(active.name) && common >= 12 ? 2 : 0;
                UpdateSocialLog.LogAdd($"Zone journal: {page.Total} goals for {Name(active.name)}. See them in the Dungeon Finder.", "yellow");
            }
            saveAt = Time.unscaledTime + 1f;
            return true;
        }

        private static string Name(string scene) => TravelZones.Find(scene)?.Name ?? scene;

        // A kill near the player, seen by this game or told by the co-op zone owner.
        internal static void Kill(string scene, string name, bool boss, int marks)
        {
            if (path == null || !Listed(TravelZones.Find(scene))) return;
            bool first = (marks & SecretKill) != 0 && !Found(scene);
            Change(scene, page =>
            {
                page.Enemies++;
                if ((marks & ChampionKill) != 0) page.Champions++;
                if ((marks & SecretKill) != 0) page.Secret = true;
                if (boss || page.Known.Contains(name)) page.Named.Add(name);
            });
            if (!first) return;
            int tier = HeroicRewards.ActiveTier;
            DungeonContracts.AddSeals(SecretSeals, tier);
            UpdateSocialLog.LogAdd($"Zone journal: you found and defeated the secret boss of {Name(scene)}, {SecretBosses.In(scene)?.Full}! {DungeonContracts.SealName(SecretSeals, tier)}.", "yellow");
        }

        private static void Change(string scene, Action<Page> change)
        {
            if (path == null || !Listed(TravelZones.Find(scene))) return;
            var page = Open(scene);
            var before = page.Goals.ToDictionary(goal => goal.Goal, goal => goal.Done >= goal.Needed);
            change(page);
            if (!page.Claimed) page.Tier = page.Tier < 0 ? HeroicRewards.ActiveTier : Math.Min(page.Tier, HeroicRewards.ActiveTier);
            // Kills are common: write them together.
            if (saveAt < 0f) saveAt = Time.unscaledTime + 10f;
            foreach (var (goal, done, needed) in page.Goals)
                if (done >= needed && before.TryGetValue(goal, out bool was) && !was)
                {
                    saveAt = Time.unscaledTime;
                    UpdateSocialLog.LogAdd($"Zone journal: {Describe(goal, needed)} in {Name(scene)}. Done ({page.Done}/{page.Total})."
                        + (page.Finished && !page.Claimed ? " Every goal here is finished: claim your reward in the Dungeon Finder's Zone journal." : ""), "yellow");
                }
        }

        internal static (int Seals, int Gold, int Experience, int Tier) RewardOf(TravelZones.Area area, Stats player)
        {
            int zone = (area.MinLevel + area.MaxLevel + 1) / 2, level = Math.Max(1, Math.Min(player.Level, zone + 3)), saved = Of(area.Scene).Tier, tier = saved < 0 ? HeroicRewards.ActiveTier : saved;
            float outgrown = (float)level / Math.Max(1, player.Level);
            return (10 + zone / 3, 400 * zone, Math.Max(1, Mathf.RoundToInt(player.ExperienceToLevelUp / 3f * outgrown * outgrown)), tier);
        }

        internal static List<(Item Item, int Count)> ItemsOf(TravelZones.Area area, int tier, bool all)
        {
            var keepsake = DungeonLoot.Keepsake(area.Scene, tier);
            var items = new List<(Item, int)> { (keepsake, KeepsakeQuality(keepsake, tier)) };
            if (!all) return items;
            items.AddRange(AreaRewards.Stats(area.Scene).Select(stat => (FusionGameplay.ContractStatScroll(stat, tier), 1)));
            items.Add((EquipmentEnchantments.Essence(), 20 + 4 * tier));
            items.Add((EquipmentEnchantments.Material(EquipmentEnchantments.ContractMaterial(tier)), 3 + tier / 2));
            return items;
        }

        private static int KeepsakeQuality(Item item, int tier) => item == null || !EquipmentFusion.CanFuse(item) ? 1 : EquipmentFusion.StandardQuality(tier > 0 ? 5 : 3);

        internal static bool Claim(TravelZones.Area area, out string message)
        {
            var page = Of(area?.Scene);
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            message = null;
            if (!(page.Finished || page.Claimed) || page.Claimed && page.Kept || player?.Myself == null || inventory == null || path == null) { message = "Finish every goal first."; return false; }
            var (seals, gold, experience, tier) = RewardOf(area, player);
            bool first = !page.Claimed;
            var items = ItemsOf(area, tier, first);
            if (items.Any(entry => entry.Item == null)) { message = "Your character is still loading. Try again."; return false; }
            if (!DungeonContracts.Give(inventory, items, out message)) return false;
            string given = string.Join(", ", items.Select(entry => entry.Item.Stackable ? $"{entry.Count} {entry.Item.ItemName}" : DungeonContracts.RankedName(entry.Item, entry.Count)));
            page.Claimed = page.Kept = true;
            Save();
            if (!first)
            {
                inventory.UpdatePlayerInventory();
                message = $"{given}.";
                UpdateSocialLog.LogAdd($"Zone journal: {message}", "yellow");
                return true;
            }
            inventory.Gold += gold;
            inventory.UpdatePlayerInventory();
            DungeonContracts.AddSeals(seals, tier);
            player.EarnedXP(experience);
            message = $"{given}, {DungeonContracts.SealName(seals, tier)}, {gold:N0} gold and {experience:N0} experience.";
            UpdateSocialLog.LogAdd($"Zone journal: {area.Name} finished! {message} You have mastered it: enemies there carry {MasteryGold:P0} more gold and you gain {MasteryExperience:P0} more experience there.", "yellow");
            return true;
        }

        // For the live test.
        internal static void Forget(string scene) { pages.Remove(scene); surveyed = 0; }
        internal static void Reload() { Flush(); Load(); }
        internal static void Finish(string scene)
        {
            Change(scene, page =>
            {
                page.Enemies = page.NeedEnemies; page.Champions = page.NeedChampions; page.Events = page.NeedEvents; page.Cleared = true;
                page.Named.UnionWith(page.Known);
            });
        }

        private static void Flush()
        {
            if (saveAt > 0f) Save();
            saveAt = -1f;
        }

        private static void Load()
        {
            pages.Clear();
            saveAt = -1f;
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    if (fields.Length < 14) continue;
                    int Number(int index) => int.Parse(fields[index], CultureInfo.InvariantCulture);
                    var page = new Page
                    {
                        Scene = fields[0], Visited = fields[1] == "1", Cleared = fields[2] == "1", Secret = fields[3] == "1", Claimed = fields[4] == "1",
                        Enemies = Number(5), Champions = Number(6), Events = Number(7),
                        NeedEnemies = Number(8), NeedNamed = Number(9), NeedChampions = Number(10), NeedEvents = Number(11)
                    };
                    foreach (var name in fields[12].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) page.Known.Add(Uri.UnescapeDataString(name));
                    foreach (var name in fields[13].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) page.Named.Add(Uri.UnescapeDataString(name));
                    if (fields.Length > 14) page.Tier = Number(14);
                    page.Kept = fields.Length > 15 && fields[15] == "1";
                    pages[page.Scene] = page;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Zone journal. " + ex);
            }
        }

        private static void Save()
        {
            if (path == null) return;
            try
            {
                string Flag(bool value) => value ? "1" : "0";
                // Names can hold any character.
                string Names(IEnumerable<string> names) => string.Join(",", names.Select(name => Uri.EscapeDataString(name).Replace("|", "%7C").Replace(",", "%2C")));
                var text = new StringBuilder();
                foreach (var page in pages.Values)
                    text.Append(string.Join("|", page.Scene, Flag(page.Visited), Flag(page.Cleared), Flag(page.Secret), Flag(page.Claimed),
                        FormattableString.Invariant($"{page.Enemies}|{page.Champions}|{page.Events}|{page.NeedEnemies}|{page.NeedNamed}|{page.NeedChampions}|{page.NeedEvents}"),
                        Names(page.Known), Names(page.Named), page.Tier.ToString(CultureInfo.InvariantCulture), Flag(page.Kept))).Append('\n');
                SaveFile.Write(path, text.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Zone journal. " + ex);
            }
        }
    }
}

public partial class AscendantRealmsPlugin
{
    private TravelZones.Area zoneSelected;
    private Vector2 zoneScroll;
    private string zoneMessage;
    private GUIStyle zoneCount, zoneGoalCount;

    // The Dungeon Finder's third tab: every zone on the left, the chosen zone's goals on the right.
    private void DrawZoneJournal(string query)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        zoneCount ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleRight };
        zoneGoalCount ??= new GUIStyle(detail) { alignment = TextAnchor.UpperRight };
        var areas = ZoneJournal.Zones(query);
        if (!areas.Contains(zoneSelected))
            zoneSelected = areas.FirstOrDefault(area => area.Scene == SceneManager.GetActiveScene().name) ?? areas.FirstOrDefault();
        const int rowHeight = 43;
        zoneScroll = GUI.BeginScrollView(new Rect(40, 174, 661, 512), zoneScroll, new Rect(0, 0, 640, areas.Length * rowHeight));
        try
        {
            for (int i = 0; i < areas.Length; i++)
            {
                var area = areas[i];
                var page = ZoneJournal.Of(area.Scene);
                float y = i * rowHeight;
                if (GUI.Button(new Rect(0, y, 637, 38), GUIContent.none, area == zoneSelected ? theme.Action : theme.Tab)) { zoneSelected = area; zoneMessage = null; }
                var color = area == zoneSelected ? AtlasBoardSkin.Ink : page.Claimed ? AtlasBoardSkin.Muted : AtlasBoardSkin.Light;
                Text(new Rect(13, y, 330, 38), area.Name, finderRowLabel, color);
                Text(new Rect(350, y, 150, 38), area.Levels, finderRowLabel, color);
                string state = !page.Visited ? "Not visited" : page.Claimed ? page.Kept ? "Mastered" : "Claim keepsake" : page.Finished ? "Claim reward" : $"{page.Done}/{page.Total}";
                Text(new Rect(505, y, 120, 38), state, zoneCount, area == zoneSelected ? AtlasBoardSkin.Ink : page.Claimed ? !page.Kept ? AtlasBoardSkin.Gold : color : page.Finished ? AtlasBoardSkin.Gold : color);
            }
            if (areas.Length == 0) Text(new Rect(8, 4, 510, 34), "No areas match your search.", detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndScrollView(); }

        skin.Panel(new Rect(719, 126, 437, 560));
        var player = GameData.PlayerStats;
        if (zoneSelected == null || player == null) return;
        {
            var page = ZoneJournal.Of(zoneSelected.Scene);
            Text(new Rect(741, 142, 396, 40), zoneSelected.Name, heading, AtlasBoardSkin.Gold);
            Text(new Rect(741, 184, 396, 24), zoneSelected.Levels, detail, AtlasBoardSkin.Muted);
            float y = 216;
            if (!page.Visited) Text(new Rect(741, y, 392, 48), "Visit this zone to see its goals.", journalText, AtlasBoardSkin.Light);
            foreach (var (goal, done, needed) in page.Goals)
            {
                var color = done >= needed ? EasyColor : AtlasBoardSkin.Light;
                Text(new Rect(741, y, 320, 24), ZoneJournal.Describe(goal, needed), detail, color);
                Text(new Rect(1062, y, 72, 24), done >= needed ? "Done" : $"{done}/{needed}", zoneGoalCount, color);
                y += 26;
                if (goal != ZoneJournal.Goal.Named || done >= needed) continue;
                var left = page.Known.Except(page.Named).Take(6).ToArray();
                if (left.Length == 0) continue;
                string names = "Not defeated yet: " + string.Join(", ", left) + ".";
                float height = Mathf.Min(58f, journalText.CalcHeight(new GUIContent(names), 376));
                Text(new Rect(757, y, 376, height), names, journalText, AtlasBoardSkin.Muted);
                y += height + 6;
            }
            var secret = SecretBosses.In(zoneSelected.Scene);
            if (secret != null)
            {
                y = Mathf.Max(y + 10, 420);
                Text(new Rect(741, y, 392, 24), page.Secret ? $"Secret boss: {secret.Full}" : "Secret boss: not found yet", detail, page.Secret ? EasyColor : EliteColor);
                Text(new Rect(741, y + 25, 392, 62), page.Secret ? $"{SecretBosses.Explain(secret.Call)} It carries {DungeonLoot.SecretRelic(zoneSelected.Scene, HeroicRewards.ActiveTier)?.ItemName ?? "a relic"}."
                    : SecretBosses.Hint(secret.Call), journalText, AtlasBoardSkin.Muted);
            }
            var (seals, gold, experience, tier) = ZoneJournal.RewardOf(zoneSelected, player);
            string mastery = $"Mastered: {ZoneJournal.MasteryGold:P0} more gold and {ZoneJournal.MasteryExperience:P0} more experience here.";
            Text(new Rect(741, 516, 392, 112), page.Claimed ? zoneMessage ?? (page.Kept ? mastery : $"{mastery} Its Keepsake of {zoneSelected.Name} is waiting for you.")
                : zoneMessage ?? $"Reward: the Keepsake of {zoneSelected.Name} +{(tier > 0 ? 5 : 3)} (unique), {AreaRewards.StatNames(zoneSelected.Scene)} scrolls, {DungeonContracts.SealName(seals, tier)}, essence, {EquipmentEnchantments.GemName(EquipmentEnchantments.ContractMaterial(tier))}, {gold:N0} gold, {experience:N0} experience, and for good {ZoneJournal.MasteryGold:P0} more gold and {ZoneJournal.MasteryExperience:P0} more experience here.", journalText, AtlasBoardSkin.Gold);
            bool gui = GUI.enabled;
            GUI.enabled = gui && (page.Finished && !page.Claimed || page.Claimed && !page.Kept);
            if (GUI.Button(new Rect(743, 632, 388, 36), page.Claimed ? page.Kept ? "Mastered" : "Claim keepsake" : "Claim reward", theme.Action)) ZoneJournal.Claim(zoneSelected, out zoneMessage);
            GUI.enabled = gui;
        }
    }
}
