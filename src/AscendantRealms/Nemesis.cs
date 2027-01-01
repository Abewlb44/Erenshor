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
    // An ordinary enemy that kills you gets a name and comes back in another zone, until you have your revenge. It never becomes
    // too much: its level is yours, it grows five times at most, and from then on every victory makes it careless and weaker.
    // What it carries keeps improving. It waits in its place: you may leave it alone.
    internal static class Nemesis
    {
        internal const int MinimumLevel = 5, Most = 5, BestSpoils = 8;
        internal const float Soonest = 480f, Latest = 900f, SameZone = 1800f, Stays = 300f, Far = 130f, Careless = .12f, LeastHealth = .5f;
        private static readonly string[] Titles = { "the Merciless", "the Boastful", "Gravemaker", "the Relentless", "Bonebreaker", "the Unforgiving", "Oathbreaker", "the Gloating" };

        private sealed class Grudge { internal string Kind, Prefab, Zone; internal int Title, Beaten = 1; internal long Met; }
        private static readonly AccessTools.FieldRef<Character, int> Experience = AccessTools.FieldRefAccess<Character, int>("xp");
        private static Grudge grudge;
        private static string path;
        private static int scene;
        private static float wait = -1f, tickAt, until, leaveAt, hitAt = -99f;
        private static bool ready, wasAlive = true;
        private static NPC body;
        private static Character self, hitBy;
        private static GameObject beam;
        internal static bool Paused;

        internal static bool Here => !(body is null) && body != null;
        internal static bool Known => grudge != null;
        internal static int Beaten => grudge?.Beaten ?? 0;
        internal static string Full => grudge == null ? null : $"{grudge.Kind} {Titles[grudge.Title % Titles.Length]}";
        internal static Character Body => ready ? self : null;
        internal static float Wait { get => wait; set => wait = value; }
        private static long Clock => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // How strong after so many victories over you, compared with an ordinary enemy of your level.
        internal static float HealthOf(int beaten)
        {
            float grown = 2.1f + .3f * Math.Min(Most, beaten);
            return grown * Mathf.Max(LeastHealth, 1f - Careless * Math.Max(0, beaten - Most));
        }
        internal static float DamageOf(int beaten) => 1.05f + .04f * Math.Min(Most, beaten);
        internal static int SpoilsOf(int beaten) => Mathf.Clamp(beaten, 1, BestSpoils);

        internal static void Reborn() { Gone(); grudge = null; wait = -1f; Save(); }

        internal static int LostForTest, HitsForTest;
        internal static string HeldForTest;
        internal static void AfterHit(Character target, Character attacker, int health)
        {
            if (attacker is null || target is null || target != GameData.PlayerStats?.Myself || attacker == target) return;
            hitBy = attacker; hitAt = Time.time;
            int lost = health - Math.Max(0, target.MyStats.CurrentHP);
            if (lost > 0) { LostForTest += lost; HitsForTest++; }
        }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            if (me == null || GameData.InCharSelect || GameData.Zoning) { if (body == null) ready = false; return; }
            Load(player);
            bool died = wasAlive && !me.Alive;
            wasAlive = me.Alive;
            if (scene != active.handle) { Gone(); scene = active.handle; }
            try
            {
                if (died) Died(player, active.name);
                if (body != null) { Meet(me); return; }
                if (ready || beam != null) Gone();
                if (Paused || grudge == null || Time.time < tickAt) return;
                float passed = Mathf.Min(2f, Time.time - tickAt + 1f);
                tickAt = Time.time + 1f;
                if (!DungeonClear.IsOutdoor(active.name) || CoopInvites.Running || !me.Alive || player.Level < MinimumLevel) return;
                if (grudge.Zone == active.name && Clock - grudge.Met < SameZone) return;
                if (wait < 0f) wait = UnityEngine.Random.Range(Soonest, Latest);
                // Due, it stays due: below zero would mean that no time has been chosen yet.
                wait = Mathf.Max(0f, wait - passed);
                HeldForTest = $"wait {wait:0}, combat {GameData.InCombat}, world boss {WorldBoss.Here}, event {ZoneEvents.Running}, trial {TierTrial.Going}, stronghold {EnemyCamps.Now}";
                if (wait > 0f || GameData.InCombat || WorldBoss.Here || ZoneEvents.Running || TierTrial.Going || VillainStory.Here || EnemyCamps.Now is EnemyCamps.Phase.Second or EnemyCamps.Phase.Captain) return;
                if (!Appear(player)) { wait = 15f; HeldForTest = "no room here"; }
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Nemesis: " + exception); Gone(); wait = 300f; }
        }

        private static void Died(Stats player, string zone)
        {
            var killer = Time.time - hitAt < 10f ? hitBy : null;
            hitBy = null;
            if (killer == null || !killer.Alive || CoopInvites.Running) return;
            if (killer == self && grudge != null)
            {
                grudge.Beaten++; grudge.Zone = zone; grudge.Met = Clock; Save();
                string how = grudge.Beaten <= Most ? "It has grown stronger" : "It has grown careless: next time it is weaker";
                UpdateSocialLog.LogAdd($"{Full} has beaten you {grudge.Beaten} times. {how}, and it carries better loot.", "red");
                Gone();
                wait = -1f;
                return;
            }
            Remember(killer, player, zone);
        }

        // Only ordinary enemies and champions of the world: a boss does not follow anyone, and there is one nemesis at a time.
        internal static bool Remember(Character killer, Stats player, string zone)
        {
            var npc = killer.MyNPC;
            if (grudge != null || path == null || player.Level < MinimumLevel || npc == null || !DungeonClear.IsOutdoor(zone) && !DungeonClear.IsDungeon(zone) || !DungeonClear.Combatant(npc)
                || DungeonClear.Boss(npc, zone) || killer.BossXp > 1f || Champions.IsSecret(killer) || Champions.IsWorld(killer) || killer.Master != null) return false;
            string prefab = Find(npc, player.Level);
            if (prefab == null) return false;
            grudge = new Grudge { Kind = DungeonClear.BossName(npc).Replace("|", ""), Prefab = prefab, Zone = zone, Title = UnityEngine.Random.Range(0, Titles.Length), Met = Clock };
            wait = -1f;
            Save();
            TierBossMechanics.Announce("You have made a nemesis", new Color(.95f, .2f, .25f));
            UpdateSocialLog.LogAdd($"{Full} will remember this. It will wait for you in another zone, and it carries good loot. Defeat it to end the feud.", "red");
            return true;
        }

        private static readonly string[] Folders = { "", "abyssal", "azynthi", "blacksalt", "blight", "blooming sepulcher", "brake", "braxonian", "duskenlight", "elderstone", "fallen braxonia", "fernalla",
            "fernallanportal", "island tomb", "jaws", "krakengard", "loomingwood", "lost cellar", "malaroth", "plane of brax", "plane of fernalla", "plane of soluna", "plane of vitheo", "port azure npcs", "portalevent",
            "prielplateau", "ripperkeep", "ripperportal", "rockshade", "rottenfoot", "shivering step", "silkengrass", "soluna landing", "spectres", "stowaway npcs", "stowawayportal", "sundrown grotto", "underspine",
            "vitheo's rest", "willowwatch", "windwashed" };

        // The creature it was made from; when the game has none of its own for it, one of about its level.
        private static string Find(NPC npc, int level)
        {
            var made = Champions.PrefabOf(npc, out _);
            if (made != null)
                foreach (string folder in Folders)
                {
                    string name = folder.Length == 0 ? made.name : folder + "/" + made.name;
                    if (TierLayout.Load(name) is GameObject found && found.GetComponent<NPC>().NPCName == npc.NPCName) return name;
                }
            return TierWorlds.All.SelectMany(world => world.Family).OrderBy(entry => Math.Abs(entry.Level - level)).Select(entry => entry.Prefab).FirstOrDefault(name => TierLayout.Load(name) != null);
        }

        internal static bool Appear(Stats player)
        {
            if (!ZoneEvents.FindSite(player.Myself.transform.position, out var at)) return false;
            var prefab = TierLayout.Load(grudge.Prefab);
            if (prefab == null) { grudge = null; Save(); return false; }
            var source = prefab.GetComponent<Character>();
            int worth = Mathf.RoundToInt(Mathf.Max(0, Experience(source)) * (float)player.Level / Math.Max(1, prefab.GetComponent<Stats>().Level));
            // The champion's rank adds to its health and damage once it stands there. The game multiplies the health of every
            // enemy that appears, and that is already part of what an ordinary one has.
            var made = UnityEngine.Object.Instantiate(TierLayout.Challenger(prefab, player.Level, 1f / OpenWorldHealth.GameShare(player.Level), 1f, grudge.Kind), at, Quaternion.LookRotation(Vector3.ProjectOnPlane(player.Myself.transform.position - at, Vector3.up) + .01f * Vector3.forward));
            body = made.GetComponent<NPC>();
            body.name = prefab.name;
            Experience(made.GetComponent<Character>()) = Math.Max(player.Level, worth);
            body.InitNewNPC(new List<Transform>());
            NPCTable.LiveNPCs?.Add(body);
            ready = false;
            until = Time.time + 10f;
            leaveAt = Time.time + Stays;
            wait = -1f;
            beam = ZoneEvents.LightBeam(at, new Color(.95f, .15f, .2f), "Ascendant nemesis");
            KeystoneVisuals.GroundPulse(at, new Color(.95f, .15f, .2f), 5f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce($"{Full} has found you!", new Color(.95f, .2f, .25f));
            UpdateSocialLog.LogAdd($"{Full} waits for you {ZoneEvents.Where(at, player.Myself.transform.position)}. It has beaten you {(grudge.Beaten == 1 ? "once" : grudge.Beaten + " times")}. Fight it, or let it wait: it leaves in five minutes.", "red");
            return true;
        }

        private static void Meet(Character me)
        {
            if (!ready)
            {
                var one = body.GetComponent<Character>();
                if (one != null && one.MyNPC != null && one.MyStats != null && one.MyStats.CurrentMaxHP > 0 && body.NamePlate != null)
                {
                    self = one; ready = true;
                    ZoneEvents.StayAt(body, body.transform.position);
                    int rank = Math.Min(Most, grudge.Beaten);
                    var traits = Champions.Trait.Nemesis | (rank >= 4 ? Champions.Trait.Warded | Champions.Trait.Frenzied : rank >= 2 ? Champions.Trait.Warded : Champions.Trait.None);
                    Champions.Promote(one, traits, HealthOf(grudge.Beaten) * Usual(one), power: DamageOf(grudge.Beaten) / Champions.DamageFactor);
                }
                else if (Time.time > until) { Gone(); wait = 120f; }
                return;
            }
            if (!self.Alive) return;
            if (self.MyNPC.CurrentAggroTarget != null) { leaveAt = Mathf.Max(leaveAt, Time.time + 30f); return; }
            if (Time.time < leaveAt && Vector3.Distance(me.transform.position, self.transform.position) < Far) return;
            UpdateSocialLog.LogAdd($"{Full} grew tired of waiting. You will meet again.", "yellow");
            grudge.Zone = SceneManager.GetActiveScene().name; grudge.Met = Clock; Save();
            Gone();
        }

        // How much more health the zone's own enemies of that level have than the table says, where there are any.
        private static float Usual(Character one)
        {
            string zone = one.gameObject.scene.name;
            var near = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc != body && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, zone)).Select(npc => npc.GetComponent<Character>())
                .Where(other => other != null && other.Alive && other.MyStats != null && other.BossXp <= 1f && Math.Abs(other.MyStats.Level - one.MyStats.Level) <= 2 && !Champions.IsChampion(other) && !TierSquads.Weak(other))
                .Select(other => (float)other.MyStats.CurrentMaxHP).OrderBy(health => health).ToArray();
            return near.Length < 3 ? 1f : Mathf.Clamp(near[near.Length / 2] / Math.Max(1, one.MyStats.CurrentMaxHP), .4f, 2.5f);
        }

        private static void Gone()
        {
            if (body != null && (self == null || self.Alive)) { NPCTable.LiveNPCs?.Remove(body); UnityEngine.Object.Destroy(body.gameObject); }
            if (beam != null) UnityEngine.Object.Destroy(beam);
            body = null; self = null; beam = null; ready = false;
        }

        // --- Revenge ------------------------------------------------------------------------------------------------------------

        internal static void AddSpoils(LootTable loot, Character defeated)
        {
            if (grudge == null || defeated != self || loot.ActualDrops == null || loot.ActualDropsQual == null) return;
            int worth = SpoilsOf(grudge.Beaten), tier = HeroicRewards.ActiveTier;
            var player = GameData.PlayerStats;
            string zone = defeated.gameObject.scene.name;
            var grade = worth >= 6 ? DungeonContracts.Grade.Elite : worth >= 3 ? DungeonContracts.Grade.Veteran : DungeonContracts.Grade.Medium;
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).ToArray();
            for (int i = 0; i < (worth >= 5 ? 2 : 1); i++)
            {
                int seed = UnityEngine.Random.Range(1, 100000);
                var item = AreaLoot.Any(zone, tier, player, seed, player.Level, grade) ?? DungeonContracts.RewardItem(player, slots[UnityEngine.Random.Range(0, slots.Length)], seed, player.Level);
                if (item == null) continue;
                // Not beyond what the corpse's list can be read as: both lists have the same length.
                while (loot.ActualDropsQual.Count < loot.ActualDrops.Count) loot.ActualDropsQual.Add(1);
                loot.ActualDrops.Add(item);
                loot.ActualDropsQual.Add(EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(1 + worth / 2) : 1);
            }
        }

        internal static void ObserveKill(Character defeated)
        {
            if (grudge == null || defeated == null || defeated != self) return;
            var player = GameData.PlayerStats;
            string name = Full;
            int worth = SpoilsOf(grudge.Beaten), tier = HeroicRewards.ActiveTier, seals = 1 + worth / 2, gold = Mathf.RoundToInt((25 + 10 * tier) * player.Level * (1f + .25f * worth));
            TierWorlds.Gold(gold);
            GameData.PlayerInv?.UpdatePlayerInventory();
            DungeonContracts.AddSeals(seals, tier);
            grudge = null; wait = -1f;
            Save();
            if (beam != null) UnityEngine.Object.Destroy(beam);
            body = null; self = null; beam = null; ready = false;
            TierBossMechanics.Announce("Revenge!", new Color(1f, .82f, .3f));
            UpdateSocialLog.LogAdd($"Revenge! {name} is dead: {gold:N0} gold and {DungeonContracts.SealName(seals, tier)}. Its loot is on its body.", "yellow");
        }

        // --- Kept for each character --------------------------------------------------------------------------------------------

        private static void Load(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), file = profile == null ? null : profile + ".nemesis-v1";
            if (file == path) return;
            Gone();
            grudge = null; path = null; wait = -1f; hitBy = null;
            if (file == null) return;
            try
            {
                if (File.Exists(file)) grudge = Read(File.ReadAllText(file));
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Nemesis. " + exception); }
        }

        private static Grudge Read(string text)
        {
            var parts = text.Trim().Split('|');
            return parts.Length == 6 && parts[0].Length > 0 && int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int title) && int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int beaten)
                && long.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out long met) ? new Grudge { Kind = parts[0], Prefab = parts[1], Zone = parts[2], Title = title, Beaten = Math.Max(1, beaten), Met = met } : null;
        }

        private static void Save()
        {
            if (path == null) return;
            try { SaveFile.Write(path, grudge == null ? "" : FormattableString.Invariant($"{grudge.Kind}|{grudge.Prefab}|{grudge.Zone}|{grudge.Title}|{grudge.Beaten}|{grudge.Met}")); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Nemesis. " + exception); }
        }

        internal static void ReloadForTest() { path = null; if (GameData.PlayerStats != null) Load(GameData.PlayerStats); }
        internal static void ClearForTest() { if (GameData.PlayerStats != null) Load(GameData.PlayerStats); Gone(); grudge = null; wait = -1f; Save(); }
        internal static void DieForTest() { hitBy = self ?? hitBy; hitAt = Time.time; Died(GameData.PlayerStats, SceneManager.GetActiveScene().name); }
        internal static void HitForTest(Character by) { hitBy = by; hitAt = Time.time; }
        internal static void SetForTest(int beaten) { if (grudge != null) { grudge.Beaten = beaten; grudge.Zone = ""; Save(); } }
        internal static string PrefabForTest => grudge?.Prefab;
    }
}
