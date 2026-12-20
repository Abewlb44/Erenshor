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
    // A contract board at every well. Four contracts are offered at a time and the offer changes every six hours.
    // Up to two can be active. Each pays gold, experience and an ordinary Erenshor item for the equipment slot the
    // player picked when accepting, sized to their level and class; rewards are claimed back at any well.
    internal static class DungeonContracts
    {
        internal enum Kind { Hunt, Relics, Patrol, Clear, Ritual, Untouched }

        internal sealed class Contract
        {
            internal long Id;
            internal Kind Kind;
            internal string Scene, Target;
            internal int Needed, Progress;
            internal Item.SlotType Slot;
            internal bool Done => Progress >= Needed;
        }

        internal const int MaxActive = 2, Offers = 4, RotationHours = 6;
        private const int FileVersion = 1;
        internal static readonly Item.SlotType[] RewardSlots =
        {
            Item.SlotType.Head, Item.SlotType.Neck, Item.SlotType.Shoulder, Item.SlotType.Chest, Item.SlotType.Back,
            Item.SlotType.Arm, Item.SlotType.Bracer, Item.SlotType.Hand, Item.SlotType.Waist, Item.SlotType.Leg,
            Item.SlotType.Foot, Item.SlotType.Ring, Item.SlotType.Primary, Item.SlotType.Secondary
        };

        private static readonly List<Contract> active = new List<Contract>();
        private static readonly HashSet<long> taken = new HashSet<long>();
        private static string path;
        private static long period = -1;
        private static List<Contract> offers = new List<Contract>();
        private static readonly HashSet<string> blowsTaken = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> blowsSeen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> recentKills = new Dictionary<string, float>(StringComparer.Ordinal);
        private static bool hooked;
        internal static IReadOnlyList<Contract> Active => active;
        internal static IReadOnlyList<Contract> Available => offers;
        internal static string Error { get; private set; }

        internal static long CurrentPeriod => (long)Math.Floor((DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalHours / RotationHours);

        internal static TimeSpan UntilRotation =>
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours((CurrentPeriod + 1) * RotationHours) - DateTime.UtcNow;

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
                period = -1;
            }
            if (period != CurrentPeriod)
            {
                period = CurrentPeriod;
                offers = Generate(player, period);
            }
            if (GameData.Zoning) return;
            string scene = SceneManager.GetActiveScene().name;
            foreach (var contract in active.Where(contract => contract.Kind == Kind.Clear && !contract.Done && contract.Scene == scene).ToArray())
                if (DungeonClear.CompletedHere(scene)) Advance(entry => entry == contract, "Area cleared");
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
            int mine = GameData.PlayerStats?.Level ?? 1;
            bool worthy = boss || level >= mine - 5;
            Advance(contract => contract.Scene == scene && contract.Kind == Kind.Hunt && contract.Target == name, "Target defeated");
            if (worthy) Advance(contract => contract.Scene == scene && contract.Kind == Kind.Patrol, null);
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
                if (contract.Done || !match(contract)) continue;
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
            if (active.Count >= MaxActive) reason = $"You can hold {MaxActive} contracts at once.";
            else if (taken.Contains(offer.Id)) reason = "Already taken this rotation.";
            return reason == null;
        }

        internal static bool Accept(Contract offer, Item.SlotType slot, out string message)
        {
            if (!CanAccept(offer, out message)) return false;
            active.Add(new Contract { Id = offer.Id, Kind = offer.Kind, Scene = offer.Scene, Target = offer.Target, Needed = offer.Needed, Slot = slot });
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

        internal static bool Claim(Contract contract, out string message)
        {
            message = null;
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            if (!contract.Done || player == null || inventory == null) return false;
            if (GameData.InCombat) { message = "Claim rewards out of combat."; return false; }
            var item = RewardItem(player, contract.Slot, contract.Id);
            if (item != null && !inventory.AddItemToInv(item, 1)) { message = "Your bags are full."; return false; }
            int gold = 25 * Math.Max(1, player.Level) + 10 * HeroicRewards.ActiveTier * Math.Max(1, player.Level);
            inventory.Gold += gold;
            inventory.UpdatePlayerInventory();
            int experience = Math.Max(1, player.ExperienceToLevelUp / 5);
            player.EarnedXP(experience);
            active.Remove(contract);
            Save();
            message = $"Reward: {(item != null ? item.ItemName + ", " : "")}{gold:N0} gold and {experience:N0} experience.";
            UpdateSocialLog.LogAdd("Contract complete. " + message, "yellow");
            return true;
        }

        // An ordinary Erenshor item for that slot that the player's class can use, within a few levels of theirs.
        internal static Item RewardItem(Stats player, Item.SlotType slot, long seed)
        {
            var database = GameData.ItemDB?.ItemDB;
            if (database == null) return null;
            int level = Math.Max(1, player.Level);
            bool Fits(Item item) => DungeonLoot.VanillaGear(item) && !item.Relic && !item.NoTradeNoDestroy
                && (item.RequiredSlot == slot || slot == Item.SlotType.Primary && item.RequiredSlot == Item.SlotType.PrimaryOrSecondary
                    || slot == Item.SlotType.Secondary && item.RequiredSlot == Item.SlotType.PrimaryOrSecondary)
                && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))
                && item.ItemLevel <= level + 2;
            var pool = database.Where(Fits).ToArray();
            if (pool.Length == 0) return null;
            int best = pool.Where(item => item.ItemLevel >= level - 5).Select(item => item.ItemLevel).DefaultIfEmpty(pool.Max(item => item.ItemLevel)).Max();
            var near = pool.Where(item => item.ItemLevel >= Math.Min(best, level) - 4).OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            if (near.Length == 0) near = pool;
            return near[(int)(Math.Abs(seed * 7919 + level) % near.Length)];
        }

        private static List<Contract> Generate(Stats player, long rotation)
        {
            var result = new List<Contract>();
            int level = Math.Max(1, player.Level);
            var random = new System.Random(unchecked((int)(rotation * 31 + StableHash(player.MyName ?? ""))));
            var zones = TravelZones.All.Where(area => area.MinLevel > 0 && area.Kind != TravelZones.Category.Raid
                && level >= area.MinLevel - 3 && level <= area.MaxLevel + 3).ToList();
            if (zones.Count == 0)
                zones = TravelZones.All.Where(area => area.MinLevel > 0 && area.Kind != TravelZones.Category.Raid)
                    .OrderBy(area => Math.Abs((area.MinLevel + area.MaxLevel) / 2 - level)).Take(3).ToList();
            if (zones.Count == 0) return result;
            var hunts = DungeonLoot.ContractBosses().Where(boss => zones.Any(zone => zone.Scene == boss.Scene)).ToList();
            int tier = HeroicRewards.ActiveTier;
            var kinds = new List<Kind> { Kind.Relics, Kind.Patrol };
            if (hunts.Count > 0) kinds.Add(Kind.Hunt);
            if (zones.Any(zone => zone.Kind == TravelZones.Category.Dungeon && DungeonClear.IsDungeon(zone.Scene))) kinds.Add(Kind.Clear);
            var tiered = zones.Where(zone => TierBossMechanics.Tiered(zone.Scene)).ToList();
            if (tiered.Count > 0 && tier >= TierBossMechanics.BlowTier) kinds.Add(Kind.Untouched);
            if (tiered.Count > 0 && tier >= TierBossMechanics.RitualTier) kinds.Add(Kind.Ritual);
            for (int i = 0; i < Offers; i++)
            {
                var kind = kinds[random.Next(kinds.Count)];
                var contract = new Contract { Id = rotation * 10 + i, Kind = kind };
                switch (kind)
                {
                    case Kind.Hunt:
                        var hunt = hunts[random.Next(hunts.Count)];
                        contract.Scene = hunt.Scene; contract.Target = hunt.Boss; contract.Needed = 1;
                        break;
                    case Kind.Clear:
                        var dungeons = zones.Where(zone => zone.Kind == TravelZones.Category.Dungeon && DungeonClear.IsDungeon(zone.Scene)).ToList();
                        contract.Scene = dungeons[random.Next(dungeons.Count)].Scene; contract.Needed = 1;
                        break;
                    case Kind.Untouched:
                        contract.Scene = tiered[random.Next(tiered.Count)].Scene; contract.Needed = 1;
                        break;
                    case Kind.Ritual:
                        contract.Scene = tiered[random.Next(tiered.Count)].Scene; contract.Needed = 2;
                        break;
                    case Kind.Relics:
                        contract.Scene = zones[random.Next(zones.Count)].Scene; contract.Needed = 5;
                        break;
                    default:
                        contract.Scene = zones[random.Next(zones.Count)].Scene; contract.Needed = 15;
                        break;
                }
                if (result.Any(other => other.Kind == contract.Kind && other.Scene == contract.Scene && other.Target == contract.Target)) { i--; kinds.Remove(kind); if (kinds.Count == 0) break; continue; }
                result.Add(contract);
            }
            return result;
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

        internal static string Title(Contract contract) => contract.Kind switch
        {
            Kind.Hunt => $"Hunt {contract.Target}",
            Kind.Relics => $"Relic Recovery in {ZoneName(contract.Scene)}",
            Kind.Patrol => $"Clear the Roads of {ZoneName(contract.Scene)}",
            Kind.Clear => $"Purge {ZoneName(contract.Scene)}",
            Kind.Ritual => $"Break the {TierBossMechanics.ThemeOf(contract.Scene).Ritual}",
            _ => "Untouched"
        };

        internal static string Describe(Contract contract) => contract.Kind switch
        {
            Kind.Hunt => $"Defeat {contract.Target} in {ZoneName(contract.Scene)}.",
            Kind.Relics => $"Defeat enemies near your level in {ZoneName(contract.Scene)} to recover {contract.Needed} relics.",
            Kind.Patrol => $"Defeat {contract.Needed} enemies near your level in {ZoneName(contract.Scene)}.",
            Kind.Clear => $"Complete a full clear of {ZoneName(contract.Scene)}.",
            Kind.Ritual => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.RitualTier}+), break a boss's {TierBossMechanics.ThemeOf(contract.Scene).Ritual} {contract.Needed} times.",
            _ => $"In {ZoneName(contract.Scene)} (Heroic Tier {TierBossMechanics.BlowTier}+), defeat a boss that used {TierBossMechanics.ThemeOf(contract.Scene).Blow} without being hit by it."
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
            Error = null;
            try
            {
                if (!File.Exists(path)) return;
                var lines = File.ReadAllLines(path);
                if (lines.Length == 0 || lines[0] != "v" + FileVersion) return;
                foreach (var line in lines.Skip(1))
                {
                    var fields = line.Split(new[] { '|' });
                    if (fields[0] == "taken" && fields.Length > 1)
                    {
                        foreach (var id in fields[1].Split(new[] { ',' })) if (long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)) taken.Add(value);
                    }
                    else if (fields[0] == "active" && fields.Length >= 8)
                        active.Add(new Contract
                        {
                            Id = long.Parse(fields[1], CultureInfo.InvariantCulture),
                            Kind = (Kind)Enum.Parse(typeof(Kind), fields[2]),
                            Scene = fields[3],
                            Target = fields[4].Length == 0 ? null : fields[4],
                            Needed = int.Parse(fields[5], CultureInfo.InvariantCulture),
                            Progress = int.Parse(fields[6], CultureInfo.InvariantCulture),
                            Slot = (Item.SlotType)Enum.Parse(typeof(Item.SlotType), fields[7])
                        });
                }
                long now = CurrentPeriod;
                taken.RemoveWhere(id => id / 10 < now - 1);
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
                text.Append("taken|").Append(string.Join(",", taken.Select(id => id.ToString(CultureInfo.InvariantCulture)))).Append('\n');
                foreach (var contract in active)
                    text.Append(string.Join("|", "active", contract.Id.ToString(CultureInfo.InvariantCulture), contract.Kind, contract.Scene,
                        contract.Target ?? "", contract.Needed.ToString(CultureInfo.InvariantCulture),
                        contract.Progress.ToString(CultureInfo.InvariantCulture), contract.Slot)).Append('\n');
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
