using System;
using System.Linq;
using AscendantRealms;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed class DungeonFinder
    {
        private sealed class Trip
        {
            internal string Profile, Origin, Destination;
            internal Vector3 Landing;
            internal bool Sun;
            internal float Heading;
        }

        private Trip trip;
        private float nextTravel;
        private string pendingScene;
        private float pendingUntil;
        private string lastScene;

        internal static TravelZones.Area[] Find(bool raids, string query)
        {
            var kind = raids ? TravelZones.Category.Raid : TravelZones.Category.Dungeon;
            string term = query?.Trim();
            return TravelZones.All.Where(area => area.Kind == kind
                && (string.IsNullOrEmpty(term) || area.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(area => area.MinLevel).ThenBy(area => area.MaxLevel).ThenBy(area => area.Name).ToArray();
        }

        internal void Update(Stats player)
        {
            if (GameData.Zoning || GameData.InCharSelect) return;
            string scene = SceneManager.GetActiveScene().name;
            if (pendingScene != null && (scene == pendingScene || Time.unscaledTime > pendingUntil))
                pendingScene = null;
            if (trip != null && (trip.Profile != FusionTestSession.StoragePath(player)
                || pendingScene == null && lastScene != scene && scene != trip.Destination))
                trip = null;
            lastScene = scene;
        }

        internal string ReturnName(Stats player) => trip != null && trip.Profile == FusionTestSession.StoragePath(player)
            && SceneManager.GetActiveScene().name == trip.Destination
            ? TravelZones.Find(trip.Origin)?.Name ?? trip.Origin : null;

        internal string EntryBlock(Stats player, TravelZones.Area area)
        {
            string blocked = TravelBlock(player);
            if (blocked != null) return blocked;
            if (area == null || area.Kind == TravelZones.Category.World || !Application.CanStreamedLevelBeLoaded(area.Scene))
                return "This entrance is unavailable.";
            return SceneManager.GetActiveScene().name == area.Scene ? "You are already in this area." : null;
        }

        internal string ReturnBlock(Stats player) => TravelBlock(player)
            ?? (ReturnName(player) == null || !Application.CanStreamedLevelBeLoaded(trip.Origin)
                ? "There is no active return trip." : null);

        private string TravelBlock(Stats player)
        {
            if (GameData.Zoning || pendingScene != null || Time.unscaledTime < nextTravel) return "Wait for travel to finish.";
            if (!FusionTestSession.IsActive(player) || !player.Myself.Alive || GameData.SceneChange == null)
                return "Travel is available on a living character.";
            if (GameData.InCombat) return "Leave combat before traveling.";
            if (SceneManager.GetActiveScene().name == "Detention") return "Use the prison’s exit before traveling.";
            return null;
        }

        internal bool TryEnter(Stats player, TravelZones.Area area, out string message)
        {
            message = EntryBlock(player, area);
            if (message != null) return false;
            var actor = player.Myself.transform;
            string origin = SceneManager.GetActiveScene().name;
            var departure = ReturnName(player) == null ? new Trip
            {
                Profile = FusionTestSession.StoragePath(player), Origin = origin, Landing = actor.position,
                Heading = actor.eulerAngles.y, Sun = GameData.usingSun
            } : trip;
            if (!Travel(area.Scene, area.Entrance, area.Sun, area.Heading, out message)) return false;
            departure.Destination = area.Scene;
            trip = departure;
            UpdateSocialLog.LogAdd(new ChatLogLine($"Traveling to {area.Name}.", ChatLogLine.LogType.SystemMessages, "yellow"));
            return true;
        }

        internal bool TryReturn(Stats player, out string message)
        {
            message = ReturnBlock(player);
            if (message != null) return false;
            if (!Travel(trip.Origin, trip.Landing, trip.Sun, trip.Heading, out message)) return false;
            trip = null;
            return true;
        }

        private bool Travel(string scene, Vector3 landing, bool sun, float heading, out string message)
        {
            try
            {
                GameData.SceneChange.ChangeSceneSafe(scene, landing, sun, heading);
                pendingScene = scene;
                pendingUntil = Time.unscaledTime + 40f;
                nextTravel = Time.unscaledTime + 1f;
                message = null;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[AscendantRealms] Dungeon Finder travel. " + ex);
                message = "Could not start travel. Try again once the area finishes loading.";
                return false;
            }
        }
    }
}

public partial class AscendantRealmsPlugin
{
    private static readonly string[] FinderTabs = { "Dungeons", "Raids", "Zone journal" };
    private readonly DungeonFinder dungeonFinder = new DungeonFinder();
    private bool showDungeonFinder, finderRaids, finderZones;
    private string finderSearch = "", finderMessage;
    private Vector2 finderScroll;
    private TravelZones.Area finderSelected;
    private GUIStyle finderRowLabel, journalText;
    private bool finderJournal;
    private int finderJournalTier;
    private Vector2 journalScroll;
    private readonly System.Collections.Generic.Dictionary<string, string> journalLoot = new System.Collections.Generic.Dictionary<string, string>();

    // The live test opens the finder on an area, or closes it.
    internal void ShowFinderForTest(TravelZones.Area area)
    {
        open = showDungeonFinder = area != null;
        finderRaids = finderJournal = finderZones = false;
        finderSelected = area;
    }

    internal void ShowZoneJournalForTest(TravelZones.Area area)
    {
        ShowFinderForTest(area);
        finderZones = true;
        zoneSelected = area;
    }

    private void DrawDungeonFinder()
    {
        var player = GameData.PlayerStats;
        finderRowLabel ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleLeft };
        skin.Panel(new Rect(18, 68, 1164, 653));
        AtlasBoardSkin.Header(new Rect(21, 71, 1158, 41));
        Text(new Rect(40, 73, 600, 37), "Dungeon Finder", heading, AtlasBoardSkin.Light);

        var difficulty = HeroicRewards.ActiveTier;
        Text(new Rect(862, 75, 292, 32), difficulty == 0 ? "Normal difficulty" : $"Heroic Tier {difficulty}",
            detail, AtlasBoardSkin.Gold);

        int tab = theme.Tabs(new Rect(41, 126, 330, 30), finderZones ? 2 : finderRaids ? 1 : 0, FinderTabs);
        bool raids = tab == 1;
        finderZones = tab == 2;
        string query = GUI.TextField(new Rect(484, 127, 217, 27), finderSearch, 72);
        Text(new Rect(386, 126, 98, 30), "Find an area", detail, AtlasBoardSkin.Muted);
        if (finderRaids != raids || query != finderSearch)
        {
            finderRaids = raids;
            finderSearch = query;
            finderScroll = Vector2.zero;
            finderMessage = null;
        }

        if (finderZones)
        {
            DrawZoneJournal(finderSearch);
            return;
        }
        var areas = DungeonFinder.Find(finderRaids, finderSearch);
        if (!areas.Contains(finderSelected)) finderSelected = areas.FirstOrDefault();
        bool journal = finderJournal && finderSelected != null && !finderRaids && TierBossMechanics.Tiered(finderSelected.Scene);
        if (journal) DrawBossJournal(finderSelected);
        else {
        const int rowHeight = 43;
        finderScroll = GUI.BeginScrollView(new Rect(40, 174, 661, 512), finderScroll,
            new Rect(0, 0, 640, areas.Length * rowHeight));
        try
        {
            for (int i = 0; i < areas.Length; i++)
            {
                var area = areas[i];
                float y = i * rowHeight;
                if (GUI.Button(new Rect(0, y, 637, 38), GUIContent.none, area == finderSelected ? theme.Action : theme.Tab))
                {
                    finderSelected = area;
                    finderMessage = null;
                }
                var color = area == finderSelected ? AtlasBoardSkin.Ink : AtlasBoardSkin.Light;
                Text(new Rect(13, y, 390, 38), area.Name, finderRowLabel, color);
                Text(new Rect(437, y, 188, 38), area.Levels, finderRowLabel, color);
            }
            if (areas.Length == 0)
                Text(new Rect(8, 4, 510, 34), "No areas match your search.", detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndScrollView(); }
        }

        skin.Panel(new Rect(719, 126, 437, 560));
        if (finderSelected != null)
        {
            Text(new Rect(741, 150, 396, 53), finderSelected.Name, heading, AtlasBoardSkin.Gold);
            Text(new Rect(741, 214, 396, 26), finderSelected.Levels, detail, AtlasBoardSkin.Light);
            Text(new Rect(741, 245, 396, 26), finderRaids ? "Raid entrance" : "Dungeon entrance", detail, AtlasBoardSkin.Muted);
            Text(new Rect(741, 282, 388, 78), finderRaids ? "You can enter alone. Raid encounters keep their raid difficulty."
                : "You can enter alone or with your current party.", detail, AtlasBoardSkin.Light);
            var twist = finderRaids ? DungeonTwists.Twist.None : DungeonTwists.For(finderSelected.Scene, DungeonTwists.Today);
            if (twist != DungeonTwists.Twist.None)
            {
                journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
                Text(new Rect(741, 536, 392, 70), $"Today's twist: {twist}. {DungeonTwists.Describe(twist)}", journalText, AtlasBoardSkin.Gold);
            }
            string blocked = dungeonFinder.EntryBlock(player, finderSelected);
            bool gui = GUI.enabled;
            GUI.enabled = gui && blocked == null;
            if (GUI.Button(new Rect(743, 385, 388, 36), "Travel to entrance", theme.Action))
            {
                if (dungeonFinder.TryEnter(player, finderSelected, out finderMessage)) open = false;
            }
            GUI.enabled = gui;
            Text(new Rect(741, 430, 392, 55), finderMessage ?? blocked ?? "Travel is available out of combat.",
                detail, AtlasBoardSkin.Muted);
            bool hasJournal = !finderRaids && TierBossMechanics.Tiered(finderSelected.Scene);
            GUI.enabled = gui && hasJournal;
            if (GUI.Button(new Rect(743, 495, 388, 34), journal ? "Back to the list" : "Boss journal", theme.Tab))
            {
                finderJournal = !journal;
                finderJournalTier = Math.Max(0, difficulty);
                journalScroll = Vector2.zero;
            }
            GUI.enabled = gui;
            if (!hasJournal && twist == DungeonTwists.Twist.None)
                Text(new Rect(741, 534, 392, 40), "No boss journal for this area yet.", detail, AtlasBoardSkin.Muted);
        }
        string returnName = dungeonFinder.ReturnName(player);
        if (returnName != null)
        {
            bool gui = GUI.enabled;
            string blocked = dungeonFinder.ReturnBlock(player);
            GUI.enabled = gui && blocked == null;
            if (GUI.Button(new Rect(743, 609, 388, 35), new GUIContent($"Return to {returnName}", blocked), theme.Tab))
            {
                if (dungeonFinder.TryReturn(player, out finderMessage)) open = false;
            }
            GUI.enabled = gui;
        }
    }
}

public partial class AscendantRealmsPlugin
{
    // Each boss of the selected dungeon: its moves at the chosen Heroic Tier and the gear it can drop there.
    private void DrawBossJournal(TravelZones.Area area)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        Text(new Rect(40, 174, 300, 28), "Boss journal", detail, AtlasBoardSkin.Gold);
        if (GUI.Button(new Rect(430, 174, 30, 26), "‹", theme.Tab)) finderJournalTier = Math.Max(0, finderJournalTier - 1);
        Text(new Rect(466, 174, 196, 28), finderJournalTier == 0 ? "Normal mode" : $"Heroic Tier {finderJournalTier}", detail, AtlasBoardSkin.Light);
        if (GUI.Button(new Rect(668, 174, 30, 26), "›", theme.Tab)) finderJournalTier = Math.Min(10, finderJournalTier + 1);
        const float width = 640;
        var entries = TierBossMechanics.Bosses(area.Scene).Select(boss =>
        {
            var lines = TierBossMechanics.JournalFor(boss, finderJournalTier);
            string key = area.Scene + "|" + boss + "|" + finderJournalTier;
            if (!journalLoot.TryGetValue(key, out string loot))
            {
                var drops = DungeonLoot.BossDrops(area.Scene, boss, finderJournalTier).Select(item => item.ItemName).Take(8).ToArray();
                journalLoot[key] = loot = drops.Length == 0 ? "Drops: its usual loot." : "Drops: " + string.Join(", ", drops) + ".";
            }
            return (Boss: boss, Lines: lines, Loot: loot);
        }).ToArray();
        float Height(string text) => journalText.CalcHeight(new GUIContent(text), width - 16);
        if (entries.Length == 0)
            Text(new Rect(40, 214, 640, 60), "Bosses appear here once you have met them in this dungeon.", detail, AtlasBoardSkin.Muted);
        float total = entries.Sum(entry => 34 + entry.Lines.Sum(line => Height(line) + 4) + Height(entry.Loot) + 18);
        journalScroll = GUI.BeginScrollView(new Rect(40, 208, 661, 478), journalScroll, new Rect(0, 0, width, total));
        try
        {
            float y = 0;
            foreach (var entry in entries)
            {
                Text(new Rect(0, y, width, 30), entry.Boss, heading, AtlasBoardSkin.Gold);
                y += 34;
                foreach (var line in entry.Lines)
                {
                    float h = Height(line);
                    Text(new Rect(8, y, width - 16, h), line, journalText,
                        line.Contains("(") && line.Contains("active") ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
                    y += h + 4;
                }
                float lootHeight = Height(entry.Loot);
                Text(new Rect(8, y, width - 16, lootHeight), entry.Loot, journalText, AtlasBoardSkin.Gold);
                y += lootHeight + 18;
            }
        }
        finally { GUI.EndScrollView(); }
    }
}
