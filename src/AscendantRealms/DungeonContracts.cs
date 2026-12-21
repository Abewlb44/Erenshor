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
    // A contract board at every well. Five contracts are offered at a time and the offer changes every six hours; up to
    // three can be active. Contracts come in three grades that pay differently:
    //   Standard (patrols, relic recovery): gold, experience and Enchanting Essence.
    //   Veteran (boss hunts, full clears): twice the gold, more essence, the tier's enchanting material and a 35% chance
    //   of a stat scroll.
    //   Elite (untouched kills, broken rituals, swift clears): four times the gold, the most essence and materials and a
    //   stat scroll at the player's Heroic Tier.
    // Every contract also pays an item for the equipment slot chosen when accepting it (all sixteen slots): the contract
    // dungeon's own tiered piece on Heroic Tiers, otherwise an ordinary Erenshor item for the player's level and class.
    // Each week also brings a Grand Contract (clear three different dungeons at the Heroic Tier it was accepted on), and
    // every claim pays Contract Seals that buy a chosen piece, a chosen stat scroll or essence at the board's seal shop.
    internal static class DungeonContracts
    {
        // Saved by name: append new kinds.
        internal enum Kind { Hunt, Relics, Patrol, Clear, Ritual, Untouched, Swift, Grand, Cull, Onslaught }
        internal enum Grade { Standard, Veteran, Elite, Grand }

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
            internal bool Done => Progress >= Needed;
            internal Grade Grade => GradeOf(Kind);
        }

        internal sealed class Reward
        {
            internal int Gold, Experience, Essence, Materials, Seals, Tier;
            internal string Material;
            internal float ScrollChance;
            internal Item Item;
        }

        internal const int MaxActive = 3, Offers = 5, RotationHours = 6, SwiftMinutes = 20, GrandDungeons = 3;
        internal const int CullKills = 35, OnslaughtKills = 25, OnslaughtMinutes = 10;
        internal const int ShopPiece = 12, ShopScroll = 8, ShopEssence = 3, ShopEssenceCount = 10;
        private const int FileVersion = 2;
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
        private static long period = -1, week = -1;
        private static List<Contract> offers = new List<Contract>();
        private static Contract grandOffer;
        private static readonly HashSet<string> blowsTaken = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> blowsSeen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> recentKills = new Dictionary<string, float>(StringComparer.Ordinal);
        private static string swiftScene, swiftLate, offerScene;
        private static int offerLevel;
        private static readonly Dictionary<long, float> onslaughtStart = new Dictionary<long, float>();
        internal static string OfferScene => offerScene;
        private static float swiftStart;
        private static bool hooked;
        private static ItemDatabase slotDatabase;
        private static Item.SlotType[] rewardSlots = AllSlots;
        internal static IReadOnlyList<Contract> Active => active;
        internal static IReadOnlyList<Contract> Available => offers;
        internal static Contract GrandOffer => grandOffer;
        internal static int Seals { get; private set; }
        internal static int Purchases { get; private set; }
        internal static string Error { get; private set; }

        internal static Grade GradeOf(Kind kind) => kind switch
        {
            Kind.Relics => Grade.Standard,
            Kind.Patrol => Grade.Standard,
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
                    && SceneManager.GetActiveScene().name == contract.Scene, "You broke the ritual");
            }
            string file = profile + ".contracts-v1";
            if (path != file)
            {
                path = file;
                Load();
                period = week = -1;
            }
            // Each area's board offers that area's contracts.
            string here = SceneManager.GetActiveScene().name;
            if (!GameData.Zoning && (period != CurrentPeriod || offerScene != here || offerLevel != player.Level))
            {
                period = CurrentPeriod;
                offerScene = here;
                offerLevel = player.Level;
                offers = Generate(player, period, here);
            }
            if (week != CurrentWeek)
            {
                week = CurrentWeek;
                grandOffer = player.Level >= 10 ? new Contract { Id = GrandId(week), Kind = Kind.Grand, Needed = GrandDungeons } : null;
            }
            if (GameData.Zoning) return;
            int tier = HeroicRewards.ActiveTier;
            bool lowered = false;
            foreach (var contract in active.Where(contract => contract.Kind != Kind.Grand && !contract.Done && tier < contract.Tier))
            {
                contract.Tier = tier;
                lowered = true;
            }
            if (lowered) Save();
            string scene = SceneManager.GetActiveScene().name;
            if (swiftScene != null && swiftScene != scene) swiftScene = null;
            if (!DungeonClear.CompletedHere(scene)) { if (swiftLate == scene) swiftLate = null; return; }
            foreach (var contract in active.Where(contract => contract.Kind == Kind.Clear && !contract.Done && contract.Scene == scene).ToArray())
                Advance(entry => entry == contract, "Area cleared");
            foreach (var contract in active.Where(contract => contract.Kind == Kind.Swift && !contract.Done && contract.Scene == scene).ToArray())
            {
                if (swiftScene == scene && Time.unscaledTime - swiftStart <= SwiftMinutes * 60f)
                    Advance(entry => entry == contract, $"Cleared in {(Time.unscaledTime - swiftStart) / 60f:0.0} minutes");
                else if (swiftLate != scene)
                {
                    swiftLate = scene;
                    UpdateSocialLog.LogAdd($"Contract: {Title(contract)}. Too slow: reset the area at the Dungeon Clear panel and try again"
                        + $" within {SwiftMinutes} minutes of the first kill.", "yellow");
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
            if (defeated == null || me == null || defeated.MyNPC == null || !DungeonClear.Combatant(defeated.MyNPC)) return;
            if (Vector3.Distance(defeated.transform.position, me.transform.position) > 60f) return;
            string scene = defeated.gameObject.scene.name;
            string name = DungeonClear.BossName(defeated.MyNPC);
            bool boss = DungeonClear.Boss(defeated.MyNPC, scene);
            int level = defeated.MyStats?.Level ?? 0;
            Kill(scene, name, level, boss);
            if (CoopInvites.Running && CoopDifficulty.CheckZoneOwner())
                foreach (string friend in DungeonClear.PlayersHere(scene))
                    CoopTrade.SendZone(friend, "CONTRACT", "KILL", scene, name, level, boss ? 1 : 0);
        }

        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 6 || parts[1] != "KILL" || parts[2] != SceneManager.GetActiveScene().name || CoopDifficulty.CheckZoneOwner()) return;
            int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int level);
            Kill(parts[2], parts[3], level, parts[5] == "1");
        }

        private static void Kill(string scene, string name, int level, bool boss)
        {
            // The same death can arrive twice in co-op (locally and from the zone owner); count it once.
            string key = scene + "|" + name;
            if (recentKills.TryGetValue(key, out float at) && Time.time - at < 2.5f) return;
            recentKills[key] = Time.time;
            if (recentKills.Count > 64)
                foreach (var old in recentKills.Where(entry => Time.time - entry.Value > 10f).Select(entry => entry.Key).ToArray()) recentKills.Remove(old);
            // A swift clear is timed from the first kill seen in the area.
            if (swiftScene != scene && !DungeonClear.CompletedHere(scene))
            {
                swiftScene = scene;
                swiftStart = Time.unscaledTime;
            }
            int mine = GameData.PlayerStats?.Level ?? 1;
            // Near your level, or at least as strong as the area's weakest enemies when you have outgrown it.
            var area = TravelZones.Find(scene);
            bool worthy = boss || level >= Math.Min(mine - 5, area != null && area.MinLevel > 0 ? area.MinLevel : mine - 5);
            Advance(contract => contract.Scene == scene && contract.Kind == Kind.Hunt && contract.Target == name, "Target defeated");
            if (worthy) Advance(contract => contract.Scene == scene && (contract.Kind == Kind.Patrol || contract.Kind == Kind.Cull), null);
            if (worthy)
                foreach (var timed in active.Where(contract => contract.Scene == scene && contract.Kind == Kind.Onslaught && !contract.Done).ToArray())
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
            if (boss && TierBossMechanics.Tiered(scene))
            {
                if (blowsSeen.Contains(name) && !blowsTaken.Contains(name))
                    Advance(contract => contract.Kind == Kind.Untouched && contract.Scene == scene, "Defeated without being hit");
                blowsSeen.Remove(name);
                blowsTaken.Remove(name);
            }
        }

        private static void Advance(Func<Contract, bool> match, string note)
        {
            bool changed = false;
            foreach (var contract in active)
            {
                if (contract.Done || contract.Kind == Kind.Grand || !match(contract)) continue;
                contract.Progress++;
                changed = true;
                string state = contract.Done ? " Complete — claim your reward at any well." : $" ({contract.Progress}/{contract.Needed})";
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

        internal static bool Accept(Contract offer, Item.SlotType slot, out string message)
        {
            if (!CanAccept(offer, out message)) return false;
            active.Add(new Contract
            {
                Id = offer.Id, Kind = offer.Kind, Scene = offer.Scene, Target = offer.Target, Needed = offer.Needed, Slot = slot,
                Tier = HeroicRewards.ActiveTier
            });
            taken.Add(offer.Id);
            Save();
            message = $"Accepted: {Title(offer)}.";
            return true;
        }

        internal static void Abandon(Contract contract)
        {
            active.Remove(contract);
            Save();
        }

        private static readonly Dictionary<string, Reward> previews = new Dictionary<string, Reward>(StringComparer.Ordinal);

        // For the board, which draws every frame: the same reward until the contract, slot, tier or level changes.
        internal static Reward Preview(Contract contract, Item.SlotType slot, Stats player)
        {
            bool mine = active.Contains(contract);
            if (!mine) contract.Slot = slot;
            int tier = mine ? contract.Tier : HeroicRewards.ActiveTier;
            string key = FormattableString.Invariant($"{contract.Id}|{mine}|{contract.Slot}|{tier}|{player?.Level}|{contract.Cleared.Count}");
            if (previews.TryGetValue(key, out var reward)) return reward;
            if (previews.Count > 200) previews.Clear();
            return previews[key] = RewardOf(contract, player);
        }

        internal static Reward RewardOf(Contract contract, Stats player)
        {
            int playerLevel = Math.Max(1, player?.Level ?? 1);
            int level = RewardLevel(contract, player);
            int tier = Math.Max(0, active.Contains(contract) ? contract.Tier : HeroicRewards.ActiveTier);
            int grade = (int)contract.Grade;
            int baseGold = 25 * level + 10 * tier * level;
            // Experience shrinks with the square of how far the area is below the character.
            float experienceScale = Mathf.Min(1f, (float)level / playerLevel);
            experienceScale *= experienceScale;
            string scene = contract.Kind == Kind.Grand
                ? contract.Cleared.Where(DungeonLoot.HasTable).OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault() ?? BestDungeon(player)
                : contract.Scene;
            return new Reward
            {
                Tier = tier,
                Gold = baseGold * new[] { 1, 2, 4, 8 }[grade],
                Experience = Math.Max(1, (int)((player?.ExperienceToLevelUp ?? 5) / new[] { 5, 4, 3, 2 }[grade] * experienceScale)),
                Essence = new[] { 3, 5, 8, 15 }[grade],
                Materials = new[] { 0, 1, 2, 3 }[grade],
                Material = EquipmentEnchantments.ContractMaterial(tier),
                ScrollChance = new[] { 0f, .35f, 1f, 1f }[grade],
                Seals = new[] { 1, 2, 4, 10 }[grade],
                Item = player == null ? null : RewardFor(scene, contract.Slot, tier, player, contract.Id, level)
            };
        }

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
            if (reward.Item != null) items.Add((reward.Item, 1));
            items.Add((EquipmentEnchantments.Essence(), reward.Essence));
            if (reward.Materials > 0) items.Add((EquipmentEnchantments.Material(reward.Material), reward.Materials));
            if (reward.ScrollChance > 0 && UnityEngine.Random.value < reward.ScrollChance)
            {
                int stat = contract.Kind == Kind.Grand ? chosenStat : UnityEngine.Random.Range(0, FusionGameplay.StatScrollStats);
                items.Add((FusionGameplay.ContractStatScroll(stat, reward.Tier), 1));
            }
            if (!Give(inventory, items, out message)) return false;
            inventory.Gold += reward.Gold;
            inventory.UpdatePlayerInventory();
            player.EarnedXP(reward.Experience);
            Seals += reward.Seals;
            active.Remove(contract);
            Save();
            message = $"Reward: {string.Join(", ", items.Where(entry => entry.Item != null).Select(entry => entry.Count > 1 ? $"{entry.Count} {entry.Item.ItemName}" : entry.Item.ItemName))},"
                + $" {reward.Gold:N0} gold, {reward.Experience:N0} experience and {reward.Seals} Contract Seal{(reward.Seals == 1 ? "" : "s")}.";
            UpdateSocialLog.LogAdd("Contract complete. " + message, "yellow");
            return true;
        }

        internal enum Purchase { Piece, Scroll, Essence }

        internal static int Price(Purchase what) => what switch
        {
            Purchase.Piece => ShopPiece,
            Purchase.Scroll => ShopScroll,
            _ => ShopEssence
        };

        // What the seal shop sells this player now: the piece is from the tiered dungeon nearest their level.
        internal static Item ShopItem(Purchase what, Stats player, Item.SlotType slot, int stat)
        {
            int tier = HeroicRewards.ActiveTier;
            return what switch
            {
                Purchase.Piece => player == null ? null : RewardFor(BestDungeon(player), slot, tier, player, CurrentPeriod * 101 + Purchases),
                Purchase.Scroll => FusionGameplay.ContractStatScroll(stat, tier),
                _ => EquipmentEnchantments.Essence()
            };
        }

        internal static bool Buy(Purchase what, Item.SlotType slot, int stat, out string message)
        {
            message = null;
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            if (player == null || inventory == null) return false;
            int price = Price(what);
            if (Seals < price) { message = $"You need {price} Contract Seals."; return false; }
            var item = ShopItem(what, player, slot, stat);
            if (item == null) { message = "Nothing for that slot yet."; return false; }
            var items = new List<(Item Item, int Count)> { (item, what == Purchase.Essence ? ShopEssenceCount : 1) };
            if (what == Purchase.Essence)
                items.Add((EquipmentEnchantments.Material(EquipmentEnchantments.ContractMaterial(HeroicRewards.ActiveTier)), 1));
            if (!Give(inventory, items, out message)) return false;
            Seals -= price;
            Purchases++;
            Save();
            message = $"Bought {string.Join(" and ", items.Select(entry => entry.Count > 1 ? $"{entry.Count} {entry.Item.ItemName}" : entry.Item.ItemName))}"
                + $" for {price} seals.";
            UpdateSocialLog.LogAdd("Seal shop. " + message, "yellow");
            return true;
        }

        private static bool Give(Inventory inventory, List<(Item Item, int Count)> items, out string message)
        {
            message = null;
            items.RemoveAll(entry => entry.Item == null || entry.Count <= 0);
            int free = inventory.StoredSlots.Count(slot => slot != null && !slot.TrashSlot && slot.MyItem == inventory.Empty);
            if (free < items.Count) { message = $"Make room in your bags for {items.Count} items first."; return false; }
            foreach (var (item, count) in items)
                if (!inventory.AddItemToInv(item, item.Stackable ? count : 1)) inventory.ForceItemToInv(item, item.Stackable ? count : 1);
            return true;
        }

        // A contract dungeon's own tiered piece on Heroic Tiers, otherwise an ordinary item for the player.
        internal static Item RewardFor(string scene, Item.SlotType slot, int tier, Stats player, long seed, int rewardLevel = 0)
        {
            if (tier >= 1 && scene != null && DungeonLoot.HasTable(scene))
            {
                var piece = DungeonLoot.ContractPiece(scene, slot, Math.Min(tier, 10), player.CharacterClass, seed);
                if (piece != null) return piece;
            }
            return RewardItem(player, slot, seed, rewardLevel);
        }

        // The tiered dungeon whose level range is closest to the player's.
        internal static string BestDungeon(Stats player)
        {
            int level = Math.Max(1, player?.Level ?? 1);
            return TravelZones.All.Where(area => area.MinLevel > 0 && DungeonLoot.HasTable(area.Scene))
                .OrderBy(area => level >= area.MinLevel && level <= area.MaxLevel + 3 ? 0 : 1)
                .ThenBy(area => Math.Abs((area.MinLevel + area.MaxLevel) / 2 - level))
                .Select(area => area.Scene).FirstOrDefault();
        }

        private static bool AuraItem(Item item) => item != null && item.RequiredSlot == Item.SlotType.Aura && !item.Stackable
            && !item.Template && !string.IsNullOrEmpty(item.Id) && item.TeachSpell == null && item.TeachSkill == null
            && item.AssignQuestOnRead == null && !DungeonLoot.IsGearId(item.Id);

        // An ordinary Erenshor item for that slot that the player's class can use, within a few levels of the reward level.
        internal static Item RewardItem(Stats player, Item.SlotType slot, long seed, int rewardLevel = 0)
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
            return near[(int)(Math.Abs(seed * 7919 + level) % near.Length)];
        }

        // Rewards are sized to the area: a character who has outgrown it is paid as if a few levels above its enemies.
        internal static int RewardLevel(Contract contract, Stats player)
        {
            int level = Math.Max(1, player?.Level ?? 1);
            var area = TravelZones.Find(contract.Scene);
            return contract.Kind == Kind.Grand || area == null || area.MinLevel <= 0 ? level : Math.Min(level, area.MaxLevel + 3);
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
            var standard = new List<Kind> { Kind.Relics, Kind.Patrol };
            var veteran = new List<Kind> { Kind.Cull };
            if (hunts.Count > 0) veteran.Add(Kind.Hunt);
            if (dungeon) veteran.Add(Kind.Clear);
            var elite = new List<Kind> { Kind.Onslaught };
            if (dungeon) elite.Add(Kind.Swift);
            if (tiered && tier >= TierBossMechanics.BlowTier) elite.Add(Kind.Untouched);
            if (tiered && tier >= TierBossMechanics.RitualTier) elite.Add(Kind.Ritual);
            // One of each grade first, then any; hunts can name different bosses.
            var pools = new[] { standard, veteran, elite };
            var kinds = pools.SelectMany(pool => pool).ToList();
            long baseId = rotation * 1000 + (StableHash(scene) & 0x7fffffff) % 100 * 10;
            for (int i = 0, attempts = 0; result.Count < Offers && attempts < 60; attempts++)
            {
                var pool = i < pools.Length ? pools[i] : kinds;
                var kind = pool[random.Next(pool.Count)];
                var contract = new Contract { Id = baseId + result.Count, Kind = kind, Scene = scene, Needed = 1 };
                switch (kind)
                {
                    case Kind.Hunt: contract.Target = hunts[random.Next(hunts.Count)]; break;
                    case Kind.Ritual: contract.Needed = 2; break;
                    case Kind.Relics: contract.Needed = 5; break;
                    case Kind.Patrol: contract.Needed = 15; break;
                    case Kind.Cull: contract.Needed = CullKills; break;
                    case Kind.Onslaught: contract.Needed = OnslaughtKills; break;
                }
                if (result.Any(other => other.Kind == contract.Kind && other.Target == contract.Target)) continue;
                result.Add(contract);
                i++;
            }
            return result.OrderBy(contract => contract.Grade).ToList();
        }
        private static int StableHash(string text)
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
            Kind.Relics => $"Relic Recovery in {ZoneName(contract.Scene)}",
            Kind.Patrol => $"Clear the Roads of {ZoneName(contract.Scene)}",
            Kind.Clear => $"Purge {ZoneName(contract.Scene)}",
            Kind.Swift => $"Swift Purge of {ZoneName(contract.Scene)}",
            Kind.Cull => $"Cull {ZoneName(contract.Scene)}",
            Kind.Onslaught => $"Onslaught in {ZoneName(contract.Scene)}",
            Kind.Ritual => "Break the Boss's Channel",
            Kind.Grand => "Grand Contract: The Long March",
            _ => "Untouched"
        };

        internal static string Describe(Contract contract) => contract.Kind switch
        {
            Kind.Hunt => $"Defeat {contract.Target} in {ZoneName(contract.Scene)}.",
            Kind.Relics => $"Defeat enemies near your level in {ZoneName(contract.Scene)} to recover {contract.Needed} relics.",
            Kind.Patrol => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)}.",
            Kind.Clear => $"Complete a full clear of {ZoneName(contract.Scene)}.",
            Kind.Cull => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)}.",
            Kind.Onslaught => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)} within {OnslaughtMinutes} minutes of the first.",
            Kind.Swift => $"Complete a full clear of {ZoneName(contract.Scene)} within {SwiftMinutes} minutes of your first kill there.",
            Kind.Ritual => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.RitualTier}+), break a boss's channel {contract.Needed} times (see the boss journal in the Dungeon Finder).",
            Kind.Grand => $"Fully clear {contract.Needed} different dungeons at Heroic Tier {(active.Contains(contract) ? contract.Tier : HeroicRewards.ActiveTier)} or higher this week."
                + (contract.Cleared.Count > 0 ? " Cleared: " + string.Join(", ", contract.Cleared.Select(ZoneName)) + "." : ""),
            _ => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.BlowTier}+), defeat a boss without being hit by any of its moves."
        };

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
            Seals = Purchases = 0;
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
                        Seals = int.Parse(fields[1], CultureInfo.InvariantCulture);
                        Purchases = int.Parse(fields[2], CultureInfo.InvariantCulture);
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
                text.Append("seals|").Append(Seals.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(Purchases.ToString(CultureInfo.InvariantCulture)).Append('\n');
                text.Append("taken|").Append(string.Join(",", taken.Select(id => id.ToString(CultureInfo.InvariantCulture)))).Append('\n');
                foreach (var contract in active)
                    text.Append(string.Join("|", "active", contract.Id.ToString(CultureInfo.InvariantCulture), contract.Kind, contract.Scene ?? "",
                        contract.Target ?? "", contract.Needed.ToString(CultureInfo.InvariantCulture),
                        contract.Progress.ToString(CultureInfo.InvariantCulture), contract.Slot,
                        contract.Tier.ToString(CultureInfo.InvariantCulture), string.Join(",", contract.Cleared))).Append('\n');
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, text.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Error = "Could not save your contracts.";
                Debug.LogWarning("[AscendantRealms] Contracts. " + ex);
            }
        }
    }
}
