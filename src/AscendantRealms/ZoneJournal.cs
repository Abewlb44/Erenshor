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
    // nothing else gives, stat scrolls, enchanting materials, Contract Seals, gold and experience; and masters the zone.
    // Normal and every Heroic Tier have their own page for each zone: the goals grow with the tier and new ones join them (a
    // medal in a dungeon run, the secret boss), and each page pays its own reward of that tier.
    internal static class ZoneJournal
    {
        internal enum Goal { Enemies, Named, Champions, Clear, Events, Medal, Secret, Vows }

        internal sealed class Page
        {
            internal string Scene;
            // Kept: its keepsake was given, which journals claimed before there were any still can have.
            internal bool Visited, Secret, Claimed, Kept;
            // Begun when all tiers shared one page: its goals stay as they were.
            internal bool Flat;
            // Medal: the best one earned in a dungeon run.
            internal int Enemies, Champions, Events, Clears, Medal;
            // Raids: the most vows sworn when the last boss fell.
            internal int Vows;
            internal int NeedVows => RaidVows.LastBoss(Scene) == null ? 0 : Harder >= GoldTier ? 3 : Harder >= SecretTier ? 2 : 1;
            // The difficulty it belongs to: 0 is Normal.
            internal int Tier;
            // What lives in the zone asks for this much on Normal.
            internal int BaseEnemies, BaseNamed, BaseChampions, BaseEvents;
            private int Harder => Flat ? 0 : Tier;
            internal int NeedEnemies => Math.Max(BaseEnemies + Harder, Mathf.CeilToInt(BaseEnemies * (1f + .15f * Harder)));
            internal int NeedNamed => Math.Min(BaseNamed, 5 + Harder / 2);
            internal int NeedChampions => BaseChampions == 0 ? 0 : BaseChampions + (BaseChampions >= 3 ? Harder / 2 : Harder / 4);
            internal int NeedClears => 1 + Harder / 4;
            internal int NeedEvents => BaseEvents == 0 ? 0 : BaseEvents + Harder / 3;
            internal int NeedMedal => Harder < MedalTier || !DungeonClear.IsDungeon(Scene) || !DungeonRuns.Runnable(Scene) ? 0 : (int)(Harder >= GoldTier ? DungeonRuns.Medal.Gold : DungeonRuns.Medal.Silver);
            internal bool NeedSecret => Harder >= SecretTier && SecretBosses.In(Scene) != null;
            internal readonly SortedSet<string> Known = new SortedSet<string>(StringComparer.Ordinal), Named = new SortedSet<string>(StringComparer.Ordinal);

            internal IEnumerable<(Goal Goal, int Done, int Needed)> Goals
            {
                get
                {
                    if (!Visited) yield break;
                    yield return (Goal.Enemies, Math.Min(Enemies, NeedEnemies), NeedEnemies);
                    if (NeedNamed > 0) yield return (Goal.Named, Math.Min(Named.Count, NeedNamed), NeedNamed);
                    if (NeedChampions > 0) yield return (Goal.Champions, Math.Min(Champions, NeedChampions), NeedChampions);
                    yield return (Goal.Clear, Math.Min(Clears, NeedClears), NeedClears);
                    if (NeedEvents > 0) yield return (Goal.Events, Math.Min(Events, NeedEvents), NeedEvents);
                    if (NeedMedal > 0) yield return (Goal.Medal, Medal >= NeedMedal ? 1 : 0, 1);
                    if (NeedVows > 0) yield return (Goal.Vows, Math.Min(Vows, NeedVows), NeedVows);
                    if (NeedSecret) yield return (Goal.Secret, Secret ? 1 : 0, 1);
                }
            }
            internal int Total => Goals.Count();
            internal int Done => Goals.Count(goal => goal.Done >= goal.Needed);
            internal bool Finished => Visited && Done == Total;
        }

        // A kill's marks, as sent to a co-op party with it.
        internal const int ChampionKill = 1, SecretKill = 2;
        private const int SecretSeals = 5;
        // From these tiers on, a silver medal, the secret boss and a gold medal are asked as well.
        internal const int MedalTier = 2, SecretTier = 3, GoldTier = 6;

        private static readonly Dictionary<(string Scene, int Tier), Page> pages = new Dictionary<(string, int), Page>();
        // Pages of tiers not played yet, only to be read.
        private static readonly Dictionary<(string Scene, int Tier), Page> previews = new Dictionary<(string, int), Page>();
        private static int clearScene, visitTier;
        private static bool clearCounted;
        private static float clearSeen;
        private static string path;
        private static int surveyed;
        private static float surveyAt, saveAt = -1f;
        private static bool hooked;

        internal static bool Listed(TravelZones.Area area) => area != null && area.MaxLevel >= 5 && (DungeonClear.IsDungeon(area.Scene) || DungeonClear.IsOutdoor(area.Scene) || DungeonClear.IsRaid(area.Scene));

        internal static TravelZones.Area[] Zones(string query)
        {
            string term = query?.Trim();
            return TravelZones.All.Where(area => Listed(area) && (string.IsNullOrEmpty(term) || area.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(area => area.MinLevel).ThenBy(area => area.MaxLevel).ThenBy(area => area.Name).ToArray();
        }

        internal static int ClearsAt(string scene, int tier) => pages.TryGetValue((scene, tier), out var page) ? page.Clears : 0;
        // What this life has done, for its score.
        internal static int LifeBosses => pages.Values.SelectMany(page => page.Named).Distinct(StringComparer.Ordinal).Count();
        internal static int LifeClears => pages.Values.Sum(page => page.Clears);
        // A new life starts an empty journal.
        internal static void Reborn() { pages.Clear(); previews.Clear(); surveyed = 0; saveAt = -1f; Save(); }

        internal static Page Of(string scene) => Of(scene, HeroicRewards.ActiveTier);
        internal static Page Of(string scene, int tier)
        {
            if (scene == null) return new Page { Tier = tier };
            if (pages.TryGetValue((scene, tier), out var page) || previews.TryGetValue((scene, tier), out page)) return page;
            return previews[(scene, tier)] = Fresh(scene, tier);
        }

        // A zone known from another tier has its goals ready.
        private static Page Fresh(string scene, int tier)
        {
            var page = new Page { Scene = scene, Tier = tier };
            foreach (var other in pages.Values.Where(one => one.Scene == scene && one.Visited))
            {
                page.Visited = true;
                page.Known.UnionWith(other.Known);
                page.BaseEnemies = Math.Max(page.BaseEnemies, other.BaseEnemies);
                page.BaseNamed = Math.Max(page.BaseNamed, Math.Max(other.BaseNamed, Math.Min(MostNamed, other.Known.Count)));
                page.BaseChampions = Math.Max(page.BaseChampions, other.BaseChampions);
                page.BaseEvents = Math.Max(page.BaseEvents, other.BaseEvents);
            }
            return page;
        }
        private const int MostNamed = 10;
        internal static bool Found(string scene) => Of(scene).Secret;
        // The first page finished masters the zone, on every tier; each further one adds a little.
        private const float FirstGold = .5f, FirstExperience = .1f, MoreGold = .05f, MoreExperience = .01f;
        internal static int Masteries(string scene) => pages.Values.Count(page => page.Claimed && page.Scene == scene);
        internal static bool Mastered(string scene) => Masteries(scene) > 0;
        internal static float MasteryGold(int masteries) => masteries <= 0 ? 0f : FirstGold + MoreGold * (masteries - 1);
        internal static float MasteryExperience(int masteries) => masteries <= 0 ? 0f : FirstExperience + MoreExperience * (masteries - 1);

        private static Page Open(string scene, int tier)
        {
            if (pages.TryGetValue((scene, tier), out var page)) return page;
            page = Fresh(scene, tier);
            previews.Clear();
            return pages[(scene, tier)] = page;
        }

        internal static string Describe(Goal goal, int needed) => goal switch
        {
            Goal.Enemies => $"Defeat {needed} enemies",
            Goal.Named => needed == 1 ? "Defeat a boss or named enemy" : $"Defeat {needed} different bosses or named enemies",
            Goal.Champions => needed == 1 ? "Defeat a champion" : $"Defeat {needed} champions",
            Goal.Clear => needed == 1 ? "Complete a full clear" : $"Complete {needed} full clears",
            Goal.Medal => "Earn a medal in a dungeon run",
            Goal.Secret => "Defeat the secret boss",
            Goal.Vows => needed == 1 ? "Defeat the last boss with a vow sworn" : $"Defeat the last boss with {needed} vows sworn",
            _ => needed == 1 ? "Win a zone event" : $"Win {needed} zone events"
        };

        internal static string Describe(Page page, Goal goal, int needed) => goal == Goal.Medal ? $"Earn {(page.NeedMedal >= (int)DungeonRuns.Medal.Gold ? "a gold medal" : "a silver medal or better")} in a dungeon run" : Describe(goal, needed);

        // A dungeon run was finished here.
        internal static void RunFinished(string scene, int tier, DungeonRuns.Medal medal) => Change(scene, tier, page => page.Medal = Math.Max(page.Medal, (int)medal));

        internal static void VowsKept(string scene, int tier, int vows) => Change(scene, tier, page => page.Vows = Math.Max(page.Vows, vows));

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
                    if (paid) Change(SceneManager.GetActiveScene().name, HeroicRewards.ActiveTier, page => page.Events++);
                };
            }
            string file = profile + ".zone-journal-v1";
            if (path != file)
            {
                Flush();
                path = file;
                surveyed = 0;
                clearScene = 0;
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
            int tier = HeroicRewards.ActiveTier;
            if (clearScene != active.handle) { clearScene = active.handle; clearCounted = false; visitTier = tier; }
            // A clear counts for the lowest tier any of it was done on.
            visitTier = Math.Min(visitTier, tier);
            if (DungeonClear.CompletedHere(active.name))
            {
                clearSeen = Time.unscaledTime;
                if (!clearCounted)
                {
                    clearCounted = true;
                    Change(active.name, visitTier, page => page.Clears++);
                }
            }
            // Not at once: a co-op guest can miss the host's updates for a few seconds during a finished clear.
            else if (clearCounted && Time.unscaledTime - clearSeen > 15f) { clearCounted = false; visitTier = tier; }
        }

        // What lives here decides the goals, once.
        private static bool Survey(Scene active)
        {
            var (enemies, common, named) = DungeonClear.Survey(active);
            if (enemies == 0) return false;
            // Raid bosses can come later in the raid.
            named = named.Union(DungeonClear.RaidBossNames(active.name)).ToList();
            int tier = HeroicRewards.ActiveTier;
            bool first = !pages.TryGetValue((active.name, tier), out var page) || !page.Visited;
            page = Open(active.name, tier);
            page.Known.UnionWith(named);
            if (!page.Visited)
            {
                page.Visited = true;
                page.BaseEnemies = Mathf.Clamp(enemies, 1, 50);
                page.BaseNamed = Math.Min(MostNamed, named.Count);
                page.BaseChampions = common >= 12 ? 3 : common >= 6 ? 1 : 0;
                page.BaseEvents = DungeonClear.IsOutdoor(active.name) && common >= 12 ? 2 : 0;
                previews.Clear();
            }
            if (first) UpdateSocialLog.LogAdd($"Zone journal: {page.Total} goals for {Name(active.name)} on {TierLadder.TierName(tier)}. See them in the Dungeon Finder.", "yellow");
            saveAt = Time.unscaledTime + 1f;
            return true;
        }

        private static string Name(string scene) => TravelZones.Find(scene)?.Name ?? scene;

        // A kill near the player, seen by this game or told by the co-op zone owner.
        internal static void Kill(string scene, string name, bool boss, int marks)
        {
            VillainStory.Kill(scene, boss);
            if (path == null || !Listed(TravelZones.Find(scene))) return;
            int tier = HeroicRewards.ActiveTier;
            bool first = (marks & SecretKill) != 0 && !Found(scene);
            Change(scene, tier, page =>
            {
                page.Enemies++;
                if ((marks & ChampionKill) != 0) page.Champions++;
                if ((marks & SecretKill) != 0) page.Secret = true;
                if (boss || page.Known.Contains(name)) page.Named.Add(name);
            });
            if (!first) return;
            DungeonContracts.AddSeals(SecretSeals, tier);
            UpdateSocialLog.LogAdd($"Zone journal: you found and defeated the secret boss of {Name(scene)}, {SecretBosses.In(scene)?.Full}! {DungeonContracts.SealName(SecretSeals, tier)}.", "yellow");
        }

        private static void Change(string scene, int tier, Action<Page> change)
        {
            if (path == null || !Listed(TravelZones.Find(scene))) return;
            var page = Open(scene, tier);
            var before = page.Goals.ToDictionary(goal => goal.Goal, goal => goal.Done >= goal.Needed);
            change(page);
            // Only its own tier counts towards a page.
            // Kills are common: write them together.
            if (saveAt < 0f) saveAt = Time.unscaledTime + 10f;
            foreach (var (goal, done, needed) in page.Goals)
                if (done >= needed && before.TryGetValue(goal, out bool was) && !was)
                {
                    saveAt = Time.unscaledTime;
                    UpdateSocialLog.LogAdd($"Zone journal: {Describe(page, goal, needed)} in {Name(scene)} on {TierLadder.TierName(tier)}. Done ({page.Done}/{page.Total})."
                        + (page.Finished && !page.Claimed ? " Every goal here is finished: claim your reward in the Dungeon Finder's Zone journal." : ""), "yellow");
                }
        }

        internal static (int Seals, int Gold, int Experience, int Tier) RewardOf(TravelZones.Area area, Stats player, int tier)
        {
            int zone = (area.MinLevel + area.MaxLevel + 1) / 2, level = Math.Max(1, Math.Min(player.Level, zone + 3));
            float outgrown = (float)level / Math.Max(1, player.Level);
            return (Mathf.RoundToInt((10 + zone / 3) * (1f + tier / 6f)), Mathf.RoundToInt(400 * zone * (1f + .25f * tier)), Math.Max(1, Mathf.RoundToInt(player.ExperienceToLevelUp / 3f * outgrown * outgrown)), tier);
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

        private static int KeepsakeQuality(Item item, int tier) => item == null || !EquipmentFusion.CanFuse(item) ? 1 : EquipmentFusion.StandardQuality(KeepsakeRank(tier));
        internal static int KeepsakeRank(int tier) => tier <= 0 ? 3 : 5 + tier / 3;

        internal static bool Claim(TravelZones.Area area, out string message) => Claim(area, HeroicRewards.ActiveTier, out message);
        internal static bool Claim(TravelZones.Area area, int tier, out string message)
        {
            var page = Of(area?.Scene, tier);
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            message = null;
            if (!(page.Finished || page.Claimed) || page.Claimed && page.Kept || player?.Myself == null || inventory == null || path == null) { message = "Finish every goal first."; return false; }
            var (seals, gold, experience, _) = RewardOf(area, player, tier);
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
            int masteries = Masteries(area.Scene);
            UpdateSocialLog.LogAdd($"Zone journal: {area.Name} finished on {TierLadder.TierName(tier)}! {message} Your mastery there: {MasteryGold(masteries):P0} more gold from enemies and {MasteryExperience(masteries):P0} more experience.", "yellow");
            return true;
        }

        // For the live test.
        internal static void Forget(string scene)
        {
            foreach (var key in pages.Keys.Where(key => key.Scene == scene).ToArray()) pages.Remove(key);
            previews.Clear();
            surveyed = 0;
        }
        internal static void Reload() { Flush(); Load(); }
        internal static void LoadForTest() => Load();
        internal static void Finish(string scene)
        {
            Change(scene, HeroicRewards.ActiveTier, page =>
            {
                page.Enemies = page.NeedEnemies; page.Champions = page.NeedChampions; page.Events = page.NeedEvents; page.Clears = page.NeedClears; page.Medal = page.NeedMedal; page.Vows = page.NeedVows; page.Secret = true;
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
            previews.Clear();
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
                        Scene = fields[0], Visited = fields[1] == "1", Clears = Number(2), Secret = fields[3] == "1", Claimed = fields[4] == "1",
                        Enemies = Number(5), Champions = Number(6), Events = Number(7),
                        BaseEnemies = Number(8), BaseNamed = Number(9), BaseChampions = Number(10), BaseEvents = Number(11)
                    };
                    foreach (var name in fields[12].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) page.Known.Add(Uri.UnescapeDataString(name));
                    foreach (var name in fields[13].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) page.Named.Add(Uri.UnescapeDataString(name));
                    if (fields.Length > 14) page.Tier = Mathf.Clamp(Number(14), 0, TierLadder.Highest);
                    page.Kept = fields.Length > 15 && fields[15] == "1";
                    // Older files have one page for all tiers. It stays with the tier it was worked on, asking what it asked.
                    if (fields.Length > 17) { page.Flat = fields[16] == "1"; page.Medal = Number(17); }
                    else page.Flat = page.Tier > 0;
                    if (fields.Length > 18) page.Vows = Number(18);
                    pages[(page.Scene, page.Tier)] = page;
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
                    text.Append(string.Join("|", page.Scene, Flag(page.Visited), page.Clears.ToString(CultureInfo.InvariantCulture), Flag(page.Secret), Flag(page.Claimed),
                        FormattableString.Invariant($"{page.Enemies}|{page.Champions}|{page.Events}|{page.BaseEnemies}|{page.BaseNamed}|{page.BaseChampions}|{page.BaseEvents}"),
                        Names(page.Known), Names(page.Named), page.Tier.ToString(CultureInfo.InvariantCulture), Flag(page.Kept), Flag(page.Flat), page.Medal.ToString(CultureInfo.InvariantCulture), page.Vows.ToString(CultureInfo.InvariantCulture))).Append('\n');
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
        int shown = DungeonContracts.ContractTier;
        if (!areas.Contains(zoneSelected))
            zoneSelected = areas.FirstOrDefault(area => area.Scene == SceneManager.GetActiveScene().name) ?? areas.FirstOrDefault();
        const int rowHeight = 43;
        zoneScroll = GUI.BeginScrollView(new Rect(40, 174, 661, 512), zoneScroll, new Rect(0, 0, 640, areas.Length * rowHeight));
        try
        {
            for (int i = 0; i < areas.Length; i++)
            {
                var area = areas[i];
                var page = ZoneJournal.Of(area.Scene, shown);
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
            var page = ZoneJournal.Of(zoneSelected.Scene, shown);
            Text(new Rect(741, 132, 396, 38), zoneSelected.Name, heading, AtlasBoardSkin.Gold);
            Text(new Rect(741, 169, 396, 24), $"{zoneSelected.Levels} · {TierLadder.TierName(shown)} goals", detail, AtlasBoardSkin.Muted);
            float y = 197;
            if (!page.Visited) Text(new Rect(741, y, 392, 48), "Visit this zone to see its goals.", journalText, AtlasBoardSkin.Light);
            foreach (var (goal, done, needed) in page.Goals)
            {
                var color = done >= needed ? EasyColor : AtlasBoardSkin.Light;
                Text(new Rect(741, y, 320, 24), ZoneJournal.Describe(page, goal, needed), detail, color);
                Text(new Rect(1062, y, 72, 24), done >= needed ? "Done" : $"{done}/{needed}", zoneGoalCount, color);
                y += 26;
                if (goal != ZoneJournal.Goal.Named || done >= needed) continue;
                var left = page.Known.Except(page.Named).Take(6).ToArray();
                if (left.Length == 0) continue;
                // As many names as fit, and how many more there are.
                float most = page.Total > 5 ? 40f : 60f;
                int all = page.Known.Except(page.Named).Count();
                string Names(int shown) => "Not defeated yet: " + string.Join(", ", left.Take(shown)) + (all > shown ? $" and {all - shown} more." : ".");
                int fit = left.Length;
                while (fit > 1 && journalText.CalcHeight(new GUIContent(Names(fit)), 376) > most) fit--;
                string names = Names(fit);
                float height = Mathf.Min(most, journalText.CalcHeight(new GUIContent(names), 376));
                Text(new Rect(757, y, 376, height), names, journalText, AtlasBoardSkin.Muted);
                y += height + 6;
            }
            var secret = SecretBosses.In(zoneSelected.Scene);
            if (secret != null)
            {
                y = Mathf.Max(y + 4, 414);
                Text(new Rect(741, y, 392, 24), page.Secret ? $"Secret boss: {secret.Full}" : "Secret boss: not found yet", detail, page.Secret ? EasyColor : EliteColor);
                Text(new Rect(741, y + 25, 392, 62), page.Secret ? $"{SecretBosses.Explain(secret.Call)} It carries {DungeonLoot.SecretRelic(zoneSelected.Scene, shown)?.ItemName ?? "a relic"}."
                    : SecretBosses.Hint(secret.Call), journalText, AtlasBoardSkin.Muted);
            }
            var (seals, gold, experience, tier) = ZoneJournal.RewardOf(zoneSelected, player, shown);
            int masteries = ZoneJournal.Masteries(zoneSelected.Scene);
            string mastery = $"{TierLadder.TierName(shown)} mastered. In all, you get {ZoneJournal.MasteryGold(masteries):P0} more gold and {ZoneJournal.MasteryExperience(masteries):P0} more experience here. Other tiers have goals and rewards of their own.";
            Text(new Rect(741, 516, 392, 112), page.Claimed ? zoneMessage ?? (page.Kept ? mastery : $"{mastery} Its Keepsake of {zoneSelected.Name} is waiting for you.")
                : zoneMessage ?? $"Reward: the Keepsake of {zoneSelected.Name} +{ZoneJournal.KeepsakeRank(tier)} (unique{(tier > 0 ? $", Tier {tier}" : "")}), {AreaRewards.StatNames(zoneSelected.Scene)} scrolls, {DungeonContracts.SealName(seals, tier)}, essence, {EquipmentEnchantments.GemName(EquipmentEnchantments.ContractMaterial(tier))}, {gold:N0} gold, {experience:N0} experience, and for good {ZoneJournal.MasteryGold(masteries + 1) - ZoneJournal.MasteryGold(masteries):P0} more gold and {ZoneJournal.MasteryExperience(masteries + 1) - ZoneJournal.MasteryExperience(masteries):P0} more experience here.", journalText, AtlasBoardSkin.Gold);
            bool gui = GUI.enabled;
            GUI.enabled = gui && (page.Finished && !page.Claimed || page.Claimed && !page.Kept);
            if (GUI.Button(new Rect(743, 632, 388, 36), page.Claimed ? page.Kept ? "Mastered" : "Claim keepsake" : "Claim reward", theme.Action)) ZoneJournal.Claim(zoneSelected, shown, out zoneMessage);
            GUI.enabled = gui;
        }
    }
}
