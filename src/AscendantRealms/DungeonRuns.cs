using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Dungeon runs, started from the Dungeon Finder. A timed run is a full clear against the clock; a boss rush brings the
    // dungeon's own bosses to the player one after another. The player stacks as many twists as they like, which replace the
    // day's. Better times and more twists pay better. The best times are kept for each dungeon, kind and Heroic Tier.
    internal static class DungeonRuns
    {
        internal enum Kind { Timed, Rush }
        internal enum Medal { None, Bronze, Silver, Gold }
        internal enum Phase { None, Travelling, Countdown, Running, Over }

        internal const float Countdown = 10f, DeathPenalty = 30f, NextBoss = 3f;

        internal sealed class Record
        {
            internal float Best, HardTime;
            internal int BestTwists, HardTwists;
            internal Medal BestMedal, HardMedal;
        }

        private sealed class Run
        {
            internal int Id, Mask, Tier, Deaths, FromHandle, Handle, Done, Total;
            internal string Scene, Host;
            // The dungeon contract it is run for, whether that can no longer be met, and whether it was.
            internal DungeonTrials.Trial Trial;
            internal bool Lost, Met;
            // The dungeon map it was opened with: no clock, but few deaths.
            internal DungeonMaps.Map Map;
            // What the host told about their contract.
            internal string Told;
            internal Kind Kind;
            internal Phase Phase;
            // When this phase began, and how long the run took once it is over.
            internal float Since, Gold, Silver, Time, Seen;
            internal bool Won;
        }

        private static Run run;
        private static readonly Dictionary<string, Record> records = new Dictionary<string, Record>(StringComparer.Ordinal);
        private static readonly HashSet<string> paidToday = new HashSet<string>(StringComparer.Ordinal);
        // Gear with its quality, essence with its amount.
        private static readonly List<(Item Item, int Quality)> waiting = new List<(Item, int)>();
        // Reward lines whose item this version does not know are kept as they are.
        private static readonly List<string> unknown = new List<string>();
        private static long paidDay;
        private static string path, result;
        private static float resultUntil, tellAt, bossAt, checkAt;
        private static bool wasAlive, confirmEnd;
        private static readonly Queue<Character> bosses = new Queue<Character>();
        private static Character boss;
        private static int finished;

        // Where the player was before the run, and when it takes them back there. Staying clears it.
        internal static DungeonFinder.Place Back;
        internal static string LastScene { get; private set; }
        internal const float ReturnDelay = 60f;
        private static float returnAt;
        private static string returnBlocked;
        internal static bool Returning => Back != null && returnAt > 0f && LastScene == SceneManager.GetActiveScene().name;
        internal static float ReturnIn => returnAt - Time.unscaledTime;

        // The run's own chest, at the player's feet, and the gold in it.
        private static GameObject chest;
        private static int coins;
        internal static GameObject Chest => chest;
        internal static int Coins => coins;

        // A dungeon contract's run, daily or weekly.
        internal static bool OnContract => Going && run.Trial != null;
        internal static bool Going => run != null && (run.Phase == Phase.Countdown || run.Phase == Phase.Running);
        internal static Phase Stage => run?.Phase ?? Phase.None;
        internal static int Waiting => waiting.Count;
        internal static float Elapsed => run == null ? 0f : run.Phase == Phase.Over ? run.Time : run.Phase == Phase.Running ? Time.unscaledTime - run.Since + run.Deaths * DeathPenalty : 0f;

        internal static bool Runnable(string scene) => DungeonClear.IsDungeon(scene) && scene != "Detention"
            && !(scene == DungeonLoot.IslandTombScene && DungeonContracts.ContractTier == 0);

        // The curses in force: those of the contract being run, until it is lost.
        internal static DungeonTrials.Curse Curses => run?.Map != null && run.Phase == Phase.Running ? run.Map.Curses : run?.Trial != null && run.Phase == Phase.Running && !run.Lost ? run.Trial.Curses : DungeonTrials.Curse.None;
        internal static DungeonTrials.Trial Trial => run?.Trial;

        internal static void AddWaiting(IEnumerable<(Item Item, int Quality)> items)
        {
            waiting.AddRange(items.Where(entry => entry.Item != null && entry.Quality > 0));
            Save();
        }

        // Dungeons known to have a single boss cannot be rushed.
        internal static bool CanRush(string scene) => TierBossMechanics.Bosses(scene).Count() != 1;

        // The twists of the run in this dungeon, or null when it has its usual one.
        internal static int? Mask(Scene place) => run == null || run.Scene != place.name || run.Phase == Phase.None
            || (run.Phase == Phase.Travelling ? place.handle == run.FromHandle : place.handle != run.Handle) ? (int?)null : run.Mask;

        // The map that opened this dungeon, until it is cleared or closed.
        internal static DungeonMaps.Map MapHere(Scene place) => run?.Map != null && run.Phase != Phase.Over && Mask(place) != null ? run.Map : null;


        internal static int Count(int mask) { int count = 0; for (; mask != 0; mask &= mask - 1) count++; return count; }

        // --- Starting -------------------------------------------------------------------------------------------------------

        // The finder travels; this waits for the arrival. In a dungeon shared with other players nobody is moved.
        internal static string Block(TravelZones.Area area, Kind kind)
        {
            if (path == null) return "Your character is still loading.";
            if (area == null || !Runnable(area.Scene)) return "This dungeon has no runs.";
            if (kind == Kind.Rush && !CanRush(area.Scene)) return "A boss rush needs at least two bosses.";
            if (Going || Stage == Phase.Travelling) return "Finish or end the current run first.";
            if (GameData.InCombat) return "Finish the fight first.";
            bool here = SceneManager.GetActiveScene().name == area.Scene;
            if (here && DungeonClear.UnclaimedLoot) return "Empty the clear chest first.";
            if (here && CoopInvites.Running && !CoopDifficulty.CheckZoneOwner()) return "Only the host of this dungeon can start a run.";
            return null;
        }

        internal static void Prepare(TravelZones.Area area, Kind kind, int mask, bool stay, DungeonTrials.Trial trial = null, DungeonMaps.Map map = null)
        {
            var scene = SceneManager.GetActiveScene();
            run = new Run
            {
                Id = UnityEngine.Random.Range(1, int.MaxValue), Scene = area.Scene, Kind = kind, Mask = mask & DungeonTwists.MaskFor(area.Scene), Tier = HeroicRewards.ActiveTier, Trial = trial, Map = map,
                Phase = Phase.Travelling, Since = Time.unscaledTime, FromHandle = stay ? 0 : scene.handle
            };
            result = null;
            confirmEnd = false;
            ClearBosses();
        }

        private static void ClearBosses() { bosses.Clear(); boss = null; finished = 0; bossAt = 0f; }

        // --- While it lasts -------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { path = null; run = null; Back = null; returnAt = 0f; return; }
            string file = profile + ".dungeon-runs-v1";
            if (path != file) { path = file; run = null; result = null; Load(); }
            TakeBack(player);
            if (run == null) return;
            var scene = SceneManager.GetActiveScene();
            if (run.Host != null) { Follow(scene); return; }
            if (run.Phase == Phase.Travelling) { Arrive(scene, player); return; }
            if (GameData.Zoning || scene.handle != run.Handle)
            {
                if (Going) End("You left the dungeon: the run is over.");
                run = null;
                return;
            }
            if (run.Phase == Phase.Over) { if (Time.unscaledTime >= tellAt && Time.unscaledTime < resultUntil) Tell(); return; }
            if (HeroicRewards.ActiveTier != run.Tier) { End("The difficulty changed: the run is over."); return; }
            if (Time.unscaledTime >= tellAt) Tell();
            bool alive = !PretendDead && (player.Myself == null || player.Myself.Alive);
            if (wasAlive && !alive && run.Phase == Phase.Running)
            {
                run.Deaths++;
                if (run.Map != null)
                {
                    int left = run.Map.Deaths - run.Deaths;
                    if (left <= 0) { End("The map closes: your deaths have run out. The dungeon stays open, without its dangers and bounties."); return; }
                    UpdateSocialLog.LogAdd($"Dungeon map: {(left == 1 ? "one more death closes it" : left + " more deaths close it")}.", "yellow");
                }
                else UpdateSocialLog.LogAdd($"Dungeon run: a death costs {DeathPenalty:0} seconds.", "yellow");
                if (run.Trial != null && !run.Lost) run.Lost = DungeonTrials.Died(run.Trial, run.Deaths);
            }
            wasAlive = alive;
            if (run.Phase == Phase.Countdown)
            {
                if (Time.unscaledTime - run.Since >= Countdown || DungeonClear.Started) Go(scene, player);
                return;
            }
            if (run.Kind == Kind.Rush) Rush(scene, player);
            else
            {
                run.Done = DungeonClear.PercentDone;
                if (DungeonClear.CompletedHere(scene.name)) Finish(Elapsed);
            }
        }

        // Once the run is won the player goes back where they were, when the minute is over, nothing attacks and the dungeon's
        // chest is empty. The run's own rewards travel with them.
        private static void TakeBack(Stats player)
        {
            if (returnAt <= 0f || GameData.Zoning) return;
            if (Back == null || LastScene != SceneManager.GetActiveScene().name || Stage == Phase.Travelling || Going) { if (!Going && Stage != Phase.Travelling) Back = null; returnAt = 0f; return; }
            if (Time.unscaledTime < returnAt) return;
            returnBlocked = GameData.InCombat ? "Finish the fight to go back" : DungeonClear.UnclaimedLoot ? "Empty the clear chest to go back" : player.Myself == null || !player.Myself.Alive ? "You are dead" : null;
            if (returnBlocked == null) GoBack();
        }

        internal static void GoBack()
        {
            if (Back == null) return;
            if (!AscendantRealmsPlugin.ReturnFromRun(Back, out string message)) { returnBlocked = message; returnAt = Mathf.Max(returnAt, Time.unscaledTime + 2f); return; }
            Back = null;
            returnAt = 0f;
            returnBlocked = null;
        }

        internal static void Stay() { Back = null; returnAt = 0f; returnBlocked = null; }

        // The better the medal and the more twists, the richer the chest.
        internal static int ChestGrade(Medal medal, int twists) => Mathf.Clamp((int)medal - 1 + (twists + 1) / 2, 0, ClearanceCoffer.Best);

        internal static int GoldFor(int level, int tier, Medal medal, int twists, float share) =>
            Mathf.RoundToInt((60f + 14f * Mathf.Max(1, level)) * (1f + .35f * tier) * new[] { 1f, 1.8f, 3f, 5f, 8f }[ChestGrade(medal, twists)] * share);

        // Rewards that found no room elsewhere wait here too.
        internal static void Hold(IEnumerable<(Item Item, int Count)> items) { waiting.AddRange(items); Save(); }

        internal static void PlaceChest(int grade)
        {
            if (chest != null) UnityEngine.Object.Destroy(chest);
            var me = GameData.PlayerStats.Myself.transform;
            chest = new GameObject("Dungeon run chest");
            chest.transform.position = DungeonClear.ChestPosition(me.position + 1.2f * me.forward, me.position);
            var toPlayer = Vector3.ProjectOnPlane(me.position - chest.transform.position, Vector3.up);
            if (toPlayer.sqrMagnitude > .01f) chest.transform.rotation = Quaternion.LookRotation(toPlayer);
            ClearanceCoffer.Attach(chest, grade);
            KeystoneVisuals.GroundPulse(chest.transform.position, ClearanceCoffer.Shine[grade], 3f + .7f * grade, KeystoneParticles.Motion.Impact);
        }

        // It never began: a map is given back.
        private static void Drop()
        {
            var map = run?.Host == null ? run?.Map : null;
            run = null;
            DungeonMaps.Refund(map);
        }

        private static void Arrive(Scene scene, Stats player)
        {
            if (Time.unscaledTime - run.Since > 75f) { Drop(); UpdateSocialLog.LogAdd("The dungeon run could not start.", "yellow"); return; }
            if (GameData.Zoning || scene.handle == run.FromHandle || Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + .5f;
            if (scene.name != run.Scene)
            {
                // Somewhere else than planned.
                if (Time.unscaledTime - run.Since > 5f && !GameData.Zoning) Drop();
                return;
            }
            if (!DungeonClear.Ready(scene) || player.Myself == null || !player.Myself.Alive) return;
            if (CoopInvites.Running && !CoopDifficulty.CheckZoneOwner())
            {
                Drop();
                UpdateSocialLog.LogAdd("Only the host of this dungeon can start a run.", "yellow");
                return;
            }
            // Towns can read a lower tier than the one chosen, so the dungeon's own counts.
            run.Tier = HeroicRewards.ActiveTier;
            if (run.Trial != null && DungeonTrials.Block(run.Trial, run.Tier) is string refused)
            {
                run = null;
                UpdateSocialLog.LogAdd("Dungeon contract: " + refused, "yellow");
                return;
            }
            if (DungeonClear.ResetLocked is string locked)
            {
                Drop();
                UpdateSocialLog.LogAdd("Dungeon run: starting one resets the area. " + locked, "yellow");
                return;
            }
            if (!DungeonClear.BeginRun()) return;
            run.Handle = scene.handle;
            run.Phase = Phase.Countdown;
            run.Since = Time.unscaledTime;
            wasAlive = true;
            ClearBosses();
            TierBossMechanics.Announce(run.Map != null ? run.Map.Name : $"{Name(run.Kind)}: get ready!", AtlasBoardSkin.Gold);
            if (run.Map != null)
            {
                UpdateSocialLog.LogAdd($"{run.Map.Name}. Dangers: {DungeonMaps.DangerNames(run.Map)}. {string.Join(" ", DungeonMaps.BountyLines(run.Map))}", "yellow");
                return;
            }
            UpdateSocialLog.LogAdd($"{Name(run.Kind)} in {DungeonContracts.ZoneName(run.Scene)}: starts in {Countdown:0} seconds. " + (run.Mask == 0 ? "No twists." : $"Twists: {DungeonTwists.Names(run.Mask)}."), "yellow");
        }

        private static void Go(Scene scene, Stats player)
        {
            if (run.Kind == Kind.Rush)
            {
                var all = Rushable(scene);
                if (all.Count < 2) { if (run.Trial != null) DungeonTrials.NoRush(run.Trial); End("Fewer than two bosses are here now: no boss rush."); return; }
                foreach (var one in all) bosses.Enqueue(one);
                run.Total = all.Count;
                (run.Gold, run.Silver) = Longer(RushTimes(run.Total), scene.name, run.Total, 0);
            }
            else
            {
                var (count, trash) = DungeonClear.Size;
                run.Total = 100;
                (run.Gold, run.Silver) = Longer(ClearTimes(count, trash), scene.name, count, trash);
            }
            run.Phase = Phase.Running;
            run.Since = Time.unscaledTime;
            tellAt = 0f;
            if (run.Trial != null) DungeonTrials.Begun(run.Trial);
            if (run.Map != null) { UpdateSocialLog.LogAdd($"The map is open. Clear the dungeon; {(run.Map.Deaths == 1 ? "one death closes" : run.Map.Deaths + " deaths close")} it.", "yellow"); return; }
            TierBossMechanics.Announce("Go!", AtlasBoardSkin.Gold);
            UpdateSocialLog.LogAdd($"The clock is running. Gold: {ContractTracker.Clock(run.Gold)}, silver: {ContractTracker.Clock(run.Silver)}.", "yellow");
        }

        // Where enemies have more health, the clock allows for it.
        private static (float Gold, float Silver) Longer((float Gold, float Silver) times, string scene, int bosses, int trash)
        {
            var (common, boss) = DungeonHealth.Of(scene);
            float more = Mathf.Ceil((8f * (boss - 1f) * bosses + 2f * (common - 1f) * trash) / 15f) * 15f;
            return (times.Gold + more, times.Silver + more * 1.4f);
        }

        internal static (float Gold, float Silver) ClearTimes(int count, int trash)
        {
            float gold = Mathf.Ceil((90f + 40f * count + 7f * trash) / 30f) * 30f;
            return (gold, Mathf.Ceil(gold * 1.4f / 30f) * 30f);
        }

        internal static (float Gold, float Silver) RushTimes(int count) => (30f + 45f * count, 60f + 75f * count);

        internal static Medal MedalFor(float time, float gold, float silver) => time <= gold ? Medal.Gold : time <= silver ? Medal.Silver : Medal.Bronze;

        // One of each living boss that can be fought, weakest first.
        internal static List<Character> Rushable(Scene scene) => UnityEngine.Object.FindObjectsOfType<NPC>()
            .Where(npc => npc.gameObject.scene == scene && DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, scene.name) && npc.GetComponent<NPCInvuln>() == null)
            .Select(npc => npc.GetComponent<Character>())
            .Where(one => one.Alive && !one.Invulnerable && one.MyStats != null && one.MyStats.CurrentMaxHP > 0 && one.MyNPC != null && !Champions.IsSecret(one))
            .GroupBy(one => DungeonClear.BossName(one.MyNPC), StringComparer.OrdinalIgnoreCase).Select(group => group.First())
            .OrderBy(one => one.MyStats.Level).ThenBy(one => one.MyStats.CurrentMaxHP).ToList();

        private static void Rush(Scene scene, Stats player)
        {
            var me = player.Myself;
            if (!(boss is null))
            {
                if (boss != null && boss.Alive)
                {
                    // One that lost its way comes back.
                    if (Time.unscaledTime < checkAt || !me.Alive) return;
                    checkAt = Time.unscaledTime + 4f;
                    if (Vector3.Distance(boss.transform.position, me.transform.position) > 45f) Bring(boss, me);
                    else if (boss.MyNPC.CurrentAggroTarget == null) Provoke(boss.MyNPC, me);
                    return;
                }
                boss = null;
                run.Done = ++finished;
                bossAt = Time.unscaledTime + NextBoss;
                if (finished >= run.Total) { Finish(Elapsed); return; }
            }
            if (Time.unscaledTime < bossAt || !me.Alive) return;
            while (bosses.Count > 0 && (bosses.Peek() == null || !bosses.Peek().Alive))
            {
                // Already dead, for example killed while another was fought.
                bosses.Dequeue();
                run.Done = ++finished;
            }
            if (bosses.Count == 0) { Finish(Elapsed); return; }
            if (!Bring(bosses.Peek(), me)) { bossAt = Time.unscaledTime + 1f; return; }
            boss = bosses.Dequeue();
            checkAt = Time.unscaledTime + 3f;
            TierBossMechanics.Announce($"{DungeonClear.BossName(boss.MyNPC)} ({finished + 1} of {run.Total})", AtlasBoardSkin.Gold);
        }

        private static bool Bring(Character who, Character player)
        {
            if (!SecretBosses.Place(player.transform.position, out var at)) return false;
            var agent = who.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(at)) who.transform.position = at;
            ZoneEvents.StayAt(who.MyNPC, at);
            KeystoneVisuals.GroundPulse(at, AtlasBoardSkin.Gold, 4f, KeystoneParticles.Motion.Impact);
            Provoke(who.MyNPC, player);
            return true;
        }

        // On its threat list as well: a target alone is soon forgotten.
        private static void Provoke(NPC npc, Character player)
        {
            npc.AggroOn(player);
            npc.ForceAggroOn(player);
        }

        // The area was reset by hand: the day's own twist is back.
        internal static void AreaReset()
        {
            if (run == null || run.Phase == Phase.Travelling) return;
            if (Going) { End("The area was reset: the run is over."); Tell(); }
            run = null;
        }

        private static void End(string why)
        {
            if (run == null) return;
            if (why != null) UpdateSocialLog.LogAdd("Dungeon run: " + why, "yellow");
            if (run.Trial != null && run.Phase == Phase.Running) DungeonTrials.GivenUp(run.Trial, run.Lost);
            run.Time = Elapsed;
            run.Phase = Phase.Over;
            run.Won = false;
            result = null;
            confirmEnd = false;
            resultUntil = Time.unscaledTime + 5f;
            tellAt = 0f;
            ClearBosses();
        }

        // --- The end --------------------------------------------------------------------------------------------------------

        private static void Finish(float time)
        {
            var player = GameData.PlayerStats;
            run.Time = time;
            run.Phase = Phase.Over;
            run.Won = true;
            LastScene = run.Scene;
            if (run.Host != null) Back = null;
            returnAt = Back != null ? Time.unscaledTime + ReturnDelay : 0f;
            returnBlocked = null;
            confirmEnd = false;
            tellAt = 0f;
            ClearBosses();
            if (run.Map != null) { FinishMap(player); return; }
            var medal = MedalFor(time, run.Gold, run.Silver);
            int twists = Count(run.Mask);
            bool record = Note(run.Scene, run.Kind, run.Tier, time, twists, medal);
            string pay;
            int grade = ChestGrade(medal, twists);
            bool counts = TierLadder.NearLevel(run.Scene, player) || LevelSync.WholeVisit;
            if (!counts)
                pay = "This dungeon is far below your level, so it only counts for your records. Level sync makes it pay.";
            else
            {
                var (seals, essence, items) = RewardFor(run.Scene, run.Kind, run.Tier, medal, twists, player);
                int gold = GoldFor(player?.Level ?? 1, run.Tier, medal, twists, Share(run.Scene, run.Kind));
                DungeonContracts.AddSeals(seals, run.Tier);
                coins += gold;
                // From the golden chest up there is an enchanting gem in it as well.
                if (grade >= 2 && EquipmentEnchantments.Material(grade == ClearanceCoffer.Best ? EquipmentEnchantments.PrismaticGemId : EquipmentEnchantments.RunedGemId) is Item jewel) waiting.Add((jewel, grade == 3 ? 2 : 1));
                if (EquipmentEnchantments.Essence() is Item stone) waiting.Add((stone, essence));
                waiting.AddRange(items);
                paidToday.Add(run.Scene + ":" + run.Kind);
                PlaceChest(grade);
                pay = $"{ClearanceCoffer.Names[grade]}: {DungeonContracts.SealName(seals, run.Tier)}, {gold:N0} gold, {essence} essence and {items.Count} piece{(items.Count == 1 ? "" : "s")} of gear.";
            }
            Save();
            ZoneJournal.RunFinished(run.Scene, run.Tier, medal);
            if (run.Trial != null) run.Met = DungeonTrials.Finished(run.Trial, run.Scene, run.Tier, medal, run.Lost, counts) != null;
            else if (run.Host != null && counts && run.Told != null && run.Told.Length == 3 && run.Told[0] == 'D' && run.Told[2] == '1') DungeonTrials.GuestMet(run.Told[1] - '0', run.Scene, run.Tier);
            result = $"{medal}! {ContractTracker.Clock(time)}{(run.Trial != null ? run.Met ? " · contract met" : " · contract not met" : record ? " · new record" : "")}";
            resultUntil = Time.unscaledTime + 45f;
            TierBossMechanics.Announce($"{Name(run.Kind)} complete: {medal}!", ColorOf(medal));
            UpdateSocialLog.LogAdd($"{Name(run.Kind)} complete in {ContractTracker.Clock(time)}: {medal}{(record ? ", a new record" : "")}. {pay}", "yellow");
        }

        // A map pays by its grade and bounties, never less for a second one in a day.
        private static void FinishMap(Stats player)
        {
            var map = run.Map;
            int level = Math.Max(1, player?.Level ?? 1);
            if (!TierLadder.NearLevel(run.Scene, player) && !LevelSync.WholeVisit)
                UpdateSocialLog.LogAdd("Map cleared, but this dungeon is far below your level. Level sync makes it pay.", "yellow");
            else
            {
                var pay = DungeonMaps.Pay(map, run.Tier, level);
                DungeonContracts.AddSeals(pay.Seals, run.Tier);
                coins += pay.Gold;
                if (EquipmentEnchantments.Material(map.Grade == 2 ? EquipmentEnchantments.PrismaticGemId : EquipmentEnchantments.RunedGemId) is Item jewel) waiting.Add((jewel, 1 + map.Grade / 2));
                if (EquipmentEnchantments.Essence() is Item stone) waiting.Add((stone, pay.Essence));
                string source = run.Tier >= 1 && DungeonLoot.HasTable(run.Scene) ? LevelSync.GearScene(run.Scene) : run.Scene;
                var items = DungeonMaps.Chest(map, source, run.Tier, player, level);
                waiting.AddRange(items);
                PlaceChest(pay.Chest);
                DungeonMaps.Cleared(map);
                UpdateSocialLog.LogAdd($"{map.Name} cleared. {DungeonMaps.Contents(map, run.Tier, level, items.Count(entry => !entry.Item.Stackable && entry.Item.RequiredSlot != Item.SlotType.General))}", "yellow");
            }
            Save();
            result = "Map cleared!";
            resultUntil = Time.unscaledTime + 45f;
            TierBossMechanics.Announce("Map cleared!", DungeonMaps.GradeColors[map.Grade]);
        }

        // Which contract grade a finish is worth.
        internal static DungeonContracts.Grade GradeOf(Medal medal, int twists) => (DungeonContracts.Grade)Math.Max(0, Math.Min((int)DungeonContracts.Grade.Impossible, (int)medal - 1 + twists / 2));

        internal static int Pieces(Medal medal, int twists) => 1 + (medal == Medal.Gold ? 1 : 0) + (twists >= 4 ? 1 : 0);

        internal static (int Seals, int Essence) Pay(string scene, Kind kind, int tier, Medal medal, int twists)
        {
            // Every twist adds something, also beyond the best grade and where the amounts are small.
            float score = (int)medal - 1 + twists / 2f;
            Today();
            float share = Share(scene, kind);
            return (Math.Max(1, Mathf.RoundToInt(Along(new[] { 1f, 2f, 3f, 5f, 10f }, score) * (1f + tier / 6f) * share)),
                Math.Max(1, Mathf.RoundToInt(Along(new[] { 2f, 3f, 5f, 10f, 20f }, score) * (1f + .25f * tier) * share)) + twists);
        }

        // A rush is shorter, and the second of a kind in a day pays half.
        private static float Share(string scene, Kind kind)
        {
            Today();
            return (kind == Kind.Rush ? .6f : 1f) * (paidToday.Contains(scene + ":" + kind) ? .5f : 1f);
        }

        private static float Along(float[] steps, float at)
        {
            int last = steps.Length - 1, low = Math.Min(last - 1, (int)at);
            return at >= last ? steps[last] * (1f + .25f * (at - last)) : Mathf.Lerp(steps[low], steps[low + 1], at - low);
        }

        internal static (int Seals, int Essence, List<(Item Item, int Quality)> Items) RewardFor(string scene, Kind kind, int tier, Medal medal, int twists, Stats player)
        {
            var (seals, essence) = Pay(scene, kind, tier, medal, twists);
            var grade = GradeOf(medal, twists);
            // What drops in this dungeon, on this tier.
            string source = tier >= 1 && DungeonLoot.HasTable(scene) ? LevelSync.GearScene(scene) : scene;
            var items = AreaLoot.Pieces(source, Pieces(medal, twists), tier, player, Math.Max(1, player?.Level ?? 1), grade, () => UnityEngine.Random.Range(1, 100000))
                .Select(item => (item, DungeonContracts.QualityFor(item, grade))).ToList();
            return (seals, essence, items);
        }

        // Everything there is room for. Null when nothing is left.
        internal static string TakeAll()
        {
            if (GameData.InCombat) return "Finish the fight first.";
            var inventory = GameData.PlayerInv;
            if (inventory == null || GameData.Zoning) return "Try again in a moment.";
            string full = null;
            if (chest != null && chest.GetComponent<ClearanceCoffer>() is ClearanceCoffer coffer && !coffer.Opened)
            {
                coffer.Open();
                UnityEngine.Object.Destroy(chest, 25f);
            }
            if (coins > 0)
            {
                inventory.Gold += coins;
                UpdateSocialLog.LogAdd($"You take {coins:N0} gold from the chest.", "yellow");
                coins = 0;
                Save();
            }
            int before = waiting.Count;
            for (int i = waiting.Count - 1; i >= 0; i--)
                if (DungeonContracts.Give(inventory, new List<(Item Item, int Count)> { waiting[i] }, out string message)) waiting.RemoveAt(i);
                else full = message;
            if (waiting.Count != before) { inventory.UpdatePlayerInventory(); Save(); }
            return waiting.Count == 0 ? null : full ?? "Your bags are full.";
        }

        // --- Records --------------------------------------------------------------------------------------------------------

        internal static Record RecordOf(string scene, Kind kind, int tier) => records.TryGetValue($"{scene}|{(int)kind}|{tier}", out var record) ? record : null;

        // True when it is the fastest, or has more twists than any before.
        internal static bool Note(string scene, Kind kind, int tier, float time, int twists, Medal medal)
        {
            string key = $"{scene}|{(int)kind}|{tier}";
            bool first = !records.TryGetValue(key, out var record);
            if (first) records[key] = record = new Record { Best = float.MaxValue, HardTwists = -1 };
            bool faster = time < record.Best, harder = twists > record.HardTwists || twists == record.HardTwists && time < record.HardTime;
            if (faster) { record.Best = time; record.BestTwists = twists; record.BestMedal = medal; }
            if (harder) { record.HardTime = time; record.HardTwists = twists; record.HardMedal = medal; }
            return faster || harder;
        }

        private static void Today()
        {
            if (paidDay == DungeonTwists.Today) return;
            paidDay = DungeonTwists.Today;
            paidToday.Clear();
        }

        private static void Load()
        {
            records.Clear();
            paidToday.Clear();
            waiting.Clear();
            coins = 0;
            unknown.Clear();
            paidDay = 0;
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    try
                    {
                        if (fields[0] == "best" && fields.Length >= 10)
                            records[$"{fields[1]}|{fields[2]}|{fields[3]}"] = new Record
                            {
                                Best = float.Parse(fields[4], CultureInfo.InvariantCulture), BestTwists = int.Parse(fields[5], CultureInfo.InvariantCulture), BestMedal = (Medal)int.Parse(fields[6], CultureInfo.InvariantCulture),
                                HardTime = float.Parse(fields[7], CultureInfo.InvariantCulture), HardTwists = int.Parse(fields[8], CultureInfo.InvariantCulture), HardMedal = (Medal)int.Parse(fields[9], CultureInfo.InvariantCulture)
                            };
                        else if (fields[0] == "day" && fields.Length >= 3)
                        {
                            paidDay = long.Parse(fields[1], CultureInfo.InvariantCulture);
                            foreach (string entry in fields[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) paidToday.Add(entry);
                        }
                        else if (fields[0] == "coins" && fields.Length >= 2) coins = Math.Max(0, int.Parse(fields[1], CultureInfo.InvariantCulture));
                        else if (fields[0] == "reward" && fields.Length >= 3)
                        {
                            var item = GameData.ItemDB?.GetItemByID(Uri.UnescapeDataString(fields[1]));
                            if (item == null || item == GameData.PlayerInv?.Empty) unknown.Add(line);
                            else waiting.Add((item, int.Parse(fields[2], CultureInfo.InvariantCulture)));
                        }
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException) { Debug.LogWarning("[AscendantRealms] Dungeon run record. " + line); }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Dungeon run records. " + ex); }
        }

        private static void Save()
        {
            if (path == null) return;
            var text = new StringBuilder();
            foreach (var entry in records)
            {
                var record = entry.Value;
                text.Append(FormattableString.Invariant($"best|{entry.Key}|{record.Best:0.0}|{record.BestTwists}|{(int)record.BestMedal}|{record.HardTime:0.0}|{record.HardTwists}|{(int)record.HardMedal}\n"));
            }
            text.Append(FormattableString.Invariant($"day|{paidDay}|{string.Join(",", paidToday)}\n"));
            if (coins > 0) text.Append(FormattableString.Invariant($"coins|{coins}\n"));
            foreach (var (item, quality) in waiting) text.Append(FormattableString.Invariant($"reward|{Uri.EscapeDataString(item.Id)}|{quality}\n"));
            foreach (string line in unknown) text.Append(line).Append('\n');
            try { SaveFile.Write(path, text.ToString()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Dungeon run records. " + ex); }
        }

        // For the live test.
        internal static void Reload() { path = null; Tick(); }
        internal static void Skip(float seconds) { if (run != null) run.Since -= seconds; }
        internal static (float Gold, float Silver, int Done, int Total, int Deaths) Now => run == null ? default : (run.Gold, run.Silver, run.Done, run.Total, run.Deaths);
        internal static Character RushBoss => boss;
        internal static bool PretendDead;
        internal static bool RoundTrips()
        {
            var kept = run;
            run = new Run { Id = 2147480001, Kind = Kind.Rush, Mask = 37, Tier = 7, Phase = Phase.Over, Won = true, Time = 321.5f, Gold = 255f, Silver = 435f, Done = 5, Total = 5 };
            var parts = ("RUN|Krakengard|" + Write()).Split('|');
            run = kept;
            var read = Numbers(parts);
            return read != null && parts[2] == "2147480001" && read[1] == 1f && read[2] == 37f && read[3] == 7f && read[4] == (int)Phase.Over && read[5] == 1f && Mathf.Abs(read[6] - 321.5f) < .1f
                && read[7] == 255f && read[10] == 5f && Numbers("RUN|Krakengard|5|x".Split('|')) == null;
        }

        // --- Co-op ----------------------------------------------------------------------------------------------------------

        // The zone owner runs it. The others get its twists and clock, and their own reward and record at the end.
        // RUN|scene|id|kind|twists|tier|phase|won|seconds|gold|silver|done|total|contract
        // The contract is D, its grade and whether it was met.
        private static void Tell()
        {
            tellAt = Time.unscaledTime + 1f;
            if (!CoopInvites.Running || run == null) return;
            foreach (string friend in DungeonClear.PlayersHere(run.Scene)) CoopTrade.SendZone(friend, "RUN", run.Scene, Write());
        }

        private static string Write() => string.Join("|", new object[]
            {
                run.Id, (int)run.Kind, run.Mask, run.Tier, (int)run.Phase, run.Won ? 1 : 0, run.Phase == Phase.Countdown ? Time.unscaledTime - run.Since : Elapsed, run.Gold, run.Silver, run.Done, run.Total,
                run.Trial?.Daily == true ? $"D{(int)run.Trial.Grade}{(run.Met ? 1 : 0)}" : "-", run.Map?.Id ?? "-"
            }.Select(value => value is float number ? number.ToString("0.#", CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture)));

        private static float[] Numbers(string[] parts)
        {
            if (parts.Length < 13) return null;
            var numbers = new float[11];
            for (int i = 0; i < numbers.Length; i++)
                if (i > 0 && !float.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return null;
            return numbers[1] < 0 || numbers[1] > 1 || numbers[4] < (int)Phase.Countdown || numbers[4] > (int)Phase.Over || numbers[6] < 0 ? null : numbers;
        }

        internal static void Receive(string from, string[] parts)
        {
            var scene = SceneManager.GetActiveScene();
            if (path == null || GameData.Zoning || parts.Length < 13 || parts[1] != scene.name || !DungeonClear.IsDungeon(scene.name) || CoopDifficulty.CheckZoneOwner()) return;
            var told = Numbers(parts);
            if (told == null || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || (int)told[3] != HeroicRewards.ActiveTier) return;
            var phase = (Phase)(int)told[4];
            if (run == null || run.Id != id || run.Host != from)
            {
                // Arriving after the end is too late for the reward.
                if (phase == Phase.Over) return;
                run = new Run { Id = id, Host = from, Scene = scene.name, Map = parts.Length > 14 ? DungeonMaps.Read(parts[14]) : null };
                result = null;
            }
            if (run.Phase == Phase.Over) return;
            run.Handle = scene.handle;
            run.Kind = (Kind)(int)told[1];
            run.Mask = (int)told[2] & DungeonTwists.MaskFor(scene.name);
            run.Tier = (int)told[3];
            run.Gold = told[7];
            run.Silver = told[8];
            run.Done = (int)told[9];
            run.Total = (int)told[10];
            run.Seen = Time.unscaledTime;
            run.Told = parts.Length > 13 ? parts[13] : null;
            if (phase == Phase.Over)
            {
                if (told[5] == 1f) Finish(told[6]);
                else End("The host ended the run.");
                return;
            }
            run.Phase = phase;
            run.Since = Time.unscaledTime - told[6];
        }

        private static void Follow(Scene scene)
        {
            if (GameData.Zoning || scene.handle != run.Handle) { run = null; return; }
            if (Going && Time.unscaledTime - run.Seen > 12f) End("The host is gone.");
        }

        // --- On screen ------------------------------------------------------------------------------------------------------

        internal static string Name(Kind kind) => kind == Kind.Timed ? "Timed run" : "Boss rush";

        internal static Color ColorOf(Medal medal) => medal switch
        {
            Medal.Gold => AtlasBoardSkin.Gold,
            Medal.Silver => new Color(.82f, .86f, .92f),
            Medal.Bronze => new Color(.85f, .58f, .36f),
            _ => AtlasBoardSkin.Light
        };

        private static bool Ended => run?.Phase == Phase.Over && result != null && Time.unscaledTime < resultUntil;
        internal static bool HasPay => waiting.Count > 0 || coins > 0;
        private static bool Visible => !GameData.Zoning && !GameData.InCharSelect && path != null && (Going || Ended || HasPay || Returning);
        private static GUIStyle line;
        private static string takeMessage;

        internal static Rect Panel
        {
            get
            {
                float height = (Going || Ended ? run.Trial != null ? 76f : 58f : 0f) + (HasPay ? 34f : 0f) + (Returning ? 52f : 0f) + (confirmEnd && Going ? 30f : 0f) + 12f;
                float top = Mathf.Max(DungeonClear.IsDungeon(SceneManager.GetActiveScene().name) ? 0f : 60f, WorldBoss.PanelBottom + 6f);
                return new Rect((Screen.width - 292f) / 2f, top, 292f, height);
            }
        }

        internal static float PanelBottom => Visible ? Panel.yMax : 0f;
        internal static bool Covers(Vector2 mouse) => Visible && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            var panel = Panel;
            if (HoverText.Over(panel)) return;
            skin.Panel(panel);
            float x = panel.x + 12f, y = panel.y + 6f, width = panel.width - 24f;
            var tint = GUI.contentColor;
            try
            {
                if (Going || Ended)
                {
                    var medal = Ended ? MedalFor(run.Time, run.Gold, run.Silver) : run.Phase == Phase.Running ? MedalFor(Elapsed, run.Gold, run.Silver) : Medal.None;
                    GUI.contentColor = ColorOf(medal);
                    GUI.Label(new Rect(x, y, Ended ? width : width - 118f, 24f), Ended ? result : run.Map != null ? "Dungeon map" : Name(run.Kind), theme.RowName);
                    if (!Ended)
                    {
                        if (run.Map == null || run.Phase == Phase.Countdown) GUI.Label(new Rect(x + width - 114f, y, 58f, 24f), run.Phase == Phase.Countdown ? ContractTracker.Clock(Countdown - (Time.unscaledTime - run.Since)) : Watch(Elapsed), theme.ResourceAmount);
                        GUI.contentColor = tint;
                        if (run.Host == null && GUI.Button(new Rect(x + width - 50f, y, 50f, 22f), "End", theme.Tab)) confirmEnd = !confirmEnd;
                    }
                    GUI.contentColor = AtlasBoardSkin.Light;
                    string goal = run.Phase == Phase.Countdown ? "Get ready" : run.Map != null ? $"Deaths {run.Deaths} of {run.Map.Deaths}" : medal == Medal.Gold ? $"Gold until {ContractTracker.Clock(run.Gold)}"
                        : medal == Medal.Silver ? $"Silver until {ContractTracker.Clock(run.Silver)}" : "Bronze for finishing";
                    string progress = run.Kind == Kind.Rush ? $"Bosses {run.Done}/{run.Total}" : $"Cleared {run.Done}%";
                    GUI.Label(new Rect(x, y + 24f, width, 18f), Ended ? $"{(run.Map != null ? "Dungeon map" : Name(run.Kind))} · {DungeonContracts.ZoneName(run.Scene)}" : run.Phase == Phase.Countdown ? goal : $"{goal} · {progress}", line);
                    GUI.contentColor = AtlasBoardSkin.Muted;
                    GUI.Label(new Rect(x, y + 40f, width, 18f), run.Map != null ? $"{run.Map.Name}" : (run.Mask == 0 ? "No twists" : Count(run.Mask) > 3 ? $"{Count(run.Mask)} twists" : DungeonTwists.Names(run.Mask)) + (run.Deaths > 0 ? $" · deaths {run.Deaths}" : ""), line);
                    y += 60f;
                    if (run.Trial != null)
                    {
                        GUI.contentColor = run.Lost || Ended && !run.Met ? new Color(1f, .45f, .4f) : AtlasBoardSkin.Gold;
                        GUI.Label(new Rect(x, y - 2f, width, 18f), Ended ? DungeonTrials.Title(run.Trial) : DungeonTrials.Status(run.Trial, run.Lost, run.Deaths), line);
                        y += 18f;
                    }
                    GUI.contentColor = tint;
                    if (confirmEnd && Going)
                    {
                        if (GUI.Button(new Rect(x, y, width / 2f - 3f, 24f), "End the run", theme.Action)) End("You ended it.");
                        else if (GUI.Button(new Rect(x + width / 2f + 3f, y, width / 2f - 3f, 24f), "Keep going", theme.Tab)) confirmEnd = false;
                        y += 30f;
                    }
                }
                GUI.contentColor = tint;
                if (HasPay)
                {
                    var coffer = chest != null ? chest.GetComponent<ClearanceCoffer>() : null;
                    string label = coffer != null && !coffer.Opened ? "Open the " + ClearanceCoffer.Names[coffer.Grade].ToLowerInvariant() : $"Take run rewards ({waiting.Count})";
                    if (GUI.Button(new Rect(x, y + 1f, width, 27f), takeMessage != null && Time.unscaledTime < resultUntil ? takeMessage : label, theme.Action))
                    {
                        takeMessage = TakeAll();
                        if (takeMessage != null) resultUntil = Mathf.Max(resultUntil, Time.unscaledTime + 4f);
                    }
                    y += 34f;
                }
                if (Returning)
                {
                    GUI.contentColor = AtlasBoardSkin.Light;
                    GUI.Label(new Rect(x, y, width, 18f), returnBlocked ?? $"Back to {Back.Name} in {Watch(Mathf.Max(0f, ReturnIn))}", line);
                    GUI.contentColor = tint;
                    if (GUI.Button(new Rect(x, y + 20f, width / 2f - 3f, 25f), "Go back now", theme.Action)) GoBack();
                    else if (GUI.Button(new Rect(x + width / 2f + 3f, y + 20f, width / 2f - 3f, 25f), "Stay here", theme.Tab)) Stay();
                }
            }
            finally { GUI.contentColor = tint; }
        }

        private static string Watch(float seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";
    }
}
