using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // A contract board at every well. Eight contracts are offered at a time and the offer changes every six hours; up to
    // three can be active. Each rotation offers three Easy, two Medium, one Veteran, one Elite and one Impossible contract,
    // each harder than the last and paying more:
    //   Easy (patrols, relics): gold, experience and Enchanting Essence.
    //   Medium (longer patrols, more relics, boss hunts): more of each, the tier's material and a small scroll chance.
    //   Veteran (culls with a boss kill, two boss hunts, two full clears): more again and a 35% chance of a random stat scroll.
    //   Elite (onslaughts with two boss kills, boss slayings, 12-minute clears, untouched kills, broken rituals, and no
    //   deaths allowed): a random stat scroll every time.
    //   Impossible (the same at about twice the size, or a huge cull, with more boss kills and an 8-minute clear): the
    //   most of everything and two random stat scrolls.
    // Every reward also grows with the Heroic Tier the contract is done at.
    // Every contract also pays a random piece of equipment, shown on the board before accepting (at least one of a board's
    // offers is a main-hand weapon): the contract
    // dungeon's own tiered piece on Heroic Tiers (outdoors, one from the dungeon nearest the area's level), otherwise an ordinary Erenshor item for the player's level and class.
    // Harder contracts pay a better piece at a higher rank: Easy trash gear, Medium trash gear +1, Veteran boss gear +2,
    // Elite attuned boss gear +4, Impossible attuned or signature gear +6, Grand the same at +5.
    // Each week also brings a Grand Contract (clear four different dungeons at the Heroic Tier it was accepted on), and
    // every claim pays Contract Seals for the board's seal shop: a piece for every slot, every stat scroll, essence and, at a
    // steep price, a Rebirth Scroll. Pieces can be bought at any fusion rank up to +10; each rank costs more than the last.
    internal static class DungeonContracts
    {
        // Saved by name: append new kinds.
        internal enum Kind { Hunt, Relics, Patrol, Clear, Ritual, Untouched, Swift, Grand, Cull, Onslaught, Slayer, Quarry }
        internal enum Grade { Easy, Medium, Veteran, Elite, Impossible, Grand }

        internal sealed class Contract
        {
            internal long Id;
            internal Kind Kind;
            internal string Scene, Target;
            internal int Needed, Progress;
            internal Item.SlotType Slot;
            // The lowest Heroic Tier while the contract was active, which sizes its reward. For the Grand Contract: the
            // tier its clears must be at or above.
            internal int Tier;
            internal readonly HashSet<string> Cleared = new HashSet<string>(StringComparer.Ordinal);
            // Boss kills asked for on top of the main goal, the time limit of a swift clear, and whether dying starts it over.
            internal int Bosses, BossKills, Minutes;
            internal bool Deathless;
            // Some of it was done in an outgrown area without level sync, so it pays for the area's level.
            internal bool Outgrown;
            internal bool Started => Progress > 0 || BossKills > 0;
            internal bool Done => Progress >= Needed && BossKills >= Bosses;
            internal string State => $"{Progress}/{Needed}" + (Bosses > 0 ? $" · bosses {BossKills}/{Bosses}" : "");
            internal Grade Grade;
        }

        internal sealed class Reward
        {
            internal int Gold, Experience, Essence, Materials, Seals, Tier;
            internal string Material;
            internal float ScrollChance;
            internal int Scrolls = 1;
            internal Item Item;
            internal int Quality = 1;
            // The stats its scrolls can be for; any when null.
            internal int[] Stats;
        }

        internal const int MaxActive = 3, Offers = 8, RotationHours = 6, GrandDungeons = 4;
        internal const int CullKills = 55, OnslaughtKills = 45, OnslaughtMinutes = 10;
        internal const int ShopEssence = 3, ShopEssenceCount = 10, ShopRebirth = 60;
        // What a stat scroll or an unfused piece costs: 8 seals on Normal and 2 more every second tier, up to 18 on Tier 10.
        internal static int ShopBase(int tier) => 8 + 2 * (Math.Max(0, Math.Min(10, tier)) / 2);
        // What each fusion rank adds to a piece's price, from +0 to +10.
        internal static readonly int[] ShopRankPrices = { 0, 4, 10, 18, 28, 42, 60, 84, 116, 158, 213 };
        private const int FileVersion = 2; // Later fields are added at the end of a line.
        private static readonly DateTime Epoch = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // A Monday: Grand Contracts change at the start of each week (UTC).
        private static readonly DateTime WeekEpoch = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Item.SlotType[] AllSlots =
        {
            Item.SlotType.Head, Item.SlotType.Neck, Item.SlotType.Shoulder, Item.SlotType.Chest, Item.SlotType.Back,
            Item.SlotType.Arm, Item.SlotType.Bracer, Item.SlotType.Hand, Item.SlotType.Waist, Item.SlotType.Leg,
            Item.SlotType.Foot, Item.SlotType.Ring, Item.SlotType.Primary, Item.SlotType.Secondary, Item.SlotType.Aura,
            Item.SlotType.Charm
        };

        private static readonly List<Contract> active = new List<Contract>();
        private static readonly HashSet<long> taken = new HashSet<long>();
        private static string path;
        internal static bool Ready => path != null;
        private static long period = -1, week = -1;
        private static List<Contract> offers = new List<Contract>();
        private static Contract grandOffer;
        private static readonly HashSet<string> blowsTaken = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> blowsSeen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<(string Key, bool Told, float At)> recentKills = new List<(string, bool, float)>();
        private static string swiftScene, swiftLate, offerScene;
        private static int offerLevel, arrivedIn;
        private static float arrivedAt;
        private static readonly Dictionary<long, float> onslaughtStart = new Dictionary<long, float>();
        internal static string OfferScene => offerScene;
        private static float swiftStart;
        // Contracts that already counted the area's current clear.
        private static readonly HashSet<long> clearCounted = new HashSet<long>();
        private static float clearSeen;
        // Areas where the player died during the current clear, which a deathless swift clear does not forgive.
        private static readonly HashSet<string> swiftDied = new HashSet<string>(StringComparer.Ordinal);
        private static bool wasAlive = true;
        private static bool hooked;
        private static ItemDatabase slotDatabase;
        private static Item.SlotType[] rewardSlots = AllSlots;
        internal static IReadOnlyList<Contract> Active => active;
        internal static IReadOnlyList<Contract> Available => offers;
        internal static Contract GrandOffer => grandOffer;
        // Every Heroic Tier has its own seals (0 is Normal): they are earned on it and buy only what it sells.
        private static readonly int[] sealsBy = new int[TierLadder.Highest + 1];
        // Seals from before they had a tier, until the tier the character plays on is known.
        private static int oldSeals;
        internal static int SealsAt(int tier) => sealsBy[Math.Max(0, Math.Min(TierLadder.Highest, tier))];
        // The seals of the tier the player is on.
        internal static int Seals { get => SealsAt(ContractTier); private set => sealsBy[Math.Max(0, Math.Min(TierLadder.Highest, ContractTier))] = value; }

        internal static string SealName(int amount, int tier) => $"{amount} {TierLadder.TierName(tier)} seal{(amount == 1 ? "" : "s")}";

        // "3 Normal · 14 Tier 2": every tier with seals left.
        internal static string AllSeals() => string.Join(" · ", Enumerable.Range(0, sealsBy.Length).Where(tier => sealsBy[tier] > 0)
            .Select(tier => $"{sealsBy[tier]} {TierLadder.TierName(tier)}"));
        internal static int Purchases { get; private set; }
        internal static string Error { get; private set; }

        // The eight offers of a rotation, easiest first.
        internal static readonly Grade[] OfferGrades =
            { Grade.Easy, Grade.Easy, Grade.Easy, Grade.Medium, Grade.Medium, Grade.Veteran, Grade.Elite, Grade.Impossible };

        // Contracts saved before grades were stored keep the grade their kind had.
        private static Grade LegacyGrade(Kind kind) => kind switch
        {
            Kind.Relics => Grade.Easy,
            Kind.Patrol => Grade.Easy,
            Kind.Hunt => Grade.Veteran,
            Kind.Clear => Grade.Veteran,
            Kind.Cull => Grade.Veteran,
            Kind.Grand => Grade.Grand,
            _ => Grade.Elite
        };

        internal static long CurrentPeriod => (long)Math.Floor((DateTime.UtcNow - Epoch).TotalHours / RotationHours);
        internal static long CurrentWeek => (long)Math.Floor((DateTime.UtcNow - WeekEpoch).TotalDays / 7);
        internal static TimeSpan UntilRotation => Epoch.AddHours((CurrentPeriod + 1) * RotationHours) - DateTime.UtcNow;
        internal static TimeSpan UntilWeek => WeekEpoch.AddDays((CurrentWeek + 1) * 7) - DateTime.UtcNow;
        private static long GrandId(long forWeek) => -(forWeek + 1);
        private static int Counted => active.Count(contract => contract.Kind != Kind.Grand);

        // The Heroic Tier contracts are offered and paid at: the tier the player has chosen. The zone's effective tier can
        // read lower in towns and at wells, which left contracts paying as if on Tier 0.
        internal static int ContractTier => Math.Max(HeroicRewards.ActiveTier, HeroicRewards.SelectedTier);
        // Contracts accepted before limits were saved keep the ones they had.
        // Minutes a timed contract allows, 0 for the others.
        internal static int TimeLimit(Contract contract) => contract.Kind == Kind.Onslaught ? OnslaughtMinutes : contract.Kind == Kind.Swift ? SwiftLimit(contract) : 0;

        // Null until its first kill.
        internal static float? SecondsLeft(Contract contract)
        {
            float limit = TimeLimit(contract) * 60f;
            if (contract.Kind == Kind.Onslaught)
                return onslaughtStart.TryGetValue(contract.Id, out float start) ? Mathf.Max(0f, limit - (Time.unscaledTime - start)) : (float?)null;
            return contract.Kind != Kind.Swift || swiftScene != contract.Scene ? (float?)null : Mathf.Max(0f, limit - (Time.unscaledTime - swiftStart));
        }

        // A contract against the clock that is under way in this area, or ran out of time there before the area was cleared.
        internal static Contract TimedHere(string scene) => active.FirstOrDefault(contract => contract.Scene == scene && TimeLimit(contract) > 0 && !contract.Done
            && contract.Progress < contract.Needed && SecondsLeft(contract) != null);

        internal static float GrandSecondsLeft => (float)(WeekEpoch.AddDays(7 * (CurrentWeek + 1)) - DateTime.UtcNow).TotalSeconds;

        // A window that runs out starts over at once, not at the next kill.
        private static void ExpireOnslaughts()
        {
            foreach (var timed in active.Where(contract => contract.Kind == Kind.Onslaught && contract.Progress < contract.Needed).ToArray())
            {
                bool started = onslaughtStart.TryGetValue(timed.Id, out float start);
                if (started ? Time.unscaledTime - start <= OnslaughtMinutes * 60f : timed.Progress == 0) continue;
                onslaughtStart.Remove(timed.Id);
                if (started) UpdateSocialLog.LogAdd($"Contract: {Title(timed)}. Time ran out at {timed.Progress}/{timed.Needed}: the count starts over with your next kill.", "yellow");
                timed.Progress = 0;
                Save();
            }
        }

        // Pays for the player's own level although the area is below it: all of it was done with level sync.
        internal static bool Synced(Contract contract) => contract.Scene != null && LevelSync.IsOutgrown(contract.Scene)
            && (active.Contains(contract) && contract.Started ? !contract.Outgrown : LevelSync.Active);

        internal static int SwiftLimit(Contract contract) => (contract.Minutes > 0 ? contract.Minutes : contract.Grade == Grade.Impossible ? 12 : 20)
            // Bosses with much more health take longer.
            + (DungeonHealth.Of(contract.Scene).Boss > 1.5f ? 2 : 0);
        private static readonly System.Random scrollRoll = new System.Random();
        internal static int RandomScrollStat() { lock (scrollRoll) return scrollRoll.Next(FusionGameplay.StatScrollStats); }
        private static float RandomScrollChance() { lock (scrollRoll) return (float)scrollRoll.NextDouble(); }

        // Every slot the game has equipment for (Erenshor has no shoulder items in some versions).
        internal static Item.SlotType[] RewardSlots
        {
            get
            {
                var database = GameData.ItemDB;
                if (database?.ItemDB == null || database == slotDatabase) return rewardSlots;
                slotDatabase = database;
                return rewardSlots = AllSlots.Where(slot => database.ItemDB.Any(item => item != null
                    && (DungeonLoot.VanillaGear(item) || AuraItem(item)) && DungeonLoot.SlotFits(item.RequiredSlot, slot))).ToArray();
            }
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { path = null; return; }
            if (!hooked)
            {
                hooked = true;
                TierBossMechanics.BlowStarted += boss => blowsSeen.Add(boss);
                TierBossMechanics.BlowLanded += boss => blowsTaken.Add(boss);
                TierBossMechanics.RitualBroken += boss => Advance(contract => contract.Kind == Kind.Ritual
                    && HeroicRewards.ActiveTier >= TierBossMechanics.RitualTier && SceneManager.GetActiveScene().name == contract.Scene, "You broke the ritual");
            }
            string file = profile + ".contracts-v1";
            if (path != file)
            {
                path = file;
                Load();
                period = week = -1;
            }
            if (oldSeals > 0 && TierLadder.Ready)
            {
                int kept = ContractTier;
                UpdateSocialLog.LogAdd($"Contract Seals now belong to the Heroic Tier they are earned on. Your {oldSeals} seals are {TierLadder.TierName(kept)} seals.", "yellow");
                Seals += oldSeals;
                oldSeals = 0;
                Save();
            }
            // Each area's board offers that area's contracts.
            var place = SceneManager.GetActiveScene();
            string here = place.name;
            if (arrivedIn != place.handle || GameData.Zoning) { arrivedIn = place.handle; arrivedAt = Time.unscaledTime; }
            // Some offers are about the enemies that live here, which take a moment to be known.
            bool settled = Time.unscaledTime - arrivedAt > 6f || !DungeonClear.IsDungeon(here) && !DungeonClear.IsOutdoor(here) || DungeonClear.Locals(place).Count > 0 && Time.unscaledTime - arrivedAt > 2f;
            if (!GameData.Zoning && settled && (period != CurrentPeriod || offerScene != here || offerLevel != player.Level))
            {
                period = CurrentPeriod;
                offerScene = here;
                offerLevel = player.Level;
                offers = Generate(player, period, here);
            }
            if (week != CurrentWeek)
            {
                week = CurrentWeek;
                grandOffer = player.Level >= 10 ? new Contract { Id = GrandId(week), Kind = Kind.Grand, Grade = Grade.Grand, Needed = GrandDungeons,
                    Slot = SlotOrder(week * 7919 + StableHash(player.MyName ?? "")).First() } : null;
            }
            ExpireOnslaughts();
            if (GameData.Zoning) return;
            bool alive = player.Myself == null || player.Myself.Alive;
            if (wasAlive && !alive) PlayerDied(here);
            wasAlive = alive;
            int tier = HeroicRewards.ActiveTier;
            string scene = SceneManager.GetActiveScene().name;
            if (swiftScene != null && swiftScene != scene) swiftScene = null;
            if (!DungeonClear.CompletedHere(scene))
            {
                // Not at once: a co-op guest can miss the host's updates for a few seconds during a finished clear.
                if (Time.unscaledTime - clearSeen > 15f) clearCounted.Clear();
                // Reset after a failed swift clear: the next kill starts a new one.
                if (swiftLate == scene) { swiftLate = swiftScene = null; swiftDied.Remove(scene); }
                return;
            }
            clearSeen = Time.unscaledTime;
            foreach (var contract in active.Where(contract => contract.Kind == Kind.Clear && !contract.Done && contract.Scene == scene).ToArray())
                if (clearCounted.Add(contract.Id)) Advance(entry => entry == contract, "Area cleared");
            foreach (var contract in active.Where(contract => contract.Kind == Kind.Swift && !contract.Done && contract.Scene == scene).ToArray())
            {
                bool died = contract.Deathless && swiftDied.Contains(scene);
                if (!died && swiftScene == scene && Time.unscaledTime - swiftStart <= SwiftLimit(contract) * 60f)
                    Advance(entry => entry == contract, $"Cleared in {(Time.unscaledTime - swiftStart) / 60f:0.0} minutes");
                else if (swiftLate != scene)
                {
                    swiftLate = scene;
                    UpdateSocialLog.LogAdd($"Contract: {Title(contract)}. {(died ? "You died during this clear" : "Too slow")}: the area is clear, so reset it at the Dungeon Clear panel and try again"
                        + $" within {SwiftLimit(contract)} minutes of the first kill.", "yellow");
                }
            }
            var grand = active.FirstOrDefault(contract => contract.Kind == Kind.Grand);
            if (grand != null && !grand.Done && DungeonClear.IsDungeon(scene) && tier >= grand.Tier && grand.Cleared.Add(scene))
            {
                grand.Progress = grand.Cleared.Count;
                UpdateSocialLog.LogAdd($"Contract: {Title(grand)}. {ZoneName(scene)} cleared."
                    + (grand.Done ? " Complete — claim your reward at any well." : $" ({grand.Progress}/{grand.Needed})"), "yellow");
                Save();
            }
        }

        // Called where the game rolls an enemy's loot, and for kills the co-op zone owner reports.
        internal static void ObserveKill(Character defeated)
        {
            var me = GameData.PlayerStats?.Myself;
            EnemyCurses.FoeDied(defeated);
            if (defeated == null || me == null || defeated.MyNPC == null || !DungeonClear.Combatant(defeated.MyNPC)) return;
            if (Vector3.Distance(defeated.transform.position, me.transform.position) > 60f) return;
            string scene = defeated.gameObject.scene.name;
            string name = DungeonClear.BossName(defeated.MyNPC);
            if (Repeated(scene, name, told: false)) return;
            bool boss = DungeonClear.Boss(defeated.MyNPC, scene);
            int level = LevelSync.RealLevel(defeated.MyStats);
            LevelSync.Killed(level);
            int marks = Champions.IsSecret(defeated) ? ZoneJournal.SecretKill : Champions.IsChampion(defeated) ? ZoneJournal.ChampionKill : 0;
            ZoneJournal.Kill(scene, name, boss, marks);
            Kill(scene, name, level, boss);
            if (CoopInvites.Running && CoopDifficulty.CheckZoneOwner())
                foreach (string friend in DungeonClear.PlayersHere(scene))
                    CoopTrade.SendZone(friend, "CONTRACT", "KILL", scene, name, level, boss ? 1 : 0, marks);
        }

        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 6 || parts[1] != "KILL" || parts[2] != SceneManager.GetActiveScene().name || CoopDifficulty.CheckZoneOwner()) return;
            int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int level);
            int marks = 0;
            if (parts.Length > 6) int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out marks);
            if (Repeated(parts[2], parts[3], told: true)) return;
            LevelSync.Killed(level);
            ZoneJournal.Kill(parts[2], parts[3], parts[5] == "1", marks);
            Kill(parts[2], parts[3], level, parts[5] == "1");
        }

        // In co-op a death can be seen here and also be told by the zone owner: each pair counts once. Two enemies of the same
        // name that fall together are two kills.
        private static bool Repeated(string scene, string name, bool told)
        {
            string key = scene + "|" + name;
            recentKills.RemoveAll(entry => Time.time - entry.At > 4f);
            int other = recentKills.FindIndex(entry => entry.Key == key && entry.Told != told);
            if (other >= 0) recentKills.RemoveAt(other);
            else if (CoopInvites.Running) recentKills.Add((key, told, Time.time));
            return other >= 0;
        }

        // Dying in the area starts a deathless contract over.
        internal static void PlayerDied(string scene)
        {
            swiftDied.Add(scene);
            bool changed = false;
            foreach (var contract in active.Where(contract => contract.Deathless && !contract.Done && contract.Scene == scene))
            {
                if (contract.Progress == 0 && contract.BossKills == 0) continue;
                UpdateSocialLog.LogAdd($"Contract: {Title(contract)}. You died at {contract.State}: the count starts over.", "yellow");
                contract.Progress = contract.BossKills = 0;
                onslaughtStart.Remove(contract.Id);
                changed = true;
            }
            if (changed) Save();
        }

        private static void Kill(string scene, string name, int level, bool boss)
        {
            // A swift clear is timed from the first kill seen in the area.
            if (swiftScene != scene && !DungeonClear.CompletedHere(scene))
            {
                swiftScene = scene;
                swiftStart = Time.unscaledTime;
            }
            int mine = GameData.PlayerStats?.Level ?? 1;
            level = LevelSync.KillLevel(level);
            // Near your level, or at least as strong as the area's weakest enemies when you have outgrown it.
            var area = TravelZones.Find(scene);
            bool worthy = boss || level >= Math.Min(mine - 5, area != null && area.MinLevel > 0 ? area.MinLevel : mine - 5);
            Advance(contract => contract.Scene == scene && contract.Kind == Kind.Hunt && contract.Target == name, "Target defeated");
            Advance(contract => contract.Scene == scene && contract.Kind == Kind.Quarry && contract.Target == name, null);
            if (worthy) Advance(contract => contract.Scene == scene && (contract.Kind == Kind.Patrol || contract.Kind == Kind.Cull), null);
            if (worthy)
                foreach (var timed in active.Where(contract => contract.Scene == scene && contract.Kind == Kind.Onslaught && contract.Progress < contract.Needed).ToArray())
                {
                    // The window starts at the first kill; when it runs out, the count starts over.
                    if (!onslaughtStart.TryGetValue(timed.Id, out float start) || Time.unscaledTime - start > OnslaughtMinutes * 60f)
                    {
                        if (timed.Progress > 0)
                            UpdateSocialLog.LogAdd($"Contract: {Title(timed)}. Time ran out at {timed.Progress}/{timed.Needed}: the count starts over.", "yellow");
                        onslaughtStart[timed.Id] = Time.unscaledTime;
                        timed.Progress = 0;
                    }
                    Advance(contract => contract == timed, null);
                }
            if (worthy && UnityEngine.Random.value < .4f)
                Advance(contract => contract.Scene == scene && contract.Kind == Kind.Relics, "You recover a relic");
            if (boss)
            {
                Advance(contract => contract.Scene == scene && contract.Kind == Kind.Slayer, "Boss slain");
                Advance(contract => contract.Scene == scene, "Boss slain", bossKill: true);
            }
            if (boss && TierBossMechanics.Tiered(scene))
            {
                if (HeroicRewards.ActiveTier >= TierBossMechanics.BlowTier && blowsSeen.Contains(name) && !blowsTaken.Contains(name))
                    Advance(contract => contract.Kind == Kind.Untouched && contract.Scene == scene, "Defeated without being hit");
                blowsSeen.Remove(name);
                blowsTaken.Remove(name);
            }
        }

        private static void Advance(Func<Contract, bool> match, string note, bool bossKill = false)
        {
            bool changed = false;
            // A contract pays at the lowest Heroic Tier it made progress at.
            int now = ContractTier;
            foreach (var contract in active)
            {
                if (contract.Kind == Kind.Grand || (bossKill ? contract.BossKills >= contract.Bosses : contract.Progress >= contract.Needed) || !match(contract)) continue;
                if (now < contract.Tier) contract.Tier = now;
                if (!contract.Started) contract.Outgrown = false;
                if (contract.Scene != null && LevelSync.IsOutgrown(contract.Scene) && !(contract.Kind == Kind.Clear || contract.Kind == Kind.Swift ? LevelSync.WholeVisit : LevelSync.Active))
                    contract.Outgrown = true;
                if (bossKill) contract.BossKills++;
                else contract.Progress++;
                changed = true;
                string state = contract.Done ? " Complete — claim your reward at any well." : $" ({contract.State})";
                if (note != null || contract.Done || contract.Progress % 5 == 0)
                    UpdateSocialLog.LogAdd($"Contract: {Title(contract)}.{(note != null ? " " + note + "." : "")}{state}", "yellow");
            }
            if (changed) Save();
        }

        internal static bool CanAccept(Contract offer, out string reason)
        {
            reason = null;
            if (offer.Kind == Kind.Grand)
            {
                if (active.Any(contract => contract.Kind == Kind.Grand)) reason = "You already hold a Grand Contract.";
                else if (taken.Contains(offer.Id)) reason = "Done for this week.";
            }
            else if (Counted >= MaxActive) reason = $"You can hold {MaxActive} contracts at once (plus the Grand Contract).";
            else if (taken.Contains(offer.Id)) reason = "Already taken this rotation.";
            return reason == null;
        }

        // The slots a contract can pay for, in a random order. Tiered dungeons have no charms or auras.
        private static Item.SlotType[] SlotOrder(long seed)
        {
            var random = new System.Random(unchecked((int)seed));
            return RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).OrderBy(_ => random.Next()).ToArray();
        }

        internal static bool Accept(Contract offer, out string message)
        {
            if (!CanAccept(offer, out message)) return false;
            active.Add(new Contract
            {
                Id = offer.Id, Kind = offer.Kind, Grade = offer.Grade, Scene = offer.Scene, Target = offer.Target,
                Needed = offer.Needed, Slot = offer.Slot, Tier = ContractTier, Bosses = offer.Bosses, Minutes = offer.Minutes, Deathless = offer.Deathless
            });
            taken.Add(offer.Id);
            Save();
            message = $"Accepted: {Title(offer)}.";
            return true;
        }

        internal static void Abandon(Contract contract)
        {
            active.Remove(contract);
            // It goes back on its board, and starts from nothing when it is accepted again. A claimed one stays taken.
            taken.Remove(contract.Id);
            onslaughtStart.Remove(contract.Id);
            Save();
        }

        private static readonly Dictionary<string, Reward> previews = new Dictionary<string, Reward>(StringComparer.Ordinal);

        // For the board, which draws every frame: the same reward until the contract, tier or level changes.
        internal static Reward Preview(Contract contract, Stats player)
        {
            bool mine = active.Contains(contract);
            int tier = mine ? contract.Tier : ContractTier;
            string key = FormattableString.Invariant($"{contract.Id}|{Synced(contract)}|{mine}|{contract.Slot}|{tier}|{player?.Level}|{contract.Cleared.Count}|{AreaLoot.Version}");
            if (previews.TryGetValue(key, out var reward)) return reward;
            if (previews.Count > 200) previews.Clear();
            return previews[key] = RewardOf(contract, player);
        }

        internal static Reward RewardOf(Contract contract, Stats player)
        {
            int playerLevel = Math.Max(1, player?.Level ?? 1);
            int level = RewardLevel(contract, player);
            int tier = Math.Max(0, active.Contains(contract) ? contract.Tier : ContractTier);
            int grade = (int)contract.Grade;
            int baseGold = 25 * level + 10 * tier * level;
            // Each Heroic Tier adds a quarter to the essence and materials, a sixth to the seals, a tenth to the experience
            // and 4% to the scroll chance.
            float tierScale = 1f + .25f * tier;
            int Scaled(int amount, float scale) => amount <= 0 ? 0 : Mathf.RoundToInt(amount * scale);
            float scrollBase = new[] { 0f, .15f, .35f, 1f, 1f, 1f }[grade];
            // Experience shrinks with the square of how far the area is below the character.
            float experienceScale = Mathf.Min(1f, (float)level / playerLevel);
            experienceScale *= experienceScale;
            string scene = contract.Kind == Kind.Grand
                ? contract.Cleared.Where(DungeonLoot.HasTable).OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault() ?? BestDungeon(player)
                // An outgrown dungeon done with level sync drops, and pays, tiered pieces for the character's own level.
                : Synced(contract) && tier >= 1 && DungeonLoot.HasTable(contract.Scene) ? BestDungeon(level) : contract.Scene;
            string area = contract.Kind == Kind.Grand ? null : contract.Scene;
            float Extra(AreaRewards.Extra extra) => AreaRewards.Share(area, extra);
            bool scrolls = Extra(AreaRewards.Extra.Scrolls) > 1f;
            // What the area itself drops: for the contract's slot, or for another when it has nothing for that one.
            var item = player == null ? null : AreaLoot.Piece(scene, contract.Slot, tier, player, contract.Id, level, contract.Grade)
                ?? (contract.Slot == Item.SlotType.Primary ? RewardFor(scene, contract.Slot, tier, player, contract.Id, level, contract.Grade) : null) ?? AreaLoot.Any(scene, tier, player, contract.Id, level, contract.Grade) ?? RewardFor(scene, contract.Slot, tier, player, contract.Id, level, contract.Grade);
            return new Reward
            {
                Tier = tier,
                Gold = Mathf.RoundToInt(baseGold * new[] { 1f, 1.5f, 2.5f, 4f, 7f, 8f }[grade] * Extra(AreaRewards.Extra.Gold)),
                Experience = Math.Max(1, (int)((player?.ExperienceToLevelUp ?? 5) / new[] { 6f, 5f, 4f, 3f, 2f, 2f }[grade]
                    * experienceScale * (1f + .1f * tier) * Mathf.Sqrt(Extra(AreaRewards.Extra.Experience)))),
                Essence = Scaled(new[] { 2, 3, 5, 10, 20, 18 }[grade], tierScale * Extra(AreaRewards.Extra.Essence)),
                Materials = Scaled(new[] { 0, 1, 1, 3, 5, 4 }[grade] + (Extra(AreaRewards.Extra.Materials) > 1f ? 1 : 0), tierScale * Extra(AreaRewards.Extra.Materials)),
                Material = EquipmentEnchantments.ContractMaterial(tier),
                ScrollChance = scrollBase <= 0f && !scrolls ? 0f : Mathf.Min(1f, scrollBase + .04f * tier + (scrolls ? .3f : 0f)),
                Scrolls = (contract.Grade == Grade.Impossible ? 2 : 1) + (scrolls && contract.Grade >= Grade.Elite ? 1 : 0),
                Stats = area == null ? null : AreaRewards.Stats(area),
                Seals = Extra(AreaRewards.Extra.Seals) > 1f ? Mathf.CeilToInt(Scaled(new[] { 1, 2, 3, 5, 10, 12 }[grade], 1f + tier / 6f) * 1.4f) : Scaled(new[] { 1, 2, 3, 5, 10, 12 }[grade], 1f + tier / 6f),
                Item = item,
                Quality = QualityFor(item, contract.Grade)
            };
        }

        // The rank a contract's item comes at. Auras and anything else that cannot be fused have no ranks.
        internal static int QualityFor(Item item, Grade grade) => item == null || !EquipmentFusion.CanFuse(item)
            || item.RequiredSlot == Item.SlotType.Aura ? 1
            : EquipmentFusion.StandardQuality(new[] { 0, 1, 2, 4, 6, 5 }[(int)grade]);

        internal static DungeonLoot.PieceKind PieceFor(Grade grade) => grade switch
        {
            Grade.Easy => DungeonLoot.PieceKind.Trash,
            Grade.Medium => DungeonLoot.PieceKind.Trash,
            Grade.Veteran => DungeonLoot.PieceKind.Boss,
            Grade.Elite => DungeonLoot.PieceKind.Attuned,
            _ => DungeonLoot.PieceKind.Finest
        };

        // "Name +3" for a ranked piece.
        internal static string RankedName(Item item, int quality) => item == null ? "" : item.ItemName + (quality > 1 ? $" +{EquipmentFusion.RankOf(quality)}" : "");

        // The Grand Contract's stat scroll is the stat the player picks; the others roll one.
        internal static bool Claim(Contract contract, int chosenStat, out string message)
        {
            message = null;
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            if (!contract.Done || player == null || inventory == null) return false;
            if (GameData.InCombat) { message = "Claim rewards out of combat."; return false; }
            var reward = RewardOf(contract, player);
            var items = new List<(Item Item, int Count)>();
            if (reward.Item != null) items.Add((reward.Item, reward.Quality));
            items.Add((EquipmentEnchantments.Essence(), reward.Essence));
            if (reward.Materials > 0) items.Add((EquipmentEnchantments.Material(reward.Material), reward.Materials));
            // Each scroll rolls its own stat, never one already paid by this claim; the Grand Contract's is the stat the
            // player picks.
            var rolled = new HashSet<int>();
            for (int i = 0; i < reward.Scrolls; i++)
                if (reward.ScrollChance > 0f && RandomScrollChance() < reward.ScrollChance)
                {
                    int Roll() => reward.Stats == null ? RandomScrollStat() : reward.Stats[RandomScrollStat() % reward.Stats.Length];
                    int stat = contract.Kind == Kind.Grand ? chosenStat : Roll();
                    for (int retry = 0; retry < 40 && contract.Kind != Kind.Grand && !rolled.Add(stat); retry++) stat = Roll();
                    items.Add((FusionGameplay.ContractStatScroll(stat, reward.Tier), 1));
                }
            if (!Give(inventory, items, out message)) return false;
            inventory.Gold += reward.Gold;
            inventory.UpdatePlayerInventory();
            player.EarnedXP(reward.Experience);
            sealsBy[Math.Max(0, Math.Min(TierLadder.Highest, reward.Tier))] += reward.Seals;
            active.Remove(contract);
            Save();
            message = $"Reward: {string.Join(", ", items.Where(entry => entry.Item != null).Select(Label))},"
                + $" {reward.Gold:N0} gold, {reward.Experience:N0} experience and {SealName(reward.Seals, reward.Tier)}.";
            UpdateSocialLog.LogAdd("Contract complete. " + message, "yellow");
            Rebirth.ContractDone();
            return true;
        }

        // A new life: no contracts under way and no seals. What this rotation has paid already stays paid.
        internal static void Reborn()
        {
            active.Clear();
            Array.Clear(sealsBy, 0, sealsBy.Length);
            oldSeals = 0;
            Save();
        }

        internal static void AddSeals(int amount, int tier)
        {
            if (amount <= 0) return;
            sealsBy[Math.Max(0, Math.Min(TierLadder.Highest, tier))] += amount;
            Save();
        }

        // Count is the stack for stackable items and the quality for equipment, as in the game's own inventory.
        private static string Label((Item Item, int Count) entry) => !entry.Item.Stackable ? RankedName(entry.Item, entry.Count)
            : entry.Count > 1 ? $"{entry.Count} {entry.Item.ItemName}" : entry.Item.ItemName;

        internal enum Purchase { Piece, Scroll, Essence, Rebirth }

        // The rank a piece is sold at: auras and anything else that cannot be fused have none.
        internal static int ShopRank(Item item, int rank) => item != null && EquipmentFusion.CanFuse(item)
            && item.RequiredSlot != Item.SlotType.Aura ? Math.Max(0, Math.Min(EquipmentFusion.MaxRank, rank)) : 0;

        internal static int Price(Purchase what, int rank = 0) => what switch
        {
            Purchase.Piece => ShopBase(ContractTier) + ShopRankPrices[rank],
            Purchase.Scroll => ShopBase(ContractTier),
            Purchase.Rebirth => ShopRebirth,
            _ => ShopEssence
        };

        // What the seal shop of this area sells this player now: what drops here, and for the slots it has nothing for, pieces from
        // the dungeons around it. They change with the contracts.
        internal static Item ShopItem(Purchase what, Stats player, Item.SlotType slot, int stat)
        {
            int tier = ContractTier;
            return what switch
            {
                Purchase.Piece => player == null ? null : RewardFor(offerScene, slot, tier, player,
                    CurrentPeriod * 101 + (int)slot * 7 + AreaRewards.Place(offerScene) * 13, ShopLevel(player)),
                Purchase.Rebirth => FusionGameplay.ShopRebirthScroll(),
                Purchase.Scroll => FusionGameplay.ContractStatScroll(stat, tier),
                _ => EquipmentEnchantments.Essence()
            };
        }

        // An outgrown area sells for its own level, unless level sync brings it up to the character's.
        private static int ShopLevel(Stats player) => LevelSync.Active || !(TravelZones.Find(offerScene) is TravelZones.Area area) || area.MaxLevel <= 0
            ? Math.Max(1, player.Level) : Math.Min(Math.Max(1, player.Level), area.MaxLevel + 3);

        internal static bool Buy(Purchase what, Item.SlotType slot, int stat, out string message, int wantedRank = 0)
        {
            message = null;
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            if (player == null || inventory == null) return false;
            var item = ShopItem(what, player, slot, stat);
            if (item == null) { message = "Nothing for that slot yet."; return false; }
            int rank = what == Purchase.Piece ? ShopRank(item, wantedRank) : 0;
            int price = Price(what, rank);
            if (Seals < price) { message = $"You need {SealName(price, ContractTier)}."; return false; }
            var items = new List<(Item Item, int Count)> { (item, what == Purchase.Essence ? ShopEssenceCount : EquipmentFusion.StandardQuality(rank)) };
            if (what == Purchase.Essence)
                items.Add((EquipmentEnchantments.Material(EquipmentEnchantments.ContractMaterial(ContractTier)), 1));
            if (!Give(inventory, items, out message)) return false;
            Seals -= price;
            Purchases++;
            Rebirth.Bought();
            Save();
            message = $"Bought {string.Join(" and ", items.Select(Label))}"
                + $" for {SealName(price, ContractTier)}.";
            UpdateSocialLog.LogAdd("Seal shop. " + message, "yellow");
            return true;
        }

        internal static bool Give(Inventory inventory, List<(Item Item, int Count)> items, out string message)
        {
            message = null;
            items.RemoveAll(entry => entry.Item == null || entry.Count <= 0);
            int free = inventory.StoredSlots.Count(slot => slot != null && !slot.TrashSlot && slot.MyItem == inventory.Empty);
            if (free < items.Count) { message = $"Make room in your bags for {items.Count} items first."; return false; }
            foreach (var (item, count) in items)
                if (!inventory.AddItemToInv(item, count)) inventory.ForceItemToInv(item, count);
            return true;
        }

        // For one slot: what the area drops, else on Heroic Tiers a tiered piece from the dungeons around it, else an ordinary
        // item for the player.
        internal static Item RewardFor(string scene, Item.SlotType slot, int tier, Stats player, long seed, int rewardLevel = 0, Grade grade = Grade.Easy)
        {
            int level = rewardLevel > 0 ? rewardLevel : Math.Max(1, player.Level);
            if (AreaLoot.Piece(scene, slot, tier, player, seed, level, grade) is Item local) return local;
            if (tier >= 1 && scene != null && AreaRewards.From(scene, seed, level) is string near)
            {
                var piece = DungeonLoot.ContractPiece(near, slot, Math.Min(tier, 10), player.CharacterClass, seed, PieceFor(grade));
                if (piece != null) return piece;
            }
            return RewardItem(player, slot, seed, rewardLevel, finest: grade >= Grade.Veteran);
        }

        // The tiered dungeon whose level range is closest to the player's.
        internal static string BestDungeon(Stats player) => BestDungeon(Math.Max(1, player?.Level ?? 1));

        internal static string BestDungeon(int level)
        {
            return TravelZones.All.Where(area => area.MinLevel > 0 && !DungeonClear.IsRaid(area.Scene) && DungeonLoot.HasTable(area.Scene))
                .OrderBy(area => level >= area.MinLevel && level <= area.MaxLevel + 3 ? 0 : 1)
                .ThenBy(area => Math.Abs((area.MinLevel + area.MaxLevel) / 2 - level))
                .Select(area => area.Scene).FirstOrDefault();
        }

        private static bool AuraItem(Item item) => item != null && item.RequiredSlot == Item.SlotType.Aura && !item.Stackable
            && !item.Template && !string.IsNullOrEmpty(item.Id) && item.TeachSpell == null && item.TeachSkill == null
            && item.AssignQuestOnRead == null && !DungeonLoot.IsGearId(item.Id);

        // An ordinary Erenshor item for that slot that the player's class can use, within a few levels of the reward level.
        // The finest are the highest level of those.
        internal static Item RewardItem(Stats player, Item.SlotType slot, long seed, int rewardLevel = 0, bool finest = false)
        {
            var database = GameData.ItemDB?.ItemDB;
            if (database == null) return null;
            int level = Math.Max(1, rewardLevel > 0 ? rewardLevel : player.Level);
            // Every Erenshor charm is a relic (one at a time), so charms are allowed to be.
            bool Kind(Item item) => (DungeonLoot.VanillaGear(item) || AuraItem(item)) && (!item.Relic || slot == Item.SlotType.Charm)
                && !item.NoTradeNoDestroy && DungeonLoot.SlotFits(item.RequiredSlot, slot)
                && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass));
            var pool = database.Where(item => Kind(item) && item.ItemLevel <= level + 2).ToArray();
            // A slot whose items all start above the level (charms begin at 22) offers its lowest ones.
            if (pool.Length == 0)
            {
                var all = database.Where(Kind).ToArray();
                if (all.Length == 0) return null;
                int lowest = all.Min(item => item.ItemLevel);
                pool = all.Where(item => item.ItemLevel == lowest).ToArray();
            }
            int best = pool.Where(item => item.ItemLevel >= level - 5).Select(item => item.ItemLevel).DefaultIfEmpty(pool.Max(item => item.ItemLevel)).Max();
            var near = pool.Where(item => item.ItemLevel >= Math.Min(best, level) - 4).OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            if (near.Length == 0) near = pool;
            if (finest) near = near.Where(item => item.ItemLevel == near.Max(other => other.ItemLevel)).ToArray();
            return near[(int)(Math.Abs(seed * 7919 + level) % near.Length)];
        }

        // Rewards are sized to the area: a character who has outgrown it is paid as if a few levels above its enemies.
        internal static int RewardLevel(Contract contract, Stats player)
        {
            int level = Math.Max(1, player?.Level ?? 1);
            var area = TravelZones.Find(contract.Scene);
            return contract.Kind == Kind.Grand || Synced(contract) || area == null || area.MinLevel <= 0 ? level : Math.Min(level, area.MaxLevel + 3);
        }

        // The well's own area: its enemies, its bosses and, in a dungeon, its clears and boss challenges.
        private static List<Contract> Generate(Stats player, long rotation, string scene)
        {
            var result = new List<Contract>();
            var area = TravelZones.Find(scene);
            if (area == null || area.MinLevel <= 0) return result;
            var random = new System.Random(unchecked((int)(rotation * 31 + StableHash(player.MyName ?? "") + StableHash(scene))));
            var hunts = DungeonLoot.ContractBosses().Where(boss => boss.Scene == scene).Select(boss => boss.Boss)
                .Concat(BossBook.Seen(scene)).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
            int tier = HeroicRewards.ActiveTier;
            bool dungeon = DungeonClear.IsDungeon(scene);
            bool tiered = TierBossMechanics.Tiered(scene);
            var locals = DungeonClear.Locals(SceneManager.GetActiveScene());
            // Each grade's kinds and how much each asks; harder grades ask more of the same kinds.
            var easy = new List<Kind> { Kind.Relics, Kind.Patrol };
            var medium = new List<Kind> { Kind.Relics, Kind.Patrol };
            // Contracts on the area's own creatures come twice as often as the others.
            if (locals.Count > 0) { easy.Add(Kind.Quarry); easy.Add(Kind.Quarry); medium.Add(Kind.Quarry); medium.Add(Kind.Quarry); }
            if (hunts.Count > 0) medium.Add(Kind.Hunt);
            var veteran = new List<Kind> { Kind.Cull };
            if (locals.Count > 0) veteran.Add(Kind.Quarry);
            if (hunts.Count > 0) veteran.Add(Kind.Hunt);
            if (dungeon) veteran.Add(Kind.Clear);
            var elite = new List<Kind> { Kind.Onslaught };
            if (dungeon) { elite.Add(Kind.Swift); elite.Add(Kind.Slayer); }
            if (tiered && tier >= TierBossMechanics.BlowTier) elite.Add(Kind.Untouched);
            if (tiered && tier >= TierBossMechanics.RitualTier) elite.Add(Kind.Ritual);
            var impossible = new List<Kind>(elite) { Kind.Cull };
            List<Kind> PoolOf(Grade grade) => grade switch
            {
                Grade.Easy => easy,
                Grade.Medium => medium,
                Grade.Veteran => veteran,
                Grade.Elite => elite,
                _ => impossible
            };
            int NeededFor(Kind kind, Grade grade) => (kind, grade) switch
            {
                (Kind.Relics, Grade.Easy) => 5 + random.Next(2),
                (Kind.Relics, _) => 10 + random.Next(3),
                (Kind.Patrol, Grade.Easy) => 14 + 2 * random.Next(3),
                (Kind.Patrol, _) => 28 + 2 * random.Next(3),
                (Kind.Hunt, Grade.Veteran) => 2,
                (Kind.Quarry, Grade.Easy) => 6 + random.Next(3),
                (Kind.Quarry, Grade.Medium) => 14 + random.Next(4),
                (Kind.Quarry, _) => 28,
                (Kind.Clear, _) => 2,
                (Kind.Cull, Grade.Impossible) => 130,
                (Kind.Cull, _) => CullKills,
                (Kind.Onslaught, Grade.Impossible) => 75,
                (Kind.Onslaught, _) => OnslaughtKills,
                (Kind.Untouched, Grade.Impossible) => 6,
                (Kind.Untouched, _) => 3,
                (Kind.Ritual, Grade.Impossible) => 7,
                (Kind.Ritual, _) => 4,
                (Kind.Slayer, Grade.Impossible) => 12,
                (Kind.Slayer, _) => 6,
                _ => 1
            };
            // Boss kills on top of a kill count: only where there are bosses to find.
            int BossesFor(Kind kind, Grade grade) => kind != Kind.Onslaught && kind != Kind.Cull || !dungeon && hunts.Count == 0 ? 0
                : grade == Grade.Veteran ? 1 : grade == Grade.Elite ? dungeon ? 2 : 1 : grade == Grade.Impossible ? dungeon ? 4 : 2 : 0;
            long baseId = rotation * 1000 + AreaRewards.Place(scene) % 100 * 10;
            foreach (var grade in OfferGrades)
            {
                var pool = PoolOf(grade);
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var kind = pool[random.Next(pool.Count)];
                    var contract = new Contract { Id = baseId + result.Count, Kind = kind, Grade = grade, Scene = scene };
                    contract.Needed = NeededFor(kind, grade);
                    contract.Bosses = BossesFor(kind, grade);
                    contract.Deathless = grade == Grade.Elite || grade == Grade.Impossible;
                    if (kind == Kind.Swift) contract.Minutes = grade == Grade.Impossible ? 8 : 12;
                    if (kind == Kind.Hunt) contract.Target = hunts[random.Next(hunts.Count)];
                    if (kind == Kind.Quarry) contract.Target = locals[random.Next(locals.Count)];
                    // No two offers alike: same kind and target is allowed only at a different size or grade.
                    if (result.Any(other => other.Kind == contract.Kind && other.Target == contract.Target
                        && (other.Needed == contract.Needed || other.Grade == grade && kind == Kind.Hunt || kind == Kind.Quarry))) continue;
                    result.Add(contract);
                    break;
                }
            }
            // Every offer pays for another slot, and one of them for the main hand, as far as the area drops something for them.
            AreaLoot.Read(SceneManager.GetActiveScene());
            var slots = SlotOrder(rotation * 31 + StableHash(scene) * 7L + StableHash(player.MyName ?? ""));
            var dropped = slots.Where(slot => AreaLoot.Piece(scene, slot, ContractTier, player, 1, Math.Min(player.Level, area.MaxLevel + 3), Grade.Easy) != null).ToArray();
            if (dropped.Length > 0) slots = dropped;
            if (slots.Length > 0 && result.Count > 0)
            {
                int weapon = Array.IndexOf(slots, Item.SlotType.Primary), place = random.Next(result.Count);
                if (weapon >= result.Count) (slots[weapon], slots[place]) = (slots[place], slots[weapon]);
                for (int i = 0; i < result.Count; i++) result[i].Slot = slots[i % slots.Length];
            }
            return result.OrderBy(contract => contract.Grade).ToList();
        }
        internal static int StableHash(string text)
        {
            unchecked
            {
                int hash = 23;
                foreach (char c in text) hash = hash * 31 + c;
                return hash;
            }
        }

        internal static string ZoneName(string scene) => TravelZones.Find(scene)?.Name ?? scene;

        internal static string GradeName(Grade grade) => grade == Grade.Grand ? "Grand" : grade.ToString();

        internal static string Title(Contract contract) => contract.Kind switch
        {
            Kind.Hunt => $"Hunt {contract.Target}",
            Kind.Quarry => $"Thin Out: {contract.Target}",
            Kind.Relics => $"Relic Recovery in {ZoneName(contract.Scene)}",
            Kind.Patrol => $"Clear the Roads of {ZoneName(contract.Scene)}",
            Kind.Clear => $"Purge {ZoneName(contract.Scene)}",
            Kind.Swift => $"Swift Purge of {ZoneName(contract.Scene)}",
            Kind.Cull => $"Cull {ZoneName(contract.Scene)}",
            Kind.Onslaught => $"Onslaught in {ZoneName(contract.Scene)}",
            Kind.Slayer => $"Slay the Lords of {ZoneName(contract.Scene)}",
            Kind.Ritual => "Break the Boss's Channel",
            Kind.Grand => "Grand Contract: The Long March",
            _ => "Untouched"
        };

        internal static string Describe(Contract contract) => Goal(contract)
            + (contract.Bosses > 0 ? $" Also slay {contract.Bosses} boss{(contract.Bosses == 1 ? "" : "es")} there." : "")
            + (contract.Deathless ? contract.Kind == Kind.Swift ? " No deaths." : " Dying there starts it over." : "");

        private static string Goal(Contract contract) => contract.Kind switch
        {
            Kind.Hunt => $"Defeat {contract.Target} in {ZoneName(contract.Scene)}{(contract.Needed > 1 ? $" {contract.Needed} times" : "")}.",
            Kind.Quarry => $"Defeat {contract.Needed} of {ZoneName(contract.Scene)}'s own: {contract.Target}.",
            Kind.Relics => $"Defeat enemies near your level in {ZoneName(contract.Scene)} to recover {contract.Needed} relics.",
            Kind.Patrol => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)}.",
            Kind.Clear => contract.Needed > 1 ? $"Complete {contract.Needed} full clears of {ZoneName(contract.Scene)}. Reset the area to clear it again."
                : $"Complete a full clear of {ZoneName(contract.Scene)}.",
            Kind.Cull => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)}.",
            Kind.Onslaught => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)} within {OnslaughtMinutes} minutes of the first.",
            Kind.Slayer => $"Slay {contract.Needed} bosses in {ZoneName(contract.Scene)}. The same boss counts again after a reset.",
            Kind.Swift => $"Complete a full clear of {ZoneName(contract.Scene)} within {SwiftLimit(contract)} minutes of your first kill there.",
            Kind.Ritual => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.RitualTier}+), break a boss's channel {contract.Needed} times (see the boss journal in the Dungeon Finder).",
            Kind.Grand => $"Fully clear {contract.Needed} different dungeons at Heroic Tier {(active.Contains(contract) ? contract.Tier : ContractTier)} or higher this week."
                + (contract.Cleared.Count > 0 ? " Cleared: " + string.Join(", ", contract.Cleared.Select(ZoneName)) + "." : ""),
            _ => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.BlowTier}+), defeat {(contract.Needed > 1 ? contract.Needed + " bosses" : "a boss")} without being hit by any of their moves."
        };

        // The slot of the piece a contract pays: another than its own when the area has nothing for that one.
        internal static Item.SlotType PaidSlot(Contract contract, Stats player) =>
            Preview(contract, player).Item is Item item && item != null && !DungeonLoot.SlotFits(item.RequiredSlot, contract.Slot) ? item.RequiredSlot : contract.Slot;

        internal static string SlotName(Item.SlotType slot) => slot switch
        {
            Item.SlotType.Primary => "Main hand",
            Item.SlotType.Secondary => "Off hand",
            Item.SlotType.Leg => "Legs",
            Item.SlotType.Foot => "Feet",
            Item.SlotType.Arm => "Arms",
            Item.SlotType.Hand => "Hands",
            _ => slot.ToString()
        };

        private static void Load()
        {
            active.Clear();
            taken.Clear();
            Array.Clear(sealsBy, 0, sealsBy.Length);
            oldSeals = Purchases = 0;
            Error = null;
            try
            {
                if (!File.Exists(path)) return;
                var lines = File.ReadAllLines(path);
                if (lines.Length == 0 || lines[0] != "v1" && lines[0] != "v" + FileVersion) return;
                foreach (var line in lines.Skip(1))
                {
                    var fields = line.Split(new[] { '|' });
                    if (fields[0] == "taken" && fields.Length > 1)
                    {
                        foreach (var id in fields[1].Split(new[] { ',' })) if (long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)) taken.Add(value);
                    }
                    else if (fields[0] == "seals" && fields.Length >= 3)
                    {
                        // The first number has no tier: it is from before seals had one.
                        oldSeals = int.Parse(fields[1], CultureInfo.InvariantCulture);
                        Purchases = int.Parse(fields[2], CultureInfo.InvariantCulture);
                        if (fields.Length >= 4)
                        {
                            var saved = fields[3].Split(new[] { ',' });
                            for (int i = 0; i < saved.Length && i < sealsBy.Length; i++) sealsBy[i] = int.Parse(saved[i], CultureInfo.InvariantCulture);
                        }
                    }
                    else if (fields[0] == "active" && fields.Length >= 8)
                    {
                        var contract = new Contract
                        {
                            Id = long.Parse(fields[1], CultureInfo.InvariantCulture),
                            Kind = (Kind)Enum.Parse(typeof(Kind), fields[2]),
                            Scene = fields[3].Length == 0 ? null : fields[3],
                            Target = fields[4].Length == 0 ? null : fields[4],
                            Needed = int.Parse(fields[5], CultureInfo.InvariantCulture),
                            Progress = int.Parse(fields[6], CultureInfo.InvariantCulture),
                            Slot = (Item.SlotType)Enum.Parse(typeof(Item.SlotType), fields[7]),
                            // Contracts from before grades were sized by the tier at claim; keep them at the current one.
                            Tier = fields.Length >= 9 ? int.Parse(fields[8], CultureInfo.InvariantCulture) : HeroicRewards.ActiveTier
                        };
                        if (fields.Length >= 10)
                            foreach (var scene in fields[9].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) contract.Cleared.Add(scene);
                        contract.Grade = fields.Length >= 11 && Enum.TryParse(fields[10], out Grade saved) ? saved : LegacyGrade(contract.Kind);
                        if (fields.Length >= 15)
                        {
                            contract.Bosses = int.Parse(fields[11], CultureInfo.InvariantCulture);
                            contract.BossKills = int.Parse(fields[12], CultureInfo.InvariantCulture);
                            contract.Minutes = int.Parse(fields[13], CultureInfo.InvariantCulture);
                            contract.Deathless = fields[14] == "1";
                        }
                        contract.Outgrown = fields.Length >= 16 ? fields[15] == "1" : contract.Started;
                        // A Grand Contract lasts its week.
                        if (contract.Kind != Kind.Grand || contract.Id == GrandId(CurrentWeek)) active.Add(contract);
                    }
                }
                long now = CurrentPeriod;
                taken.RemoveWhere(id => id >= 0 ? id / 1000 < now - 1 : id != GrandId(CurrentWeek));
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is OverflowException)
            {
                Error = "Could not read your contracts.";
                Debug.LogWarning("[AscendantRealms] Contracts. " + ex);
            }
        }

        private static void Save()
        {
            if (path == null) return;
            try
            {
                var text = new StringBuilder("v" + FileVersion + "\n");
                text.Append("seals|").Append(oldSeals.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(Purchases.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(string.Join(",", sealsBy.Select(count => count.ToString(CultureInfo.InvariantCulture)))).Append('\n');
                text.Append("taken|").Append(string.Join(",", taken.Select(id => id.ToString(CultureInfo.InvariantCulture)))).Append('\n');
                foreach (var contract in active)
                    text.Append(string.Join("|", "active", contract.Id.ToString(CultureInfo.InvariantCulture), contract.Kind, contract.Scene ?? "",
                        contract.Target ?? "", contract.Needed.ToString(CultureInfo.InvariantCulture),
                        contract.Progress.ToString(CultureInfo.InvariantCulture), contract.Slot,
                        contract.Tier.ToString(CultureInfo.InvariantCulture), string.Join(",", contract.Cleared), contract.Grade,
                        contract.Bosses.ToString(CultureInfo.InvariantCulture), contract.BossKills.ToString(CultureInfo.InvariantCulture),
                        contract.Minutes.ToString(CultureInfo.InvariantCulture), contract.Deathless ? "1" : "0", contract.Outgrown ? "1" : "0")).Append('\n');
                SaveFile.Write(path, text.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Error = "Could not save your contracts.";
                Debug.LogWarning("[AscendantRealms] Contracts. " + ex);
            }
        }
    }
}
