using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The story of Edrath, the Lampless King: one chapter for every Heroic Tier. In each, three dungeons hide a page that is found
    // with their first boss, the pages lead to an envoy in a fourth, in some chapters the King himself comes to meet the player
    // outdoors and gets away, and the trial of the tier's host closes the chapter. The last chapter ends with the final fight,
    // which TierTrial runs. Chapters are told in order, each on its own tier or any higher one, and never stand in the way of
    // anything else.
    internal static class VillainStory
    {
        internal const int EnvoySeals = 4, MeetingSeals = 3, FinalSeals = 30, AgainSeals = 8, PageGold = 15;
        internal const float EnvoyHealth = 4.5f, EnvoySize = 1.35f, KingHealth = 5.5f, KingSize = 1.3f, Soonest = 90f, Latest = 240f, Again = 600f, Stays = 300f, Far = 130f;
        internal static readonly Color Light = new Color(1f, .62f, .2f), Dark = new Color(.62f, .5f, 1f);
        // Where the King gives up, as a share of his health.
        private static readonly Dictionary<int, float> Leaves = new Dictionary<int, float> { [3] = .7f, [5] = .6f, [7] = .5f, [9] = .4f };
        private const string KingBody = "fernallanportal/Nightmarian Knight", KingSpare = "azynthi/Azynthian Firebone", Version = "v1";
        private const int AllPages = 7, EnvoyBit = 8, MetBit = 16, ToldBit = 32;

        internal static int Last => StoryText.Chapters.Length;
        private static readonly int[] marks = new int[StoryText.Chapters.Length + 1];
        private static int closed, wins, scene, envoyScene;
        private static long lastWin = -1;
        private static bool owed, ready, king, gone;
        private static string path;
        private static float tickAt, wait = -1f, envoyAt = -1f, until, leaveAt;
        private static NPC body;
        private static Character self;
        private static GameObject beam;
        internal static bool Paused;
        internal static string HeldForTest;

        internal static StoryText.Chapter Of(int chapter) => StoryText.Chapters[Mathf.Clamp(chapter, 1, Last) - 1];
        internal static bool Ready => path != null;
        internal static bool Here => !(body is null) && body != null;
        internal static Character Body => ready ? self : null;
        internal static bool Owns(NPC npc) => !(body is null) && !(npc is null) && npc == body;
        internal static int Wins => wins;
        internal static bool Owed => owed;
        internal static float Wait { get => wait; set => wait = value; }

        // --- What has been done -------------------------------------------------------------------------------------------------

        internal static bool Meets(int chapter) => Leaves.ContainsKey(chapter);
        internal static bool Told(int chapter) => (marks[chapter] & ToldBit) != 0;
        internal static bool HasPage(int chapter, int page) => Told(chapter) || (marks[chapter] & 1 << page) != 0;
        internal static int Pages(int chapter) => Enumerable.Range(0, 3).Count(page => HasPage(chapter, page));
        internal static bool EnvoyDone(int chapter) => Told(chapter) || (marks[chapter] & EnvoyBit) != 0;
        internal static bool Met(int chapter) => !Meets(chapter) || Told(chapter) || (marks[chapter] & MetBit) != 0;
        internal static bool HostDone(int chapter) => chapter < Last ? Told(chapter) || TierLadder.Unlocked > chapter : wins > 0;
        internal static bool Done(int chapter) => Pages(chapter) == 3 && EnvoyDone(chapter) && Met(chapter) && HostDone(chapter);
        // The chapter being told: the first that is not finished, or none when the story is over.
        internal static int Current { get { for (int i = 1; i <= Last; i++) if (!Done(i)) return i; return 0; } }
        internal static string ZoneName(string scene) => TravelZones.Find(scene)?.Name ?? scene;

        // What to do next, in one line.
        internal static string Next()
        {
            int chapter = Current;
            if (!Ready) return "Your character is still loading.";
            if (chapter == 0) return "The story is told. The Night can be fought again, once a day for a reward.";
            if (HeroicRewards.ActiveTier < chapter) return chapter > TierLadder.Unlocked ? $"Open Tier {chapter} to go on." : $"Play on Tier {chapter} or higher to go on.";
            var told = Of(chapter);
            if (Pages(chapter) < 3) return "Beat a boss in " + Listed(Enumerable.Range(0, 3).Where(page => !HasPage(chapter, page)).Select(page => ZoneName(told.Pages[page].Scene)).ToArray()) + " to find the missing pages." + SyncNote(Enumerable.Range(0, 3).Where(page => !HasPage(chapter, page)).Select(page => told.Pages[page].Scene));
            if (!EnvoyDone(chapter)) return $"The pages lead to {ZoneName(told.EnvoyScene)}. Beat a boss there, and {told.Envoy} will come." + SyncNote(new[] { told.EnvoyScene });
            if (!Met(chapter)) return $"{StoryText.Short} is looking for you. Walk outdoors, alone or with Sims.";
            return chapter == Last ? "Everything is ready for the last fight." : $"Win the trial of Tier {chapter} against {TierTrial.LordOf(chapter)}.";
        }

        private static string SyncNote(IEnumerable<string> zones) => !LevelSync.Active && zones.Any(zone => !TierLadder.NearLevel(zone, GameData.PlayerStats)) ? " Turn on Level sync where you are far above the enemies." : "";
        private static string Listed(string[] names) => names.Length < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Length - 1)) + " and " + names[names.Length - 1];

        // Like the dungeons a tier asks for: one far below the character's level counts with level sync only.
        private static bool Counts(string zone, int chapter) => chapter > 0 && HeroicRewards.ActiveTier >= chapter && (TierLadder.NearLevel(zone, GameData.PlayerStats) || LevelSync.Active);

        // A boss of the zone fell, or the zone is cleared.
        internal static void Progress(string zone)
        {
            int chapter = Current;
            if (!Ready || !Counts(zone, chapter)) return;
            var told = Of(chapter);
            for (int page = 0; page < 3; page++)
                if (told.Pages[page].Scene == zone && !HasPage(chapter, page))
                {
                    marks[chapter] |= 1 << page;
                    Save();
                    int gold = PageGold * Math.Max(1, GameData.PlayerStats.Level);
                    TierWorlds.Gold(gold);
                    GameData.PlayerInv?.UpdatePlayerInventory();
                    TierBossMechanics.Tell($"You found a page: {told.Title}, {Pages(chapter)} of 3", Light);
                    UpdateSocialLog.LogAdd($"You find a torn page and {gold:N0} gold. {told.Pages[page].Text}", "orange");
                    UpdateSocialLog.LogAdd("Story: " + Next(), "yellow");
                    return;
                }
            if (Pages(chapter) == 3 && !EnvoyDone(chapter) && told.EnvoyScene == zone && !Here && envoyAt < 0f) { envoyAt = Time.time + 5f; envoyScene = SceneManager.GetActiveScene().handle; }
        }

        internal static void Kill(string zone, bool boss) { if (boss) Progress(zone); }

        // --- The host's trial ---------------------------------------------------------------------------------------------------

        private static void Says(string who, string text, string color = "orange") { if (!string.IsNullOrEmpty(text)) UpdateSocialLog.LogAdd($"{who}: {text}", color); }
        internal static void HostGreets(int tier) { Says(TierTrial.LordOf(tier), Of(tier).LordGreets); }
        internal static void HostFalls(int tier) { Says(TierTrial.LordOf(tier), Of(tier).LordFalls); }

        // --- The last fight -----------------------------------------------------------------------------------------------------

        // Why the last fight cannot begin, as far as the story goes.
        internal static string FinalBlocked()
        {
            if (!Ready) return "Your character is still loading.";
            if (wins == 0 && Current != Last) return "The story has not come this far.";
            if (Pages(Last) < 3 || !EnvoyDone(Last)) return "Find the last three pages and the Last Witness first.";
            return HeroicRewards.ActiveTier != Last ? $"Play on Tier {Last} to enter the Night." : null;
        }
        internal static bool PaysAgain => wins == 0 || lastWin != DungeonTwists.Today;
        internal static int FinalGold(int level) => TierTrial.Gold(Last, level) * (wins == 0 ? 3 : 1);

        internal static void FinalWon(Stats player)
        {
            bool first = wins == 0, pays = PaysAgain;
            int seals = first ? FinalSeals : AgainSeals, gold = FinalGold(player.Level);
            if (first) owed = true;
            wins++;
            if (pays)
            {
                lastWin = DungeonTwists.Today;
                DungeonContracts.AddSeals(seals, Last);
                TierWorlds.Gold(gold);
                GameData.PlayerInv?.UpdatePlayerInventory();
            }
            Save();
            Says(StoryText.Short, Of(Last).KingLeaves);
            TierBossMechanics.Announce(first ? "The longest night is over!" : "The Night is beaten again!", Light);
            UpdateSocialLog.LogAdd(pays ? $"The Night pays {DungeonContracts.SealName(seals, Last)} and {gold:N0} gold." : "The Night has nothing more to give today.", "yellow");
            if (first) Take(out _);
        }

        // The King's lamp waits on the story page while there is no room for it.
        internal static bool Take(out string message)
        {
            message = null;
            if (!owed || GameData.PlayerInv == null) return false;
            var lamp = DungeonLoot.KingsLamp(Last);
            if (lamp == null) { message = "Your character is still loading. Try again."; return false; }
            if (!DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (lamp, EquipmentFusion.StandardQuality(KingsLampRank)) }, out message))
            {
                UpdateSocialLog.LogAdd($"{message} {lamp.ItemName} waits for you on the story page.", "yellow");
                return false;
            }
            owed = false;
            Save();
            GameData.PlayerInv.UpdatePlayerInventory();
            message = $"{lamp.ItemName} is yours.";
            UpdateSocialLog.LogAdd(message, "yellow");
            return true;
        }
        internal const int KingsLampRank = 5;

        internal static GameObject KingPrefab => TierLayout.Load(KingBody) ?? TierLayout.Load(KingSpare);

        // --- Envoys and the King outdoors ---------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            if (me == null || GameData.InCharSelect || GameData.Zoning) { if (body == null) ready = false; return; }
            Load(player);
            if (path == null) return;
            if (scene != active.handle) { Gone(); scene = active.handle; envoyAt = -1f; }
            try
            {
                // An enemy that leaves no body is not seen where the game rolls loot, so its fall is looked for here.
                if (ready && !king && !(self is null) && !self.Alive) { Fell(); return; }
                if (Here) { Meet(player, me); return; }
                if (!(body is null) || beam != null) Gone();
                if (Time.time < tickAt) return;
                float passed = Mathf.Min(2f, Time.time - tickAt + 1f);
                tickAt = Time.time + 1f;
                Close();
                if (Paused || !me.Alive) return;
                if (DungeonClear.IsDungeon(active.name) && DungeonClear.CompletedHere(active.name)) Progress(active.name);
                int chapter = Current;
                if (chapter == 0 || HeroicRewards.ActiveTier < chapter || CoopInvites.Running || TierTrial.Going) return;
                if (envoyAt >= 0f && envoyScene == active.handle && !EnvoyDone(chapter))
                {
                    if (Time.time < envoyAt || GameData.InCombat) return;
                    envoyAt = Time.time + 15f;
                    if (SecretBosses.Place(me.transform.position, out var near)) Appear(player, chapter, false, near);
                    return;
                }
                if (Met(chapter) || Pages(chapter) < 3 || !EnvoyDone(chapter) || !DungeonClear.IsOutdoor(active.name)) return;
                if (wait < 0f) wait = UnityEngine.Random.Range(Soonest, Latest);
                wait = Mathf.Max(0f, wait - passed);
                HeldForTest = $"wait {wait:0}, combat {GameData.InCombat}, world boss {WorldBoss.Here}, event {ZoneEvents.Running}, nemesis {Nemesis.Here}, stronghold {EnemyCamps.Now}";
                if (wait > 0f || GameData.InCombat || WorldBoss.Here || ZoneEvents.Running || Nemesis.Here || EnemyCamps.Now is EnemyCamps.Phase.Second or EnemyCamps.Phase.Captain) return;
                if (!ZoneEvents.FindSite(me.transform.position, out var at) || !Appear(player, chapter, true, at)) { wait = 15f; HeldForTest = "no room here"; }
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Story: " + exception); Gone(); wait = 300f; envoyAt = -1f; }
        }

        // The end of a chapter and the opening of the next.
        private static void Close()
        {
            if (!TierLadder.Ready) return;
            int chapter = Current, before = chapter == 0 ? Last : chapter - 1;
            if (closed == before) return;
            if (before > closed && closed >= 0)
            {
                TierBossMechanics.Tell($"Chapter {before} ends: {Of(before).Title}", Light);
                UpdateSocialLog.LogAdd($"Chapter {before} ends. {Of(before).Closing}", "orange");
            }
            closed = before;
            Save();
            if (chapter > 0) UpdateSocialLog.LogAdd($"Story, chapter {chapter}: {Of(chapter).Title}. {Of(chapter).Opening} Follow it in the Atlas under Heroic and Story.", "orange");
        }

        private static bool Appear(Stats player, int chapter, bool asKing, Vector3 at)
        {
            var told = Of(chapter);
            var prefab = asKing ? KingPrefab : TierWorlds.At(chapter).Family.OrderBy(entry => Math.Abs(entry.Level - player.Level)).Select(entry => TierLayout.Load(entry.Prefab)).FirstOrDefault(one => one != null);
            if (prefab == null) return false;
            var toMe = Vector3.ProjectOnPlane(player.Myself.transform.position - at, Vector3.up) + .01f * Vector3.forward;
            int level = player.Level + 1;
            body = UnityEngine.Object.Instantiate(TierLayout.Challenger(prefab, level, (asKing ? KingHealth : EnvoyHealth) / OpenWorldHealth.GameShare(level), asKing ? KingSize : EnvoySize,
                asKing ? StoryText.King : told.Envoy), at, Quaternion.LookRotation(toMe)).GetComponent<NPC>();
            body.name = prefab.name;
            body.InitNewNPC(new List<Transform>());
            body.DoNotLeaveCorpse = true;
            NPCTable.LiveNPCs?.Add(body);
            king = asKing; ready = gone = false;
            until = Time.time + 10f;
            leaveAt = Time.time + Stays;
            wait = -1f;
            var light = asKing ? Light : TierWorlds.LightOf(chapter);
            beam = ZoneEvents.LightBeam(at, light, "Ascendant story");
            KeystoneVisuals.GroundPulse(at, light, 6f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce(asKing ? "The light goes out of the sky. Edrath is here." : $"{told.Envoy} has come for you!", light);
            Says(asKing ? StoryText.Short : told.Envoy, asKing ? told.KingGreets : told.EnvoyGreets);
            UpdateSocialLog.LogAdd(asKing ? $"{StoryText.King} waits {ZoneEvents.Where(at, player.Myself.transform.position)}. Hurt him badly enough and he will flee. Or let him wait: he leaves in five minutes, and returns later."
                : $"{told.Envoy} waits {ZoneEvents.Where(at, player.Myself.transform.position)}.", "yellow");
            return true;
        }

        private static void Meet(Stats player, Character me)
        {
            int chapter = Current;
            if (!ready)
            {
                var one = body.GetComponent<Character>();
                if (one != null && one.MyNPC != null && one.MyStats != null && one.MyStats.CurrentMaxHP > 0 && body.NamePlate != null)
                {
                    self = one; ready = true;
                    ZoneEvents.StayAt(body, body.transform.position);
                }
                else if (Time.time > until) { Gone(); wait = 120f; }
                return;
            }
            if (chapter == 0 || CoopInvites.Running) { Gone(); return; }
            if (king)
            {
                var stats = self.MyStats;
                if (!self.Alive || gone || stats.CurrentHP <= stats.CurrentMaxHP * Leaves[chapter]) { Escape(player, chapter); return; }
                if (!me.Alive)
                {
                    Says(StoryText.Short, Of(chapter).KingGloats);
                    Gone();
                    wait = Again;
                    return;
                }
            }
            if (!self.Alive) return;
            if (self.MyNPC.CurrentAggroTarget != null) { leaveAt = Mathf.Max(leaveAt, Time.time + 30f); return; }
            // An envoy stays until it is beaten.
            if (!king || Time.time < leaveAt && Vector3.Distance(me.transform.position, self.transform.position) < Far) return;
            UpdateSocialLog.LogAdd($"{StoryText.Short} has gone. He will look for you again.", "yellow");
            Gone();
            wait = Again;
        }

        private static void Escape(Stats player, int chapter)
        {
            var at = self != null ? self.transform.position : player.Myself.transform.position;
            marks[chapter] |= MetBit;
            Save();
            Gone();
            KeystoneVisuals.GroundPulse(at, Dark, 8f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce($"{StoryText.Short} escapes!", Light);
            Says(StoryText.Short, Of(chapter).KingLeaves);
            Pay(player, MeetingSeals + chapter / 2, 1f);
        }

        private static void Pay(Stats player, int seals, float share)
        {
            int tier = HeroicRewards.ActiveTier, gold = Mathf.RoundToInt(TierTrial.Gold(tier, player.Level) * .5f * share);
            TierWorlds.Gold(gold);
            GameData.PlayerInv?.UpdatePlayerInventory();
            DungeonContracts.AddSeals(seals, tier);
            UpdateSocialLog.LogAdd($"You find {DungeonContracts.SealName(seals, tier)} and {gold:N0} gold. {(Current > 0 ? "Story: " + Next() : "")}", "yellow");
        }

        private static void Fell()
        {
            int chapter = Current;
            string name = Of(chapter).Envoy;
            if (beam != null) UnityEngine.Object.Destroy(beam);
            body = null; self = null; beam = null; ready = false; envoyAt = -1f;
            if (chapter == 0 || EnvoyDone(chapter)) return;
            marks[chapter] |= EnvoyBit;
            Save();
            TierBossMechanics.Announce($"{name} has fallen", Light);
            Says(name, Of(chapter).EnvoyFalls);
            Pay(GameData.PlayerStats, EnvoySeals + chapter / 2, 1f);
        }

        private static void Gone()
        {
            if (body != null && (self == null || self.Alive)) { NPCTable.LiveNPCs?.Remove(body); UnityEngine.Object.Destroy(body.gameObject); }
            if (beam != null) UnityEngine.Object.Destroy(beam);
            body = null; self = null; beam = null; ready = false; gone = false;
        }

        // No single blow kills the King before he has had his say: applied where health is taken, after everything else.
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(VillainStory), nameof(Spare)) { priority = Priority.Last });

        private static void Spare(Stats __instance, ref int __0)
        {
            if (__0 <= 0 || __instance == null) return;
            if (king && ready && !(self is null) && __instance.Myself == self)
            {
                if (__instance.CurrentHP - __0 >= 1) return;
                __0 = Math.Max(0, __instance.CurrentHP - 1);
                gone = true;
                return;
            }
            int floor = TierTrial.FloorOf(__instance);
            if (floor <= 0 || __instance.CurrentHP - __0 > floor) return;
            __0 = Math.Max(0, __instance.CurrentHP - floor);
            TierTrial.Struck();
        }

        // --- Kept for each character --------------------------------------------------------------------------------------------

        private static void Load(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), file = profile == null ? null : profile + ".story-v1";
            if (file == path) return;
            Gone();
            path = null; wait = envoyAt = -1f;
            // Which chapters are behind a character is only known with its tiers.
            if (file == null || !TierLadder.Ready) return;
            Clear();
            try
            {
                if (!File.Exists(file)) { Begin(TierLadder.Unlocked); path = file; Save(); return; }
                string text = File.ReadAllText(file);
                if (!Read(text)) { Debug.LogWarning("[AscendantRealms] The story of this character could not be read."); Clear(); Begin(TierLadder.Unlocked); }
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Story. " + exception); }
        }

        private static void Clear() { Array.Clear(marks, 0, marks.Length); closed = wins = 0; lastWin = -1; owed = false; }

        // A character whose tiers were open before there was a story has those chapters behind it.
        private static void Begin(int unlocked)
        {
            for (int i = 1; i < unlocked && i < Last; i++) marks[i] = ToldBit;
            closed = -1;
        }

        private static bool Read(string text)
        {
            var parts = text.Trim().Split('|');
            if (parts.Length != 6 || parts[0] != Version) return false;
            var saved = parts[1].Split(',');
            if (saved.Length != Last) return false;
            for (int i = 0; i < Last; i++)
            {
                if (!int.TryParse(saved[i], NumberStyles.None, CultureInfo.InvariantCulture, out int mark)) return false;
                marks[i + 1] = mark;
            }
            owed = parts[4] == "1";
            return int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out closed) && int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out wins)
                && long.TryParse(parts[5], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out lastWin);
        }

        private static string Written() => FormattableString.Invariant($"{Version}|{string.Join(",", marks.Skip(1))}|{closed}|{wins}|{(owed ? 1 : 0)}|{lastWin}");

        private static void Save()
        {
            if (path == null) return;
            try { SaveFile.Write(path, Written()); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Story. " + exception); }
        }

        // For the live test.
        internal static void StartForTest(int unlocked) { Gone(); Clear(); Begin(unlocked); wait = envoyAt = -1f; Save(); }
        internal static void MarkForTest(int chapter, bool pages, bool envoy, bool met) { marks[chapter] = (pages ? AllPages : 0) | (envoy ? EnvoyBit : 0) | (met ? MetBit : 0); Save(); }
        internal static string SavedForTest => Written();
        internal static void ReloadForTest() { path = null; if (GameData.PlayerStats != null) Load(GameData.PlayerStats); }
        internal static float LeavesAt(int chapter) => Leaves[chapter];
        internal static void HurryForTest() { if (envoyAt >= 0f) envoyAt = Time.time; if (wait > 0f) wait = 0f; }
    }
}
