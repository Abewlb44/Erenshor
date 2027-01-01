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

        // Starts a dungeon run: to the entrance, also from inside the same dungeon, so everything is there again.
        internal bool TryRun(Stats player, TravelZones.Area area, DungeonRuns.Kind kind, int mask, out string message, DungeonTrials.Trial trial = null, DungeonMaps.Map map = null)
        {
            message = DungeonRuns.Block(area, kind) ?? TravelBlock(player);
            if (message != null) return false;
            var back = BackFromRun(player);
            if (SceneManager.GetActiveScene().name != area.Scene)
            {
                if (!TryEnter(player, area, out message)) return false;
                DungeonRuns.Prepare(area, kind, mask, stay: false, trial, map);
                DungeonRuns.Back = back;
                return true;
            }
            // Other players here would be left behind: the area is only reset.
            bool stay = CoopInvites.Running && DungeonClear.PlayersHere(area.Scene).Any();
            if (!stay && !Travel(area.Scene, area.Entrance, area.Sun, area.Heading, out message)) return false;
            DungeonRuns.Prepare(area, kind, mask, stay, trial, map);
            DungeonRuns.Back = stay ? null : back;
            return true;
        }

        // Where a run began. Started inside a dungeon that was itself reached with the finder, it is where that trip began: the
        // dungeon would be full of enemies again.
        internal sealed class Place
        {
            internal string Scene;
            internal Vector3 Landing;
            internal bool Sun;
            internal float Heading;
            internal string Name => TravelZones.Find(Scene)?.Name ?? DungeonContracts.ZoneName(Scene);
        }

        private Place BackFromRun(Stats player)
        {
            var actor = player.Myself.transform;
            string here = SceneManager.GetActiveScene().name;
            if (DungeonClear.IsDungeon(here) && ReturnName(player) != null)
                return new Place { Scene = trip.Origin, Landing = trip.Landing, Sun = trip.Sun, Heading = trip.Heading };
            // Another run straight after the last keeps the first starting place.
            if (DungeonRuns.Back != null && here == DungeonRuns.LastScene) return DungeonRuns.Back;
            return new Place { Scene = here, Landing = actor.position, Sun = GameData.usingSun, Heading = actor.eulerAngles.y };
        }

        internal bool ReturnFromRun(Stats player, Place back, out string message)
        {
            message = back == null ? "There is nowhere to return to." : TravelBlock(player);
            if (message != null) return false;
            if (back.Scene == SceneManager.GetActiveScene().name)
            {
                // Begun in this very dungeon.
                var actor = player.Myself.transform;
                var controller = actor.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;
                actor.SetPositionAndRotation(back.Landing + .2f * Vector3.up, Quaternion.Euler(0, back.Heading, 0));
                if (controller != null) controller.enabled = true;
                Physics.SyncTransforms();
                return true;
            }
            if (!Application.CanStreamedLevelBeLoaded(back.Scene)) { message = "That place cannot be reached now."; return false; }
            if (!Travel(back.Scene, back.Landing, back.Sun, back.Heading, out message)) return false;
            trip = null;
            UpdateSocialLog.LogAdd(new ChatLogLine($"Returning to {back.Name}.", ChatLogLine.LogType.SystemMessages, "yellow"));
            return true;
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
    private static readonly string[] FinderTabs = { "Dungeons", "Raids", "Journal", "Contracts", "Maps", "Bestiary" };
    private readonly DungeonFinder dungeonFinder = new DungeonFinder();
    internal static bool ReturnFromRun(DungeonFinder.Place back, out string message)
    {
        message = "Try again in a moment.";
        return activeAtlas != null && activeAtlas.dungeonFinder.ReturnFromRun(GameData.PlayerStats, back, out message);
    }
    private bool showDungeonFinder, finderRaids, finderZones, finderTrials;
    private string finderSearch = "", finderMessage;
    private Vector2 finderScroll;
    private TravelZones.Area finderSelected;
    private GUIStyle finderRowLabel, journalText;
    private bool finderJournal, finderRuns;
    private DungeonRuns.Kind runKind;
    private int runTwists;
    private string runMessage;
    private int finderJournalTier;
    private Vector2 journalScroll;
    private readonly System.Collections.Generic.Dictionary<string, string> journalLoot = new System.Collections.Generic.Dictionary<string, string>();

    // The live test opens the finder on an area, or closes it.
    internal void ShowBossJournalForTest(TravelZones.Area area, int tier)
    {
        ShowFinderForTest(area);
        finderJournal = area != null;
        finderJournalTier = tier;
    }

    internal void ShowFinderForTest(TravelZones.Area area)
    {
        open = showDungeonFinder = area != null;
        showStatSheet = false;
        finderJournal = finderZones = finderRuns = finderTrials = finderMaps = finderBeasts = false;
        finderRaids = area != null && DungeonClear.IsRaid(area.Scene);
        finderSelected = area;
    }

    internal string FinderTierBlockedForTest(Stats player, int step) => activeAtlas.heroic == null ? "not connected" : activeAtlas.FinderTierBlocked(player, activeAtlas.heroic.Difficulty + step);
    internal bool ChangeFinderTierForTest(Stats player, int step) => activeAtlas.ChangeFinderTier(player, step);

    internal void ShowZoneJournalForTest(TravelZones.Area area)
    {
        ShowFinderForTest(area);
        finderZones = true;
        zoneSelected = area;
    }

    private GUIStyle finderTierLabel, finderTierHint;
    private float nextFinderTier;

    // Why the difficulty cannot go to this tier now, or null when it can.
    internal string FinderTierBlocked(Stats player, int tier)
    {
        if (heroic?.Active != true || !heroic.ProfileReady(player)) return "The difficulty cannot be changed yet.";
        if (tier < 0 || tier > heroic.MaximumDifficulty) return "";
        if (DungeonRuns.Stage == DungeonRuns.Phase.Countdown || DungeonRuns.Stage == DungeonRuns.Phase.Running) return "Finish or give up the run to change this.";
        if (heroic.InTrial) return "This trial uses its own difficulty.";
        if (tier > heroic.Difficulty && !TierLadder.Allowed(tier)) return $"{TierLadder.TierName(tier)} is locked: clear every dungeon on {TierLadder.TierName(tier - 1)}, then win its trial.";
        if (tier < TierLadder.Lowest) return $"This life began on World Tier {TierLadder.Lowest}: it cannot go lower.";
        if (TierTrial.Going) return "Finish the trial to change this.";
        return heroic.CanChangeTier(player, tier) ? null : "";
    }

    internal bool ChangeFinderTier(Stats player, int step) =>
        heroic != null && FinderTierBlocked(player, heroic.Difficulty + step) == null && heroic.ChangeTier(player, heroic.Difficulty + step);

    // The same choice as on the Heroic tab.
    private void DrawFinderDifficulty(Stats player)
    {
        finderTierLabel ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleCenter };
        finderTierHint ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleRight };
        int shown = DungeonContracts.ContractTier;
        Text(new Rect(836, 76, 206, 32), shown == 0 ? "Normal difficulty" : $"Heroic Tier {shown}", finderTierLabel, AtlasBoardSkin.Gold);
        try
        {
            if (Time.unscaledTime >= nextFinderTier)
            {
                nextFinderTier = Time.unscaledTime + 1f;
                heroic = HeroicProgression.Connect(out heroicConnection);
                heroic?.EnsureProfile(player);
            }
            if (heroic?.Active != true) return;
            int tier = heroic.Difficulty;
            string down = FinderTierBlocked(player, tier - 1), up = FinderTierBlocked(player, tier + 1);
            string hint = shown != tier ? $"You chose {TierLadder.TierName(tier)}; this area is on {TierLadder.TierName(shown)}." : !string.IsNullOrEmpty(up) ? up : down;
            if (string.IsNullOrEmpty(hint) && shown > 0) hint = TierWorlds.NameOf(shown);
            if (!string.IsNullOrEmpty(hint)) Text(new Rect(300, 76, 412, 32), hint, finderTierHint, AtlasBoardSkin.Muted);
            int step = 0;
            if (HeroicButton(new Rect(726, 77, 104, 29), "Lower", down == null)) step = -1;
            if (HeroicButton(new Rect(1048, 77, 104, 29), "Raise", up == null)) step = 1;
            if (step == 0) return;
            heroicDifficultyFeedback = "";
            if (ChangeFinderTier(player, step)) finderMessage = trialMessage = zoneMessage = null;
        }
        catch (Exception exception) when (exception is System.Reflection.TargetInvocationException || exception is ArgumentException
            || exception is InvalidCastException || exception is InvalidOperationException)
        {
            if (heroicFeedback != exception.Message) Debug.LogWarning("[AscendantRealms] Finder difficulty: " + exception);
            heroicFeedback = exception.Message;
        }
    }

    private void DrawDungeonFinder()
    {
        var player = GameData.PlayerStats;
        finderRowLabel ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleLeft };
        skin.Panel(new Rect(18, 68, 1164, 653));
        AtlasBoardSkin.Header(new Rect(21, 71, 1158, 41));
        Text(new Rect(40, 73, 600, 37), "Dungeon Finder", heading, AtlasBoardSkin.Light);

        DrawFinderDifficulty(player);

        int tab = theme.Tabs(new Rect(41, 126, 486, 30), finderBeasts ? 5 : finderMaps ? 4 : finderTrials ? 3 : finderZones ? 2 : finderRaids ? 1 : 0, FinderTabs);
        bool raids = tab == 1;
        finderZones = tab == 2;
        if (finderTrials != (tab == 3)) { finderTrials = tab == 3; trialMessage = null; }
        if (finderMaps != (tab == 4)) { finderMaps = tab == 4; mapMessage = null; }
        finderBeasts = tab == 5;
        if (finderBeasts)
        {
            DrawBestiary();
            return;
        }
        if (finderMaps)
        {
            DrawDungeonMaps(player);
            return;
        }
        if (finderTrials)
        {
            DrawDungeonTrials(player);
            return;
        }
        string query = GUI.TextField(new Rect(541, 127, 160, 27), finderSearch, 72);
        if (query.Length == 0) Text(new Rect(549, 132, 146, 24), "Find an area", detail, AtlasBoardSkin.Muted);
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
        bool runs = finderRuns && finderSelected != null && !finderRaids && DungeonRuns.Runnable(finderSelected.Scene);
        bool journal = !runs && finderJournal && finderSelected != null && !finderRaids && TierBossMechanics.Tiered(finderSelected.Scene);
        if (runs) DrawDungeonRuns(finderSelected, player);
        else if (journal) DrawBossJournal(finderSelected);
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
            if (GUI.Button(new Rect(743, 495, 190, 34), journal ? "Back to the list" : "Boss journal", theme.Tab))
            {
                finderJournal = !journal;
                finderRuns = false;
                finderJournalTier = Math.Max(0, DungeonContracts.ContractTier);
                journalScroll = Vector2.zero;
            }
            GUI.enabled = gui && !finderRaids && DungeonRuns.Runnable(finderSelected.Scene);
            if (GUI.Button(new Rect(941, 495, 190, 34), runs ? "Back to the list" : "Dungeon runs", theme.Tab))
            {
                finderRuns = !runs;
                finderJournal = false;
                runMessage = null;
            }
            GUI.enabled = gui;
            if (finderRaids && RaidVows.LastBoss(finderSelected.Scene) is string lastBoss)
            {
                journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
                Text(new Rect(741, 534, 392, 72), $"Raid vows: meet up to three optional goals, then swear them before you attack {lastBoss}. Each makes the fight harder and pays more. Its goals and secret boss are in the Zone journal.", journalText, AtlasBoardSkin.Gold);
            }
            else if (!hasJournal && twist == DungeonTwists.Twist.None)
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
    internal void ShowRunsForTest(TravelZones.Area area, DungeonRuns.Kind kind, int mask)
    {
        ShowFinderForTest(area);
        finderRuns = true;
        runKind = kind;
        runTwists = mask;
    }

    // The runs of the selected dungeon: the kind, its twists, what it pays, the records, and the start.
    private void DrawDungeonRuns(TravelZones.Area area, Stats player)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        const float width = 655;
        int tier = DungeonContracts.ContractTier;
        int kind = theme.Tabs(new Rect(40, 174, 260, 30), (int)runKind, new[] { "Timed run", "Boss rush" });
        if (kind != (int)runKind) { runKind = (DungeonRuns.Kind)kind; runMessage = null; }
        Text(new Rect(316, 174, 380, 30), $"{area.Name} · {TierLadder.TierName(tier)}", detail, AtlasBoardSkin.Gold);
        Text(new Rect(40, 212, width, 44), runKind == DungeonRuns.Kind.Timed
            ? "Race a full clear from the entrance: every boss and most of the enemies. Each death costs 30 seconds, and leaving ends the run."
            : "The dungeon's bosses come to you at the entrance, one right after another. Each death costs 30 seconds, and leaving ends the run.", journalText, AtlasBoardSkin.Light);
        Text(new Rect(40, 262, width, 24), "Twists: stack as many as you like for better rewards. They replace today's.", detail, AtlasBoardSkin.Gold);
        var choices = DungeonTwists.Choices(area.Scene);
        runTwists &= DungeonTwists.MaskFor(area.Scene);
        float y = 288;
        foreach (var twist in choices)
        {
            int bit = DungeonTwists.Bit(twist);
            bool on = (runTwists & bit) != 0;
            if (GUI.Button(new Rect(40, y, 118, 28), twist.ToString(), on ? theme.Action : theme.Tab)) runTwists ^= bit;
            Text(new Rect(168, y - 1, width - 128, 30), DungeonTwists.Describe(twist), finderRowLabel, on ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
            y += 32;
        }
        y += 6;
        int count = DungeonRuns.Count(runTwists);
        bool pays = TierLadder.NearLevel(area.Scene, player) || LevelSync.Active;
        if (pays)
        {
            var medals = new[] { DungeonRuns.Medal.Gold, DungeonRuns.Medal.Silver, DungeonRuns.Medal.Bronze };
            for (int i = 0; i < medals.Length; i++)
            {
                var (seals, essence) = DungeonRuns.Pay(area.Scene, runKind, tier, medals[i], count);
                int pieces = DungeonRuns.Pieces(medals[i], count);
                Text(new Rect(40, y, width, 22), $"{medals[i]}: {pieces} {DungeonContracts.GradeName(DungeonRuns.GradeOf(medals[i], count))} piece{(pieces == 1 ? "" : "s")}, {DungeonContracts.SealName(seals, tier)}, {essence} essence",
                    detail, DungeonRuns.ColorOf(medals[i]));
                y += 22;
            }
        }
        else
        {
            Text(new Rect(40, y, width, 44), "This dungeon is far below your level: runs count for your records only. Turn on Level sync under Heroic to be paid.", journalText, AtlasBoardSkin.Muted);
            y += 66;
        }
        var record = DungeonRuns.RecordOf(area.Scene, runKind, tier);
        string Twists(int number) => number == 0 ? "no twists" : number == 1 ? "1 twist" : number + " twists";
        Text(new Rect(40, y + 4, width, 22), record == null ? "No record on this tier yet." : $"Fastest: {ContractTracker.Clock(record.Best)} ({record.BestMedal}, {Twists(record.BestTwists)})"
            + $" · Hardest: {Twists(record.HardTwists)} in {ContractTracker.Clock(record.HardTime)} ({record.HardMedal})", detail, AtlasBoardSkin.Light);
        string blocked = DungeonRuns.Block(area, runKind);
        bool gui = GUI.enabled;
        GUI.enabled = gui && blocked == null;
        if (GUI.Button(new Rect(40, 618, 260, 36), count == 0 ? "Start" : $"Start with {Twists(count)}", theme.Action))
            if (dungeonFinder.TryRun(player, area, runKind, runTwists, out runMessage)) open = false;
        GUI.enabled = gui;
        Text(new Rect(314, 612, 382, 48), runMessage ?? blocked ?? "Takes you to the entrance. The clock starts after 10 seconds, or at your first kill.", journalText, AtlasBoardSkin.Muted);
    }

    // Each boss of the selected dungeon: its moves at the chosen Heroic Tier and the gear it can drop there.
    private void DrawBossJournal(TravelZones.Area area)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        Text(new Rect(40, 174, 380, 28), "Boss journal" + BossTrophies.Count(area.Scene, TierBossMechanics.Bosses(area.Scene)), detail, AtlasBoardSkin.Gold);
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
                var drops = DungeonLoot.BossDrops(area.Scene, boss, finderJournalTier).Select(item => item.ItemName).Take(12).ToArray();
                journalLoot[key] = loot = drops.Length == 0 ? "Drops: its usual loot." : "Drops: " + string.Join(", ", drops) + ".";
            }
            return (Boss: boss, Lines: lines, Loot: loot + BossTrophies.Journal(area.Scene, boss, finderJournalTier));
        }).ToArray();
        if (finderJournalTier > 0 && DungeonClear.IsDungeon(area.Scene))
            entries = new[] { (Boss: TierWorlds.NameOf(finderJournalTier), Lines: TierWorlds.Journal(finderJournalTier, area.Scene).Concat(BossLinks.Journal(area.Scene, finderJournalTier)).ToArray(), Loot: $"World deed, once a day here: {DungeonContracts.SealName(TierWorlds.DeedSeals(finderJournalTier), finderJournalTier)} and gold.") }.Concat(entries).ToArray();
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
